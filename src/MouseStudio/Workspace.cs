using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MouseLab5;

public partial class StudioWindow
{
    internal const string LatestDownloadUrl =
        "https://github.com/glasscola/MouseStudio/releases/latest/download/MouseStudio.exe";

    readonly List<Button> slotRows = [];
    readonly List<TextBlock> slotTitles = [];
    readonly List<TextBlock> slotStatuses = [];
    readonly List<TextBlock> slotMacroNames = [];
    readonly List<Button> slotRunButtons = [];
    readonly List<DockPanel> slotMacroPanels = [];
    int workspaceNumber;
    bool workspaceDialog;

    bool Busy(int id) => preparingJobs.ContainsKey(id) || slots[id - 1].Running || paused.GetValueOrDefault(id) || OriginalBusy(id);
    MacroJob? AssignedJob(int id) => presetStore.Find(presetStore.Assignments[id - 1])?.Macro ?? presetStore.QuickClicks[id - 1];

    static string Seconds(int milliseconds) => (milliseconds / 1000d).ToString("0.###");

    static string WorkSummary(MacroJob job)
    {
        var step = job.Steps.FirstOrDefault();
        if (step == null) return "빈 작업";
        if (MacroJob.IsImage(step)) return string.IsNullOrWhiteSpace(step.TemplateName) ? "이미지 감시" : step.TemplateName;
        if (job.Steps.Count == 1 && step.Action is "클릭" or "더블 클릭" or "누르기" or "우클릭" or "가운데 클릭")
            return $"{ClickLabel(step)} · {(job.Repeat == 0 ? "계속 반복" : $"{job.SingleActionTotal}회")}";
        return $"{job.Steps.Count}개 동작";
    }

    static string ClickLabel(MacroStep step) => step.Action switch
    {
        "우클릭" => "오른쪽 클릭",
        "가운데 클릭" => "가운데 클릭",
        "누르기" => $"{step.Button} 누르기",
        "더블 클릭" => $"{step.Button} 더블 클릭",
        _ => $"{step.Button} 클릭"
    };

    static BitmapSource? DecodePreview(string encoded)
    {
        if (string.IsNullOrEmpty(encoded)) return null;
        try
        {
            using var stream = new MemoryStream(Convert.FromBase64String(encoded));
            var source = new BitmapImage();
            source.BeginInit();
            source.CacheOption = BitmapCacheOption.OnLoad;
            source.StreamSource = stream;
            source.EndInit();
            source.Freeze();
            return source;
        }
        catch (Exception) { return null; }
    }

    Button ActionButton(string glyph, string label, Action action, bool primary = false)
    {
        var button = MakeButton(label, action, primary);
        var face = new StackPanel { Orientation = Orientation.Horizontal };
        face.Children.Add(new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 15, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        face.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        button.Content = face;
        System.Windows.Automation.AutomationProperties.SetName(button, label);
        return button;
    }

    TextBlock Heading(string title, double size = 22) => new()
    {
        Text = title, FontSize = size, FontWeight = FontWeights.Bold,
        TextWrapping = TextWrapping.Wrap, Foreground = Hex("#172844")
    };

    Border WorkspaceCard(UIElement body, string background = "#FFFFFF") => new()
    {
        Style = (Style)FindResource("Card"), Child = body, Background = Hex(background),
        Padding = new Thickness(18), Margin = new Thickness(0, 0, 0, 12)
    };

    void BuildWorkspace()
    {
        for (int id = 1; id <= 5; id++)
        {
            int number = id;
            var title = Heading($"{id}번", 14);
            var status = Text("비어 있음", 12, "#4B607E");
            status.Margin = new Thickness(0, 4, 0, 0);
            var row = new StackPanel { MinWidth = 139 };
            row.Children.Add(title);
            row.Children.Add(status);
            var button = MakeButton("", () => SelectWorkspace(number));
            button.Content = row;
            button.MinHeight = 53;
            button.Padding = new Thickness(7,4,7,4);
            System.Windows.Automation.AutomationProperties.SetName(button, $"{id}번 마우스 설정");
            button.Margin = new Thickness(0, 0, 0, 8);
            var macroName = Text("", 12, "#4B607E");
            macroName.TextTrimming = TextTrimming.CharacterEllipsis;
            macroName.Margin = new Thickness(8, 0, 6, 0);
            macroName.VerticalAlignment = VerticalAlignment.Center;
            var run = MakeButton("실행", () =>
            {
                if (Busy(number)) StopSlot(number);
                else if (!configuringStep && !workspaceDialog && !recording) ToggleSlot(number);
            });
            run.MinHeight = 32;
            run.Padding = new Thickness(9, 3, 9, 3);
            DockPanel.SetDock(run, Dock.Right);
            var controls = new DockPanel { Margin = new Thickness(0, 0, 0, 9) };
            controls.Children.Add(run);
            controls.Children.Add(macroName);
            button.Margin = new Thickness(0, 0, 0, 2);
            MouseCards.Children.Add(new StackPanel { Margin = new Thickness(0, 0, 0, 5), Children = { button, controls } });
            slotRows.Add(button);
            slotTitles.Add(title);
            slotStatuses.Add(status);
            slotMacroNames.Add(macroName);
            slotRunButtons.Add(run);
            slotMacroPanels.Add(controls);
        }
        AllowDrop = true;
        PreviewDragOver += (_, args) =>
        {
            if (!MacroPage.IsVisible || !imageEditor || !args.Data.GetDataPresent(DataFormats.FileDrop)) return;
            args.Effects = workspaceDialog ? DragDropEffects.None : DragDropEffects.Copy;
            args.Handled = true;
        };
        PreviewDrop += (_, args) =>
        {
            if (!MacroPage.IsVisible || !imageEditor || workspaceDialog || args.Data.GetData(DataFormats.FileDrop) is not string[] { Length: 1 } files) return;
            args.Handled = true;
            AddEditorImageFile(files[0]);
        };
        PreviewKeyDown += (_, args) =>
        {
            if (args.Key != Key.V || Keyboard.Modifiers != ModifierKeys.Control ||
                !MacroPage.IsVisible || !imageEditor || args.OriginalSource is TextBox) return;
            PasteEditorImage();
            args.Handled = true;
        };
        LoadEditorNumber(1);
    }

    void SelectWorkspace(int id)
    {
        if (recording || configuringStep || workspaceDialog || id == workspaceNumber || !ConfirmEditorChange()) return;
        LoadEditorNumber(id);
    }

    void RefreshWorkspaceStatus()
    {
        for (int i = 0; i < slotRows.Count; i++)
        {
            int id = i + 1;
            var slot = slots[i];
            var job = jobs.GetValueOrDefault(id);
            var work = AssignedJob(id);
            string title = $"{id}번 · {MouseName(id)}";
            string status;
            if (IndependentPosition(id) != null) status = "독립 조종 중";
            else if (paused.GetValueOrDefault(id)) status = "일시 정지";
            else if (slot.Running && job != null)
            {
                if (job.Steps.Count == 1 && job.Steps[0].Action is "클릭" or "우클릭" or "가운데 클릭" or "더블 클릭" or "누르기")
                {
                    long sent = job.SingleActionProgress;
                    status = job.Repeat == 0 ? $"{sent}회 클릭" : $"클릭 중 · {sent}/{job.SingleActionTotal}회";
                }
                else status = slot.Status;
            }
            else if (OriginalSelection(id) is { } kind) status = OriginalStatus(id, kind);
            else if (slot.Status is not ("준비" or "대기" or "대상 미연결")) status = slot.Status;
            else status = work != null ? "대기" : "조종 대기";
            if (id == selected)
                status = Busy(id) ? $"직접 조종 중 · {status}" : "직접 조종 중";
            if (slotTitles[i].Text != title) slotTitles[i].Text = title;
            if (slotStatuses[i].Text != status) { slotStatuses[i].Text = status; slotStatuses[i].ToolTip = status; }
            var macroName = AssignedMacroName(id);
            if (slotMacroNames[i].Text != macroName)
                slotMacroNames[i].Text = (string)(slotMacroNames[i].ToolTip = macroName);
            slotRunButtons[i].Visibility = work != null || OriginalSelection(id) != null || Busy(id)
                ? Visibility.Visible : Visibility.Collapsed;
            slotMacroPanels[i].Visibility = slotRunButtons[i].Visibility;
            slotRunButtons[i].IsEnabled = independentMouse?.Number != id;
            UpdateButtonText(slotRunButtons[i], Busy(id) ? "중지" : "실행", $"{id}번 매크로 {(Busy(id) ? "중지" : "실행")}");
        }
        RefreshNumberControls();
    }

    void RenderWorkspace()
    {
        for (int i = 0; i < slotRows.Count; i++)
        {
            bool active = i + 1 == workspaceNumber;
            slotRows[i].Background = Hex(active ? "#E9F0FF" : "#F8FAFE");
            slotRows[i].BorderBrush = Hex(active ? "#8BA8F5" : "#E2E9F4");
        }

        RefreshWorkspaceStatus();
    }

    void OpenWorkspaceSettings(object sender, RoutedEventArgs e)
    {
        var menu = StyledMenu((Button)sender);
        void Add(string text, RoutedEventHandler handler)
        {
            var item = new MenuItem { Header = text };
            item.Click += handler;
            menu.Items.Add(item);
        }
        Add("포인터 색상으로 표시", SetColor);
        Add("포인터 숫자로 표시", SetNumber);
        Add("포인터 기본형으로 표시", SetNone);
        Add("단축키", EditHotkeys);
        Add("마우스 조합 저장·불러오기", EditLayouts);
        var version = typeof(StudioWindow).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion.Split('+')[0];
        var download = new MenuItem { Header = "최신 버전 다운로드", ToolTip = $"현재 버전 {version}" };
        download.Click += (_, _) => DownloadLatestVersion();
        menu.Items.Add(download);
        menu.IsOpen = true;
    }

    void DownloadLatestVersion()
    {
        try
        {
            Process.Start(new ProcessStartInfo(LatestDownloadUrl) { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Notify("다운로드 링크를 열지 못했습니다", true);
        }
    }

    bool ValidateWorkspaceTarget(MacroJob work)
    {
        if (work.Steps.Any(step => MacroJob.IsImage(step) && !step.DesktopSearch && step.TargetHandle == 0 && string.IsNullOrEmpty(step.TargetTitle)))
        {
            Notify("이미지를 찾을 창을 먼저 선택해 주세요", true);
            return false;
        }
        return true;
    }
}
