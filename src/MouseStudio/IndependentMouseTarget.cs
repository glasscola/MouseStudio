using System.Drawing;

namespace MouseLab5;

internal sealed class IndependentMouseTarget(Point origin)
{
    static readonly (int Down, int Up, int Flag, int Message, int Data)[] Buttons =
        [(1, 2, 1, 0x201, 0), (4, 8, 2, 0x204, 0), (16, 32, 16, 0x207, 0),
         (64, 128, 32, 0x20b, 1 << 16), (256, 512, 64, 0x20b, 2 << 16)];

    Point screen = origin;
    nint dragWindow;
    uint dragProcess;
    int held;
    int remainderX, remainderY;
    int lastSpeed = 100;

    internal static int NormalizeSpeed(int percent) => percent <= 0 ? 100 : Math.Clamp(percent, 25, 300);

    internal Point Screen => screen;

    bool HasDragWindow() => dragWindow != 0 &&
        Native.GetWindowThreadProcessId(dragWindow, out uint process) != 0 && process == dragProcess &&
        Native.IsWindowVisible(dragWindow) && !Native.IsIconic(Native.GetAncestor(dragWindow, 2));

    internal bool HoldsInputAt(nint root) =>
        root != 0 && HasDragWindow() && Native.GetAncestor(dragWindow, 2) == root;

    internal void Deliver(IndependentMouseDriver.Stroke stroke, Func<nint, bool>? blocked = null, int speedPercent = 100)
    {
        var previous = screen;
        UpdatePosition(stroke, speedPercent);
        if (dragWindow != 0 && !HasDragWindow()) ClearDrag();
        var point = new Native.Pt(screen.X, screen.Y);
        var target = dragWindow != 0 ? dragWindow : Native.WindowFromPoint(point);
        if (target == 0) return;
        var root = Native.GetAncestor(target, 2);
        if (blocked?.Invoke(root == 0 ? target : root) == true)
        {
            if (dragWindow != 0) Release();
            return;
        }
        if (!Native.ScreenToClient(target, ref point)) return;
        if (dragWindow == 0 && (!Native.GetClientRect(target, out var client) ||
            point.X < client.Left || point.X >= client.Right || point.Y < client.Top || point.Y >= client.Bottom))
            return;
        var packed = Native.Pack(point.X, point.Y);
        if (screen != previous && !Native.PostMessage(target, Native.WM_MOUSEMOVE, held, packed))
        {
            Release();
            return;
        }

        foreach (var button in Buttons)
        {
            if ((stroke.Buttons & button.Down) != 0 && (held & button.Flag) == 0 &&
                Native.PostMessage(target, button.Message, held | button.Flag | button.Data, packed))
            {
                held |= button.Flag;
                dragWindow = target;
                Native.GetWindowThreadProcessId(target, out dragProcess);
            }
            if ((stroke.Buttons & button.Up) != 0 && (held & button.Flag) != 0)
            {
                held &= ~button.Flag;
                Native.PostMessage(target, button.Message + 1, held | button.Data, packed);
            }
        }
        if (held == 0) ClearDrag();
        nint wheel = (nint)((ushort)stroke.Wheel << 16 | held);
        var screenPacked = Native.Pack(screen.X, screen.Y);
        if ((stroke.Buttons & 0x400) != 0) Native.PostMessage(target, 0x20a, wheel, screenPacked);
        if ((stroke.Buttons & 0x800) != 0) Native.PostMessage(target, 0x20e, wheel, screenPacked);
    }

    void UpdatePosition(IndependentMouseDriver.Stroke stroke, int speed)
    {
        if (stroke.X == 0 && stroke.Y == 0 && (stroke.Flags & 1) == 0) return;
        var desktop = System.Windows.Forms.SystemInformation.VirtualScreen;
        var area = (stroke.Flags & 3) == 1
            ? System.Windows.Forms.Screen.PrimaryScreen?.Bounds ?? desktop : desktop;
        if (area.Width <= 0 || area.Height <= 0) return;
        if ((stroke.Flags & 1) != 0)
        {
            remainderX = remainderY = 0;
            screen = new(area.Left + (int)(Math.Clamp(stroke.X, 0, 65535) * (long)(area.Width - 1) / 65535),
                area.Top + (int)(Math.Clamp(stroke.Y, 0, 65535) * (long)(area.Height - 1) / 65535));
            return;
        }
        if (speed != lastSpeed)
        {
            remainderX = remainderY = 0;
            lastSpeed = speed;
        }
        screen = new(ScaleAxis(screen.X, stroke.X, speed, area.Left, area.Right - 1, ref remainderX),
            ScaleAxis(screen.Y, stroke.Y, speed, area.Top, area.Bottom - 1, ref remainderY));
    }

    static int ScaleAxis(int position, int delta, int speed, int minimum, int maximum, ref int remainder)
    {
        long scaled = (long)delta * speed + remainder;
        long next = position + scaled / 100;
        int bounded = (int)Math.Clamp(next, minimum, maximum);
        remainder = next != bounded || (bounded == minimum && scaled < 0) ||
            (bounded == maximum && scaled > 0) ? 0 : (int)(scaled % 100);
        return bounded;
    }

    void ClearDrag()
    {
        held = 0;
        dragWindow = 0;
        dragProcess = 0;
    }

    internal void Release()
    {
        var point = new Native.Pt(screen.X, screen.Y);
        if (HasDragWindow() && Native.ScreenToClient(dragWindow, ref point))
        {
            foreach (var button in Buttons)
            {
                if ((held & button.Flag) == 0) continue;
                held &= ~button.Flag;
                Native.PostMessage(dragWindow, button.Message + 1, held | button.Data, Native.Pack(point.X, point.Y));
            }
        }
        ClearDrag();
    }
}
