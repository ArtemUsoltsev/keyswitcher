using System.Globalization;
using System.Reflection;

namespace KeySwitcher.Infrastructure;

/// <summary>
/// Г7: мова інтерфейсу. Ключ перекладу — сам український текст: <c>L("Налаштування")</c>. Переклади — вбудовані
/// файли <c>Resources/l10n/en*.txt</c>, рядки «український текст&lt;TAB&gt;English text» (\n, \t, \\ — екрановані).
/// Тексту без перекладу лишається український. Мова обирається при старті (зміна — після перезапуску).
/// </summary>
internal static class Loc
{
    public const string Auto = "auto";
    public const string Ukrainian = "uk";
    public const string English = "en";

    private static Dictionary<string, string>? _en;

    /// <summary>Чинна мова інтерфейсу: "uk" або "en".</summary>
    public static string Language { get; private set; } = Ukrainian;

    public static bool IsEnglish => Language == English;

    /// <summary>Застосувати налаштування ("auto", "uk", "en").</summary>
    public static void Init(string? setting) => Language = Resolve(setting, CultureInfo.CurrentUICulture);

    /// <summary>"auto": українська, якщо Windows українською чи російською, інакше англійська.</summary>
    public static string Resolve(string? setting, CultureInfo uiCulture) => setting switch
    {
        Ukrainian => Ukrainian,
        English => English,
        _ => uiCulture.TwoLetterISOLanguageName is "uk" or "ru" ? Ukrainian : English
    };

    /// <summary>Текст інтерфейсу мовою інтерфейсу.</summary>
    public static string L(string uk) => IsEnglish && Table.TryGetValue(uk, out var en) ? en : uk;

    /// <summary>Текст із підстановками {0}, {1}… (string.Format).</summary>
    public static string L(string uk, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, L(uk), args);

    /// <summary>Таблиця перекладів (для тестів).</summary>
    internal static IReadOnlyDictionary<string, string> Table => _en ??= LoadTable();

    internal static void ForceLanguage(string language) => Language = language;

    private static Dictionary<string, string> LoadTable()
    {
        var table = new Dictionary<string, string>(StringComparer.Ordinal);
        var asm = Assembly.GetExecutingAssembly();
        foreach (var name in asm.GetManifestResourceNames().Where(n => n.StartsWith("KeySwitcher.l10n.en", StringComparison.Ordinal)).Order())
        {
            using var stream = asm.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is { } line)
            {
                if (line.Length == 0 || line.StartsWith('#')) continue;
                int tab = line.IndexOf('\t');
                if (tab <= 0) continue;
                table[Unescape(line[..tab])] = Unescape(line[(tab + 1)..]);
            }
        }
        return table;
    }

    internal static string Unescape(string s)
    {
        if (s.IndexOf('\\') < 0) return s;
        var sb = new System.Text.StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length)
            {
                char n = s[++i];
                sb.Append(n switch { 'n' => '\n', 't' => '\t', 'r' => '\r', _ => n });
            }
            else sb.Append(s[i]);
        }
        return sb.ToString();
    }
}
