using System.Windows;
using System.Windows.Controls;

namespace MouseLab5;

public partial class StudioWindow
{
    string MouseName(int id) => presetStore.Mice[id - 1]?.Name ?? $"마우스 {id}";
    string? DeviceKey(int id) => presetStore.Mice[id - 1]?.DeviceKey;

    void SwitchByHotkey(int id) => SelectPointer(id);

    void ShowMouseDashboard()
    {
        MacroPage.Visibility = Visibility.Collapsed;
        MouseDashboard.Visibility = Visibility.Visible;
        SetTabAppearance(false);
        RefreshDashboardTask();
    }

    void BackToMouse(object sender, RoutedEventArgs e)
    {
        if (!configuringStep && !workspaceDialog && !recording) ShowMouseDashboard();
    }

    void OpenMacroEditor(object sender, RoutedEventArgs e)
    {
        if (configuringStep || workspaceDialog || recording) return;
        enrollmentNumber = 0;
        MouseDashboard.Visibility = Visibility.Collapsed;
        MacroPage.Visibility = Visibility.Visible;
        SetTabAppearance(true);
    }

    void RenameMouse(object sender, RoutedEventArgs e)
    {
        int index = workspaceNumber - 1;
        var name = new TextBox { Text = MouseName(workspaceNumber), MaxLength = 32 };
        Form("마우스 이름", name, () =>
        {
            var value = name.Text.Trim();
            if (value.Length == 0) return false;
            var previous = presetStore.Mice[index];
            presetStore.Mice[index] = (previous ?? new MouseRegistration(value, null)) with { Name = value };
            if (!SavePresetStore()) { presetStore.Mice[index] = previous; return false; }
            RenderWorkspace();
            return true;
        }, applyLabel: "저장").ShowDialog();
    }

    int PointerSpeed(int number) => IndependentMouseTarget.NormalizeSpeed(presetStore.Mice[number - 1]?.SpeedPercent ?? 100);

    void EditPointerSpeed(object sender, RoutedEventArgs e)
    {
        int number = workspaceNumber;
        var panel = new StackPanel();
        var label = Heading("", 17);
        var slider = new Slider { Minimum = 25, Maximum = 300, TickFrequency = 5, IsSnapToTickEnabled = true,
            Value = PointerSpeed(number), Margin = new Thickness(0, 14, 0, 14) };
        System.Windows.Automation.AutomationProperties.SetName(slider, "독립 조종 속도");
        void RefreshValue() => label.Text = $"{slider.Value:0}%";
        slider.ValueChanged += (_, _) => RefreshValue();
        RefreshValue();
        panel.Children.Add(label);
        panel.Children.Add(slider);
        panel.Children.Add(MakeButton("기본 속도 100%", () => slider.Value = 100));
        Form($"{number}번 마우스 독립 조종 속도", panel,
            () => SavePointerSpeed(number, (int)slider.Value), applyLabel: "저장").ShowDialog();
    }

    bool SavePointerSpeed(int number, int percent)
    {
        int index = number - 1;
        var previous = presetStore.Mice[index];
        int speed = IndependentMouseTarget.NormalizeSpeed(percent);
        if (speed == PointerSpeed(number)) return true;
        presetStore.Mice[index] = (previous ?? new MouseRegistration(MouseName(number), null)) with { SpeedPercent = speed };
        if (!SavePresetStore())
        {
            presetStore.Mice[index] = previous;
            return false;
        }
        RefreshWorkspaceStatus();
        return true;
    }

    void RefreshMouseDashboard()
    {
        int id = workspaceNumber;
        DashboardTitle.Text = $"{id}번 · {MouseName(id)}";
        DashboardStatus.Text = slotStatuses[id - 1].Text;
        bool busy = Busy(id);
        bool independent = independentMouse?.Number == id;
        UpdateButtonText(DashboardRun, $"{id}번 {(busy ? "중지" : "실행")}");
        DashboardRun.IsEnabled = !independent && (busy || AssignedJob(id) != null || OriginalSelection(id) != null);
        bool assigned = AssignedJob(id) != null || OriginalSelection(id) != null;
        DashboardRun.Visibility = assigned || busy ? Visibility.Visible : Visibility.Collapsed;
        DashboardEdit.Visibility = assigned ? Visibility.Visible : Visibility.Collapsed;
        DashboardCreate.Visibility = assigned ? Visibility.Collapsed : Visibility.Visible;
        UpdateButtonText(DashboardAssign, assigned ? "다른 매크로 연결 ▾" : "저장한 매크로 연결 ▾");
        DashboardPause.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        DashboardPause.Content = EditorPause.Content is TextBlock pause ? pause.Text : "일시 정지";
        UpdateButtonText(DashboardDirect, busy ? "작업 중지하고 직접 조종" : "직접 조종");
        DashboardDirect.IsEnabled = !independent && (busy || id != selected);
        UpdateButtonText(DashboardPin, pointerPinned[id - 1] ? "포인터 숨기기" : "포인터 표시");
        UpdateButtonText(PointerSpeedButton, $"독립 조종 속도 · {PointerSpeed(id)}%");
        PointerNumberButton.Visibility = mode == 1 ? Visibility.Visible : Visibility.Collapsed;
        UpdateButtonText(PointerNumberButton, presetStore.PointerNumbers[id - 1] ? "포인터 번호 숨기기" : "포인터 번호 보이기");
        RefreshDevicePanel();
    }

    string AssignedMacroName(int id) =>
        presetStore.Find(presetStore.Assignments[id - 1])?.Name ??
        (OriginalSelection(id) is { } kind ? OriginalTitle(kind) :
            AssignedJob(id) is { } job ? MacroType(job) : "적용한 매크로 없음");

    void RefreshDashboardTask()
    {
        if (workspaceNumber != 0) DashboardTask.Text = AssignedMacroName(workspaceNumber);
    }

    void OpenDashboardCreate(object sender, RoutedEventArgs e)
    {
        if (sender is not Button anchor || configuringStep || workspaceDialog || recording) return;
        var menu = StyledMenu(anchor);
        foreach (bool image in new[] { false, true })
        {
            var item = new MenuItem { Header = image ? "이미지 매크로" : "클릭 매크로" };
            item.Click += (_, _) =>
            {
                if (!ConfirmEditorChange()) return;
                editorDrafts.Clear();
                ResetNewMacro(image);
                UpdatePresetDirty();
                OpenMacroEditor(this, new RoutedEventArgs());
                ProfileName.Focus();
                ProfileName.SelectAll();
            };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    void TogglePointerNumber(object sender, RoutedEventArgs e)
    {
        int index = workspaceNumber - 1;
        bool previous = presetStore.PointerNumbers[index];
        presetStore.PointerNumbers[index] = !previous;
        if (!SavePresetStore()) { presetStore.PointerNumbers[index] = previous; return; }
        SetMode(mode, false);
        RefreshMouseDashboard();
    }

    void SetTabAppearance(bool editing)
    {
        MouseTab.Background = Hex(editing ? "#FFFFFF" : "#E9F0FF");
        MouseTab.BorderBrush = Hex(editing ? "#D4DFF6" : "#8BA8F5");
        MacroTab.Background = Hex(editing ? "#E9F0FF" : "#FFFFFF");
        MacroTab.BorderBrush = Hex(editing ? "#8BA8F5" : "#D4DFF6");
    }

    void OpenDashboardAssignment(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && !configuringStep && !workspaceDialog && !recording)
            OpenPresetPicker(button, workspaceNumber);
    }

    void RunDashboardMacro(object sender, RoutedEventArgs e)
    {
        if (!configuringStep && !workspaceDialog && !recording) ToggleSlot(workspaceNumber);
    }

    void EditAssignedMacro(object sender, RoutedEventArgs e)
    {
        if (configuringStep || workspaceDialog || recording) return;
        var assigned = presetStore.Assignments[workspaceNumber - 1];
        if (assigned != editingPresetId && !ConfirmEditorChange()) return;
        if (assigned != editingPresetId) LoadEditorNumber(workspaceNumber);
        OpenMacroEditor(sender, e);
    }
}
