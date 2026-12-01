using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace MouseLab5;

public partial class StudioWindow
{
    internal static void VerifyInterface(string reportPath)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        StudioWindow? window = null;
        try
        {
            window = new StudioWindow();
            new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
            window.BuildLayoutReport(reportPath);
        }
        catch (Exception exception)
        {
            File.WriteAllText(reportPath, JsonSerializer.Serialize(new { passed = false, error = exception.ToString() }));
        }
        finally { window?.Close(); app.Shutdown(); }
    }

    void BuildLayoutReport(string path)
    {
        if (Content is not FrameworkElement layout) throw new InvalidOperationException("화면 콘텐츠를 찾지 못했습니다");

        var brandPresent = Title == "멀티 마우스 매크로" && Icon != null;
        presetStore = new PresetStore();
        LoadEditorNumber(1);
        bool mouseOpensFirst = MouseDashboard.Visibility == Visibility.Visible && MacroPage.Visibility == Visibility.Collapsed &&
            DashboardTitle.Text.StartsWith("1번") && slotRows.Count == 5;
        SelectWorkspace(2);
        bool emptyStateActions = DashboardCreate.Visibility == Visibility.Visible &&
            DashboardAssign.Visibility == Visibility.Visible && DashboardRun.Visibility == Visibility.Collapsed;
        using var bitmap = new System.Drawing.Bitmap(16, 16);
        using var stream = new MemoryStream();
        bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
        string captured = Convert.ToBase64String(stream.ToArray());
        OpenMacroEditor(this, new RoutedEventArgs());
        SwitchMacroEditor(true);
        bool imageTabAloneDoesNotCapture = steps.Count == 0 && ImageFooter.Visibility == Visibility.Visible &&
            ClickPalette.Visibility == Visibility.Collapsed;
        AppendCapturedImage(captured, "완료.png", 96);
        bool captureCreatesCard = MacroPage.Visibility == Visibility.Visible && workspaceNumber == 2 &&
            steps.Count == 1 && steps[0].Template == captured && EditorRun.IsEnabled && selected == 1;
        var owner = steps[0];
        actionPickerCard = owner;
        RefreshSteps();
        var actionButton = FindButton(StepList, "찾은 이미지 클릭");
        bool inlineActions = actionButton != null && FindButton(StepList, "녹화") != null;
        actionButton?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        bool cardActionAdded = steps.Count == 2 && steps[1].UseFoundTarget && steps[1].ImageCardAction;
        SwitchMacroEditor(false);
        bool clickTab = ClickPalette.Visibility == Visibility.Visible && ImageFooter.Visibility == Visibility.Collapsed && steps.Count == 0;
        AppendEditorActions([new() { Action = "딜레이", Value = 500, DelayAfter = 0 }]);
        EditActionRepeat.Text = "3";
        DelayBefore.Text = "0.25";
        bool editableClickRow = Commit() && steps[0].ActionRepeat == 3 && steps[0].DelayBefore == 250;
        SwitchMacroEditor(true);
        bool draftSurvived = steps.Count == 2 && steps[0].Template == captured;
        editorDrafts.Clear();
        bool draftNotAssigned = AssignedJob(2) == null;
        var picked = new List<MacroStep>();
        var picker = new InputPicker(this, null, (_, _) => {},
            input => picked.Add(ConvertPickedInput(input)), () => {});
        picker.CheckPick(65, 7, 120);
        picker.CheckMouse("오른쪽 클릭");
        picker.Detach();
        bool originalInputPicker = InputPicker.KeyCount == 108 && picked.Count == 2 &&
            picked[0].Action == "키 입력" && picked[0].Keys.SequenceEqual(new[]{65}) &&
            picked[0].ActionRepeat == 7 && picked[0].DelayBefore == 120 && picked[1].Button == "오른쪽";
        settingsDirectory = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, "v11-ui-" + Guid.NewGuid().ToString("N"));
        storeReady = true;
        bool mouseSpeedSaved = PointerSpeed(2) == 100 && SavePointerSpeed(2, 175) &&
            PointerSpeed(2) == 175 && PointerSpeed(3) == 100 &&
            PresetStore.Load(PresetPath).Mice[1]?.SpeedPercent == 175 &&
            PointerSpeedButton.Content is TextBlock { Text: "독립 조종 속도 · 175%" };
        AppendEditorActions([new MacroStep { Action = "키 입력", Keys = [65], UseFoundTarget = true }], owner);
        imageTaskNames.Add("팝업 확인");
        imageTask = 1;
        AppendCapturedImage(captured, "팝업.png", 96);
        bool taskTabsStaySeparate = StepList.Items.OfType<ListBoxItem>().Count(item => item.Tag is MacroStep) == 1 &&
            ReadJob()?.ImageTabs.SequenceEqual(new[] { "작업 1", "팝업 확인" }) == true;
        steps.RemoveAt(steps.Count - 1);
        imageTask = 0;
        RefreshSteps();
        ProfileName.Text = "확인 버튼";
        bool savedWithoutAssigning = SaveCurrentPreset() && AssignedJob(2) == null &&
            DashboardTask.Text == "적용한 매크로 없음";
        string? originalId = editingPresetId;
        bool savedUnified = AssignPreset(2, originalId) && PresetStore.Load(PresetPath).CreateRun(2)?.Steps.Select(step => step.Action)
            .SequenceEqual(new[] { "이미지 기다리기", "찾은 위치 클릭", "키 입력" }) == true;
        bool assignedToFourth = LinkCurrentMacro(4, requiresSave: false) && editingPresetId == originalId && workspaceNumber == 2 &&
            PresetStore.Load(PresetPath).Assignments[3] == originalId;
        ProfileName.Text = "확인 버튼 변경";
        bool sharedRename = SaveCurrentPreset() && DashboardTask.Text == "확인 버튼 변경" &&
            presetStore.Assignments[1] == originalId && presetStore.Assignments[3] == originalId;
        bool copiedSeparately = ReadJob() is { } copy && SaveMacro("확인 버튼 복사본", copy, null) &&
            editingPresetId != originalId && presetStore.Assignments[1] == originalId &&
            DashboardTask.Text == "확인 버튼 변경";
        TogglePointerNumber(this, new RoutedEventArgs());
        var numberSettings = PresetStore.Load(PresetPath).PointerNumbers;
        bool numberIsIndependent = !numberSettings[1] && numberSettings.Where((_,i)=>i!=1).All(show=>show) &&
            !pointers[1].ShowNumber && pointers[0].ShowNumber;
        SelectWorkspace(4);
        bool samePresetOpens = workspaceNumber == 4 && TargetSlot.SelectedIndex == 3 && steps.Count == 3 &&
            selected == 1 && ProfileName.Text == "확인 버튼 변경";
        string damaged = Path.Combine(SettingsDirectory, "이전 프리셋 fixture.json");
        File.WriteAllText(damaged, """
            {"QuickClicks":[{"Steps":[null]},{"Steps":[{"Action":"딜레이","Template":null,"Keys":null}]}]}
            """);
        var recovered = PresetStore.Load(damaged);
        bool damagedPresetIsolated = recovered.InvalidJobsRemoved == 1 && recovered.QuickClicks[0] == null &&
            recovered.QuickClicks[1]?.Steps.Single().Template == "";
        var grouped = new MacroJob { Steps =
        [
            new() { Action = "딜레이", Value = 50, RepeatGroupId = "test", RepeatGroupCount = 3 },
            new() { Action = "딜레이", Value = 70, RepeatGroupId = "test", RepeatGroupCount = 3 },
            new() { Action = "딜레이", Value = 90 }
        ] };
        bool boundaryRespected = !SetRepeatRange(grouped.Steps, 1, 2, 5, out _);
        bool rangeApplied = SetRepeatRange(grouped.Steps, 0, 1, 3, out _);
        var run = PresetStore.Copy(grouped);
        bool repeatsStayGrouped = MacroPreparation.ExpandGroups(run, out _) &&
            run.Steps.Select(step => step.Value).SequenceEqual(new[] { 50, 70, 50, 70, 50, 70, 90 }) &&
            grouped.Steps.Count == 3;
        var first = new MouseTestPointer();
        var second = new MouseTestPointer();
        first.Apply(new MouseDevices.Packet { X = 30, Buttons = 1 }, 100, 100);
        second.Apply(new MouseDevices.Packet { X = -25, Buttons = 0x400, Wheel = 120 }, 100, 100);
        bool mouseStatesIndependent = first.Position.X == .8 && first.Held == 1 && first.Scroll == 0 &&
            second.Position.X == .25 && second.Held == 0 && second.Scroll == 120;
        first.Apply(new MouseDevices.Packet { Buttons = 2 }, 100, 100);
        mouseStatesIndependent &= first.Held == 0 && second.Scroll == 120;
        enrollmentNumber = 2;
        EnrollMouse("fixture-device-A");
        enrollmentNumber = 4;
        EnrollMouse("fixture-device-A");
        bool deviceRegistrationPersists = PresetStore.Load(PresetPath).Mice[1]?.DeviceKey == "fixture-device-A" &&
            presetStore.Mice[3] == null && PointerSpeed(2) == 175;
        enrollmentNumber = 0;
        OpenMacroEditor(this, new RoutedEventArgs());
        SelectWorkspace(3);
        bool editingTabFollowsNumber = workspaceNumber == 3 && TargetSlot.SelectedIndex == 2 &&
            MacroPage.Visibility == Visibility.Visible && MouseDashboard.Visibility == Visibility.Collapsed;
        SelectWorkspace(2);
        editingTabFollowsNumber &= workspaceNumber == 2 && ProfileName.Text == "확인 버튼 변경" &&
            MacroPage.Visibility == Visibility.Visible && MouseDashboard.Visibility == Visibility.Collapsed;
        ShowMouseDashboard();
        SelectWorkspace(5);
        bool dashboardFollowsNumber = workspaceNumber == 5 && MouseDashboard.Visibility == Visibility.Visible &&
            MacroPage.Visibility == Visibility.Collapsed;
        ResetNewMacro(false);
        Help(this, new RoutedEventArgs());
        bool helpToggle = HelpLayer.Visibility == Visibility.Visible;
        Help(this, new RoutedEventArgs());
        helpToggle &= HelpLayer.Visibility == Visibility.Collapsed;
        PinEditorNumber(this, new RoutedEventArgs());
        bool pointerToggle = pointerPinned[4] &&
            DashboardPin.Content is TextBlock { Text: "포인터 숨기기" };
        PinEditorNumber(this, new RoutedEventArgs());
        pointerToggle &= !pointerPinned[4] &&
            DashboardPin.Content is TextBlock { Text: "포인터 표시" };
        AppendEditorActions([new() { Action = "딜레이", Value = 123 }]);
        DuplicateStep(this, new RoutedEventArgs());
        bool sequenceButtons = steps.Count == 2 && steps.All(step => step.Value == 123);
        DeleteStep(this, new RoutedEventArgs());
        sequenceButtons &= steps.Count == 1;
        UndoSteps(this, new RoutedEventArgs());
        sequenceButtons &= steps.Count == 2;
        ResetNewMacro(false);
        AppendEditorActions([new() { Action = "딜레이", Value = 50 }]);
        ProfileName.Text = "5번 연결 검증";
        UpdatePresetDirty();
        bool contextualSave = SaveMacroButton.Content is TextBlock { Text: "저장하고 5번에 연결" };
        SaveMacroButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        contextualSave &= PresetStore.Load(PresetPath).Assignments[4] == editingPresetId &&
            editingPresetId != null && slotMacroNames[4].Text == "5번 연결 검증" &&
            slotRunButtons[4].Visibility == Visibility.Visible && selected == 1;
        bool rawInputRegistered = rawMouseAvailable;
        int recognizedMouseDevices = mouseDeviceKeys.Count;
        StartMouseEnrollment(this, new RoutedEventArgs());
        bool enrollmentPadToggles = MouseEnrollPad.Visibility == Visibility.Visible;
        StartMouseEnrollment(this, new RoutedEventArgs());
        enrollmentPadToggles &= MouseEnrollPad.Visibility == Visibility.Collapsed;
        var firstDevice = connectedMouseKeys.OrderBy(key => key, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        independentPackagePresent = false;
        bool? detectedDeviceSaved = null;
        if (firstDevice != null)
        {
            var choice = BuildMouseDeviceChoices(5).First();
            choice.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            detectedDeviceSaved = PresetStore.Load(PresetPath).Mice[4]?.DeviceKey == firstDevice &&
                DeviceInfo.Text.StartsWith("장치 등록됨") &&
                IndependentControlInfoButton.Visibility == Visibility.Visible &&
                IndependentDriverInstallButton.Visibility == Visibility.Visible &&
                DeviceInfo.Text.Contains("독립 조종 드라이버 필요");
        }
        ResetNewMacro(false);
        var rows = new List<object>();
        bool settingsTabsFit = true;
        bool passed = editingTabFollowsNumber && dashboardFollowsNumber && savedWithoutAssigning && sharedRename && copiedSeparately && numberIsIndependent && brandPresent && mouseOpensFirst && mouseStatesIndependent && deviceRegistrationPersists && captureCreatesCard && imageTabAloneDoesNotCapture && inlineActions && cardActionAdded && clickTab &&
            editableClickRow && draftSurvived && taskTabsStaySeparate && draftNotAssigned &&
            repeatsStayGrouped && originalInputPicker && savedUnified && assignedToFourth && samePresetOpens &&
            boundaryRespected && rangeApplied && damagedPresetIsolated;
        foreach (var size in new[] { new Size(960, 620), new Size(1080, 720), new Size(1180, 820) })
        {
            ShowMouseDashboard();
            ApplyLayout(layout, size);
            bool sidebarFits = slotRows.Count == 5 && slotRows.All(row => row.ActualWidth >= 150) &&
                DashboardDirect.ActualHeight >= 40 && DashboardTitle.ActualWidth >= 200;
            OpenMacroEditor(this, new RoutedEventArgs());
            ApplyLayout(layout, size);
            bool editorFits = StepList.ActualHeight >= 60 && StepList.ActualWidth >= 200 &&
                EditorRun.ActualHeight >= 40 && EditorNumberTitle.ActualWidth >= 110;
            var headers = EditorSettingsTabs.Items.OfType<TabItem>().ToArray();
            bool styledTabs = headers.Length==3 && headers.All(tab =>
                tab.Template.FindName("Surface",tab) is Border { CornerRadius.TopLeft: > 0 } && tab.ActualHeight>=36);
            settingsTabsFit &= styledTabs && headers.Sum(tab=>tab.ActualWidth) <= EditorSettingsTabs.ActualWidth;
            rows.Add(new { width = size.Width, height = size.Height, sidebarFits, editorFits, styledTabs,
                editorHeight = StepList.ActualHeight });
            passed &= sidebarFits && editorFits;
        }
        SwitchMacroEditor(false);
        ProfileName.Text = "보존할 클릭 초안";
        AppendEditorActions([new MacroStep { Action = "딜레이", Value = 380 }]);
        SwitchMacroEditor(true);
        AppendCapturedImage(captured, "삭제 검증.png", 96);
        ProfileName.Text = "삭제할 이미지 매크로";
        bool deletePreservesOtherDraft = SaveCurrentPreset() && editingPresetId is { } deleting &&
            DeleteSavedPreset(deleting) && presetStore.Find(deleting) == null;
        SwitchMacroEditor(false);
        deletePreservesOtherDraft &= ProfileName.Text == "보존할 클릭 초안" && steps.SingleOrDefault()?.Value == 380;

        string recoveryPath = Path.Combine(SettingsDirectory, "복구 검증.json");
        var recoveryStore = new PresetStore();
        var recoveryPreset = new MacroPreset { Name = "복구할 작업", Macro = new MacroJob { Steps = [new() { Action = "딜레이" }] } };
        recoveryStore.Presets.Add(recoveryPreset);
        recoveryStore.Assignments[2] = recoveryPreset.Id;
        recoveryStore.Save(recoveryPath);
        recoveryStore.Save(recoveryPath);
        string goodBackup = File.ReadAllText(recoveryPath + ".bak");
        File.WriteAllText(recoveryPath, "{broken");
        var recoveredStore = PresetStore.Load(recoveryPath);
        bool backupRecovery = recoveredStore.RecoveredFromBackup && recoveredStore.Assignments[2] == recoveryPreset.Id;
        recoveredStore.Save(recoveryPath);
        backupRecovery &= !PresetStore.Load(recoveryPath).RecoveredFromBackup &&
            File.ReadAllText(recoveryPath + ".bak") == goodBackup &&
            Directory.EnumerateFiles(SettingsDirectory, "복구 검증.json.corrupt-*").Any();
        File.Delete(recoveryPath);
        backupRecovery &= PresetStore.Load(recoveryPath).RecoveredFromBackup;
        File.WriteAllText(recoveryPath + ".bak", "{broken too");
        bool bothCorruptReported = false;
        try { PresetStore.Load(recoveryPath); }
        catch (JsonException) { bothCorruptReported = true; }
        ResetBaseline();
        using var imageImport = JsonDocument.Parse("""
            {"images":{"fixture":{"data":"example","name":"검증 이미지"}},
             "steps":[{"kind":"image","image":"fixture","children":[{"kind":"text","text":"hello"}]}]}
            """);
        var imported = new List<MacroPreset>();
        var importErrors = new List<string>();
        ImportImageTab(imageImport.RootElement, imageImport.RootElement.GetProperty("images"), "창 없는 이미지 가져오기", imported, importErrors);
        var importedSteps = imported.SingleOrDefault()?.Macro.Steps;
        bool imageImportUsesFoundWindow = importErrors.Count == 0 && importedSteps is { Count: 2 } &&
            importedSteps[0].DesktopSearch && importedSteps[1].UseFoundTarget &&
            importedSteps[1].ImageCardAction && importedSteps.All(step => step.TargetHandle == 0);
        passed &= settingsTabsFit && deletePreservesOtherDraft && backupRecovery && bothCorruptReported &&
            emptyStateActions && contextualSave && rawInputRegistered && enrollmentPadToggles &&
            detectedDeviceSaved != false && helpToggle && pointerToggle && sequenceButtons && imageImportUsesFoundWindow && mouseSpeedSaved;
        File.WriteAllText(path, JsonSerializer.Serialize(new { passed, imageImportUsesFoundWindow, helpToggle, pointerToggle, sequenceButtons, emptyStateActions, contextualSave, rawInputRegistered, recognizedMouseDevices, enrollmentPadToggles, detectedDeviceSaved, deletePreservesOtherDraft, backupRecovery, bothCorruptReported, settingsTabsFit, editingTabFollowsNumber, dashboardFollowsNumber, savedWithoutAssigning, sharedRename, copiedSeparately, numberIsIndependent, brandPresent, mouseOpensFirst, mouseStatesIndependent, deviceRegistrationPersists, captureCreatesCard, imageTabAloneDoesNotCapture, inlineActions, cardActionAdded, clickTab, editableClickRow, draftSurvived, taskTabsStaySeparate,
            draftNotAssigned, originalInputPicker, savedUnified, assignedToFourth, samePresetOpens, boundaryRespected, mouseSpeedSaved,
            rangeApplied, repeatsStayGrouped, damagedPresetIsolated, layouts = rows }));
    }

    static Button? FindButton(ItemsControl host, string label)
    {
        Button? Search(object? element) => element switch
        {
            Button button when Equals(button.Content, label) => button,
            ListBoxItem item => Search(item.Content),
            Panel panel => panel.Children.Cast<UIElement>().Select(Search).FirstOrDefault(button => button != null),
            Decorator decorator => Search(decorator.Child),
            _ => null
        };
        return host.Items.Cast<object>().Select(Search).FirstOrDefault(button => button != null);
    }

    static void ApplyLayout(FrameworkElement layout,Size size)
    {
        layout.InvalidateMeasure();
        layout.Measure(size);
        layout.Arrange(new Rect(size));
        layout.UpdateLayout();
    }
}
