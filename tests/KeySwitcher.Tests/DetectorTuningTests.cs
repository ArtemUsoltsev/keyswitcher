using KeySwitcher.Core;

namespace KeySwitcher.Tests;

/// <summary>Правила, знайдені стендом точності (AccuracyBench) на справжніх текстах.</summary>
public class DetectorTuningTests
{
    private static Lang? Decide(Lang source, string typed, bool ru = false)
    {
        var options = new EngineOptions { RussianEnabled = ru };
        var detector = new Detector(new Converter(FakeLayouts.All), options, TestData.Models);
        return detector.Decide(FakeLayouts.KeysFrom(FakeLayouts.For(source), typed), source);
    }

    [Theory]
    [InlineData("ШІ")] // штучний інтелект, а не «IS»
    [InlineData("ПК")]
    [InlineData("ШІ,")]
    public void ShortUppercaseAbbreviationIsLeftAlone(string typed)
    {
        Assert.Null(Decide(Lang.Uk, typed));
    }

    [Theory]
    [InlineData("стандарт")]
    [InlineData("ролей")]
    [InlineData("задач")]
    public void WordSpelledTheSameInUkrainianAndRussianDoesNotSwitchLayout(string typed)
    {
        Assert.Null(Decide(Lang.Uk, typed, ru: true));
    }

    [Theory]
    [InlineData("oj", Lang.Uk)] // «що»: «oj» є в англійському списку, але в тисячі разів рідше
    [InlineData("ещ", Lang.En)] // «to»
    public void JunkDictionaryEntryDoesNotBlockAVeryCommonWord(string typed, Lang expected)
    {
        var source = expected == Lang.En ? Lang.Uk : Lang.En;
        Assert.Equal(expected, Decide(source, typed));
    }

    [Theory]
    [InlineData("рух")] // клавіші дають «he[» — це не слово
    [InlineData("сфера")]
    [InlineData("реєстр")]
    public void RealUkrainianWordsStay(string typed)
    {
        Assert.Null(Decide(Lang.Uk, typed));
    }

    [Fact]
    public void RankAdvantageIsNotUsedBetweenUkrainianAndRussian()
    {
        Assert.Null(Decide(Lang.Uk, "ті", ru: true)); // не «ты»
    }

    [Theory]
    [InlineData("ghjdtyfyc")] // «провенанс»: слова немає у словнику, але англійською це не слово
    [InlineData("rjyctycec")] // «консенсус»
    public void LongWordOutsideDictionaryIsFixedByBigrams(string typed)
    {
        Assert.Equal(Lang.Uk, Decide(Lang.En, typed));
    }

    [Theory]
    [InlineData("the")]
    [InlineData("hello")]
    [InlineData("layout")]
    [InlineData("keyboard")]
    public void RealEnglishWordsStay(string typed)
    {
        Assert.Null(Decide(Lang.En, typed));
    }
}
