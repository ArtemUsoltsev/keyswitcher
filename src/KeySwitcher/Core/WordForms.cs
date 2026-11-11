namespace KeySwitcher.Core;

/// <summary>
/// Словоформи поза словником (Ж16): «рушії», «шару», «сфер», «суден» — справжні слова, яких немає серед 100 000
/// найчастіших, але інша форма того самого слова є («рушій», «шар», «сфера», «судно»). Заміна закінчення —
/// груба, без морфології: досить, щоб справжню рідкісну форму не «виправляти» на випадкове слово іншої мови.
/// </summary>
public static class WordForms
{
    private static readonly string[] Uk =
    {
        "", "а", "я", "о", "е", "є", "и", "і", "ї", "у", "ю", "ь", "ом", "ем", "єм", "ам", "ям", "ах", "ях", "ами",
        "ями", "ій", "ої", "ою", "ею", "єю", "ий", "ого", "ому", "им", "их", "ими", "ія", "ії", "ію", "ів", "ей",
        "ові", "еві", "єві", "ти", "ть", "ла", "ло", "ли", "в", "но", "на", "ні", "не", "ня", "ні", "ують", "ює",
        "ює", "ють", "ує", "ать", "ять", "ить", "іть",
    };

    private static readonly string[] Ru =
    {
        "", "а", "я", "о", "е", "ы", "и", "у", "ю", "ь", "ом", "ем", "ам", "ям", "ах", "ях", "ами", "ями", "ой",
        "ей", "ий", "ый", "ая", "яя", "ое", "ее", "ые", "ие", "ого", "его", "ому", "ему", "ым", "им", "ых", "их",
        "ыми", "ими", "ую", "юю", "ов", "ев", "но", "на", "ть", "ла", "ло", "ли", "ет", "ют", "ут", "ит", "ат", "ят",
    };

    private static readonly string[] En = { "", "s", "es", "ed", "d", "ing", "er", "ers", "ly", "y", "ies", "ied" };

    private static string[] Endings(Lang lang) => lang switch { Lang.Uk => Uk, Lang.Ru => Ru, _ => En };

    public const int MinStem = 3;

    /// <summary>Найкращий ранг іншої форми слова (заміна закінчення); null — немає.</summary>
    public static int? Rank(LanguageModel model, string word)
    {
        if (word.Length < MinStem + 1) return null;
        var endings = Endings(model.Lang);
        int? best = null;
        foreach (var cut in endings)
        {
            if (!word.EndsWith(cut, StringComparison.Ordinal) || word.Length - cut.Length < MinStem) continue;
            var stem = word[..^cut.Length];
            foreach (var add in endings)
            {
                if (add == cut) continue;
                if (model.GetRank(stem + add) is int r && (best is null || r < best)) best = r;
            }
        }
        return best;
    }
}
