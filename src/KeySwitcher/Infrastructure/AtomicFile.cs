using System.Text;

namespace KeySwitcher.Infrastructure;

/// <summary>
/// Атомарний запис файлів (через .tmp і заміну). <see cref="WriteInBackground"/> пише у фоновому потоці:
/// UI-потік виконує заміни слів (S-06) і не має чекати на диск чи мережевий профіль. Для одного файла
/// з черги пишеться лише найновіший вміст; синхронний <see cref="Write"/> скасовує старіший запис із черги,
/// тож новіше не затирається старішим.
/// </summary>
internal static class AtomicFile
{
    private static readonly object WriteLock = new();
    private static readonly object Gate = new();
    private static readonly Dictionary<string, (string Content, Action<Exception>? OnError)> Pending =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly ManualResetEventSlim Idle = new(true);
    private static bool _draining;

    /// <summary>Записати зараз (у потоці виклику). Помилки — винятком.</summary>
    public static void Write(string path, string content)
    {
        path = Path.GetFullPath(path);
        lock (WriteLock)
        {
            lock (Gate) Pending.Remove(path);
            WriteNow(path, content);
        }
    }

    /// <summary>Поставити запис у чергу. Помилку отримує <paramref name="onError"/> (у фоновому потоці).</summary>
    public static void WriteInBackground(string path, string content, Action<Exception>? onError = null)
    {
        path = Path.GetFullPath(path);
        lock (Gate)
        {
            Pending[path] = (content, onError);
            Idle.Reset();
            if (_draining) return;
            _draining = true;
        }
        ThreadPool.UnsafeQueueUserWorkItem(_ => Drain(), null);
    }

    /// <summary>Дочекатися, поки черга спорожніє (під час виходу). false — не встигли.</summary>
    public static bool Flush(int timeoutMs = 3000) => Idle.Wait(timeoutMs);

    private static void Drain()
    {
        while (true)
        {
            lock (WriteLock)
            {
                string path;
                (string Content, Action<Exception>? OnError) item;
                lock (Gate)
                {
                    if (Pending.Count == 0)
                    {
                        _draining = false;
                        Idle.Set();
                        return;
                    }
                    var first = Pending.First();
                    path = first.Key;
                    item = first.Value;
                    Pending.Remove(path);
                }
                try
                {
                    WriteNow(path, item.Content);
                }
                catch (Exception ex)
                {
                    try { item.OnError?.Invoke(ex); } catch { }
                }
            }
        }
    }

    private static void WriteNow(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, content, new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
    }
}
