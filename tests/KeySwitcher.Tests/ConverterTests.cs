using KeySwitcher.Core;

namespace KeySwitcher.Tests;

public class ConverterTests
{
    private static readonly Converter Conv = new(FakeLayouts.All);

    [Theory]
    [InlineData("ghbdsn", "привіт", "привыт")]
    [InlineData("ghbdtn", "привет", "привет")]
    [InlineData("lzre.", "дякую", "дякую")]
    [InlineData("ckfdf", "слава", "слава")]
    [InlineData("Rb]d", "Київ", "Киъв")]
    [InlineData("ntcn", "тест", "тест")]
    public void RendersEnglishKeysInCyrillic(string en, string uk, string ru)
    {
        var keys = FakeLayouts.KeysFromEn(en);
        Assert.Equal(en, Converter.Render(keys, FakeLayouts.English));
        Assert.Equal(uk, Converter.Render(keys, FakeLayouts.Ukrainian));
        Assert.Equal(ru, Converter.Render(keys, FakeLayouts.Russian));
    }

    [Theory]
    [InlineData("руддщ", "hello")]
    [InlineData("цщкдв", "world")]
    public void RendersUkrainianKeysInEnglish(string uk, string en)
    {
        var keys = FakeLayouts.KeysFrom(FakeLayouts.Ukrainian, uk);
        Assert.Equal(en, Converter.Render(keys, FakeLayouts.English));
    }

    [Fact]
    public void ShiftOnRbGivesCapitalK()
    {
        var keys = FakeLayouts.KeysFromEn("Rb]d");
        Assert.True(keys[0].Shift);
        Assert.Equal('R', keys[0].Vk);
    }

    [Fact]
    public void CapsLockAppliesOnlyToLetters()
    {
        // CapsLock: 'ghbdsn' з Caps → ПРИВІТ; Shift+Caps на літері → мала.
        var keys = FakeLayouts.KeysFromEn("ghbdsn").Select(k => k with { Caps = true }).ToArray();
        Assert.Equal("ПРИВІТ", Converter.Render(keys, FakeLayouts.Ukrainian));
        var shifted = new[] { new KeyStroke('G', true, true) };
        Assert.Equal("п", Converter.Render(shifted, FakeLayouts.Ukrainian));
        // OEM_2 у UK — крапка; Caps її не змінює, а в EN це '/'.
        var slash = new[] { new KeyStroke(VirtualKeys.Oem2, false, true) };
        Assert.Equal(".", Converter.Render(slash, FakeLayouts.Ukrainian));
        Assert.Equal("/", Converter.Render(slash, FakeLayouts.English));
        // ] у UK — літера ї, Caps робить її великою.
        var yi = new[] { new KeyStroke(VirtualKeys.Oem6, false, true) };
        Assert.Equal("Ї", Converter.Render(yi, FakeLayouts.Ukrainian));
    }

    [Fact]
    public void UnknownKeyGivesZeroChar()
    {
        var keys = new[] { new KeyStroke('A', false, false), new KeyStroke(0xC0, false, false) };
        var text = Converter.Render(keys, FakeLayouts.English);
        Assert.Equal("a\0", text);
        Assert.False(Converter.IsConvertible(text));
    }

    [Fact]
    public void ParseKeepsLiterals()
    {
        var parsed = Conv.Parse("hi `~", FakeLayouts.English);
        Assert.False(parsed[0].IsLiteral);
        Assert.False(parsed[1].IsLiteral);
        Assert.True(parsed[2].IsLiteral);
        Assert.Equal(' ', parsed[2].Literal);
        Assert.True(parsed[3].IsLiteral);
        Assert.True(parsed[4].IsLiteral);
    }

    [Theory]
    [InlineData("ghbdsn", Lang.En, Lang.Uk, "привіт")]
    [InlineData("Ghbdsn cdsn!", Lang.En, Lang.Uk, "Привіт світ!")]
    [InlineData("Ghbdsn? cdsn", Lang.En, Lang.Uk, "Привіт, світ")]
    [InlineData("руддщ цщкдв", Lang.Uk, Lang.En, "hello world")]
    [InlineData("Ckfdf 123", Lang.En, Lang.Uk, "Слава 123")]
    public void ConvertText(string text, Lang from, Lang to, string expected) =>
        Assert.Equal(expected, Conv.ConvertText(text, from, to));

    [Fact]
    public void ConvertSelectionDetectsScriptPerFragment()
    {
        Assert.Equal("hello", Conv.ConvertSelection("руддщ", Lang.Uk));
        Assert.Equal("привіт", Conv.ConvertSelection("ghbdsn", Lang.Uk));
        Assert.Equal("привыт", Conv.ConvertSelection("ghbdsn", Lang.Ru));
        Assert.Equal("hello привіт", Conv.ConvertSelection("руддщ ghbdsn", Lang.Uk));
        // з ы/э/ъ → Ru: 'ы' на клавіші S.
        Assert.Equal("s", Conv.ConvertSelection("ы", Lang.Uk));
        // з і → Uk.
        Assert.Equal("s", Conv.ConvertSelection("і", Lang.Ru));
        // перенос рядка зберігається
        Assert.Equal("hello\r\nworld", Conv.ConvertSelection("руддщ\r\nцщкдв", Lang.Uk));
    }

    [Fact]
    public void ConvertSelectionReportsResultLanguage()
    {
        Conv.ConvertSelection("руддщ", Lang.Uk, out var lang);
        Assert.Equal(Lang.En, lang);
        Conv.ConvertSelection("ghbdsn", Lang.Uk, out lang);
        Assert.Equal(Lang.Uk, lang);
    }
}
