using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using KeySwitcher.Infrastructure;

namespace KeySwitcher.Settings;

/// <summary>Читання/запис settings.json (атомарно), значення за замовчуванням.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public SettingsStore(string? directory = null)
    {
        Directory = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KeySwitcher");
    }

    public string Directory { get; }
    public string FilePath => Path.Combine(Directory, "settings.json");
    public string BrokenPath => Path.Combine(Directory, "settings.broken.json");

    /// <summary>
    /// Файл існує, але прочитати його не вдалося (S-03): налаштування типові й не зберігаються,
    /// доки файл не прочитано.
    /// </summary>
    public bool LoadFailed => !StoreFile.CanWrite(FilePath);

    public AppSettings Load()
    {
        var status = StoreFile.TryRead(FilePath, out var json, out var error);
        if (status == StoreFile.Status.Missing) return new AppSettings();
        if (status == StoreFile.Status.Unreadable)
        {
            // Файл заблоковано (антивірус, OneDrive) — працюємо з типовими значеннями, файл не чіпаємо й не перезаписуємо.
            Log.Error("settings.json недоступний, використано значення за замовчуванням; запис вимкнено до перезапуску", error);
            return new AppSettings();
        }
        try
        {
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions)
                           ?? throw new JsonException("порожній файл"); // журнал
            settings.Sanitize();
            return settings;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException)
        {
            Log.Error("settings.json пошкоджено, використано значення за замовчуванням", ex);
            StoreFile.SetAsideBroken(FilePath, BrokenPath);
            return new AppSettings();
        }
    }

    /// <summary>Записати зараз. Файл не прочитано під час запуску — <see cref="StoreNotLoadedException"/>.</summary>
    public void Save(AppSettings settings)
    {
        StoreFile.EnsureWritable(FilePath);
        AtomicFile.Write(FilePath, JsonSerializer.Serialize(settings, JsonOptions));
    }

    /// <summary>
    /// S-06: перевірити й серіалізувати зараз, а записати у фоновому потоці. Заборонений запис —
    /// <see cref="StoreNotLoadedException"/> одразу; помилка диска — у <paramref name="onError"/> (фоновий потік).
    /// </summary>
    public void SaveInBackground(AppSettings settings, Action<Exception>? onError = null)
    {
        StoreFile.EnsureWritable(FilePath);
        AtomicFile.WriteInBackground(FilePath, JsonSerializer.Serialize(settings, JsonOptions),
            onError ?? (ex => Log.Error("не вдалося зберегти налаштування", ex)));
    }
}
