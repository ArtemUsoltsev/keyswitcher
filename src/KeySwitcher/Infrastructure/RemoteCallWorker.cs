using KeySwitcher.Native;

namespace KeySwitcher.Infrastructure;

/// <summary>
/// Виклики до чужих процесів (доступність, MSAA) виконуються тут, в окремому потоці, а не в UI-потоці.
/// Процес, який Windows призупинила (LockApp і ShellExperienceHost після блокування екрана, згорнутий
/// застосунок UWP), не відповідає, а виклик COM не має обмеження часу: в UI-потоці він зупиняв усю програму,
/// доки той процес не розбудять. Завдання, що не вклалось у свій час, вважається втраченим — замість
/// результату йде запасне значення, а виклик COM скасовується (<c>CoCancelCall</c>). Скасувати вдається не
/// все (запит об'єкта в призупиненого вікна триває до 30 с), тому потік, який так і не повернувся,
/// покидається, і наступні завдання бере новий.
/// </summary>
internal sealed class RemoteCallWorker : IDisposable
{
    /// <summary>Скільки ще чекати потік після скасування, перш ніж його покинути.</summary>
    public const int AbandonGraceMs = 300;

    /// <summary>Як часто повторювати скасування, поки потік не повернувся.</summary>
    public const int RecancelMs = 100;

    /// <summary>Більше покинутих потоків одночасно не буває: далі завдання відхиляються.</summary>
    public const int MaxAbandoned = 4;

    /// <summary>Черга коротка: важить лише найновіший запит, найстаріший відкидається.</summary>
    public const int MaxQueue = 8;

    /// <summary>Спільний потік програми.</summary>
    public static RemoteCallWorker Shared { get; } = new();

    private sealed class Job
    {
        public Job(Action run, Action lost, int budgetMs)
        {
            Run = run;
            Lost = lost;
            BudgetMs = budgetMs;
        }

        public Action Run { get; }
        public Action Lost { get; }
        public int BudgetMs { get; }
    }

    private sealed class Runner
    {
        public uint NativeId;
        public Job? Job;
        public long Started;
        public bool LostSent;
        public bool Abandoned;
    }

    private readonly object _gate = new();
    private readonly Queue<Job> _queue = new();
    private readonly List<Runner> _abandoned = new();
    private readonly System.Threading.Timer _monitor;
    private readonly Action<uint> _cancel;
    private Runner? _current;
    private bool _disposed;
    private long _lastTimeoutLog = long.MinValue;

    /// <param name="cancel">Скасувати виклик COM у потоці з таким ідентифікатором (тести підставляють своє).</param>
    public RemoteCallWorker(Action<uint>? cancel = null)
    {
        _cancel = cancel ?? (id => Win32.CoCancelCall(id, 0));
        _monitor = new System.Threading.Timer(_ => Check(), null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>Потоків, які не повернулись і покинуті.</summary>
    public int AbandonedCount
    {
        get { lock (_gate) return _abandoned.Count; }
    }

    /// <summary>
    /// Виконати <paramref name="call"/> у робочому потоці. <paramref name="done"/> викликається рівно один раз:
    /// з результатом або, якщо виклик не вклався в <paramref name="budgetMs"/>, кинув виняток чи був відкинутий,
    /// — з <paramref name="fallback"/>. З <paramref name="context"/> — у ньому (UI-потік), без нього — у потоці,
    /// що завершив завдання. Потік, який викликав Run, ніколи не чекає.
    /// </summary>
    public void Run<T>(Func<T> call, T fallback, int budgetMs, SynchronizationContext? context, Action<T> done)
    {
        int finished = 0;
        void Finish(T value)
        {
            if (Interlocked.Exchange(ref finished, 1) != 0) return;
            if (context is null) done(value);
            else context.Post(_ => done(value), null);
        }

        var job = new Job(
            () =>
            {
                T value;
                try
                {
                    value = call();
                }
                catch (Exception)
                {
                    // Програма не відповіла, виклик скасовано або доступність не підтримується.
                    value = fallback;
                }
                Finish(value);
            },
            () => Finish(fallback),
            Math.Max(1, budgetMs));

        Job? dropped = null;
        uint[] stuck = [];
        bool accepted;
        lock (_gate)
        {
            accepted = !_disposed && (_current is not null || _abandoned.Count < MaxAbandoned);
            if (accepted)
            {
                if (_queue.Count >= MaxQueue) dropped = _queue.Dequeue();
                _queue.Enqueue(job);
                if (_current is null) StartRunner();
                else Monitor.PulseAll(_gate);
            }
            if (_abandoned.Count > 0) stuck = _abandoned.Select(r => r.NativeId).ToArray();
        }
        // Покинутий потік міг застрягти вже в наступному виклику COM (звільнення об'єкта) — нагадати скасування.
        foreach (uint id in stuck) _cancel(id);
        dropped?.Lost();
        if (!accepted) job.Lost();
    }

    private void StartRunner()
    {
        var runner = new Runner();
        _current = runner;
        var thread = new Thread(() => Loop(runner)) { IsBackground = true, Name = "KeySwitcher.RemoteCalls" };
        // MTA: вихідний виклик COM блокує сам потік, без вкладеного циклу повідомлень.
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
    }

    private void Loop(Runner runner)
    {
        uint id = Win32.GetCurrentThreadId();
        // Без цього CoCancelCall не має що скасовувати.
        _ = Win32.CoEnableCallCancellation(0);
        while (true)
        {
            Job job;
            lock (_gate)
            {
                runner.NativeId = id;
                runner.Job = null;
                if (runner.Abandoned)
                {
                    _abandoned.Remove(runner);
                    return;
                }
                while (_queue.Count == 0)
                {
                    if (_disposed) return;
                    Monitor.Wait(_gate);
                }
                job = _queue.Dequeue();
                runner.Job = job;
                runner.Started = Environment.TickCount64;
                runner.LostSent = false;
                _monitor.Change(job.BudgetMs, Timeout.Infinite);
            }
            job.Run();
        }
    }

    /// <summary>Таймер: поточне завдання триває довше, ніж йому дозволено.</summary>
    private void Check()
    {
        Job? lost = null;
        var dropped = new List<Job>();
        uint cancelId;
        bool abandon = false, logTimeout = false;
        lock (_gate)
        {
            if (_disposed || _current is not { Job: { } job } runner) return;
            long elapsed = Environment.TickCount64 - runner.Started;
            if (elapsed < job.BudgetMs)
            {
                // Таймер спрацював за попереднім завданням або трохи раніше.
                _monitor.Change(Math.Max(1, job.BudgetMs - elapsed), Timeout.Infinite);
                return;
            }
            cancelId = runner.NativeId;
            if (!runner.LostSent)
            {
                runner.LostSent = true;
                lost = job;
                long now = Environment.TickCount64;
                if (_lastTimeoutLog == long.MinValue || now - _lastTimeoutLog > 60_000)
                {
                    _lastTimeoutLog = now;
                    logTimeout = true;
                }
            }
            if (elapsed >= job.BudgetMs + AbandonGraceMs)
            {
                abandon = true;
                runner.Abandoned = true;
                _abandoned.Add(runner);
                _current = null;
                if (_queue.Count > 0)
                {
                    if (_abandoned.Count < MaxAbandoned) StartRunner();
                    else
                    {
                        dropped.AddRange(_queue);
                        _queue.Clear();
                    }
                }
            }
            else
            {
                _monitor.Change(Math.Max(1, Math.Min(RecancelMs, job.BudgetMs + AbandonGraceMs - elapsed)), Timeout.Infinite);
            }
        }
        _cancel(cancelId);
        lost?.Lost();
        foreach (var d in dropped) d.Lost();
        if (logTimeout) Log.Info("інша програма не відповіла на запит доступності вчасно: запит скасовано");
        if (abandon) Log.Info("запит доступності не повернувся: робочий потік замінено");
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            Monitor.PulseAll(_gate);
        }
        _monitor.Dispose();
    }
}
