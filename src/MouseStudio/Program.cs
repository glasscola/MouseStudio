global using System;
global using System.Linq;
global using System.IO;
global using System.Collections.Generic;
global using System.Diagnostics;
global using System.Threading;
namespace MouseLab5;
internal static class Palette
{
 internal static readonly System.Drawing.Color[] Colors=[System.Drawing.Color.FromArgb(239,68,68),System.Drawing.Color.FromArgb(249,143,44),System.Drawing.Color.FromArgb(210,164,0),System.Drawing.Color.FromArgb(34,166,107),System.Drawing.Color.FromArgb(79,111,246)];
}
internal static class Program
{
 [STAThread]static void Main(string[] args)
 {
  if(args.Length==2&&args[0]=="--capture-worker"&&int.TryParse(args[1],out int parent)){WindowCapture.RunWorker(parent);return;}
  if(args.Length==2&&args[0]=="--verify-repeats"){RepeatVerification.Run(args[1]);return;}
  if(args.Length>=2&&args[0]=="--verify-soak")
  {
   int seconds=args.Length==3&&int.TryParse(args[2],out int duration)?Math.Clamp(duration,30,3600):120;
   SoakVerification.Run(args[1],seconds);return;
  }
  if(args.Length==2&&args[0]=="--verify-desktop"){DesktopVerification.Verify(args[1]);return;}
  if(args.Length==2&&args[0]=="--verify-original"){OriginalBridgeVerification.Run(args[1]);return;}
  if(args.Length==2&&args[0]=="--visible-test-target"){DesktopVerification.RunFixture(args[1]);return;}
  if(args.Length==1&&args[0]=="--verify-window")
  {
   var fixture=new System.Windows.Application();
   fixture.Run(new StudioWindow());
   return;
  }
  if(args.Length==2&&args[0]=="--verify-ui"){StudioWindow.VerifyInterface(args[1]);return;}
  if(args.Length is 2 or 3&&args[0]=="--verify-independent-mouse")
  {IndependentMouseVerification.Run(args[1],args.Length==3?args[2]:null);return;}
  if(args.Length==3&&args[0]=="--verify-independent-live")
  {IndependentMouseVerification.RunLive(args[1],args[2]);return;}
  if(args.Length is 2 or 3&&args[0]=="--verify-driver-package")
  {IndependentMouseVerification.VerifyPackage(args[1],args.Length==3?args[2]:null);return;}
  if(args.Length==2&&args[0] is "--verify" or "--receiver" or "--record-area"){System.Windows.Forms.Application.Run(new Verification(args[0]!="--verify",args[1]){Opacity=args[0]=="--record-area"?1:0,ShowInTaskbar=args[0]=="--record-area"});return;}
  try
  {
   using var mutex=new Mutex(false,@"Local\MouseStudio.Next3");
   if(!AcquireDesktop(mutex))return;
   try
   {
    System.Windows.Forms.Application.EnableVisualStyles();
    var app=new System.Windows.Application();
    app.Run(new StudioWindow());
   }
   finally { mutex.ReleaseMutex(); }
  }
  catch(Exception error)
  {
   string? log=WriteFailureLog(error);
   string detail=log==null?error.Message:$"{error.Message}\n\n오류 기록은 다음 파일에 저장했습니다.\n{log}";
   System.Windows.MessageBox.Show(detail,"멀티 마우스 매크로 실행 오류",System.Windows.MessageBoxButton.OK,System.Windows.MessageBoxImage.Error);
   Environment.ExitCode=1;
  }
 }

 static bool AcquireDesktop(Mutex mutex)
 {
  for(int attempt=0;attempt<30;attempt++)
  {
   try { if(mutex.WaitOne(100))return true; }
   catch(AbandonedMutexException) { return true; }
   var hwnd=Native.FindWindow(null,"멀티 마우스 매크로");
   if(hwnd==0)hwnd=Native.FindWindow(null,"Mouse Studio");
   if(hwnd!=0&&Native.PostMessage(hwnd,Native.ActivateMain,0,0))return false;
  }
  throw new InvalidOperationException("이전에 실행한 멀티 마우스 매크로가 응답하지 않습니다. 해당 창을 닫고 다시 실행해 주세요.");
 }

 internal static void WriteMacroFailureLog(int mouse, int step, long cycle, string status)
 {
  try
  {
   var directory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MouseStudio");
   Directory.CreateDirectory(directory);
   File.WriteAllText(Path.Combine(directory,$"마우스 {mouse} 최근 실행 오류.txt"),
       $"{DateTimeOffset.Now:O}{Environment.NewLine}{cycle}회차 · {step}번 동작{Environment.NewLine}{status}");
  }
  catch(Exception error) when(error is IOException or UnauthorizedAccessException) { }
 }

 internal static string? WriteFailureLog(Exception error)
 {
  try
  {
   var directory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MouseStudio");
   Directory.CreateDirectory(directory);
   var log=Path.Combine(directory,"last-error.txt");
   File.WriteAllText(log,$"{DateTimeOffset.Now:O}\n{error}");
   return log;
  }
  catch(Exception failure) when(failure is IOException or UnauthorizedAccessException){return null;}
 }
}
