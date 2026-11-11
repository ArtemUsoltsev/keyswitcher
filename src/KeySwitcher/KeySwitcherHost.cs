using System.Runtime.InteropServices;
using System.Text;
using KeySwitcher.Core;
using KeySwitcher.Infrastructure;
using KeySwitcher.Input;
using KeySwitcher.Layouts;
using KeySwitcher.Native;
using KeySwitcher.Settings;
using Microsoft.Win32;

namespace KeySwitcher;

/// <summary>
/// Зв'язує хуки, ядро і виконання команд (SendInput, перемикання розкладки, буфер обміну).
/// Хуки й ядро працюють в окремому потоці (<see cref="HookThread"/>); усе, що торкається ядра з UI-потоку,
/// бере замок <see cref="_sync"/>. Команди виконуються в UI-потоці через Post.
/// </summary>
internal sealed partial class KeySwitcherHost : IEngineContext, IDisposable
{
    /// <summary>Скільки тримати клавіші, натиснуті під час заміни слова, перш ніж віддати їх без затримки.</summary>
    private const int MaxHoldMs = 1000;

    private readonly object _sync = new();
    private readonly SynchronizationContext _ui;
    private readonly HookThread _hooks;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly Win32.WinEventProc _focusProc;
    private nint _focusHook;
    private readonly Win32.WinEventProc _foregroundProc;
    private nint _foregroundHook;
    private bool _selectionBusy;
    private int _ticks;
    private long _lastReinstall;

    // Пароль у фокусі (за MSAA/UIA): обчислюється в UI-потоці на подію фокусу, читається з потоку хуків.
    private volatile bool _focusIsPassword;
    private nint _focusForeground;
    // H-02: номер останньої події фокусу — старіша подія не перезаписує результат новішої.
    private int _focusSeq;
    // H-10: процес попереднього активного вікна (мова для програми — лише при зміні програми).
    private uint _lastForegroundPid;

    // Клавіші, натиснуті, поки заміна слова чекає виконання (A-19): затримуються й повторюються після неї.
    // H-03/H-04: лічильник замін, згенерованих у потоці хуків і ще не виконаних; поки він не нуль, затримуються
    // всі клавіші, і повторені теж. Застарілі заміни (довше MaxHoldMs, інше вікно, клік) UI-потік пропускає.
    private int _pendingReplaces;
    private long _replacePendingSince;
    private long _replaceGen;
    private long _staleGen;
    private readonly List<(int Vk, bool Extended, bool Down)> _held = new();

    /// <summary>Звідки взялась заміна: номер, вікно й час (H-04).</summary>
    private sealed record ReplaceTicket(long Gen, nint Window, long At);

    // H-09: мова, на яку щойно перемкнули вікно; поки програма не обробила запит, ядро бачить її.
    private int _expectedLang; // (int)Lang + 1; 0 — немає
    private long _expectedUntil;

    // H-06: одна операція з буфером обміну за раз.
    private readonly SemaphoreSlim _clipboardGate = new(1, 1);

    /// <summary>Найбільший текст для перетворення виділеного чи буфера (H-05).</summary>
    public const int MaxSelectionLength = 200_000;

    /// <summary>Скільки разів слово треба вручну перетворити, щоб воно потрапило в особистий словник.</summary>
    public const int LearnThreshold = 2;

    // Кандидати в особистий словник живуть лише в пам'яті: на диск потрапляє тільки вже вивчене слово.
    private readonly Dictionary<string, int> _learnCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _glossary;
    private readonly StatsStore _statsStore = new();
    private bool _statsDirty;

    public KeySwitcherHost(AppSettings settings, IEnumerable<string>? glossaryLocations = null, Policy? policy = null)
    {
        _ui = SynchronizationContext.Current
              ?? throw new InvalidOperationException(Loc.L("Хост треба створювати в UI-потоці з циклом повідомлень."));
        Policy = policy ?? Policy.Empty;
        Settings = settings;
        _glossary = Glossary.Load(glossaryLocations);
        Stats = _statsStore.Load();
        Layouts = new LayoutService();
        var tables = Layouts.BuildTables().ToList();
        Converter = new Converter(tables);
        Options = new EngineOptions();
        ApplySettings(settings);
        Detector = new Detector(Converter, Options);
        Engine = new SwitchEngine(Converter, Detector, Options, this, SwitchEngine.LetterKeysFromTables(tables));
        Engine.Modifiers.SetCaps((Win32.GetKeyState(VirtualKeys.Capital) & 1) != 0);
        Engine.Decided = OnDecided;
        LoadSnippets();

        _hooks =new HookThread(OnKey, OnMouseClick, OnMouseWheel);
        _focusProc = OnFocusEvent;
        _foregroundProc = OnForegroundEvent;

        _timer = new System.Windows.Forms.Timer { Interval = 1000 };
        _timer.Tick += (_, _) => OnTimer();
    }

    public AppSettings Settings { get; private set; }

    /// <summary>Налаштування від адміністратора (policy.json).</summary>
    public Policy Policy { get; }
    public LayoutService Layouts { get; }
    public Converter Converter { get; }
    public EngineOptions Options { get; }
    public Detector Detector { get; }
    public SwitchEngine Engine { get; }

    /// <summary>Не зберігати налаштування на диск (самоперевірка).</summary>
    public bool InMemoryOnly { get; init; }

    public event Action? AutoSwitchToggled;
    public event Action? SettingsChanged;
    public event Action? PauseChanged;

    /// <summary>Режим підказки: показати плашку з текстом (null — сховати). UI-потік.</summary>
    public event Action<string?>? SuggestionChanged;

    /// <summary>Слово виправлено автоматично (для звуку й підсвічування значка). UI-потік.</summary>
    public event Action? AutoCorrected;

    /// <summary>Плашку підказки не вдалося показати (курсор не знайдено): Tab не поглинати.</summary>
    public void CancelSuggestion()
    {
        lock (_sync) Engine.CancelSuggestion();
    }

    /// <summary>Лічильник виправлених слів (без тексту).</summary>
    public Stats Stats { get; }

    /// <summary>Кількість слів корпоративного глосарію.</summary>
    public int GlossaryCount => _glossary.Count;

    /// <summary>Слова корпоративного глосарію (для експорту налаштувань).</summary>
    public IReadOnlySet<string> GlossaryWords => _glossary;

    /// <summary>До якого часу програму призупинено; DateTime.MaxValue — до перезапуску; null — працює.</summary>
    public DateTime? PausedUntil { get; private set; }

    /// <summary>Словники завантажено (до цього автоматика вимкнена).</summary>
    public Task ModelsLoaded { get; private set; } = Task.CompletedTask;

    public void Start()
    {
        _hooks.Start();
        _focusHook = Win32.SetWinEventHook(Win32.EVENT_OBJECT_FOCUS, Win32.EVENT_OBJECT_FOCUS, 0, _focusProc, 0, 0,
            Win32.WINEVENT_OUTOFCONTEXT | Win32.WINEVENT_SKIPOWNPROCESS);
        _foregroundHook = Win32.SetWinEventHook(Win32.EVENT_SYSTEM_FOREGROUND, Win32.EVENT_SYSTEM_FOREGROUND, 0, _foregroundProc,
            0, 0, Win32.WINEVENT_OUTOFCONTEXT | Win32.WINEVENT_SKIPOWNPROCESS);
        if (_focusHook == 0) Log.Info("подію фокусу не підключено: поля паролів у браузерах не розпізнаються");
        if (_foregroundHook == 0) Log.Info("подію зміни вікна не підключено: мова для програми не діє");
        SystemEvents.SessionSwitch += OnSessionSwitch;
        _timer.Start();
        ModelsLoaded = Task.Run(LoadModels);
        Log.Info($"хуки встановлено; розкладки: {string.Join(", ", Layouts.Layouts.Keys.Select(l => l.Code()))}");
    }

    private readonly object _modelsSync = new();

    /// <summary>
    /// Російська модель потрібна, якщо російську ввімкнено або є російська розкладка (тоді слово, набране в ній,
    /// виправляється на англійське чи українське). Без обох — не завантажується (~8 МБ).
    /// </summary>
    private bool NeedsRussian => Settings.RussianEnabled || Layouts.Has(Lang.Ru);

    private void LoadModels()
    {
        lock (_modelsSync)
        {
            var current = Detector.Models;
            var models = current is null ? new Dictionary<Lang, LanguageModel>() : new Dictionary<Lang, LanguageModel>(current);
            bool added = false;
            foreach (var lang in new[] { Lang.En, Lang.Uk, Lang.Ru })
            {
                if (models.ContainsKey(lang) || (lang == Lang.Ru && !NeedsRussian)) continue;
                using var stream = typeof(KeySwitcherHost).Assembly
                    .GetManifestResourceStream($"KeySwitcher.dict.{lang.Code()}.txt");
                if (stream is null) continue;
                var model = LanguageModel.FromStream(lang, stream);
                // Ж7: словоформи орфографічного словника (фільтр Блума, ~1 % хибних «так»).
                try
                {
                    using var forms = typeof(KeySwitcherHost).Assembly.GetManifestResourceStream($"KeySwitcher.forms.{lang.Code()}.bloom");
                    if (forms is not null) model.Forms = FormFilter.FromStream(forms);
                }
                catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
                {
                    Log.Error($"словоформи {lang.Code()} не завантажено: {ex.Message}"); // журнал
                }
                models[lang] = model;
                added = true;
            }
            if (!added && current is not null) return;
            Detector.SetModels(models);
            // Тимчасові масиви завантаження — геть, і купу ущільнити: інакше процес тримає їх місце.
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            Log.Info($"словники завантажено: {string.Join(", ", models.Select(m => $"{m.Key.Code()} {m.Value.Count}"))}");
        }
    }

    /// <summary>Довантажити російську модель, якщо її стало потрібно (налаштування чи нова розкладка).</summary>
    private void EnsureRussianModel()
    {
        // Конструктор викликає ApplySettings ще до створення детектора: тоді моделей немає, вантажить Start.
        if (Detector?.Models is not { } models || models.ContainsKey(Lang.Ru) || !NeedsRussian) return;
        ModelsLoaded = ModelsLoaded.ContinueWith(_ => LoadModels(), TaskScheduler.Default);
    }

    public void Stop()
    {
        _timer.Stop();
        SaveStats();
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        if (_focusHook != 0)
        {
            Win32.UnhookWinEvent(_focusHook);
            _focusHook = 0;
        }
        if (_foregroundHook != 0)
        {
            Win32.UnhookWinEvent(_foregroundHook);
            _foregroundHook = 0;
        }
        _hooks.Stop();
    }

    public void Dispose()
    {
        Stop();
        _timer.Dispose();
    }

    public bool RussianInstalled => Layouts.Has(Lang.Ru);

    public void ApplySettings(AppSettings settings)
    {
        Policy.Enforce(settings);
        lock (_sync)
        {
            Settings = settings;
            Options.AutoSwitch = settings.AutoSwitch;
            Options.RussianEnabled = settings.RussianEnabled && Layouts.Has(Lang.Ru);
            Options.PrimaryCyrillic = LangExtensions.FromCode(settings.PrimaryCyrillic) ?? Lang.Uk;
            Options.MinWordLength = settings.MinWordLength;
            Options.HotkeyConvertWord = Hotkey.Parse(settings.HotkeyConvertWord);
            Options.HotkeyConvertSelection = Hotkey.Parse(settings.HotkeyConvertSelection);
            Options.HotkeyToggleAuto = Hotkey.Parse(settings.HotkeyToggleAuto);
            Options.HotkeyTransliterate = Hotkey.Parse(settings.HotkeyTransliterate);
            Options.HotkeyChangeCase = Hotkey.Parse(settings.HotkeyChangeCase);
            Options.HotkeyConvertPhrase = Hotkey.Parse(settings.HotkeyConvertPhrase);
            Options.FixBeforeEnter = settings.FixBeforeEnter;
            Options.FixSingleWordBeforeEnter = settings.FixSingleWordBeforeEnter;
            Options.BackspaceUndo = settings.BackspaceUndo;
            Options.FixPrecedingWords = settings.FixPrecedingWords;
            Options.DoubleShiftConvert = settings.DoubleShiftConvert;
            Options.FixCapsLock = settings.FixCapsLock;
            Options.CtrlSwitchesLayout = settings.CtrlSwitchesLayout;
            Options.FixTwoCapitals = settings.FixTwoCapitals;
            Options.SuggestOnly = settings.SuggestMode;
            Options.CapsLockSwitchesLayout = settings.CapsLockSwitchesLayout;
            Options.HotkeyConvertClipboard = Hotkey.Parse(settings.HotkeyConvertClipboard);
            Engine?.CancelSuggestion();
            Options.ExcludedWords = new HashSet<string>(
                settings.ExcludedWords.Select(TextNormalizer.NormalizeExclusion).Where(w => w.Length > 0),
                StringComparer.OrdinalIgnoreCase);
            Options.KnownWords = BuildKnownWords(settings);
            Engine?.ResetWord();
        }
        EnsureRussianModel();
    }

    private HashSet<string> BuildKnownWords(AppSettings settings)
    {
        var known = new HashSet<string>(_glossary, StringComparer.OrdinalIgnoreCase);
        foreach (var w in settings.LearnedWords)
        {
            var n = TextNormalizer.NormalizeExclusion(w);
            if (n.Length > 0) known.Add(n);
        }
        return known;
    }

    public void ResetWord()
    {
        lock (_sync) Engine.ResetWord();
    }

    // ---- Пауза ----

    /// <summary>Призупинити на час (null — до перезапуску програми).</summary>
    public void Pause(TimeSpan? duration)
    {
        PausedUntil = duration is { } d ? DateTime.Now + d : DateTime.MaxValue;
        lock (_sync)
        {
            UpdatePausedLocked();
            Engine.ResetWord();
        }
        Log.Info(duration is { } t ? $"призупинено на {t.TotalMinutes:0} хв" : "призупинено до перезапуску");
        PauseChanged?.Invoke();
    }

    public void Resume()
    {
        if (PausedUntil is null) return;
        PausedUntil = null;
        lock (_sync) UpdatePausedLocked();
        Log.Info("роботу відновлено");
        PauseChanged?.Invoke();
    }

    /// <summary>Програма на весь екран (гра, показ слайдів) — автовиправлення вимкнене саме.</summary>
    public bool FullscreenPause { get; private set; }

    /// <summary>
    /// Стани SHQueryUserNotificationState, у яких користувача не можна турбувати: QUNS_BUSY (2, програма
    /// на весь екран), QUNS_RUNNING_D3D_FULL_SCREEN (3), QUNS_PRESENTATION_MODE (4).
    /// </summary>
    public static bool IsFullscreenState(int state) => state is 2 or 3 or 4;

    /// <summary>
    /// Гра на весь екран (Direct3D) і режим презентації зупиняють програму повністю, разом із гарячими
    /// клавішами. Звичайне вікно на весь екран (стан 2: це й F11 у браузері) вимикає лише автоматику.
    /// </summary>
    public static bool IsFullPauseState(int state) => state is 3 or 4;

    private volatile bool _fullscreenHard;

    private void UpdatePausedLocked()
    {
        Options.Paused = PausedUntil is not null || _fullscreenHard;
    }

    private void PollFullscreen()
    {
        int state = 0;
        bool known = Settings.PauseInFullscreen && Win32.SHQueryUserNotificationState(out state) == 0;
        bool full = known && IsFullscreenState(state);
        bool hard = known && IsFullPauseState(state);
        if (full == FullscreenPause && hard == _fullscreenHard) return;
        FullscreenPause = full;
        _fullscreenHard = hard;
        lock (_sync)
        {
            UpdatePausedLocked();
            Engine.ResetWord();
        }
        Log.Info(full ? "повний екран: автовиправлення вимкнено" : "повний екран закрито: автовиправлення працює");
        PauseChanged?.Invoke();
    }

    /// <summary>Додати програму у виключення або прибрати її (пункт меню трею).</summary>
    public void SetProcessExcluded(string processName, bool excluded)
    {
        if (Policy.IsLocked(nameof(AppSettings.ExcludedProcesses))) return;
        var name = processName.Trim();
        if (name.Length == 0) return;
        if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name += ".exe";
        // Список читає потік хуків: не змінюємо його на місці, а підставляємо новий.
        var list = Settings.ExcludedProcesses.Where(p => !SameProcess(p, name)).ToList();
        if (excluded) list.Add(name);
        Settings.ExcludedProcesses = list;
        lock (_sync) Engine.ResetWord();
        SaveSettings();
        Log.Info(excluded ? "програму додано у виключення" : "програму прибрано з виключень");
    }

    public bool IsProcessExcluded(string processName) =>
        Settings.ExcludedProcesses.Any(p => SameProcess(p, processName));

    // ---- IEngineContext (викликається з потоку хуків під замком) ----

    public long NowMs => Environment.TickCount64;

    public nint ForegroundWindow => Win32.GetForegroundWindow();

    public Lang? CurrentLanguage
    {
        get
        {
            var actual = LayoutService.CurrentLanguage();
            if (Volatile.Read(ref _expectedLang) is int code and > 0)
            {
                var expected = (Lang)(code - 1);
                if (actual == expected || Environment.TickCount64 > Interlocked.Read(ref _expectedUntil))
                    Volatile.Write(ref _expectedLang, 0);
                else return expected;
            }
            return actual;
        }
    }

    /// <summary>Вікно щойно попросили перемкнути на lang: до підтвердження (не довше 300 мс) мова — вона.</summary>
    private void ExpectLanguage(Lang lang)
    {
        Interlocked.Exchange(ref _expectedUntil, Environment.TickCount64 + 300);
        Volatile.Write(ref _expectedLang, (int)lang + 1);
    }

    public bool? IsKeyDown(int vk) => (Win32.GetAsyncKeyState(vk) & 0x8000) != 0;

    public bool IsAutoSuppressed => SuppressionReason != DecisionReason.None;

    public DecisionReason SuppressionReason
    {
        get
        {
            if (FullscreenPause) return DecisionReason.Fullscreen;
            var hwnd = Win32.GetForegroundWindow();
            uint tid = Win32.GetWindowThreadProcessId(hwnd, out uint pid);
            var excluded = Settings.ExcludedProcesses;
            if (excluded.Count > 0)
            {
                var name = Win32.ProcessImageName(pid) ?? "?";
                if (excluded.Any(p => SameProcess(p, name))) return DecisionReason.ExcludedProgram;
            }
            return IsPasswordFocus(tid) || (_focusIsPassword && _focusForeground == hwnd)
                ? DecisionReason.PasswordField
                : DecisionReason.None;
        }
    }

    // ---- Діагностика (Е11) і статистика за правилами (Ж18) ----

    // Останні рішення: лише в пам'яті й лише в UI-потоці (потік хуків передає їх через Post).
    private readonly DecisionLog _decisions = new();

    /// <summary>Потік хуків, під замком: лише запам'ятати процес і час і передати в UI-потік.</summary>
    private void OnDecided(EngineDecision decision)
    {
        if (decision.Reason == DecisionReason.Paused && _fullscreenHard)
            decision = decision with { Reason = DecisionReason.Fullscreen };
        Win32.GetWindowThreadProcessId(Win32.GetForegroundWindow(), out uint pid);
        var time = DateTime.Now;
        _ui.Post(_ => RecordDecision(time, pid, decision), null);
    }

    private void RecordDecision(DateTime time, uint pid, EngineDecision decision)
    {
        _decisions.Add(new DecisionEntry(time, ProcessDisplayName(pid), decision));
        if (Stats.Record(decision)) _statsDirty = true;
        DecisionsChanged?.Invoke();
    }

    private static string ProcessDisplayName(uint pid)
    {
        var path = Win32.ProcessImageName(pid);
        return string.IsNullOrEmpty(path) ? "?" : Path.GetFileName(path);
    }

    /// <summary>Останні рішення, від найновішого (UI-потік).</summary>
    public IReadOnlyList<DecisionEntry> RecentDecisions() => _decisions.Snapshot();

    /// <summary>З'явилося нове рішення (UI-потік).</summary>
    public event Action? DecisionsChanged;

    /// <summary>Обнулити статистику за правилами (кнопка «Скинути»; UI-потік).</summary>
    public void ResetRuleStats()
    {
        Stats.ResetRules();
        _statsDirty = true;
        SaveStats();
    }

    private static bool SameProcess(string configured, string actual)
    {
        static string Strip(string s) => s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s[..^4] : s;
        return string.Equals(Strip(configured.Trim()), Strip(actual), StringComparison.OrdinalIgnoreCase);
    }

    public string ForegroundProcessName()
    {
        Win32.GetWindowThreadProcessId(Win32.GetForegroundWindow(), out uint pid);
        return Win32.ProcessImageName(pid) ?? "?";
    }

    /// <summary>
    /// У класичному полі Win32 Edit у фокусі є виділення. Під час набору воно буває лише від
    /// автодоповнення (власне виділення користувача зникає з першою ж літерою). Браузери, Excel і
    /// редактори коду — не Win32 Edit, для них відповіді немає.
    /// </summary>
    private static bool HasEditSelection()
    {
        try
        {
            var info = new Win32.GUITHREADINFO { cbSize = Marshal.SizeOf<Win32.GUITHREADINFO>() };
            if (!Win32.GetGUIThreadInfo(0, ref info) || info.hwndFocus == 0) return false;
            var cls = Win32.GetClassName(info.hwndFocus);
            if (!cls.Equals("Edit", StringComparison.OrdinalIgnoreCase)
                && !cls.Contains(".EDIT.", StringComparison.OrdinalIgnoreCase)) return false;
            if (Win32.SendMessageTimeout(info.hwndFocus, Win32.EM_GETSEL, 0, 0, Win32.SMTO_ABORTIFHUNG, 50, out nint sel) == 0)
                return false;
            long packed = sel;
            return (packed & 0xFFFF) != ((packed >> 16) & 0xFFFF);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Класичне поле Win32 Edit зі стилем ES_PASSWORD.</summary>
    private static bool IsPasswordFocus(uint tid)
    {
        var info = new Win32.GUITHREADINFO { cbSize = Marshal.SizeOf<Win32.GUITHREADINFO>() };
        if (!Win32.GetGUIThreadInfo(tid, ref info) || info.hwndFocus == 0) return false;
        var cls = Win32.GetClassName(info.hwndFocus);
        bool isEdit = cls.Equals("Edit", StringComparison.OrdinalIgnoreCase)
                      || cls.Contains(".EDIT.", StringComparison.OrdinalIgnoreCase);
        if (!isEdit) return false;
        long style = Win32.GetWindowLongPtr(info.hwndFocus, Win32.GWL_STYLE);
        return (style & Win32.ES_PASSWORD) != 0;
    }

    /// <summary>
    /// Фокус перейшов на інший елемент будь-якої програми. Поля паролів у браузерах, WPF, UWP та Electron
    /// не є Win32 Edit, але повідомляють про себе через доступність (MSAA STATE_SYSTEM_PROTECTED,
    /// UIA IsPassword → той самий прапорець). Обчислюється тут, у UI-потоці, а не в колбеку хука.
    /// </summary>
    private void OnFocusEvent(nint hook, uint eventType, nint hwnd, int idObject, int idChild, uint thread, uint time)
    {
        // H-02: виклики MSAA міжпроцесні, і під час них може прийти новіша подія — її результат важливіший.
        int seq = Interlocked.Increment(ref _focusSeq);
        var root = hwnd != 0 ? Win32.GetAncestor(hwnd, Win32.GA_ROOT) : 0;
        bool isPassword = false;
        Accessibility.IAccessible? acc = null;
        try
        {
            if (Win32.AccessibleObjectFromEvent(hwnd, idObject, idChild, out acc, out var child) == 0 && acc is not null)
            {
                isPassword = child is not null && IsProtected(acc, child);
                // Фокус на самому вікні чи документі: спитати, який елемент усередині справді у фокусі.
                if (!isPassword && child is int id && id == 0)
                {
                    switch (acc.accFocus)
                    {
                        case int focusedChild when focusedChild != 0:
                            isPassword = IsProtected(acc, focusedChild);
                            break;
                        case Accessibility.IAccessible inner:
                            try { isPassword = IsProtected(inner, 0); }
                            finally { if (Marshal.IsComObject(inner)) Marshal.ReleaseComObject(inner); }
                            break;
                    }
                }
            }
        }
        catch
        {
            // Програма не відповіла або не підтримує доступність — вважаємо, що це не пароль.
        }
        finally
        {
            if (acc is not null && Marshal.IsComObject(acc)) Marshal.ReleaseComObject(acc);
        }
        if (seq != Volatile.Read(ref _focusSeq)) return;
        var foreground = Win32.GetForegroundWindow();
        // Подія з фонового вікна чи спливного списку (менеджер паролів) не змінює стан активного вікна.
        if (root != 0 && root != foreground) return;
        _focusForeground = foreground;
        _focusIsPassword = isPassword;
    }

    private static bool IsProtected(Accessibility.IAccessible acc, object child) =>
        acc.get_accState(child) is int state && (state & Win32.STATE_SYSTEM_PROTECTED) != 0;

    /// <summary>
    /// Активним стало вікно іншої програми (В4): якщо для неї задано мову за замовчуванням, перемкнути розкладку.
    /// </summary>
    private void OnForegroundEvent(nint hook, uint eventType, nint hwnd, int idObject, int idChild, uint thread, uint time)
    {
        try
        {
            if (hwnd == 0) return;
            // Подія могла запізнитись: працювати лише з вікном, яке справді активне.
            if (Win32.GetAncestor(hwnd, Win32.GA_ROOT) is var root && root != 0 && root != Win32.GetForegroundWindow()) return;
            Win32.GetWindowThreadProcessId(hwnd, out uint pid);
            // H-10: діалог тієї самої програми («Відкрити файл») не скидає свідомо змінену мову.
            bool sameProgram = pid == _lastForegroundPid;
            _lastForegroundPid = pid;
            if (sameProgram) return;
            var map = Settings.ProcessLanguages;
            if (map.Count == 0 || PausedUntil is not null || _fullscreenHard) return;
            var process = Win32.ProcessImageName(pid);
            if (ProcessLanguageMap.Decide(map, process, LayoutService.CurrentLanguage(), Layouts.Has) is not Lang lang) return;
            Layouts.SwitchForeground(lang);
            Log.Info($"мова за замовчуванням для програми: {lang.Code()}");
        }
        catch (Exception ex)
        {
            Log.Error("мова для програми", ex);
        }
    }

    // ---- Хуки (потік хуків) ----

    private bool OnKey(int vk, bool extended, bool down, bool replayed)
    {
        EngineResult result;
        bool maskAlt;
        ReplaceTicket? ticket = null;
        List<(int Vk, bool Extended, bool Down)>? flush = null;
        lock (_sync)
        {
            if (_pendingReplaces > 0)
            {
                if (Environment.TickCount64 - _replacePendingSince < MaxHoldMs)
                {
                    // Повторені теж: якщо повторений пробіл сам дав нову заміну, решта пакета чекає її (H-03).
                    _held.Add((vk, extended, down));
                    return true;
                }
                // H-04: заміна зависла (UI-потік зайнятий). Вона застаріла й не виконається; затримане разом
                // із цією клавішею повторюється по порядку, ядро починає слово заново.
                flush = AbandonPendingReplaces();
                flush.Add((vk, extended, down));
            }
            if (flush is null)
            {
                result = down ? Engine.OnKeyDown(vk, extended) : Engine.OnKeyUp(vk, extended);
                // Поглинули гарячу клавішу з Alt: без «маски» відпускання Alt відкриє меню програми.
                maskAlt = down && result.Swallow && Engine.Modifiers.Alt;
                int replaces = result.Commands.Count(c => c is ReplaceCommand);
                if (replaces > 0)
                {
                    _pendingReplaces += replaces;
                    _replacePendingSince = Environment.TickCount64;
                    ticket = new ReplaceTicket(++_replaceGen, Win32.GetForegroundWindow(), Environment.TickCount64);
                    // Enter чи Tab, поглинуті перед виправленням останнього слова: натиснути після заміни.
                    // Фізичне відпускання прийде пізніше й стане в чергу за ним.
                    foreach (var c in result.Commands)
                        if (c is ReplaceCommand { ReplayVk: not 0 } r)
                            _held.Insert(0, (r.ReplayVk, r.ReplayExtended, true));
                }
            }
            else
            {
                result = new EngineResult(false, Array.Empty<EngineCommand>());
                maskAlt = false;
            }
        }
        if (flush is not null)
        {
            // Не з колбеку хука: SendInput звідти повертався б у той самий хук.
            ThreadPool.QueueUserWorkItem(_ => InputSender.SendReplay(flush));
            Log.Info("заміна застаріла: затримані клавіші повторено без неї");
            return true;
        }
        if (result.Commands.Count > 0 || maskAlt)
        {
            var commands = result.Commands;
            _ui.Post(_ =>
            {
                if (maskAlt) InputSender.SendMenuMask();
                Execute(commands, ticket);
            }, null);
        }
        return result.Swallow;
    }

    /// <summary>Під замком: усі заміни в черзі застаріли; повернути затримані клавіші й почати слово заново.</summary>
    private List<(int Vk, bool Extended, bool Down)> AbandonPendingReplaces()
    {
        _staleGen = _replaceGen;
        _pendingReplaces = 0;
        var held = new List<(int Vk, bool Extended, bool Down)>(_held);
        _held.Clear();
        Engine.ResetWord();
        return held;
    }

    private void OnMouseClick()
    {
        EngineResult result;
        List<(int Vk, bool Extended, bool Down)>? flush = null;
        lock (_sync)
        {
            // H-04: клік міг перенести курсор — заміна, що ще чекає, туди вже не годиться.
            if (_pendingReplaces > 0) flush = AbandonPendingReplaces();
            result = Engine.OnMouseClick();
        }
        if (flush is { Count: > 0 }) ThreadPool.QueueUserWorkItem(_ => InputSender.SendReplay(flush));
        if (result.Commands.Count > 0)
        {
            var commands = result.Commands;
            _ui.Post(_ => Execute(commands), null);
        }
    }

    private void OnMouseWheel()
    {
        lock (_sync) Engine.OnMouseWheel();
    }

    // ---- UI-потік ----

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        // Win+L, зміна користувача, віддалений сеанс: keyup могли не дійти до хука.
        lock (_sync) Engine.ResetInputState();
        Log.Info("стан клавіш скинуто: " + e.Reason);
    }

    private void OnTimer()
    {
        _ticks++;
        if (PausedUntil is { } until && until != DateTime.MaxValue && DateTime.Now >= until) Resume();
        if (_ticks % 30 == 0) SaveStats();
        try
        {
            PollFullscreen();
        }
        catch (Exception ex)
        {
            Log.Error("стан повного екрана", ex);
        }
        lock (_sync)
        {
            if (Engine.IsBufferEmpty)
                Engine.Modifiers.SetCaps((Win32.GetKeyState(VirtualKeys.Capital) & 1) != 0);
        }
        try
        {
            RefreshLayouts();
        }
        catch (Exception ex)
        {
            Log.Error("оновлення розкладок", ex);
        }
        Watchdog();
    }

    /// <summary>Нова чи видалена розкладка або активна інша розкладка тієї ж мови — перебудувати таблиці.</summary>
    private void RefreshLayouts()
    {
        if (_ticks % 5 == 0 && Layouts.ListChanged())
        {
            Layouts.Refresh();
            lock (_sync)
            {
                foreach (var lang in Converter.Languages.ToList())
                    if (!Layouts.Has(lang)) Converter.RemoveTable(lang);
                foreach (var lang in Layouts.Layouts.Keys)
                    Converter.SetTable(Layouts.BuildTable(lang));
                Options.RussianEnabled = Settings.RussianEnabled && Layouts.Has(Lang.Ru);
                Engine.ResetWord();
            }
            EnsureRussianModel();
            Log.Info($"розкладки змінено: {string.Join(", ", Layouts.Layouts.Keys.Select(l => l.Code()))}");
            return;
        }
        if (Layouts.Observe(LayoutService.ForegroundLayout()) is Lang changed)
        {
            var table = Layouts.BuildTable(changed);
            lock (_sync)
            {
                Converter.SetTable(table);
                Engine.ResetWord();
            }
        }
    }

    /// <summary>
    /// Сторож: якщо користувач вводить, а хуки мовчать понад 2 с, Windows могла тихо зняти хук
    /// (LowLevelHooksTimeout) — перевстановити, не частіше ніж раз на 30 с.
    /// </summary>
    private void Watchdog()
    {
        if (!_hooks.Running && Environment.TickCount64 - _lastReinstall > 30_000)
        {
            _lastReinstall = Environment.TickCount64;
            try
            {
                _hooks.Start();
                Log.Info("потік хуків перезапущено");
            }
            catch (Exception ex)
            {
                Log.Error("перезапуск потоку хуків", ex);
            }
            return;
        }
        var info = new Win32.LASTINPUTINFO { cbSize = Marshal.SizeOf<Win32.LASTINPUTINFO>() };
        if (!Win32.GetLastInputInfo(ref info)) return;
        long now = Environment.TickCount64;
        uint nowTick = unchecked((uint)Environment.TickCount);
        long sinceInput = unchecked(nowTick - info.dwTime);
        long lastInput = now - sinceInput;
        if (lastInput - _hooks.LastCallbackTick > 2000 && now - _lastReinstall > 30_000)
        {
            _lastReinstall = now;
            Log.Info("хуки не отримують введення — перевстановлення");
            _hooks.Reinstall();
        }
    }

    private void Execute(IReadOnlyList<EngineCommand> commands, ReplaceTicket? ticket = null)
    {
        foreach (var command in commands)
        {
            try
            {
                switch (command)
                {
                    case ReplaceCommand r when IsStale(ticket):
                        // H-04: заміна запізнилась (інше вікно, клік, понад MaxHoldMs): Backspace пішли б не туди.
                        lock (_sync) Engine.ResetWord();
                        ReleaseHeldKeys(ticket);
                        Log.Info("заміну пропущено: вікно змінилось або вона застаріла");
                        break;
                    case ReplaceCommand { Kind: ReplaceKind.Snippet } snippet:
                        ExecuteSnippet(snippet, ticket);
                        break;
                    case ReplaceCommand r:
                        try
                        {
                            // Автодоповнення дописало виділений «хвіст»: перший Backspace з'їсть його, а не літеру.
                            InputSender.SendReplace(r.Backspaces + (HasEditSelection() ? 1 : 0), r.Text);
                            if (r.SwitchTo != r.From) ExpectLanguage(r.SwitchTo);
                            Layouts.SwitchForeground(r.SwitchTo);
                        }
                        finally
                        {
                            ReleaseHeldKeys(ticket);
                        }
                        var kind = r.Kind switch
                        {
                            ReplaceKind.Auto => "автовиправлення", // журнал
                            ReplaceKind.Undo => "скасування", // журнал
                            _ => "ручне перетворення" // журнал
                        };
                        CountCorrection(r.Kind == ReplaceKind.Undo ? -r.Words : r.Words);
                        if (r.Kind == ReplaceKind.Auto) AutoCorrected?.Invoke();
                        Log.Info($"{kind}: {r.Text.TrimEnd().Length} символів, {r.From.Code()}→{r.SwitchTo.Code()}, {ForegroundProcessName()}");
                        break;
                    case ToggleAutoCommand:
                        SetAutoSwitch(!Options.AutoSwitch);
                        break;
                    case AddExcludedWordCommand add:
                        if (Policy.IsLocked(nameof(AppSettings.ExcludedWords))) break;
                        if (!Settings.ExcludedWords.Contains(add.Word, StringComparer.OrdinalIgnoreCase))
                        {
                            Settings.ExcludedWords.Add(add.Word);
                            SaveSettings();
                        }
                        Log.Info("слово додано у винятки після скасування");
                        break;
                    case ConvertSelectionCommand selection:
                        _ = ConvertSelectionAsync(selection.Action);
                        break;
                    case SwitchLayoutCommand sw:
                        Layouts.SwitchForeground(sw.Lang);
                        Log.Info($"мову перемкнуто клавішею: {sw.Lang.Code()}");
                        break;
                    case ConvertClipboardCommand:
                        _ = ConvertClipboardAsync();
                        break;
                    case ShowSuggestionCommand show:
                        SuggestionChanged?.Invoke(show.Text);
                        break;
                    case HideSuggestionCommand:
                        SuggestionChanged?.Invoke(null);
                        break;
                    case CapsLockOffCommand:
                        if ((Win32.GetKeyState(VirtualKeys.Capital) & 1) != 0) InputSender.SendTap(VirtualKeys.Capital);
                        Log.Info("CapsLock вимкнено після виправлення регістру");
                        break;
                    case LearnWordCommand learn:
                        Learn(learn.Word);
                        break;
                }
            }
            catch (Exception ex)
            {
                Log.Error("помилка виконання команди", ex);
            }
        }
    }

    /// <summary>Заміна з потоку хуків застаріла: вікно змінилось, був клік або минуло понад MaxHoldMs.</summary>
    private bool IsStale(ReplaceTicket? ticket)
    {
        if (ticket is null) return false;
        lock (_sync)
            if (ticket.Gen <= _staleGen) return true;
        return Win32.GetForegroundWindow() != ticket.Window;
    }

    /// <summary>
    /// Заміну виконано (чи пропущено): повторити клавіші, натиснуті під час неї, — уже після неї і в новій розкладці.
    /// Якщо в черзі є ще заміна, клавіші чекають її (H-03): її виконання й повторить їх.
    /// </summary>
    private void ReleaseHeldKeys(ReplaceTicket? ticket = null)
    {
        (int Vk, bool Extended, bool Down)[] held;
        lock (_sync)
        {
            if (ticket is not null && ticket.Gen > _staleGen && _pendingReplaces > 0) _pendingReplaces--;
            if (_pendingReplaces > 0 || _held.Count == 0) return;
            held = _held.ToArray();
            _held.Clear();
        }
        // SendInput — поза замком: інакше потік хуків чекатиме замок, обробляючи ці ж клавіші.
        // Якщо повторена клавіша дасть нову заміну, решту пакета хук затримає знову (лічильник).
        InputSender.SendReplay(held);
    }

    /// <summary>
    /// Слово вручну перетворено й залишено. Після <see cref="LearnThreshold"/> разів воно потрапляє
    /// в особистий словник і далі виправлятиметься автоматично.
    /// </summary>
    private void Learn(string word)
    {
        if (Policy.IsLocked(nameof(AppSettings.LearnedWords))) return;
        if (Settings.LearnedWords.Contains(word, StringComparer.OrdinalIgnoreCase)) return;
        lock (_sync)
            if (Options.KnownWords.Contains(word)) return;
        int count = _learnCounts.TryGetValue(word, out var c) ? c + 1 : 1;
        if (count < LearnThreshold)
        {
            _learnCounts[word] = count;
            return;
        }
        _learnCounts.Remove(word);
        Settings.LearnedWords.Add(word);
        lock (_sync) Options.KnownWords.Add(word);
        SaveSettings();
        Log.Info("слово додано в особистий словник");
    }

    private void CountCorrection(int delta)
    {
        Stats.CorrectedWords = Math.Max(0, Stats.CorrectedWords + delta);
        _statsDirty = true;
    }

    private void SaveStats()
    {
        if (!_statsDirty || InMemoryOnly) return;
        _statsDirty = false;
        _statsStore.SaveInBackground(Stats);
    }

    /// <summary>Увімкнути чи вимкнути автоматику; suggest — режим підказки (null — не міняти).</summary>
    public void SetAutoSwitch(bool enabled, bool? suggest = null)
    {
        if (Policy.IsLocked(nameof(AppSettings.AutoSwitch)))
        {
            Log.Info("режим задано адміністратором, не змінено");
            return;
        }
        // S-07: режим підказки теж може бути заблокований — тоді не змінювати й увімкнення разом із ним.
        if (suggest is bool wanted && wanted != Settings.SuggestMode && Policy.IsLocked(nameof(AppSettings.SuggestMode)))
        {
            Log.Info("режим підказки задано адміністратором, не змінено");
            return;
        }
        lock (_sync)
        {
            Options.AutoSwitch = enabled;
            if (suggest is bool s) Options.SuggestOnly = s;
            Engine.CancelSuggestion();
        }
        Settings.AutoSwitch = enabled;
        if (suggest is bool sm) Settings.SuggestMode = sm;
        SuggestionChanged?.Invoke(null);
        SaveSettings();
        Log.Info(!enabled ? "режим: ручний" : Settings.SuggestMode ? "режим: підказка" : "режим: автоматичний");
        AutoSwitchToggled?.Invoke();
    }

    /// <summary>
    /// Б3: текст у буфері обміну перетворюється на іншу розкладку (як виділений) і кладеться назад.
    /// Інший вміст (картинки, файли) не чіпається.
    /// </summary>
    public async Task ConvertClipboardAsync()
    {
        await _clipboardGate.WaitAsync();
        try
        {
            var text = await ClipboardRetry(() => Clipboard.ContainsText() ? Clipboard.GetText() : null);
            if (string.IsNullOrEmpty(text))
            {
                Log.Info("перетворення буфера: у буфері немає тексту");
                return;
            }
            if (text.Length > MaxSelectionLength)
            {
                Log.Info($"перетворення буфера: текст завеликий ({text.Length} символів)");
                return;
            }
            string result;
            Lang? lang;
            lock (_sync) result = Converter.ConvertSelection(text, Options.EffectivePrimaryCyrillic, out lang);
            if (result == text) return;
            await ClipboardRetry<object?>(() => { Clipboard.SetDataObject(PrivateText(result), true); return null; });
            CountCorrection(result.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length);
            Log.Info($"перетворення буфера: {result.Length} символів, →{lang?.Code() ?? "-"}");
        }
        catch (Exception ex)
        {
            Log.Error("перетворення буфера обміну", ex);
        }
        finally
        {
            _clipboardGate.Release();
        }
    }

    private void SaveSettings()
    {
        if (InMemoryOnly) return;
        try
        {
            new SettingsStore().SaveInBackground(Settings);
            SettingsChanged?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Error("не вдалося зберегти налаштування", ex);
        }
    }

    // ---- Перетворення виділеного тексту (8.2) ----

    private static readonly string[] ConsoleClasses = { "ConsoleWindowClass", "CASCADIA_HOSTING_WINDOW_CLASS", "PseudoConsoleWindow" };

    private static readonly int[] ModifierKeys =
    {
        VirtualKeys.LShift, VirtualKeys.RShift, VirtualKeys.LControl, VirtualKeys.RControl,
        VirtualKeys.LMenu, VirtualKeys.RMenu, VirtualKeys.LWin, VirtualKeys.RWin
    };

    private bool AnyModifierDown()
    {
        lock (_sync) return Engine.Modifiers.AnyModifier;
    }

    public async Task ConvertSelectionAsync(SelectionAction action = SelectionAction.Layout)
    {
        if (_selectionBusy) return;
        _selectionBusy = true;
        await _clipboardGate.WaitAsync();
        DataObject? saved = null;
        bool cleared = false, restored = false;
        try
        {
            // У консолях Ctrl+C без виділення перериває запущену команду.
            var window = Win32.GetForegroundWindow();
            var cls = Win32.GetClassName(window);
            if (ConsoleClasses.Contains(cls, StringComparer.OrdinalIgnoreCase))
            {
                Log.Info("перетворення виділеного: у вікні консолі не підтримується");
                return;
            }

            saved = (await ClipboardRetry(() => SnapshotClipboard())).Data;

            // Дочекатися, поки користувач відпустить модифікатори гарячої клавіші.
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (AnyModifierDown() && sw.ElapsedMilliseconds < 500)
                await Task.Delay(25);
            if (AnyModifierDown())
            {
                List<int> held;
                lock (_sync)
                {
                    held = ModifierKeys.Where(Engine.Modifiers.IsDown).ToList();
                    foreach (var vk in held) Engine.Modifiers.OnKeyUp(vk);
                }
                InputSender.SendKeyUps(held);
            }

            cleared = true;
            await ClipboardRetry<object?>(() => { Clipboard.Clear(); return null; });
            uint seq = Win32.GetClipboardSequenceNumber();
            InputSender.SendCtrlChord(VirtualKeys.C);

            string? text = null;
            IDataObject? copied = null;
            sw.Restart();
            while (sw.ElapsedMilliseconds < 1000)
            {
                await Task.Delay(25);
                if (Win32.GetClipboardSequenceNumber() == seq) continue;
                copied = await ClipboardRetry(Clipboard.GetDataObject);
                text = await ClipboardRetry(() => Clipboard.ContainsText() ? Clipboard.GetText() : null);
                if (!string.IsNullOrEmpty(text)) break;
            }

            // VS Code та подібні без виділення копіюють увесь рядок — це не виділений текст.
            if (string.IsNullOrEmpty(text) || IsWholeLineCopy(copied))
            {
                await RestoreClipboard(saved);
                restored = true;
                return;
            }
            if (text.Length > MaxSelectionLength)
            {
                Log.Info($"перетворення виділеного: текст завеликий ({text.Length} символів)");
                await RestoreClipboard(saved);
                restored = true;
                return;
            }

            string result;
            Lang? lang = null;
            switch (action)
            {
                case SelectionAction.Transliterate:
                    result = TextTransforms.Transliterate(text);
                    break;
                case SelectionAction.ChangeCase:
                    result = TextTransforms.CycleCase(text);
                    break;
                default:
                    lock (_sync) result = Converter.ConvertSelection(text, Options.EffectivePrimaryCyrillic, out lang);
                    break;
            }
            if (result == text)
            {
                await RestoreClipboard(saved);
                restored = true;
                return;
            }
            // H-08: поки копіювали, фокус міг піти в інше вікно — вставляти туди не можна.
            if (Win32.GetForegroundWindow() != window)
            {
                Log.Info("перетворення виділеного: вікно змінилось, вставку скасовано");
                await RestoreClipboard(saved);
                restored = true;
                return;
            }
            await ClipboardRetry<object?>(() => { Clipboard.SetDataObject(PrivateText(result), true); return null; });
            seq = Win32.GetClipboardSequenceNumber();
            InputSender.SendCtrlChord(VirtualKeys.V);
            // Регістр перебирають повторними натисканнями — виділити вставлене знову (лише один рядок).
            if (action == SelectionAction.ChangeCase && result.Length <= 300 && result.IndexOfAny(new[] { '\r', '\n' }) < 0)
                InputSender.SendSelectBack(result.Length);
            if (action == SelectionAction.Layout)
                CountCorrection(result.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length);
            // Повільні програми (RDP, Electron) читають буфер із затримкою: не відновлювати його надто рано.
            await Task.Delay(500);
            if (Win32.GetClipboardSequenceNumber() == seq) await RestoreClipboard(saved);
            restored = true; // змінився — буфер уже чужий, не чіпати
            if (lang is Lang l) Layouts.SwitchForeground(l);
            var what = action switch
            {
                SelectionAction.Transliterate => "транслітерація виділеного", // журнал
                SelectionAction.ChangeCase => "зміна регістру виділеного", // журнал
                _ => "перетворення виділеного" // журнал
            };
            Log.Info($"{what}: {result.Length} символів, →{lang?.Code() ?? "-"}");
        }
        catch (Exception ex)
        {
            Log.Error("перетворення виділеного тексту", ex);
        }
        finally
        {
            // H-06: буфер очищено, а до відновлення не дійшло — повернути вміст користувача.
            if (cleared && !restored)
            {
                try { await RestoreClipboard(saved); }
                catch (Exception ex) { Log.Error("відновлення буфера обміну", ex); }
            }
            _clipboardGate.Release();
            _selectionBusy = false;
        }
    }

    private static bool IsWholeLineCopy(IDataObject? data)
    {
        try
        {
            if (data?.GetDataPresent("vscode-editor-data") != true) return false;
            var raw = data.GetData("vscode-editor-data");
            var json = raw switch
            {
                string s => s,
                MemoryStream ms => Encoding.UTF8.GetString(ms.ToArray()).TrimEnd('\0'),
                _ => null
            };
            return json?.Replace(" ", "").Contains("\"isFromEmptySelection\":true", StringComparison.Ordinal) == true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Копія всього вмісту буфера (текст, картинки, файли, RTF…), а не лише тексту.
    /// Формати, які не вдається прочитати (відкладений рендеринг тощо), пропускаються.
    /// </summary>
    private static (DataObject? Data, bool Complete) SnapshotClipboard()
    {
        var source = Clipboard.GetDataObject();
        if (source is null) return (null, true);
        var copy = new DataObject();
        bool any = false, complete = true;
        long bytes = 0;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        foreach (var format in source.GetFormats(false))
        {
            // H-07: відкладений рендеринг (Excel, Word) може тривати секунди, а UI-потік виконує й заміни слів.
            if (sw.ElapsedMilliseconds > SnapshotBudgetMs || bytes > SnapshotBudgetBytes)
            {
                complete = false;
                break;
            }
            try
            {
                var data = source.GetData(format, false);
                if (data is null) continue;
                if (data is MemoryStream ms)
                {
                    bytes += ms.Length;
                    data = new MemoryStream(ms.ToArray());
                }
                else if (data is string s) bytes += s.Length * 2L;
                copy.SetData(format, false, data);
                any = true;
            }
            catch
            {
                // формат недоступний — пропустити
                complete = false;
            }
        }
        return (any ? copy : null, complete);
    }

    private const int SnapshotBudgetMs = 300;
    private const long SnapshotBudgetBytes = 32L * 1024 * 1024;

    /// <summary>
    /// Дані для буфера, які не потрапляють в історію Win+V і в хмарну синхронізацію
    /// (документовані формати Windows: CanIncludeInClipboardHistory, CanUploadToCloudClipboard).
    /// </summary>
    private static DataObject PrivateText(string text)
    {
        var data = new DataObject();
        data.SetText(text, TextDataFormat.UnicodeText);
        MarkPrivate(data);
        return data;
    }

    private static void MarkPrivate(DataObject data)
    {
        data.SetData("ExcludeClipboardContentFromMonitorProcessing", false, new MemoryStream(new byte[] { 0 }));
        data.SetData("CanIncludeInClipboardHistory", false, new MemoryStream(BitConverter.GetBytes(0)));
        data.SetData("CanUploadToCloudClipboard", false, new MemoryStream(BitConverter.GetBytes(0)));
    }

    private static Task RestoreClipboard(DataObject? saved) =>
        ClipboardRetry<object?>(() =>
        {
            if (saved is null) Clipboard.Clear();
            else
            {
                MarkPrivate(saved); // відновлений вміст уже є в історії — не дублювати
                Clipboard.SetDataObject(saved, true);
            }
            return null;
        });

    private static async Task<T> ClipboardRetry<T>(Func<T> action)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                return action();
            }
            catch (ExternalException) when (attempt < 5)
            {
                await Task.Delay(50);
            }
        }
    }
}
