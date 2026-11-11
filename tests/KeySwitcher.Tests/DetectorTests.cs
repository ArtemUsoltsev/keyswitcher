using KeySwitcher.Core;

namespace KeySwitcher.Tests;

public class DetectorTests
{
    private static Detector Create(bool ru = false, Lang primary = Lang.Uk, params string[] excluded)
    {
        var options = new EngineOptions { RussianEnabled = ru, PrimaryCyrillic = primary };
        foreach (var w in excluded) options.ExcludedWords.Add(w);
        return new Detector(new Converter(FakeLayouts.All), options, TestData.Models);
    }

    private static (Lang? Lang, string? Text) Run(Detector d, Lang source, string typed)
    {
        var keys = FakeLayouts.KeysFrom(FakeLayouts.For(source), typed);
        var target = d.Decide(keys, source);
        return (target, target is Lang t ? Converter.Render(keys, FakeLayouts.For(t)) : null);
    }

    [Theory]
    [InlineData(Lang.En, "ghbdsn", Lang.Uk, "привіт")]
    [InlineData(Lang.En, "lzre.", Lang.Uk, "дякую")]
    [InlineData(Lang.En, "yt", Lang.Uk, "не")]
    [InlineData(Lang.En, "ckfdf", Lang.Uk, "слава")]
    [InlineData(Lang.En, "Ckfdf", Lang.Uk, "Слава")]
    [InlineData(Lang.Uk, "руддщ", Lang.En, "hello")]
    [InlineData(Lang.Uk, "цщкдв", Lang.En, "world")]
    [InlineData(Lang.En, "ghbdtn", Lang.Uk, "привет")]
    public void Converts(Lang source, string typed, Lang expectedLang, string expectedText)
    {
        var (lang, text) = Run(Create(), source, typed);
        Assert.Equal(expectedLang, lang);
        Assert.Equal(expectedText, text);
    }

    [Theory]
    [InlineData(Lang.En, "hello")]
    [InlineData(Lang.En, "github")]
    [InlineData(Lang.En, "iPhone")]
    [InlineData(Lang.En, "we're")]
    [InlineData(Lang.En, "don't")]
    [InlineData(Lang.En, "kubernetes")]
    [InlineData(Lang.Uk, "привіт")]
    [InlineData(Lang.Uk, "так")]
    public void LeavesAlone(Lang source, string typed) => Assert.Null(Run(Create(), source, typed).Lang);

    [Fact]
    public void WordWithDigitsIsLeftAlone()
    {
        var keys = FakeLayouts.KeysFromEn("abc").Concat(new[]
        {
            new KeyStroke('1', false, false), new KeyStroke('2', false, false), new KeyStroke('3', false, false)
        }).ToArray();
        Assert.Null(Create().Decide(keys, Lang.En));
    }

    [Fact]
    public void RussianEnabledPrimaryUkPicksUk()
    {
        var d = Create(ru: true, primary: Lang.Uk);
        Assert.Equal(Lang.Uk, Run(d, Lang.En, "ghbdtn").Lang);
        Assert.Equal(Lang.Uk, Run(d, Lang.En, "yt").Lang);
        var (lang, text) = Run(d, Lang.En, "ghbdsn");
        Assert.Equal(Lang.Uk, lang);
        Assert.Equal("привіт", text);
    }

    [Fact]
    public void RussianEnabledPrimaryRuPicksRu()
    {
        var (lang, text) = Run(Create(ru: true, primary: Lang.Ru), Lang.En, "ghbdtn");
        Assert.Equal(Lang.Ru, lang);
        Assert.Equal("привет", text);
    }

    [Fact]
    public void ExcludedWordIsLeftAlone() =>
        Assert.Null(Run(Create(false, Lang.Uk, "ghbdsn"), Lang.En, "ghbdsn").Lang);

    [Fact]
    public void MixedCaseDetection()
    {
        Assert.True(Detector.IsMixedCase("iPhone"));
        Assert.True(Detector.IsMixedCase("macOS"));
        Assert.True(Detector.IsMixedCase("McDonald"));
        Assert.False(Detector.IsMixedCase("Hello"));
        Assert.False(Detector.IsMixedCase("NASA"));
        Assert.False(Detector.IsMixedCase("hello"));
    }

    [Fact]
    public void ApostropheBigramsAreNeverImpossible()
    {
        var en = TestData.Models[Lang.En];
        Assert.False(en.IsImpossible("e'"));
        Assert.False(en.IsImpossible("'r"));
        Assert.False(en.IsImpossible("a-"));
    }

    [Fact]
    public void ManualTargetForNonWordFallsBackToCyrillic()
    {
        var d = Create();
        var keys = FakeLayouts.KeysFromEn("ntcn");
        Assert.Equal(Lang.Uk, d.BestManualTarget(keys, Lang.En));
        var hello = FakeLayouts.KeysFrom(FakeLayouts.Ukrainian, "руддщ");
        Assert.Equal(Lang.En, d.BestManualTarget(hello, Lang.Uk));
    }
}
