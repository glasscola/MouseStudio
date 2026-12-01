using System.Windows;
using System.Windows.Interop;
using System.Threading.Tasks;
using DPoint=System.Drawing.Point;

namespace MouseLab5;

public partial class StudioWindow
{
 long nextWorkspaceRefresh;
 readonly Dictionary<int, object> preparingJobs = [];
 bool desktopPreviewActive, desktopCaptureExcluded;
 void RefreshDesktopCaptureExclusion()
 {
  if(hwnd==0)return;
  bool exclude=desktopPreviewActive||jobs.Any(entry=>slots[entry.Key-1].Running&&entry.Value.UsesDesktopSearch);
  if(exclude==desktopCaptureExcluded)return;
  desktopCaptureExcluded=exclude;
  Native.SetWindowDisplayAffinity(hwnd,exclude?0x11u:0u);
 }
 void SetColor(object sender,RoutedEventArgs e)=>SetMode(0);
 void SetNumber(object sender,RoutedEventArgs e)=>SetMode(1);
 void SetNone(object sender,RoutedEventArgs e)=>SetMode(2);
 void SetMode(int value,bool save=true)
 {
  mode=value;presetStore.PointerMode=mode;for(int i=0;i<5;i++){var p=pointers[i];p.Mode=mode;p.ShowNumber=presetStore.PointerNumbers[i];p.Invalidate();}
  if(save)SavePresetStore();
 }
 void SelectPointer(int id,bool move=true)
 {
  if(id<1||id>5)return;
  if(independentMouse?.Number==id){Notify("해당 번호의 독립 조종을 먼저 종료하세요",true);return;}
  if(move&&!bank.Switch(id,!OverStudio())){Notify("번호를 전환하지 못했습니다",true);return;}
  selected=id;if(move)manualUsed=true;StopSlot(id);Native.GetCursorPos(out lastPhysical);
  ManualSummary.Text=$"{id}번 직접 사용 중";RefreshWorkspaceStatus();if(move)Notify($"마우스 {id} 수동 조작");
 }
 bool OverStudio()
 {
  Native.GetCursorPos(out var p);return OverStudio(p);
 }
 static bool OverStudio(Native.Pt point)
 {
  var h=Native.WindowFromPoint(point);Native.GetWindowThreadProcessId(h,out var pid);return pid==Environment.ProcessId;
 }
 void StopSlot(int id){preparingJobs.Remove(id);RequestOriginalStop(id);var s=slots[id-1];s.Running=false;if(jobs.Remove(id,out var job)){job.CancelSearch();job.Release(s);}paused[id]=false;s.Status="준비";RefreshWorkspaceStatus();}
 void StopEverything(object sender,RoutedEventArgs e)=>StopAll();
 void StopAll(){StopIndependentMouse();if(recording)EndRecording();for(int i=1;i<=5;i++)StopSlot(i);Notify("자동 실행 중단 · 수동 조작 유지");}
 async void ToggleSlot(int id, MacroJob? editorJob = null)
 {
  if(preparingJobs.ContainsKey(id)){StopSlot(id);return;}
  if(independentMouse?.Number==id){Notify("해당 번호의 독립 조종을 먼저 종료하세요",true);return;}
  if(editorJob==null&&OriginalSelection(id) is { } kind){RequestOriginalToggle(id,kind);return;}
  var s=slots[id-1];if(s.Running||paused.GetValueOrDefault(id)){StopSlot(id);return;}
  var preset=presetStore.Find(presetStore.Assignments[id-1]);
  var source=editorJob??AssignedJob(id);
  if(source==null){SelectWorkspace(id);return;}
  if(!ValidateWorkspaceTarget(source))return;
  if(id==selected && AskStudio("직접 사용 중",$"직접 사용 중인 {id}번에 자동화를 시작할까요?")!=MessageBoxResult.Yes)return;
  if(closed||Busy(id)||independentMouse?.Number==id)return;
  var job=PresetStore.Copy(source);
  string name=editorJob!=null&&id==workspaceNumber?ProfileName.Text:preset?.Name??WorkSummary(job);
  await PrepareAndStartJob(id,job,name);
 }
 async Task PrepareAndStartJob(int id, MacroJob job, string name)
 {
  if(closed||Busy(id)||independentMouse?.Number==id)return;
  var s=slots[id-1];
  var memory=positioned[id-1]?Clone(memories[id-1]):null;
  var position=bank.Positions[id-1];
  var pending=new object();
  preparingJobs[id]=pending;
  s.Status="실행 준비 중";
  RefreshWorkspaceStatus();
  string? failure;
  try
  {
   failure=await Task.Run(()=>MacroPreparation.TryPrepare(job,memory,position,out string error)?null:error);
  }
  catch(Exception error) when(error is InvalidOperationException or ArgumentException or IOException or System.ComponentModel.Win32Exception)
  {
   failure="실행 준비 실패 · "+error.Message;
  }
  if(closed||!ReferenceEquals(preparingJobs.GetValueOrDefault(id),pending))return;
  preparingJobs.Remove(id);
  if(failure!=null)
  {
   s.Status=failure;RefreshWorkspaceStatus();Notify($"마우스 {id} · {failure}",true);return;
  }
  jobs[id]=job;
  runningNames[id]=name;
  StartJob(id,job);
 }
 void StartJob(int id,MacroJob job)
 {
  job.Protected=IsProtected;
  job.WaitForInput=window=>
  {
   nint root=Native.GetAncestor(window,2);
   return independentMouse?.Target.HoldsInputAt(root)==true || jobs.Any(entry=>entry.Key!=id&&entry.Value.HoldsInputAt(root));
  };
  job.Reset();var s=slots[id-1];s.Sent=0;s.Running=true;s.Status="실행 중";paused[id]=false;RefreshWorkspaceStatus();Notify($"마우스 {id} · {runningNames.GetValueOrDefault(id,"매크로")} 실행");
  RefreshDesktopCaptureExclusion();
 }

 void Tick()
 {
  if(closed)return;if(mouseTestNeedsPaint)PaintMouseTest();long now=time.ElapsedMilliseconds;Native.GetCursorPos(out var point);
  bool changed=point.X!=lastPhysical.X||point.Y!=lastPhysical.Y;
  if(changed&&MacroPreparation.RememberPhysical(slots[selected-1].Running,paused.GetValueOrDefault(selected))&&!OverStudio(point))
  {
   bank.Positions[selected-1]=new(point.X,point.Y);
   if(now-lastRemember>=80){if(Routing.Capture(memories[selected-1],point.X,point.Y))positioned[selected-1]=true;lastRemember=now;}
  }
  lastPhysical=point;
  foreach(var s in slots)
  {
   if(s.Running && jobs.TryGetValue(s.Id,out var job) && now>=job.Due)
   {
    try { job.Tick(s,now); }
    catch(Exception error) when(error is InvalidOperationException or ArgumentException or IOException or System.ComponentModel.Win32Exception)
    {
     Program.WriteFailureLog(error);
     s.Running=false;
     s.Status="실행 오류 · "+error.Message;
    }
    bank.Positions[s.Id-1]=s.Screen;
    if(!s.Running)
    {
     job.CancelSearch();
     job.Release(s);
     jobs.Remove(s.Id);
     bool complete=s.Status=="매크로 완료";
     if(!complete)Program.WriteMacroFailureLog(s.Id,job.Index+1,job.Completed+1,s.Status);
     if(complete && job.Steps.Count==1 && job.Steps[0].Action is "클릭" or "우클릭" or "가운데 클릭" or "누르기" or "더블 클릭")
      s.Status=$"{job.SingleActionTotal}회 전송 완료";
     Notify($"마우스 {s.Id} · {s.Status}",!complete);
    }
   }

   int i=s.Id-1;bool native=s.Id==selected&&!s.Running;
   if(pointers[i].IsNative!=native){pointers[i].IsNative=native;pointers[i].Invalidate();}
   var independentPosition=IndependentPosition(s.Id);
   bool visible=independentPosition.HasValue||s.Running||pointerPinned[i]||(manualUsed&&s.Id==selected);
   if((native&&(mode==2||mode==1&&!presetStore.PointerNumbers[i]))||DesktopRecognition.Selecting)visible=false;
   if(visible)pointers[i].Place(native?new DPoint(point.X,point.Y):independentPosition??(s.Running?s.Screen:bank.Positions[i]),native);
   if(pointers[i].Visible!=visible){if(visible)pointers[i].Show();else pointers[i].Hide();}
  }
  if(now>=nextWorkspaceRefresh){nextWorkspaceRefresh=now+120;PollOriginalSessions();RefreshWorkspaceStatus();RefreshDesktopCaptureExclusion();}
  if(editorDirtyCheckPending&&now-lastDirtyCheck>=350){lastDirtyCheck=now;UpdatePresetDirty();}
  int t=TargetSlot.SelectedIndex+1;
  if(jobs.TryGetValue(t,out var active)){Progress.Maximum=Math.Max(1,active.Steps.Count);Progress.Value=Math.Min(active.Index,active.Steps.Count);}
  else Progress.Value=0;
 }
 void RegisterInput()
 {
  hwnd=new WindowInteropHelper(this).Handle;if(!inputHookAdded){HwndSource.FromHwnd(hwnd)?.AddHook(Messages);inputHookAdded=true;rawMouseAvailable=MouseDevices.Register(hwnd);RefreshConnectedMice();}
  var conflicts=RegisterHotkeys(presetStore.Hotkeys);
  hotkeyConflicts=conflicts.Count;
  if(conflicts.Count>0)Notify("등록 실패 · "+string.Join(", ",conflicts),true);
 }
 nint Messages(nint h,int message,nint wp,nint lp,ref bool handled)
 {
  if(message==MouseDevices.Input)HandleDeviceInput(lp);
  if(message==MouseDevices.DeviceChange)RefreshConnectedMice();
  if(message==Native.ActivateMain){if(!recording){WindowState=WindowState.Normal;Activate();}else recordingHint?.Activate();handled=true;}
  if(message==Native.WM_HOTKEY){int id=(int)wp;if(id is >=101 and <=105)SwitchByHotkey(id-100);else if(id is >=301 and <=305)ToggleSlot(id-300);else if(id==400)StopAll();else if(id==403){if(recording)EndRecording(fromShortcut:true);else ToggleRecording();}handled=true;}
  return 0;
 }
 void Cleanup(){closed=true;CloseIndependentMouse();clock.Stop();UnhookRecording();for(int id=100;id<=405;id++)Native.UnregisterHotKey(hwnd,id);for(int id=1;id<=5;id++)StopSlot(id);CloseOriginalSessions();selectionLifetime.Cancel();DesktopRecognition.Shutdown();WindowCapture.Shutdown();foreach(var p in pointers)p.Dispose();}

 void PauseMacro(object s,RoutedEventArgs e)=>TogglePause(TargetSlot.SelectedIndex+1);
 void TogglePause(int id)
 {
  if(!jobs.ContainsKey(id)&&OriginalSelection(id) is { } kind){PauseOriginal(id,kind);return;}
  var slot=slots[id-1];if(!jobs.TryGetValue(id,out var job)){Notify("실행 중인 매크로가 없습니다");return;}
  if(slot.Running){job.Pause(slot,time.ElapsedMilliseconds);slot.Running=false;paused[id]=true;Notify("일시 정지됨");}
  else if(paused.GetValueOrDefault(id)){slot.Running=true;paused[id]=false;job.Resume(time.ElapsedMilliseconds);Notify("이어서 실행합니다");}
 }
 void StopMacro(object s,RoutedEventArgs e){StopSlot(TargetSlot.SelectedIndex+1);Notify("매크로 실행 종료");}
}
