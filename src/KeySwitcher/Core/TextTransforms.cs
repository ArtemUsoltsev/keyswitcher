using System.Globalization;
using System.Text;

namespace KeySwitcher.Core;

/// <summary>Перетворення виділеного тексту, крім розкладки: транслітерація й регістр.</summary>
public static class TextTransforms
{
    // Транслітерація за постановою КМУ № 55 від 27.01.2010: друге значення — на початку слова.
    private static readonly Dictionary<char, (string Inside, string Start)> Table = new()
    {
        ['а'] = ("a", "a"), ['б'] = ("b", "b"), ['в'] = ("v", "v"), ['г'] = ("h", "h"), ['ґ'] = ("g", "g"),
        ['д'] = ("d", "d"), ['е'] = ("e", "e"), ['є'] = ("ie", "ye"), ['ж'] = ("zh", "zh"), ['з'] = ("z", "z"),
        ['и'] = ("y", "y"), ['і'] = ("i", "i"), ['ї'] = ("i", "yi"), ['й'] = ("i", "y"), ['к'] = ("k", "k"),
        ['л'] = ("l", "l"), ['м'] = ("m", "m"), ['н'] = ("n", "n"), ['о'] = ("o", "o"), ['п'] = ("p", "p"),
        ['р'] = ("r", "r"), ['с'] = ("s", "s"), ['т'] = ("t", "t"), ['у'] = ("u", "u"), ['ф'] = ("f", "f"),
        ['х'] = ("kh", "kh"), ['ц'] = ("ts", "ts"), ['ч'] = ("ch", "ch"), ['ш'] = ("sh", "sh"),
        ['щ'] = ("shch", "shch"), ['ь'] = ("", ""), ['ю'] = ("iu", "yu"), ['я'] = ("ia", "ya"),
        // Російські літери — за тим самим принципом (постанова їх не описує).
        ['ё'] = ("io", "yo"), ['ы'] = ("y", "y"), ['э'] = ("e", "e"), ['ъ'] = ("", "")
    };

    private static bool IsCyrillicLetter(char ch) => Table.ContainsKey(char.ToLowerInvariant(ch));

    /// <summary>
    /// Кирилиця → латиниця за офіційними правилами (КМУ 2010): «Шевченко Олександр» → «Shevchenko Oleksandr»,
    /// «Згурський» → «Zghurskyi», «Знам'янка» → «Znamianka». Латиниця й інші символи лишаються як є.
    /// </summary>
    public static string Transliterate(string text)
    {
        var sb = new StringBuilder(text.Length + 8);
        int i = 0;
        while (i < text.Length)
        {
            if (!IsCyrillicLetter(text[i]))
            {
                sb.Append(text[i]);
                i++;
                continue;
            }
            int start = i;
            while (i < text.Length && (IsCyrillicLetter(text[i])
                                       || (TextNormalizer.IsApostrophe(text[i]) && i + 1 < text.Length && IsCyrillicLetter(text[i + 1]))))
                i++;
            sb.Append(TransliterateWord(text.Substring(start, i - start)));
        }
        return sb.ToString();
    }

    private static string TransliterateWord(string word)
    {
        int letters = 0, upper = 0;
        foreach (var ch in word)
        {
            if (!char.IsLetter(ch)) continue;
            letters++;
            if (char.IsUpper(ch)) upper++;
        }
        bool allCaps = letters > 1 && upper == letters;

        var sb = new StringBuilder(word.Length + 4);
        bool first = true;
        for (int i = 0; i < word.Length; i++)
        {
            var ch = word[i];
            if (TextNormalizer.IsApostrophe(ch)) continue; // апостроф не передається
            var lower = char.ToLowerInvariant(ch);
            var (inside, start) = Table[lower];
            var part = first ? start : inside;
            // «зг» передається як «zgh», щоб не читалося як «жг».
            if (lower == 'г' && i > 0 && char.ToLowerInvariant(word[i - 1]) == 'з') part = "gh";
            if (allCaps) part = part.ToUpperInvariant();
            else if (char.IsUpper(ch) && part.Length > 0) part = char.ToUpperInvariant(part[0]) + part[1..];
            sb.Append(part);
            first = false;
        }
        return sb.ToString();
    }

    public enum CaseKind { Lower, Upper, Sentence }

    /// <summary>
    /// Наступний регістр по колу: малі → ВЕЛИКІ → Як у реченні → малі. Мішаний текст стає малими.
    /// </summary>
    public static string CycleCase(string text) => ApplyCase(text, NextCase(text));

    public static CaseKind NextCase(string text)
    {
        bool anyLower = false, anyUpper = false;
        foreach (var ch in text)
        {
            if (char.IsLower(ch)) anyLower = true;
            else if (char.IsUpper(ch)) anyUpper = true;
        }
        if (anyLower && !anyUpper) return CaseKind.Upper;
        if (anyUpper && !anyLower) return CaseKind.Sentence;
        return CaseKind.Lower;
    }

    public static string ApplyCase(string text, CaseKind kind)
    {
        var culture = CultureInfo.InvariantCulture;
        switch (kind)
        {
            case CaseKind.Upper: return text.ToUpper(culture);
            case CaseKind.Lower: return text.ToLower(culture);
        }
        // Як у реченні: велика лише на початку тексту й після . ! ? (через пробіл чи новий рядок).
        var chars = text.ToLower(culture).ToCharArray();
        bool capitalize = true;
        for (int i = 0; i < chars.Length; i++)
        {
            var ch = chars[i];
            if (char.IsLetter(ch))
            {
                if (capitalize) chars[i] = char.ToUpper(ch, culture);
                capitalize = false;
            }
            else if (ch is '.' or '!' or '?' or '…')
            {
                capitalize = true;
            }
            else if (!char.IsWhiteSpace(ch) && ch is not ('"' or '«' or '(' or '\''))
            {
                capitalize = capitalize && (ch is '-' or '—');
            }
        }
        return new string(chars);
    }
}
