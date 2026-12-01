using System.Drawing;
using System.Drawing.Imaging;
using System.Threading;
using System.Threading.Tasks;

namespace MouseLab5;

internal static class ImageSearch
{
    static readonly SemaphoreSlim captureSlots = new(2);

    internal static Task<(byte[] Frame, int Matches)> PreviewAsync(nint window, MacroStep step, CancellationToken token)
    {
        return Task.Run(async () =>
        {
            await captureSlots.WaitAsync(token);
            try
            {
                using var frame = await WindowCapture.ReadAsync(window, token);
                var image = TemplateMatcher.Prepare(step.Template);
                var full = new Rectangle(0, 0, frame.Width, frame.Height);
                var region = step.RegionWidth > 0 ? Rectangle.Intersect(full,
                    new Rectangle(step.RegionX, step.RegionY, step.RegionWidth, step.RegionHeight)) : full;
                var candidates = new List<Point>(2);
                TemplateMatcher.Find(frame, region, image, step.Threshold, token, candidates);
                if (candidates.Count > 0)
                {
                    using var graphics = Graphics.FromImage(frame);
                    using var pen = new Pen(candidates.Count == 1 ? Color.DodgerBlue : Color.Orange, 3);
                    foreach (var point in candidates)
                        graphics.DrawRectangle(pen, point.X + region.X - image.Width / 2,
                            point.Y + region.Y - image.Height / 2, image.Width, image.Height);
                }
                using var output = new MemoryStream();
                frame.Save(output, ImageFormat.Png);
                return (output.ToArray(), candidates.Count);
            }
            finally { captureSlots.Release(); }
        }, token);
    }

    internal static Task<Point?> SearchAsync(nint window, Rectangle region, string template, int threshold, CancellationToken token)
    {
        return Task.Run<Point?>(async () =>
        {
            await captureSlots.WaitAsync(token);
            try
            {
                using var source = await WindowCapture.ReadAsync(window, token);
                var image = TemplateMatcher.Prepare(template);
                region = region.IsEmpty ? new Rectangle(0, 0, source.Width, source.Height) :
                    Rectangle.Intersect(region, new Rectangle(0, 0, source.Width, source.Height));
                var match = TemplateMatcher.Find(source, region, image, threshold, token);
                return match is Point point ? new Point(point.X + region.X, point.Y + region.Y) : null;
            }
            finally { captureSlots.Release(); }
        }, token);
    }

}
