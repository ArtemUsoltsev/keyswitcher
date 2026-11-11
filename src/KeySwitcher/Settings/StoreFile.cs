using System.Collections.Concurrent;
using System.Text;
using KeySwitcher.Infrastructure;
using static KeySwitcher.Infrastructure.Loc;

namespace KeySwitcher.Settings;

/// <summary>Файл налаштувань існує, але його не вдалося прочитати: запис заборонено, щоб не затерти його типовими.</summary>
public sealed class StoreNotLoadedException : IOException
{
    public StoreNotLoadedException(string path)
        : base(L("Файл {0} не вдалося прочитати під час запуску, тому зміни не зберігаються, щоб не затерти його. Перезапустіть KeySwitcher.", Path.GetFileName(path)))
    {
        FilePath = path;
    }

    public string FilePath { get; }
}

/// <summary>
/// S-03: читання файлів у %AppData%\KeySwitcher зі станом «не прочитано». Записувати можна лише файл, який
/// прочитано успішно або якого справді немає. Файл зайнятий чи недоступний (антивірус, OneDrive, права) —
/// кілька спроб з короткою паузою, далі запис у цей файл заборонено до наступного успішного читання.
/// Стан спільний для всіх екземплярів сховищ (ключ — повний шлях): хост і вікно створюють їх окремо.
/// </summary>
public static class StoreFile
{
    public enum Status { Ok, Missing, Unreadable }

    /// <summary>Спроб читання (для тестів можна зменшити).</summary>
    internal static int Attempts { get; set; } = 3;

    /// <summary>Пауза між спробами, мс (зростає: 1×, 2×…).</summary>
    internal static int DelayMs { get; set; } = 150;

    private static readonly ConcurrentDictionary<string, byte> Unreadable = new(StringComparer.OrdinalIgnoreCase);

    private static string Key(string path) => Path.GetFullPath(path);

    /// <summary>Прочитати текст. Немає файла чи теки — <see cref="Status.Missing"/>; інша помилка після спроб — <see cref="Status.Unreadable"/>.</summary>
    public static Status TryRead(string path, out string text, out Exception? error)
    {
        error = null;
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                text = File.ReadAllText(path, Encoding.UTF8);
                MarkLoaded(path);
                return Status.Ok;
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                text = string.Empty;
                MarkLoaded(path);
                return Status.Missing;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                if (attempt < Attempts)
                {
                    Thread.Sleep(DelayMs * attempt);
                    continue;
                }
                text = string.Empty;
                error = ex;
                Unreadable[Key(path)] = 0;
                return Status.Unreadable;
            }
        }
    }

    /// <summary>Файл прочитано (або його немає, або битий уже відкладено) — запис дозволено.</summary>
    public static void MarkLoaded(string path) => Unreadable.TryRemove(Key(path), out _);

    /// <summary>Читання не вдалося — запис заборонено.</summary>
    public static void MarkUnreadable(string path) => Unreadable[Key(path)] = 0;

    public static bool CanWrite(string path) => !Unreadable.ContainsKey(Key(path));

    /// <summary>Перед записом: файл не прочитано — <see cref="StoreNotLoadedException"/>.</summary>
    public static void EnsureWritable(string path)
    {
        if (!CanWrite(path)) throw new StoreNotLoadedException(path);
    }

    /// <summary>
    /// Битий файл відкласти в <paramref name="brokenPath"/>. Не вдалося ні перемістити, ні скопіювати —
    /// запис заборонено, щоб не втратити єдину копію.
    /// </summary>
    public static void SetAsideBroken(string path, string brokenPath)
    {
        try
        {
            File.Move(path, brokenPath, overwrite: true);
            MarkLoaded(path);
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("не вдалося перейменувати битий " + Path.GetFileName(path), ex);
        }
        try
        {
            File.Copy(path, brokenPath, overwrite: true);
            MarkLoaded(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("не вдалося зберегти копію битого " + Path.GetFileName(path) + ", запис заборонено", ex);
            MarkUnreadable(path);
        }
    }
}
