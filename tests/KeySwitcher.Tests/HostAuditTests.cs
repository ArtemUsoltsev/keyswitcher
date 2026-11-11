using System.Diagnostics;
using KeySwitcher.Core;
using KeySwitcher.Layouts;

namespace KeySwitcher.Tests;

/// <summary>Знахідки аудиту 2026-11-11 у хості, що мають чисту логіку: H-05 і мова розкладки за HKL.</summary>
public class HostAuditTests
{
    [Fact]
    public void LargeSelectionWithoutLettersConvertsInLinearTime()
    {
        // H-05: 100 000 чисел без літер — раніше пошук мови сусіда був квадратичним.
        var text = string.Join(" ", Enumerable.Range(0, 100_000).Select(i => (i % 1000).ToString())) + " ghbdsn";
        var conv = new Converter(FakeLayouts.All);
        var sw = Stopwatch.StartNew();
        var result = conv.ConvertSelection(text, Lang.Uk);
        Assert.True(sw.ElapsedMilliseconds < 2000, $"{sw.ElapsedMilliseconds} мс");
        Assert.EndsWith("привіт", result);
    }

    [Fact]
    public void NeighbourLanguageIsPreviousThenNext()
    {
        var conv = new Converter(FakeLayouts.All);
        Assert.Equal("123 привіт", conv.ConvertSelection("123 ghbdsn", Lang.Uk));
        Assert.Equal("привіт 123", conv.ConvertSelection("ghbdsn 123", Lang.Uk));
    }

    [Theory]
    [InlineData(0x04220422L, Lang.Uk)]
    [InlineData(unchecked((long)0xF0A80422L), Lang.Uk)] // варіант розкладки
    [InlineData(0x04190419L, Lang.Ru)]
    [InlineData(0x04090409L, Lang.En)]
    public void LayoutLanguageFromHkl(long hkl, Lang expected)
    {
        Assert.Equal(expected, LayoutService.LangOf((nint)hkl));
    }

    [Fact]
    public void ForeignLayoutUnderUkrainianIsNotUkrainian()
    {
        // US, додана під українською мовою: її клавіші дають латиницю, таблицею «Uk» вона бути не може.
        Assert.Null(LayoutService.LangOf((nint)0x04090422L));
    }
}
