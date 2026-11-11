namespace KeySwitcher.Core;

/// <summary>Сніпет: скорочення (без префікса) і повний текст. Текст може бути багаторядковим.</summary>
public sealed record Snippet(string Abbreviation, string Text);

/// <summary>
/// Автотекст (Б4): скорочення з префіксом, набране як окреме слово, після пробілу, Tab чи Enter замінюється
/// повним текстом. Префікс має дати саме ці символи в розкладці, у якій його набрано, а решту скорочення
/// шукаємо в будь-якій розкладці: «;адр», набране в англійській як «;flh», теж спрацьовує.
/// Незмінний: хост замінює весь набір, коли користувач редагує список.
/// </summary>
public sealed class Snippets
{
    public const string DefaultPrefix = ";";

    /// <summary>Найдовше скорочення (без префікса), символів.</summary>
    public const int MaxAbbreviationLength = 30;

    /// <summary>Довший за це або багаторядковий текст хост вставляє через буфер обміну.</summary>
    public const int MaxTypedLength = 60;

    public static readonly Snippets Empty = new(false, DefaultPrefix, Array.Empty<Snippet>());

    private readonly Dictionary<string, Snippet> _byAbbreviation;

    public Snippets(bool enabled, string? prefix, IEnumerable<Snippet> items)
    {
        Enabled = enabled;
        Prefix = NormalizePrefix(prefix);
        _byAbbreviation = new Dictionary<string, Snippet>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            var abbr = NormalizeAbbreviation(item.Abbreviation);
            if (abbr.Length == 0 || item.Text.Length == 0) continue;
            _byAbbreviation.TryAdd(abbr, item with { Abbreviation = abbr, Text = NormalizeText(item.Text) });
        }
    }

    public bool Enabled { get; }
    public string Prefix { get; }
    public int Count => _byAbbreviation.Count;
    public IEnumerable<Snippet> Items => _byAbbreviation.Values;

    public bool IsActive => Enabled && _byAbbreviation.Count > 0;

    /// <summary>Префікс без пробілів по краях; порожній — типовий.</summary>
    public static string NormalizePrefix(string? prefix)
    {
        var p = (prefix ?? string.Empty).Trim();
        return p.Length == 0 ? DefaultPrefix : p;
    }

    /// <summary>
    /// Чи дійде префікс до ядра: усі його знаки мають набиратися в одній розкладці клавішами, що потрапляють
    /// у буфер слова (літери, цифри, <see cref="VirtualKeys.DefaultWordKeys"/>). Знак на іншій клавіші
    /// (наприклад, «=») завершує слово, і сніпет ніколи не спрацює. Без розкладок перевірити нічим — true.
    /// </summary>
    public static bool IsPrefixTypable(string prefix, IReadOnlyCollection<ILayoutTable> tables)
    {
        if (string.IsNullOrEmpty(prefix) || tables.Count == 0) return true;
        var wordKeys = new HashSet<int>(VirtualKeys.DefaultWordKeys);
        wordKeys.UnionWith(SwitchEngine.LetterKeysFromTables(tables));
        return tables.Any(table => prefix.All(ch => table.Entries.Any(e =>
            e.Ch == ch && (wordKeys.Contains(e.Vk) || VirtualKeys.IsDigit(e.Vk)))));
    }

    /// <summary>Скорочення без пробілів і без префікса (якщо його вписали разом).</summary>
    public static string NormalizeAbbreviation(string? abbreviation) =>
        new string((abbreviation ?? string.Empty).Where(c => !char.IsWhiteSpace(c)).ToArray());

    /// <summary>Рядки розділяються лише «\n»: так у тексті кожен перенос — один символ (один Backspace).</summary>
    public static string NormalizeText(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    /// <summary>Текст для вставки в Windows: переноси «\r\n».</summary>
    public static string ToWindowsText(string text) => NormalizeText(text).Replace("\n", "\r\n");

    /// <summary>Чи вставляти текст через буфер обміну, а не друкувати.</summary>
    public static bool NeedsClipboard(string text) => text.Length > MaxTypedLength || text.IndexOfAny(new[] { '\n', '\r', '\t' }) >= 0;

    /// <summary>
    /// Сніпет для набраних клавіш: перші клавіші дають префікс у розкладці набору, решта — скорочення в
    /// будь-якій із розкладок (спершу в розкладці набору). null — не сніпет.
    /// </summary>
    public Snippet? Match(IReadOnlyList<KeyStroke> keys, Lang source, Converter converter)
    {
        if (!IsActive || keys.Count <= Prefix.Length || keys.Count > Prefix.Length + MaxAbbreviationLength
            || !converter.Has(source)) return null;
        var head = new KeyStroke[Prefix.Length];
        for (int i = 0; i < head.Length; i++) head[i] = keys[i];
        if (!string.Equals(converter.Render(head, source), Prefix, StringComparison.Ordinal)) return null;

        var rest = new KeyStroke[keys.Count - Prefix.Length];
        for (int i = 0; i < rest.Length; i++) rest[i] = keys[Prefix.Length + i];
        foreach (var lang in new[] { source }.Concat(converter.Languages.Where(l => l != source)))
        {
            var text = converter.Render(rest, lang);
            if (Converter.IsConvertible(text) && _byAbbreviation.TryGetValue(text, out var snippet)) return snippet;
        }
        return null;
    }
}
