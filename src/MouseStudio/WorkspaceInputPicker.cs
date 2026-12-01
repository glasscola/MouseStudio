using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;

namespace MouseLab5;

internal sealed class PickerStep
{
    public string Kind = "", Value = "";
    public int Code, HoldMs, RepeatCount = 1, Delay, X, Y, Then, Else;
    public bool Extended, CurrentPointer, DoubleClick, Skip;
    public int[] Modifiers = [];
    public int EffectiveRepeats => Math.Max(1, RepeatCount);
}

public partial class StudioWindow
{
    void OpenEditorInput(object sender, RoutedEventArgs e)
    {
        if (workspaceDialog || configuringStep || !Commit()) return;
        ShowInputPicker(workspaceNumber, false, input => AppendEditorActions([input]));
    }

    void ShowInputPicker(int id, bool imageTarget, Action<MacroStep> add, PickerStep? initial = null, MacroStep? existing = null)
    {
        workspaceDialog = true;
        DesktopRecognition.Result? location = null;
        bool selectingLocation = false;
        var panel = new DockPanel { Margin = new Thickness(16) };
        var dialog = new Window
        {
            Title = $"{id}번 · 키·마우스 입력 설정", Owner = this, FontFamily = FontFamily,
            Width = Math.Min(1080, SystemParameters.WorkArea.Width - 44),
            Height = Math.Min(570, SystemParameters.WorkArea.Height - 44),
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            Content = panel
        };
        ApplyDialogTheme(dialog, panel);
        _ = new WindowInteropHelper(dialog).EnsureHandle();
        var locationButton = MakeButton("입력할 위치 찍기", () => {});
        var title = new TextBlock { Text = imageTarget ? "찾은 이미지의 위치에 입력" :
            $"{id}번 포인터 위치 사용", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        row.Children.Add(locationButton);
        row.Children.Add(title);
        DockPanel.SetDock(row, Dock.Top);
        panel.Children.Add(row);

        async void PickPoint(Window owner, Action<Native.Pt, nint> onPick)
        {
            if (selectingLocation) return;
            selectingLocation = true;
            try
            {
                var result = await SelectDesktop("point", owner);
                if (result?.Point is not [int x, int y] || !owner.IsLoaded) return;
                location = result;
                title.Text = $"화면 위치 지정 · {x}, {y}";
                onPick(new Native.Pt(x, y), (nint)result.Window);
            }
            finally { selectingLocation = false; }
        }
        locationButton.Click += (_, _) => PickPoint(dialog, (_, _) => {});
        dialog.PreviewKeyDown += (_, args) =>
        {
            if (args.Key != Key.F10 || args.IsRepeat) return;
            args.Handled = true;
            PickPoint(dialog, (_, _) => {});
        };
        var picker = new InputPicker(dialog, initial, PickPoint, input =>
        {
            if (selectingLocation) return;
            var step = ConvertPickedInput(input);
            if (location != null)
            {
                if (!BindScreenPosition(step, location))
                    throw new InvalidOperationException("입력할 위치를 다시 찍어 주세요.");
                if (input.Kind != "KeyTap") step.PreviewImage = location.Image ?? "";
            }
            else if (existing is { UseFoundTarget: false, TargetHandle: not 0 })
            {
                var target = new PointerSlot(0);
                if (!Routing.Resolve(target, existing) || !Routing.CaptureClient(step, target.Target, target.Client.X, target.Client.Y))
                    throw new InvalidOperationException("입력할 위치 찍기를 눌러 위치를 지정하세요.");
                step.UseMousePosition = existing.UseMousePosition;
            }
            else if (imageTarget)
            {
                step.UseFoundTarget = true;
                if (step.Action == "클릭") step.Action = "찾은 위치 클릭";
            }
            else
            {
                var memory = memories[id - 1];
                if (positioned[id - 1])
                    Routing.CaptureClient(step, (nint)memory.TargetHandle, memory.ClientX, memory.ClientY);
                step.UseMousePosition = true;
            }
            add(step);
        }, dialog.Close);
        picker.SetContext($"{id}번에 추가할 동작", "");
        picker.UseCompactLayout(dialog.Width < 780);
        panel.Children.Add(new ScrollViewer { Content = picker, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        // Leave emergency stop available while selecting keys.
        if (hwnd != 0)
        {
            foreach (var hotkey in HotkeyRows().Where(row => row.Id != 400)) Native.UnregisterHotKey(hwnd, hotkey.Id);
        }
        try { dialog.ShowDialog(); }
        finally
        {
            workspaceDialog = false;
            picker.Detach();
            if (!closed && hwnd != 0) RegisterInput();
        }
    }

    internal static MacroStep ConvertPickedInput(PickerStep input)
    {
        var step = new MacroStep { DelayBefore = input.Delay, DelayAfter = 0, ActionRepeat = input.EffectiveRepeats };
        if (input.Kind == "KeyTap")
        {
            step.Action = "키 입력";
            step.Keys = [..input.Modifiers, input.Code];
            step.ExtendedKey = input.Extended;
            step.Value = input.HoldMs;
        }
        else if (input.Kind == "Wheel")
        {
            step.Action = "스크롤";
            step.Value = input.Code;
        }
        else
        {
            step.Action = input.DoubleClick ? "더블 클릭" : "클릭";
            step.Button = input.Code switch { 2 => "오른쪽", 3 => "가운데", _ => "왼쪽" };
        }
        return step;
    }
}
