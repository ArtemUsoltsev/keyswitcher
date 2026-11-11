using KeySwitcher.Infrastructure;
using KeySwitcher.Native;
using KeySwitcher.SelfTest;
using static KeySwitcher.Infrastructure.Loc;

namespace KeySwitcher;

internal static class Program
{
    public const string MutexName = @"Local\KeySwitcher.SingleInstance";

    /// <summary>Аргумент, з яким інсталятор запускає нову версію після оновлення (installer/Package.wxs).</summary>
    public const string AfterUpdateArg = "--after-update";

    /// <summary>Аргумент, з яким програма запускає себе знову після фатальної помилки.</summary>
    public const string AfterCrashArg = "--after-crash";

    /// <summary>Коли процес стартував (для рішення про перезапуск після збою і для звіту підтримки).</summary>
    public static readonly long StartTick = Environment.TickCount64;

    /// <summary>Скільки програма має пропрацювати, щоб після фатальної помилки запустити себе знову.</summary>
    public const long RestartMinUptimeMs = 60_000;

    /// <summary>Те саме для екземпляра, який сам запущений після збою: довше, щоб не перезапускатись по колу.</summary>
    public const long RestartMinUptimeAfterCrashMs = 10 * 60_000;

    /// <summary>
    /// Чи перезапускатись після фатальної помилки. Збій одразу після старту повторився б знову, тому
    /// перезапуск — лише коли програма встигла попрацювати.
    /// </summary>
    public static bool ShouldRestartAfterCrash(long uptimeMs, bool startedAfterCrash) =>
        uptimeMs >= (startedAfterCrash ? RestartMinUptimeAfterCrashMs : RestartMinUptimeMs);

    [STAThread]
    private static int Main(string[] args)
    {
        bool selfTest = args.Any(a => string.Equals(a, "--selftest", StringComparison.OrdinalIgnoreCase));

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        using var mutex = new Mutex(true, MutexName, out bool createdNew);

        // Г7: мова інтерфейсу — до створення будь-яких вікон і меню.
        try
        {
            var settings = new Settings.SettingsStore().Load();
            Settings.Policy.Load().Enforce(settings);
            Loc.Init(settings.UiLanguage);
        }
        catch (Exception ex)
        {
            Log.Error("мова інтерфейсу", ex);
        }

        if (selfTest)
        {
            Win32.AttachConsole(Win32.ATTACH_PARENT_PROCESS);
            if (!createdNew)
            {
                string msg = L("KeySwitcher уже запущено: закрийте його перед самоперевіркою.");
                SelfTestRunner.WriteReport(new[] { msg });
                return 2;
            }
            return SelfTestRunner.Run();
        }

        // S-04: нову версію запустив інсталятор (KS_RELAUNCH) — стара могла ще не встигнути вийти.
        bool afterUpdate = args.Any(a => string.Equals(a, AfterUpdateArg, StringComparison.OrdinalIgnoreCase));
        // Перезапуск після збою: попередній екземпляр ще завершується — так само дочекатися м'ютекса.
        bool afterCrash = args.Any(a => string.Equals(a, AfterCrashArg, StringComparison.OrdinalIgnoreCase));
        if (!createdNew && (afterUpdate || afterCrash))
        {
            try
            {
                createdNew = mutex.WaitOne(TimeSpan.FromSeconds(15));
            }
            catch (AbandonedMutexException)
            {
                createdNew = true;
            }
            if (!createdNew)
            {
                Log.Info(afterCrash
                    ? "після збою: попередній екземпляр ще працює, цей не запускається" // журнал
                    : "після оновлення: інший екземпляр ще працює, цей не запускається"); // журнал
                return 0;
            }
        }

        if (!createdNew)
        {
            MessageBox.Show(L("KeySwitcher уже запущено — шукайте іконку в треї."), "KeySwitcher",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }

        TrayApplication? app = null;
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        // Помилка в обробнику вікна: хуки працюють в окремому потоці й не постраждали — працюємо далі.
        Application.ThreadException += (_, e) => UiError(e.Exception);
        // Фатальна помилка: процес однаково завершиться — прибрати хуки й іконку, щоб не лишати «мертвий» трей.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Fatal(e.ExceptionObject as Exception ?? new Exception(L("Невідома помилка")), app, afterCrash);

        Log.Info(afterCrash ? "старт після збою" : "старт");
        app = new TrayApplication(afterUpdate, afterCrash);
        Application.Run(app);
        Log.Info("зупинка");
        // Налаштування й лічильник пишуться у фоні (S-06): дочекатися запису перед виходом.
        AtomicFile.Flush();
        Log.Flush();
        GC.KeepAlive(mutex);
        return 0;
    }

    private static void UiError(Exception ex)
    {
        Log.Error("помилка в інтерфейсі", ex);
        try
        {
            MessageBox.Show(L("KeySwitcher: сталася помилка у вікні програми. Перемикання розкладки продовжує працювати.\n{0}",
                            ex.Message), "KeySwitcher", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch { }
    }

    private static int _fatalSeen;

    private static void Fatal(Exception ex, TrayApplication? app, bool startedAfterCrash)
    {
        if (Interlocked.Exchange(ref _fatalSeen, 1) != 0) return;
        Log.Error("необроблений виняток, завершення", ex);
        try { app?.ShutdownForCrash(); } catch { }
        AtomicFile.Flush(1000);
        if (ShouldRestartAfterCrash(Environment.TickCount64 - StartTick, startedAfterCrash) && TryRestart())
        {
            Log.Info("перезапуск після збою");
            Log.Flush();
            // Вийти одразу: м'ютекс звільняється, новий екземпляр (чекає до 15 с) стартує.
            Environment.Exit(1);
        }
        Log.Flush();
        try
        {
            MessageBox.Show(L("KeySwitcher зупинено через помилку. Запустіть програму знову.\n{0}", ex.Message),
                "KeySwitcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch { }
    }

    /// <summary>Запустити власний exe з <see cref="AfterCrashArg"/>. false — не вдалося (тоді показується повідомлення).</summary>
    private static bool TryRestart()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return false;
            var psi = new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false };
            psi.ArgumentList.Add(AfterCrashArg);
            using var process = System.Diagnostics.Process.Start(psi);
            return process is not null;
        }
        catch (Exception restartError)
        {
            Log.Error("перезапуск після збою", restartError);
            return false;
        }
    }
}
