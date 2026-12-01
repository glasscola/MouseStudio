using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Text.Json;
namespace MouseLab5;
public partial class StudioWindow
{
 PresetStore presetStore=new();
 int editorInterval;
 readonly Dictionary<int,string> runningNames=[];
 readonly bool[] pointerPinned=new bool[5];
 string? editingPresetId;string cleanEditor="";bool storeReady;
 Popup? presetPopup;
 string? settingsDirectory;
 string SettingsDirectory=>settingsDirectory??=FindSettingsDirectory();
 static string FindSettingsDirectory()
 {
  string location=Path.GetDirectoryName(Environment.ProcessPath)??AppContext.BaseDirectory;
  if(string.Equals(new DirectoryInfo(location).Name,"app",StringComparison.OrdinalIgnoreCase))
   location=Path.GetFullPath(Path.Combine(location,".."));
  if(File.Exists(Path.Combine(location,"프리셋.json"))||File.Exists(Path.Combine(location,"프리셋.json.bak"))||File.Exists(Path.Combine(location,"매크로 보관함.json"))||
     Directory.Exists(Path.Combine(location,"번호별 원본 작업")))
   return location;
  return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MouseStudio","사용자 설정");
 }
 string PresetPath=>Path.Combine(SettingsDirectory,"프리셋.json");
 void LoadPresetStore()
 {
  try
  {
   presetStore=PresetStore.Load(PresetPath,DataPath);
   for(int index=0;index<presetStore.OriginalSelections.Length;index++)
   {
    var kind=presetStore.OriginalSelections[index];
    if(kind!=null&&!HasSavedOriginalWork(index+1,kind))
     presetStore.OriginalSelections[index]=null;
   }
   storeReady=true;
   if(presetStore.RecoveredFromBackup)
    Notify("최근 백업에서 매크로와 연결을 복구했습니다",true);
   else if(presetStore.InvalidJobsRemoved>0)
    Notify($"손상된 작업 {presetStore.InvalidJobsRemoved}개를 불러오지 못했습니다",true);
  }
  catch(Exception ex){Notify("매크로 읽기 실패: "+ex.Message,true);}
 }
 bool SavePresetStore()
 {
  if(!storeReady){Notify("매크로 파일을 읽지 못해 저장할 수 없습니다",true);return false;}
  try{presetStore.Save(PresetPath);return true;}catch(Exception ex){Notify("저장 실패: "+ex.Message,true);return false;}
 }
 void TogglePointer(int id)
 {
  pointerPinned[id-1]=!pointerPinned[id-1];
  RenderWorkspace();
  Notify(pointerPinned[id-1]?$"마우스 {id} 위치 표시":$"마우스 {id} 대기 위치 숨김 · 실행 중에는 표시");
 }
 void RefreshPresetCards(){RenderWorkspace();RefreshDashboardTask();}
 long lastDirtyCheck;
 bool editorDirtyCheckPending;
 string EditorSignature()
 {
  int current=editingStep==null?-1:steps.IndexOf(editingStep);
  static string Number(string value)=>int.TryParse(value,out int n)?n.ToString():"invalid:"+value;
  var values=steps.Select((a,i)=>new{a.Action,a.Button,a.UseMousePosition,a.TargetHandle,a.TargetPid,a.TargetStart,a.ClientX,a.ClientY,a.Keys,a.InputText,a.Threshold,a.SkipOnTimeout,a.SkipNextOnTimeout,a.RearmOnDisappearance,a.WaitWithoutLimit,a.DesktopSearch,a.UseFoundTarget,a.CaptureDpi,a.ImageScales,a.ImageOffset,a.ImageThreshold,a.ImageStableFrames,a.ExtendedKey,a.RecordedKind,a.InputCode,a.InputScan,ActionRepeat=i==current?Number(EditActionRepeat.Text):Math.Max(1,a.ActionRepeat).ToString(),a.ImageTab,a.ImageCardAction,a.RepeatWhileVisible,a.RepeatGroupId,a.RepeatGroupCount,a.RegionX,a.RegionY,a.RegionWidth,a.RegionHeight,TemplateLength=a.Template.Length,TemplateHash=StringComparer.Ordinal.GetHashCode(a.Template),
   X=i==current?Number(EditX.Text):a.X.ToString(),Y=i==current?Number(EditY.Text):a.Y.ToString(),
   EndX=i==current?Number(EditEndX.Text):a.EndX.ToString(),EndY=i==current?Number(EditEndY.Text):a.EndY.ToString(),
   Value=i==current?Number(EditValue.Text):a.Value.ToString(),Before=i==current?DelayBefore.Text:Seconds(a.DelayBefore),After=i==current?DelayAfter.Text:Seconds(a.DelayAfter)});
  return JsonSerializer.Serialize(new{Id=editingPresetId,Name=ProfileName.Text,ImageEditor=imageEditor,Tabs=imageTaskNames,Steps=values,Repeat=Number(RepeatCount.Text),Infinite=Infinite.IsChecked,Basis=PositionBasis.SelectedIndex,Interval=Number(RepeatInterval.Text)});
 }
 void ResetBaseline(){cleanEditor=EditorSignature();UpdatePresetDirty();}
 void UpdatePresetDirty()
 {
  editorDirtyCheckPending=false;
  if(PresetState==null||cleanEditor.Length==0)return;
  bool dirty=EditorSignature()!=cleanEditor;
  UpdateButtonText(SaveMacroButton, SuggestedMouseLink() is int target
   ? $"저장하고 {target}번에 연결" : editingPresetId == null ? "매크로 저장" : "변경 저장");
  SaveMacroButton.IsEnabled = steps.Count > 0;
  PresetState.Text=(editingPresetId==null?"새 매크로":presetStore.Find(editingPresetId)?.Name??"새 매크로")+(dirty?"  ·  수정 중":"  ·  저장됨");
  if(editingPresetId==null&&!dirty)PresetState.Text=OriginalSelection(workspaceNumber) is { } kind ? OriginalTitle(kind) : steps.Count>0 ? "이전 작업 · 이름을 붙여 저장" : "새 매크로";
  if(editingPresetId!=null)
  {
   var numbers=Enumerable.Range(1,5).Where(id=>presetStore.Assignments[id-1]==editingPresetId).ToArray();
   if(numbers.Length>0)PresetState.Text+=" · "+string.Join(", ",numbers.Select(n=>$"{n}번"))+" 마우스에 연결됨";
  }
 }
 bool ConfirmEditorChange()
 {
  foreach (var draft in editorDrafts.Values.Where(draft => draft.Dirty))
  {
   var inactiveAnswer=AskStudio("저장하지 않은 변경",$"‘{draft.Name}’에 수정한 내용이 있습니다. 저장할까요?",savePrompt:true);
   if(inactiveAnswer==MessageBoxResult.Cancel)return false;
   if(inactiveAnswer==MessageBoxResult.Yes)
   {
    // Bring the draft into the normal editor so it goes through the same validation and save path.
    bool activeImage=imageEditor;
    StoreEditorDraft();
    RestoreEditorDraft(!activeImage);
    bool saved=SaveCurrentPreset();
    StoreEditorDraft();
    RestoreEditorDraft(activeImage);
    if(!saved)return false;
    break;
   }
  }
  if(cleanEditor.Length==0||EditorSignature()==cleanEditor)return true;
  var answer=AskStudio("저장하지 않은 변경",$"‘{ProfileName.Text}’ 매크로를 저장할까요?",savePrompt:true);
  return answer==MessageBoxResult.No||answer==MessageBoxResult.Yes&&SaveCurrentPreset();
 }
 bool SaveCurrentPreset(int? link = null)
 {
  var job=ReadJob();
  return job!=null && SaveMacro(ProfileName.Text, job, presetStore.Find(editingPresetId), link);
 }

 bool SaveMacro(string inputName, MacroJob job, MacroPreset? existing, int? link = null)
 {
  string name=inputName.Trim();
  if(name.Length is <1 or >80){Notify("매크로 이름을 1~80자로 입력해 주세요",true);return false;}
  if(presetStore.Presets.Any(p=>p!=existing && string.Equals(p.Name,name,StringComparison.OrdinalIgnoreCase)))
  {
   Notify("이미 사용 중인 이름입니다. 다른 이름을 입력해 주세요",true);
   return false;
  }

  if(link is int target && Busy(target)){Notify("실행을 중단한 뒤 변경하세요",true);return false;}
  var preset=existing??new MacroPreset();
  var assignment = link is int number ? SetMouseAssignment(number, preset.Id) : null;
  string oldName=preset.Name;
  var oldJob=preset.Macro;
  var oldTime=preset.Updated;
  preset.Name=name;
  preset.Macro=job;
  preset.Updated=DateTime.Now;
  if(existing==null)presetStore.Presets.Add(preset);
  if(!SavePresetStore())
  {
   assignment?.Invoke();
   if(existing==null)presetStore.Presets.Remove(preset);
   else{preset.Name=oldName;preset.Macro=oldJob;preset.Updated=oldTime;}
   return false;
  }
  editingPresetId=preset.Id;
  ProfileName.Text=name;
  ResetBaseline();
  RefreshPresetCards();
  bool assigned=presetStore.Assignments.Contains(preset.Id);
  Notify(link.HasValue ? $"{link}번 마우스에 저장하고 연결했습니다" :
   assigned ? "매크로 저장 완료 · 다음 실행부터 적용" : "매크로 보관함에 저장했습니다");
  return true;
 }
 int? SuggestedMouseLink() => workspaceNumber > 0 && editingPresetId == null &&
  AssignedJob(workspaceNumber) == null && OriginalSelection(workspaceNumber) == null &&
  !Busy(workspaceNumber) ? workspaceNumber : null;

 void SaveProfile(object sender,RoutedEventArgs e)=>SaveCurrentPreset(SuggestedMouseLink());

 static string MacroType(MacroJob job)=>IsImageEditor(job) ? "이미지 매크로" : "클릭 매크로";

 void ResetNewMacro(bool image)
 {
  LoadEditorKind(new() { ImageEditor = image });
  editingPresetId=null;
  editingStep=null;
  steps.Clear();
  ProfileName.Text=image?"새 이미지 매크로":"새 클릭 매크로";
  editorInterval=0;
  RepeatInterval.Text="0";
  undoSteps.Clear();
  Infinite.IsChecked=false;
  RepeatCount.Text="1";
  PositionBasis.SelectedIndex=0;
  RefreshSteps();
  ResetBaseline();
 }

 void DuplicateProfile(object sender,RoutedEventArgs e)
 {
  var job=ReadJob();
  if(job==null)return;
  string source=ProfileName.Text.Trim();
  string root=(source.Length>65?source[..65]:source)+" 복사본";
  string name=root;
  int suffix=2;
  while(presetStore.Presets.Any(p=>string.Equals(p.Name,name,StringComparison.OrdinalIgnoreCase)))
   name=$"{root} {suffix++}";
  var field=new TextBox{Text=name,MaxLength=80};
  System.Windows.Automation.AutomationProperties.SetName(field,"복사본 이름");
  Form("복사본 저장",field,()=>SaveMacro(field.Text,job,null),applyLabel:"저장").ShowDialog();
 }
 void DeleteProfile(object sender,RoutedEventArgs e)
 {
  var preset=presetStore.Find(editingPresetId);if(preset==null){Notify("보관함에서 삭제할 매크로를 먼저 열어 주세요");return;}
  var ids=Enumerable.Range(1,5).Where(i=>presetStore.Assignments[i-1]==preset.Id).ToArray();
  string linked=ids.Length>0?$"\n마우스 {string.Join(", ",ids)}번에서 적용을 해제합니다.":"";
  if(ids.Any(Busy))linked+="\n이미 시작한 실행은 계속됩니다.";
  if(AskStudio("매크로 삭제",$"‘{preset.Name}’ 매크로를 삭제할까요?{linked}")!=MessageBoxResult.Yes)return;
  DeleteSavedPreset(preset.Id);
 }

 bool DeleteSavedPreset(string id)
 {
  int index=presetStore.Presets.FindIndex(preset=>preset.Id==id);
  if(index<0)return false;
  var removed=presetStore.Presets[index];
  var assignments=(string?[])presetStore.Assignments.Clone();
  presetStore.Delete(id);
  if(!SavePresetStore())
  {
   presetStore.Presets.Insert(index,removed);
   presetStore.Assignments=assignments;
   return false;
  }
  // Keep the draft from the other editor tab available.
  ResetNewMacro(imageEditor);
  RefreshPresetCards();
  Notify("매크로 삭제 완료");
  return true;
 }
 void LoadPreset(MacroPreset preset, bool confirm = true)
 {
  if(recording||(confirm&&!ConfirmEditorChange()))return;
  if(confirm)editorDrafts.Clear();
  LoadEditorKind(preset.Macro);
  editingPresetId=preset.Id;editingStep=null;steps.Clear();steps.AddRange(preset.Macro.Steps.Select(Clone));
  ProfileName.Text=preset.Name;editorInterval=preset.Macro.Interval;RepeatInterval.Text=editorInterval.ToString();undoSteps.Clear();Infinite.IsChecked=preset.Macro.Repeat==0;RepeatCount.Text=Math.Max(1,preset.Macro.Repeat).ToString();
  PositionBasis.SelectedIndex=preset.Macro.PositionMode=="마우스 위치"?1:0;RefreshSteps();ResetBaseline();Notify("매크로 불러옴 · 이름 수정 후 저장하면 이름도 변경됩니다");
 }
 void OpenMacroLibrary(object sender,RoutedEventArgs e)
 {
  if(sender is Button button && !recording && !configuringStep && !workspaceDialog) OpenPresetPicker(button,null);
 }

 void OpenPresetPicker(Button anchor,int? number)
 {
  if(presetPopup?.IsOpen==true){presetPopup.IsOpen=false;return;}
  var search=new TextBox{MinHeight=40,Margin=new(0,0,0,10),ToolTip="매크로 이름 검색"};
  System.Windows.Automation.AutomationProperties.SetName(search,"매크로 검색");
  var list=new ListBox{BorderThickness=new(0),Background=Brushes.Transparent,MaxHeight=280,MinHeight=50};
  ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
  var panel=new StackPanel();panel.Children.Add(new TextBlock{Text=number.HasValue?$"{number}번 마우스에 적용":"매크로 보관함",FontWeight=FontWeights.SemiBold,Margin=new(0,0,0,10)});panel.Children.Add(search);panel.Children.Add(list);
  var popup=new Popup{PlacementTarget=anchor,Placement=PlacementMode.Bottom,StaysOpen=false,AllowsTransparency=true,VerticalOffset=6,HorizontalOffset=0,
   Child=new Border{Background=Brushes.White,BorderBrush=Hex("#DCE3F3"),BorderThickness=new(1),CornerRadius=new(12),Padding=new(14),Width=340,Child=panel}};
  presetPopup=popup;
  void Refill()
  {
   list.Items.Clear();
   if(number.HasValue)list.Items.Add(new ListBoxItem{Content="적용 해제",Tag=""});
   foreach(var p in presetStore.Presets.Where(p=>p.Name.Contains(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)).OrderBy(p=>p.Name))
   {
    var row=new StackPanel();row.Children.Add(new TextBlock{Text=((number.HasValue?presetStore.Assignments[number.Value-1]:editingPresetId)==p.Id?"✓  ":"")+p.Name,TextTrimming=TextTrimming.CharacterEllipsis,FontWeight=FontWeights.SemiBold});
    row.Children.Add(new TextBlock{Text=$"{MacroType(p.Macro)} · {p.Macro.Steps.Count}단계 · {(p.Macro.Repeat==0?"무한 반복":p.Macro.Repeat+"회")} · {p.Macro.PositionMode}",FontSize=11,Foreground=Hex("#8290A8"),Margin=new(0,5,0,0)});
    list.Items.Add(new ListBoxItem{Content=row,Tag=p.Id});
   }
   if(!list.Items.OfType<ListBoxItem>().Any(item=>item.Tag is string { Length: > 0 }))list.Items.Add(new ListBoxItem{Content="저장한 매크로가 없습니다",IsEnabled=false});
  }
  search.TextChanged+=(_,_)=>Refill();Refill();
  list.SelectionChanged+=(_,_)=>
  {
   if(list.SelectedItem is not ListBoxItem item||item.Tag is not string id)return;
   popup.IsOpen=false;
   if(number is int target)AssignPreset(target,id.Length==0?null:id);
   else if(presetStore.Find(id) is { } preset)LoadPreset(preset);
  };
  popup.IsOpen=true;search.Focus();
 }
 bool AssignPreset(int number, string? id)
 {
  if(Busy(number)){Notify("실행을 중단한 뒤 변경하세요",true);return false;}
  if(number==workspaceNumber&&!ConfirmEditorChange())return false;
  var restore=SetMouseAssignment(number,id);
  if(!SavePresetStore()){restore();return false;}
  if(number==workspaceNumber)LoadEditorNumber(number);else RefreshPresetCards();
  UpdatePresetDirty();
  Notify($"마우스 {number} · "+(presetStore.Find(id)?.Name??"적용 해제"));
  return true;
 }

 Action SetMouseAssignment(int number, string? id)
 {
  int index=number-1;
  string? previous=presetStore.Assignments[index];
  var quick=presetStore.QuickClicks[index];
  string? original=presetStore.OriginalSelections[index];
  presetStore.Assignments[index]=id;
  presetStore.OriginalSelections[index]=null;
  presetStore.QuickClicks[index]=null;
  return () =>
  {
   presetStore.Assignments[index]=previous;
   presetStore.QuickClicks[index]=quick;
   presetStore.OriginalSelections[index]=original;
  };
 }

 void OpenMouseLink(object sender, RoutedEventArgs e)
 {
  if (sender is not Button anchor || recording || configuringStep || workspaceDialog || !Commit()) return;
  if (steps.Count == 0) { Notify("연결할 매크로에 동작을 추가해 주세요", true); return; }
  var menu=StyledMenu(anchor);
  bool requiresSave=editingPresetId==null||EditorSignature()!=cleanEditor;
  for(int number=1;number<=5;number++)
  {
   int target=number;
   string? current=presetStore.Assignments[number-1];
   bool linked=current!=null&&current==editingPresetId;
   string name=presetStore.Find(current)?.Name??(OriginalSelection(number) is { } kind?OriginalTitle(kind):"연결 없음");
   var item=new MenuItem { Header=$"{(linked?"✓  ":"")}{number}번 마우스  ·  {name}", IsEnabled=!Busy(number) };
   item.Click+=(_,_)=>LinkCurrentMacro(target, requiresSave);
   menu.Items.Add(item);
  }
  menu.IsOpen=true;
 }

 bool LinkCurrentMacro(int target, bool requiresSave)
 {
  if(Busy(target))return false;
  string? id=editingPresetId;
  string? previous=presetStore.Assignments[target-1];
  if(requiresSave)
  {
   var message=new TextBlock { Text=$"‘{ProfileName.Text.Trim()}’을 {target}번 마우스에 연결합니다.", TextWrapping=TextWrapping.Wrap };
   return Form("매크로 연결",message,()=>SaveCurrentPreset(target),applyLabel:$"저장하고 {target}번에 연결").ShowDialog()==true;
  }
  if(id==null)return false;
  if(previous!=id)
  {
   var restore=SetMouseAssignment(target,id);
   if(!SavePresetStore()){restore();return false;}
  }
  RefreshPresetCards();
  UpdatePresetDirty();
  Notify($"{target}번 마우스에 연결했습니다");
  return true;
 }
}
