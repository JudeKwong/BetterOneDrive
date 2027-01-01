namespace BetterOneDrive.Core.Utilities;

[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 1,
    Control = 2,
    Shift = 4,
    Windows = 8
}

public sealed record HotkeyDefinition(HotkeyModifiers Modifiers, string Key);

/// <summary>Parses hotkey text such as "Ctrl+Alt+S" or "Shift+F7".</summary>
public static class HotkeyParser
{
    public static bool TryParse(string? text, out HotkeyDefinition definition)
    {
        definition = null!;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
        {
            // A global hotkey must include at least one modifier so normal typing is not captured.
            return false;
        }

        var modifiers = HotkeyModifiers.None;
        string? key = null;
        foreach (var part in parts)
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    if (modifiers.HasFlag(HotkeyModifiers.Control))
                    {
                        return false;
                    }

                    modifiers |= HotkeyModifiers.Control;
                    break;
                case "alt":
                    if (modifiers.HasFlag(HotkeyModifiers.Alt))
                    {
                        return false;
                    }

                    modifiers |= HotkeyModifiers.Alt;
                    break;
                case "shift":
                    if (modifiers.HasFlag(HotkeyModifiers.Shift))
                    {
                        return false;
                    }

                    modifiers |= HotkeyModifiers.Shift;
                    break;
                case "win":
                case "windows":
                    if (modifiers.HasFlag(HotkeyModifiers.Windows))
                    {
                        return false;
                    }

                    modifiers |= HotkeyModifiers.Windows;
                    break;
                default:
                    if (key is not null)
                    {
                        return false;
                    }

                    key = NormalizeKey(part);
                    if (key is null)
                    {
                        return false;
                    }

                    break;
            }
        }

        if (key is null || modifiers == HotkeyModifiers.None)
        {
            return false;
        }

        definition = new HotkeyDefinition(modifiers, key);
        return true;
    }

    public static string Format(HotkeyDefinition definition)
    {
        var parts = new List<string>();
        if (definition.Modifiers.HasFlag(HotkeyModifiers.Control))
        {
            parts.Add("Ctrl");
        }

        if (definition.Modifiers.HasFlag(HotkeyModifiers.Alt))
        {
            parts.Add("Alt");
        }

        if (definition.Modifiers.HasFlag(HotkeyModifiers.Shift))
        {
            parts.Add("Shift");
        }

        if (definition.Modifiers.HasFlag(HotkeyModifiers.Windows))
        {
            parts.Add("Win");
        }

        parts.Add(definition.Key);
        return string.Join('+', parts);
    }

    private static string? NormalizeKey(string value)
    {
        if (value.Length == 1)
        {
            var character = char.ToUpperInvariant(value[0]);
            return char.IsLetterOrDigit(character) ? character.ToString() : null;
        }

        if (value.Length is 2 or 3 && value[0] is 'F' or 'f' && int.TryParse(value[1..], out var function))
        {
            return function is >= 1 and <= 24 ? "F" + function : null;
        }

        return value.ToUpperInvariant() switch
        {
            "SPACE" => "Space",
            "PRINTSCREEN" or "SNAPSHOT" => "PrintScreen",
            "INSERT" or "INS" => "Insert",
            "HOME" => "Home",
            "END" => "End",
            "PAGEUP" or "PGUP" => "PageUp",
            "PAGEDOWN" or "PGDN" => "PageDown",
            _ => null
        };
    }
}
