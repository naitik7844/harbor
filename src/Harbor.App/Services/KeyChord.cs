using System.Runtime.InteropServices;

namespace Harbor.App.Services;

/// <summary>
/// Sends a keyboard shortcut (for example "Ctrl+Shift+T") to whichever window currently has
/// keyboard focus. Menu bar popups never activate, so the foreground app still receives it.
/// </summary>
internal static class KeyChord
{
    private const uint KeyEventKeyUp = 0x0002;

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, nuint dwExtraInfo);

    public static bool Send(string chord)
    {
        if (string.IsNullOrWhiteSpace(chord))
        {
            return false;
        }

        var parts = chord.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return false;
        }

        var modifiers = new List<byte>(4);
        byte key = 0;
        foreach (var part in parts)
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    modifiers.Add(0x11);
                    break;
                case "shift":
                    modifiers.Add(0x10);
                    break;
                case "alt":
                    modifiers.Add(0x12);
                    break;
                case "win":
                    modifiers.Add(0x5B);
                    break;
                default:
                    if (TryMapKey(part, out key) == false)
                    {
                        return false;
                    }

                    break;
            }
        }

        if (key == 0)
        {
            return false;
        }

        try
        {
            // Ctrl, Alt, Shift, Win order matches what most apps expect for chords like Ctrl+Shift+Z.
            foreach (var modifier in modifiers)
            {
                keybd_event(modifier, 0, 0, 0);
            }

            keybd_event(key, 0, 0, 0);
            Thread.Sleep(18);
            keybd_event(key, 0, KeyEventKeyUp, 0);
            for (var i = modifiers.Count - 1; i >= 0; i--)
            {
                keybd_event(modifiers[i], 0, KeyEventKeyUp, 0);
            }

            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool TryMapKey(string token, out byte key)
    {
        key = 0;
        if (token.Length == 1)
        {
            var c = char.ToUpperInvariant(token[0]);
            if (c is >= 'A' and <= 'Z' or >= '0' and <= '9')
            {
                key = (byte)c;
                return true;
            }

            switch (c)
            {
                case '=':
                case '+':
                    key = 0xBB; // VK_OEM_PLUS
                    return true;
                case '-':
                    key = 0xBD; // VK_OEM_MINUS
                    return true;
                case ',':
                    key = 0xBC;
                    return true;
                case '.':
                    key = 0xBE;
                    return true;
                case '/':
                    key = 0xBF;
                    return true;
            }
        }

        switch (token.ToLowerInvariant())
        {
            case "tab": key = 0x09; return true;
            case "enter": key = 0x0D; return true;
            case "esc": key = 0x1B; return true;
            case "space": key = 0x20; return true;
            case "pageup": key = 0x21; return true;
            case "pagedown": key = 0x22; return true;
            case "end": key = 0x23; return true;
            case "home": key = 0x24; return true;
            case "left": key = 0x25; return true;
            case "up": key = 0x26; return true;
            case "right": key = 0x27; return true;
            case "down": key = 0x28; return true;
            case "backspace": key = 0x08; return true;
            case "delete": key = 0x2E; return true;
            case "plus": key = 0xBB; return true;
            case "numpadplus": key = 0x6B; return true;
        }

        if (token.Length is 2 or 3 && (token[0] == 'F' || token[0] == 'f') && int.TryParse(token[1..], out var number) && number is >= 1 and <= 24)
        {
            key = (byte)(0x70 + number - 1);
            return true;
        }

        return false;
    }
}
