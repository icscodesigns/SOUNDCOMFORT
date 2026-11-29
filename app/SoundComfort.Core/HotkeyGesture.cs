// SoundComfort - parses the global shortcut text ("Ctrl+Alt+S") into Win32 RegisterHotKey values.
// Copyright (c) icscodesings. All rights reserved.
namespace SoundComfort.Core;

public readonly record struct HotkeyGesture(uint Modifiers, uint VirtualKey)
{
    public const uint Alt = 0x1, Control = 0x2, Shift = 0x4, Win = 0x8, NoRepeat = 0x4000;

    public static bool TryParse(string? text, out HotkeyGesture gesture)
    {
        gesture = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        uint mods = 0, vk = 0;
        foreach (var raw in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl" or "control": mods |= Control; continue;
                case "alt": mods |= Alt; continue;
                case "shift" or "mayús" or "mayus": mods |= Shift; continue;
                case "win": mods |= Win; continue;
            }
            if (vk != 0) return false;  // two keys
            var k = raw.ToUpperInvariant();
            if (k.Length == 1 && (char.IsAsciiLetterUpper(k[0]) || char.IsAsciiDigit(k[0]))) vk = k[0];
            else if (k is "UP" or "ARRIBA") vk = 0x26;
            else if (k is "DOWN" or "ABAJO") vk = 0x28;
            else if (k.Length is 2 or 3 && k[0] == 'F' && int.TryParse(k[1..], out int f) && f is >= 1 and <= 24) vk = (uint)(0x70 + f - 1);
            else return false;
        }
        if (vk == 0 || mods == 0) return false;  // a global shortcut needs a modifier
        gesture = new HotkeyGesture(mods | NoRepeat, vk);
        return true;
    }
}
