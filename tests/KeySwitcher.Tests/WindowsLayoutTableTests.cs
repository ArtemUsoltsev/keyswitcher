using KeySwitcher.Core;
using KeySwitcher.Layouts;

namespace KeySwitcher.Tests;

/// <summary>Fact, що пропускається, якщо розкладки мови немає в системі (xUnit 2 не має динамічного Skip).</summary>
public sealed class LayoutFactAttribute : FactAttribute
{
    public LayoutFactAttribute(Lang lang)
    {
        if (!new LayoutService().Has(lang))
            Skip = $"Розкладка {lang.Code()} не встановлена у Windows";
    }
}

public class WindowsLayoutTableTests
{
    private static void AssertMatchesFake(Lang lang)
    {
        var service = new LayoutService();
        var real = WindowsLayoutTable.Build(lang, service.Layouts[lang]);
        var fake = FakeLayouts.For(lang);
        foreach (var vk in FakeLayouts.Keys)
            foreach (var shift in new[] { false, true })
                Assert.True(fake.GetChar(vk, shift) == real.GetChar(vk, shift),
                    $"{lang}: VK 0x{vk:X2} shift={shift}: очікувано '{fake.GetChar(vk, shift)}', у Windows '{real.GetChar(vk, shift)}'");
    }

    [LayoutFact(Lang.En)]
    public void EnglishMatchesFake() => AssertMatchesFake(Lang.En);

    [LayoutFact(Lang.Uk)]
    public void UkrainianMatchesFake() => AssertMatchesFake(Lang.Uk);

    [LayoutFact(Lang.Ru)]
    public void RussianMatchesFake() => AssertMatchesFake(Lang.Ru);

    [LayoutFact(Lang.Uk)]
    public void UkrainianHasGheWithUpturnAndApostrophe()
    {
        var service = new LayoutService();
        var real = WindowsLayoutTable.Build(Lang.Uk, service.Layouts[Lang.Uk]);
        var all = real.Entries.Select(e => e.Ch).ToHashSet();
        Assert.Contains('ґ', all);
        Assert.True(all.Contains('\'') || all.Contains('\u02BC') || all.Contains('\u2019'), "немає апострофа");
    }

    /// <summary>«п'ять» і «пам'ять», набрані в англійській розкладці, на справжніх розкладках Windows.</summary>
    [LayoutFact(Lang.Uk)]
    public void UkrainianApostropheWordTypedInEnglishIsConverted()
    {
        var service = new LayoutService();
        var tables = service.BuildTables().ToList();
        var uk = tables.First(t => t.Lang == Lang.Uk);
        var converter = new Converter(tables);
        var detector = new Detector(converter, new EngineOptions(), TestData.Models);
        foreach (var word in new[] { "п'ять", "пам'ять", "м'ята" })
        {
            var keys = word.Select(ch =>
            {
                var e = uk.Entries.Where(x => !x.Shift).FirstOrDefault(x => x.Ch == ch || (ch == '\'' && TextNormalizer.IsApostrophe(x.Ch)));
                Assert.True(e.Ch != '\0', $"у розкладці немає '{ch}'");
                return new KeyStroke(e.Vk, false, false);
            }).ToArray();
            if (TestData.Models[Lang.Uk].GetRank(word) is null) continue; // слова немає в словнику
            var typed = converter.Render(keys, Lang.En);
            Assert.True(detector.Decide(keys, Lang.En) == Lang.Uk, $"{typed} → {word}");
        }
    }

    [LayoutFact(Lang.Uk)]
    public void LetterKeysFromTablesIncludeDefaults()
    {
        var service = new LayoutService();
        var keys = SwitchEngine.LetterKeysFromTables(service.BuildTables()).ToHashSet();
        for (int vk = 'A'; vk <= 'Z'; vk++) Assert.Contains(vk, keys);
        Assert.Contains(VirtualKeys.Oem4, keys);
        Assert.Contains(VirtualKeys.Oem6, keys);
    }
}
