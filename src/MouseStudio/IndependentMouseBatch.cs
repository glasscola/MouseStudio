using Stroke = MouseLab5.IndependentMouseDriver.Stroke;

namespace MouseLab5;

internal sealed class IndependentMouseBatch
{
    readonly List<Stroke> strokes = new(32);
    internal IReadOnlyList<Stroke> Strokes => strokes;

    internal void Clear() => strokes.Clear();

    internal void Add(Stroke stroke)
    {
        if (stroke.X == 0 && stroke.Y == 0 && stroke.Buttons == 0 && (stroke.Flags & 1) == 0) return;
        if (strokes.Count > 0 && stroke.Buttons == 0 && stroke.Flags == 0)
        {
            var previous = strokes[^1];
            // Preserve changes of direction at the edges of the desktop.
            if (previous.Buttons == 0 && previous.Flags == 0 &&
                (long)previous.X * stroke.X >= 0 && (long)previous.Y * stroke.Y >= 0)
            {
                previous.X = (int)Math.Clamp((long)previous.X + stroke.X, int.MinValue, int.MaxValue);
                previous.Y = (int)Math.Clamp((long)previous.Y + stroke.Y, int.MinValue, int.MaxValue);
                strokes[^1] = previous;
                return;
            }
        }
        strokes.Add(stroke);
    }
}
