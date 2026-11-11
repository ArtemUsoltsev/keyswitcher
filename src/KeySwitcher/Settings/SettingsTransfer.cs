using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using KeySwitcher.Core;
using static KeySwitcher.Infrastructure.Loc;

namespace KeySwitcher.Settings;

/// <summary>Вміст файла перенесення налаштувань (Д4).</summary>
public sealed class SettingsTransferFile
{
    public const string FormatName = "KeySwitcher.Settings";

    public string? Format { get; set; }
    public int FormatVersion { get; set; } = 1;
    public string? AppVersion { get; set; }
    public DateTime? Exported { get; set; }
    public Dictionary<string, string> Hotkeys { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> LearnedWords { get; set; } = new();
    public List<string> ExcludedWords { get; set; } = new();
    public List<string> ExcludedProcesses { get; set; } = new();
    public Dictionary<string, string> ProcessLanguages { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Корпоративний глосарій цього комп'ютера: на іншому слова стануть особистим словником.</summary>
    public List<string> Glossary { get; set; } = new();
}

/// <summary>Що зміниться після імпорту.</summary>
public sealed record ImportSummary(int LearnedAdded, int ExcludedWordsAdded, int ProcessesAdded, int LanguagesChanged,
    int HotkeysChanged, IReadOnlyList<string> SkippedLocked, string? HotkeyError)
{
    public bool HasChanges => LearnedAdded + ExcludedWordsAdded + ProcessesAdded + LanguagesChanged + HotkeysChanged > 0;
}

/// <summary>
/// Експорт та імпорт налаштувань (Д4): особистий словник, винятки, програми, мови програм, гарячі клавіші
/// й корпоративний глосарій — в одному json. Імпорт доповнює списки, гарячі клавіші замінює; заблоковане
/// адміністратором не чіпає.
/// </summary>
public static class SettingsTransfer
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true
    };

    /// <summary>Усі гарячі клавіші налаштувань: рядкові властивості AppSettings, що починаються з «Hotkey».</summary>
    internal static readonly PropertyInfo[] HotkeyProperties = typeof(AppSettings)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.Name.StartsWith("Hotkey", StringComparison.Ordinal) && p.PropertyType == typeof(string) && p.CanWrite)
        .ToArray();

    public static string Export(AppSettings settings, IEnumerable<string>? glossary = null, string? appVersion = null)
    {
        var file = new SettingsTransferFile
        {
            Format = SettingsTransferFile.FormatName,
            AppVersion = appVersion,
            Exported = DateTime.Now,
            LearnedWords = settings.LearnedWords.ToList(),
            ExcludedWords = settings.ExcludedWords.ToList(),
            ExcludedProcesses = settings.ExcludedProcesses.ToList(),
            ProcessLanguages = new Dictionary<string, string>(settings.ProcessLanguages, StringComparer.OrdinalIgnoreCase),
            Glossary = (glossary ?? Array.Empty<string>()).OrderBy(w => w, StringComparer.OrdinalIgnoreCase).ToList()
        };
        foreach (var p in HotkeyProperties) file.Hotkeys[p.Name] = (string?)p.GetValue(settings) ?? string.Empty;
        return JsonSerializer.Serialize(file, JsonOptions);
    }

    public static void ExportToFile(string path, AppSettings settings, IEnumerable<string>? glossary, string? appVersion)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, Export(settings, glossary, appVersion), new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Розібрати файл. Не той формат чи битий JSON — <see cref="FormatException"/>.</summary>
    public static SettingsTransferFile Parse(string json)
    {
        SettingsTransferFile? file;
        try
        {
            file = JsonSerializer.Deserialize<SettingsTransferFile>(json.TrimStart('﻿'), JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new FormatException(L("файл пошкоджено: {0}", ex.Message), ex);
        }
        if (file is null || file.Format != SettingsTransferFile.FormatName)
            throw new FormatException(L("це не файл налаштувань KeySwitcher"));
        if (file.FormatVersion > 1)
            throw new FormatException(L("файл зроблено новішою версією KeySwitcher"));
        file.Hotkeys ??= new();
        file.LearnedWords ??= new();
        file.ExcludedWords ??= new();
        file.ExcludedProcesses ??= new();
        file.ProcessLanguages ??= new();
        file.Glossary ??= new();
        return file;
    }

    /// <summary>
    /// Нові налаштування після імпорту і перелік змін. <paramref name="current"/> не змінюється.
    /// <paramref name="locked"/> — заблоковане адміністратором; <paramref name="localGlossary"/> — глосарій цього комп'ютера: його слова не дублюються в особистому словнику.
    /// </summary>
    public static (AppSettings Result, ImportSummary Summary) Apply(AppSettings current, SettingsTransferFile file,
        IReadOnlySet<string>? locked = null, IReadOnlySet<string>? localGlossary = null)
    {
        var s = current.Clone();
        var skipped = new List<string>();

        int learned = 0, excluded = 0, processes = 0, languages = 0, hotkeys = 0;
        if (Allowed(nameof(AppSettings.LearnedWords)))
        {
            var words = file.LearnedWords.Concat(file.Glossary.Where(w => localGlossary is null || !localGlossary.Contains(w)));
            learned = AddAll(s.LearnedWords, words, TextNormalizer.NormalizeExclusion);
        }
        if (Allowed(nameof(AppSettings.ExcludedWords)))
            excluded = AddAll(s.ExcludedWords, file.ExcludedWords, w => w.Trim());
        if (Allowed(nameof(AppSettings.ExcludedProcesses)))
            processes = AddAll(s.ExcludedProcesses, file.ExcludedProcesses, ProcessLanguageMap.NormalizeProcess);
        if (Allowed(nameof(AppSettings.ProcessLanguages)))
        {
            foreach (var (process, lang) in ProcessLanguageMap.Sanitize(file.ProcessLanguages))
            {
                if (s.ProcessLanguages.TryGetValue(process, out var old) && old == lang) continue;
                s.ProcessLanguages[process] = lang;
                languages++;
            }
        }

        var before = HotkeyProperties.ToDictionary(p => p.Name, p => (string?)p.GetValue(s));
        foreach (var p in HotkeyProperties)
        {
            if (!file.Hotkeys.TryGetValue(p.Name, out var value)) continue;
            var parsed = Hotkey.Parse(value).ToString();
            if (parsed == (string?)p.GetValue(s)) continue;
            if (!Allowed(p.Name)) continue;
            p.SetValue(s, parsed);
            hotkeys++;
        }
        string? hotkeyError = null;
        if (hotkeys > 0 && s.ValidateHotkeys() is { } error)
        {
            // Гарячі клавіші з файла конфліктують між собою чи з налаштуваннями — лишаємо свої.
            foreach (var p in HotkeyProperties) p.SetValue(s, before[p.Name]);
            hotkeyError = error;
            hotkeys = 0;
        }

        s.Sanitize();
        return (s, new ImportSummary(learned, excluded, processes, languages, hotkeys, skipped, hotkeyError));

        bool Allowed(string property)
        {
            if (locked is null || !locked.Contains(property)) return true;
            if (!skipped.Contains(property)) skipped.Add(property);
            return false;
        }
    }

    private static int AddAll(List<string> target, IEnumerable<string> items, Func<string, string> normalize)
    {
        int added = 0;
        foreach (var raw in items)
        {
            var item = normalize(raw ?? string.Empty);
            if (item.Length == 0 || target.Contains(item, StringComparer.OrdinalIgnoreCase)) continue;
            target.Add(item);
            added++;
        }
        return added;
    }

    /// <summary>Текст підтвердження імпорту.</summary>
    public static string Describe(ImportSummary summary)
    {
        var lines = new List<string>();
        if (summary.LearnedAdded > 0) lines.Add(L("Мої слова: додати {0}", summary.LearnedAdded));
        if (summary.ExcludedWordsAdded > 0) lines.Add(L("Не виправляти: додати {0}", summary.ExcludedWordsAdded));
        if (summary.ProcessesAdded > 0) lines.Add(L("Програми-виключення: додати {0}", summary.ProcessesAdded));
        if (summary.LanguagesChanged > 0) lines.Add(L("Мова для програми: задати для {0}", summary.LanguagesChanged));
        if (summary.HotkeysChanged > 0) lines.Add(L("Гарячі клавіші: замінити {0}", summary.HotkeysChanged));
        if (summary.HotkeyError is not null)
            lines.Add(L("Гарячі клавіші з файла не підійшли й лишаться ваші: {0}", summary.HotkeyError));
        if (summary.SkippedLocked.Count > 0)
            lines.Add(L("Не змінюється, бо встановлено адміністратором: {0}", string.Join(", ", summary.SkippedLocked)));
        if (!summary.HasChanges) lines.Insert(0, L("У файлі немає нічого нового для цього комп'ютера."));
        return string.Join(Environment.NewLine, lines);
    }
}
