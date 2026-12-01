using System.Drawing;
namespace MouseLab5;

internal static class MacroPreparation
{
 // Bind against the remembered window identity; the settings window may cover its screen position.
 // An unused pointer inherits the preset's first position instead of an arbitrary startup position.
 internal static bool TryPrepare(MacroJob job,MacroStep? memory,Point position,out string error)
 {
  error="";
  if(!PresetStore.NormalizeJob(job)){error="프리셋의 동작 또는 반복 설정을 확인해 주세요";return false;}
  var actions=job.Steps.Where(a=>a.Action is not "딜레이" and not "대기").ToList();
  if(job.PositionMode=="마우스 위치"&&actions.Count>0 && !actions.Any(a=>MacroJob.IsImage(a)||a.RecordedKind.Length>0||a.Action is "키 입력" or "문자 입력" or "찾은 위치 클릭"))
  {
   var first=actions[0];var anchor=memory??first;var resolved=new PointerSlot(0);
   if(!Routing.Resolve(resolved,anchor)){error="대상 창을 찾지 못했습니다. 창을 열거나 다시 녹화해 주세요";return false;}
   Point origin=memory==null?resolved.Screen:position;
   int dx=origin.X-first.X,dy=origin.Y-first.Y;
   foreach(var a in actions)
   {
    a.X+=dx;a.Y+=dy;a.EndX+=dx;a.EndY+=dy;a.TargetHandle=(long)resolved.Target;
    if(!Routing.Capture(a,a.X,a.Y,true)){error="기억한 마우스 위치를 적용하지 못했습니다";return false;}
    a.UseMousePosition=false;
   }
  }
  bool hasDesktopImage=false;
  int previousTask=-1;
  var fallback=actions.FirstOrDefault(step=>!step.UseFoundTarget&&!MacroJob.IsImage(step)&&step.TargetHandle!=0);
  foreach(var a in actions)
  {
   if(a.ImageTab!=previousTask){hasDesktopImage=false;previousTask=a.ImageTab;}
   if(a.Action=="키 입력" && (a.Keys.Count==0||a.Keys.Any(k=>k is <1 or >254))){error="키 입력을 지정해 주세요";return false;}
   if(MacroJob.IsImage(a) && string.IsNullOrEmpty(a.Template)){error="이미지 단계에 찾을 그림을 등록해 주세요";return false;}
   if(a.UseFoundTarget&&!hasDesktopImage){error="찾은 위치를 쓰는 동작 앞에 이미지 기다리기 단계를 추가해 주세요";return false;}
   if(MacroJob.IsImage(a)&&a.DesktopSearch)
   {
    hasDesktopImage=a.Action=="이미지 기다리기";
    continue;
   }
   if(a.UseFoundTarget)continue;
   var anchor=memory??(a.TargetHandle==0?fallback:null);
   if(a.UseMousePosition&&anchor!=null&&!Routing.CaptureClient(a,(nint)anchor.TargetHandle,anchor.ClientX,anchor.ClientY))
   {error="기억한 마우스 위치가 유효하지 않습니다";return false;}
   if(a.UseMousePosition&&a.TargetHandle==0)
   {error="해당 마우스를 직접 움직여 입력 위치를 기억하거나 동작의 입력 위치를 지정해 주세요";return false;}
   a.UseMousePosition=false;var target=new PointerSlot(0);
   if(!Routing.Resolve(target,a)){error="대상 창을 찾지 못했습니다. 창을 열거나 다시 녹화해 주세요";return false;}
   if(!Native.GetClientRect(target.Target,out var bounds)||target.Client.X<0||target.Client.Y<0||target.Client.X>=bounds.Right||target.Client.Y>=bounds.Bottom||
      (a.Action=="드래그" && (target.Client.X+(long)a.EndX-a.X<0||target.Client.Y+(long)a.EndY-a.Y<0||
       target.Client.X+(long)a.EndX-a.X>=bounds.Right||target.Client.Y+(long)a.EndY-a.Y>=bounds.Bottom)))
   {error="저장한 위치가 대상 창 밖입니다. 위치 기준을 확인해 주세요";return false;}
  }
  if(!ExpandGroups(job,out error))return false;
  job.Resolver=Routing.Resolve;return true;
 }
 internal static bool ExpandGroups(MacroJob job,out string error, bool validateOnly=false)
 {
  error="";
  if(!job.Steps.Any(step=>step.RepeatGroupId!=null))return true;
  List<MacroStep>? expanded=validateOnly?null:new();
  int total=0;
  var seen=new HashSet<string>();
  for(int start=0;start<job.Steps.Count;)
  {
   var first=job.Steps[start];
   int end=start+1;
   if (first.RepeatGroupId is { } group)
   {
    if (!seen.Add(group)) { error="반복 구간이 중간에서 끊어졌습니다"; return false; }
    while (end<job.Steps.Count && job.Steps[end].RepeatGroupId==group)
    {
     if (job.Steps[end].RepeatGroupCount!=first.RepeatGroupCount || job.Steps[end].ImageTab!=first.ImageTab)
     { error="반복 구간의 범위와 횟수를 다시 지정해 주세요"; return false; }
     end++;
    }
   }
   int repeats=first.RepeatGroupId==null?1:first.RepeatGroupCount;
   long count=total+(end-start)*(long)repeats;
   if(repeats<1||count>10000)
   {error="구간 반복을 포함해 실행 동작은 최대 10,000개입니다";return false;}
   total=(int)count;
   if(expanded!=null)
   {
    var block=job.Steps.GetRange(start,end-start);
    for(int repeat=0;repeat<repeats;repeat++)expanded.AddRange(block);
   }
   start=end;
  }
  if(expanded!=null)job.Steps=expanded;
  return true;
 }
 internal static bool RememberPhysical(bool running,bool paused)=>!running&&!paused;
}
