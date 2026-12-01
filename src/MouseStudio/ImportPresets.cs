using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace MouseLab5;

public partial class StudioWindow
{
    void ImportPresets(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "매크로 JSON|*.json|모든 파일|*.*" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            if (new FileInfo(dialog.FileName).Length > 32_000_000) throw new InvalidDataException("가져오기 파일이 너무 큽니다");
            using var document = JsonDocument.Parse(File.ReadAllText(dialog.FileName));
            var source = document.RootElement;
            var imported = new List<MacroPreset>();
            var skipped = new List<string>();
            if (source.TryGetProperty("Presets", out _))
            {
                imported.AddRange(source.Deserialize<PresetStore>()?.Presets ?? []);
            }
            else
            {
                if (source.TryGetProperty("Macros", out var macros))
                {
                    var window = ChooseWindow("기존 오토 매크로가 실행될 창 선택");
                    if (window == 0) return;
                    foreach (var item in macros.EnumerateArray())
                    {
                        var name = StringValue(item, "Name");
                        try
                        {
                            bool clientCoordinates=Enabled(item,"WindowCoords");
                            var actions = item.GetProperty("Steps").EnumerateArray()
                                .SelectMany(step => ConvertLoopStep(step, window, clientCoordinates)).Take(10001).ToList();
                            if (actions.Count is 0 or > 10000) throw new InvalidDataException("단계 수가 범위를 벗어났습니다");
                            imported.Add(new MacroPreset { Name = name, Macro = new MacroJob
                            {
                                Steps = actions, Repeat = Integer(item, "Repeats", 1), Interval = Integer(item, "Interval")
                            } });
                        }
                        catch (InvalidDataException exception) { skipped.Add(name + " · " + exception.Message); }
                    }
                }
                else if (StringValue(source, "format") == "ImageMacro")
                {
                    string title = Path.GetFileNameWithoutExtension(dialog.FileName);
                    var images = source.GetProperty("images");
                    ImportImageTab(source, images, title, imported, skipped);
                    if (source.TryGetProperty("tabs", out var tabs) && tabs.ValueKind == JsonValueKind.Array)
                    {
                        int number = 1;
                        foreach (var tab in tabs.EnumerateArray())
                            ImportImageTab(tab, images, $"{title} · {++number}번 탭 {StringValue(tab, "name")}".TrimEnd(), imported, skipped);
                    }
                    var unbound = imported.SelectMany(preset => preset.Macro.Steps)
                        .Where(step => !step.UseFoundTarget && (step.Action is "키 입력" or "문자 입력")).ToArray();
                    if (unbound.Length > 0)
                    {
                        var window = ChooseWindow("이미지와 연결되지 않은 키·문자를 보낼 창 선택");
                        if (window == 0) return;
                        foreach (var step in unbound)
                            if (!Routing.CaptureClient(step, window, 0, 0))
                                throw new InvalidDataException("키·문자를 보낼 창을 연결하지 못했습니다");
                    }
                }
                else throw new InvalidDataException("지원하는 매크로 파일 형식인지 확인해 주세요");
            }
            var accepted = new List<MacroPreset>();
            foreach (var preset in imported)
            {
                if (preset == null || string.IsNullOrWhiteSpace(preset.Name) || !PresetStore.NormalizeJob(preset.Macro) ||
                    preset.Macro.Repeat is < 0 or > 100000)
                {
                    skipped.Add("이름 또는 단계 수가 올바르지 않은 프리셋");
                    continue;
                }
                if (presetStore.Presets.Any(existing => existing.Id == preset.Id ||
                    string.Equals(existing.Name, preset.Name, StringComparison.OrdinalIgnoreCase)) ||
                    accepted.Any(existing => existing.Id == preset.Id || string.Equals(existing.Name, preset.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    skipped.Add(preset.Name + " · 이미 저장됨");
                    continue;
                }
                accepted.Add(preset);
            }
            presetStore.Presets.AddRange(accepted);
            if (!SavePresetStore()) { foreach (var preset in accepted) presetStore.Presets.Remove(preset); return; }
            RefreshPresetCards();
            Notify($"{accepted.Count}개 가져옴 · {skipped.Count}개 건너뜀");
            if (skipped.Count > 0)
            {
                var details = new TextBlock { Text = string.Join("\n", skipped), TextWrapping = TextWrapping.Wrap };
                Form("가져오기 결과", new ScrollViewer { Content = details, MaxHeight = 320 }, () => true).ShowDialog();
            }
        }
        catch (Exception exception) { Notify("가져오기 실패 · " + exception.Message, true); }
    }

    static string StringValue(JsonElement item, string property) =>
        item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
    static int Integer(JsonElement item, string property, int fallback = 0) =>
        item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : fallback;
    static bool Enabled(JsonElement item,string property) =>
        item.TryGetProperty(property,out var value) && value.ValueKind==JsonValueKind.True;
    static int Milliseconds(JsonElement item, string property, double fallback) =>
        (int)(1000 * Math.Clamp(item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number &&
            value.TryGetDouble(out double number) && double.IsFinite(number) ? number : fallback, 0, 86400));

    static void ImportImageTab(JsonElement tab, JsonElement images, string name,
        List<MacroPreset> accepted, List<string> skipped)
    {
        try
        {
            if ((tab.TryGetProperty("routes", out var routes) && routes.ValueKind == JsonValueKind.Array && routes.GetArrayLength() > 0)
                || Enabled(tab, "repeat_on_reappear"))
                throw new InvalidDataException("감시 분기 또는 전체 다시 나타나기 조건을 편집기에서 다시 설정해 주세요");
            var actions = new List<MacroStep>();
            foreach (var step in tab.GetProperty("steps").EnumerateArray())
                ConvertImageStep(step, images, actions);
            if (actions.Count == 0) return;
            accepted.Add(new MacroPreset { Name = name,
                Macro = new MacroJob { Steps = actions, Repeat = Integer(tab, "workflow_repeats", 1) } });
        }
        catch (InvalidDataException error) { skipped.Add(name + " · " + error.Message); }
    }

    static IEnumerable<MacroStep> ConvertLoopStep(JsonElement item, nint window, bool clientCoordinates)
    {
        var kind = StringValue(item, "Kind");
        var step = new MacroStep { DelayBefore = Math.Max(0, Integer(item, "Delay")), DelayAfter = 0 };
        int x = Integer(item, "X"), y = Integer(item, "Y"), code = Integer(item, "Code");
        if(Enabled(item,"CurrentPointer")||Enabled(item,"RandomDelay"))
            throw new InvalidDataException("현재 포인터 사용 또는 랜덤 딜레이를 다시 설정해야 합니다");
        if (Integer(item, "Then") != 0 || Integer(item, "Else") != 0)
            throw new InvalidDataException("단계 이동 조건을 다시 설정해 주세요");
        if (Enabled(item, "Skip")) return [];
        switch (kind)
        {
            case "Wait": step.Action = "딜레이"; break;
            case "Click":
            case "MouseTap":
                step.Value = Integer(item, "HoldMs");
                step.Action = step.Value > 0 ? "누르기" :
                    item.TryGetProperty("DoubleClick", out var twice) && twice.ValueKind == JsonValueKind.True ? "더블 클릭" : "클릭";
                step.Button = code == 2 ? "오른쪽" : code == 3 ? "가운데" : "왼쪽";
                break;
            case "Move": step.Action = "이동"; step.Value = 1; break;
            case "Wheel": step.Action = "스크롤"; step.Value = code; break;
            case "Text": step.Action = "문자 입력"; step.InputText = StringValue(item, "Value"); break;
            case "KeyTap":
                if (Integer(item, "HoldMs") > 0) throw new InvalidDataException("키 누름 시간을 다시 설정해야 합니다");
                step.Action = "키 입력";
                if (item.TryGetProperty("Modifiers", out var modifiers) && modifiers.ValueKind == JsonValueKind.Array)
                    step.Keys.AddRange(modifiers.EnumerateArray().Select(value => value.GetInt32()));
                step.Keys.Add(code);
                break;
            default: throw new InvalidDataException("변환이 필요한 단계: " + kind);
        }
        if (step.Action != "딜레이")
        {
            var point=new Native.Pt(x,y);
            if(step.Action is "키 입력" or "문자 입력")point=new Native.Pt(0,0);
            else if(!clientCoordinates && !Native.ScreenToClient(window,ref point))
                throw new InvalidDataException("저장된 화면 좌표를 변환하지 못했습니다");
            if(!Routing.CaptureClient(step,window,point.X,point.Y))
                throw new InvalidDataException("대상 창을 다시 지정해 주세요");
        }
        int count = Math.Clamp(Integer(item, "RepeatCount", 1), 1, 1000);
        return Enumerable.Range(0, count).Select(_ => Clone(step));
    }

    static void ConvertImageStep(JsonElement item, JsonElement images, List<MacroStep> output, bool insideImage = false)
    {
        if (item.TryGetProperty("enabled", out var enabled) && enabled.ValueKind == JsonValueKind.False) return;
        var kind = StringValue(item, "kind");
        if (StringValue(item, "watch").Length > 0
            || StringValue(item, "image_mode") == "once" || kind == "find")
            throw new InvalidDataException("감시·검색 조건을 다시 설정해 주세요");
        var step = new MacroStep { DelayBefore = Milliseconds(item, "before", 0), DelayAfter = 0 };
        if (kind is "image" or "wait")
        {
            if (!images.TryGetProperty(StringValue(item, "image"), out var asset))
                throw new InvalidDataException("등록한 이미지가 빠진 단계가 있습니다");
            step.Action = "이미지 기다리기";
            step.Template = StringValue(asset, "data");
            step.TemplateName = StringValue(asset, "name");
            step.Value = Math.Max(100, Milliseconds(item, "timeout", 10));
            step.WaitWithoutLimit = Enabled(item, "wait_forever");
            step.RearmOnDisappearance = false;
            step.DesktopSearch = true;
            step.RepeatWhileVisible = Enabled(item, "repeat_while_visible");
            step.CaptureDpi = Integer(asset, "dpi", 0);
            step.ImageStableFrames = Integer(item, "stable", 1);
            if (item.TryGetProperty("scales", out var scales) && scales.ValueKind == JsonValueKind.Array)
                step.ImageScales = scales.EnumerateArray().Select(value => value.GetDouble()).ToArray();
            if (item.TryGetProperty("offset", out var offset) && offset.ValueKind == JsonValueKind.Array)
                step.ImageOffset = offset.EnumerateArray().Select(value => value.GetDouble()).ToArray();
            if (item.TryGetProperty("threshold", out var threshold) && threshold.TryGetDouble(out double score))
            {
                step.ImageThreshold = score;
                step.Threshold = (int)Math.Round(score * 100);
            }
            else step.Threshold = 90;
            if (item.TryGetProperty("roi", out var roi) && roi.ValueKind == JsonValueKind.Array && roi.GetArrayLength() == 4)
                (step.RegionX, step.RegionY, step.RegionWidth, step.RegionHeight) = (roi[0].GetInt32(), roi[1].GetInt32(), roi[2].GetInt32(), roi[3].GetInt32());
            output.Add(step);
            if (kind == "image" && StringValue(item, "image_action") == "click")
            {
                var click = Clone(step);
                click.Action = "찾은 위치 클릭";click.Template = "";click.DelayBefore = 0;
                click.UseFoundTarget = true;
                click.ImageCardAction = true;
                click.Button = StringValue(item, "button") switch { "right" => "오른쪽", "middle" => "가운데", _ => "왼쪽" };
                output.Add(click);
            }
            else if (kind == "image" && item.TryGetProperty("children", out var children))
                foreach (var child in children.EnumerateArray()) ConvertImageStep(child, images, output, insideImage: true);
            return;
        }
        if (kind == "delay") { step.Action = "딜레이"; step.Value = Milliseconds(item, "seconds", 1); }
        else if (kind == "text") { step.Action = "문자 입력"; step.InputText = StringValue(item, "text"); }
        else if (kind == "key" && Enum.TryParse<Key>(StringValue(item, "key"), true, out var key) && Enum.IsDefined(key))
        {
            step.Action = "키 입력";step.Keys = [KeyInterop.VirtualKeyFromKey(key)];
        }
        else throw new InvalidDataException("다시 설정이 필요한 Image Macro 단계: " + kind);
        if (insideImage)
        {
            step.ImageCardAction = true;
            step.UseFoundTarget = step.Action != "딜레이";
        }
        output.Add(step);
    }
}
