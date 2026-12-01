using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace MouseLab5;

public partial class StudioWindow
{
    [StructLayout(LayoutKind.Sequential)]
    struct WindowBounds { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    static extern bool GetWindowRect(nint window, out WindowBounds bounds);

    [DllImport("user32.dll")]
    static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    static void FitWindowToWorkArea(Window window, System.Drawing.Rectangle work, bool center = true)
    {
        nint handle = new WindowInteropHelper(window).Handle;
        if (handle == 0) return;
        var dpi = VisualTreeHelper.GetDpi(window);
        int inset = 12;
        int maxWidth = Math.Max(1, work.Width - 2 * inset);
        int maxHeight = Math.Max(1, work.Height - 2 * inset);
        window.MinWidth = Math.Min(window.MinWidth, maxWidth / dpi.DpiScaleX);
        window.MinHeight = Math.Min(window.MinHeight, maxHeight / dpi.DpiScaleY);
        window.MaxWidth = maxWidth / dpi.DpiScaleX;
        window.MaxHeight = maxHeight / dpi.DpiScaleY;
        if (!GetWindowRect(handle, out var current)) return;
        int width = Math.Clamp(current.Right - current.Left, 1, maxWidth);
        int height = Math.Clamp(current.Bottom - current.Top, 1, maxHeight);
        int x = center ? work.Left + (work.Width - width) / 2 : work.Left + inset;
        int y = center ? work.Top + (work.Height - height) / 2 : work.Top + inset;
        SetWindowPos(handle, 0, x, y, width, height, 0x14); // Preserve activation and z-order.
    }

    ContextMenu StyledMenu(Button anchor) => new()
    {
        PlacementTarget = anchor,
        Style = (Style)FindResource("StudioMenu"),
        ItemContainerStyle = (Style)FindResource("StudioMenuItem")
    };

    void ApplyDialogTheme(Window dialog, UIElement body)
    {
        dialog.Resources.MergedDictionaries.Add(Resources);
        dialog.WindowStyle = WindowStyle.None;
        dialog.ShowInTaskbar = false;
        dialog.Background = Hex("#F5F7FC");
        dialog.Foreground = Foreground;
        dialog.FontFamily = FontFamily;
        dialog.FontSize = FontSize;
        var panel = new DockPanel();
        var header = new DockPanel { Background = Hex("#FFFFFF"), MinHeight = 48 };
        var exit = MakeButton("×", dialog.Close);
        exit.Style = (Style)FindResource("Quiet");
        exit.Width = 42;
        exit.Padding = new Thickness(0);
        System.Windows.Automation.AutomationProperties.SetName(exit,"닫기");
        DockPanel.SetDock(exit, Dock.Right);
        header.Children.Add(exit);
        var title = Heading(dialog.Title, 16);
        title.VerticalAlignment = VerticalAlignment.Center;
        title.Margin = new Thickness(16, 8, 8, 8);
        header.Children.Add(title);
        header.MouseLeftButtonDown += (_, e) =>
        {
            if (!e.Handled && e.ChangedButton == System.Windows.Input.MouseButton.Left)
            {
                try { dialog.DragMove(); }
                catch (InvalidOperationException) { }
            }
        };
        DockPanel.SetDock(header, Dock.Top);
        panel.Children.Add(header);
        panel.Children.Add(body);
        dialog.Content = new Border
        {
            BorderBrush = Hex("#D4DFF6"), BorderThickness = new Thickness(1), Child = panel
        };
        dialog.Loaded += (_, _) =>
        {
            var owner = new WindowInteropHelper(dialog.Owner ?? this).Handle;
            var work = System.Windows.Forms.Screen.FromHandle(owner).WorkingArea;
            FitWindowToWorkArea(dialog, work);
        };
    }

    MessageBoxResult AskStudio(string title, string message, bool savePrompt = false)
    {
        var content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 2) };
        if (!savePrompt) return Form(title, content, () => true, applyLabel: "확인").ShowDialog() == true
            ? MessageBoxResult.Yes : MessageBoxResult.Cancel;
        var body = new DockPanel { Margin = new Thickness(20) };
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0,16,0,0) };
        var answer = MessageBoxResult.Cancel;
        var prompt = new Window { Title = title, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 500, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize };
        void Add(string label, MessageBoxResult result, bool primary = false)
        {
            var button = MakeButton(label, () => { answer = result; prompt.Close(); }, primary);
            button.Margin = new Thickness(6,0,0,0);
            buttons.Children.Add(button);
        }
        Add("취소", MessageBoxResult.Cancel);
        Add("저장 안 함", MessageBoxResult.No);
        Add("저장", MessageBoxResult.Yes, true);
        DockPanel.SetDock(buttons, Dock.Bottom);
        body.Children.Add(buttons);
        body.Children.Add(content);
        ApplyDialogTheme(prompt, body);
        prompt.ShowDialog();
        return answer;
    }
}
