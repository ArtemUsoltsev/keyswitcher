using System.Diagnostics;
using KeySwitcher.Core;
using KeySwitcher.Infrastructure;
using KeySwitcher.Layouts;
using KeySwitcher.Settings;
using KeySwitcher.UI;
using KeySwitcher.UI.Fluent;
using static KeySwitcher.Infrastructure.Loc;

namespace KeySwitcher;

/// <summary>ApplicationContext: іконка в треї, меню, таймер оновлення іконки.</summary>
internal sealed class TrayApplication : ApplicationContext
{
    private readonly NotifyIcon _icon;
    private readonly TrayIconRenderer _renderer = new();
    private readonly System.Windows.Forms.Timer _timer;
    private readonly ToolStripMenuItem _autoItem;
    private readonly ToolStripMenuItem _manualItem;
    private readonly ToolStripMenuItem _suggestItem;
    private readonly SuggestionIndicator _suggestion = new();
    private CorrectionSound? _sound;
    private DateTime _flashUntil;
    private bool _shownFlash;
    private readonly ToolStripMenuItem _startupItem;
    private readonly ToolStripMenuItem _pauseItem;
    private readonly ToolStripMenuItem _resumeItem;
    private readonly ToolStripMenuItem _excludeItem;
    private string? _lastProcess;
    private string? _menuProcess;
    private bool _shownFullscreen;
    private readonly LayoutIndicator _indicator = new();
    private WelcomeForm? _welcome;
    private nint _shownWindow;
    private readonly SettingsStore _store = new();
    private readonly KeySwitcherHost _host;
    private SettingsForm? _settingsForm;
    private Lang? _shownLang;
    private bool? _shownEnabled;
    private DateTime? _shownPause;
    private bool _exiting;
    private readonly Policy _policy;
    private readonly ToolStripMenuItem _updateItem;
    private readonly System.Windows.Forms.Timer _updateTimer;
    private DateTime _nextUpdateCheck = DateTime.Now.AddSeconds(30);
    private UpdateInfo? _update;
    private Version? _notifiedVersion;
    private bool _installing;
    private Process? _installer;
    private System.Windows.Forms.Timer? _installWatch;
    private bool _saveErrorShown;
    private bool _refusalShown;

    public TrayApplication(bool afterUpdate = false, bool afterCrash = false)
    {
        var settings = _store.Load();
        // S-03: файл є, але не прочитався — працюємо з типовими й нічого не записуємо поверх нього.
        bool settingsUnreadable = _store.LoadFailed;
        // Автозапуск відображаємо за реальним станом реєстру.
        settings.StartWithWindows = Autostart.IsEnabled();
        _policy = Policy.Load();
        bool defaultsChanged = settings.ApplyDefaultExclusions();
        var newlyApplied = new List<string>();
        defaultsChanged |= _policy.ApplyDefaults(settings, newlyApplied);
        _policy.Enforce(settings);
        if (defaultsChanged && !settingsUnreadable) SaveQuietly(settings);
        RemoveAutostartDuplicate();
        ApplyAutostartPolicy(settings,
            defaultApplied: !settingsUnreadable && newlyApplied.Contains(nameof(AppSettings.StartWithWindows)));

        // Невидимий елемент керування, щоб у UI-потоці з'явився SynchronizationContext.
        WindowsFormsSynchronizationContext.AutoInstall = true;
        if (SynchronizationContext.Current is null)
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());

        // S-05: інсталятор (Restart Manager) закриває запущені екземпляри повідомленням про кінець сеансу.
        Microsoft.Win32.SystemEvents.SessionEnded += (_, _) => OnSessionEnded();

        _host = new KeySwitcherHost(settings, policy: _policy);
        _host.AutoSwitchToggled += () => UpdateIcon(force: true);
        _host.PauseChanged += () => UpdateIcon(force: true);
        _host.SuggestionChanged += OnSuggestion;
        _host.AutoCorrected += OnAutoCorrected;
        _suggestion.Expired += _host.CancelSuggestion;

        var menu = new ContextMenuStrip();
        _autoItem = new ToolStripMenuItem(L("Автоматичний режим"), null, (_, _) => _host.SetAutoSwitch(true, suggest: false));
        _suggestItem = new ToolStripMenuItem(L("Режим підказки (Tab приймає)"), null, (_, _) => _host.SetAutoSwitch(true, suggest: true));
        _manualItem = new ToolStripMenuItem(L("Ручний режим (лише гарячі клавіші)"), null, (_, _) => _host.SetAutoSwitch(false));
        menu.Items.Add(_autoItem);
        menu.Items.Add(_suggestItem);
        menu.Items.Add(_manualItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(L("Перетворити виділений текст"), null, (_, _) => _ = _host.ConvertSelectionAsync());
        menu.Items.Add(L("Транслітерувати виділене"), null, (_, _) => _ = _host.ConvertSelectionAsync(SelectionAction.Transliterate));
        menu.Items.Add(L("Змінити регістр виділеного"), null, (_, _) => _ = _host.ConvertSelectionAsync(SelectionAction.ChangeCase));
        menu.Items.Add(L("Перетворити текст у буфері обміну"), null, (_, _) => _ = _host.ConvertClipboardAsync());
        menu.Items.Add(new ToolStripSeparator());
        _pauseItem = new ToolStripMenuItem(L("Призупинити"));
        _pauseItem.DropDownItems.Add(L("На 15 хвилин"), null, (_, _) => _host.Pause(TimeSpan.FromMinutes(15)));
        _pauseItem.DropDownItems.Add(L("На 1 годину"), null, (_, _) => _host.Pause(TimeSpan.FromHours(1)));
        _pauseItem.DropDownItems.Add(L("До перезапуску програми"), null, (_, _) => _host.Pause(null));
        _resumeItem = new ToolStripMenuItem(L("Відновити роботу"), null, (_, _) => _host.Resume());
        menu.Items.Add(_pauseItem);
        menu.Items.Add(_resumeItem);
        _excludeItem = new ToolStripMenuItem(L("Не виправляти в цій програмі"), null, (_, _) => ToggleExcluded());
        menu.Items.Add(_excludeItem);
        menu.Items.Add(new ToolStripSeparator());
        _startupItem = new ToolStripMenuItem(L("Запускати разом з Windows"), null, (_, _) => ToggleStartup());
        menu.Items.Add(_startupItem);
        _updateItem = new ToolStripMenuItem(L("Оновити"), null, (_, _) => OfferUpdate()) { Visible = false };
        menu.Items.Add(_updateItem);
        menu.Items.Add(L("Налаштування…"), null, (_, _) => ShowSettings());
        menu.Items.Add(L("Відкрити теку журналу"), null, (_, _) => OpenLogFolder());
        menu.Items.Add(L("Як користуватися"), null, (_, _) => UserGuide.Open());
        menu.Items.Add(L("Про програму"), null, (_, _) => ShowSettings(SettingsForm.PageAbout));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(L("Вихід"), null, (_, _) => ExitThread());
        menu.Opening += (_, _) =>
        {
            SetModeChecks();
            _startupItem.Checked = Autostart.IsEnabled() || Autostart.IsMachineWide();
            _startupItem.Enabled = !Autostart.IsMachineWide() && !_policy.IsLocked(nameof(AppSettings.StartWithWindows));
            bool paused = _host.PausedUntil is not null;
            _pauseItem.Visible = !paused;
            _resumeItem.Visible = paused;
            _resumeItem.Text = L("Відновити роботу") + PauseSuffix();
            // Поки відкриті налаштування, список програм редагується там (вікно зберігає свою копію).
            _menuProcess = _settingsForm is { IsDisposed: false } || _policy.IsLocked(nameof(AppSettings.ExcludedProcesses))
                ? null
                : _lastProcess;
            _excludeItem.Visible = _menuProcess is not null;
            if (_menuProcess is not null)
            {
                _excludeItem.Text = ExcludeItemText(_menuProcess);
                _excludeItem.Checked = _host.IsProcessExcluded(_menuProcess);
            }
        };

        MenuRenderer.Apply(menu);
        // Тема Windows змінилася (світла/темна, акцентний колір) — перефарбувати меню.
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is Microsoft.Win32.UserPreferenceCategory.General or Microsoft.Win32.UserPreferenceCategory.Color)
                MenuRenderer.Apply(menu);
        };

        _icon = new NotifyIcon { ContextMenuStrip = menu, Text = "KeySwitcher" };
        _icon.DoubleClick += (_, _) => _host.SetAutoSwitch(!_host.Options.AutoSwitch);
        _icon.BalloonTipClicked += (_, _) => OfferUpdate();
        UpdateIcon(force: true);
        _icon.Visible = true;

        _host.Start();

        _timer = new System.Windows.Forms.Timer { Interval = 250 };
        _timer.Tick += (_, _) => UpdateIcon(force: false);
        _timer.Start();

        // Оновлення з внутрішньої теки: через 30 с після старту, далі раз на добу.
        _updateTimer = new System.Windows.Forms.Timer { Interval = 60_000 };
        _updateTimer.Tick += (_, _) =>
        {
            if (DateTime.Now >= _nextUpdateCheck) _ = CheckUpdatesAsync(_host.Settings.UpdateFolder, manual: false);
        };
        _updateTimer.Start();

        if (settingsUnreadable)
        {
            _icon.ShowBalloonTip(10_000, L("KeySwitcher: налаштування не прочитано"),
                L("Файл налаштувань зайнятий чи недоступний. Програма працює з типовими налаштуваннями й не зберігатиме змін, щоб не затерти ваші. Перезапустіть KeySwitcher пізніше."),
                ToolTipIcon.Warning);
        }
        else if (afterUpdate)
        {
            _icon.ShowBalloonTip(5_000, "KeySwitcher", L("Оновлено до версії {0}", Updates.CurrentVersion.ToString(3)), ToolTipIcon.Info);
        }
        else if (afterCrash)
        {
            _icon.ShowBalloonTip(10_000, "KeySwitcher",
                L("Програму перезапущено після помилки. Подробиці — в журналі: меню значка → «Відкрити теку журналу»."),
                ToolTipIcon.Warning);
        }

        if (!settings.WelcomeShown && !settingsUnreadable)
        {
            _host.Settings.WelcomeShown = true;
            SaveQuietly(_host.Settings);
            ShowWelcome();
        }
    }

    /// <summary>S-06: зберегти у фоні; помилку — лише в журнал (заборонений запис S-03 — теж).</summary>
    private void SaveQuietly(AppSettings settings)
    {
        try
        {
            _store.SaveInBackground(settings);
        }
        catch (Exception ex)
        {
            Log.Error("збереження налаштувань", ex);
        }
    }

    /// <summary>Кінець сеансу або Restart Manager під час оновлення: зберегти й вийти, доки процес ще живий.</summary>
    private void OnSessionEnded()
    {
        Log.Info("кінець сеансу або закриття інсталятором");
        try { ExitThread(); } catch (Exception ex) { Log.Error("вихід", ex); }
        AtomicFile.Flush();
        Log.Flush();
    }

    /// <summary>S-09: інсталятор задав автозапуск для всіх — особистий дубль у HKCU прибрати.</summary>
    private static void RemoveAutostartDuplicate()
    {
        try
        {
            if (Autostart.RemoveUserDuplicate()) Log.Info("автозапуск: прибрано дубль HKCU, діє запис HKLM");
        }
        catch (Exception ex)
        {
            Log.Error("автозапуск: дубль HKCU", ex);
        }
    }

    private string PauseSuffix() => _host.PausedUntil switch
    {
        null => string.Empty,
        { } until when until == DateTime.MaxValue => L(" (призупинено до перезапуску)"),
        { } until => L(" (призупинено до {0:HH:mm})", until)
    };

    /// <summary>Назва пункту меню для програми, що була активною перед відкриттям меню.</summary>
    internal static string ExcludeItemText(string processName)
    {
        var name = processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? processName[..^4] : processName;
        if (name.Length > 28) name = name[..27] + "…";
        return L("Не виправляти в «{0}»", name);
    }

    /// <summary>Чи може програма бути метою пункту «Не виправляти в…»: не ми самі й не оболонка Windows.</summary>
    internal static bool IsExcludableProcess(string? processName, string ownProcessName)
    {
        if (string.IsNullOrWhiteSpace(processName) || processName == "?") return false;
        static string Strip(string n) => n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? n[..^4] : n;
        var name = Strip(processName);
        if (string.Equals(name, Strip(ownProcessName), StringComparison.OrdinalIgnoreCase)) return false;
        return !ShellProcesses.Contains(name, StringComparer.OrdinalIgnoreCase);
    }

    private static readonly string[] ShellProcesses =
    {
        "explorer", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "SearchApp", "LockApp",
        "ShellHost", "TextInputHost"
    };

    private static readonly string OwnProcessName = Path.GetFileName(Environment.ProcessPath ?? "KeySwitcher.exe");

    private void ToggleExcluded()
    {
        if (_menuProcess is not { } name) return;
        _host.SetProcessExcluded(name, !_host.IsProcessExcluded(name));
    }

    private void ShowWelcome()
    {
        if (_welcome is { IsDisposed: false })
        {
            _welcome.Activate();
            return;
        }
        var form = new WelcomeForm(_host.Settings);
        _welcome = form;
        form.OpenSettingsRequested += () => BeginInvokeSafe(() => ShowSettings());
        form.FormClosed += (_, _) =>
        {
            _welcome = null;
            form.Dispose();
        };
        form.Show();
        form.Activate();
    }

    private void BeginInvokeSafe(Action action) => SynchronizationContext.Current?.Post(_ => action(), null);

    /// <summary>Мова змінилася в тому самому вікні — показати її біля текстового курсора.</summary>
    private void MaybeShowIndicator(Lang? previous, Lang? current, nint window)
    {
        if (current is not Lang lang || previous is null || previous == current) return;
        if (window != _shownWindow || !_host.Settings.ShowLayoutIndicator || _host.PausedUntil is not null
            || _host.FullscreenPause) return;
        try
        {
            _indicator.ShowFor(lang);
        }
        catch (Exception ex)
        {
            Log.Error("індикатор мови", ex);
        }
    }

    private void UpdateIcon(bool force)
    {
        try
        {
            var lang = LayoutService.CurrentLanguage();
            var window = Native.Win32.GetForegroundWindow();
            bool enabled = _host.Options.AutoSwitch;
            var pause = _host.PausedUntil;
            bool fullscreen = _host.FullscreenPause;
            var previous = _shownLang;
            bool sameWindow = window == _shownWindow;
            if (!sameWindow)
            {
                var process = _host.ForegroundProcessName();
                if (IsExcludableProcess(process, OwnProcessName)) _lastProcess = process;
            }
            _shownWindow = window;
            if (sameWindow) MaybeShowIndicator(previous, lang, window);
            bool flash = DateTime.UtcNow < _flashUntil;
            if (!force && lang == _shownLang && enabled == _shownEnabled && pause == _shownPause
                && fullscreen == _shownFullscreen && flash == _shownFlash) return;
            _shownFullscreen = fullscreen;
            _shownFlash = flash;
            _shownLang = lang;
            _shownEnabled = enabled;
            _shownPause = pause;
            _renderer.Apply(_icon, lang, enabled && pause is null && !fullscreen, flash);
            var name = lang switch
            {
                Lang.En => L("англійська"),
                Lang.Uk => L("українська"),
                Lang.Ru => L("російська"),
                _ => L("інша мова")
            };
            _icon.Text = pause is not null
                ? pause == DateTime.MaxValue
                    ? L("KeySwitcher — {0}, призупинено", name)
                    : L("KeySwitcher — {0}, призупинено до {1:HH:mm}", name, pause)
                : fullscreen
                    ? L("KeySwitcher — {0}, не виправляє: програма на весь екран", name)
                    : L("KeySwitcher — {0}, режим: {1}", name,
                        !enabled ? L("ручний") : _host.Options.SuggestOnly ? L("підказка") : L("автоматичний"));
            SetModeChecks();
        }
        catch (Exception ex)
        {
            Log.Error("оновлення іконки", ex);
        }
    }

    private void SetModeChecks()
    {
        bool auto = _host.Options.AutoSwitch, suggest = _host.Options.SuggestOnly;
        _autoItem.Checked = auto && !suggest;
        _suggestItem.Checked = auto && suggest;
        _manualItem.Checked = !auto;
        (_autoItem.Enabled, _suggestItem.Enabled, _manualItem.Enabled) = ModeItemsEnabled(_policy, _host.Settings.SuggestMode);
    }

    /// <summary>
    /// S-07: які пункти режиму доступні. Заблоковано AutoSwitch — жоден; заблоковано лише SuggestMode — ручний
    /// режим і той з двох автоматичних, що відповідає заблокованому значенню.
    /// </summary>
    internal static (bool Auto, bool Suggest, bool Manual) ModeItemsEnabled(Policy policy, bool suggestMode)
    {
        if (policy.IsLocked(nameof(AppSettings.AutoSwitch))) return (false, false, false);
        if (!policy.IsLocked(nameof(AppSettings.SuggestMode))) return (true, true, true);
        return (!suggestMode, suggestMode, true);
    }

    /// <summary>А6: показати чи сховати плашку підказки. Якщо курсор не знайдено, Tab не поглинатиметься.</summary>
    private void OnSuggestion(string? text)
    {
        try
        {
            if (text is null)
            {
                _suggestion.HideNow();
                return;
            }
            if (_host.PausedUntil is not null) _host.CancelSuggestion();
            else _suggestion.ShowFor(text, _host.CancelSuggestion);
        }
        catch (Exception ex)
        {
            _host.CancelSuggestion();
            Log.Error("плашка підказки", ex);
        }
    }

    /// <summary>Тривалість підсвічування значка після автовиправлення (Д3).</summary>
    public const int FlashMs = 700;

    /// <summary>Д3: тихий звук і (або) підсвічування значка в треї.</summary>
    private void OnAutoCorrected()
    {
        try
        {
            if (_host.Settings.SoundOnCorrection)
            {
                _sound ??= new CorrectionSound();
                _sound.Play();
            }
            if (_host.Settings.FlashIconOnCorrection)
            {
                _flashUntil = DateTime.UtcNow.AddMilliseconds(FlashMs);
                UpdateIcon(force: true);
            }
        }
        catch (Exception ex)
        {
            Log.Error("сповіщення про виправлення", ex);
        }
    }

    /// <summary>
    /// Автозапуск заблоковано адміністратором або щойно застосовано його типове значення (S-08) — привести
    /// реєстр у відповідність (settings.json сам автозапуск не вмикає).
    /// </summary>
    private void ApplyAutostartPolicy(AppSettings settings, bool defaultApplied)
    {
        if (!defaultApplied && !_policy.IsLocked(nameof(AppSettings.StartWithWindows))) return;
        if (Autostart.IsMachineWide()) return;
        try
        {
            if (settings.StartWithWindows != Autostart.IsEnabled())
            {
                Autostart.Set(settings.StartWithWindows);
                Log.Info(settings.StartWithWindows ? "автозапуск увімкнено за policy.json" : "автозапуск вимкнено за policy.json");
            }
        }
        catch (Exception ex)
        {
            Log.Error("автозапуск за policy.json", ex);
        }
    }

    // ---- Оновлення (Г6) ----

    /// <summary>Перевірити теку з оновленнями; повертає підсумок для вікна налаштувань.</summary>
    private async Task<string> CheckUpdatesAsync(string folder, bool manual)
    {
        _nextUpdateCheck = DateTime.Now + Updates.Interval;
        if (string.IsNullOrWhiteSpace(folder)) return L("Теку з оновленнями не задано");
        var current = Updates.CurrentVersion;
        UpdateCheckResult result;
        try
        {
            // S-06: File.Exists і читання на UNC-шляху — лише у фоновому потоці.
            result = await Task.Run(() => Updates.CheckFolder(folder, current));
        }
        catch (Exception ex)
        {
            Log.Error("перевірка оновлень", ex);
            result = new UpdateCheckResult(UpdateCheckOutcome.Failed, null, L("Тека з оновленнями недоступна"));
        }
        // S-10: тека недоступна (мережа ще не піднялась, VPN) — спробувати знову за годину, а не за добу.
        if (result.Outcome == UpdateCheckOutcome.Failed) _nextUpdateCheck = DateTime.Now + Updates.RetryInterval;
        if (_exiting) return result.Status;
        // S-02: нова версія є, але без sha256 (чи без MSI) — сказати один раз за сеанс, чому оновлення не буде.
        if (result.Outcome == UpdateCheckOutcome.Refused && !manual && !_refusalShown)
        {
            _refusalShown = true;
            _icon.ShowBalloonTip(10_000, L("KeySwitcher — оновлення"), result.Status, ToolTipIcon.Warning);
        }
        var found = result.Update;
        _update = found;
        _updateItem.Visible = found is not null;
        if (found is not null)
        {
            var version = found.Version.ToString(3);
            _updateItem.Text = L("Оновити до версії {0}…", version);
            // S-10: від цієї версії вже відмовились (чи переносній копії про неї вже сказали) — без сповіщення.
            if (!manual && _notifiedVersion != found.Version && _host.Settings.DeclinedUpdateVersion != version)
            {
                _notifiedVersion = found.Version;
                _icon.ShowBalloonTip(10_000, L("Є нова версія KeySwitcher"),
                    L("Версія {0} у теці оновлень. Клацніть, щоб встановити.", version), ToolTipIcon.Info);
                // Переносна копія оновлення не отримає (MSI ставить у Program Files): нагадати лише раз.
                if (!Updates.IsInstalledCopy(Environment.ProcessPath)) RememberDeclined(found.Version);
            }
            Log.Info($"доступне оновлення {version}");
        }
        return result.Status;
    }

    /// <summary>S-10: більше не нагадувати про цю версію сповіщенням (пункт меню лишається).</summary>
    private void RememberDeclined(Version version)
    {
        var text = version.ToString(3);
        if (_host.Settings.DeclinedUpdateVersion == text) return;
        _host.Settings.DeclinedUpdateVersion = text;
        SaveQuietly(_host.Settings);
    }

    private async void OfferUpdate()
    {
        if (_update is not { } update || _installing) return;
        var question = L("Встановити KeySwitcher {0}?\n\nПрограма закриється на час оновлення й запуститься знову. Windows може попросити дозволу адміністратора.",
            update.Version.ToString(3));
        if (!Updates.IsInstalledCopy(Environment.ProcessPath))
            question += "\n\n" + L("Ця копія запущена не з Program Files: оновлення встановить KeySwitcher у Program Files, а цю копію не змінить.");
        var answer = MessageBox.Show(question, L("KeySwitcher — оновлення"), MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes)
        {
            RememberDeclined(update.Version);
            return;
        }
        _installing = true;
        try
        {
            if (Updates.IsInstallInProgress())
                throw new UpdateRefusedException(L("Зараз виконується інше встановлення. Спробуйте оновитися пізніше."));
            var exe = Environment.ProcessPath;
            // S-02, S-06: копіювання з теки оновлень, SHA-256 і перевірка підпису — у фоновому потоці.
            var msi = await Task.Run(() => Updates.PrepareInstall(update, Updates.WorkDirectory, exe));
            if (_exiting) return;
            _installer = Updates.StartInstall(msi, Updates.InstallLogPath);
            WatchInstaller();
        }
        catch (Exception ex)
        {
            _installing = false;
            Log.Error("запуск оновлення", ex);
            MessageBox.Show(L("Не вдалося запустити оновлення: {0}", ex.Message), "KeySwitcher",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    /// <summary>
    /// S-04: стежити за msiexec. Почалося встановлення (користувач погодився на запит UAC) — вийти, щоб MSI
    /// замінив exe; нову версію запустить сам інсталятор (KS_RELAUNCH). msiexec завершився раніше (скасовано,
    /// помилка) — програма лишається працювати й каже, що сталося.
    /// </summary>
    private void WatchInstaller()
    {
        _installWatch?.Dispose();
        _installWatch = new System.Windows.Forms.Timer { Interval = 250 };
        _installWatch.Tick += (_, _) =>
        {
            if (_installer is not { } installer) return;
            try
            {
                if (installer.HasExited)
                {
                    _installWatch.Stop();
                    int code = installer.ExitCode;
                    installer.Dispose();
                    _installer = null;
                    _installing = false;
                    Log.Info($"оновлення: msiexec завершився з кодом {code}, програма працює далі");
                    if (Updates.DescribeExitCode(code, Updates.InstallLogPath) is { } message)
                        _icon.ShowBalloonTip(10_000, L("KeySwitcher — оновлення"), message,
                            code is 1602 or 1223 ? ToolTipIcon.Info : ToolTipIcon.Warning);
                    return;
                }
                if (Updates.IsInstallInProgress())
                {
                    _installWatch.Stop();
                    Log.Info("оновлення: встановлення почалося, програма закривається");
                    ExitThread();
                }
            }
            catch (Exception ex)
            {
                Log.Error("стеження за оновленням", ex);
            }
        };
        _installWatch.Start();
    }

    private void ShowSettings(string? page = null)
    {
        if (_settingsForm is { IsDisposed: false })
        {
            if (page is not null) _settingsForm.Navigate(page);
            if (_settingsForm.WindowState == FormWindowState.Minimized) _settingsForm.WindowState = FormWindowState.Normal;
            _settingsForm.Activate();
            return;
        }
        var current = _host.Settings.Clone();
        current.StartWithWindows = Autostart.IsEnabled();
        var info = new SettingsInfo(_host.Stats, _host.GlossaryCount, Autostart.IsMachineWide(),
            _host.RecentDecisions, _host.ResetRuleStats)
        {
            Locked = _policy.LockedKeys,
            GlossaryWords = _host.GlossaryWords,
            CheckUpdates = folder => CheckUpdatesAsync(folder, manual: true),
            SupportReport = BuildSupportReport
        };
        var form = new SettingsForm(current, _host.RussianInstalled, page, info);
        _settingsForm = form;
        void OnDecisions() => form.RefreshDiagnostics();
        _host.DecisionsChanged += OnDecisions;
        form.FormClosed += (_, _) => _host.DecisionsChanged -= OnDecisions;
        // S-11: хост змінив налаштування сам (вивчене слово, виняток після скасування, режим з меню трею) —
        // вікно оновлює свою копію, щоб наступна зміна у вікні не затерла зроблене хостом.
        _host.SettingsChanged += OnHostSettingsChanged;
        form.FormClosed += (_, _) => _host.SettingsChanged -= OnHostSettingsChanged;
        // Поки вікно відкрите, гарячі клавіші не діють: інакше їх неможливо записати в поле.
        _host.Options.HotkeysSuspended = true;
        _saveErrorShown = false;
        form.Saved += settings =>
        {
            try
            {
                _policy.Enforce(settings);
                if (!Autostart.IsMachineWide() && settings.StartWithWindows != Autostart.IsEnabled())
                    Autostart.Set(settings.StartWithWindows);
                // Діє одразу, навіть якщо на диск записати не вдасться.
                _host.ApplySettings(settings);
                UpdateIcon(force: true);
                // S-06: запис — у фоновому потоці; помилку показати один раз за відкриття вікна.
                var ui = SynchronizationContext.Current;
                _store.SaveInBackground(settings, ex =>
                {
                    if (ui is null) Log.Error("збереження налаштувань", ex);
                    else ui.Post(_ => ShowSaveError(form, ex), null);
                });
            }
            catch (Exception ex)
            {
                ShowSaveError(form, ex);
            }
        };
        form.FormClosed += (_, _) =>
        {
            _host.Options.HotkeysSuspended = false;
            _settingsForm = null;
            form.Dispose();
            Log.Info("налаштування закрито");
        };
        form.Show();
        form.Activate();
    }

    /// <summary>Передати вікну налаштувань (якщо відкрите) поточні налаштування хоста.</summary>
    private void OnHostSettingsChanged()
    {
        if (_settingsForm is not { IsDisposed: false } form) return;
        var current = _host.Settings.Clone();
        current.StartWithWindows = Autostart.IsEnabled();
        form.ApplyHostSettings(current);
    }

    private void ShowSaveError(Form form, Exception ex)
    {
        Log.Error("збереження налаштувань", ex);
        if (_saveErrorShown || form.IsDisposed) return;
        _saveErrorShown = true;
        MessageBox.Show(form, L("Не вдалося зберегти налаштування: {0}", ex.Message), "KeySwitcher",
            MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private void ToggleStartup()
    {
        if (_policy.IsLocked(nameof(AppSettings.StartWithWindows))) return;
        try
        {
            bool enable = !Autostart.IsEnabled();
            Autostart.Set(enable);
            _host.Settings.StartWithWindows = enable;
            OnHostSettingsChanged();
            Log.Info(enable ? "автозапуск увімкнено" : "автозапуск вимкнено");
            // Реєстр уже змінено; settings.json — у фоні (заборонений запис S-03 лише в журнал).
            SaveQuietly(_host.Settings);
        }
        catch (Exception ex)
        {
            Log.Error("зміна автозапуску", ex);
            MessageBox.Show(L("Не вдалося змінити автозапуск: {0}", ex.Message), "KeySwitcher",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    /// <summary>Звіт для підтримки: без слів і сніпетів, лише числа, налаштування й кінець журналу.</summary>
    private string BuildSupportReport()
    {
        Log.Flush();
        var layouts = _host.Layouts.Layouts.Keys.Select(l => l.Code()).OrderBy(c => c, StringComparer.Ordinal).ToList();
        var input = new SupportReportInput(
            Application.ProductVersion,
            Environment.ProcessPath ?? string.Empty,
            _host.Settings.Clone(),
            _policy.LockedKeys,
            _host.Stats,
            _host.RecentDecisions(),
            layouts,
            _host.GlossaryCount,
            _host.SnippetSettings.Items.Count,
            SupportReport.ReadLogTail());
        return SupportReport.Build(input, DateTime.Now);
    }

    private static void OpenLogFolder()
    {
        try
        {
            Directory.CreateDirectory(Log.Directory);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + Log.Directory + "\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error("відкриття теки журналу", ex);
        }
    }

    /// <summary>Фатальна помилка: зняти хуки й прибрати іконку (процес завершується).</summary>
    public void ShutdownForCrash()
    {
        try { _host.Stop(); } catch { }
        try { _icon.Visible = false; } catch { }
    }

    protected override void ExitThreadCore()
    {
        if (!_exiting)
        {
            _exiting = true;
            _timer.Stop();
            _updateTimer.Stop();
            _updateTimer.Dispose();
            _installWatch?.Dispose();
            _installer?.Dispose();
            _host.Dispose();
            _icon.Visible = false;
            _icon.Dispose();
            _renderer.Dispose();
            _indicator.Dispose();
            _suggestion.Dispose();
            _sound?.Dispose();
        }
        base.ExitThreadCore();
    }
}
