using System.Text;

namespace KeySwitcher.Core;

/// <summary>Натискання → текст у будь-якій розкладці; текст → натискання (розділ 5.4).</summary>
public sealed class Converter
{
    private readonly Dictionary<Lang, ILayoutTable> _tables = new();
    private readonly Dictionary<Lang, Dictionary<char, KeyStroke>> _reverse = new();

    public Converter(IEnumerable<ILayoutTable> tables)
    {
        foreach (var table in tables)
        {
            _tables[table.Lang] = table;
            _reverse[table.Lang] = BuildReverse(table);
        }
    }

    /// <summary>Замінити таблицю мови (додано розкладку або активна інша розкладка тієї ж мови).</summary>
    public void SetTable(ILayoutTable table)
    {
        _tables[table.Lang] = table;
        _reverse[table.Lang] = BuildReverse(table);
    }

    /// <summary>Прибрати мову, розкладку якої видалено з Windows.</summary>
    public void RemoveTable(Lang lang)
    {
        _tables.Remove(lang);
        _reverse.Remove(lang);
    }

    public IReadOnlyCollection<Lang> Languages => _tables.Keys;

    public bool Has(Lang lang) => _tables.ContainsKey(lang);

    public ILayoutTable Table(Lang lang) => _tables[lang];

    /// <summary>Символ для одного натискання з урахуванням правила CapsLock (5.2).</summary>
    public static char RenderKey(KeyStroke key, ILayoutTable table)
    {
        var plain = table.GetChar(key.Vk, false);
        if (plain is char p && char.IsLetter(p))
        {
            bool upper = key.Shift ^ key.Caps;
            if (!upper) return char.ToLower(p);
            return table.GetChar(key.Vk, true) is char s && char.IsLetter(s) ? char.ToUpper(s) : char.ToUpper(p);
        }
        return table.GetChar(key.Vk, key.Shift) ?? '\0';
    }

    /// <summary>Текст, який дали б натискання в цій розкладці. Невідома клавіша дає '\0'.</summary>
    public static string Render(IReadOnlyList<KeyStroke> keys, ILayoutTable table)
    {
        var sb = new StringBuilder(keys.Count);
        foreach (var k in keys) sb.Append(RenderKey(k, table));
        return sb.ToString();
    }

    public string Render(IReadOnlyList<KeyStroke> keys, Lang lang) =>
        _tables.TryGetValue(lang, out var t) ? Render(keys, t) : new string('\0', keys.Count);

    /// <summary>Чи можна конвертувати: жодна клавіша не дала '\0'.</summary>
    public static bool IsConvertible(string rendered) => rendered.IndexOf('\0') < 0;

    public IReadOnlyList<ParsedKey> Parse(string text, ILayoutTable table)
    {
        var reverse = _reverse.TryGetValue(table.Lang, out var r) && ReferenceEquals(_tables[table.Lang], table)
            ? r
            : BuildReverse(table);
        var result = new List<ParsedKey>(text.Length);
        foreach (var ch in text)
            result.Add(reverse.TryGetValue(ch, out var key) ? ParsedKey.FromKey(key) : ParsedKey.FromLiteral(ch));
        return result;
    }

    private static Dictionary<char, KeyStroke> BuildReverse(ILayoutTable table)
    {
        var reverse = new Dictionary<char, KeyStroke>();
        // Спершу без Shift, потім із Shift: перший знайдений варіант виграє.
        foreach (var e in table.Entries.OrderBy(e => e.Shift).ThenBy(e => e.Vk))
            reverse.TryAdd(e.Ch, new KeyStroke(e.Vk, e.Shift, false));
        return reverse;
    }

    public string ConvertText(string text, Lang from, Lang to)
    {
        if (from == to || !Has(from) || !Has(to)) return text;
        var toTable = _tables[to];
        var parsed = Parse(text, _tables[from]);
        var sb = new StringBuilder(text.Length);
        for (int i = 0; i < parsed.Count; i++)
        {
            var p = parsed[i];
            if (p.Key is KeyStroke k)
            {
                var ch = RenderKey(k, toTable);
                sb.Append(ch == '\0' ? text[i] : ch);
            }
            else sb.Append(p.Literal);
        }
        return sb.ToString();
    }

    /// <summary>Мова фрагмента за письмом; null, якщо у фрагменті немає літер.</summary>
    public static Lang? DetectScript(string fragment, Lang primaryCyrillic)
    {
        bool latin = false, cyr = false, uk = false, ru = false;
        foreach (var raw in fragment)
        {
            var ch = char.ToLowerInvariant(raw);
            if (ch is >= 'a' and <= 'z') latin = true;
            else if (ch is >= 'Ѐ' and <= 'ӿ')
            {
                cyr = true;
                if (ch is 'і' or 'ї' or 'є' or 'ґ') uk = true;
                if (ch is 'ы' or 'э' or 'ъ' or 'ё') ru = true;
            }
        }
        if (latin) return Lang.En;
        if (!cyr) return null;
        if (uk && !ru) return Lang.Uk;
        if (ru && !uk) return Lang.Ru;
        return primaryCyrillic;
    }

    /// <summary>Перетворення виділеного тексту (8.2): латиниця → основна кирилична, кирилиця → En.</summary>
    public string ConvertSelection(string text, Lang primaryCyrillic) =>
        ConvertSelection(text, primaryCyrillic, out _);

    public string ConvertSelection(string text, Lang primaryCyrillic, out Lang? resultLang)
    {
        resultLang = null;
        var fragments = Split(text);
        var langs = new Lang?[fragments.Count];
        for (int i = 0; i < fragments.Count; i++)
            if (!fragments[i].IsSeparator)
                langs[i] = DetectScript(fragments[i].Text, primaryCyrillic);

        // Фрагмент без літер бере мову сусіднього (попереднього, інакше наступного). Два проходи — лінійно (H-05).
        var resolved = (Lang?[])langs.Clone();
        var next = new Lang?[fragments.Count];
        Lang? seen = null;
        for (int i = fragments.Count - 1; i >= 0; i--)
        {
            next[i] = seen;
            if (!fragments[i].IsSeparator && langs[i] is not null) seen = langs[i];
        }
        Lang? prev = null;
        for (int i = 0; i < fragments.Count; i++)
        {
            if (fragments[i].IsSeparator) continue;
            if (langs[i] is not null) { prev = langs[i]; continue; }
            resolved[i] = prev ?? next[i];
        }

        var sb = new StringBuilder(text.Length);
        for (int i = 0; i < fragments.Count; i++)
        {
            var f = fragments[i];
            if (f.IsSeparator || resolved[i] is not Lang from) { sb.Append(f.Text); continue; }
            var to = from == Lang.En ? primaryCyrillic : Lang.En;
            sb.Append(ConvertText(f.Text, from, to));
            if (langs[i] is not null) resultLang ??= to;
        }
        return sb.ToString();
    }

    private readonly record struct Fragment(string Text, bool IsSeparator);

    private static List<Fragment> Split(string text)
    {
        var list = new List<Fragment>();
        int i = 0;
        while (i < text.Length)
        {
            bool sep = char.IsWhiteSpace(text[i]);
            int start = i;
            while (i < text.Length && char.IsWhiteSpace(text[i]) == sep) i++;
            list.Add(new Fragment(text.Substring(start, i - start), sep));
        }
        return list;
    }
}
