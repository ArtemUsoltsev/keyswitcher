using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Text.Json;
using KeySwitcher.Core;
using KeySwitcher.Native;
using KeySwitcher.Settings;
using KeySwitcher.UI.Fluent;
using Microsoft.Win32;
using static KeySwitcher.Infrastructure.Loc;

namespace KeySwitcher.UI;

/// <summary>
/// Вікно налаштувань у стилі Параметрів Windows 11: навігація ліворуч, картки праворуч,
/// зміни застосовуються одразу (без кнопки «Зберегти»).
/// </summary>
/// <summary>Відомості для вікна налаштувань, яких немає в AppSettings.</summary>
/// <param name="RecentDecisions">Останні рішення ядра (Е11); null — сторінка показує порожній список.</param>
/// <param name="ResetRuleStats">Обнулити статистику за правилами (Ж18).</param>
internal sealed record SettingsInfo(Stats Stats, int GlossaryCount, bool MachineAutostart,
    Func<IReadOnlyList<DecisionEntry>>? RecentDecisions = null, Action? ResetRuleStats = null)
{
    public static readonly SettingsInfo Empty = new(new Stats(), 0, false);

    /// <summary>Параметри, заблоковані адміністратором (policy.json).</summary>
    public IReadOnlySet<string> Locked { get; init; } = new HashSet<string>();

    /// <summary>Слова корпоративного глосарію (для експорту).</summary>
    public IReadOnlySet<string> GlossaryWords { get; init; } = new HashSet<string>();

    /// <summary>Перевірити теку з оновленнями; повертає підсумок для показу.</summary>
    public Func<string, Task<string>>? CheckUpdates { get; init; }

    /// <summary>Текст звіту для підтримки (без слів і сніпетів); null — кнопка неактивна.</summary>
    public Func<string>? SupportReport { get; init; }
}

internal sealed partial class SettingsForm : Form
{
    public const string PageGeneral = "general";
    public const string PageLanguages = "languages";
    public const string PageHotkeys = "hotkeys";
    public const string PageExclusions = "exclusions";
    public const string PageDiagnostics = "diagnostics";
    public const string PageSnippets = "snippets";
    public const string PageAbout = "about";

    private const int MinLogicalWidth = 760, MinLogicalHeight = 480;

    private static (string Key, string Title, string Glyph)[] Pages => new[]
    {
        (PageGeneral, L("Загальні"), Glyph.Settings),
        (PageLanguages, L("Мови"), Glyph.Globe),
        (PageHotkeys, L("Гарячі клавіші"), Glyph.Keyboard),
        (PageExclusions, L("Словник і винятки"), Glyph.Dictionary),
        (PageSnippets, L("Сніпети"), Glyph.Text),
        (PageDiagnostics, L("Діагностика"), Glyph.Diagnostic),
        (PageTransfer, L("Перенесення й оновлення"), Glyph.Update),
        (PageAbout, L("Про програму"), Glyph.Info)
    };

    private TableCard? _recentTable, _rulesTable;

    private AppSettings _settings;
    private readonly bool _russianInstalled;
    private readonly SettingsInfo _info;
    private string _page;
    private bool _loading;

    private readonly Panel _nav = new() { Dock = DockStyle.Left };
    private readonly Panel _content = new() { Dock = DockStyle.Fill };
    private readonly List<NavItem> _navItems = new();

    // Елементи керування, з яких збираються налаштування.
    private Segmented _mode = null!;
    private SettingRow _modeRow = null!;
    private ToggleSwitch _startup = null!;
    private Segmented _minLen = null!;
    private Segmented _primary = null!;
    private ToggleSwitch _ru = null!;
    private HotkeyBox _hkWord = null!, _hkSelection = null!, _hkToggle = null!;
    private ToggleSwitch _doubleShift = null!;
    private ToggleSwitch _fixCaps = null!;
    private ToggleSwitch _indicator = null!;
    private Segmented _uiLanguage = null!;
    private ToggleSwitch _ctrlLayout = null!;
    private SettingRow _ctrlLayoutRow = null!;
    private HotkeyBox _hkTranslit = null!, _hkCase = null!, _hkPhrase = null!;
    private ToggleSwitch _twoCaps = null!, _capsLayout = null!, _sound = null!, _flash = null!;
    private HotkeyBox _hkClipboard = null!;
    private ToggleSwitch _fixEnter = null!, _fixEnterSingle = null!, _backspaceUndo = null!, _fullscreen = null!, _preceding = null!;
    private ListCard _words = null!, _processes = null!, _learned = null!;

    /// <summary>Поля гарячих клавіш поточної сторінки й їхні рядки (для помилки поруч із полем).</summary>
    private readonly Dictionary<string, HotkeyBox> _hotkeyBoxes = new();
    private readonly Dictionary<string, SettingRow> _hotkeyRows = new();

    /// <summary>Редактор сніпета на відкритій сторінці й незбережений текст, коли сторінку закрито чи перебудовано.</summary>
    private SnippetsPage.Editor? _snippetEditor;
    private SnippetsPage.Draft? _snippetDraft;

    /// <summary>Зміни, що пройшли перевірку (застосовуються одразу).</summary>
    public event Action<AppSettings>? Saved;

    public SettingsForm(AppSettings settings, bool russianInstalled, string? page = null, SettingsInfo? info = null)
    {
        _settings = settings;
        _russianInstalled = russianInstalled;
        _info = info ?? SettingsInfo.Empty;
        _page = Pages.Any(p => p.Key == page) ? page! : PageGeneral;

        Text = L("KeySwitcher — налаштування");
        Name = "SettingsForm";
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = true;
        KeyPreview = true;
        Size = new Size(LogicalToDeviceUnits(940), LogicalToDeviceUnits(640));
        MinimumSize = new Size(LogicalToDeviceUnits(MinLogicalWidth), LogicalToDeviceUnits(MinLogicalHeight));
        Icon = AppLogo.CreateWindowIcon();

        BuildUi();
        SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;
    }

    /// <summary>Налаштування, які зараз показує вікно (для тестів).</summary>
    internal AppSettings Current => _settings.Clone();

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyWindowChrome(Handle, Theme.Current.IsDark);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing && HasUnsavedSnippet &&
            MessageBox.Show(this, L("Сніпет не збережено: набраний текст буде втрачено. Закрити вікно?"), "KeySwitcher",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
        {
            e.Cancel = true;
            if (_page != PageSnippets) ShowPage(PageSnippets);
            return;
        }
        // Тека оновлень зберігається, коли поле втрачає фокус; при закритті вікна цього може не статися.
        if (!e.Cancel) Changed();
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
        var icon = Icon;
        Icon = null;
        icon?.Dispose();
        base.OnFormClosed(e);
    }

    private void OnSystemPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is not (UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.Accessibility)) return;
        if (IsDisposed || !IsHandleCreated) return;
        BeginInvoke(() =>
        {
            if (IsDisposed) return;
            Theme.Refresh();
            Theme.ApplyWindowChrome(Handle, Theme.Current.IsDark);
            RebuildPreservingState();
        });
    }

    /// <summary>Per-Monitor V2: вікно перейшло на монітор з іншим масштабом — перебудувати з новими розмірами.</summary>
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        MinimumSize = new Size(LogicalToDeviceUnits(MinLogicalWidth), LogicalToDeviceUnits(MinLogicalHeight));
        if (IsHandleCreated) BeginInvoke(() => { if (!IsDisposed) RebuildPreservingState(); });
    }

    // ---- Побудова ----

    /// <summary>
    /// Перебудувати вікно (зміна теми, масштабу), зберігши сторінку, прокрутку, набраний текст сніпета
    /// й незбережений текст у полях додавання списків.
    /// </summary>
    internal void RebuildPreservingState()
    {
        Changed();
        var page = _content.Controls.OfType<PagePanel>().FirstOrDefault();
        int scroll = page is null ? 0 : -page.AutoScrollPosition.Y;
        var inputs = page is null
            ? new Dictionary<string, string>()
            : Descendants(page).OfType<ListCard>().Where(l => l.InputText.Length > 0).ToDictionary(l => l.Name, l => l.InputText);

        BuildUi();

        page = _content.Controls.OfType<PagePanel>().FirstOrDefault();
        if (page is null) return;
        foreach (var list in Descendants(page).OfType<ListCard>())
            if (inputs.TryGetValue(list.Name, out var text)) list.InputText = text;
        page.AutoScrollPosition = new Point(0, scroll);
    }

    private void BuildUi()
    {
        SuspendLayout();
        var t = Theme.Current;
        BackColor = t.Window;
        ForeColor = t.Text;
        Font = t.Body;
        Controls.Clear();
        // Старі елементи звільняються (U-04): інакше кожна зміна теми лишала б цілий набір вікон.
        foreach (var old in _nav.Controls.Cast<Control>().ToList()) old.Dispose();
        _nav.Controls.Clear();
        _navItems.Clear();

        _nav.BackColor = t.Nav;
        _nav.Width = LogicalToDeviceUnits(270);
        _nav.Padding = new Padding(LogicalToDeviceUnits(12), LogicalToDeviceUnits(16), LogicalToDeviceUnits(12), LogicalToDeviceUnits(12));
        _content.BackColor = t.Window;

        BuildNav();
        Controls.Add(_content);
        Controls.Add(_nav);
        ShowPage(_page);
        ResumeLayout(true);
    }

    private void BuildNav()
    {
        var header = new NavHeader { Dock = DockStyle.Top, Height = LogicalToDeviceUnits(64) };
        var list = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Current.Nav };
        int y = 0;
        foreach (var (key, title, glyph) in Pages)
        {
            var item = new NavItem(title, glyph) { Tag = key, Name = "Nav_" + key };
            item.SetBounds(0, y, LogicalToDeviceUnits(246), item.Height);
            item.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            item.Click += (_, _) => ShowPage(key);
            list.Controls.Add(item);
            _navItems.Add(item);
            y += item.Height + LogicalToDeviceUnits(2);
        }
        _nav.Controls.Add(list);
        _nav.Controls.Add(header);
    }

    /// <summary>Нове рішення ядра: оновити таблиці сторінки «Діагностика», якщо вона відкрита (UI-потік).</summary>
    public void RefreshDiagnostics()
    {
        if (_page != PageDiagnostics) return;
        if (_recentTable is { IsDisposed: false } recent)
            recent.SetRows(DiagnosticsPage.RecentRows(_info.RecentDecisions?.Invoke() ?? Array.Empty<DecisionEntry>()));
        if (_rulesTable is { IsDisposed: false } rules)
            rules.SetRows(DiagnosticsPage.RuleRows(_info.Stats));
    }

    /// <summary>Відкрити сторінку (з меню трею, коли вікно вже відкрите).</summary>
    public void Navigate(string key)
    {
        if (Pages.Any(p => p.Key == key) && key != _page) ShowPage(key);
    }

    private void ShowPage(string key)
    {
        SaveSnippetDraft();
        _page = key;
        foreach (var item in _navItems) item.Selected = (string)item.Tag! == key;
        _content.SuspendLayout();
        foreach (var c in _content.Controls.Cast<Control>().ToList()) c.Dispose();
        _content.Controls.Clear();
        _hotkeyBoxes.Clear();
        _hotkeyRows.Clear();

        var page = new PagePanel { Dock = DockStyle.Fill, Name = "Page_" + key };
        var title = Pages.First(p => p.Key == key).Title;
        page.Add(new Paragraph(title, secondary: false, font: th => th.Title), 0);
        _loading = true;
        switch (key)
        {
            case PageGeneral: BuildGeneral(page); break;
            case PageLanguages: BuildLanguages(page); break;
            case PageHotkeys: BuildHotkeys(page); break;
            case PageExclusions: BuildExclusions(page); break;
            case PageDiagnostics:
                (_rulesTable, _recentTable) = DiagnosticsPage.Build(page, _info.Stats,
                    _info.RecentDecisions?.Invoke() ?? Array.Empty<DecisionEntry>(), _info.ResetRuleStats,
                    _info.SupportReport is null ? null : SaveSupportReport);
                break;
            case PageSnippets:
                _snippetEditor = SnippetsPage.Build(page, draft: _snippetDraft);
                _snippetDraft = null;
                break;
            case PageAbout: AboutPage.Build(page, _info.Stats); break;
            case PageTransfer: BuildTransfer(page); break;
        }
        ApplyLocks(page);
        _loading = false;
        _content.Controls.Add(page);
        _content.ResumeLayout(true);
    }

    // ---- Незбережений сніпет ----

    private void SaveSnippetDraft()
    {
        if (_snippetEditor is { IsDisposed: false } editor) _snippetDraft = editor.CurrentDraft;
        _snippetEditor = null;
    }

    /// <summary>У редакторі сніпета набрано текст, який ще не додано.</summary>
    internal bool HasUnsavedSnippet =>
        (_snippetEditor is { IsDisposed: false } editor ? editor.CurrentDraft : _snippetDraft) is not null;

    private void BuildGeneral(PagePanel page)
    {
        page.Add(new SectionHeader(L("Режим роботи")), 12);
        _mode = new Segmented(L("Авто"), L("Підказка"), L("Ручний")) { Name = "Mode", SelectedIndex = ModeIndex(_settings) };
        _modeRow = page.Add(new SettingRow(Glyph.Auto, L("Режим"), ModeDescription(_mode.SelectedIndex), _mode));
        _mode.SelectedChanged += (_, _) =>
        {
            _modeRow.Description = ModeDescription(_mode.SelectedIndex);
            Changed();
        };

        _startup = new ToggleSwitch
        {
            Name = "StartWithWindows",
            Checked = _settings.StartWithWindows || _info.MachineAutostart,
            Enabled = !_info.MachineAutostart
        };
        _startup.CheckedChanged += (_, _) => Changed();
        page.Add(new SettingRow(Glyph.Power, L("Запускати разом з Windows"),
            _info.MachineAutostart
                ? L("Увімкнено для всіх користувачів цього комп'ютера (задано під час встановлення)")
                : L("KeySwitcher з'являтиметься в треї після входу в систему"), _startup));

        _indicator = new ToggleSwitch { Name = "ShowLayoutIndicator", Checked = _settings.ShowLayoutIndicator };
        _indicator.CheckedChanged += (_, _) => Changed();
        page.Add(new SettingRow(Glyph.View, L("Показувати мову біля курсора"),
            L("Після перемикання розкладки біля текстового курсора на мить з'являється EN, UA чи RU"), _indicator));

        _uiLanguage = new Segmented(L("Авто"), "Українська", "English") // без перекладу
        {
            Name = nameof(AppSettings.UiLanguage),
            SelectedIndex = UiLanguageIndex(_settings.UiLanguage)
        };
        _uiLanguage.SelectedChanged += (_, _) => Changed();
        page.Add(new SettingRow(Glyph.Language, L("Мова інтерфейсу"),
            L("Авто — за мовою Windows. Зміниться після перезапуску KeySwitcher"), _uiLanguage));

        page.Add(new SectionHeader(L("Розпізнавання")), 12);
        _minLen = new Segmented("2", "3", "4", "5") { Name = "MinWordLength", SelectedIndex = Math.Clamp(_settings.MinWordLength, 2, 5) - 2 };
        _minLen.SelectedChanged += (_, _) => Changed();
        page.Add(new SettingRow(Glyph.Ruler, L("Мінімальна довжина слова"),
            L("Коротші слова не виправляються автоматично"), _minLen));

        _fixCaps = new ToggleSwitch { Name = "FixCapsLock", Checked = _settings.FixCapsLock };
        _fixCaps.CheckedChanged += (_, _) => Changed();
        page.Add(new SettingRow(Glyph.Font, L("Виправляти випадковий CapsLock"),
            L("пРИВІТ стає Привіт, а CapsLock вимикається. Слова повністю великими літерами не змінюються"), _fixCaps));

        _twoCaps = new ToggleSwitch { Name = "FixTwoCapitals", Checked = _settings.FixTwoCapitals };
        _twoCaps.CheckedChanged += (_, _) => Changed();
        page.Add(new SettingRow(Glyph.Font, L("Виправляти дві великі на початку слова"),
            L("ПРивіт стає Привіт, якщо Shift відпущено запізно. Абревіатури на кшталт IT чи PDF не змінюються"), _twoCaps));

        _fixEnter = new ToggleSwitch { Name = "FixBeforeEnter", Checked = _settings.FixBeforeEnter };
        _fixEnterSingle = new ToggleSwitch
        {
            Name = "FixSingleWordBeforeEnter",
            Checked = _settings.FixSingleWordBeforeEnter,
            Enabled = _settings.FixBeforeEnter
        };
        _fixEnter.CheckedChanged += (_, _) =>
        {
            _fixEnterSingle.Enabled = _fixEnter.Checked && !IsLocked(nameof(AppSettings.FixSingleWordBeforeEnter));
            Changed();
        };
        _fixEnterSingle.CheckedChanged += (_, _) => Changed();
        page.Add(new SettingRow(Glyph.Swap, L("Виправляти останнє слово перед Enter і Tab"),
            L("Діє, коли перед цим словом у рядку вже були інші слова: повідомлення в чаті, рядок у документі"), _fixEnter));
        page.Add(new SettingRow(Glyph.Shift, L("Також єдине слово перед Enter і Tab"),
            L("Обережно: так набирають паролі. Якщо програма не позначає своє поле як пароль, він може змінитися"), _fixEnterSingle));

        _preceding = new ToggleSwitch { Name = "FixPrecedingWords", Checked = _settings.FixPrecedingWords };
        _preceding.CheckedChanged += (_, _) => Changed();
        page.Add(new SettingRow(Glyph.Swap, L("Виправляти попередні короткі слова"),
            L("Коли слово виправлено, разом із ним виправляються й короткі слова перед ним: «z yt pyf» стане «я не знаю»"), _preceding));

        _backspaceUndo = new ToggleSwitch { Name = "BackspaceUndo", Checked = _settings.BackspaceUndo };
        _backspaceUndo.CheckedChanged += (_, _) => Changed();
        page.Add(new SettingRow(Glyph.Clear, L("Backspace скасовує виправлення"),
            L("Одразу після автовиправлення Backspace повертає слово, як було набрано"), _backspaceUndo));

        _fullscreen = new ToggleSwitch { Name = "PauseInFullscreen", Checked = _settings.PauseInFullscreen };
        _fullscreen.CheckedChanged += (_, _) => Changed();
        page.Add(new SettingRow(Glyph.View, L("Не виправляти на весь екран"),
            L("В іграх, під час показу слайдів і в режимі презентації автовиправлення вимикається саме"), _fullscreen));

        _primary = new Segmented(L("Українська"), L("Російська"))
        {
            Name = "PrimaryCyrillic",
            SelectedIndex = _settings.PrimaryCyrillic == "ru" ? 1 : 0,
            Enabled = _settings.RussianEnabled && _russianInstalled
        };
        _primary.SelectedChanged += (_, _) => Changed();
        page.Add(new SettingRow(Glyph.Language, L("Основна кирилична мова"),
            _primary.Enabled
                ? L("Куди перемикати слово, яке підходить і українською, і російською")
                : L("Діє, коли увімкнено російську (сторінка «Мови»)"), _primary));

        page.Add(new SectionHeader(L("Сповіщення про виправлення")), 12);
        _sound = new ToggleSwitch { Name = "SoundOnCorrection", Checked = _settings.SoundOnCorrection };
        _sound.CheckedChanged += (_, _) => Changed();
        page.Add(new SettingRow(Glyph.Volume, L("Тихий звук"),
            L("Короткий негучний сигнал, коли слово виправлено автоматично"), _sound));
        _flash = new ToggleSwitch { Name = "FlashIconOnCorrection", Checked = _settings.FlashIconOnCorrection };
        _flash.CheckedChanged += (_, _) => Changed();
        page.Add(new SettingRow(Glyph.View, L("Підсвічувати значок у треї"),
            L("Значок мови на мить отримує зелену рамку, коли слово виправлено автоматично"), _flash));
    }

    internal static int ModeIndex(AppSettings s) => !s.AutoSwitch ? 2 : s.SuggestMode ? 1 : 0;

    private static int UiLanguageIndex(string? value) => value switch { Ukrainian => 1, English => 2, _ => 0 };

    private static readonly string[] UiLanguageValues = { Auto, Ukrainian, English };

    private static string ModeDescription(int mode) => mode switch
    {
        0 => L("Слово, набране не в тій розкладці, виправляється саме після пробілу"),
        1 => L("Біля курсора з'являється підказка, Tab її приймає"),
        _ => L("Нічого не змінюється само — лише за гарячими клавішами")
    };

    private void BuildLanguages(PagePanel page)
    {
        page.Add(new Paragraph(L("Між якими мовами перемикати слова. Розкладки мають бути додані у Windows: Параметри → Час і мова → Мова та регіон.")), 4);
        page.Add(new SectionHeader(L("Мови")), 8);
        page.Add(new SettingRow(Glyph.Language, L("Англійська"), L("Обов'язкова"),
            new ToggleSwitch { Checked = true, Enabled = false }));
        page.Add(new SettingRow(Glyph.Language, L("Українська"), L("Обов'язкова"),
            new ToggleSwitch { Checked = true, Enabled = false }));
        _ru = new ToggleSwitch { Name = "RussianEnabled", Checked = _settings.RussianEnabled && _russianInstalled, Enabled = _russianInstalled };
        _ru.CheckedChanged += (_, _) => Changed();
        page.Add(new SettingRow(Glyph.Language, L("Російська"),
            _russianInstalled ? L("Додатково до англійської та української") : L("Російська розкладка не встановлена у Windows"), _ru));
        BuildProcessLanguages(page);
    }

    private void BuildHotkeys(PagePanel page)
    {
        page.Add(new Paragraph(L("Клацніть у поле й натисніть потрібну комбінацію, наприклад Ctrl+Shift+Q. Клавіші, що друкують текст, можна використати лише з Ctrl або Alt. Поки відкрите це вікно, гарячі клавіші KeySwitcher не діють.")), 4);
        page.Add(new SectionHeader(L("Дії")), 8);
        _hkWord = HotkeyRow(page, Glyph.Swap, L("Перетворити останнє слово"),
            L("Також скасовує щойно зроблене автовиправлення"), "HotkeyConvertWord", _settings.HotkeyConvertWord);
        _hkPhrase = HotkeyRow(page, Glyph.Swap, L("Перетворити всю фразу"),
            L("Усі щойно набрані поспіль слова не в тій розкладці, а не лише останнє"), "HotkeyConvertPhrase", _settings.HotkeyConvertPhrase);
        _hkSelection = HotkeyRow(page, Glyph.Selection, L("Перетворити виділений текст"),
            L("Виділіть текст у будь-якій програмі й натисніть комбінацію"), "HotkeyConvertSelection", _settings.HotkeyConvertSelection);
        _hkToggle = HotkeyRow(page, Glyph.Sync, L("Перемкнути режим"),
            L("Автоматичний (або підказка) ↔ ручний"), "HotkeyToggleAuto", _settings.HotkeyToggleAuto);
        _hkTranslit = HotkeyRow(page, Glyph.Characters, L("Транслітерувати виділене"),
            L("Кирилиця латиницею за правилами КМУ 2010: Шевченко Олександр → Shevchenko Oleksandr"),
            "HotkeyTransliterate", _settings.HotkeyTransliterate);
        _hkCase = HotkeyRow(page, Glyph.Font, L("Змінити регістр виділеного"),
            L("Повторні натискання: малі → ВЕЛИКІ → Як у реченні"), "HotkeyChangeCase", _settings.HotkeyChangeCase);
        _hkClipboard = HotkeyRow(page, Glyph.Selection, L("Перетворити буфер обміну"),
            L("Скопійований текст перетворюється на іншу розкладку й лишається в буфері"),
            "HotkeyConvertClipboard", _settings.HotkeyConvertClipboard);

        page.Add(new SectionHeader(L("Мова однією клавішею")), 12);
        _ctrlLayout = new ToggleSwitch { Name = "CtrlSwitchesLayout", Checked = _settings.CtrlSwitchesLayout };
        _ctrlLayout.CheckedChanged += (_, _) =>
        {
            ClearHotkeyErrors();
            Changed();
        };
        _ctrlLayoutRow = page.Add(new SettingRow(Glyph.Keyboard, L("Лівий Ctrl — англійська, правий Ctrl — кирилиця"),
            L("Окреме натискання Ctrl одразу вмикає потрібну мову, а не наступну по колу"), _ctrlLayout));
        _capsLayout = new ToggleSwitch { Name = "CapsLockSwitchesLayout", Checked = _settings.CapsLockSwitchesLayout };
        _capsLayout.CheckedChanged += (_, _) => Changed();
        page.Add(new SettingRow(Glyph.Keyboard, L("CapsLock перемикає мову"),
            L("Натискання CapsLock вмикає наступну мову. Великі літери — Shift+CapsLock"), _capsLayout));

        page.Add(new SectionHeader(L("Без клавіші Pause")), 12);
        _doubleShift = new ToggleSwitch { Name = "DoubleShiftConvert", Checked = _settings.DoubleShiftConvert };
        _doubleShift.CheckedChanged += (_, _) => Changed();
        page.Add(new SettingRow(Glyph.Shift, L("Подвійний Shift"),
            L("Два швидкі натискання Shift перетворюють останнє слово — зручно на ноутбуках без Pause"), _doubleShift));
    }

    private HotkeyBox HotkeyRow(PagePanel page, string glyph, string title, string description, string name, string value)
    {
        var box = new HotkeyBox { Name = name, Value = Hotkey.Parse(value), AccessibleName = title };
        var clear = new FluentButton(string.Empty, glyph: Glyph.Clear) { Name = name + "Clear", AccessibleName = L("Очистити: {0}", title) };
        var pair = new Panel { BackColor = Theme.Current.Card, Size = new Size(box.Width + clear.Width + LogicalToDeviceUnits(8), box.Height) };
        box.Location = Point.Empty;
        clear.Location = new Point(box.Width + LogicalToDeviceUnits(8), 0);
        pair.Controls.Add(box);
        pair.Controls.Add(clear);
        box.ValueChanged += () =>
        {
            ClearHotkeyErrors();
            Changed();
        };
        clear.Click += (_, _) =>
        {
            box.Value = Hotkey.None;
            ClearHotkeyErrors();
            Changed();
        };
        var row = page.Add(new SettingRow(glyph, title, description, pair));
        _hotkeyBoxes[name] = box;
        _hotkeyRows[name] = row;
        return box;
    }

    private void BuildExclusions(PagePanel page)
    {
        page.Add(new SectionHeader(L("Мої слова")), 8);
        page.Add(new Paragraph(L("Назви, прізвища, терміни, яких немає в словнику. Набрані правильно — не змінюються, набрані не в тій розкладці — виправляються. Слово потрапляє сюди й саме, якщо ви двічі перетворили його гарячою клавішею.") +
                               (_info.GlossaryCount > 0
                                   ? " " + L("Крім того, діє корпоративний глосарій: {0}.", Plural(_info.GlossaryCount, L("слово"), L("слова"), L("слів")))
                                   : string.Empty)), 0);
        _learned = page.Add(new ListCard(L("Слово, наприклад ДТЕК"), _settings.LearnedWords,
            TextNormalizer.NormalizeExclusion, (L("Вставити список"), ListCard.ClipboardText), Glyph.Paste) { Name = "LearnedWords" }, 8);
        _learned.Changed += Changed;
        page.Add(AboutPage.GuideRow(L("Слова компанії за допомогою Copilot"),
            L("Microsoft 365 Copilot може сам зібрати абревіатури й терміни з ваших робочих документів. Готовий промпт і порядок дій — в інструкції, розділ «Словник компанії».")), 8);

        page.Add(new SectionHeader(L("Не виправляти")), 16);
        page.Add(new Paragraph(L("Ці слова ніколи не виправляються автоматично. Сюди також потрапляє слово, автовиправлення якого ви скасували.")), 0);
        _words = page.Add(new ListCard(L("Слово, яке не чіпати"), _settings.ExcludedWords,
            TextNormalizer.NormalizeExclusion, (L("Вставити список"), ListCard.ClipboardText), Glyph.Paste) { Name = "ExcludedWords" }, 8);
        _words.Changed += Changed;

        page.Add(new SectionHeader(L("Програми")), 16);
        page.Add(new Paragraph(L("У цих програмах автоматичне виправлення вимкнене (гарячі клавіші працюють).")), 0);
        _processes = page.Add(new ListCard(L("Назва процесу, наприклад code.exe"), _settings.ExcludedProcesses, NormalizeProcess,
            (L("Вибрати з відкритих…"), () => ProcessPicker.Pick(this))) { Name = "ExcludedProcesses" }, 8);
        _processes.Changed += Changed;
    }

    /// <summary>1 слово, 2 слова, 5 слів.</summary>
    public static string Plural(long n, string one, string few, string many)
    {
        if (IsEnglish)
            return n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " " + (n == 1 ? one : many);
        long mod100 = n % 100, mod10 = n % 10;
        var word = mod100 is >= 11 and <= 14 ? many : mod10 == 1 ? one : mod10 is >= 2 and <= 4 ? few : many;
        var number = n.ToString("N0", new System.Globalization.CultureInfo("uk-UA")).Replace(' ', ' ').Replace(' ', ' ');
        return number + " " + word;
    }

    private static string NormalizeProcess(string name)
    {
        name = name.Trim();
        if (name.Length > 0 && !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name += ".exe";
        return name;
    }

    // ---- Застосування змін ----

    /// <summary>
    /// Значення читається лише з живого й увімкненого елемента (U-10): вимкнений перемикач (немає російської
    /// розкладки, вимкнена батьківська опція, блокування адміністратора) не змінює збереженого значення.
    /// </summary>
    private static bool Readable(Control? c) => c is { IsDisposed: false, Enabled: true };

    internal AppSettings Collect()
    {
        var s = _settings.Clone();
        if (Readable(_mode))
        {
            s.AutoSwitch = _mode.SelectedIndex != 2;
            s.SuggestMode = _mode.SelectedIndex == 1;
        }
        if (Readable(_startup)) s.StartWithWindows = _startup.Checked;
        if (Readable(_minLen)) s.MinWordLength = _minLen.SelectedIndex + 2;
        if (Readable(_ru)) s.RussianEnabled = _ru.Checked;
        if (Readable(_primary)) s.PrimaryCyrillic = _primary.SelectedIndex == 1 ? "ru" : "uk";
        if (Readable(_hkWord)) s.HotkeyConvertWord = _hkWord.Value.ToString();
        if (Readable(_hkSelection)) s.HotkeyConvertSelection = _hkSelection.Value.ToString();
        if (Readable(_hkToggle)) s.HotkeyToggleAuto = _hkToggle.Value.ToString();
        if (Readable(_hkTranslit)) s.HotkeyTransliterate = _hkTranslit.Value.ToString();
        if (Readable(_hkCase)) s.HotkeyChangeCase = _hkCase.Value.ToString();
        if (Readable(_hkPhrase)) s.HotkeyConvertPhrase = _hkPhrase.Value.ToString();
        if (Readable(_hkClipboard)) s.HotkeyConvertClipboard = _hkClipboard.Value.ToString();
        if (Readable(_doubleShift)) s.DoubleShiftConvert = _doubleShift.Checked;
        if (Readable(_ctrlLayout)) s.CtrlSwitchesLayout = _ctrlLayout.Checked;
        if (Readable(_capsLayout)) s.CapsLockSwitchesLayout = _capsLayout.Checked;
        if (Readable(_twoCaps)) s.FixTwoCapitals = _twoCaps.Checked;
        if (Readable(_sound)) s.SoundOnCorrection = _sound.Checked;
        if (Readable(_flash)) s.FlashIconOnCorrection = _flash.Checked;
        if (Readable(_fixCaps)) s.FixCapsLock = _fixCaps.Checked;
        if (Readable(_indicator)) s.ShowLayoutIndicator = _indicator.Checked;
        if (Readable(_uiLanguage)) s.UiLanguage = UiLanguageValues[Math.Clamp(_uiLanguage.SelectedIndex, 0, UiLanguageValues.Length - 1)];
        if (Readable(_fixEnter)) s.FixBeforeEnter = _fixEnter.Checked;
        if (Readable(_fixEnterSingle)) s.FixSingleWordBeforeEnter = _fixEnterSingle.Checked;
        if (Readable(_backspaceUndo)) s.BackspaceUndo = _backspaceUndo.Checked;
        if (Readable(_preceding)) s.FixPrecedingWords = _preceding.Checked;
        if (Readable(_fullscreen)) s.PauseInFullscreen = _fullscreen.Checked;
        if (_learned is { IsDisposed: false, ReadOnly: false }) s.LearnedWords = _learned.Items.ToList();
        if (_words is { IsDisposed: false, ReadOnly: false }) s.ExcludedWords = _words.Items.ToList();
        if (_processes is { IsDisposed: false, ReadOnly: false }) s.ExcludedProcesses = _processes.Items.ToList();
        if (!s.RussianEnabled) s.PrimaryCyrillic = "uk";
        CollectEnterprise(s);
        return s;
    }

    private void Changed()
    {
        if (_loading || IsDisposed) return;
        var result = HotkeyGuard.Resolve(_settings, Collect());
        if (result.Error is not null) RejectHotkeys(result.Error, result.Rejected);
        var s = result.Settings;
        s.Sanitize();
        if (SameAs(s, _settings)) return;
        _settings = s;
        Saved?.Invoke(s.Clone());
    }

    private static bool SameAs(AppSettings a, AppSettings b) =>
        JsonSerializer.Serialize(a) == JsonSerializer.Serialize(b);

    /// <summary>
    /// U-02: хибна комбінація не приймається — поле повертає попереднє значення, а пояснення з'являється
    /// в рядку цього поля (там, куди користувач щойно дивився), а не внизу сторінки.
    /// </summary>
    private void RejectHotkeys(string error, IReadOnlyList<string> rejected)
    {
        _loading = true;
        try
        {
            foreach (var name in rejected)
            {
                if (_hotkeyBoxes.TryGetValue(name, out var box) && !box.IsDisposed)
                    box.Value = Hotkey.Parse(HotkeyGuard.Hotkeys.First(h => h.Name == name).Get(_settings));
                else if (name == nameof(AppSettings.CtrlSwitchesLayout) && _ctrlLayout is { IsDisposed: false })
                    _ctrlLayout.Checked = _settings.CtrlSwitchesLayout;
            }
        }
        finally
        {
            _loading = false;
        }

        SettingRow? row = null;
        foreach (var name in rejected)
        {
            if (_hotkeyRows.TryGetValue(name, out var r) && !r.IsDisposed) { row = r; break; }
            if (name == nameof(AppSettings.CtrlSwitchesLayout) && _ctrlLayoutRow is { IsDisposed: false }) { row = _ctrlLayoutRow; break; }
        }
        row ??= _hotkeyRows.Values.FirstOrDefault(r => !r.IsDisposed);
        if (row is null) return;
        row.Error = rejected.Count > 0 ? L("{0} Попереднє значення залишено.", error) : error;
        if (row.Parent is PagePanel page) page.ScrollControlIntoView(row);
    }

    private void ClearHotkeyErrors()
    {
        foreach (var row in _hotkeyRows.Values.Where(r => !r.IsDisposed)) row.Error = string.Empty;
        if (_ctrlLayoutRow is { IsDisposed: false }) _ctrlLayoutRow.Error = string.Empty;
    }

    /// <summary>Текст помилки гарячих клавіш на сторінці (для тестів).</summary>
    internal string HotkeyErrorText =>
        string.Join(" ", _hotkeyRows.Values.Append(_ctrlLayoutRow).Where(r => r is { IsDisposed: false } && r.Error.Length > 0).Select(r => r.Error));

    /// <summary>
    /// S-11: хост змінив налаштування, поки вікно відкрите (вивчене слово, виняток після скасування, режим з меню).
    /// Копія вікна оновлюється, а елементи — лише ті, чиє значення справді змінилося: незбережений набір
    /// (текст у полях додавання, комбінація, що записується) не чіпається.
    /// </summary>
    public void ApplyHostSettings(AppSettings fromHost)
    {
        if (IsDisposed) return;
        var old = _settings;
        var next = fromHost.Clone();
        _settings = next;
        _loading = true;
        try
        {
            if (_mode is { IsDisposed: false } && ModeIndex(old) != ModeIndex(next))
            {
                _mode.SelectedIndex = ModeIndex(next);
                _modeRow.Description = ModeDescription(_mode.SelectedIndex);
            }
            Sync(_startup, old.StartWithWindows || _info.MachineAutostart, next.StartWithWindows || _info.MachineAutostart);
            Sync(_indicator, old.ShowLayoutIndicator, next.ShowLayoutIndicator);
            Sync(_fixCaps, old.FixCapsLock, next.FixCapsLock);
            Sync(_twoCaps, old.FixTwoCapitals, next.FixTwoCapitals);
            Sync(_fixEnter, old.FixBeforeEnter, next.FixBeforeEnter);
            Sync(_fixEnterSingle, old.FixSingleWordBeforeEnter, next.FixSingleWordBeforeEnter);
            Sync(_preceding, old.FixPrecedingWords, next.FixPrecedingWords);
            Sync(_backspaceUndo, old.BackspaceUndo, next.BackspaceUndo);
            Sync(_fullscreen, old.PauseInFullscreen, next.PauseInFullscreen);
            Sync(_sound, old.SoundOnCorrection, next.SoundOnCorrection);
            Sync(_flash, old.FlashIconOnCorrection, next.FlashIconOnCorrection);
            Sync(_ru, old.RussianEnabled && _russianInstalled, next.RussianEnabled && _russianInstalled);
            Sync(_doubleShift, old.DoubleShiftConvert, next.DoubleShiftConvert);
            Sync(_ctrlLayout, old.CtrlSwitchesLayout, next.CtrlSwitchesLayout);
            Sync(_capsLayout, old.CapsLockSwitchesLayout, next.CapsLockSwitchesLayout);
            if (_minLen is { IsDisposed: false } && old.MinWordLength != next.MinWordLength)
                _minLen.SelectedIndex = Math.Clamp(next.MinWordLength, 2, 5) - 2;
            if (_uiLanguage is { IsDisposed: false } && old.UiLanguage != next.UiLanguage)
                _uiLanguage.SelectedIndex = UiLanguageIndex(next.UiLanguage);
            if (_primary is { IsDisposed: false })
            {
                if (old.PrimaryCyrillic != next.PrimaryCyrillic) _primary.SelectedIndex = next.PrimaryCyrillic == "ru" ? 1 : 0;
                if (old.RussianEnabled != next.RussianEnabled)
                    _primary.Enabled = next.RussianEnabled && _russianInstalled && !IsLocked(nameof(AppSettings.PrimaryCyrillic));
            }
            foreach (var (name, get, _) in HotkeyGuard.Hotkeys)
                if (_hotkeyBoxes.TryGetValue(name, out var box) && box is { IsDisposed: false, IsRecording: false } && get(old) != get(next))
                    box.Value = Hotkey.Parse(get(next));
            if (_learned is { IsDisposed: false }) _learned.SetItems(next.LearnedWords);
            if (_words is { IsDisposed: false }) _words.SetItems(next.ExcludedWords);
            if (_processes is { IsDisposed: false }) _processes.SetItems(next.ExcludedProcesses);
            ApplyHostEnterprise(old, next);
        }
        finally
        {
            _loading = false;
        }
    }

    private static void Sync(ToggleSwitch? toggle, bool oldValue, bool newValue)
    {
        if (toggle is { IsDisposed: false } && oldValue != newValue) toggle.Checked = newValue;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // Esc закриває вікно; про незбережений сніпет запитає OnFormClosing.
        if (keyData == Keys.Escape && !(ActiveControl is HotkeyBox { IsRecording: true })) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    /// <summary>Шапка навігації: значок застосунку і назва. Фокус не приймає.</summary>
    private sealed class NavHeader : Control
    {
        public NavHeader()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            AccessibleRole = AccessibleRole.StaticText;
            AccessibleName = "KeySwitcher";
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = Theme.Current;
            var g = e.Graphics;
            g.Clear(t.Nav);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int s = LogicalToDeviceUnits(40);
            var badge = new RectangleF(LogicalToDeviceUnits(4), LogicalToDeviceUnits(4), s, s);
            AppLogo.Draw(g, badge);
            int x = (int)badge.Right + LogicalToDeviceUnits(12);
            Draw.Text(g, "KeySwitcher", t.BodyStrong, new Rectangle(x, LogicalToDeviceUnits(6), Width - x, LogicalToDeviceUnits(20)), t.Text);
            Draw.Text(g, L("Перемикач розкладки"), t.Caption, new Rectangle(x, LogicalToDeviceUnits(24), Width - x, LogicalToDeviceUnits(20)), t.TextSecondary);
        }
    }

    /// <summary>Вибір програми зі списку запущених процесів з вікнами. Enter — додати вибрану, Esc — скасувати.</summary>
    private static class ProcessPicker
    {
        public static string? Pick(IWin32Window owner)
        {
            var t = Theme.Current;
            var names = new List<string>();
            foreach (var p in Process.GetProcesses())
            {
                using (p)
                {
                    try
                    {
                        if (p.MainWindowHandle != 0 && Win32.IsWindowVisible(p.MainWindowHandle))
                            names.Add(p.ProcessName + ".exe");
                    }
                    catch
                    {
                        // процес завершився або недоступний
                    }
                }
            }
            names = names.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

            using var dlg = new Form
            {
                Text = L("Оберіть програму"),
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent,
                MinimizeBox = false,
                MaximizeBox = false,
                ShowInTaskbar = false,
                BackColor = t.Window,
                Font = t.Body,
                AutoScaleMode = AutoScaleMode.None
            };
            dlg.ClientSize = new Size(dlg.LogicalToDeviceUnits(380), dlg.LogicalToDeviceUnits(460));
            dlg.HandleCreated += (_, _) => Theme.ApplyWindowChrome(dlg.Handle, t.IsDark, smallCorners: true);
            int pad = dlg.LogicalToDeviceUnits(16);
            var list = new ListBox
            {
                BorderStyle = BorderStyle.None,
                BackColor = t.Card,
                ForeColor = t.Text,
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = dlg.LogicalToDeviceUnits(34),
                IntegralHeight = false,
                Font = t.Body,
                AccessibleName = L("Запущені програми")
            };
            list.Items.AddRange(names.Cast<object>().ToArray());
            if (names.Count > 0) list.SelectedIndex = 0;
            list.DrawItem += (_, e) =>
            {
                if (e.Index < 0) return;
                bool sel = (e.State & DrawItemState.Selected) != 0;
                using (var back = new SolidBrush(t.Card)) e.Graphics.FillRectangle(back, e.Bounds);
                if (sel)
                {
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    var r = new RectangleF(e.Bounds.X + 4, e.Bounds.Y + 2, e.Bounds.Width - 8, e.Bounds.Height - 4);
                    if (t.IsHighContrast) Draw.FillRound(e.Graphics, SystemColors.Highlight, r, 4);
                    else Draw.FillRound(e.Graphics, Theme.Blend(t.Card, Color.FromArgb(t.IsDark ? 0x18 : 0x10, t.IsDark ? Color.White : Color.Black)), r, 4);
                    Draw.FillRound(e.Graphics, t.IsHighContrast ? SystemColors.HighlightText : t.Accent,
                        new RectangleF(e.Bounds.X + 4, e.Bounds.Y + e.Bounds.Height / 2f - 7, 3, 14), 1.5f);
                }
                TextRenderer.DrawText(e.Graphics, (string)list.Items[e.Index], t.Body,
                    new Rectangle(e.Bounds.X + 16, e.Bounds.Y, e.Bounds.Width - 20, e.Bounds.Height),
                    sel && t.IsHighContrast ? SystemColors.HighlightText : t.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            };
            var ok = new FluentButton(L("Додати"), accent: true);
            var cancel = new FluentButton(L("Скасувати"));
            string? result = null;
            ok.Click += (_, _) => { result = list.SelectedItem as string; dlg.Close(); };
            cancel.Click += (_, _) => dlg.Close();
            list.DoubleClick += (_, _) => { result = list.SelectedItem as string; dlg.Close(); };
            // Enter у списку — «Додати», Esc — «Скасувати».
            dlg.AcceptButton = ok;
            dlg.CancelButton = cancel;
            int bh = ok.Height;
            list.SetBounds(pad, pad, dlg.ClientSize.Width - pad * 2, dlg.ClientSize.Height - pad * 3 - bh);
            cancel.Location = new Point(dlg.ClientSize.Width - pad - cancel.Width, dlg.ClientSize.Height - pad - bh);
            ok.Location = new Point(cancel.Left - dlg.LogicalToDeviceUnits(8) - ok.Width, cancel.Top);
            dlg.Controls.Add(list);
            dlg.Controls.Add(ok);
            dlg.Controls.Add(cancel);
            dlg.ActiveControl = list;
            dlg.ShowDialog(owner);
            return result;
        }
    }
}
