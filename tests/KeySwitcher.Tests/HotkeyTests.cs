using KeySwitcher.Core;
using KeySwitcher.Settings;

namespace KeySwitcher.Tests;

public class HotkeyTests
{
    [Theory]
    [InlineData("Pause")]
    [InlineData("Shift+Pause")]
    [InlineData("Ctrl+Pause")]
    [InlineData("Scroll Lock")]
    [InlineData("Shift+Scroll Lock")]
    [InlineData("F12")]
    [InlineData("Shift+F12")]
    [InlineData("Right Ctrl")]
    [InlineData("None")]
    [InlineData("Ctrl+Shift+Q")]
    [InlineData("Ctrl+Alt+F9")]
    [InlineData("Alt+`")]
    [InlineData("Ctrl+Shift+Space")]
    [InlineData("Ctrl+NumPad5")]
    public void ParseRoundTrips(string text) => Assert.Equal(text, Hotkey.Parse(text).ToString());

    [Fact]
    public void CancelVkIsPauseOnlyWhenExtended()
    {
        Assert.Equal(VirtualKeys.Pause, Hotkey.NormalizeVk(VirtualKeys.Cancel, true));
        Assert.Equal(VirtualKeys.Scroll, Hotkey.NormalizeVk(VirtualKeys.Cancel, false));
    }

    [Theory]
    [InlineData("shift + pause", "Shift+Pause")]
    [InlineData("Alt+Ctrl+q", "Ctrl+Alt+Q")]
    [InlineData("Win+Q", "None")]
    [InlineData("Ctrl+Shift", "None")]
    [InlineData("Ctrl+Nonsense", "None")]
    [InlineData("", "None")]
    public void ParseNormalizes(string input, string expected) => Assert.Equal(expected, Hotkey.Parse(input).ToString());

    [Theory]
    [InlineData("Pause", true)]
    [InlineData("F8", true)]
    [InlineData("Ctrl+Shift+Q", true)]
    [InlineData("Alt+`", true)]
    [InlineData("Right Ctrl", true)]
    [InlineData("None", true)]
    [InlineData("Q", false)]          // друкує текст
    [InlineData("Shift+Q", false)]    // велика літера
    [InlineData("Space", false)]
    [InlineData("Ctrl+C", false)]     // копіювання
    [InlineData("Alt+Tab", false)]
    [InlineData("Alt+F4", false)]
    [InlineData("Ctrl+Alt+U", false)] // AltGr+г = ґ
    public void ValidateRules(string text, bool ok) => Assert.Equal(ok, Hotkey.Parse(text).Validate() is null);

    [Fact]
    public void AltCombinationMatchesOnlyWithAlt()
    {
        var mods = new ModifierState();
        var hk = Hotkey.Parse("Ctrl+Alt+F9");
        mods.OnKeyDown(VirtualKeys.LControl);
        Assert.False(hk.MatchesKeyDown(VirtualKeys.F1 + 8, false, mods));
        mods.OnKeyDown(VirtualKeys.LMenu);
        Assert.True(hk.MatchesKeyDown(VirtualKeys.F1 + 8, false, mods));
        mods.OnKeyDown(VirtualKeys.LWin);
        Assert.False(hk.MatchesKeyDown(VirtualKeys.F1 + 8, false, mods));
    }

    [Fact]
    public void ModifiersMustMatchExactly()
    {
        var mods = new ModifierState();
        var pause = Hotkey.Parse("Pause");
        Assert.True(pause.MatchesKeyDown(VirtualKeys.Pause, false, mods));
        mods.OnKeyDown(VirtualKeys.LShift);
        Assert.False(pause.MatchesKeyDown(VirtualKeys.Pause, false, mods));
        Assert.True(Hotkey.Parse("Shift+Pause").MatchesKeyDown(VirtualKeys.Pause, false, mods));
    }

    [Fact]
    public void DuplicateHotkeysAreRejected()
    {
        var s = new AppSettings { HotkeyConvertWord = "F12", HotkeyConvertSelection = "F12" };
        Assert.NotNull(s.ValidateHotkeys());
        s.HotkeyConvertSelection = "None";
        s.HotkeyToggleAuto = "None";
        Assert.Null(s.ValidateHotkeys());
        Assert.Null(new AppSettings().ValidateHotkeys());
        Assert.NotNull(new AppSettings { HotkeyConvertSelection = "Ctrl+V" }.ValidateHotkeys());
    }

    [Fact]
    public void CapsLockTogglesOnKeyDownOnly()
    {
        var m = new ModifierState();
        m.OnKeyDown(VirtualKeys.Capital);
        Assert.True(m.Caps);
        m.OnKeyDown(VirtualKeys.Capital); // автоповтор
        Assert.True(m.Caps);
        m.OnKeyUp(VirtualKeys.Capital);
        m.OnKeyDown(VirtualKeys.Capital);
        Assert.False(m.Caps);
    }
}
