namespace KeySwitcher.Core;

public enum Lang { En, Uk, Ru }

public static class LangExtensions
{
    /// <summary>Код мови для файлів, налаштувань і журналу: en/uk/ru.</summary>
    public static string Code(this Lang lang) => lang switch
    {
        Lang.En => "en",
        Lang.Uk => "uk",
        Lang.Ru => "ru",
        _ => "?"
    };

    /// <summary>Підпис на іконці: EN/UA/RU.</summary>
    public static string Badge(this Lang lang) => lang switch
    {
        Lang.En => "EN",
        Lang.Uk => "UA",
        Lang.Ru => "RU",
        _ => "?"
    };

    public static bool IsCyrillic(this Lang lang) => lang != Lang.En;

    public static Lang? FromCode(string? code) => code?.Trim().ToLowerInvariant() switch
    {
        "en" => Lang.En,
        "uk" or "ua" => Lang.Uk,
        "ru" => Lang.Ru,
        _ => null
    };

    /// <summary>
    /// LANGID (молодше слово HKL) → мова за первинною мовою: будь-яка англійська (США, Велика Британія,
    /// Канада…), українська, російська.
    /// </summary>
    public static Lang? FromLangId(int langId) => (langId & 0x3FF) switch
    {
        0x09 => Lang.En,
        0x22 => Lang.Uk,
        0x19 => Lang.Ru,
        _ => null
    };
}
