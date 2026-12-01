using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Threading.Tasks;
using Rectangle = System.Drawing.Rectangle;

namespace MouseLab5;

public partial class StudioWindow
{
    bool configuringStep;
    readonly Stack<List<MacroStep>> undoSteps = new();

    void NewClickMacro(object sender, RoutedEventArgs e) => SwitchMacroEditor(false);
    void NewImageMacro(object sender, RoutedEventArgs e) => SwitchMacroEditor(true);

    async void AddEditorImage(object sender, RoutedEventArgs e)
    {
        if (configuringStep || recording || workspaceDialog || !imageEditor || !Commit()) return;
        configuringStep = true;
        try
        {
            var capture = await SelectDesktop("image");
            if (!closed && capture?.Image is { } encoded && ConfirmDesktopImage(capture))
                AppendCapturedImage(encoded, "캡처한 이미지", capture.Dpi);
        }
        finally { configuringStep = false; }
    }

    void AppendCapturedImage(string encoded, string name, int dpi)
    {
        var image = EmptyImageWork().Steps[0];
        image.Template = encoded;
        image.TemplateName = name;
        image.CaptureDpi = dpi;
        image.RearmOnDisappearance = false;
        AppendEditorActions([image]);
    }

    async void ReplaceEditorImage(object sender, RoutedEventArgs e)
    {
        if (configuringStep || !Commit() || editingStep is not { DesktopSearch: true } step) return;
        configuringStep = true;
        try
        {
            var capture = await SelectDesktop("image");
            if (closed || capture?.Image == null) return;
            RememberSteps();
            step.Template = capture.Image;
            step.TemplateName = "캡처한 이미지";
            step.CaptureDpi = capture.Dpi;
            RefreshSteps(steps.IndexOf(step));
        }
        finally { configuringStep = false; }
    }

    async void SelectEditorRange(object sender, RoutedEventArgs e)
    {
        if (configuringStep || !Commit() || editingStep is not { DesktopSearch: true } step) return;
        configuringStep = true;
        try
        {
            var capture = await SelectDesktop("image");
            if (closed || capture?.Rect is not [int x, int y, int width, int height]) return;
            RememberSteps();
            (step.RegionX, step.RegionY, step.RegionWidth, step.RegionHeight) = (x, y, width, height);
            RefreshSteps(steps.IndexOf(step));
        }
        finally { configuringStep = false; }
    }



    void RememberSteps()
    {
        if (undoSteps.Count >= 20)
        {
            var recent = undoSteps.Take(19).Reverse().ToArray();
            undoSteps.Clear();
            foreach (var snapshot in recent) undoSteps.Push(snapshot);
        }
        undoSteps.Push(steps.Select(Clone).ToList());
    }

    void UndoSteps(object sender, RoutedEventArgs e)
    {
        if (!undoSteps.TryPop(out var snapshot)) return;
        editingStep = null;
        steps.Clear();
        steps.AddRange(snapshot);
        RefreshSteps();
    }



    void RepeatSection(object sender, RoutedEventArgs e)
    {
        if (!Commit() || steps.Count == 0) return;
        string? group = editingStep?.RepeatGroupId;
        int start = group == null ? -1 : steps.FindIndex(step => step.RepeatGroupId == group);
        int end = group == null ? -1 : steps.FindLastIndex(step => step.RepeatGroupId == group);
        int times = group == null ? 2 : Math.Max(2, editingStep!.RepeatGroupCount);
        var panel = new StackPanel();
        var summary = Heading("", 15);
        summary.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(summary);
        var visible = Enumerable.Range(0, steps.Count).Where(i => !imageEditor || TaskOf(steps[i]) == imageTask).ToArray();
        var rows = new StackPanel();
        var scroll = new ScrollViewer { Content = rows, MaxHeight = Math.Clamp(SystemParameters.WorkArea.Height - 340, 95, 300),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 10, 0, 6) };
        panel.Children.Add(scroll);
        var countRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
        var count = Heading("", 15);
        count.VerticalAlignment = VerticalAlignment.Center;
        count.MinWidth = 76;
        count.TextAlignment = TextAlignment.Center;
        var minus = MakeButton("−", () => {});
        var plus = MakeButton("+", () => {});
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Hex("#C93751"), Margin = new Thickness(0, 8, 0, 0) };
        minus.Click += (_, _) => { times = Math.Max(2, times - 1); RefreshSelection(); };
        plus.Click += (_, _) => { times = Math.Min(10000, times + 1); RefreshSelection(); };
        System.Windows.Automation.AutomationProperties.SetName(minus, "반복 횟수 줄이기");
        System.Windows.Automation.AutomationProperties.SetName(plus, "반복 횟수 늘리기");
        countRow.Children.Add(minus);
        countRow.Children.Add(count);
        countRow.Children.Add(plus);
        foreach (int value in new[] { 2, 5, 10, 20 })
        {
            var quick = MakeButton($"{value}회", () => { times = value; RefreshSelection(); });
            quick.Margin = new Thickness(6, 0, 0, 0);
            countRow.Children.Add(quick);
        }
        panel.Children.Add(countRow);
        panel.Children.Add(error);
        foreach (int rowIndex in visible)
        {
            var button = MakeButton("", () =>
            {
                if (start < 0 || end >= 0) { start = rowIndex; end = -1; }
                else { end = Math.Max(start, rowIndex); start = Math.Min(start, rowIndex); }
                RefreshSelection();
            });
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.Margin = new Thickness(0, 0, 6, 4);
            rows.Children.Add(button);
        }
        void RefreshSelection()
        {
            summary.Text = start < 0 ? "반복할 첫 동작을 선택하세요" :
                end < 0 ? $"{start + 1}번부터 · 마지막 동작을 선택하세요" : $"{start + 1}~{end + 1}번 동작을 {times}회 반복";
            count.Text = $"{times}회";
            minus.IsEnabled = times > 2;
            plus.IsEnabled = times < 10000;
            error.Text = "";
            for (int rowIndex = 0; rowIndex < rows.Children.Count; rowIndex++)
            {
                int index = visible[rowIndex];
                var button = (Button)rows.Children[rowIndex];
                bool chosen = start >= 0 && index >= start && index <= Math.Max(start, end);
                string edge = index == start && index == end ? "  ·  처음과 끝" :
                    index == start ? "  ·  시작" : index == end ? "  ·  끝" : "";
                button.Content = $"{index + 1}. {StepTitle(index)}{edge}";
                button.Background = Hex(chosen ? "#E9F0FF" : "#FFFFFF");
                button.BorderBrush = Hex(chosen ? "#8BA8F5" : "#D6E0F0");
            }
        }
        var dialog = Form("반복할 동작 묶기", panel, () =>
        {
            if (start < 0 || end < 0) { error.Text = "목록에서 첫 동작과 마지막 동작을 선택하세요."; return false; }
            if (imageEditor && ((ImageParent(steps[start]) is { } parent && steps.IndexOf(parent) < start && !MacroJob.IsImage(steps[start])) ||
                (end + 1 < steps.Count && TaskOf(steps[end + 1]) == imageTask && !MacroJob.IsImage(steps[end + 1]) &&
                    ImageParent(steps[end + 1]) is { } preceding && steps.IndexOf(preceding) >= start)))
            {
                error.Text = "이미지와 그 아래 행동을 함께 선택해 주세요.";
                return false;
            }
            var candidate = new MacroJob { Steps = steps.Select(Clone).ToList() };
            if (!SetRepeatRange(candidate.Steps, start, end, times, out string reason, group) ||
                !MacroPreparation.ExpandGroups(candidate, out reason))
            {
                error.Text = reason;
                return false;
            }
            RememberSteps();
            SetRepeatRange(steps, start, end, times, out _, group);
            RefreshSteps(start);
            return true;
        }, applyLabel: "반복 적용");
        dialog.Width = 570;
        if (group != null)
        {
            panel.Children.Add(MakeButton("선택한 단계의 반복 묶음 해제", () =>
            {
                RememberSteps();
                foreach (var step in steps.Where(step => step.RepeatGroupId == group))
                {
                    step.RepeatGroupId = null;
                    step.RepeatGroupCount = 1;
                }
                RefreshSteps(Math.Max(0, steps.IndexOf(editingStep!)));
                dialog.DialogResult = true;
            }));
        }
        RefreshSelection();
        int firstVisible = Array.IndexOf(visible, start);
        if (firstVisible >= 0) dialog.Loaded += (_, _) => ((Button)rows.Children[firstVisible]).BringIntoView();
        dialog.ShowDialog();
    }

    internal static bool SetRepeatRange(List<MacroStep> list, int start, int end, int times, out string error, string? editingGroup = null)
    {
        error = "";
        if (start < 0 || end < start || end >= list.Count || times is < 2 or > 10000)
        {
            error = "반복할 동작과 횟수를 확인해 주세요.";
            return false;
        }
        var section = list.GetRange(start, end - start + 1);
        var groups = section.Select(step => step.RepeatGroupId).OfType<string>().Where(id => id != editingGroup).ToHashSet();
        if (list.Take(start).Concat(list.Skip(end + 1)).Any(step => step.RepeatGroupId is { } id && groups.Contains(id)))
        {
            error = "기존 반복 묶음을 포함하려면 그 묶음 전체를 선택하세요.";
            return false;
        }
        if (editingGroup != null)
            foreach (var step in list.Where(item => item.RepeatGroupId == editingGroup))
            {
                step.RepeatGroupId = null;
                step.RepeatGroupCount = 1;
            }
        string group = Guid.NewGuid().ToString("N");
        foreach (var step in section)
        {
            step.RepeatGroupId = group;
            step.RepeatGroupCount = times;
        }
        return true;
    }



    async void EditAdvanced(object sender, RoutedEventArgs e)
    {
        if (configuringStep || !Commit() || editingStep == null) return;
        var original = editingStep;
        if (original.Action == "키 입력" && original.Keys.Count > 0)
        {
            var input = new PickerStep { Kind = "KeyTap", Code = original.Keys[^1], Extended = original.ExtendedKey,
                Modifiers = [..original.Keys.Take(original.Keys.Count - 1)], HoldMs = original.Value,
                RepeatCount = original.ActionRepeat, Delay = original.DelayBefore };
            ShowInputPicker(workspaceNumber, original.UseFoundTarget, changed =>
            {
                int position = steps.IndexOf(original);
                if (position < 0) return;
                changed.ImageTab = original.ImageTab;
                changed.ImageCardAction = original.ImageCardAction;
                changed.RepeatGroupId = original.RepeatGroupId;
                changed.RepeatGroupCount = original.RepeatGroupCount;
                changed.DelayAfter = original.DelayAfter;
                RememberSteps();
                steps[position] = changed;
                RefreshSteps(position);
            }, input, original);
            return;
        }
        var step = Clone(original);
        if (original.Action == "드래그")
        {
            if (!await PickDrag(step)) return;
        }
        else if (!await ConfigureAdvanced(step)) return;
        int index = steps.IndexOf(original);
        if (index < 0) return;
        RememberSteps();
        steps[index] = step;
        editingStep = null;
        RefreshSteps(index);
    }

    async Task<bool> ConfigureAdvanced(MacroStep step)
    {
        configuringStep = true;
        try
        {
            if (MacroJob.IsImage(step))
            {
                if (string.IsNullOrEmpty(step.Template) || !step.DesktopSearch)
                {
                    var capture = await SelectDesktop("image");
                    if (capture?.Image == null || !ConfirmDesktopImage(capture)) return false;
                    if (!step.DesktopSearch) step.RegionX = step.RegionY = step.RegionWidth = step.RegionHeight = 0;
                    step.DesktopSearch = true;
                    step.CaptureDpi = capture.Dpi;
                    step.Template = capture.Image;
                    step.TemplateName = "캡처한 이미지";
                }
                var panel = new StackPanel();
                panel.Children.Add(new Image { Source = DecodePreview(step.Template), MaxHeight = 105 });
                var timeout = new TextBox { Text = (step.Value > 0 ? step.Value / 1000d : 30).ToString() };
                var threshold = new TextBox { Text = ((step.ImageThreshold ?? step.Threshold / 100d) * 100).ToString("0.####") };
                var forever = new CheckBox { Content = "시간 제한 없이 기다리기", IsChecked = step.WaitWithoutLimit };
                var failure = Choices(step.SkipNextOnTimeout ? 2 : step.SkipOnTimeout ? 1 : 0,
                    "작업 정지", "다음 단계 실행", "바로 다음 동작 건너뛰기");
                var rearm = new CheckBox { Content = "같은 이미지가 계속 보여도 한 번만 실행", IsChecked = step.RearmOnDisappearance };
                var region = new TextBox { Text = step.RegionWidth > 0 ? $"{step.RegionX},{step.RegionY},{step.RegionWidth},{step.RegionHeight}" : "" };
                Field(panel, "최대 대기 (초)", timeout);
                panel.Children.Add(forever);
                Field(panel, "이미지 일치 기준 (%)", threshold);
                Field(panel, "검색 범위 (X,Y,너비,높이)", region);
                var options = new StackPanel();
                var scales = new TextBox { Text = FormatImageNumbers(step.ImageScales ?? [.8,.9,1,1.1,1.2]) };
                var offset = new TextBox { Text = FormatImageNumbers(step.ImageOffset ?? [.5,.5]) };
                var stable = new TextBox { Text = step.ImageStableFrames.ToString() };
                Field(options, "배율 후보 (공백으로 구분)", scales);
                Field(options, "클릭 위치 비율 X Y (0~1)", offset);
                Field(options, "연속 인식 횟수", stable);
                panel.Children.Add(new Expander { Header = "원본 인식 설정", Content = options, Margin = new Thickness(0, 8, 0, 4) });
                Field(panel, "시간 초과 시", failure);
                if (step.Action == "이미지 기다리기") panel.Children.Add(rearm);
                var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Hex("#C93751") };
                panel.Children.Add(error);
                return Form(step.Action, panel, () =>
                {
                    var values = region.Text.Split(',', StringSplitOptions.TrimEntries);
                    int[] area = new int[4];
                    bool validArea = string.IsNullOrWhiteSpace(region.Text) ||
                        values.Length == 4 && values.Select((part, i) => int.TryParse(part, out area[i])).All(ok => ok) &&
                        area[2] > 0 && area[3] > 0;
                    if (!double.TryParse(timeout.Text, out double seconds) || !double.IsFinite(seconds) || seconds is < 0.1 or > 86400 ||
                        !double.TryParse(threshold.Text, out double score) || !double.IsFinite(score) || score is < 1 or > 100 || !validArea)
                    {
                        error.Text = "대기 시간은 0.1~86,400초, 일치 기준은 1~100%로 입력해 주세요. 범위를 비우면 화면 전체를 검색합니다.";
                        return false;
                    }
                    var scaleValues = ParseImageNumbers(scales.Text);
                    var offsets = ParseImageNumbers(offset.Text);
                    if (scaleValues is not { Length: >= 1 and <= 25 } || scaleValues.Any(value => value is < .2 or > 4) ||
                        offsets is not { Length: 2 } || offsets.Any(value => value is < 0 or > 1) ||
                        !int.TryParse(stable.Text, out int hits) || hits is < 1 or > 100)
                    {
                        error.Text = "배율은 0.2~4, 위치는 0~1 사이의 숫자 두 개, 연속 인식은 1~100회로 입력해 주세요.";
                        return false;
                    }
                    step.Value = (int)(seconds * 1000);
                    step.ImageThreshold = score / 100;
                    step.Threshold = (int)Math.Round(score);
                    step.ImageScales = scaleValues;
                    step.ImageOffset = offsets;
                    step.ImageStableFrames = hits;
                    step.WaitWithoutLimit = forever.IsChecked == true;
                    step.SkipOnTimeout = failure.SelectedIndex != 0;
                    step.SkipNextOnTimeout = failure.SelectedIndex == 2;
                    step.RearmOnDisappearance = rearm.IsChecked == true;
                    (step.RegionX, step.RegionY, step.RegionWidth, step.RegionHeight) = (area[0], area[1], area[2], area[3]);
                    return true;
                }).ShowDialog() == true;
            }
            if (step.Action is "키 입력" or "문자 입력")
            {
                if (!step.UseFoundTarget && ResolveWorkWindow(step) == 0)
                {
                    var window = ChooseWindow("키·문자를 보낼 창 선택");
                    if (window == 0 || !Routing.CaptureClient(step, window, 0, 0)) return false;
                }
                var panel = new StackPanel();
                var value = new TextBox { MaxLength = step.Action == "문자 입력" ? 256 : 80,
                    Text = step.Action == "문자 입력" ? step.InputText :
                    string.Join("+", step.Keys.Select(KeyInterop.KeyFromVirtualKey)) };
                var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Hex("#C93751") };
                Field(panel, step.Action == "키 입력" ? "키 이름 (예 Ctrl+Enter, A, Space)" : "입력할 문자", value);
                panel.Children.Add(error);
                return Form(step.Action, panel, () =>
                {
                    if (step.Action == "문자 입력")
                    {
                        step.InputText = value.Text;
                        return step.InputText.Length > 0;
                    }
                    var parts = value.Text.Split('+', StringSplitOptions.TrimEntries);
                    var keys = parts.Select(part => part.ToLowerInvariant() switch
                    {
                        "ctrl" or "control" => 0x11, "shift" => 0x10,
                        _ => Enum.TryParse<Key>(part, true, out var key) && Enum.IsDefined(key) ? KeyInterop.VirtualKeyFromKey(key) : 0
                    }).ToList();
                    if (keys.Count is < 1 or > 4 || keys.Any(key => key is < 1 or > 254 or 0x12 or 0xA4 or 0xA5) || keys.Distinct().Count() != keys.Count)
                    {
                        error.Text = "키 이름을 확인해 주세요. 이 방식에서는 Alt 조합을 지원하지 않습니다.";
                        return false;
                    }
                    step.Keys = keys;
                    return true;
                }).ShowDialog() == true;
            }
            var location = await SelectDesktop("point");
            if (location == null) return false;
            int dx = step.EndX - step.X, dy = step.EndY - step.Y;
            if (!BindScreenPosition(step, location)) return false;
            pickedClickPreview = location.Image ?? "";
            step.EndX = step.X + dx; step.EndY = step.Y + dy;
            return true;
        }
        finally { configuringStep = false; }
    }

    static string FormatImageNumbers(double[] values) => string.Join(" ", values.Select(value =>
        value.ToString("G", System.Globalization.CultureInfo.InvariantCulture)));

    static double[]? ParseImageNumbers(string text)
    {
        var values = new List<double>();
        foreach (var part in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!double.TryParse(part, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value)) return null;
            values.Add(value);
        }
        return values.ToArray();
    }

    async void PreviewStep(object sender, RoutedEventArgs e)
    {
        if (configuringStep || !Commit() || editingStep == null) return;
        if (MacroJob.IsImage(editingStep))
        {
            var stepToFind=Clone(editingStep);
            if (stepToFind.DesktopSearch)
            {
                await PreviewWorkImage(stepToFind);
                return;
            }
            var target=new PointerSlot(0);
            if(!Routing.Resolve(target,stepToFind)||IsProtected(target.Target))
            {Notify("대상 창을 읽을 수 없습니다",true);return;}
            configuringStep=true;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            try
            {
                var result=await ImageSearch.SearchAsync(target.Target,
                    new Rectangle(stepToFind.RegionX,stepToFind.RegionY,stepToFind.RegionWidth,stepToFind.RegionHeight),
                    stepToFind.Template,stepToFind.Threshold,timeout.Token).WaitAsync(timeout.Token);
                Notify(result is System.Drawing.Point match?$"이미지 발견 · 창 안쪽 {match.X}, {match.Y}":"일치하는 이미지가 없습니다");
            }
            catch(Exception ex){Notify("찾기 실패 · "+ex.Message,true);}
            finally{configuringStep=false;}
            return;
        }
        int id = TargetSlot.SelectedIndex + 1;
        if (id == selected || Busy(id) || independentMouse?.Number == id)
        {
            Notify("직접 사용 중이거나 실행 중인 번호는 미리 실행할 수 없습니다", true);
            return;
        }
        var step = Clone(editingStep);
        var preview = new List<MacroStep>();
        if (step.UseFoundTarget || step.Action == "찾은 위치 클릭")
        {
            var image = ImageParent(editingStep) ?? steps.Take(steps.IndexOf(editingStep)).LastOrDefault(item => item.Action == "이미지 기다리기");
            if (image == null) { Notify("앞 단계에 이미지 검색이 필요합니다", true); return; }
            preview.Add(Clone(image));
        }
        preview.Add(step);
        foreach (var item in preview) { item.RepeatGroupId = null; item.RepeatGroupCount = 1; item.ActionRepeat = 1; item.RepeatWhileVisible = false; }
        var job = new MacroJob { Steps = preview };
        await PrepareAndStartJob(id, job, "선택한 단계 확인");
    }
}
