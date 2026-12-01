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

namespace LoopDesk {
internal sealed class Player {
    readonly CancellationToken cancel;
    readonly ManualResetEventSlim gate;
    readonly List<Macro> macros;
    readonly Action<int,int,string> progress;
    readonly Dictionary<string,Step> held=new Dictionary<string,Step>();
    internal Action<int,int> Repetition;
    int cycle,lastStep;
    readonly List<int> actionPath=new List<int>();
    readonly List<string> callPath=new List<string>();
    internal int[] FailurePath {get;private set;}
    internal string FailureDetail {get;private set;}
    internal Action BeforeInput;
    long lastWheel = -1;
    readonly Stopwatch clock = Stopwatch.StartNew();
    string lastMacro;
    readonly IntPtr own;
    readonly Random random=new Random();
    readonly Func<bool> randomEnabled;
    readonly int[] randomRange;
    internal Player(List<Macro> list,CancellationToken token,ManualResetEventSlim pause,Action<int,int,string> update,IntPtr ownWindow=default(IntPtr),Func<bool> randomSwitch=null,int[] range=null) {
        macros=list;cancel=token;gate=pause;progress=update;own=ownWindow;
        randomEnabled=randomSwitch;
        randomRange=range;
    }
    internal static int DelayMs(int delay,double speed,int percent) {
        return (int)Math.Round(delay/Math.Max(.1,speed)*(100+percent)/100.0,MidpointRounding.AwayFromZero);
    }
    internal void Run(Macro m,int start,int end) {
        try {Execute(m,start,end,0,null);}
        catch(OperationCanceledException) {throw;}
        catch(Exception e) {
            if(lastStep==0)throw;
            throw new InvalidOperationException(lastMacro+" · "+lastStep+"번 동작: "+e.Message,e);
        }
        finally {Release();}
    }
    void Release() {
        foreach(var s in held.Values.ToArray()) try {
            if(s.Kind=="KeyDown") Native.Key(s,true); else Native.Mouse(Native.MouseFlag(s.Code,true),Native.MouseData(s.Code),0,0);
        } catch {}
        held.Clear();
    }
    void Wait(int ms) {
        do {
            cancel.ThrowIfCancellationRequested();
            if(!gate.IsSet) {
                var previous=held.ToArray();var focus=Native.GetForegroundWindow();
                Release();gate.Wait(cancel);
                if(previous.Length>0 && Native.GetForegroundWindow()!=focus)
                    throw new InvalidOperationException("이어서 실행하기 전에 대상 창을 활성화하세요.");
                foreach(var item in previous) {
                    if(item.Value.Kind=="KeyDown")Native.Key(item.Value,false);
                    else Native.Mouse(Native.MouseFlag(item.Value.Code,false),Native.MouseData(item.Value.Code),0,0);
                    held.Add(item.Key,item.Value);
                }
            }
            int chunk=Math.Min(40,ms);
            if(chunk>0 && cancel.WaitHandle.WaitOne(chunk)) cancel.ThrowIfCancellationRequested();
            ms-=chunk;
        } while(ms>0);
    }
    IntPtr Target(Macro m,IntPtr expected) {
        var h=Native.GetForegroundWindow();
        if(own!=IntPtr.Zero && h==own)throw new InvalidOperationException("오토 매크로 창에 포커스가 돌아와 실행을 멈췄습니다.");
        if(expected!=IntPtr.Zero && expected!=h)throw new InvalidOperationException("실행 중 대상 창이 바뀌었습니다.");
        if(h==IntPtr.Zero&&own!=IntPtr.Zero)throw new InvalidOperationException("활성 창이 없습니다.");
        if(!String.IsNullOrWhiteSpace(m.Process) && !String.Equals(Native.App(h),m.Process,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("대상 창을 먼저 활성화하세요: "+m.Process);
        return h;
    }
    static void CheckPoint(Macro m,IntPtr h,int x,int y) {
        if(!String.IsNullOrWhiteSpace(m.Process) || m.WindowCoords) {
            var over=Native.GetAncestor(Native.WindowFromPoint(new Native.Point{X=x,Y=y}),2);
            if(over!=h) throw new InvalidOperationException("지정된 위치가 대상 창에 가려져 있거나 창 밖에 있습니다.");
        }
    }
    internal static Rectangle Region(Macro m,IntPtr h,Step step) {
        var bounds=String.IsNullOrWhiteSpace(m.Process)&&!m.WindowCoords?Native.Screen:Rectangle.Intersect(Native.Client(h),Native.Screen);
        if(step.SearchWidth<=0||step.SearchHeight<=0)return bounds;
        var origin=m.WindowCoords?Native.Client(h).Location:new Point();
        var limit=new Rectangle(origin.X+step.SearchLeft,origin.Y+step.SearchTop,step.SearchWidth,step.SearchHeight);
        var area=Rectangle.Intersect(bounds,limit);
        if(area.Width<=0||area.Height<=0)throw new InvalidOperationException("검색 범위가 대상 화면 밖에 있습니다.");
        return area;
    }
    void Execute(Macro m,int start,int end,int depth,Dictionary<string,string> inherited) {
        if(depth>8) throw new InvalidOperationException("매크로 연결이 순환하거나 너무 깊습니다.");
        if(m.Steps.Count==0) return;
        var rows=String.IsNullOrWhiteSpace(m.Csv)?new List<Dictionary<string,string>>{inherited}:Storage.ReadCsv(m.Csv);
        if(start>=0)rows=rows.Take(1).ToList();
        int lower=Math.Max(0,start),upper=end<0?m.Steps.Count-1:Math.Min(end,m.Steps.Count-1);
        var images=new Dictionary<string,Bitmap>();
        var initialMacro=m;
        var initialTarget=(!m.FollowFocus || m.WindowCoords || !String.IsNullOrWhiteSpace(m.Process))?Target(m,IntPtr.Zero):IntPtr.Zero;
        var expected=initialTarget;
        try {
        foreach(var row in rows) for(int rep=0;start>=0?rep<1:(m.Repeats==0||rep<m.Repeats);rep++) {
            m=initialMacro;expected=initialTarget;
            if(depth==0) cycle++;
            int operations=0;
            for(int i=lower;i<=upper;) {
                Wait(0);var s=m.Steps[i];int next=i+1;
                if(s.Skip) {i=next;continue;}
                bool found=true,ignoreBranch=false;
                for(int repetition=0;repetition<s.EffectiveRepeats&&found;repetition++) {
                    Wait(0);
                    if(++operations>Math.Max(1000000,m.Steps.Count*2)) throw new InvalidOperationException("분기·반복 횟수 한도를 넘었습니다.");
                    lastStep=i+1;lastMacro=m.Name;
                    FailurePath=actionPath.Concat(new[]{i}).ToArray();
                    string location=(i+1)+"번 "+s.Label+" ("+(repetition+1)+"/"+s.EffectiveRepeats+"회)";
                    FailureDetail="전체 "+cycle+"회차 · "+String.Join(" → ",callPath.Concat(new[]{location}));
                    string value=Expand(s.Value,row);
                    if(Repetition!=null)Repetition(repetition+1,s.EffectiveRepeats);progress(lastStep,cycle,m.Name);
                    int variation=0;
                    if((randomRange!=null || s.RandomDelay) && (randomEnabled==null || randomEnabled()) &&
                        (held.Count==0 || randomRange==null && s.RandomWhileHeld)) {
                        variation=randomRange==null?random.Next(s.RandomMin,s.RandomMax+1):random.Next(randomRange[0],randomRange[1]+1);
                        int direction=randomRange==null?s.RandomDirection:0;
                        if(direction==1 || (direction==0 && random.Next(2)==0)) variation=-variation;
                    }
                    Wait(DelayMs(s.Delay,m.Speed,variation));
                    if(BeforeInput!=null)BeforeInput();
                    var h=s.Kind=="WaitWindow"?IntPtr.Zero:Target(m,expected);
                    if(s.Kind=="WaitWindow") {
                        if(String.IsNullOrWhiteSpace(value))throw new InvalidOperationException("기다릴 앱 이름을 입력하세요.");
                        if(held.Count>0)throw new InvalidOperationException("누르고 있는 키나 버튼을 뗀 다음 창을 기다리세요.");
                        found=Until(s,()=>{
                            var foreground=Native.GetForegroundWindow();
                            if(foreground==IntPtr.Zero||foreground==own||!String.Equals(Native.App(foreground),value,StringComparison.OrdinalIgnoreCase))return false;
                            expected=foreground;m=new Macro{Name=m.Name,Id=m.Id,Process=value,WindowCoords=m.WindowCoords,
                                Steps=m.Steps,Repeats=m.Repeats,Interval=m.Interval,Speed=m.Speed,Input=m.Input,FollowFocus=m.FollowFocus};
                            return true;
                        });
                    } else if(s.Kind=="Group") {
                        if(held.Count>0)throw new InvalidOperationException("키나 마우스를 누른 상태에서는 묶음 반복을 시작할 수 없습니다.");
                        var child=new Macro{Name=m.Name+" / 묶음",Steps=s.Children,Repeats=1,Input=m.Input,Speed=m.Speed,Process=m.Process,WindowCoords=m.WindowCoords,FollowFocus=m.FollowFocus};
                        actionPath.Add(i);callPath.Add(location);
                        try {Execute(child,-1,-1,depth+1,row);}
                        finally {actionPath.RemoveAt(actionPath.Count-1);callPath.RemoveAt(callPath.Count-1);}
                    } else if(s.Kind=="KeyTap") {
                        if(m.Input!="Mouse") TapKeys(s);
                    } else if(s.Kind=="KeyDown" || s.Kind=="KeyUp") {
                        if(m.Input!="Mouse") {
                            bool up=s.Kind=="KeyUp";string id="K"+s.Code;
                            if(!up) {Native.Key(s,false);held[id]=s;}
                            else if(held.ContainsKey(id)) {Native.Key(s,true);held.Remove(id);}
                        }
                    } else if(s.Kind=="Text") {
                        if(m.Input!="Mouse") foreach(char c in value) {Wait(0);Target(m,expected);Native.Char(c);}
                    } else if(s.Kind=="Macro") {
                        var child=macros.FirstOrDefault(a=>a.Id==value||a.Name==value);
                        if(child==null) throw new InvalidOperationException("연결된 매크로를 찾을 수 없습니다: "+value);
                        if(held.Count>0) throw new InvalidOperationException("마우스나 키를 뗀 다음 다른 매크로를 연결하세요.");
                        actionPath.Add(i);callPath.Add(location);
                        try {Execute(child,-1,-1,depth+1,row);}
                        finally {actionPath.RemoveAt(actionPath.Count-1);callPath.RemoveAt(callPath.Count-1);}
                    } else if(s.Kind=="Jump") {
                        if(s.Then<=0) throw new InvalidOperationException("이동할 단계 번호를 입력하세요.");
                    } else if(s.Kind=="Element" || s.Kind=="ElementText") {
                        found=Until(s,delegate {
                            var active=Target(m,expected);var root=AutomationElement.FromHandle(active);
                            var condition=new OrCondition(new PropertyCondition(AutomationElement.NameProperty,value.Split('|')[0]),new PropertyCondition(AutomationElement.AutomationIdProperty,value.Split('|')[0]));
                            var el=root.FindFirst(TreeScope.Descendants,condition);if(el==null)return false;
                            object pattern;
                            if(s.Kind=="ElementText" && el.TryGetCurrentPattern(ValuePattern.Pattern,out pattern)) {
                                int bar=value.IndexOf('|');if(bar<0)throw new InvalidOperationException("요소 이름|입력할 문장 형식이 필요합니다.");
                                ((ValuePattern)pattern).SetValue(value.Substring(bar+1));return true;
                            }
                            if(s.Kind=="Element" && el.TryGetCurrentPattern(InvokePattern.Pattern,out pattern)) {((InvokePattern)pattern).Invoke();return true;}
                            throw new InvalidOperationException("대상 요소에서 이 동작을 지원하지 않습니다.");
                        });
                    } else if(s.Kind=="Image" || s.Kind=="Pixel" || s.Kind=="OCR") {
                        found=Until(s,delegate {
                            var active=Target(m,expected);var area=Region(m,active,s);int x=s.X,y=s.Y;
                            if(m.WindowCoords) {var client=Native.Client(active);x+=client.X;y+=client.Y;}
                            if(s.Kind=="Pixel") return Vision.Pixel(area,x,y,value,s.Code);
                            if(s.Kind=="OCR") return Vision.HasText(area,value,cancel);
                            Bitmap template;
                            if(!images.TryGetValue(value,out template)) {using(var raw=new Bitmap(value)) template=new Bitmap(raw);images[value]=template;}
                            if(s.X==1 && m.Input!="Keyboard") {
                                var candidates=new List<Point>();
                                if(!Vision.FindCandidates(area,template,s.Code,cancel,candidates,2))return false;
                                if(candidates.Count!=1)throw new InvalidOperationException("같은 그림이 여러 곳에 있습니다. 검색 범위를 좁혀주세요.");
                                var p=candidates[0];
                                Target(m,expected);CheckPoint(m,active,p.X,p.Y);Native.Move(p.X,p.Y);Click();
                            } else {
                                Point point;
                                if(!Vision.Match(area,template,s.Code,cancel,out point))return false;
                            }
                            return true;
                        });
                    } else if(s.Kind!="Wait" && m.Input!="Keyboard") {
                        int x=s.X,y=s.Y;
                        if(s.CurrentPointer) {
                            Native.Point point;
                            if(!Native.GetCursorPos(out point))throw new InvalidOperationException("커서 위치를 읽을 수 없습니다.");
                            x=point.X;y=point.Y;
                        } else if(m.WindowCoords) {var r=Native.Client(h);x+=r.X;y+=r.Y;}
                        if(s.Kind!="Move") CheckPoint(m,h,x,y);
                        if(s.Kind=="Up" && !held.ContainsKey("M"+s.Code)) {ignoreBranch=true;break;}
                        if(!s.CurrentPointer)Native.Move(x,y);
                        if(s.Kind=="Click") Click();
                        if(s.Kind=="MouseTap") {
                            Click(s.Code);
                            if(s.DoubleClick) {Wait(70);Target(m,expected);CheckPoint(m,h,x,y);Native.Move(x,y);Click(s.Code);}
                        }
                        if(s.Kind=="Down" || s.Kind=="Up") {
                            bool up=s.Kind=="Up";Native.Mouse(Native.MouseFlag(s.Code,up),Native.MouseData(s.Code),0,0);
                            if(up) held.Remove("M"+s.Code);else held["M"+s.Code]=s;
                        }
                        if(s.Kind=="Wheel" || s.Kind=="HWheel") {
                            if(lastWheel>=0)Wait((int)Math.Max(0,100-(clock.ElapsedMilliseconds-lastWheel)));
                            Target(m,expected);CheckPoint(m,h,x,y);
                            Native.Mouse(s.Kind=="Wheel"?2048u:4096u,s.Code,0,0);
                            lastWheel=clock.ElapsedMilliseconds;
                        }
                    }
                }
                if(ignoreBranch) {i=next;continue;}
                int jump=found?s.Then:s.Else;
                if(jump>0) {
                    if(jump-1<lower || jump-1>upper) throw new InvalidOperationException("분기 대상 단계가 현재 실행 범위 밖에 있습니다.");
                    next=jump-1;
                } else if(!found) throw new InvalidOperationException(s.Label+" 제한 시간이 지났습니다: "+s.Value);
                i=next;
            }
            Release();
            if(start<0 && (m.Repeats==0||rep+1<m.Repeats)) Wait(m.Interval);
        }
        } finally {foreach(var img in images.Values) img.Dispose();}
    }
    void TapKeys(Step s) {
        var keys=(s.Modifiers??new int[0]).Select(code=>new Step{Kind="KeyDown",Code=code,Extended=InputPicker.Extended(code)}).ToList();
        var main=s.Copy();main.Kind="KeyDown";keys.Add(main);
        var pressed=new List<Step>();
        foreach(var key in keys) {
            if(held.ContainsKey("K"+key.Code))continue;
            Native.Key(key,false);held["K"+key.Code]=key;pressed.Add(key);
        }
        Wait(s.HoldMs);
        foreach(var key in pressed.AsEnumerable().Reverse()) {
            Native.Key(key,true);held.Remove("K"+key.Code);
        }
    }
    void Click(int code=1) {
        string id="M"+code;
        if(held.ContainsKey(id))return;
        var s=new Step{Kind="Down",Code=code};Native.Mouse(Native.MouseFlag(code,false),Native.MouseData(code),0,0);held[id]=s;
        Native.Mouse(Native.MouseFlag(code,true),Native.MouseData(code),0,0);held.Remove(id);
    }
    bool Until(Step s,Func<bool> check) {
        var timer=Stopwatch.StartNew();
        do {Wait(0);if(check())return true;if(timer.ElapsedMilliseconds>=s.Timeout)break;Wait(150);}while(true);
        return false;
    }
    internal static string Expand(string value,Dictionary<string,string> row) {
        value=value??"";
        if(row==null)return value;
        return System.Text.RegularExpressions.Regex.Replace(value,@"\{\{([^{}]+)\}\}",match=>{
            string field;
            if(!row.TryGetValue(match.Groups[1].Value,out field))
                throw new InvalidDataException("CSV 열을 찾을 수 없습니다: "+match.Groups[1].Value+" · 사용 가능: "+String.Join(", ",row.Keys));
            return field;
        });
    }
}
}
