using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Threading.Tasks;
using Rectangle = System.Drawing.Rectangle;

namespace MouseLab5;

public partial class StudioWindow
{
    static string EncodeWorkImage(BitmapSource source)
    {
        if (source.PixelWidth is < 4 or > 8000 || source.PixelHeight is < 4 or > 8000)
            throw new InvalidDataException("가로와 세로가 각각 4~8,000픽셀인 이미지를 사용해 주세요");
        using var buffer = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        encoder.Save(buffer);
        return Convert.ToBase64String(buffer.ToArray());
    }

    static MacroJob EmptyImageWork() => new()
    {
        Steps = [new MacroStep { Action = "이미지 기다리기", Value = 30000, DelayAfter = 0,
            WaitWithoutLimit = true, DesktopSearch = true, Threshold = 90 }]
    };

    static nint ResolveWorkWindow(MacroStep step)
    {
        if (step.TargetHandle == 0 && string.IsNullOrWhiteSpace(step.TargetTitle)) return 0;
        var target = new PointerSlot(0);
        return Routing.Resolve(target, step) ? target.Target : 0;
    }

    async Task PreviewWorkImage(MacroStep step)
    {
        if (workspaceDialog) return;
        if (step.DesktopSearch)
        {
            workspaceDialog = true;
            desktopPreviewActive = true;
            RefreshDesktopCaptureExclusion();
            try
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                var result = await DesktopRecognition.FindAsync(step, true, true, deadline.Token);
                if (result.Status == "incomplete") result = await DesktopRecognition.FindAsync(step, false, true, deadline.Token);
                string message = result.Status == "found" && result.Point is [int x,int y] ?
                    $"화면에서 발견 · ({x}, {y}) · {result.Milliseconds:0}ms" : result.Reason ?? "화면에서 이미지를 찾지 못했습니다";
                Notify(message, result.Status != "found");
            }
            catch (Exception ex) { Notify("찾아보기 · " + ex.Message, true); }
            finally { workspaceDialog = desktopPreviewActive = false; RefreshDesktopCaptureExclusion(); }
            return;
        }
        nint target = ResolveWorkWindow(step);
        if (target == 0) { Notify("이미지를 찾을 창을 먼저 선택해 주세요", true); return; }
        workspaceDialog = true;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            var result = await ImageSearch.PreviewAsync(target, step, timeout.Token).WaitAsync(timeout.Token);
            if (closed) return;
            using var buffer = new MemoryStream(result.Frame);
            var bitmap = BitmapFrame.Create(buffer, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var image = new Image { Source = bitmap, MaxWidth = 760,
                MaxHeight = Math.Min(490, SystemParameters.WorkArea.Height - 160) };
            string title = result.Matches switch
            {
                0 => "현재 화면에서 찾지 못했습니다",
                1 => "이미지 1곳 발견",
                _ => "비슷한 이미지가 여러 곳에 있습니다"
            };
            var dialog = Form(title, image, () => true);
            dialog.Width = Math.Min(810, SystemParameters.WorkArea.Width - 32);
            dialog.ShowDialog();
        }
        catch (Exception ex) { Notify("찾아보기 · " + ex.Message, true); }
        finally { workspaceDialog = false; }
    }
}
