using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Threading.Tasks;

namespace MouseLab5;

public partial class StudioWindow
{
    readonly CancellationTokenSource selectionLifetime = new();

    async Task<DesktopRecognition.Result?> SelectDesktop(string mode, Window? picker = null)
    {
        if (DesktopRecognition.Selecting) return null;
        DesktopRecognition.Selecting = true;
        var mainHandle = new WindowInteropHelper(this).Handle;
        var pickerHandle = picker != null ? new WindowInteropHelper(picker).Handle : 0;
        try
        {
            if (pickerHandle != 0) Native.ShowWindow(pickerHandle, 0);
            Native.ShowWindow(mainHandle, 0);
            foreach (var pointer in pointers) pointer.Hide();
            var result = await DesktopRecognition.PickAsync(mode, selectionLifetime.Token);
            return result.Status == "selected" ? result : null;
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception ex) { Notify("화면 선택 · " + ex.Message, true); return null; }
        finally
        {
            if (!closed)
            {
                Native.ShowWindow(mainHandle, 4);
                if (pickerHandle != 0) Native.ShowWindow(pickerHandle, 5);
                (picker ?? this).Activate();
            }
            DesktopRecognition.Selecting = false;
        }
    }

    bool ConfirmDesktopImage(DesktopRecognition.Result result)
    {
        var preview = new StackPanel();
        preview.Children.Add(new Image { Source = DecodePreview(result.Image ?? ""), MaxWidth = 455, MaxHeight = 320 });
        if (result.Rect is [_, _, int width, int height])
            preview.Children.Add(new TextBlock { Text = $"{width} × {height} 픽셀",
                Margin = new Thickness(0, 14, 0, 0) });
        return Form("선택한 이미지 확인", preview, () => true, applyLabel: "이 이미지 사용").ShowDialog() == true;
    }

    static bool BindScreenPosition(MacroStep step, DesktopRecognition.Result result)
    {
        if (result.Point is not [int x, int y] || result.Window == 0 || !Native.IsWindow((nint)result.Window)) return false;
        var location = new Native.Pt(x, y);
        if (!Native.ScreenToClient((nint)result.Window, ref location)) return false;
        return Routing.CaptureClient(step, (nint)result.Window, location.X, location.Y);
    }
}
