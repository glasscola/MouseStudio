using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.Text.Json;
using System.Runtime.InteropServices;
using DPoint=System.Drawing.Point;

namespace MouseLab5;
public partial class StudioWindow:Window
{
 readonly PointerSlot[] slots=Enumerable.Range(1,5).Select(i=>new PointerSlot(i)).ToArray();
 readonly PointerOverlay[] pointers=new PointerOverlay[5];
 readonly Dictionary<int,MacroJob> jobs=[];
 readonly Dictionary<int,bool> paused=[];
 readonly List<MacroStep> steps=[];



 readonly DispatcherTimer clock=new(){Interval=TimeSpan.FromMilliseconds(16)};
 readonly Stopwatch time=Stopwatch.StartNew();
 nint hwnd;
 int selected=1,mode=1,hotkeyConflicts;bool inputHookAdded;bool binding,closed,manualUsed;
 readonly PointerBank bank=new();
 readonly MacroStep[] memories=new MacroStep[5];
 readonly bool[] positioned=new bool[5];
 Native.Pt lastPhysical;long lastRemember;
 MacroStep? editingStep;
 string DataPath=>Path.Combine(SettingsDirectory,"매크로 보관함.json");
 public StudioWindow()
 {
  for(int i=0;i<5;i++){memories[i]=new MacroStep{X=bank.Positions[i].X,Y=bank.Positions[i].Y,UseMousePosition=true};Routing.Capture(memories[i],bank.Positions[i].X,bank.Positions[i].Y);}
  InitializeComponent();
  MacroPage.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent,
   new TextChangedEventHandler((_,_)=>{if(!binding)editorDirtyCheckPending=true;}));
  MacroPage.AddHandler(System.Windows.Controls.Primitives.Selector.SelectionChangedEvent,
   new SelectionChangedEventHandler((_,_)=>{if(!binding)editorDirtyCheckPending=true;}));
  var launchWorkArea=System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
  LoadPresetStore();BuildWorkspace();BuildHelp();
  for(int i=0;i<5;i++){pointers[i]=new PointerOverlay(i+1,Palette.Colors[i]);pointers[i].Prepare();slots[i].Screen=bank.Positions[i];}
  SourceInitialized+=(_,_)=>{FitWindowToWorkArea(this,launchWorkArea);RegisterInput();};
  Activated+=(_,_)=>{if(!workspaceDialog&&hwnd!=0&&hotkeyConflicts>0){for(int id=100;id<=405;id++)Native.UnregisterHotKey(hwnd,id);RegisterInput();}};
  Loaded+=(_,_)=>{FitWindowToWorkArea(this,launchWorkArea);SelectPointer(1,false);SetMode(presetStore.PointerMode,false);clock.Start();};
  Deactivated+=(_,_)=>{foreach(var pointer in mouseTest)pointer.Held=0;PaintMouseTest();};
  MouseTestCanvas.SizeChanged+=(_,_)=>PaintMouseTest();
  Closing+=(_,e)=>{if(!closed&&!ConfirmEditorChange())e.Cancel=true;};
  clock.Tick+=(_,_)=>Tick();Closed+=(_,_)=>Cleanup();
 }
 static Brush Hex(string s)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(s));
 static TextBlock Text(string text,double size=14,string color="#202B40")=>new(){Text=text,FontSize=size,Foreground=Hex(color),VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
 Button MakeButton(string label,Action action,bool primary=false)
 {
  var b=new Button{Content=label,Style=(Style)FindResource(primary?"Primary":typeof(Button)),MinHeight=42};b.Click+=(_,_)=>action();return b;
 }
 void BuildHelp()
 {
  string[] titles=["① 번호 선택과 직접 조종","② 마우스 등록","③ 매크로 작업","④ 번호별 실행 상태"];
  string[] descriptions=[
   "왼쪽 번호를 누르면 해당 마우스의 설정이 열립니다. 직접 조종 버튼이나 Ctrl+번호로 조종할 마우스를 바꿀 수 있습니다.",
   "마우스 등록을 누른 다음, 등록할 마우스로 화면에 나타난 영역을 클릭하세요. 장치별 입력 확인에서 각 번호의 이동, 버튼과 휠을 확인할 수 있습니다.",
   "마우스를 고르고 새 매크로를 만든 뒤 저장하고 연결하세요. 이미지 카드에서는 행동 추가로 동작을 붙입니다. 연결한 매크로는 왼쪽 목록에서 실행합니다.",
   "게임 창 보호에서 제외할 앱을 지정합니다. 번호별 중지는 선택한 작업을, 상단의 전체 중지는 모든 자동 작업을 멈춥니다."];
  for(int i=0;i<titles.Length;i++){var p=new StackPanel{Margin=new(10,4,8,26)};p.Children.Add(new TextBlock{Text=titles[i],FontSize=18,FontWeight=FontWeights.SemiBold,Foreground=Hex("#344BC1")});p.Children.Add(new TextBlock{Text=descriptions[i],TextWrapping=TextWrapping.Wrap,FontSize=14,LineHeight=25,Foreground=Hex("#7B879D"),Margin=new(0,12,0,0)});HelpText.Children.Add(p);}
 }
 void Notify(string message,bool error=false){Status.Text=message+(hotkeyConflicts>0?$" · 단축키 {hotkeyConflicts}개 중복":"");Status.ToolTip=Status.Text;Status.MaxWidth=330;Status.TextTrimming=TextTrimming.CharacterEllipsis;Status.Foreground=Hex(error?"#D85B6C":"#62718A");}
 void DragHeader(object sender,MouseButtonEventArgs e){if(e.ChangedButton==MouseButton.Left&&e.Source is not Button)try{DragMove();}catch{}}
 void Minimize(object sender,RoutedEventArgs e)=>WindowState=WindowState.Minimized;
 void Exit(object sender,RoutedEventArgs e)=>Close();
 void Help(object sender,RoutedEventArgs e)=>HelpLayer.Visibility=HelpLayer.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;
}
