using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Threading.Tasks;
using Rectangle = System.Drawing.Rectangle;
using PixelFormat = System.Drawing.Imaging.PixelFormat;

namespace MouseLab5;

public partial class StudioWindow
{
    MacroStep? protectedWindow;

    bool IsProtected(nint window)
    {
        if (protectedWindow == null) return false;
        Native.GetWindowThreadProcessId(window, out var pid);
        if (pid != protectedWindow.TargetPid) return false;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return process.StartTime.ToUniversalTime().Ticks == protectedWindow.TargetStart;
        }
        catch { return false; }
    }

    nint ChooseWindow(string title)
    {
        var windows = Routing.Windows().ToArray();
        var list = new ListBox { MinHeight = 160, MaxHeight = 350 };
        foreach (var window in windows) list.Items.Add(Native.Title(window));
        if (windows.Length > 0) list.SelectedIndex = 0;
        var dialog = Form(title, list, () => list.SelectedIndex >= 0);
        list.MouseDoubleClick += (_, _) => { if (list.SelectedIndex >= 0) dialog.DialogResult = true; };
        return dialog.ShowDialog() == true ? windows[list.SelectedIndex] : 0;
    }

    Window Form(string title, UIElement body, Func<bool> validate, Window? owner = null, string applyLabel = "적용")
    {
        var panel = new DockPanel { Margin = new Thickness(20) };
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 16, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        var dialog = new Window { Title = title, Owner = owner ?? this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 500, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize };
        var cancel = new Button { Content = "취소", IsCancel = true, Padding = new Thickness(18, 7, 18, 7),
            Margin = new Thickness(0, 0, 8, 0) };
        footer.Children.Add(cancel);
        footer.Children.Add(MakeButton(applyLabel, () => { if (validate()) dialog.DialogResult = true; }, true));
        panel.Children.Add(footer);
        panel.Children.Add(body is ScrollViewer ? body : new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        ApplyDialogTheme(dialog, panel);
        return dialog;
    }

    static void Field(Panel panel, string label, FrameworkElement control)
    {
        panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 8, 0, 4) });
        panel.Children.Add(control);
    }

    static ComboBox Choices(int index, params string[] options)
    {
        return new ComboBox { ItemsSource = options, SelectedIndex = index, MinHeight = 34 };
    }

    void ProtectWindow(object sender, RoutedEventArgs e)
    {
        if (protectedWindow != null)
        {
            protectedWindow = null;
            ProtectButton.Content = "게임 창 보호";
            return;
        }
        var window = ChooseWindow("보호할 창 선택");
        var target = new MacroStep();
        if (window == 0 || !Routing.CaptureClient(target, window, 0, 0)) return;
        protectedWindow = target;
        ProtectButton.Content = "보호 해제";
        ProtectButton.ToolTip = target.TargetTitle;
        for (int id = 1; id <= 5; id++)
            if (IsProtected(slots[id - 1].Target)) StopSlot(id);
        Notify(target.TargetTitle + " 보호 중");
    }

    async Task<Rectangle?> PickArea(nint window, bool area, Window? owner = null, bool searchRange = false)
    {
        System.Drawing.Bitmap bitmap;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            bitmap = await Task.Run(() => WindowCapture.ReadAsync(window, timeout.Token));
        }
        catch (Exception) { Notify("대상 창의 미리보기를 가져오지 못했습니다", true); return null; }
        using (bitmap)
        {
            var handle = bitmap.GetHbitmap();
            BitmapSource source;
            try { source = Imaging.CreateBitmapSourceFromHBitmap(handle, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); }
            finally { DeleteObject(handle); }
            var factor = Math.Min(1, Math.Min(760d / bitmap.Width, 500d / bitmap.Height));
            var image = new Image { Source = source, Width = bitmap.Width * factor, Height = bitmap.Height * factor,
                Stretch = Stretch.Fill, Cursor = Cursors.Cross };
            var surface = new Canvas { Width = image.Width, Height = image.Height, HorizontalAlignment = HorizontalAlignment.Center };
            surface.Children.Add(image);
            var mark = new Border { BorderBrush = Hex("#486AFE"), BorderThickness = new Thickness(2),
                IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            surface.Children.Add(mark);
            Point start = default;
            Rectangle? result = null;
            if (owner != null && !owner.IsVisible) return null;
            var dialog = Form(searchRange ? "찾을 범위를 드래그해 주세요" : area ? "찾을 이미지를 드래그해 주세요" : "클릭할 위치를 찍어 주세요", surface, () => result.HasValue, owner);
            dialog.Width = Math.Max(380, image.Width + 58);
            image.MouseLeftButtonDown += (_, e) => { start = e.GetPosition(image); image.CaptureMouse(); };
            image.MouseMove += (_, e) =>
            {
                if (!area || !image.IsMouseCaptured) return;
                var end = e.GetPosition(image);
                Canvas.SetLeft(mark, Math.Min(start.X, end.X)); Canvas.SetTop(mark, Math.Min(start.Y, end.Y));
                mark.Width = Math.Abs(end.X - start.X); mark.Height = Math.Abs(end.Y - start.Y);
                mark.Visibility = Visibility.Visible;
            };
            image.MouseLeftButtonUp += (_, e) =>
            {
                if (!image.IsMouseCaptured) return;
                image.ReleaseMouseCapture();
                var end = e.GetPosition(image);
                int x = Math.Clamp((int)(Math.Min(start.X, end.X) / factor), 0, bitmap.Width - 1);
                int y = Math.Clamp((int)(Math.Min(start.Y, end.Y) / factor), 0, bitmap.Height - 1);
                if (!area) { result = new(x, y, 1, 1); dialog.DialogResult = true; return; }
                int width = Math.Min(bitmap.Width - x, (int)(Math.Abs(end.X - start.X) / factor));
                int height = Math.Min(bitmap.Height - y, (int)(Math.Abs(end.Y - start.Y) / factor));
                if (width >= 8 && height >= 8 && (searchRange || (width <= 512 && height <= 512)))
                    result = new(x, y, width, height);
                else
                {
                    result = null;
                    MessageBox.Show(dialog, searchRange ? "가로와 세로가 각각 8픽셀 이상인 범위를 선택해 주세요." :
                        "가로·세로 각각 8~512픽셀 범위를 선택해 주세요.", "선택 영역");
                }
            };
            if (dialog.ShowDialog() != true || result is not Rectangle selectedArea) return null;
            if (searchRange) return selectedArea;
            if (area)
            {
                using var crop = bitmap.Clone(selectedArea, PixelFormat.Format32bppArgb);
                using var stream = new MemoryStream();
                crop.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
                pickedTemplate = Convert.ToBase64String(stream.ToArray());
            }
            else
            {
                int width = Math.Min(160, bitmap.Width), height = Math.Min(96, bitmap.Height);
                int x = Math.Clamp(selectedArea.X - width / 2, 0, bitmap.Width - width);
                int y = Math.Clamp(selectedArea.Y - height / 2, 0, bitmap.Height - height);
                using var crop = bitmap.Clone(new Rectangle(x, y, width, height), PixelFormat.Format32bppArgb);
                using var graphics = System.Drawing.Graphics.FromImage(crop);
                using var pen = new System.Drawing.Pen(System.Drawing.Color.DodgerBlue, 2);
                graphics.DrawEllipse(pen, selectedArea.X - x - 6, selectedArea.Y - y - 6, 12, 12);
                using var stream = new MemoryStream();
                crop.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
                pickedClickPreview = Convert.ToBase64String(stream.ToArray());
            }
            return selectedArea;
        }
    }

    string pickedTemplate = "";
    string pickedClickPreview = "";
    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    static extern bool DeleteObject(nint handle);

}
