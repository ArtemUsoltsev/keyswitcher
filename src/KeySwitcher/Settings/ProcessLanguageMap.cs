using KeySwitcher.Core;

namespace KeySwitcher.Settings;

/// <summary>
/// Мова за замовчуванням для програми (В4): «code.exe» → «en». Коли вікно програми стає активним,
/// хост перемикає його розкладку на задану мову.
/// </summary>
public static class ProcessLanguageMap
{
    /// <summary>Назва процесу з «.exe» на кінці, без пробілів по краях; порожньо — недопустима.</summary>
    public static string NormalizeProcess(string? name)
    {
        name = (name ?? string.Empty).Trim();
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return string.Empty;
        if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name += ".exe";
        return name;
    }

    /// <summary>Лишає записи з допустимою назвою процесу й відомою мовою; ключі без різниці регістру.</summary>
    public static Dictionary<string, string> Sanitize(IDictionary<string, string>? map)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (map is null) return result;
        foreach (var (key, value) in map)
        {
            var process = NormalizeProcess(key);
            if (process.Length == 0 || LangExtensions.FromCode(value) is not Lang lang) continue;
            result[process] = lang.Code();
        }
        return result;
    }

    /// <summary>Яку мову ввімкнути для програми; null — для неї нічого не задано.</summary>
    public static Lang? Resolve(IReadOnlyDictionary<string, string> map, string? processName)
    {
        if (map.Count == 0 || string.IsNullOrWhiteSpace(processName)) return null;
        var name = NormalizeProcess(Path.GetFileName(processName));
        if (name.Length == 0) return null;
        foreach (var (key, value) in map)
            if (string.Equals(NormalizeProcess(key), name, StringComparison.OrdinalIgnoreCase))
                return LangExtensions.FromCode(value);
        return null;
    }

    /// <summary>
    /// Чи перемикати розкладку: програма має задану мову, ця мова встановлена в Windows і зараз інша.
    /// </summary>
    public static Lang? Decide(IReadOnlyDictionary<string, string> map, string? processName, Lang? current,
        Func<Lang, bool> installed)
    {
        if (Resolve(map, processName) is not Lang target) return null;
        if (!installed(target) || current == target) return null;
        return target;
    }
}
