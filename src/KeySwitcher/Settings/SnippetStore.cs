using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using KeySwitcher.Core;
using KeySwitcher.Infrastructure;

namespace KeySwitcher.Settings;

/// <summary>Один сніпет у файлі: скорочення без префікса і повний текст.</summary>
public sealed class SnippetEntry
{
    public string Abbreviation { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
}

/// <summary>Вміст snippets.json. Типово сніпети ввімкнені, але список порожній.</summary>
public sealed class SnippetSettings
{
    public bool Enabled { get; set; } = true;
    public string Prefix { get; set; } = Snippets.DefaultPrefix;
    public List<SnippetEntry> Items { get; set; } = new();

    public SnippetSettings Clone() => new()
    {
        Enabled = Enabled,
        Prefix = Prefix,
        Items = Items.Select(i => new SnippetEntry { Abbreviation = i.Abbreviation, Text = i.Text }).ToList()
    };

    /// <summary>Прибрати порожні записи й повтори скорочень, нормалізувати префікс і переноси рядків.</summary>
    public void Sanitize()
    {
        Prefix = Snippets.NormalizePrefix(Prefix);
        Items ??= new List<SnippetEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Items = Items.Where(i => i is not null)
            .Select(i => new SnippetEntry
            {
                Abbreviation = Snippets.NormalizeAbbreviation(i.Abbreviation),
                Text = Snippets.NormalizeText(i.Text ?? string.Empty)
            })
            .Where(i => i.Abbreviation.Length > 0 && i.Text.Length > 0 && seen.Add(i.Abbreviation))
            .ToList();
    }

    /// <summary>Набір для ядра.</summary>
    public Snippets ToSnippets() =>
        new(Enabled, Prefix, Items.Select(i => new Snippet(i.Abbreviation, i.Text)));
}

/// <summary>snippets.json поруч із settings.json (атомарний запис, як у <see cref="SettingsStore"/>).</summary>
public sealed class SnippetStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>Сніпети збережено з вікна налаштувань: хост бере новий набір.</summary>
    public static event Action<SnippetSettings>? Saved;

    public SnippetStore(string? directory = null)
    {
        Directory = directory ?? new SettingsStore().Directory;
    }

    public string Directory { get; }
    public string FilePath => Path.Combine(Directory, "snippets.json");
    public string BrokenPath => Path.Combine(Directory, "snippets.broken.json");

    /// <summary>Файл існує, але прочитати його не вдалося: сніпети не зберігаються (S-03).</summary>
    public bool LoadFailed => !StoreFile.CanWrite(FilePath);

    public SnippetSettings Load()
    {
        var status = StoreFile.TryRead(FilePath, out var json, out var error);
        if (status == StoreFile.Status.Missing) return new SnippetSettings();
        if (status == StoreFile.Status.Unreadable)
        {
            Log.Error("snippets.json недоступний; запис вимкнено, щоб не затерти файл", error);
            return new SnippetSettings();
        }
        try
        {
            var settings = JsonSerializer.Deserialize<SnippetSettings>(json, JsonOptions)
                           ?? throw new JsonException("порожній файл"); // журнал
            settings.Sanitize();
            return settings;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException)
        {
            Log.Error("snippets.json пошкоджено, сніпети не завантажено", ex);
            StoreFile.SetAsideBroken(FilePath, BrokenPath);
            return new SnippetSettings();
        }
    }

    /// <summary>Записати. Файл не прочитано — <see cref="StoreNotLoadedException"/> (це <see cref="IOException"/>).</summary>
    public void Save(SnippetSettings settings)
    {
        StoreFile.EnsureWritable(FilePath);
        AtomicFile.Write(FilePath, JsonSerializer.Serialize(settings, JsonOptions));
    }

    /// <summary>Зберегти й повідомити запущений хост.</summary>
    public void SaveAndNotify(SnippetSettings settings)
    {
        Save(settings);
        Saved?.Invoke(settings.Clone());
    }
}
