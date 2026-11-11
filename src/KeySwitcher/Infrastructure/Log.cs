using System.Text;

namespace KeySwitcher.Infrastructure;

/// <summary>
/// Журнал подій без вмісту набраного тексту (розділ 10.1).
/// До 1 МБ, далі ротація в log.1.txt.
/// </summary>
internal static class Log
{
    private const long MaxSize = 1024 * 1024;
    private static readonly object Sync = new();
    private static string? _directory;

    public static string Directory
    {
        get
        {
            _directory ??= Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KeySwitcher");
            return _directory;
        }
    }

    public static string FilePath => Path.Combine(Directory, "log.txt");

    /// <summary>Вимикає запис на диск (режим самоперевірки).</summary>
    public static bool Disabled { get; set; }

    public static void Info(string message) => Write("INFO", message);

    public static void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex is null ? message : $"{message}: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");

    private static readonly Queue<string> Pending = new();
    private static Task _writer = Task.CompletedTask;
    private static bool _draining;

    /// <summary>
    /// Рядок ставиться в чергу і пишеться у фоні: диск (антивірус, OneDrive) не повинен
    /// затримувати ні UI-потік, ні клавіатуру.
    /// </summary>
    private static void Write(string level, string message)
    {
        if (Disabled) return;
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {message}{Environment.NewLine}";
        lock (Sync)
        {
            if (Pending.Count > 1000) return; // диск недоступний — не накопичувати пам'ять
            Pending.Enqueue(line);
            if (!_draining)
            {
                _draining = true;
                _writer = Task.Run(Drain);
            }
        }
    }

    /// <summary>Дочекатися запису черги (при виході).</summary>
    public static void Flush(int timeoutMs = 1000)
    {
        Task writer;
        lock (Sync) writer = _writer;
        try { writer.Wait(timeoutMs); } catch { }
    }

    private static void Drain()
    {
        while (true)
        {
            string text;
            lock (Sync)
            {
                if (Pending.Count == 0)
                {
                    _draining = false;
                    return;
                }
                text = string.Concat(Pending);
                Pending.Clear();
            }
            try
            {
                System.IO.Directory.CreateDirectory(Directory);
                var path = FilePath;
                var info = new FileInfo(path);
                if (info.Exists && info.Length > MaxSize)
                {
                    var rotated = Path.Combine(Directory, "log.1.txt");
                    File.Move(path, rotated, overwrite: true);
                }
                File.AppendAllText(path, text, new UTF8Encoding(false));
            }
            catch
            {
                // Журнал ніколи не повинен валити застосунок.
            }
        }
    }
}
