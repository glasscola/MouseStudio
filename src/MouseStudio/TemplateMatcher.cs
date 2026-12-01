using System.Buffers;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;

namespace MouseLab5;

internal static class TemplateMatcher
{
    internal sealed record Pattern(int Width, int Height, (int X, int Y, int Color)[] Samples);
    static readonly ConditionalWeakTable<string, Pattern> templates = new();

    internal static Pattern Prepare(string encoded) => templates.GetValue(encoded, static value =>
    {
        using var bytes = new MemoryStream(Convert.FromBase64String(value));
        using var template = new Bitmap(bytes);
        int width = template.Width, height = template.Height;
        if (width is < 8 or > 512 || height is < 8 or > 512)
            throw new InvalidOperationException("이미지를 가로·세로 8~512픽셀로 지정해 주세요");
        var samples = new (int X, int Y, int Color)[64];
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
        {
            int tx = x * (width - 1) / 7, ty = y * (height - 1) / 7;
            samples[y * 8 + x] = (tx, ty, template.GetPixel(tx, ty).ToArgb());
        }
        int background = samples[0].Color;
        return new Pattern(width, height, samples.OrderByDescending(sample => Difference(background, sample.Color)).ToArray());
    });

    static void ReadPixels(Bitmap image, Rectangle region, int[] pixels)
    {
        var data = image.LockBits(region, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < region.Height; y++)
                Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * region.Width, region.Width);
        }
        finally { image.UnlockBits(data); }
    }

    static int Difference(int a, int b) => Math.Abs((a & 255) - (b & 255)) +
        Math.Abs((a >> 8 & 255) - (b >> 8 & 255)) + Math.Abs((a >> 16 & 255) - (b >> 16 & 255));

    internal static Point? Find(Bitmap source, Rectangle region, Pattern pattern, int threshold,
        CancellationToken token, List<Point>? preview = null)
    {
        if (region.Width < pattern.Width || region.Height < pattern.Height)
            throw new InvalidOperationException("검색 범위가 등록한 이미지보다 작습니다");
        int length = region.Width * region.Height;
        var frame = ArrayPool<int>.Shared.Rent(length);
        try
        {
            ReadPixels(source, region, frame);
            if (!frame.AsSpan(0, length).ContainsAnyExcept(0, unchecked((int)0xff000000)))
                throw new InvalidOperationException("대상 화면이 검게 캡처됩니다");
            return FindPixels(frame, region.Width, region.Height, pattern, threshold, token, preview);
        }
        finally { ArrayPool<int>.Shared.Return(frame); }
    }

    static Point? FindPixels(int[] frame, int stride, int rows, Pattern pattern, int threshold,
        CancellationToken token, List<Point>? preview)
    {
        int width = pattern.Width, height = pattern.Height;
        var ordered = pattern.Samples;
        int maximum = ordered.Length * 765 * (100 - Math.Clamp(threshold, 75, 100)) / 100;
        Point? best = null, second = null;
        int bestError = maximum + 1, secondError = maximum + 1;
        for (int y = 0; y <= rows - height; y++)
        {
            token.ThrowIfCancellationRequested();
            for (int x = 0; x <= stride - width; x++)
            {
                int error = 0;
                foreach (var sample in ordered)
                {
                    error += Difference(sample.Color, frame[(y + sample.Y) * stride + x + sample.X]);
                    if (error > maximum) break;
                }
                if (error > maximum) continue;
                var point = new Point(x + width / 2, y + height / 2);
                bool same = best is Point old && Math.Abs(old.X - point.X) < width / 2 &&
                    Math.Abs(old.Y - point.Y) < height / 2;
                if (error < bestError)
                {
                    if (!same && bestError < secondError) { secondError = bestError; second = best; }
                    best = point;
                    bestError = error;
                }
                else if (!same && error < secondError) { secondError = error; second = point; }
            }
        }
        if (best is Point primary)
        {
            preview?.Add(primary);
            if (second is Point rival && secondError <= maximum && secondError <= bestError + 400)
            {
                if (preview == null) throw new InvalidOperationException("비슷한 이미지가 여러 개입니다. 검색 범위를 좁혀 주세요");
                preview.Add(rival);
            }
        }
        return best;
    }
}
