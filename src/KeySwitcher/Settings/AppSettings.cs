using KeySwitcher.Core;
using static KeySwitcher.Infrastructure.Loc;

namespace KeySwitcher.Settings;

/// <summary>Модель налаштувань (розділ 10).</summary>
public sealed class AppSettings
{
    public bool AutoSwitch { get; set; } = true;
    public bool RussianEnabled { get; set; }
    public string PrimaryCyrillic { get; set; } = "uk";
    public int MinWordLength { get; set; } = 2;
    public string HotkeyConvertWord { get; set; } = "Pause";
    public string HotkeyConvertSelection { get; set; } = "Shift+Pause";
    public string HotkeyToggleAuto { get; set; } = "Ctrl+Pause";
    public string HotkeyTransliterate { get; set; } = "Alt+Pause";
    public string HotkeyChangeCase { get; set; } = "Ctrl+Shift+Pause";
    public string HotkeyConvertPhrase { get; set; } = "Ctrl+Alt+Pause";

    /// <summary>Виправляти останнє слово рядка перед Enter і Tab (коли перед ним уже були слова).</summary>
    public bool FixBeforeEnter { get; set; } = true;

    /// <summary>Виправляти перед Enter і Tab навіть єдине слово. Типово вимкнено: так набирають паролі.</summary>
    public bool FixSingleWordBeforeEnter { get; set; }

    /// <summary>Разом із виправленим словом перетворювати й попередні короткі слова («z yt pyf» → «я не знаю»).</summary>
    public bool FixPrecedingWords { get; set; } = true;

    /// <summary>Backspace одразу після автовиправлення повертає слово, як було.</summary>
    public bool BackspaceUndo { get; set; } = true;

    /// <summary>Не виправляти автоматично, поки програма на весь екран (гра, показ слайдів).</summary>
    public bool PauseInFullscreen { get; set; } = true;

    /// <summary>Типові програми-виключення вже додано (вилучені користувачем не повертаються).</summary>
    public bool DefaultExclusionsApplied { get; set; }
    public bool DoubleShiftConvert { get; set; } = true;
    public bool FixCapsLock { get; set; } = true;
    public bool CtrlSwitchesLayout { get; set; }
    public bool ShowLayoutIndicator { get; set; } = true;

    /// <summary>А4: дві великі на початку слова (ПРивіт → Привіт).</summary>
    public bool FixTwoCapitals { get; set; } = true;

    /// <summary>А6: режим підказки (діє разом з AutoSwitch): нічого не міняти, а показати плашку; Tab приймає.</summary>
    public bool SuggestMode { get; set; }

    /// <summary>В3: CapsLock перемикає мову, Shift+CapsLock — звичайний CapsLock.</summary>
    public bool CapsLockSwitchesLayout { get; set; }

    /// <summary>Б3: гаряча клавіша «перетворити текст у буфері обміну»; типово немає.</summary>
    public string HotkeyConvertClipboard { get; set; } = "None";

    /// <summary>Д3: короткий тихий звук після автовиправлення.</summary>
    public bool SoundOnCorrection { get; set; }

    /// <summary>Д3: значок у треї на мить підсвічується після автовиправлення.</summary>
    public bool FlashIconOnCorrection { get; set; }

    /// <summary>Г7: мова інтерфейсу — "auto" (за мовою Windows), "uk" або "en"; діє після перезапуску.</summary>
    public string UiLanguage { get; set; } = "auto";
    public List<string> ExcludedWords { get; set; } = new();
    public List<string> ExcludedProcesses { get; set; } = new();

    /// <summary>Особистий словник: слова, які користувач кілька разів перетворив уручну (і додані самостійно).</summary>
    public List<string> LearnedWords { get; set; } = new();

    public bool StartWithWindows { get; set; }

    /// <summary>Мова за замовчуванням для програми: «code.exe» → «en». Діє, коли вікно програми стає активним.</summary>
    public Dictionary<string, string> ProcessLanguages { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Тека з оновленнями (локальна чи UNC): version.txt і MSI. Порожньо — не перевіряти.</summary>
    public string UpdateFolder { get; set; } = string.Empty;

    /// <summary>Типові значення з policy.json, які вже застосовано («ключ=значення»): кожне застосовується один раз.</summary>
    public List<string> AppliedPolicyDefaults { get; set; } = new();

    /// <summary>
    /// S-10: версія оновлення, від якої користувач відмовився (чи про яку вже сповістили переносну копію):
    /// про неї більше не нагадуємо сповіщенням, пункт меню лишається. Службове, policy не задає.
    /// </summary>
    public string DeclinedUpdateVersion { get; set; } = string.Empty;

    /// <summary>Вікно знайомства з Кейсі вже показано.</summary>
    public bool WelcomeShown { get; set; }

    /// <summary>
    /// Програми, де автовиправлення типово вимкнене: віддалений стіл і віртуальні машини (там може працювати
    /// другий перемикач, і слово виправилося б двічі) та менеджери паролів.
    /// </summary>
    public static readonly string[] DefaultExcludedProcesses =
    {
        "mstsc.exe", "msrdc.exe", "vmconnect.exe", "VirtualBoxVM.exe", "vmware.exe", "vmplayer.exe", "vmware-vmx.exe",
        "CDViewer.exe", "wfica32.exe", "TeamViewer.exe", "AnyDesk.exe",
        "KeePass.exe", "KeePassXC.exe", "1Password.exe", "Bitwarden.exe"
    };

    /// <summary>Один раз додає типові виключення. true — список змінився і його треба зберегти.</summary>
    public bool ApplyDefaultExclusions()
    {
        if (DefaultExclusionsApplied) return false;
        DefaultExclusionsApplied = true;
        var list = new List<string>(ExcludedProcesses ?? new());
        foreach (var name in DefaultExcludedProcesses)
            if (!list.Contains(name, StringComparer.OrdinalIgnoreCase)) list.Add(name);
        ExcludedProcesses = list;
        return true;
    }

    public AppSettings Clone()
    {
        var copy = (AppSettings)MemberwiseClone();
        copy.ExcludedWords = new List<string>(ExcludedWords);
        copy.ExcludedProcesses = new List<string>(ExcludedProcesses);
        copy.LearnedWords = new List<string>(LearnedWords);
        copy.ProcessLanguages = new Dictionary<string, string>(ProcessLanguages, StringComparer.OrdinalIgnoreCase);
        copy.AppliedPolicyDefaults = new List<string>(AppliedPolicyDefaults);
        return copy;
    }

    /// <summary>Приводить значення до допустимих меж.</summary>
    public void Sanitize()
    {
        MinWordLength = Math.Clamp(MinWordLength, 2, 5);
        PrimaryCyrillic = LangExtensions.FromCode(PrimaryCyrillic) == Lang.Ru ? "ru" : "uk";
        HotkeyConvertWord = Hotkey.Parse(HotkeyConvertWord).ToString();
        HotkeyConvertSelection = Hotkey.Parse(HotkeyConvertSelection).ToString();
        HotkeyToggleAuto = Hotkey.Parse(HotkeyToggleAuto).ToString();
        HotkeyTransliterate = Hotkey.Parse(HotkeyTransliterate).ToString();
        HotkeyChangeCase = Hotkey.Parse(HotkeyChangeCase).ToString();
        HotkeyConvertPhrase = Hotkey.Parse(HotkeyConvertPhrase).ToString();
        HotkeyConvertClipboard = Hotkey.Parse(HotkeyConvertClipboard).ToString();
        ExcludedWords ??= new();
        ExcludedProcesses ??= new();
        LearnedWords ??= new();
        LearnedWords = LearnedWords.Select(TextNormalizer.NormalizeExclusion).Where(w => w.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        ExcludedWords = ExcludedWords.Where(w => !string.IsNullOrWhiteSpace(w)).Select(w => w.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        ExcludedProcesses = ExcludedProcesses.Where(w => !string.IsNullOrWhiteSpace(w)).Select(w => w.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        ProcessLanguages = ProcessLanguageMap.Sanitize(ProcessLanguages);
        UpdateFolder = (UpdateFolder ?? string.Empty).Trim();
        AppliedPolicyDefaults ??= new();
        DeclinedUpdateVersion = (DeclinedUpdateVersion ?? string.Empty).Trim();
    }

    /// <summary>Перевірка, що одна клавіша не призначена двом діям. null — усе гаразд.</summary>
    public string? ValidateHotkeys()
    {
        var named = new[]
        {
            (L("Перетворити останнє слово"), Hotkey.Parse(HotkeyConvertWord)),
            (L("Перетворити виділений текст"), Hotkey.Parse(HotkeyConvertSelection)),
            (L("Перемкнути режим"), Hotkey.Parse(HotkeyToggleAuto)),
            (L("Транслітерувати виділене"), Hotkey.Parse(HotkeyTransliterate)),
            (L("Змінити регістр виділеного"), Hotkey.Parse(HotkeyChangeCase)),
            (L("Перетворити всю фразу"), Hotkey.Parse(HotkeyConvertPhrase)),
            (L("Перетворити текст у буфері обміну"), Hotkey.Parse(HotkeyConvertClipboard))
        };
        foreach (var (name, key) in named)
            if (key.Validate() is { } error) return $"{name}: {error}";
        var keys = named.Select(n => n.Item2).Where(h => !h.IsNone).ToList();
        if (keys.Count != keys.Distinct().Count())
            return L("Однакову гарячу клавішу не можна призначити двом діям.");
        if (CtrlSwitchesLayout && keys.Any(k => k.IsRightCtrlAlone))
            return L("Окреме натискання правого Ctrl уже вмикає кириличну розкладку. Оберіть іншу клавішу або вимкніть перемикання мови клавішами Ctrl.");
        return null;
    }
}
