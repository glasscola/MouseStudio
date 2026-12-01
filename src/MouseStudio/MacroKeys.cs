namespace MouseLab5;

internal sealed partial class MacroJob
{
    readonly List<(int Key, bool Extended, bool System)> heldKeys = [];

    static nint KeyFlags(int key, bool extended, bool system, bool up)
    {
        uint scan = Native.MapVirtualKey((uint)key, 4);
        return (nint)(1u | ((scan & 255) << 16) | (extended || (scan & 0xff00) != 0 ? 1u << 24 : 0) |
            (system ? 1u << 29 : 0) | (up ? 0xc0000000u : 0));
    }

    bool ReleaseKeys(PointerSlot slot)
    {
        bool ok = true;
        for (int i = heldKeys.Count - 1; i >= 0; i--)
        {
            var key = heldKeys[i];
            ok = Native.PostMessage(slot.Target, key.System ? 0x105 : 0x101, key.Key,
                KeyFlags(key.Key, key.Extended, key.System, true)) && ok;
        }
        heldKeys.Clear();
        return ok;
    }

    bool SendKeys(PointerSlot slot, MacroStep step)
    {
        if (step.Action == "문자 입력")
            return step.InputText.All(character => Native.PostMessage(slot.Target, 0x102, character, 1));
        bool withAlt = false;
        for (int i = 0; i < step.Keys.Count; i++)
        {
            int key = step.Keys[i];
            bool alt = key is 18 or 164 or 165;
            bool extended = i == step.Keys.Count - 1 && step.ExtendedKey;
            bool system = withAlt || alt;
            if (!Native.PostMessage(slot.Target, system ? 0x104 : 0x100, key,
                KeyFlags(key, extended, withAlt, false)))
            {
                ReleaseKeys(slot);
                return false;
            }
            heldKeys.Add((key, extended, system));
            withAlt |= alt;
        }
        if (step.Value <= 0) return ReleaseKeys(slot);
        Held = true;
        heldWindow = slot.Target;
        return true;
    }
}
