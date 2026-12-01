using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using DPoint=System.Drawing.Point;

namespace MouseLab5;

public partial class StudioWindow
{
 void RefreshSteps(int index=0)
 {
  editorDirtyCheckPending=true;
  RefreshMacroEditorChrome();
  binding = true;
  StepList.Items.Clear();
  editingStep = null;
  var items = new List<ListBoxItem>();
  if (imageEditor) RenderImageSteps(items);
  else
   for (int i = 0; i < steps.Count; i++)
    items.Add(AddEditorRow(steps[i], ClickStepRow(steps[i], i)));
  EmptyEditor.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
  EmptyEditor.Text = imageEditor ? "이미지 선택을 눌러 첫 대상을 추가하세요" : "왼쪽에서 첫 동작을 추가하거나 녹화하세요";
  ImageCaptureButton.Content = items.Count > 0 ? "＋ 다음 이미지 선택" : "＋ 이미지 선택";
  RepeatRangeButton.IsEnabled = items.Count > 0;
  UndoEditButton.IsEnabled = undoSteps.Count > 0;
  SaveMacroButton.IsEnabled = steps.Count > 0;
  binding = false;
  var selectedItem = index >= 0 && index < steps.Count ? items.FirstOrDefault(item => item.Tag == steps[index]) : null;
  StepList.SelectedItem = selectedItem ?? items.FirstOrDefault();
  StepEditorCard.Visibility = editingStep != null ? Visibility.Visible : Visibility.Collapsed;
  if (selectedItem != null) StepList.ScrollIntoView(selectedItem);
  RefreshNumberControls();
 }

 ListBoxItem AddEditorRow(MacroStep step, FrameworkElement content)
 {
  var item = new ListBoxItem { Tag = step, Content = content, Margin = new Thickness(0, 0, 0, 3) };
  StepList.Items.Add(item);
  return item;
 }

 Grid ClickStepRow(MacroStep step, int index)
 {
  var row = new Grid { MinHeight = 26 };
  foreach (var width in new[] { new GridLength(34), new GridLength(1, GridUnitType.Star), new GridLength(43), new GridLength(63) })
   row.ColumnDefinitions.Add(new() { Width = width });
  string label = step.Action is "클릭" or "우클릭" or "가운데 클릭" or "더블 클릭" ? ClickLabel(step) : step.Action;
  if (step.Action is "키 입력" or "딜레이" or "대기") label = Describe(step);
  else if (step.Action == "문자 입력") label += " · " + step.InputText;
  else if (step.Action is "이동" or "드래그" or "클릭" or "우클릭" or "더블 클릭")
   label += step.UseMousePosition ? " · 포인터 위치" : $" · ({step.X}, {step.Y})";
  if (step.RepeatGroupId != null) label = StepTitle(index) + " · " + label;
  string[] cells = [(index+1).ToString("00"), label, $"{Math.Max(1, step.ActionRepeat)}회", $"{Seconds(step.DelayBefore)}초"];
  for (int i = 0; i < cells.Length; i++)
  {
   var cell = new TextBlock { Text = cells[i], VerticalAlignment = VerticalAlignment.Center,
    TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = cells[i] };
   Grid.SetColumn(cell, i);
   row.Children.Add(cell);
  }
  return row;
 }

 string StepTitle(int index)
 {
  var step=steps[index];
  if(step.RepeatGroupId!=null)
  {
   bool first=index==0||steps[index-1].RepeatGroupId!=step.RepeatGroupId;
   bool last=index==steps.Count-1||steps[index+1].RepeatGroupId!=step.RepeatGroupId;
   if(first)return $"반복 {step.RepeatGroupCount}회 {(last ? "·" : "시작 ·")} {step.Action}";
   if(last)return $"반복 끝 · {step.Action}";
  }
  return step.Action;
 }
 static string Describe(MacroStep step)
 {
  if(MacroJob.IsImage(step))return string.IsNullOrWhiteSpace(step.TemplateName)?"등록한 이미지":step.TemplateName;
  return step.Action switch
  {
   "딜레이" or "대기" => $"{Seconds(step.Value)}초 기다리기",
   "키 입력" => string.Join(" + ",step.Keys.Select(KeyInterop.KeyFromVirtualKey)),
   "문자 입력" => step.InputText,
   "찾은 위치 클릭" => $"그림의 위치를 {step.Button} 클릭",
   "스크롤" => $"{(step.Value<0?"아래로":"위로")} {Math.Abs(step.Value/120d):0.##}칸",
   _ => string.IsNullOrEmpty(step.TargetTitle)?$"위치 {step.X}, {step.Y}":step.TargetTitle
  };
 }
 bool Commit()
 {
  if(binding||editingStep==null)return true;
  if(!int.TryParse(EditX.Text,out int x)||!int.TryParse(EditY.Text,out int y)||!int.TryParse(EditValue.Text,out int value)||
     !int.TryParse(EditEndX.Text,out int ex)||!int.TryParse(EditEndY.Text,out int ey)||
     !TryDelaySeconds(DelayBefore.Text,out int before)||!TryDelaySeconds(DelayAfter.Text,out int after)||
     !int.TryParse(EditActionRepeat.Text,out int repeat)||repeat is <1 or >100000||(editingStep.Action!="스크롤"&&value<0))
  {Notify("대기 시간은 0~86,400초, 동작 반복은 1~100,000회로 입력해 주세요",true);return false;}
  if(editingStep.X!=x||editingStep.Y!=y){editingStep.UseMousePosition=false;Routing.Capture(editingStep,x,y,true);}
  editingStep.X=x;editingStep.Y=y;editingStep.Value=value;editingStep.EndX=ex;editingStep.EndY=ey;
  editingStep.DelayBefore=before;editingStep.DelayAfter=after;editingStep.ActionRepeat=repeat;
  if (!imageEditor && StepList.SelectedItem is ListBoxItem item && item.Tag == editingStep)
   item.Content = ClickStepRow(editingStep, steps.IndexOf(editingStep));
  editorDirtyCheckPending = true;
  return true;
 }
 void CommitEditor(object sender,RoutedEventArgs e)=>Commit();
 void FillEditor()
 {
  if(editingStep==null)return;binding=true;var a=editingStep;
  bool image=MacroJob.IsImage(a), found=a.Action=="찾은 위치 클릭", keys=a.Action is "키 입력" or "문자 입력";
  bool advanced=image||found||keys||!string.IsNullOrEmpty(a.RecordedKind);
  EditKind.Visibility=advanced?Visibility.Collapsed:Visibility.Visible;
  EditKind.SelectedIndex=Enumerable.Range(0,EditKind.Items.Count).FirstOrDefault(i=>((ComboBoxItem)EditKind.Items[i]).Content.ToString()==a.Action);
  EditX.Text=a.X.ToString();EditY.Text=a.Y.ToString();EditValue.Text=a.Value.ToString();EditEndX.Text=a.EndX.ToString();EditEndY.Text=a.EndY.ToString();DelayBefore.Text=Seconds(a.DelayBefore);DelayAfter.Text=Seconds(a.DelayAfter);EditActionRepeat.Text=Math.Max(1,a.ActionRepeat).ToString();
  ButtonFields.Visibility=found||a.Action is "클릭" or "더블 클릭" or "우클릭" or "가운데 클릭" or "누르기" or "드래그"?Visibility.Visible:Visibility.Collapsed;ButtonChoice.IsEnabled=a.Action is not "우클릭" and not "가운데 클릭";ButtonChoice.SelectedIndex=a.Action=="우클릭"||a.Button=="오른쪽"?1:a.Action=="가운데 클릭"||a.Button=="가운데"?2:0;
  bool delay=a.Action is "대기" or "딜레이";
  PositionFields.Visibility=advanced||delay?Visibility.Collapsed:Visibility.Visible;EndFields.Visibility=a.Action=="드래그"?Visibility.Visible:Visibility.Collapsed;ValueFields.Visibility=a.Action is "이동" or "드래그" or "누르기" or "대기" or "딜레이" or "스크롤" or "이미지 기다리기" or "이미지 사라짐"?Visibility.Visible:Visibility.Collapsed;
  StepTargetButton.Visibility=found||delay?Visibility.Collapsed:Visibility.Visible;
  StepTargetButton.Content=image?"이미지 설정":a.Action=="키 입력"?"키 바꾸기":a.Action=="문자 입력"?"글자 바꾸기":"위치 다시 지정";
  PreviewButton.Content=image?"지금 찾아보기":"이 동작 시험";
  SelectedActionTitle.Text=StepTitle(steps.IndexOf(a));
  EditorImagePreview.Source=image?DecodePreview(a.Template):null;
  EditorImagePreview.Visibility=image?Visibility.Visible:Visibility.Collapsed;
  ImageCommands.Visibility=image&&a.DesktopSearch?Visibility.Visible:Visibility.Collapsed;

  MemoryButton.Visibility=advanced||delay?Visibility.Collapsed:Visibility.Visible;
  ValueLabel.Text=image?"최대 대기 (ms)":a.Action=="스크롤"?"휠 변화량 (120 = 한 칸)":a.Action=="이동"?"이동 시간 (ms)":a.Action is "누르기" or "드래그"?"누름 / 드래그 시간 (ms)":"딜레이 시간 (ms)";binding=false;
 }
 void SelectStep(object sender,SelectionChangedEventArgs e)
 {
  if (binding || StepList.SelectedItem is not ListBoxItem { Tag: MacroStep step }) return;
  if (!Commit())
  {
   binding = true;
   StepList.SelectedItem = e.RemovedItems.OfType<ListBoxItem>().FirstOrDefault(item => item.Tag == editingStep);
   binding = false;
   return;
  }
  editingStep = step;
  StepEditorCard.Visibility = Visibility.Visible;
  EditorSettingsTabs.SelectedIndex = 0;
  FillEditor();
 }
 void ChangeButton(object sender,SelectionChangedEventArgs e){if(!binding&&editingStep!=null&&ButtonChoice.SelectedIndex>=0){editingStep.Button=((ComboBoxItem)ButtonChoice.SelectedItem).Content.ToString()!;CommitEditor(sender,e);}}
 void ChangeKind(object sender,SelectionChangedEventArgs e){if(binding||editingStep==null||EditKind.SelectedIndex<0)return;editingStep.Action=((ComboBoxItem)EditKind.SelectedItem).Content.ToString()!;if(editingStep.Action=="우클릭")editingStep.Button="오른쪽";else if(editingStep.Action=="가운데 클릭")editingStep.Button="가운데";if(editingStep.Action=="스크롤")editingStep.Value=120;else if(editingStep.Action is "이동" or "드래그" or "누르기" or "딜레이")editingStep.Value=Math.Max(300,editingStep.Value);FillEditor();CommitEditor(sender,e);}
 void UpStep(object s,RoutedEventArgs e)=>MoveStep(-1);
 void DownStep(object s,RoutedEventArgs e)=>MoveStep(1);
 void MoveStep(int delta)
 {
  if (!Commit() || editingStep == null) return;
  if (imageEditor) { MoveImageRow(delta); return; }
  int i=steps.IndexOf(editingStep),j=i+delta;
  if(i<0||j<0||j>=steps.Count)return;
  if(steps[i].RepeatGroupId!=steps[j].RepeatGroupId){Notify("반복 묶음의 경계를 넘겨 옮기려면 먼저 묶음을 해제하세요",true);return;}
  RememberSteps();(steps[i],steps[j])=(steps[j],steps[i]);RefreshSteps(j);
 }
 static MacroStep Clone(MacroStep a)=>a.Copy();
 void DuplicateStep(object s,RoutedEventArgs e)
 {
  if(!Commit()||editingStep==null)return;
  int index=steps.IndexOf(editingStep);
  int end=imageEditor&&MacroJob.IsImage(editingStep)?ImageCardEnd(index):index+1;
  RememberSteps();steps.InsertRange(end,steps.GetRange(index,end-index).Select(Clone).ToList());RefreshSteps(end);
 }
 void DeleteStep(object s,RoutedEventArgs e)
 {
  if(!Commit()||editingStep==null)return;
  int index=steps.IndexOf(editingStep);
  int end=imageEditor&&MacroJob.IsImage(editingStep)?ImageCardEnd(index):index+1;
  if(end-index>1&&AskStudio("이미지 삭제","이미지와 연결된 행동을 함께 삭제할까요?")!=MessageBoxResult.Yes)return;
  RememberSteps();editingStep=actionPickerCard=null;steps.RemoveRange(index,end-index);RefreshSteps(Math.Max(0,index-1));
 }
 void UsePosition(object s,RoutedEventArgs e)
 {
  if(editingStep==null||!Commit())return;
  var memory=memories[TargetSlot.SelectedIndex];
  var action=Clone(editingStep);
  int dx=action.EndX-action.X,dy=action.EndY-action.Y;
  if(!Routing.CaptureClient(action,(nint)memory.TargetHandle,memory.ClientX,memory.ClientY))
  {Notify("먼저 해당 마우스를 직접 움직여 위치를 지정해 주세요",true);return;}
  int index=steps.IndexOf(editingStep);
  RememberSteps();
  action.EndX=action.X+dx;action.EndY=action.Y+dy;action.UseMousePosition=true;
  action.PreviewImage="";
  steps[index]=editingStep=action;FillEditor();RefreshSteps(index);
 }
 void RepeatChanged(object s,RoutedEventArgs e){if(RepeatCount!=null)RepeatCount.IsEnabled=Infinite.IsChecked!=true;editorDirtyCheckPending=true;}
 MacroJob? ReadJob()
 {
  if(!Commit())return null;if(!int.TryParse(RepeatInterval.Text,out editorInterval)||editorInterval<0){Notify("전체 반복 간격을 밀리초로 입력해 주세요",true);return null;}if(steps.Count==0){Notify("실행할 동작을 추가해 주세요",true);return null;}
  if(!MacroJob.TryRepeat(Infinite.IsChecked==true,RepeatCount.Text,out int repeat)){Notify("반복 횟수는 1~100000으로 입력해 주세요",true);return null;}
  if(!MacroPreparation.ExpandGroups(new MacroJob { Steps=steps },out string error,validateOnly:true)){Notify(error,true);return null;}
  return new(){Steps=steps.Select(Clone).ToList(),Repeat=repeat,Interval=editorInterval,PositionMode=PositionBasis.SelectedIndex==1?"마우스 위치":"저장한 위치",
   ImageEditor=imageEditor,ImageTabs=[..imageTaskNames]};
 }
 void RunMacro(object sender,RoutedEventArgs e) => RunAssignedNumber(workspaceNumber);
}
