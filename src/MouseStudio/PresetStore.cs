using System.Text.Json;
namespace MouseLab5;

internal sealed class MacroPreset
{
 public string Id{get;set;}=Guid.NewGuid().ToString("N");
 public string Name{get;set;}="";
 public MacroJob Macro{get;set;}=new();
 public DateTime Updated{get;set;}=DateTime.Now;
}
internal sealed record MouseRegistration(string Name, string? DeviceKey, int SpeedPercent = 100);

internal sealed class PresetStore
{
 public List<MacroPreset> Presets{get;set;}=[];
 public List<MacroStep> FavoriteKeys { get;set; } = [];
 public string?[] Assignments{get;set;}=new string?[5];
 public bool[] PointerNumbers{get;set;}=[true,true,true,true,true];
 public int PointerMode{get;set;}=1;
 public MacroJob?[] QuickClicks{get;set;}=new MacroJob?[5];
 public string?[] OriginalSelections{get;set;}=new string?[5];
 public Dictionary<string,PointerLayout> Layouts{get;set;}=new(StringComparer.OrdinalIgnoreCase);
 public MouseRegistration?[] Mice{get;set;}=new MouseRegistration?[5];
 public Dictionary<int,string> Hotkeys{get;set;}=[];
 internal bool RecoveredFromBackup { get; private set; }
 internal int InvalidJobsRemoved { get; private set; }
 internal MacroPreset? Find(string? id)=>Presets.FirstOrDefault(p=>p.Id==id);
 internal static MacroJob Copy(MacroJob job)=>JsonSerializer.Deserialize<MacroJob>(JsonSerializer.Serialize(job))!;
 internal MacroJob? CreateRun(int number)=>(Find(Assignments[number-1])?.Macro??QuickClicks[number-1]) is { } job?Copy(job):null;
 internal void Delete(string id){Presets.RemoveAll(p=>p.Id==id);for(int i=0;i<5;i++)if(Assignments[i]==id)Assignments[i]=null;}
 internal void Save(string path)
 {
  Directory.CreateDirectory(Path.GetDirectoryName(path)!);
  string temp=path+".tmp";
  File.WriteAllText(temp,JsonSerializer.Serialize(this,new JsonSerializerOptions{WriteIndented=true}));
  if(File.Exists(path))
  {
   string previous=RecoveredFromBackup ? path+".corrupt-"+Guid.NewGuid().ToString("N") : path+".bak";
   File.Replace(temp,path,previous);
  }
  else File.Move(temp,path);
  RecoveredFromBackup=false;
 }
 internal static PresetStore Load(string path,string? legacy=null)
 {
  PresetStore result;
  if (File.Exists(path) || File.Exists(path+".bak"))
  {
   try { result=ReadSnapshot(path); }
   catch (Exception error) when ((error is JsonException or InvalidDataException or FileNotFoundException) && File.Exists(path+".bak"))
   {
    result=ReadSnapshot(path+".bak");
    result.RecoveredFromBackup=true;
   }
  }
  else
  {
   result=new();
   if(legacy!=null&&File.Exists(legacy))
    foreach(var entry in JsonSerializer.Deserialize<Dictionary<string,MacroJob>>(File.ReadAllText(legacy))??[])
    {
     if(NormalizeJob(entry.Value)&&entry.Value.Steps.Any(s=>s.UseMousePosition))entry.Value.PositionMode="마우스 위치";
     result.Presets.Add(new(){Name=entry.Key,Macro=entry.Value});
    }
  }
  result.Presets??=[];
  result.FavoriteKeys=(result.FavoriteKeys??[]).Where(key=>key is { Keys.Count: >0 and <=8 } && key.Keys.All(code=>code is >0 and <255)).Take(20).ToList();
  result.InvalidJobsRemoved = result.Presets.RemoveAll(p=>p==null||!NormalizeJob(p.Macro));
  result.Hotkeys??=[];
  if(result.PointerNumbers?.Length!=5)
  {
   var previous=result.PointerNumbers??[];
   result.PointerNumbers=Enumerable.Range(0,5).Select(i=>i>=previous.Length||previous[i]).ToArray();
  }
  if(result.Mice?.Length!=5){var resized=result.Mice;Array.Resize(ref resized,5);result.Mice=resized;}
  result.Layouts??=new(StringComparer.OrdinalIgnoreCase);
  if(result.Assignments?.Length!=5){var resized=result.Assignments;Array.Resize(ref resized,5);result.Assignments=resized;}
  if(result.QuickClicks?.Length!=5){var resized=result.QuickClicks;Array.Resize(ref resized,5);result.QuickClicks=resized;}
  if(result.OriginalSelections?.Length!=5){var resized=result.OriginalSelections;Array.Resize(ref resized,5);result.OriginalSelections=resized;}
  for(int i=0;i<5;i++)
   if(result.OriginalSelections[i] is not (OriginalSession.Image or OriginalSession.Auto))result.OriginalSelections[i]=null;
  for(int i=0;i<5;i++)
  {
   if(result.Find(result.Assignments[i])==null)result.Assignments[i]=null;
   if(result.QuickClicks[i]!=null&&!NormalizeJob(result.QuickClicks[i]))
   {
    result.QuickClicks[i]=null;
    result.InvalidJobsRemoved++;
   }
  }
  foreach (var key in result.Layouts.Keys.ToArray())
  {
   var layout = result.Layouts[key];
   if (layout?.Assignments?.Length != 5 || layout.QuickClicks?.Length != 5 ||
       layout.QuickClicks.Any(job => job != null && !NormalizeJob(job)))
    result.Layouts.Remove(key);
  }
  foreach (int key in result.Hotkeys.Keys.Where(key => string.IsNullOrWhiteSpace(result.Hotkeys[key])).ToArray())
   result.Hotkeys.Remove(key);
  return result;
 }

 static PresetStore ReadSnapshot(string path)=>
  JsonSerializer.Deserialize<PresetStore>(File.ReadAllText(path))??throw new InvalidDataException("프리셋 파일이 비어 있습니다");

 internal static bool NormalizeJob(MacroJob? job)
 {
  if (job?.Steps is not { Count: > 0 and <= 10000 } || job.Steps.Any(step => step == null) ||
      job.Repeat is < 0 or > 100000 || job.Interval < 0) return false;
  job.ImageTabs ??= [];
  foreach (var step in job.Steps)
  {
   step.RecordedKind ??= "";
   step.Template ??= "";
   step.TemplateName ??= "";
   step.InputText ??= "";
   step.TargetTitle ??= "";
   step.TargetProcess ??= "";
   step.TargetClass ??= "";
   step.Keys ??= [];
   step.PreviewImage ??= "";
   step.Button ??= "왼쪽";
   if (string.IsNullOrWhiteSpace(step.Action)) return false;
  }
  return true;
 }
}

internal sealed class PointerLayout
{
 public string?[] Assignments{get;set;}=new string?[5];
 public MacroJob?[] QuickClicks{get;set;}=new MacroJob?[5];
 public int Manual{get;set;}=1;
 public int Mode{get;set;}=1;
}
