using KeySwitcher.Core;

namespace KeySwitcher.Tests;

public class DictionaryTests
{
    [Theory]
    [InlineData(Lang.Uk, "привіт")]
    [InlineData(Lang.Uk, "дякую")]
    [InlineData(Lang.En, "hello")]
    [InlineData(Lang.En, "world")]
    [InlineData(Lang.Uk, "не")]
    [InlineData(Lang.Ru, "не")]
    [InlineData(Lang.Ru, "привет")]
    [InlineData(Lang.Uk, "привет")]
    public void ContainsWord(Lang lang, string word) => Assert.True(TestData.Models[lang].Contains(word));

    [Fact]
    public void GibberishIsNowhere()
    {
        foreach (var m in TestData.Models.Values)
            Assert.False(m.Contains("ghbdsn"));
    }

    [Fact]
    public void EachDictionaryHas100000Words()
    {
        // У файлах по 100 000 слів; під час завантаження відкидається коротке сміття (v1.4.0), але не більше 1 %.
        foreach (var m in TestData.Models.Values)
        {
            Assert.Equal(100000, m.Count + m.JunkRemoved);
            Assert.InRange(m.JunkRemoved, 1, 1000);
        }
    }

    [Theory]
    [InlineData(Lang.En, "lt")]
    [InlineData(Lang.En, "lf")]
    [InlineData(Lang.Uk, "фп")]
    public void ShortJunkIsRemoved(Lang lang, string word) => Assert.Null(TestData.Models[lang].GetRank(word));

    [Theory]
    [InlineData(Lang.En, "a")]
    [InlineData(Lang.En, "i")]
    [InlineData(Lang.En, "to")]
    [InlineData(Lang.Uk, "і")]
    [InlineData(Lang.Uk, "де")]
    [InlineData(Lang.Uk, "ще")]
    [InlineData(Lang.Ru, "мы")]
    public void RealShortWordsStay(Lang lang, string word) => Assert.NotNull(TestData.Models[lang].GetRank(word));

    [Fact]
    public void RanksAreCountedInFilteredList()
    {
        // Ранги з розділу 7.1 (у відфільтрованому списку).
        Assert.Equal(183, TestData.Models[Lang.Uk].GetRank("привет"));
        Assert.Equal(2636, TestData.Models[Lang.Uk].GetRank("тест"));
    }

    [Fact]
    public void EmbeddedResourcesArePresent()
    {
        var asm = typeof(LanguageModel).Assembly;
        foreach (var code in new[] { "en", "uk", "ru" })
            Assert.NotNull(asm.GetManifestResourceStream($"KeySwitcher.dict.{code}.txt"));
    }
}
