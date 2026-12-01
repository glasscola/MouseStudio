using System.Windows;
using System.Windows.Controls;

namespace MouseLab5;

public partial class StudioWindow
{
    bool recording;
    LoopDesk.Recorder? originalRecorder;
    Window? recordingHint;
    MacroStep? recordingCard;

    void RecordToggle(object sender, RoutedEventArgs e) => ToggleRecording();

    void ToggleRecording(MacroStep? card = null)
    {
        if (recording) { EndRecording(); return; }
        if (configuringStep || workspaceDialog || !Commit()) return;
        if (imageEditor && card == null)
        {
            Notify("이미지 카드에서 행동 추가 → 녹화를 눌러 주세요", true);
            return;
        }
        try
        {
            originalRecorder = new LoopDesk.Recorder(new LoopDesk.Macro(), 0, hwnd, IsRecordingControlKey,
                captureTargets: true);
        }
        catch (Exception error)
        {
            Notify("녹화를 시작하지 못했습니다 · " + error.Message, true);
            return;
        }
        recording = true;
        recordingCard = card;
        string shortcut = presetStore.Hotkeys.GetValueOrDefault(403, "F9");
        RecordButton.Content = "녹화 종료";
        Notify($"녹화 중 · {shortcut} 종료");
        Hide();
        ShowRecordingHint(shortcut);
    }

    void EndRecording(bool fromShortcut = false)
    {
        if (!recording || originalRecorder == null) return;
        recording = false;
        var source = originalRecorder.Finish(fromShortcut);
        if (recordingHint is { } hint)
        {
            recordingHint = null;
            hint.Close();
        }
        originalRecorder = null;
        int count = 0;
        try
        {
            var captured = ConvertRecording(source);
            if (captured.Count + steps.Count > 10000) throw new InvalidDataException("편집할 수 있는 최대 단계 수는 10,000개입니다.");
            if (source.Count > 0 && captured.Count == 0) Notify("연결 가능한 앱에서 녹화한 동작이 없습니다", true);
            if (captured.Count > 0)
            {
                AppendEditorActions(captured, recordingCard);
                count = captured.Count;
            }
        }
        catch (InvalidDataException error) { Notify(error.Message, true); }
        RecordButton.Content = "녹화";
        recordingCard = null;
        Show();
        WindowState = WindowState.Normal;
        Activate();
        OpenMacroEditor(this, new RoutedEventArgs());

        if (count > 0) Notify($"녹화 완료 · {count}개 동작 추가");
        else if (source.Count == 0) Notify("녹화한 동작이 없습니다");
    }

    void UnhookRecording()
    {
        recording = false;
        originalRecorder?.Dispose();
        recordingHint?.Close();
        recordingHint = null;
    }

    void ShowRecordingHint(string shortcut)
    {
        var panel = new DockPanel { Margin = new Thickness(14) };
        var stop = MakeButton($"녹화 끝내기 · {shortcut}", () => EndRecording(), true);
        DockPanel.SetDock(stop, Dock.Right);
        panel.Children.Add(stop);
        panel.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = "●  녹화 중", Foreground = Hex("#AA2540"), FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center
        });
        var hint = new Window
        {
            Title = "녹화 중", Content = panel, SizeToContent = SizeToContent.WidthAndHeight,
            ShowActivated = false, ShowInTaskbar = false, Topmost = true,
            ResizeMode = ResizeMode.NoResize, WindowStyle = WindowStyle.None,
            Background = Hex("#F8FAFF"), FontFamily = FontFamily
        };
        recordingHint = hint;
        var screen = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
        hint.SourceInitialized += (_, _) => FitWindowToWorkArea(hint, screen, center: false);
        hint.Loaded += (_, _) => FitWindowToWorkArea(hint, screen, center: false);
        hint.Closing += (_, e) =>
        {
            if (!recording) return;
            e.Cancel = true;
            Dispatcher.BeginInvoke(new Action(() => EndRecording()));
        };
        hint.Show();
    }

    internal static List<MacroStep> ConvertRecording(IEnumerable<LoopDesk.Step> source)
    {
        var parsed = new List<MacroStep>();
        long delay = 0;
        foreach (var input in source)
        {
            delay += input.Delay;
            var step = BindRecordedInput(input);
            if (step == null) continue;
            step.DelayBefore = parsed.Count == 0 ? 0 : (int)Math.Min(86400000, delay);
            parsed.Add(step);
            delay = 0;
        }
        return parsed;
    }

    static MacroStep? BindRecordedInput(LoopDesk.Step input)
    {
        var step = new MacroStep
        {
            Action = input.Kind switch
            {
                "Down" => "마우스 버튼 누름", "Up" => "마우스 버튼 뗌",
                "Move" => "기록된 마우스 이동", "Wheel" => "기록된 스크롤",
                "HWheel" => "기록된 가로 스크롤", "KeyDown" => "키 누름", "KeyUp" => "키 뗌",
                _ => throw new InvalidDataException("지원하지 않는 녹화 동작입니다.")
            },
            RecordedKind = input.Kind, InputCode = input.Code, InputScan = input.Scan,
            ExtendedKey = input.Extended, DelayBefore = input.Delay, DelayAfter = 0
        };
        return Routing.CaptureClient(step, input.CapturedWindow,
            input.CapturedClientX, input.CapturedClientY) ? step : null;
    }

    bool IsRecordingControlKey(int key)
    {
        uint current = Native.NOREPEAT;
        if ((Native.GetAsyncKeyState(0x11) & 0x8000) != 0) current |= Native.CONTROL;
        if ((Native.GetAsyncKeyState(0x12) & 0x8000) != 0) current |= Native.ALT;
        if ((Native.GetAsyncKeyState(0x10) & 0x8000) != 0) current |= Native.SHIFT;
        return HotkeyRows().Any(row => ParseHotkey(presetStore.Hotkeys.GetValueOrDefault(row.Id, row.Default), out var mods, out var vk)
            && vk == (uint)key && mods == current);
    }
}
