using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace MouseLab5;

public partial class StudioWindow
{
    void LoadEditorNumber(int id)
    {
        editorDrafts.Clear();
        workspaceNumber = id;
        TargetSlot.SelectedIndex = id - 1;
        enrollmentNumber = 0;
        RefreshDashboardTask();
        var preset = presetStore.Find(presetStore.Assignments[id - 1]);
        if (preset != null) LoadPreset(preset, confirm: false);
        else
        {
            var job = AssignedJob(id) ?? new MacroJob();
            LoadEditorKind(job);
            editingPresetId = null;
            editingStep = null;
            undoSteps.Clear();
            steps.Clear();
            steps.AddRange(job.Steps.Select(Clone));
            ProfileName.Text = steps.Count > 0 ? MacroType(job) : $"{id}번 매크로";
            Infinite.IsChecked = job.Repeat == 0;
            RepeatCount.Text = Math.Max(1, job.Repeat).ToString();
            PositionBasis.SelectedIndex = job.PositionMode == "마우스 위치" ? 1 : 0;
            editorInterval = job.Interval;
            RepeatInterval.Text = job.Interval.ToString();
            RefreshSteps();
            ResetBaseline();
        }
        HelpLayer.Visibility = Visibility.Collapsed;
        RenderWorkspace();
        RefreshDashboardTask();
    }

    void RefreshNumberControls()
    {
        if (workspaceNumber == 0) return;
        bool running = Busy(workspaceNumber);
        UpdateButtonText(EditorRun, running ? $"{workspaceNumber}번 중지" : $"{workspaceNumber}번에서 미리 실행");
        EditorRun.IsEnabled = independentMouse?.Number != workspaceNumber &&
            (running || steps.Count > 0 || OriginalSelection(workspaceNumber) != null);
        EditorPause.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        UpdateButtonText(EditorPause, paused.GetValueOrDefault(workspaceNumber) ||
            (OriginalSelection(workspaceNumber) is { } original && OriginalStatus(workspaceNumber, original) == "일시정지") ? "재개" : "일시 정지");
        RefreshMouseDashboard();
    }

    static void UpdateButtonText(Button button, string text, string? accessibleName = null)
    {
        if (button.Content is TextBlock existing && existing.Text == text &&
            System.Windows.Automation.AutomationProperties.GetName(button) == (accessibleName ?? text)) return;
        button.Content = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis };
        System.Windows.Automation.AutomationProperties.SetName(button, accessibleName ?? text);
    }

    void RunAssignedNumber(int id)
    {
        if (Busy(id)) { StopSlot(id); return; }
        if (configuringStep || workspaceDialog || recording) return;
        if (id != workspaceNumber || steps.Count == 0) { ToggleSlot(id); return; }
        if (ReadJob() is { } job) ToggleSlot(id, job);
    }

    void DirectEditorNumber(object sender, RoutedEventArgs e)
    {
        SelectPointer(workspaceNumber);
    }

    void PinEditorNumber(object sender, RoutedEventArgs e) => TogglePointer(workspaceNumber);

    void OpenPresetManagement(object sender, RoutedEventArgs e)
    {
        if (sender is not Button anchor) return;
        var menu = StyledMenu(anchor);
        void Add(string title, RoutedEventHandler handler)
        {
            var item = new MenuItem { Header = title };
            item.Click += handler;
            menu.Items.Add(item);
        }
        Add("새 매크로", (_, _) =>
        {
            if (ConfirmEditorChange()) { editorDrafts.Clear(); ResetNewMacro(imageEditor); }
        });
        Add("복사본 저장", DuplicateProfile);
        Add("파일에서 매크로 가져오기", ImportPresets);
        Add("현재 매크로 삭제", DeleteProfile);
        if (OriginalSelection(workspaceNumber) is { } kind)
            Add("이전 원본 작업 열기", (_, _) => OpenOriginal(workspaceNumber, kind, "open"));
        menu.IsOpen = true;
    }

    void AddEditorImageFromFile(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "찾을 이미지 열기", Filter = "그림|*.png;*.jpg;*.jpeg;*.bmp;*.gif" };
        if (dialog.ShowDialog(this) == true) AddEditorImageFile(dialog.FileName);
    }

    void AddEditorImageFile(string path)
    {
        if (configuringStep || workspaceDialog || recording || !Commit()) return;
        try
        {
            using var stream = File.OpenRead(path);
            if (stream.Length > 24_000_000) throw new InvalidDataException("24MB 이하 그림을 선택해 주세요");
            var source = System.Windows.Media.Imaging.BitmapDecoder.Create(stream,
                System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
                System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames[0];
            AppendCapturedImage(EncodeWorkImage(source), Path.GetFileName(path), 96);
        }
        catch (Exception error) { Notify("이미지를 열 수 없습니다 · " + error.Message, true); }
    }

    void PasteEditorImage()
    {
        if (configuringStep || workspaceDialog || recording || !Commit()) return;
        try
        {
            if (Clipboard.GetImage() is { } source) AppendCapturedImage(EncodeWorkImage(source), "붙여넣은 이미지", 96);
            else Notify("클립보드에 이미지가 없습니다", true);
        }
        catch (Exception error) { Notify("붙여넣기 실패 · " + error.Message, true); }
    }
}
