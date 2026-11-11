using KeySwitcher.Settings;

namespace KeySwitcher.Tests;

public class SettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "KeySwitcherTests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Fact]
    public void MissingFileGivesDefaults()
    {
        var s = new SettingsStore(_dir).Load();
        Assert.True(s.AutoSwitch);
        Assert.False(s.RussianEnabled);
        Assert.Equal("uk", s.PrimaryCyrillic);
        Assert.Equal(2, s.MinWordLength);
        Assert.Equal("Pause", s.HotkeyConvertWord);
        Assert.Equal("Shift+Pause", s.HotkeyConvertSelection);
        Assert.Equal("Ctrl+Pause", s.HotkeyToggleAuto);
        Assert.True(s.DoubleShiftConvert);
        Assert.Empty(s.ExcludedWords);
        Assert.Empty(s.ExcludedProcesses);
        Assert.False(s.StartWithWindows);
    }

    [Fact]
    public void SaveAndLoadRoundTrip()
    {
        var store = new SettingsStore(_dir);
        var s = new AppSettings { AutoSwitch = false, MinWordLength = 3 };
        s.ExcludedWords.Add("ghbdsn");
        s.ExcludedProcesses.Add("devenv.exe");
        store.Save(s);
        var loaded = store.Load();
        Assert.False(loaded.AutoSwitch);
        Assert.Equal(3, loaded.MinWordLength);
        Assert.Equal(new[] { "ghbdsn" }, loaded.ExcludedWords);
        Assert.Equal(new[] { "devenv.exe" }, loaded.ExcludedProcesses);
        Assert.False(File.Exists(store.FilePath + ".tmp"));
    }

    [Fact]
    public void BrokenFileIsRenamedAndDefaultsUsed()
    {
        var store = new SettingsStore(_dir);
        Directory.CreateDirectory(_dir);
        File.WriteAllText(store.FilePath, "{ not json");
        var s = store.Load();
        Assert.True(s.AutoSwitch);
        Assert.True(File.Exists(store.BrokenPath));
        Assert.False(File.Exists(store.FilePath));
        // Битий файл відкладено — нові налаштування записувати можна.
        Assert.False(store.LoadFailed);
        store.Save(new AppSettings { MinWordLength = 4 });
        Assert.Equal(4, store.Load().MinWordLength);
    }

    // ---- S-03: файл недоступний під час запуску — не затирати його типовими ----

    private static FileStream LockExclusively(string path) =>
        new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

    [Fact]
    public void UnreadableSettingsAreNeverOverwritten()
    {
        var store = new SettingsStore(_dir);
        store.Save(new AppSettings { AutoSwitch = false, MinWordLength = 5 });
        var original = File.ReadAllText(store.FilePath);

        AppSettings loaded;
        using (LockExclusively(store.FilePath))
            loaded = store.Load();
        Assert.True(loaded.AutoSwitch);             // типові значення
        Assert.True(store.LoadFailed);

        // Те, що робить TrayApplication на старті: типові виключення «змінили» налаштування — але запис заборонено.
        Assert.True(loaded.ApplyDefaultExclusions());
        Assert.Throws<StoreNotLoadedException>(() => store.Save(loaded));
        Assert.Throws<StoreNotLoadedException>(() => store.SaveInBackground(loaded));
        // Інший екземпляр сховища (хост створює свій) теж не пише.
        var other = new SettingsStore(_dir);
        Assert.IsAssignableFrom<IOException>(Assert.Throws<StoreNotLoadedException>(() => other.Save(loaded)));
        AtomicFileFlush();
        Assert.Equal(original, File.ReadAllText(store.FilePath));

        // Файл знову читається — запис дозволено.
        var again = store.Load();
        Assert.False(store.LoadFailed);
        Assert.Equal(5, again.MinWordLength);
        store.Save(again);
    }

    [Fact]
    public async Task BriefLockIsRetried()
    {
        var store = new SettingsStore(_dir);
        store.Save(new AppSettings { MinWordLength = 3 });
        var handle = LockExclusively(store.FilePath);
        var release = Task.Run(async () =>
        {
            await Task.Delay(60);
            handle.Dispose();
        });
        var loaded = store.Load();
        await release;
        Assert.Equal(3, loaded.MinWordLength);
        Assert.False(store.LoadFailed);
    }

    [Fact]
    public void MissingFileMayBeWritten()
    {
        var store = new SettingsStore(_dir);
        store.Load();
        Assert.False(store.LoadFailed);
        store.Save(new AppSettings());
        Assert.True(File.Exists(store.FilePath));
    }

    [Fact]
    public void UnreadableSnippetsAreNeverOverwritten()
    {
        var store = new SnippetStore(_dir);
        var s = new SnippetSettings();
        s.Items.Add(new SnippetEntry { Abbreviation = "адр", Text = "вул. Хрещатик, 1" });
        store.Save(s);
        var original = File.ReadAllText(store.FilePath);

        SnippetSettings loaded;
        using (LockExclusively(store.FilePath))
            loaded = store.Load();
        Assert.Empty(loaded.Items);
        Assert.True(store.LoadFailed);
        // StoreNotLoadedException — це IOException: вікно налаштувань ловить його й не падає.
        Assert.IsAssignableFrom<IOException>(Assert.Throws<StoreNotLoadedException>(() => new SnippetStore(_dir).SaveAndNotify(loaded)));
        Assert.Equal(original, File.ReadAllText(store.FilePath));

        Assert.Single(store.Load().Items);
        Assert.False(store.LoadFailed);
    }

    [Fact]
    public void UnreadableStatsAreNotOverwrittenWithZero()
    {
        var store = new StatsStore(_dir);
        store.Save(new Stats { CorrectedWords = 99 });
        Stats loaded;
        using (LockExclusively(store.FilePath))
            loaded = store.Load();
        Assert.Equal(0, loaded.CorrectedWords);
        loaded.CorrectedWords = 1;
        store.Save(loaded);
        store.SaveInBackground(loaded);
        AtomicFileFlush();
        Assert.Equal(99, store.Load().CorrectedWords);
    }

    // ---- S-06: запис у фоні ----

    private static void AtomicFileFlush() => Assert.True(Infrastructure.AtomicFile.Flush(5000));

    [Fact]
    public void BackgroundSaveWritesLatestAndSyncSaveWins()
    {
        var store = new SettingsStore(_dir);
        for (int i = 2; i <= 5; i++) store.SaveInBackground(new AppSettings { MinWordLength = i });
        AtomicFileFlush();
        Assert.Equal(5, store.Load().MinWordLength);
        Assert.False(File.Exists(store.FilePath + ".tmp"));

        // Старіший запис із черги не затирає новіший синхронний.
        store.SaveInBackground(new AppSettings { MinWordLength = 2 });
        store.Save(new AppSettings { MinWordLength = 4 });
        AtomicFileFlush();
        Assert.Equal(4, store.Load().MinWordLength);
    }

    [Fact]
    public void BackgroundSaveErrorIsReported()
    {
        Directory.CreateDirectory(_dir);
        var blocker = Path.Combine(_dir, "file-not-dir");
        File.WriteAllText(blocker, "x");
        var store = new SettingsStore(Path.Combine(blocker, "sub")); // тека не створиться
        Exception? error = null;
        store.SaveInBackground(new AppSettings(), ex => error = ex);
        AtomicFileFlush();
        Assert.NotNull(error);
    }
}
