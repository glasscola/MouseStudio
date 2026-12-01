using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
#if MOUSESTUDIO
using InputPicker = MouseLab5.InputPicker;
#endif

namespace LoopDesk {
public sealed class Step {
    internal IntPtr CapturedWindow;
    internal int CapturedClientX, CapturedClientY;
    public string Kind {get;set;}
    public int X {get;set;} public int Y {get;set;}
    public int Code {get;set;} public int Scan {get;set;} public bool Extended {get;set;}
    public int Delay {get;set;} public int Timeout {get;set;}
    public int RepeatCount {get;set;}
    public List<Step> Children {get;set;}
    public int EffectiveRepeats {get{return Math.Max(1,RepeatCount);}}
    public bool RandomDelay {get;set;}
    public int RandomMin {get;set;} public int RandomMax {get;set;}
    public int RandomDirection {get;set;}
    public bool RandomWhileHeld {get;set;}
    public int[] Modifiers {get;set;}
    public int HoldMs {get;set;}
    public bool CurrentPointer {get;set;}
    public bool DoubleClick {get;set;}
    public int SearchLeft {get;set;} public int SearchTop {get;set;}
    public int SearchWidth {get;set;} public int SearchHeight {get;set;}
    public int Then {get;set;} public int Else {get;set;}
    public string Value {get;set;} public bool Skip {get;set;}
    public Step() { Kind="Wait"; Value=""; Timeout=5000; }
    public Step Copy() {var copy=(Step)MemberwiseClone();if(Children!=null)copy.Children=Children.Select(c=>c.Copy()).ToList();return copy;}
    public string Label { get { string[] names={"대기","마우스 이동","버튼 누름","버튼 뗌","휠 스크롤","가로 스크롤","키 누름","키 뗌","문장 입력","지정한 곳 클릭","버튼 그림으로 찾기","색상 기다리기","글자 기다리기","버튼 선택","다른 매크로 실행","조건에 따라 이동","입력칸 선택","키 입력","마우스 클릭","동작 묶음","다음 창 기다리기"};
        int i=Array.IndexOf(Kinds,Kind); return i<0?Kind:names[i]; } }
    public static readonly string[] Kinds={"Wait","Move","Down","Up","Wheel","HWheel","KeyDown","KeyUp","Text","Click","Image","Pixel","OCR","Element","Macro","Jump","ElementText","KeyTap","MouseTap","Group","WaitWindow"};
    public string Detail {get {
        if (Kind=="Group")return (Children==null?0:Children.Count)+"개 동작";
        if (Kind=="KeyTap") return String.Join("+",(Modifiers??new int[0]).Select(k=>InputPicker.KeyName(k,false)).Concat(new[]{InputPicker.KeyName(Code,Extended)}))+
            (HoldMs>0?" · "+(HoldMs/1000m)+"초":" · 한 번");
        if (Kind=="MouseTap") return new[]{"","왼쪽","오른쪽","휠","뒤로","앞으로"}[Math.Max(0,Math.Min(5,Code))]+(DoubleClick?" 더블클릭":" 클릭")+
            (CurrentPointer?" · 현재 커서":" · ("+X+", "+Y+")");
        if (Kind=="Wheel" && CurrentPointer) return "휠 "+(Code>0?"위로 ":"아래로 ")+Math.Abs((long)Code)/120+"칸";
        if (Kind=="KeyDown" || Kind=="KeyUp") return System.Windows.Input.KeyInterop.KeyFromVirtualKey(Code).ToString();
        if (Kind=="Move" || Kind=="Down" || Kind=="Up" || Kind=="Wheel" || Kind=="HWheel" || Kind=="Click" || Kind=="Pixel") return "("+X+", "+Y+")"+(Code==0?"":"  ·  "+Code)+(String.IsNullOrEmpty(Value)?"":"  ·  "+Value);
        if (Kind=="Jump") return Then+"번으로 이동";
        return Value;
    }}
}
public sealed class Macro {
    public string Id {get;set;} public string Name {get;set;}
    public List<Step> Steps {get;set;}
    public string[] Keys {get;set;}
    public int Repeats {get;set;} public int Interval {get;set;} public double Speed {get;set;}
    public string Input {get;set;} public bool Paths {get;set;}
    public bool WindowCoords {get;set;} public string Process {get;set;}
    public bool FollowFocus {get;set;}
    public bool WeekdaysOnly {get;set;}
    public int ScheduleGrace {get;set;}
    public string LastReservation {get;set;}
    public string Schedule {get;set;} public string Csv {get;set;}
    public string Display {get {return Name;}}
    public Macro() {Id=Guid.NewGuid().ToString("N");Name="새 매크로";Steps=new List<Step>();Keys=new string[4];Repeats=1;Speed=1;Input="Both";Paths=true;Process="";Schedule="";Csv="";}
}
internal static class Native {
    [StructLayout(LayoutKind.Sequential)] internal struct Point { public int X,Y; }
    [StructLayout(LayoutKind.Sequential)] internal struct Rect { public int L,T,R,B; }
    [StructLayout(LayoutKind.Sequential)] internal struct MouseHook { public Point Pos; public uint Data,Flags,Time; public UIntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] internal struct KeyHook { public uint Vk,Scan,Flags,Time; public UIntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] internal struct MouseInput {public int X,Y;public uint Data,Flags,Time;public UIntPtr Extra;}
    [StructLayout(LayoutKind.Sequential)] internal struct KeyInput {public ushort Vk,Scan;public uint Flags,Time;public UIntPtr Extra;}
    [StructLayout(LayoutKind.Explicit)] internal struct Union { [FieldOffset(0)] public MouseInput M; [FieldOffset(0)] public KeyInput K; }
    [StructLayout(LayoutKind.Sequential)] internal struct Input { public uint Type;public Union Data; }
    [DllImport("user32")] internal static extern int GetWindowLong(IntPtr h,int index);
    [DllImport("user32")] internal static extern int SetWindowLong(IntPtr h,int index,int value);
    internal delegate IntPtr Hook(int code,IntPtr message,IntPtr data);
    [DllImport("user32",SetLastError=true)] internal static extern IntPtr SetWindowsHookEx(int id,Hook cb,IntPtr module,uint thread);
    [DllImport("user32")] internal static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32")] internal static extern IntPtr CallNextHookEx(IntPtr h,int code,IntPtr w,IntPtr l);
    [DllImport("kernel32",CharSet=CharSet.Unicode)] internal static extern IntPtr GetModuleHandle(string n);
    [DllImport("user32",SetLastError=true)] internal static extern bool RegisterHotKey(IntPtr h,int id,uint mod,uint vk);
    [DllImport("user32")] internal static extern bool UnregisterHotKey(IntPtr h,int id);
    [DllImport("user32")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] internal static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32")] internal static extern IntPtr GetAncestor(IntPtr h,uint flags);
    [DllImport("user32")] internal static extern bool IsIconic(IntPtr h);
    [DllImport("user32")] internal static extern bool GetClientRect(IntPtr h,out Rect r);
    [DllImport("user32")] internal static extern bool ScreenToClient(IntPtr h,ref Point p);
    [DllImport("user32")] internal static extern bool ClientToScreen(IntPtr h,ref Point p);
    [DllImport("user32")] internal static extern bool GetCursorPos(out Point p);
    [DllImport("user32")] internal static extern int GetSystemMetrics(int id);
    [DllImport("user32")] internal static extern short GetAsyncKeyState(int key);
    [DllImport("user32")] internal static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
    [DllImport("user32",SetLastError=true)] static extern uint SendInput(uint n,Input[] input,int size);
    internal static string App(IntPtr h) {
        uint pid; GetWindowThreadProcessId(h,out pid);
        try { using(var p=Process.GetProcessById((int)pid)) return p.ProcessName; } catch {return "";}
    }
    internal static Rectangle Screen {get {return new Rectangle(GetSystemMetrics(76),GetSystemMetrics(77),GetSystemMetrics(78),GetSystemMetrics(79));}}
    internal static Rectangle Client(IntPtr h) {
        Rect r; var p=new Point();
        if(!GetClientRect(h,out r) || !ClientToScreen(h,ref p) || IsIconic(h) || r.R<=0 || r.B<=0) throw new InvalidOperationException("대상 창의 위치를 확인할 수 없습니다.");
        return new Rectangle(p.X,p.Y,r.R,r.B);
    }
    internal static void Mouse(uint f,int d,int x,int y) {
        var u=new Input(); u.Data.M.Flags=f;u.Data.M.Data=unchecked((uint)d);u.Data.M.X=x;u.Data.M.Y=y; Send(u);
    }
    internal static void Move(int x,int y) {
        var r=Screen;
        if(!r.Contains(x,y)) throw new InvalidOperationException("클릭 위치가 현재 화면 밖에 있습니다.");
        Mouse(0xC001,0,(int)(((long)(x-r.X)*65536+32768)/r.Width),(int)(((long)(y-r.Y)*65536+32768)/r.Height));
    }
    internal static void Key(Step s,bool up) {
        var u=new Input();u.Type=1;
        u.Data.K.Vk=(ushort)(s.Scan>0?0:s.Code);u.Data.K.Scan=(ushort)s.Scan;
        u.Data.K.Flags=(uint)((s.Scan>0?8:0)|(s.Extended?1:0)|(up?2:0));Send(u);
    }
    internal static void Char(char c) {
        var u=new Input();u.Type=1;u.Data.K.Scan=c;u.Data.K.Flags=4; Send(u);u.Data.K.Flags=6;Send(u);
    }
    static void Send(Input u) {
        if(SendInput(1,new[]{u},Marshal.SizeOf(typeof(Input)))!=1) throw new InvalidOperationException("Windows에서 입력을 전달하지 못했습니다. 대상 앱의 권한이나 상태를 확인하세요.");
    }
    internal static uint MouseFlag(int code,bool up) { return (uint)((code==1?2:code==2?8:code==3?32:128) << (up?1:0)); }
    internal static int MouseData(int code) {return code>=4?code-3:0;}
}
internal sealed class Recorder : IDisposable {
    readonly Native.Hook mouse,key;
    IntPtr mh,kh; readonly Stopwatch clock=new Stopwatch(); long last;
    readonly HashSet<int> buttons=new HashSet<int>(), keys=new HashSet<int>();
    readonly Macro macro; readonly IntPtr own; readonly Func<int,bool> isStop;
    IntPtr window;
    readonly bool scoped, captureTargets;
    readonly Dictionary<int,IntPtr> mouseTargets=new Dictionary<int,IntPtr>(), keyTargets=new Dictionary<int,IntPtr>();
    internal readonly List<Step> Steps=new List<Step>();
    internal Recorder(Macro m,IntPtr target,IntPtr ownWindow,Func<int,bool> stop,bool captureTargets=false) {
        this.captureTargets=captureTargets;
        macro=m;own=ownWindow;isStop=stop;mouse=Mouse;key=Key;
        scoped=m.WindowCoords || !String.IsNullOrWhiteSpace(m.Process);
        if(scoped)AcceptWindow(target,true);
        try {
            if(m.Input!="Keyboard") mh=Install(14,mouse);
            // Observe the stop shortcut even for mouse-only recordings.
            kh=Install(13,key);
            clock.Start();
        } catch {Dispose();throw;}
    }
    bool AcceptWindow(IntPtr candidate,bool canBind) {
        if(candidate==own && own!=IntPtr.Zero)return false;
        if(!scoped)return true;
        if(candidate==IntPtr.Zero)return false;
        if(window!=IntPtr.Zero)return candidate==window;
        if(!canBind || (!String.IsNullOrWhiteSpace(macro.Process) &&
            !String.Equals(Native.App(candidate),macro.Process,StringComparison.OrdinalIgnoreCase)))return false;
        if(macro.WindowCoords) {
            try {Native.Client(candidate);}
            catch(InvalidOperationException) {return false;}
        }
        window=candidate;
        return true;
    }
    bool CaptureTarget(Step step,IntPtr target,bool keyboard) {
        if(!captureTargets)return true;
        uint pid;
        if(target==IntPtr.Zero || Native.GetWindowThreadProcessId(target,out pid)==0 || pid==(uint)ProcessId)return false;
        var point=new Native.Point();
        if(!keyboard) {
            point.X=step.X;point.Y=step.Y;
            if(!Native.ScreenToClient(target,ref point))return false;
        }
        step.CapturedWindow=target;
        step.CapturedClientX=point.X;
        step.CapturedClientY=point.Y;
        return true;
    }
    static readonly int ProcessId=GetProcessId();
    static int GetProcessId(){using(var process=Process.GetCurrentProcess())return process.Id;}
    static IntPtr Install(int id,Native.Hook callback) {
        var h=Native.SetWindowsHookEx(id,callback,Native.GetModuleHandle(null),0);
        if(h==IntPtr.Zero) throw new Win32Exception();return h;
    }
    void Add(Step s) {
        if(Steps.Count>=200000) return;
        long now=clock.ElapsedMilliseconds;
        s.Delay=Steps.Count==0?0:(int)Math.Min(86400000,now-last);last=now;Steps.Add(s);
    }
    IntPtr Mouse(int n,IntPtr w,IntPtr l) {
        if(n==0) try {
            var p=(Native.MouseHook)Marshal.PtrToStructure(l,typeof(Native.MouseHook)); int msg=w.ToInt32();
            if((p.Flags&1)!=0)return Native.CallNextHookEx(mh,n,w,l);
            var target=Native.WindowFromPoint(p.Pos);
            if(AcceptWindow(Native.GetAncestor(target,2),msg!=512)) {
                var s=new Step {X=p.Pos.X,Y=p.Pos.Y};
                if(macro.WindowCoords) {var r=Native.Client(window);s.X-=r.X;s.Y-=r.Y;}
                if(msg==512) {
                    if((macro.Paths || buttons.Count>0) && clock.ElapsedMilliseconds-last>=12) {
                        if(mouseTargets.Count>0)target=mouseTargets.Values.First();
                        if(CaptureTarget(s,target,false)){s.Kind="Move";Add(s);}
                    }
                } else if(msg==522 || msg==526) {s.Kind=msg==522?"Wheel":"HWheel";s.Code=(short)(p.Data>>16);if(CaptureTarget(s,target,false))Add(s);}
                else {
                    int code=msg==513||msg==514?1:msg==516||msg==517?2:msg==519||msg==520?3:msg==523||msg==524?(int)(3+(p.Data>>16)):0;
                    if(code!=0) {
                        bool down=msg==513||msg==516||msg==519||msg==523;
                        IntPtr heldTarget;
                        if(!down && mouseTargets.TryGetValue(code,out heldTarget))target=heldTarget;
                        if(CaptureTarget(s,target,false) && (down?buttons.Add(code):buttons.Remove(code))) {
                            if(captureTargets){if(down)mouseTargets[code]=target;else mouseTargets.Remove(code);}
                            s.Kind=down?"Down":"Up";s.Code=code;Add(s);
                        }
                    }
                }
            }
        } catch {}
        return Native.CallNextHookEx(mh,n,w,l);
    }
    IntPtr Key(int n,IntPtr w,IntPtr l) {
        if(n==0) try {
            var p=(Native.KeyHook)Marshal.PtrToStructure(l,typeof(Native.KeyHook));
            int vk=(int)p.Vk;bool up=(p.Flags&128)!=0;
            var foreground=Native.GetForegroundWindow();
            if((p.Flags&16)==0 && macro.Input!="Mouse" && !(!up && isStop(vk)) &&
                AcceptWindow(foreground,!up)) {
                bool modifier=vk>=160&&vk<=165 || vk==91 || vk==92;
                IntPtr target;
                if(!keyTargets.TryGetValue(vk,out target))target=foreground;
                var step=new Step{Kind=up?"KeyUp":"KeyDown",Code=vk,Scan=(int)p.Scan,Extended=(p.Flags&1)!=0};
                if(CaptureTarget(step,target,true) && (up?keys.Remove(vk):keys.Add(vk)||!modifier)) {
                    if(captureTargets){if(up)keyTargets.Remove(vk);else keyTargets[vk]=target;}
                    Add(step);
                }
            }
        } catch {}
        return Native.CallNextHookEx(kh,n,w,l);
    }
    internal List<Step> Finish(bool fromShortcut) {
        Dispose();
        if(fromShortcut) {
            while(Steps.Count>0) {
                var s=Steps[Steps.Count-1];
                if(s.Kind!="KeyDown" || !(s.Code>=160 && s.Code<=165 || s.Code==91 || s.Code==92)) break;
                Steps.RemoveAt(Steps.Count-1);
            }
        }
        var held=new Dictionary<string,Step>();
        foreach(var s in Steps) {
            string id=(s.Kind.StartsWith("Key")?"K":"M")+s.Code;
            if(s.Kind=="Down" || s.Kind=="KeyDown") held[id]=s;
            if(s.Kind=="Up" || s.Kind=="KeyUp") held.Remove(id);
        }
        foreach(var s in held.Values) {var release=s.Copy();release.Kind=s.Kind=="Down"?"Up":"KeyUp";release.Delay=0;Steps.Add(release);}
        return Steps;
    }
    public void Dispose() {
        if(mh!=IntPtr.Zero) {Native.UnhookWindowsHookEx(mh);mh=IntPtr.Zero;}
        if(kh!=IntPtr.Zero) {Native.UnhookWindowsHookEx(kh);kh=IntPtr.Zero;}
    }
}
}
