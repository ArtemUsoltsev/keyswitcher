using KeySwitcher.Core;

namespace KeySwitcher.Tests;

/// <summary>Реальні словники з Resources/dict (скопійовані як вміст), завантажені один раз.</summary>
public static class TestData
{
    private static readonly Lazy<IReadOnlyDictionary<Lang, LanguageModel>> _models = new(Load);

    public static IReadOnlyDictionary<Lang, LanguageModel> Models => _models.Value;

    private static IReadOnlyDictionary<Lang, LanguageModel> Load()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "dict");
        var result = new Dictionary<Lang, LanguageModel>();
        foreach (var lang in new[] { Lang.En, Lang.Uk, Lang.Ru })
        {
            result[lang] = LanguageModel.FromWords(lang, File.ReadLines(Path.Combine(dir, lang.Code() + ".txt")));
            result[lang].Forms = FormFilter.FromFile(Path.Combine(AppContext.BaseDirectory, "forms", lang.Code() + ".bloom"));
        }
        return result;
    }
}
