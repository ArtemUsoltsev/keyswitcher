namespace KeySwitcher.Core;

/// <summary>Що ядро знає про навколишній світ. Win32-реалізація — у KeySwitcherHost, у тестах — фейк.</summary>
public interface IEngineContext
{
    /// <summary>Монотонний час у мілісекундах.</summary>
    long NowMs { get; }

    /// <summary>Активне вікно.</summary>
    nint ForegroundWindow { get; }

    /// <summary>Мова розкладки потоку активного вікна; null — не EN/UK/RU.</summary>
    Lang? CurrentLanguage { get; }

    /// <summary>Активний процес у списку виключених або фокус у полі пароля.</summary>
    bool IsAutoSuppressed { get; }

    /// <summary>
    /// Чому автоматика вимкнена тут (Е11): поле пароля, програма у виключеннях, повний екран; None — не вимкнена.
    /// Має бути None тоді й лише тоді, коли IsAutoSuppressed хибне.
    /// </summary>
    DecisionReason SuppressionReason => IsAutoSuppressed ? DecisionReason.Suppressed : DecisionReason.None;

    /// <summary>
    /// Фізичний стан клавіші (GetAsyncKeyState); null — невідомо. Потрібен, щоб помітити загублений keyup
    /// після Win+L, Ctrl+Alt+Del або вікна адміністратора, куди хук не дістає.
    /// </summary>
    bool? IsKeyDown(int vk) => null;
}

public enum ReplaceKind { Auto, Manual, Undo, Snippet }

public abstract record EngineCommand;

/// <summary>Стерти Backspaces символів, надрукувати Text, перемкнути розкладку на SwitchTo.</summary>
/// <param name="ReplayVk">Клавіша (Enter або Tab), яку поглинуто й треба натиснути після заміни; 0 — немає.</param>
/// <param name="Words">Скільки слів замінено (для лічильника виправлень).</param>
public sealed record ReplaceCommand(int Backspaces, string Text, Lang SwitchTo, Lang From, ReplaceKind Kind,
    int ReplayVk = 0, bool ReplayExtended = false, int Words = 1) : EngineCommand;

public enum SelectionAction { Layout, Transliterate, ChangeCase }

/// <summary>Перетворити виділений текст: розкладку, транслітерацію або регістр.</summary>
public sealed record ConvertSelectionCommand(SelectionAction Action = SelectionAction.Layout) : EngineCommand;

/// <summary>Перемкнути розкладку активного вікна (окреме натискання лівого чи правого Ctrl).</summary>
public sealed record SwitchLayoutCommand(Lang Lang) : EngineCommand;

/// <summary>Вимкнути CapsLock (слово набрано з випадково ввімкненим CapsLock).</summary>
public sealed record CapsLockOffCommand : EngineCommand;

/// <summary>Слово вручну перетворено й залишено: кандидат в особистий словник.</summary>
public sealed record LearnWordCommand(string Word, Lang Lang) : EngineCommand;

public sealed record ToggleAutoCommand : EngineCommand;

/// <summary>Перетворити текст у буфері обміну й покласти результат назад (Б3).</summary>
public sealed record ConvertClipboardCommand : EngineCommand;

/// <summary>Режим підказки (А6): показати біля курсора, на що можна замінити щойно набране.</summary>
public sealed record ShowSuggestionCommand(string Text) : EngineCommand;

/// <summary>Сховати плашку підказки: її прийнято, відхилено іншою клавішею чи кліком.</summary>
public sealed record HideSuggestionCommand : EngineCommand;

/// <summary>Слово додано у винятки (хост має зберегти налаштування).</summary>
public sealed record AddExcludedWordCommand(string Word) : EngineCommand;

public readonly record struct EngineResult(bool Swallow, IReadOnlyList<EngineCommand> Commands)
{
    public static readonly EngineResult Pass = new(false, Array.Empty<EngineCommand>());
    public static readonly EngineResult SwallowOnly = new(true, Array.Empty<EngineCommand>());
}

/// <summary>Попереднє слово (розділ 4.4).</summary>
/// <param name="OriginalKeys">Натискання до виправлення регістру (CapsLock); null — ті самі, що Keys.</param>
/// <param name="Preceding">Попередні слова, перетворені разом із цим (у мові набору); скасування повертає й їх.</param>
/// <param name="Locked">Слово вручну перетворене чи скасоване: автоматика його більше не чіпає.</param>
/// <param name="At">Коли слово завершено (мс).</param>
/// <param name="Reason">Для автовиправлення: за яким правилом (для статистики скасувань).</param>
/// <param name="Kind">Ж11: за яким видом правила зроблено автовиправлення (підлаштування порогів).</param>
public sealed record LastWordInfo(KeyStroke[] Keys, int Spaces, Lang Lang, bool IsAutoCorrection, Lang OriginalLang,
    KeyStroke[]? OriginalKeys = null, IReadOnlyList<LastWordInfo>? Preceding = null, bool Locked = false, long At = 0,
    DecisionReason Reason = DecisionReason.None, CorrectionKind? Kind = null);

/// <summary>Автомат станів: буфер, рішення, команди на заміну.</summary>
public sealed partial class SwitchEngine
{
    private readonly Converter _converter;
    private readonly Detector _detector;
    private readonly IEngineContext _context;
    private readonly WordBuffer _buffer = new();
    private readonly DoubleShiftDetector _doubleShift = new();
    private readonly HashSet<int> _swallowedDown = new();
    private readonly HashSet<int> _wordKeys;
    private bool _manualCycle;
    private bool _rightCtrlAlone;
    private long _rightCtrlDownAt;
    private bool _leftCtrlAlone;
    private long _leftCtrlDownAt;

    // Особистий словник: останнє ручне перетворення, яке ще можуть перегорнути далі по колу.
    private (string Word, Lang Lang)? _pendingLearn;
    private Lang _learnOrigin;

    // Слова, набрані перед останнім (від останнього скидання): для перетворення всієї фрази. Лише в пам'яті.
    private readonly List<LastWordInfo> _phrase = new();
    private nint _lineWindow;
    private int _phraseRun;
    private long _correctedAt;

    // Режим підказки: заміна, яку прийме Tab (з'являється після пробілу, зникає з будь-якою іншою клавішею).
    private sealed record Suggestion(ReplaceCommand Replace, LastWordInfo Accepted, List<LastWordInfo> PhraseAfter,
        bool CapsOff, LastWordInfo Plain, long At);
    private Suggestion? _suggestion;

    /// <summary>Скільки (мс) підказка чекає на Tab.</summary>
    public const int SuggestionMs = 3000;

    // Кирилична мова щойно набраних слів (для вибору між українською й російською). Лише в пам'яті.
    private Lang? _cyrillicContext;
    private long _cyrillicContextAt;

    // Ж15: мова, якою останнім часом писали в кожному вікні. Лише в пам'яті й без тексту: вікно → мова, час.
    private readonly Dictionary<nint, (Lang Lang, long At)> _windowLang = new();

    /// <summary>Скільки пам'ятається мова вікна (мс).</summary>
    public const int WindowLanguageMs = 10 * 60 * 1000;

    /// <summary>Скільки вікон пам'ятається щонайбільше.</summary>
    public const int WindowLanguageMax = 64;

    /// <summary>Після такої паузи (мс) мова попередніх слів уже не підказує вибір між українською й російською.</summary>
    public const int CyrillicContextMs = 60000;

    /// <summary>Скільки останніх слів пам'ятається для перетворення фрази.</summary>
    public const int PhraseMaxWords = 30;

    /// <summary>Backspace скасовує автовиправлення, лише якщо натиснутий не пізніше цього часу після нього.</summary>
    public const int BackspaceUndoWindowMs = 3000;

    /// <summary>Довше за це утримання Right Ctrl уже не вважається окремим натисканням.</summary>
    public const int RightCtrlMaxHoldMs = 500;

    public SwitchEngine(Converter converter, Detector detector, EngineOptions options, IEngineContext context,
        IEnumerable<int>? extraWordKeys = null)
    {
        _converter = converter;
        _detector = detector;
        Options = options;
        _context = context;
        Adaptation = new UserAdaptation(detector);
        _wordKeys = new HashSet<int>(VirtualKeys.DefaultWordKeys);
        if (extraWordKeys is not null) _wordKeys.UnionWith(extraWordKeys);
    }

    public EngineOptions Options { get; }

    /// <summary>
    /// Рішення на кінці слова й скасування (Е11, Ж18) — без тексту. Викликається синхронно в потоці ядра
    /// (у хості — під замком); обробник має лише швидко передати рішення далі.
    /// </summary>
    public Action<EngineDecision>? Decided { get; set; }

    private void Report(EngineDecision decision) => Decided?.Invoke(decision);

    // Під час паузи: після літер натиснуто кінець слова — повідомити «пауза» (Е11).
    private bool _pausedWord;


    /// <summary>Ж11: статистика скасувань за видами правил і підлаштування порогів (лише в пам'яті).</summary>
    public UserAdaptation Adaptation { get; }
    public ModifierState Modifiers { get; } = new();
    public LastWordInfo? LastWord { get; private set; }
    public bool IsBufferEmpty => _buffer.IsEmpty;
    public IReadOnlyList<KeyStroke> BufferKeys => _buffer.Keys;

    /// <summary>Скільки завершених слів пам'ятається перед останнім.</summary>
    public int PhraseWordCount => _phrase.Count;

    /// <summary>
    /// Множина VK, що в будь-якій із таблиць дають літеру або апостроф (4.3).
    /// </summary>
    public static IEnumerable<int> LetterKeysFromTables(IEnumerable<ILayoutTable> tables) =>
        tables.SelectMany(t => t.Entries)
            .Where(e => char.IsLetter(e.Ch) || TextNormalizer.IsApostrophe(e.Ch))
            .Select(e => e.Vk)
            .Distinct();

    public void ResetWord()
    {
        _buffer.Clear();
        LastWord = null;
        _phrase.Clear();
        _manualCycle = false;
        _cyrillicContext = null;
        _lastSnippet = null;
    }

    /// <summary>Кирилична мова щойно набраних слів, якщо відома (для тестів і стенда).</summary>
    public Lang? CyrillicContext =>
        _cyrillicContext is not null && _context.NowMs - _cyrillicContextAt <= CyrillicContextMs ? _cyrillicContext : null;

    /// <summary>Ж15: запам'ятати мову, якою щойно писали у вікні (підтверджену: виправлення або слово зі словника).</summary>
    public void NoteWindowLanguage(nint window, Lang lang)
    {
        if (window == 0) return;
        if (!_windowLang.ContainsKey(window) && _windowLang.Count >= WindowLanguageMax)
        {
            var oldest = _windowLang.MinBy(p => p.Value.At).Key;
            _windowLang.Remove(oldest);
        }
        _windowLang[window] = (lang, _context.NowMs);
    }

    /// <summary>Ж15: мова, якою останнім часом писали у вікні; null — невідомо або давно.</summary>
    public Lang? WindowLanguage(nint window) =>
        _windowLang.TryGetValue(window, out var v) && _context.NowMs - v.At <= WindowLanguageMs ? v.Lang : null;

    private void NoteCyrillic(IReadOnlyList<KeyStroke> keys, Lang lang)
    {
        if (_detector.CyrillicEvidence(keys, lang) is Lang evidence)
        {
            _cyrillicContext = evidence;
            _cyrillicContextAt = _context.NowMs;
        }
    }

    /// <summary>Коліщатко миші: не рухає курсор у тексті, але скасовує «окремий Right Ctrl» і подвійний Shift.</summary>
    public void OnMouseWheel()
    {
        _doubleShift.OnOtherInput();
        _rightCtrlAlone = false;
        _leftCtrlAlone = false;
    }

    /// <summary>Скинути стан клавіш (блокування сесії, зміна користувача).</summary>
    public void ResetInputState()
    {
        Modifiers.Reset();
        _swallowedDown.Clear();
        _rightCtrlAlone = false;
        _leftCtrlAlone = false;
        _doubleShift.OnOtherInput();
        _pendingLearn = null;
        ResetWord();
    }

    /// <summary>
    /// Звіряє «натиснуті» модифікатори з фізичним станом (крім поточної клавіші): keyup, що не дійшов
    /// до хука, інакше залишив би модифікатор «залиплим» назавжди. Поглинуті клавіші так не звіряються —
    /// система не бачить їх натиснутими; їх скидає <see cref="ResetInputState"/>.
    /// </summary>
    private void Resync(int currentVk) =>
        Modifiers.Resync(vk => vk == currentVk || _context.IsKeyDown(vk) != false);

    public EngineResult OnMouseClick()
    {
        ResetWord();
        _doubleShift.OnOtherInput();
        _rightCtrlAlone = false;
        _leftCtrlAlone = false;
        return WithHide(_suggestion is not null && CancelSuggestion(), WithLearn(EngineResult.Pass));
    }

    /// <summary>Чи чекає підказка на Tab (режим підказки).</summary>
    public bool HasSuggestion => _suggestion is not null;

    /// <summary>Забути підказку (плашку не вдалося показати або вона зникла). true — підказка була.</summary>
    public bool CancelSuggestion()
    {
        bool had = _suggestion is not null;
        _suggestion = null;
        return had;
    }

    private static EngineResult WithHide(bool hide, EngineResult result)
    {
        if (!hide) return result;
        var commands = new List<EngineCommand>(result.Commands) { new HideSuggestionCommand() };
        return new EngineResult(result.Swallow, commands);
    }

    /// <summary>
    /// Натискання клавіші. У режимі підказки Tab приймає показану підказку (і лише тоді поглинається),
    /// а будь-яка інша клавіша її ховає.
    /// </summary>
    public EngineResult OnKeyDown(int vk, bool extended = false)
    {
        if (_suggestion is not { } s) return KeyDown(vk, extended);
        _suggestion = null;
        if (vk == VirtualKeys.Tab && !Options.Paused && !Modifiers.AnyModifier && _buffer.IsEmpty
            && ReferenceEquals(LastWord, s.Plain) && _context.NowMs - s.At <= SuggestionMs
            && _context.ForegroundWindow == _lineWindow)
            return Swallow(vk, AcceptSuggestion(s));
        return WithHide(true, KeyDown(vk, extended));
    }

    private IReadOnlyList<EngineCommand> AcceptSuggestion(Suggestion s)
    {
        _phrase.Clear();
        _phrase.AddRange(s.PhraseAfter);
        LastWord = s.Accepted with { At = _context.NowMs };
        _correctedAt = _context.NowMs;
        _manualCycle = false;
        var commands = new List<EngineCommand> { s.Replace };
        if (s.CapsOff)
        {
            Modifiers.SetCaps(false);
            commands.Add(new CapsLockOffCommand());
        }
        commands.Add(new HideSuggestionCommand());
        return commands;
    }

    /// <summary>Додати до результату «слово вивчено», якщо ручне перетворення вже остаточне.</summary>
    private EngineResult WithLearn(EngineResult result)
    {
        if (_pendingLearn is not { } learn) return result;
        _pendingLearn = null;
        var commands = new List<EngineCommand>(result.Commands) { new LearnWordCommand(learn.Word, learn.Lang) };
        return new EngineResult(result.Swallow, commands);
    }

    private EngineResult KeyDown(int vk, bool extended)
    {
        if (Options.Paused)
        {
            Modifiers.OnKeyDown(vk);
            ResetWord();
            _pendingLearn = null;
            NotePausedKey(vk);
            return _swallowedDown.Contains(vk) ? EngineResult.SwallowOnly : EngineResult.Pass;
        }
        long now = _context.NowMs;
        Resync(vk);

        // В3: CapsLock перемикає мову; Shift+CapsLock — звичайний CapsLock.
        if (vk == VirtualKeys.Capital && Options.CapsLockSwitchesLayout && !Options.HotkeysSuspended)
        {
            if (_swallowedDown.Contains(vk)) return EngineResult.SwallowOnly; // автоповтор
            if (!Modifiers.AnyModifier)
            {
                _doubleShift.OnOtherInput();
                _rightCtrlAlone = _leftCtrlAlone = false;
                var current = _context.CurrentLanguage;
                ResetWord();
                return Swallow(vk, new SwitchLayoutCommand(current is Lang c ? NextInCycle(c) : Lang.En));
            }
        }

        bool isModifier = VirtualKeys.IsModifierOrToggle(vk);
        bool isRepeat = isModifier && Modifiers.IsDown(vk);

        if (VirtualKeys.IsShift(vk))
        {
            if (Options.DoubleShiftConvert) _doubleShift.OnShiftDown(now, isRepeat);
        }
        else if (!isRepeat)
        {
            _doubleShift.OnOtherInput();
        }

        if (vk == VirtualKeys.RControl) { if (!isRepeat) { _rightCtrlAlone = true; _rightCtrlDownAt = now; } }
        else _rightCtrlAlone = false;
        if (vk is VirtualKeys.LControl or VirtualKeys.Control) { if (!isRepeat) { _leftCtrlAlone = true; _leftCtrlDownAt = now; } }
        else _leftCtrlAlone = false;

        Modifiers.OnKeyDown(vk);
        if (isModifier) return EngineResult.Pass;

        // Автоповтор утримуваної гарячої клавіші: поглинути, але дію не повторювати.
        if (_swallowedDown.Contains(vk)) return EngineResult.SwallowOnly;

        // Гарячі клавіші: поглинаються (крім часу, коли їх записують у налаштуваннях).
        if (Options.HotkeysSuspended) { }
        else if (Options.HotkeyToggleAuto.MatchesKeyDown(vk, extended, Modifiers))
            return Swallow(vk, new ToggleAutoCommand());
        else if (Options.HotkeyConvertSelection.MatchesKeyDown(vk, extended, Modifiers))
        {
            ResetWord();
            return Swallow(vk, new ConvertSelectionCommand());
        }
        else if (Options.HotkeyTransliterate.MatchesKeyDown(vk, extended, Modifiers))
        {
            ResetWord();
            return Swallow(vk, new ConvertSelectionCommand(SelectionAction.Transliterate));
        }
        else if (Options.HotkeyChangeCase.MatchesKeyDown(vk, extended, Modifiers))
        {
            ResetWord();
            return Swallow(vk, new ConvertSelectionCommand(SelectionAction.ChangeCase));
        }
        else if (Options.HotkeyConvertPhrase.MatchesKeyDown(vk, extended, Modifiers))
            return Swallow(vk, ConvertPhrase());
        else if (Options.HotkeyConvertClipboard.MatchesKeyDown(vk, extended, Modifiers))
            return Swallow(vk, new ConvertClipboardCommand());
        else if (Options.HotkeyConvertWord.MatchesKeyDown(vk, extended, Modifiers))
            return Swallow(vk, ConvertWord());

        _manualCycle = false;
        return WithLearn(OnTextKeyDown(vk, extended));
    }

    /// <summary>Лише для діагностики: слово, набране під час паузи, — без жодного тексту.</summary>
    private void NotePausedKey(int vk)
    {
        if (VirtualKeys.IsModifierOrToggle(vk)) return;
        if (Modifiers.Ctrl || Modifiers.Alt || Modifiers.Win) { _pausedWord = false; return; }
        if (vk is VirtualKeys.Space or VirtualKeys.Return or VirtualKeys.Tab)
        {
            if (_pausedWord) Report(new EngineDecision(DecisionReason.Paused));
            _pausedWord = false;
        }
        else if (vk == VirtualKeys.Back) { }
        else _pausedWord = _wordKeys.Contains(vk) || VirtualKeys.IsDigit(vk);
    }

    private EngineResult OnTextKeyDown(int vk, bool extended)
    {
        _pausedWord = false;

        // Скорочення з Ctrl/Alt/Win (зокрема AltGr) — не текст.
        if (Modifiers.Ctrl || Modifiers.Alt || Modifiers.Win)
        {
            ResetWord();
            return EngineResult.Pass;
        }

        // Зміна активного вікна посеред слова.
        if (!_buffer.IsEmpty && _context.ForegroundWindow != _buffer.Window)
            ResetWord();

        if (OnSnippetKey(vk, extended) is { } snippet) return snippet;

        if (vk == VirtualKeys.Space) return OnWordEnd(vk, extended);

        // Enter і Tab: останнє слово повідомлення чи поля. Одне-єдине слово (пароль, логін, команда)
        // без окремого дозволу не чіпаємо: поле пароля не завжди повідомляє про себе.
        if (vk is VirtualKeys.Return or VirtualKeys.Tab)
        {
            // У режимі підказки нічого не міняється само, а Tab приймає підказку.
            if (!_buffer.IsEmpty && !_buffer.Overflow && Options.FixBeforeEnter && !Options.SuggestOnly
                && (_phrase.Count > 0 || Options.FixSingleWordBeforeEnter))
            {
                var fixedResult = OnWordEnd(vk, extended);
                if (fixedResult.Swallow) return fixedResult;
            }
            else if (!_buffer.IsEmpty)
                Report(new EngineDecision(_buffer.Overflow ? DecisionReason.TooLong
                    : !Options.FixBeforeEnter ? DecisionReason.EnterOff
                    : DecisionReason.SingleWordBeforeEnter, _buffer.Lang));
            ResetWord();
            return EngineResult.Pass;
        }

        if (vk == VirtualKeys.Back)
        {
            _pendingLearn = null; // перетворене слово стирають — не вчитися на ньому
            if (!_buffer.IsEmpty)
            {
                _buffer.RemoveLast();
                return EngineResult.Pass;
            }
            // Backspace одразу після автовиправлення повертає набране (у винятки слово не додається).
            if (Options.BackspaceUndo && LastWord is { IsAutoCorrection: true, Spaces: 1 } last
                && _context.NowMs - _correctedAt <= BackspaceUndoWindowMs)
                return Swallow(vk, Undo(last, exclude: false));
            LastWord = null; // контекст невідомий
            _phrase.Clear();
            return EngineResult.Pass;
        }

        if (_wordKeys.Contains(vk) || VirtualKeys.IsDigit(vk))
        {
            if (_buffer.Overflow) return EngineResult.Pass;
            if (_buffer.IsEmpty)
            {
                var lang = _context.CurrentLanguage;
                var window = _context.ForegroundWindow;
                if (window != _lineWindow) _phrase.Clear();
                else if (LastWord is not null)
                {
                    AddToPhrase(LastWord);
                    while (_phrase.Count > PhraseMaxWords) _phrase.RemoveAt(0);
                }
                _lineWindow = window;
                LastWord = null;
                if (lang is null) { ResetWord(); return EngineResult.Pass; }
                _buffer.Lang = lang;
                _buffer.Window = window;
            }
            _buffer.Add(new KeyStroke(vk, Modifiers.Shift, Modifiers.Caps));
            return EngineResult.Pass;
        }

        // Будь-що інше: Enter, Tab, Esc, стрілки, Home/End, Delete, F-клавіші тощо.
        ResetWord();
        return EngineResult.Pass;
    }

    public EngineResult OnKeyUp(int vk, bool extended = false)
    {
        long now = _context.NowMs;
        Modifiers.OnKeyUp(vk);
        if (Options.Paused)
        {
            _rightCtrlAlone = _leftCtrlAlone = false;
            return _swallowedDown.Remove(vk) ? EngineResult.SwallowOnly : EngineResult.Pass;
        }

        EngineResult result = EngineResult.Pass;
        if (VirtualKeys.IsShift(vk) && Options.DoubleShiftConvert && _doubleShift.OnShiftUp(now) && !Options.HotkeysSuspended)
            result = new EngineResult(false, ConvertWord());

        if (vk == VirtualKeys.RControl && _rightCtrlAlone && !Options.HotkeysSuspended
            && now - _rightCtrlDownAt <= RightCtrlMaxHoldMs)
        {
            _rightCtrlAlone = false;
            var commands = RightCtrlAction();
            if (commands.Count > 0) result = new EngineResult(false, commands);
        }

        if (vk is VirtualKeys.LControl or VirtualKeys.Control && _leftCtrlAlone && !Options.HotkeysSuspended
            && now - _leftCtrlDownAt <= RightCtrlMaxHoldMs)
        {
            _leftCtrlAlone = false;
            if (Options.CtrlSwitchesLayout)
            {
                ResetWord();
                result = new EngineResult(false, new EngineCommand[] { new SwitchLayoutCommand(Lang.En) });
            }
        }

        if (_swallowedDown.Remove(vk))
            return new EngineResult(true, result.Commands);
        return result;
    }

    private IReadOnlyList<EngineCommand> RightCtrlAction()
    {
        if (Options.HotkeyToggleAuto.IsRightCtrlAlone) return new EngineCommand[] { new ToggleAutoCommand() };
        if (Options.HotkeyConvertSelection.IsRightCtrlAlone)
        {
            ResetWord();
            return new EngineCommand[] { new ConvertSelectionCommand() };
        }
        if (Options.HotkeyTransliterate.IsRightCtrlAlone)
        {
            ResetWord();
            return new EngineCommand[] { new ConvertSelectionCommand(SelectionAction.Transliterate) };
        }
        if (Options.HotkeyChangeCase.IsRightCtrlAlone)
        {
            ResetWord();
            return new EngineCommand[] { new ConvertSelectionCommand(SelectionAction.ChangeCase) };
        }
        if (Options.HotkeyConvertWord.IsRightCtrlAlone) return ConvertWord();
        if (Options.HotkeyConvertPhrase.IsRightCtrlAlone) return ConvertPhrase();
        if (Options.HotkeyConvertClipboard.IsRightCtrlAlone) return new EngineCommand[] { new ConvertClipboardCommand() };
        if (Options.CtrlSwitchesLayout)
        {
            ResetWord();
            return new EngineCommand[] { new SwitchLayoutCommand(Options.EffectivePrimaryCyrillic) };
        }
        return Array.Empty<EngineCommand>();
    }

    private EngineResult Swallow(int vk, EngineCommand command) => Swallow(vk, new[] { command });

    private EngineResult Swallow(int vk, IReadOnlyList<EngineCommand> commands)
    {
        _swallowedDown.Add(vk);
        return new EngineResult(true, commands);
    }

    /// <summary>
    /// Кінець слова: пробіл, а за налаштуванням — Enter чи Tab. Пробіл поглинається й друкується разом
    /// зі словом; Enter і Tab поглинаються, а хост натискає їх знову після заміни (ReplayVk).
    /// </summary>
    private EngineResult OnWordEnd(int vk, bool extended)
    {
        if (!Options.SuggestOnly || vk != VirtualKeys.Space) return WordEnd(vk, extended);

        // Режим підказки (А6): ті самі рішення, що й в автоматичному, але замість заміни — плашка «привіт?».
        // Стан, який змінило б виправлення, відкладається до Tab.
        var phraseBefore = _phrase.ToList();
        bool capsBefore = Modifiers.Caps;
        var result = WordEnd(vk, extended);
        if (result.Commands.OfType<ReplaceCommand>().FirstOrDefault() is not { Kind: ReplaceKind.Auto } r
            || LastWord is not { } accepted)
            return result;
        _swallowedDown.Remove(VirtualKeys.Space);
        var phraseAfter = _phrase.ToList();
        _phrase.Clear();
        _phrase.AddRange(phraseBefore);
        Modifiers.SetCaps(capsBefore);
        var source = accepted.OriginalLang;
        var plain = new LastWordInfo(accepted.OriginalKeys ?? accepted.Keys, 1, source, false, source, At: _context.NowMs);
        LastWord = plain;
        _suggestion = new Suggestion(r with { Backspaces = r.Backspaces + 1 }, accepted, phraseAfter,
            result.Commands.Any(c => c is CapsLockOffCommand), plain, _context.NowMs);
        return new EngineResult(false, new EngineCommand[] { new ShowSuggestionCommand(r.Text.TrimEnd()) });
    }

    private EngineResult WordEnd(int vk, bool extended)
    {
        bool space = vk == VirtualKeys.Space;
        if (_buffer.Overflow)
        {
            Report(new EngineDecision(DecisionReason.TooLong, _buffer.Lang));
            ResetWord();
            return EngineResult.Pass;
        }
        if (_buffer.IsEmpty)
        {
            if (LastWord is not null) LastWord = LastWord with { Spaces = LastWord.Spaces + 1 };
            return EngineResult.Pass;
        }

        var keys = _buffer.Snapshot();
        var source = _buffer.Lang!.Value;
        if (space) _buffer.Clear();

        var suppression = Options.AutoSwitch ? _context.SuppressionReason : DecisionReason.None;
        bool autoAllowed = Options.AutoSwitch && suppression == DecisionReason.None;

        // Випадковий CapsLock: пРИВІТ → Привіт; затиснутий Shift (А4): ПРивіт → Привіт. Заодно й мова,
        // якщо слово набрано не в тій розкладці.
        KeyStroke[]? caseFixed = null;
        bool capsOff = false;
        if (autoAllowed && Options.FixCapsLock && IsCapsAccident(keys, source))
        {
            caseFixed = FixCaps(keys);
            capsOff = true;
        }
        else if (autoAllowed && Options.FixTwoCapitals && IsTwoCapitals(keys, source)
                 && (!_detector.TwoCapitalsNeedWord || _detector.IsWordInAnyReading(FixTwoCapitals(keys))))
            caseFixed = FixTwoCapitals(keys);
        if (caseFixed is { } fixedKeys)
        {
            var lang = _detector.Decide(fixedKeys, source) ?? source;
            var fixedText = _converter.Render(fixedKeys, lang);
            if (Converter.IsConvertible(fixedText))
            {
                if (capsOff) Modifiers.SetCaps(false);
                Report(new EngineDecision(DecisionReason.CapsLock, source, lang));
                var commands = new List<EngineCommand>();
                if (!space)
                {
                    ResetWord();
                    commands.Add(new ReplaceCommand(keys.Length, fixedText, lang, source, ReplaceKind.Auto, vk, extended));
                    if (capsOff) commands.Add(new CapsLockOffCommand());
                    return new EngineResult(true, commands);
                }
                LastWord = new LastWordInfo(fixedKeys, 1, lang, true, source, keys, At: _context.NowMs, Reason: DecisionReason.CapsLock);
                _correctedAt = _context.NowMs;
                commands.Add(new ReplaceCommand(keys.Length, fixedText + " ", lang, source, ReplaceKind.Auto));
                if (capsOff) commands.Add(new CapsLockOffCommand());
                return Swallow(VirtualKeys.Space, commands);
            }
        }

        Lang? target = null;
        var rule = Detector.Rule.None;
        var reason = !Options.AutoSwitch ? DecisionReason.ManualMode
            : suppression != DecisionReason.None ? suppression
            : DecisionReason.NotReady;
        if (autoAllowed && _detector.Ready)
            target = _detector.Decide(keys, source, out rule, out reason, CyrillicContext);
        // Ж13: жодне слово поодинці не переконує, але кілька останніх разом — так («s tct» → «і есе»).
        List<LastWordInfo>? joint = null;
        if (target is null && autoAllowed && _detector.Ready && Options.FixPrecedingWords)
        {
            (target, joint) = Joint(keys, source);
            if (target is not null) reason = DecisionReason.Joint;
        }
        NoteCyrillic(keys, target ?? source);
        // Словник сеансу: слово лишилось як набране (поле пароля сюди не доходить — autoAllowed).
        if (target is null && autoAllowed && _detector.Ready) _detector.NoteKeptWord(keys, source);
        if (autoAllowed && _detector.Ready)
        {
            if (target is Lang confirmed) NoteWindowLanguage(_lineWindow, confirmed);
            else if (_detector.IsConfirmedWord(keys, source)) NoteWindowLanguage(_lineWindow, source);
        }

        if (target is Lang t)
        {
            // Упевнене рішення (словник, глосарій) перетворює й попередні неясні короткі слова; рішення за
            // триграмами — лише ті, що мають помітний виграш.
            var preceding = joint
                ?? (Options.FixPrecedingWords && (rule is Detector.Rule.Dictionary or Detector.Rule.Known
                        || (rule == Detector.Rule.Trigrams && _detector.FollowAfterTrigrams))
                    ? TakePreceding(source, t, byGainOnly: rule == Detector.Rule.Trigrams)
                    : new List<LastWordInfo>());
            var kind = preceding.Count > 0 || joint is not null ? CorrectionKind.Group
                : rule == Detector.Rule.Trigrams ? CorrectionKind.Trigrams : CorrectionKind.Dictionary;
            Adaptation.OnFixed(kind);
            int backspaces = keys.Length;
            var text = new System.Text.StringBuilder();
            foreach (var w in preceding)
            {
                backspaces += _converter.Render(w.Keys, source).Length + w.Spaces;
                text.Append(_converter.Render(w.Keys, t)).Append(' ', w.Spaces);
            }
            text.Append(_converter.Render(keys, t));
            Report(new EngineDecision(reason, source, t, preceding.Count));
            if (!space)
            {
                // Клавішу не записуємо в поглинуті: її фізичне відпускання гасить хост.
                ResetWord();
                return new EngineResult(true, new EngineCommand[]
                {
                    new ReplaceCommand(backspaces, text.ToString(), t, source, ReplaceKind.Auto, vk, extended, preceding.Count + 1)
                });
            }
            LastWord = new LastWordInfo(keys, 1, t, true, source, Preceding: preceding.Count > 0 ? preceding : null,
                At: _context.NowMs, Reason: reason, Kind: kind);
            _correctedAt = _context.NowMs;
            return Swallow(VirtualKeys.Space, new ReplaceCommand(backspaces, text.Append(' ').ToString(), t, source,
                ReplaceKind.Auto, Words: preceding.Count + 1));
        }

        Report(new EngineDecision(reason, source));
        if (space) LastWord = new LastWordInfo(keys, 1, source, false, source, At: _context.NowMs);
        return EngineResult.Pass;
    }

    /// <summary>
    /// Забрати з кінця фрази попередні слова, які можна перетворити разом зі щойно виправленим: набрані в тій
    /// самій розкладці підряд (через один пробіл, без довгих пауз), не виправлені й не перетворені раніше.
    /// </summary>
    private List<LastWordInfo> TakePreceding(Lang source, Lang target, bool byGainOnly = false)
    {
        var result = new List<LastWordInfo>();
        var chain = Unresolved(source, _detector.FollowMaxWords);
        for (int i = chain.Count - 1; i >= 0; i--)
        {
            var w = chain[i];
            bool follows = !byGainOnly && _detector.CanFollow(w.Keys, source, target);
            if (!follows && !(_detector.Gain(w.Keys, source, target) is double g && g >= _detector.FollowGain)) break;
            result.Insert(0, w);
        }
        _phrase.RemoveRange(_phrase.Count - result.Count, result.Count);
        return result;
    }

    /// <summary>
    /// Останні слова фрази, які ще можна перетворити разом із поточним: набрані в тій самій розкладці підряд
    /// (через один пробіл, без довгих пауз), не виправлені й не перетворені раніше. Від давнішого до останнього.
    /// </summary>
    private List<LastWordInfo> Unresolved(Lang source, int max)
    {
        var result = new List<LastWordInfo>();
        long next = _context.NowMs;
        for (int i = _phrase.Count - 1; i >= 0 && result.Count < max; i--)
        {
            var w = _phrase[i];
            if (w.Lang != source || w.OriginalLang != source || w.IsAutoCorrection || w.Locked || w.Spaces != 1
                || w.At == 0 || next - w.At > Detector.FollowPauseMs) break;
            result.Insert(0, w);
            next = w.At;
        }
        return result;
    }

    private int LetterCount(IReadOnlyList<KeyStroke> keys, Lang lang) =>
        _converter.Render(keys, lang).Count(char.IsLetter);

    /// <summary>
    /// Ж13: рішення для кількох останніх слів разом. Для кожної мови цілі сумується виграш поточного слова й
    /// попередніх (поки кожне має виграш не менший за JointMinWordGain); група з найбільшою сумою перетворюється,
    /// якщо сума не менша за JointThreshold. Поодинці поточне слово так не перетворюється.
    /// </summary>
    private (Lang? Target, List<LastWordInfo>? Preceding) Joint(KeyStroke[] keys, Lang source)
    {
        var chain = Unresolved(source, _detector.JointMaxWords - 1);
        // Ж15: на початку рядка (усі слова рядка поки неясні) мова, якою щойно писали в цьому вікні, — ще один голос.
        Lang? hint = Options.UseWindowLanguage && chain.Count == _phrase.Count ? WindowLanguage(_lineWindow) : null;
        if (hint == source || double.IsNegativeInfinity(_detector.WindowHintBonus)) hint = null;
        if (chain.Count == 0 && hint is null) return (null, null);
        Lang? best = null;
        double bestSum = double.NegativeInfinity;
        int bestCount = 0;
        foreach (var lang in _detector.EnabledLanguages())
        {
            if (lang == source || _detector.Gain(keys, source, lang) is not double gain || gain < _detector.JointMinWordGain) continue;
            double sum = gain;
            bool longWord = LetterCount(keys, source) >= 2;
            if (lang == hint && LetterCount(keys, source) >= _detector.WindowHintMinLetters)
            {
                sum += _detector.WindowHintBonus;
                longWord = true;
                if (sum > bestSum)
                {
                    bestSum = sum;
                    best = lang;
                    bestCount = 0;
                }
            }
            for (int i = chain.Count - 1, n = 1; i >= 0; i--, n++)
            {
                if (_detector.Gain(chain[i].Keys, source, lang) is not double g || g < _detector.JointMinWordGain) break;
                sum += g;
                longWord |= LetterCount(chain[i].Keys, source) >= 2;
                if (sum > bestSum && (longWord || !_detector.JointNeedsLongWord))
                {
                    bestSum = sum;
                    best = lang;
                    bestCount = n;
                }
            }
        }
        if (best is null || bestSum < _detector.JointThreshold) return (null, null);
        var preceding = chain.GetRange(chain.Count - bestCount, bestCount);
        _phrase.RemoveRange(_phrase.Count - bestCount, bestCount);
        return (best, preceding);
    }

    /// <summary>Додати слово до фрази; слова, перетворені разом із ним, — окремо перед ним.</summary>
    private void AddToPhrase(LastWordInfo word)
    {
        if (word.Preceding is { } preceding)
            foreach (var p in preceding)
                _phrase.Add(p with { Lang = word.Lang, IsAutoCorrection = word.IsAutoCorrection, Locked = word.Locked });
        _phrase.Add(word with { Preceding = null });
    }

    /// <summary>Ручне перетворення останнього слова (8.1).</summary>
    public IReadOnlyList<EngineCommand> ConvertWord()
    {
        var empty = Array.Empty<EngineCommand>();
        if (TakeSnippetUndo() is { } snippetUndo) return snippetUndo;
        bool cycle = _manualCycle;

        if (!_buffer.IsEmpty && _buffer.Lang is Lang from)
        {
            var keys = _buffer.Snapshot();
            var target = cycle ? NextInCycle(from) : _detector.BestManualTarget(keys, from);
            var current = _converter.Render(keys, from);
            var next = _converter.Render(keys, target);
            if (target == from || !Converter.IsConvertible(current) || !Converter.IsConvertible(next)) return empty;
            _buffer.Lang = target;
            _detector.ForgetWord(keys, from);
            RememberManual(next, target, from, cycle);
            _manualCycle = true;
            return new EngineCommand[] { new ReplaceCommand(current.Length, next, target, from, ReplaceKind.Manual) };
        }

        if (LastWord is { } last)
        {
            var current = _converter.Render(last.Keys, last.Lang);
            var spaces = new string(' ', last.Spaces);
            if (last.IsAutoCorrection)
            {
                var commands = Undo(last, exclude: true);
                _manualCycle = true;
                return commands;
            }

            var target = cycle ? NextInCycle(last.Lang) : _detector.BestManualTarget(last.Keys, last.Lang);
            var next = _converter.Render(last.Keys, target);
            if (target == last.Lang || !Converter.IsConvertible(current) || !Converter.IsConvertible(next)) return empty;
            _detector.ForgetWord(last.Keys, last.Lang);
            RememberManual(next, target, last.Lang, cycle);
            LastWord = last with { Lang = target, Locked = true };
            _manualCycle = true;
            return new EngineCommand[]
            {
                new ReplaceCommand(current.Length + last.Spaces, next + spaces, target, last.Lang, ReplaceKind.Manual)
            };
        }

        return empty;
    }

    /// <summary>Повернути слово, яке було до автовиправлення; exclude — ще й додати його у винятки.</summary>
    private List<EngineCommand> Undo(LastWordInfo last, bool exclude)
    {
        var current = _converter.Render(last.Keys, last.Lang);
        var spaces = new string(' ', last.Spaces);
        var originalKeys = last.OriginalKeys ?? last.Keys;
        var original = _converter.Render(originalKeys, last.OriginalLang);
        var word = TextNormalizer.Normalize(original, last.OriginalLang);
        // Слова, перетворені разом із цим, повертаються теж і більше не чіпаються.
        var before = new System.Text.StringBuilder();
        var beforeOriginal = new System.Text.StringBuilder();
        if (last.Preceding is { } preceding)
            foreach (var p in preceding)
            {
                before.Append(_converter.Render(p.Keys, last.Lang)).Append(' ', p.Spaces);
                beforeOriginal.Append(_converter.Render(p.Keys, p.Lang)).Append(' ', p.Spaces);
                _phrase.Add(p with { Locked = true });
            }
        int words = (last.Preceding?.Count ?? 0) + 1;
        Report(new EngineDecision(DecisionReason.Undone, last.OriginalLang, last.Lang, words - 1, last.Reason, ByBackspace: !exclude));
        if (last.Kind is CorrectionKind undoneKind)
        {
            Adaptation.OnUndone(undoneKind);
            Adaptation.Apply(_detector);
        }
        var commands = new List<EngineCommand>
        {
            new ReplaceCommand(before.Length + current.Length + last.Spaces, beforeOriginal + original + spaces,
                last.OriginalLang, last.Lang, ReplaceKind.Undo, Words: words)
        };
        // Скасовано лише виправлення регістру — мова була правильна, у винятки не додаємо.
        if (exclude && last.Lang != last.OriginalLang && word.Length > 0 && Options.ExcludedWords.Add(word))
            commands.Add(new AddExcludedWordCommand(word));
        _pendingLearn = null;
        LastWord = last with
        {
            Keys = originalKeys, OriginalKeys = null, Lang = last.OriginalLang, IsAutoCorrection = false,
            Preceding = null, Locked = true
        };
        return commands;
    }

    /// <summary>
    /// Перетворити всю щойно набрану фразу: останні слова, набрані в тій самій розкладці. Назад іде до слова,
    /// яке в цій розкладці справжнє (є в словнику, а перетворене — ні; автовиправлені слова не зупиняють), до іншої мови або до скидання контексту.
    /// Повторне натискання перемикає ті самі слова на наступну мову. Особистий словник на фразах не вчиться.
    /// </summary>
    public IReadOnlyList<EngineCommand> ConvertPhrase()
    {
        var empty = Array.Empty<EngineCommand>();
        bool cycle = _manualCycle;

        // Слова, перетворені разом з останнім, — окремі слова фрази.
        if (LastWord is { Preceding: not null } withPreceding)
        {
            foreach (var p in withPreceding.Preceding)
                _phrase.Add(p with { Lang = withPreceding.Lang, IsAutoCorrection = withPreceding.IsAutoCorrection });
            LastWord = withPreceding with { Preceding = null };
        }

        var segments = new List<(KeyStroke[] Keys, int Spaces, Lang Lang, bool Auto)>(_phrase.Count + 2);
        foreach (var w in _phrase) segments.Add((w.Keys, w.Spaces, w.Lang, w.IsAutoCorrection));
        if (LastWord is { } lw) segments.Add((lw.Keys, lw.Spaces, lw.Lang, lw.IsAutoCorrection));
        bool hasBuffer = !_buffer.IsEmpty && _buffer.Lang is not null;
        if (hasBuffer) segments.Add((_buffer.Snapshot(), 0, _buffer.Lang!.Value, false));
        if (segments.Count == 0 || _context.ForegroundWindow != _lineWindow) return empty;

        var from = segments[^1].Lang;
        int first = segments.Count - 1;
        if (cycle && _phraseRun > 0)
        {
            int wanted = Math.Max(0, segments.Count - _phraseRun);
            while (first > wanted && segments[first - 1].Lang == from) first--;
        }
        else
        {
            while (first > 0 && segments[first - 1].Lang == from
                   && (segments[first - 1].Auto || !_detector.IsPlainSourceWord(segments[first - 1].Keys, from))) first--;
        }

        Lang target;
        if (cycle) target = NextInCycle(from);
        else
        {
            // Мова — за більшістю слів; за рівності — як для останнього слова.
            var votes = new Dictionary<Lang, int>();
            for (int i = first; i < segments.Count; i++)
            {
                var t = _detector.BestManualTarget(segments[i].Keys, from);
                votes[t] = votes.GetValueOrDefault(t) + 1;
            }
            target = _detector.BestManualTarget(segments[^1].Keys, from);
            foreach (var (lang, n) in votes)
                if (n > votes[target]) target = lang;
        }
        if (target == from) return empty;

        var current = new System.Text.StringBuilder();
        var next = new System.Text.StringBuilder();
        for (int i = first; i < segments.Count; i++)
        {
            var c = _converter.Render(segments[i].Keys, from);
            var n = _converter.Render(segments[i].Keys, target);
            if (!Converter.IsConvertible(c) || !Converter.IsConvertible(n)) return empty;
            current.Append(c).Append(' ', segments[i].Spaces);
            next.Append(n).Append(' ', segments[i].Spaces);
        }

        for (int i = first; i < _phrase.Count; i++)
            _phrase[i] = _phrase[i] with { Lang = target, IsAutoCorrection = false, OriginalKeys = null, Locked = true };
        if (LastWord is { } word && segments.Count - (hasBuffer ? 2 : 1) >= first)
            LastWord = word with { Lang = target, IsAutoCorrection = false, OriginalKeys = null, Locked = true };
        if (hasBuffer) _buffer.Lang = target;
        _phraseRun = segments.Count - first;
        _pendingLearn = null;
        _manualCycle = true;
        return new EngineCommand[] { new ReplaceCommand(current.Length, next.ToString(), target, from, ReplaceKind.Manual) };
    }

    /// <summary>
    /// Запам'ятати ручне перетворення як кандидата в особистий словник. Остаточним воно стане,
    /// коли користувач продовжить набір (див. <see cref="WithLearn"/>); повернення до мови,
    /// з якої почали, кандидата скасовує.
    /// </summary>
    private void RememberManual(string text, Lang target, Lang from, bool cycle)
    {
        if (!cycle) _learnOrigin = from;
        // H-01: слово з поля пароля чи виключеної програми не має потрапити в settings.json.
        if (_context.SuppressionReason != DecisionReason.None)
        {
            _pendingLearn = null;
            return;
        }
        var word = TextNormalizer.Normalize(text, target);
        _pendingLearn = target != _learnOrigin && TextNormalizer.IsValidWord(word, target)
                        && TextNormalizer.LetterCount(word, target) >= 2
            ? (word, target)
            : null;
    }

    /// <summary>
    /// Слово набрано з увімкненим CapsLock, а перша літера — із Shift: пРИВІТ, gHBDSN.
    /// Слово повністю великими (ПРИВІТ) — навмисне, його не чіпаємо.
    /// </summary>
    public bool IsCapsAccident(IReadOnlyList<KeyStroke> keys, Lang source)
    {
        if (!_converter.Has(source) || keys.Count == 0) return false;
        var table = _converter.Table(source);
        int letters = 0;
        for (int i = 0; i < keys.Count; i++)
        {
            var k = keys[i];
            bool letter = table.GetChar(k.Vk, false) is char c && char.IsLetter(c);
            if (!letter)
            {
                if (i == 0) return false;
                continue;
            }
            if (!k.Caps) return false;
            if (letters == 0 ? !k.Shift : k.Shift) return false;
            letters++;
        }
        return letters >= 3;
    }

    /// <summary>
    /// А4: дві перші літери великі, решта (щонайменше одна) малі, у слові 3+ літер: ПРивіт, THe (Shift
    /// відпущено на мить пізніше). Абревіатура зі списку <see cref="Acronyms"/> на початку (ITшник, IPhone)
    /// так не виправляється.
    /// </summary>
    public bool IsTwoCapitals(IReadOnlyList<KeyStroke> keys, Lang source)
    {
        if (keys.Count < 3 || !_converter.Has(source)) return false;
        var text = _converter.Render(keys, source);
        if (!Converter.IsConvertible(text) || !char.IsLetter(text[0]) || !char.IsLetter(text[1])
            || !char.IsUpper(text[0]) || !char.IsUpper(text[1])) return false;
        int letters = 0, lower = 0;
        foreach (char c in text)
        {
            if (!char.IsLetter(c)) continue;
            letters++;
            if (char.IsLower(c)) lower++;
        }
        if (letters < 3 || lower != letters - 2) return false;
        return !Acronyms.Contains(source, text[..2]);
    }

    /// <summary>Друга літера — так, ніби Shift уже відпустили.</summary>
    private static KeyStroke[] FixTwoCapitals(IReadOnlyList<KeyStroke> keys)
    {
        var result = keys.ToArray();
        result[1] = result[1] with { Shift = !result[1].Shift };
        return result;
    }

    /// <summary>Ті самі натискання, але без CapsLock: регістр літер — лише за Shift, як і хотів користувач.</summary>
    private static KeyStroke[] FixCaps(IReadOnlyList<KeyStroke> keys) =>
        keys.Select(k => new KeyStroke(k.Vk, k.Shift, false)).ToArray();

    /// <summary>Наступна мова за циклом En → Uk → Ru → En серед увімкнених.</summary>
    public Lang NextInCycle(Lang current)
    {
        var langs = _detector.EnabledLanguages();
        if (langs.Count == 0) return current;
        int i = -1;
        for (int k = 0; k < langs.Count; k++) if (langs[k] == current) i = k;
        return langs[(i + 1) % langs.Count];
    }
}
