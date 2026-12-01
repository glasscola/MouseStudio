namespace MouseLab5;

internal sealed partial class MacroJob
{
    readonly Dictionary<(bool Key, int Code), (nint Window, int Message, nint Param, nint Data)> recordedHeld = [];

    bool SendRecorded(PointerSlot slot, MacroStep step)
    {
        string kind = step.RecordedKind;
        int code = step.InputCode;
        bool keyboard = kind is "KeyDown" or "KeyUp";
        bool up = kind is "Up" or "KeyUp";
        var id = (keyboard, code);
        if (up)
        {
            if (!recordedHeld.Remove(id, out var release)) return true;
            var data = keyboard || slot.Target != release.Window ? release.Data : Native.Pack(slot.Client.X, slot.Client.Y);
            return Native.PostMessage(release.Window, release.Message, release.Param, data);
        }

        if (keyboard)
        {
            if (code is < 1 or > 254) return false;
            bool alt = code is 18 or 164 or 165 || recordedHeld.Keys.Any(key => key.Key && key.Code is 18 or 164 or 165);
            nint flags = step.InputScan is > 0 and <= 255
                ? (nint)(1u | ((uint)step.InputScan << 16) | (step.ExtendedKey ? 1u << 24 : 0) | (alt ? 1u << 29 : 0))
                : KeyFlags(code, step.ExtendedKey, alt, false);
            if (!Native.PostMessage(slot.Target, alt ? 0x104 : 0x100, code, flags)) return false;
            recordedHeld[id] = (slot.Target, alt ? 0x105 : 0x101, code, flags | unchecked((nint)0xc0000000u));
            return true;
        }

        nint point = Native.Pack(slot.Client.X, slot.Client.Y);
        int heldMask = 0;
        foreach (var key in recordedHeld.Keys.Where(key => !key.Key))
            heldMask |= RecordedMouse(key.Code).Flag;
        if (kind == "Move") return Native.PostMessage(slot.Target, Native.WM_MOUSEMOVE, heldMask, point);
        if (kind is "Wheel" or "HWheel")
        {
            int delta = (int)((uint)(code & 0xffff) << 16);
            return Native.PostMessage(slot.Target, kind == "Wheel" ? 0x20a : 0x20e, delta | heldMask,
                Native.Pack(slot.Screen.X, slot.Screen.Y));
        }
        if (kind != "Down" || code is < 1 or > 5) return false;
        var mouse = RecordedMouse(code);
        if (!Native.PostMessage(slot.Target, mouse.Down, heldMask | mouse.Flag | mouse.Data, point)) return false;
        recordedHeld[id] = (slot.Target, mouse.Up, mouse.Data, point);
        return true;
    }

    static (int Down, int Up, int Flag, int Data) RecordedMouse(int code) => code switch
    {
        1 => (0x201, 0x202, 1, 0),
        2 => (0x204, 0x205, 2, 0),
        3 => (0x207, 0x208, 16, 0),
        4 => (0x20b, 0x20c, 32, 1 << 16),
        5 => (0x20b, 0x20c, 64, 2 << 16),
        _ => default
    };

    void ReleaseRecordedOutside(nint target)
    {
        if (recordedHeld.Count == 0) return;
        nint root = Native.GetAncestor(target, 2);
        if (recordedHeld.Values.All(input => Native.GetAncestor(input.Window, 2) == root)) return;
        foreach (var (key, release) in recordedHeld.Reverse().ToArray())
        {
            if (Native.GetAncestor(release.Window, 2) == root) continue;
            if (Native.IsWindow(release.Window))
                Native.PostMessage(release.Window, release.Message, release.Param, release.Data);
            recordedHeld.Remove(key);
        }
    }

    void ReleaseRecorded()
    {
        foreach (var release in recordedHeld.Values.Reverse())
            if (Native.IsWindow(release.Window))
                Native.PostMessage(release.Window, release.Message, release.Param, release.Data);
        recordedHeld.Clear();
    }
}
