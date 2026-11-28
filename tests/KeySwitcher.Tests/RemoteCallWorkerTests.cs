using System.Collections.Concurrent;
using System.Diagnostics;
using KeySwitcher.Infrastructure;

namespace KeySwitcher.Tests;

/// <summary>
/// Зависання 2026-11-27: запит доступності до процесу, який Windows призупинила, не повертався й зупиняв
/// UI-потік. Тут «призупинений процес» — завдання, що чекає на подію: потік, який поставив завдання, не має
/// чекати ніколи, відповідь має прийти вчасно, а наступні завдання — виконатись.
/// </summary>
public class RemoteCallWorkerTests
{
    private const int Budget = 60;

    private static T Wait<T>(BlockingCollection<T> results, int ms = 5000)
    {
        Assert.True(results.TryTake(out var value, ms), "відповідь не прийшла");
        return value!;
    }

    [Fact]
    public void ResultComesBack()
    {
        using var worker = new RemoteCallWorker(_ => { });
        var results = new BlockingCollection<int>();
        worker.Run(() => 42, -1, 1000, null, results.Add);
        Assert.Equal(42, Wait(results));
    }

    [Fact]
    public void ExceptionGivesFallback()
    {
        using var worker = new RemoteCallWorker(_ => { });
        var results = new BlockingCollection<int>();
        worker.Run<int>(() => throw new InvalidOperationException(), -1, 1000, null, results.Add);
        Assert.Equal(-1, Wait(results));
    }

    [Fact]
    public void StuckCallDoesNotBlockCallerAndGivesFallbackInTime()
    {
        using var stuck = new ManualResetEventSlim();
        var cancelled = new ConcurrentBag<uint>();
        using var worker = new RemoteCallWorker(cancelled.Add);
        var results = new BlockingCollection<string>();
        try
        {
            var sw = Stopwatch.StartNew();
            worker.Run(() => { stuck.Wait(); return "пізно"; }, "запасне", Budget, null, results.Add);
            Assert.True(sw.ElapsedMilliseconds < 50, $"Run чекав {sw.ElapsedMilliseconds} мс");
            Assert.Equal("запасне", Wait(results));
            Assert.True(sw.ElapsedMilliseconds < 2000, $"відповідь через {sw.ElapsedMilliseconds} мс");
            Assert.NotEmpty(cancelled);
        }
        finally
        {
            stuck.Set();
        }
        // Запізніла відповідь завислого завдання вже нікому не потрібна: done викликається рівно один раз.
        Assert.False(results.TryTake(out _, 300));
    }

    [Fact]
    public void NextCallsRunWhileOneIsStuck()
    {
        using var stuck = new ManualResetEventSlim();
        using var worker = new RemoteCallWorker(_ => { });
        var results = new BlockingCollection<int>();
        try
        {
            worker.Run(() => { stuck.Wait(); return 0; }, -1, Budget, null, results.Add);
            Assert.Equal(-1, Wait(results));
            // Потік, що завис, покинуто; наступне завдання бере новий.
            worker.Run(() => 7, -1, 1000, null, results.Add);
            Assert.Equal(7, Wait(results));
            Assert.Equal(1, worker.AbandonedCount);
        }
        finally
        {
            stuck.Set();
        }
        // Завислий виклик повернувся — покинутий потік завершився.
        var sw = Stopwatch.StartNew();
        while (worker.AbandonedCount != 0 && sw.ElapsedMilliseconds < 5000) Thread.Sleep(10);
        Assert.Equal(0, worker.AbandonedCount);
    }

    [Fact]
    public void TooManyStuckThreadsRejectCallsUntilTheyReturn()
    {
        using var stuck = new ManualResetEventSlim();
        using var worker = new RemoteCallWorker(_ => { });
        var results = new BlockingCollection<int>();
        try
        {
            for (int i = 0; i < RemoteCallWorker.MaxAbandoned; i++)
            {
                worker.Run(() => { stuck.Wait(); return 0; }, -1, Budget, null, results.Add);
                Assert.Equal(-1, Wait(results));
                var sw = Stopwatch.StartNew();
                while (worker.AbandonedCount != i + 1 && sw.ElapsedMilliseconds < 5000) Thread.Sleep(10);
                Assert.Equal(i + 1, worker.AbandonedCount);
            }
            // Потоків більше не створюється: відповідь одразу запасна, у потоці виклику.
            int answer = 0;
            worker.Run(() => 7, -1, 1000, null, v => answer = v);
            Assert.Equal(-1, answer);
        }
        finally
        {
            stuck.Set();
        }
        var wait = Stopwatch.StartNew();
        while (worker.AbandonedCount != 0 && wait.ElapsedMilliseconds < 5000) Thread.Sleep(10);
        worker.Run(() => 7, -1, 1000, null, results.Add);
        Assert.Equal(7, Wait(results));
    }

    [Fact]
    public void OldestQueuedCallIsDroppedWithFallback()
    {
        using var gate = new ManualResetEventSlim();
        using var worker = new RemoteCallWorker(_ => { });
        var results = new BlockingCollection<int>();
        // Перше завдання тримає потік; далі в чергу стає більше, ніж вона вміщує.
        using var started = new ManualResetEventSlim();
        worker.Run(() => { started.Set(); gate.Wait(); return 100; }, -1, 5000, null, results.Add);
        Assert.True(started.Wait(5000));
        for (int i = 0; i <= RemoteCallWorker.MaxQueue; i++)
        {
            int n = i;
            worker.Run(() => n, -1, 5000, null, results.Add);
        }
        // Найстаріше з черги (0) відкинуто одразу.
        Assert.Equal(-1, Wait(results));
        gate.Set();
        var rest = new List<int>();
        for (int i = 0; i <= RemoteCallWorker.MaxQueue; i++) rest.Add(Wait(results));
        Assert.Equal(new[] { 100 }.Concat(Enumerable.Range(1, RemoteCallWorker.MaxQueue)), rest);
    }

    [Fact]
    public void AnswerIsPostedToTheGivenContext()
    {
        using var worker = new RemoteCallWorker(_ => { });
        var context = new RecordingContext();
        worker.Run(() => 5, -1, 1000, context, _ => { });
        Assert.True(context.Posted.Wait(5000));
    }

    private sealed class RecordingContext : SynchronizationContext
    {
        public ManualResetEventSlim Posted { get; } = new();

        public override void Post(SendOrPostCallback d, object? state)
        {
            d(state);
            Posted.Set();
        }
    }
}
