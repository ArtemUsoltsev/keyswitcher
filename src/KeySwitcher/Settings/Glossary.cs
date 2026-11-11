using System.Text;
using KeySwitcher.Core;
using KeySwitcher.Infrastructure;

namespace KeySwitcher.Settings;

/// <summary>
/// Корпоративний глосарій: слова, які адміністратор кладе в glossary.txt (одне слово в рядку, # — коментар).
/// Шукається в %ProgramData%\KeySwitcher\ і поруч із exe. Такі слова не виправляються, коли набрані правильно,
/// і впізнаються, коли набрані не в тій розкладці (LNTR → ДТЕК).
/// </summary>
public static class Glossary
{
    public const string FileName = "glossary.txt";

    public static IEnumerable<string> DefaultLocations()
    {
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "KeySwitcher", FileName);
        yield return Path.Combine(AppContext.BaseDirectory, FileName);
    }

    /// <summary>
    /// Слова з усіх файлів. Файл у %ProgramData%, який можуть змінити не лише адміністратори, пропускається (S-01).
    /// Копія поруч з exe не перевіряється: у Program Files вона й так лише для адміністраторів, а переносна копія
    /// належить самому користувачеві.
    /// </summary>
    public static HashSet<string> Load(IEnumerable<string>? locations = null) =>
        Load(locations, AdminFileTrust.AppliesTo);

    internal static HashSet<string> Load(IEnumerable<string>? locations, Func<string, bool> requireAdminOwned)
    {
        var words = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in (locations ?? DefaultLocations()).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (!File.Exists(path)) continue;
                if (requireAdminOwned(path) && AdminFileTrust.Check(path) is { } reason)
                {
                    Log.Error($"глосарій пропущено: {path} можуть змінити не лише адміністратори — {reason}");
                    continue;
                }
                int before = words.Count;
                foreach (var word in Parse(File.ReadLines(path, Encoding.UTF8))) words.Add(word);
                Log.Info($"глосарій: {words.Count - before} слів з {path}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Error("глосарій недоступний: " + path, ex);
            }
        }
        return words;
    }

    /// <summary>Рядки файлу → нормалізовані слова. Порожні рядки й коментарі пропускаються.</summary>
    public static IEnumerable<string> Parse(IEnumerable<string> lines)
    {
        foreach (var raw in lines)
        {
            var line = raw.Trim().TrimStart('﻿');
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var word = TextNormalizer.NormalizeExclusion(line);
            if (word.Length > 0) yield return word;
        }
    }
}
