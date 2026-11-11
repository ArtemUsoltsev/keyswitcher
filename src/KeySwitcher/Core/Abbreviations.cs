namespace KeySwitcher.Core;

/// <summary>
/// Загальноприйняті скорочення української й російської (Ж2): «розд.», «с.», «цит.», «тис.», «грн». У частотних
/// словниках їх немає або вони надто рідкісні, тож без списку слово зі скороченням ніколи не виправлялося.
/// Список складено за правописом і звичаями оформлення, не за корпусом стенда.
/// </summary>
public static class Abbreviations
{
    // Пишуться з крапкою; слово — без неї, малими.
    private static readonly HashSet<string> UkDotted = new(StringComparer.Ordinal)
    {
        "с", "стор", "р", "рр", "ст", "п", "пп", "ч", "т", "тт", "вид", "ред", "упор", "укл", "перекл", "цит",
        "див", "напр", "табл", "рис", "мал", "розд", "підрозд", "гл", "прим", "зокр", "тис", "коп", "тиж", "міс",
        "проф", "акад", "доц", "канд", "д-р", "вул", "просп", "пров", "пл", "обл", "ім", "англ", "укр", "рос",
        "лат", "нім", "фр", "франц", "грец", "ін", "пор", "авт", "зб", "вип", "кн", "арк", "м", "смт", "с-ще",
        "о", "дод", "абз", "пт", "хв", "сек", "год", "млн", "млрд", "ел", "гр", "мін",
    };

    // Одиниці й гроші, які пишуться без крапки.
    private static readonly HashSet<string> UkPlain = new(StringComparer.Ordinal)
    {
        "хв", "год", "грн", "млн", "млрд", "км", "кг", "мм", "см", "га", "тис", "дол", "євро",
    };

    private static readonly HashSet<string> RuDotted = new(StringComparer.Ordinal)
    {
        "с", "стр", "г", "гг", "ст", "п", "пп", "ч", "т", "тт", "изд", "ред", "сост", "цит", "см", "напр", "табл",
        "рис", "разд", "гл", "прим", "тыс", "руб", "коп", "нед", "мес", "проф", "акад", "доц", "канд", "ул",
        "пр", "пер", "обл", "им", "англ", "рус", "лат", "нем", "фр", "франц", "грец", "др", "ср", "в", "вв", "э",
        "н", "ок", "св", "кн", "вып", "сб", "ил", "л", "м", "спб", "доп", "перев", "о", "д", "мин", "сек", "млн",
        "млрд", "гр", "род", "ум",
    };

    private static readonly HashSet<string> RuPlain = new(StringComparer.Ordinal)
    {
        "мин", "сек", "млн", "млрд", "км", "кг", "мм", "см", "га", "руб", "долл",
    };

    /// <summary>
    /// Набране в мові lang — скорочення: нормалізоване слово є в списку тих, що з крапкою, і в тексті одразу після
    /// нього крапка; або воно в списку тих, що без крапки.
    /// </summary>
    public static bool Matches(Lang lang, string normalized, string rendered)
    {
        HashSet<string> dotted, plain;
        switch (lang)
        {
            case Lang.Uk: dotted = UkDotted; plain = UkPlain; break;
            case Lang.Ru: dotted = RuDotted; plain = RuPlain; break;
            default: return false;
        }
        if (normalized.Length == 0) return false;
        if (plain.Contains(normalized)) return true;
        return dotted.Contains(normalized) && HasDotAfter(rendered, normalized);
    }

    /// <summary>Скорочення з крапкою (для оцінки слова в рядку).</summary>
    private static bool HasDotAfter(string rendered, string normalized)
    {
        int at = rendered.ToLowerInvariant().IndexOf(normalized, StringComparison.Ordinal);
        int after = at + normalized.Length;
        return at >= 0 && after < rendered.Length && rendered[after] == '.';
    }
}
