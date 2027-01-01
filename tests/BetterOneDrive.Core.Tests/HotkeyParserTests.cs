using BetterOneDrive.Core.Utilities;
using Xunit;

namespace BetterOneDrive.Core.Tests;

public sealed class HotkeyParserTests
{
    [Theory]
    [InlineData("Ctrl+Alt+S", HotkeyModifiers.Control | HotkeyModifiers.Alt, "S")]
    [InlineData("control+shift+v", HotkeyModifiers.Control | HotkeyModifiers.Shift, "V")]
    [InlineData("Win+F7", HotkeyModifiers.Windows, "F7")]
    [InlineData("Ctrl + Alt + PrintScreen", HotkeyModifiers.Control | HotkeyModifiers.Alt, "PrintScreen")]
    public void TryParse_AcceptsModifierAndKeyCombinations(string text, HotkeyModifiers modifiers, string key)
    {
        Assert.True(HotkeyParser.TryParse(text, out var definition));
        Assert.Equal(modifiers, definition.Modifiers);
        Assert.Equal(key, definition.Key);
        Assert.True(HotkeyParser.TryParse(HotkeyParser.Format(definition), out var roundTripped));
        Assert.Equal(definition, roundTripped);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("S")]
    [InlineData("Ctrl+Alt")]
    [InlineData("Ctrl+Alt+SS")]
    [InlineData("Ctrl+Alt+Ctrl+S")]
    [InlineData("Ctrl+F25")]
    public void TryParse_RejectsInvalidOrUnmodifiedShortcuts(string? text)
    {
        Assert.False(HotkeyParser.TryParse(text, out _));
    }
}
