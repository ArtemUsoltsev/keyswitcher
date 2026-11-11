namespace KeySwitcher.Core;

/// <summary>Нормалізація слова (розділ 6.3) і алфавіти мов.</summary>
public static class TextNormalizer
{
    public const string EnAlphabet = "abcdefghijklmnopqrstuvwxyz";
    public const string UkAlphabet = "абвгґдеєжзиіїйклмнопрстуфхцчшщьюя";
    public const string RuAlphabet = "абвгдеёжзийклмнопрстуфхцчшщъыьэюя";

    public static string Alphabet(Lang lang) => lang switch
    {
        Lang.En => EnAlphabet,
        Lang.Uk => UkAlphabet,
        Lang.Ru => RuAlphabet,
        _ => string.Empty
    };

    public static bool IsAlphabetLetter(char ch, Lang lang) => Alphabet(lang).IndexOf(char.ToLowerInvariant(ch)) >= 0;

    public static bool IsApostrophe(char ch) => ch is '\'' or '\u2019' or '\u02BC';

    /// <summary>
    /// Нижній регістр, обрізання з країв усього, що не є літерою алфавіту мови,
    /// апострофи всередині приводяться до '.
    /// </summary>
    public static string Normalize(string text, Lang lang)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var alphabet = Alphabet(lang);
        var lower = text.ToLowerInvariant();
        int start = 0, end = lower.Length - 1;
        while (start <= end && alphabet.IndexOf(lower[start]) < 0) start++;
        while (end >= start && alphabet.IndexOf(lower[end]) < 0) end--;
        if (start > end) return string.Empty;
        var core = lower.Substring(start, end - start + 1);
        if (core.IndexOf('\u2019') >= 0 || core.IndexOf('\u02BC') >= 0)
            core = core.Replace('\u2019', '\'').Replace('\u02BC', '\'');
        return core;
    }

    /// <summary>
    /// Нормалізація слова-винятку з налаштувань так само, як детектор нормалізує слова
    /// (типографські апострофи, розділові знаки з країв): «М’ята» → «м'ята», «ok!» → «ok».
    /// </summary>
    public static string NormalizeExclusion(string word)
    {
        var trimmed = (word ?? string.Empty).Trim();
        var lang = Converter.DetectScript(trimmed, Lang.Uk);
        if (lang is null) return trimmed.ToLowerInvariant();
        var normalized = Normalize(trimmed, lang.Value);
        return normalized.Length > 0 ? normalized : trimmed.ToLowerInvariant();
    }

    /// <summary>Чи складається нормалізоване слово лише з літер алфавіту (і внутрішніх апострофа/дефіса).</summary>
    public static bool IsValidWord(string normalized, Lang lang)
    {
        if (normalized.Length == 0) return false;
        var alphabet = Alphabet(lang);
        foreach (var ch in normalized)
        {
            if (alphabet.IndexOf(ch) >= 0) continue;
            if (ch is '\'' or '-') continue;
            return false;
        }
        return true;
    }

    /// <summary>Кількість літер алфавіту мови в слові.</summary>
    public static int LetterCount(string normalized, Lang lang)
    {
        var alphabet = Alphabet(lang);
        int n = 0;
        foreach (var ch in normalized)
            if (alphabet.IndexOf(ch) >= 0) n++;
        return n;
    }
}
