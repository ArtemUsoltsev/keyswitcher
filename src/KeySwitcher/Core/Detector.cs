namespace KeySwitcher.Core;

/// <summary>Параметри ядра, що беруться з налаштувань.</summary>
public sealed class EngineOptions
{
    public bool AutoSwitch { get; set; } = true;

    /// <summary>RU увімкнено в налаштуваннях і розкладка встановлена.</summary>
    public bool RussianEnabled { get; set; }

    public Lang PrimaryCyrillic { get; set; } = Lang.Uk;
    public int MinWordLength { get; set; } = 2;
    public Hotkey HotkeyConvertWord { get; set; } = Hotkey.Parse("Pause");
    public Hotkey HotkeyConvertSelection { get; set; } = Hotkey.Parse("Shift+Pause");
    public Hotkey HotkeyToggleAuto { get; set; } = Hotkey.Parse("Ctrl+Pause");
    public Hotkey HotkeyTransliterate { get; set; } = Hotkey.Parse("Alt+Pause");
    public Hotkey HotkeyChangeCase { get; set; } = Hotkey.Parse("Ctrl+Shift+Pause");
    public Hotkey HotkeyConvertPhrase { get; set; } = Hotkey.Parse("Ctrl+Alt+Pause");

    /// <summary>Виправляти останнє слово перед Enter і Tab (якщо перед ним уже були слова).</summary>
    public bool FixBeforeEnter { get; set; } = true;

    /// <summary>Виправляти перед Enter і Tab навіть єдине слово в полі. Небезпечно для паролів і логінів.</summary>
    public bool FixSingleWordBeforeEnter { get; set; }

    /// <summary>
    /// Після впевненого автовиправлення перетворити й попередні короткі слова, набрані в тій самій розкладці
    /// («z yt pyf.» → «я не знаю.»).
    /// </summary>
    public bool FixPrecedingWords { get; set; } = true;

    /// <summary>
    /// Ж15: мова, якою щойно писали в цьому вікні, — підказка для перших неясних слів рядка («s» → «і» у чаті,
    /// де писали українською). Пам'ятається лише в пам'яті, без тексту. Діє разом із FixPrecedingWords
    /// і лише зі скінченною Detector.WindowHintBonus. K-12: типово вимкнено — від однієї літери змінює
    /// в рази більше правильних слів; вмикати лише зі стендом.
    /// </summary>
    public bool UseWindowLanguage { get; set; }

    /// <summary>Backspace одразу після автовиправлення повертає набране.</summary>
    public bool BackspaceUndo { get; set; } = true;
    public bool DoubleShiftConvert { get; set; } = true;

    /// <summary>Виправляти слова, набрані з випадково ввімкненим CapsLock (пРИВІТ → Привіт).</summary>
    public bool FixCapsLock { get; set; } = true;

    /// <summary>Окреме натискання лівого Ctrl вмикає англійську, правого — основну кириличну.</summary>
    public bool CtrlSwitchesLayout { get; set; }

    /// <summary>Програму призупинено: нічого не робити, лише стежити за модифікаторами.</summary>
    public bool Paused { get; set; }

    /// <summary>
    /// Слова, відомі понад словник: корпоративний глосарій і особистий словник, що навчається.
    /// Набрані як є — не міняються; отримані перетворенням — вважаються правильними. Нормалізовані.
    /// </summary>
    public HashSet<string> KnownWords { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Гарячі клавіші тимчасово вимкнені (відкрито вікно налаштувань, де їх записують).</summary>
    public bool HotkeysSuspended { get; set; }

    /// <summary>Нормалізовані слова, які ніколи не конвертувати автоматично.</summary>
    public HashSet<string> ExcludedWords { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>А4: дві великі на початку слова (ПРивіт → Привіт).</summary>
    public bool FixTwoCapitals { get; set; } = true;

    /// <summary>А6: режим підказки — замість автовиправлення плашка біля курсора, Tab приймає.</summary>
    public bool SuggestOnly { get; set; }

    /// <summary>В3: CapsLock перемикає мову, Shift+CapsLock — звичайний CapsLock.</summary>
    public bool CapsLockSwitchesLayout { get; set; }

    /// <summary>Б3: перетворити текст у буфері обміну.</summary>
    public Hotkey HotkeyConvertClipboard { get; set; } = Hotkey.None;

    /// <summary>Основна кирилична з урахуванням того, чи увімкнено RU.</summary>
    public Lang EffectivePrimaryCyrillic => RussianEnabled && PrimaryCyrillic == Lang.Ru ? Lang.Ru : Lang.Uk;
}

/// <summary>Рішення «чи міняти слово і на яку мову» (розділ 6).</summary>
public sealed class Detector
{
    public const int ShortWordMaxRank = 5000;

    /// <summary>Пороги правил 6.4; змінюються лише стендом точності (тести).</summary>
    public int ShortRankLimit { get; set; } = ShortWordMaxRank;

    /// <summary>
    /// Ж4: поріг рангу окремо для слів з 2 і 3 літер; 0 — як ShortRankLimit. Стенд: для 3 літер вигідний вищий
    /// поріг (гри, між, дає), для 2 літер — ні (там найбільше сміття словника).
    /// </summary>
    public const int DefaultShortRankLimit3 = 10000;
    public int ShortRankLimit2 { get; set; }
    public int ShortRankLimit3 { get; set; } = DefaultShortRankLimit3;

    /// <summary>Ж4: перевага рангу окремо для набраного з 2 і 3 літер; 0 — як RankDominance.</summary>
    public int RankDominance2 { get; set; }
    public int RankDominance3 { get; set; }

    /// <summary>Ж4: вищий поріг для 3 літер — лише коли ціль кирилична (в англійському списку там сміття: «che»).</summary>
    public bool ShortRankLimit3CyrillicOnly { get; set; } = true;

    private int RankLimitFor(int letters, Lang target) =>
        letters <= 2 && ShortRankLimit2 > 0 ? ShortRankLimit2
        : letters == 3 && ShortRankLimit3 > 0 && (target.IsCyrillic() || !ShortRankLimit3CyrillicOnly) ? ShortRankLimit3
        : ShortRankLimit;

    private int DominanceFor(int letters) =>
        letters <= 2 && RankDominance2 > 0 ? RankDominance2 : letters == 3 && RankDominance3 > 0 ? RankDominance3 : RankDominance;

    /// <summary>
    /// У скільки разів слово після перетворення має бути частішим за набране, щоб виправити слово, яке
    /// саме є у словнику («oj» → «що»: у частотних списках повно сміття). 0 — такі слова не чіпати.
    /// </summary>
    public const int DefaultRankDominance = 30;

    public int RankDominance { get; set; } = DefaultRankDominance;

    // Правило триграм для слів поза словником (v1.4.0; замінило двійкове правило «незвичних біграм»).
    // Пороги підібрано стендом точності на навчальній частині корпусу.
    /// <summary>
    /// Слово, набране в українській чи російській розкладці, не перетворюється на іншу з цих двох, якщо як
    /// форма мови набору воно не гірше за цю оцінку триграм («тексті» — не «тексты»).
    /// </summary>
    public const double DefaultCyrillicFormFloor = -3.0;
    public double CyrillicFormFloor { get; set; } = DefaultCyrillicFormFloor;

    /// <summary>
    /// Коли і українське, і російське прочитання проходять, обирати мову контексту (або основну кириличну),
    /// навіть якщо інше прочитання є у словнику, а це — лише схоже на слово.
    /// </summary>
    public bool CyrillicPreferContext { get; set; } = true;

    /// <summary>Те саме без контексту: обирати основну кириличну.</summary>
    public bool CyrillicPreferPrimary { get; set; }

    /// <summary>
    /// Набране, якого немає у словнику, але інша його форма є (Ж16), вважається словом зі словника з рангом цієї
    /// форми, помноженим на цей множник. 0 — вимкнено.
    /// </summary>
    public const int DefaultFormRankFactor = 10;
    public int FormRankFactor { get; set; } = DefaultFormRankFactor;

    /// <summary>
    /// Ж7: перевірка словоформи за орфографічним словником. Словоформа поза частотним списком вважається словом
    /// з рангом FormLookupRank. Типово — фільтр моделі (<see cref="LanguageModel.Forms"/>); FormLookup його
    /// заміняє (стенд), UseForms = false вимикає зовсім.
    /// </summary>
    public Func<Lang, string, bool>? FormLookup { get; set; }
    public bool UseForms { get; set; } = true;
    public const int DefaultFormLookupRank = 100000;
    public int FormLookupRank { get; set; } = DefaultFormLookupRank;

    /// <summary>
    /// Фільтр Блума відповідає «так» і на ~1 % випадкових рядків, а набране в чужій розкладці — якраз випадкові
    /// рядки. Тому «так» фільтра приймається лише для слова, схожого на свою мову за триграмами (Score не нижче).
    /// </summary>
    /// Поріг підібрано стендом (навчальна частина): з −3 фільтр дає те саме, що точний список словоформ.
    public const double DefaultFormMinScore = -3.0;
    public double FormMinScore { get; set; } = DefaultFormMinScore;

    private bool IsForm(Lang lang, string normalized)
    {
        if (!UseForms || normalized.Length < 3 || _models is not { } models || !models.TryGetValue(lang, out var m)) return false;
        if (FormLookup is { } f) { if (!f(lang, normalized)) return false; }
        else if (m.Forms is not { } forms || !forms.Contains(normalized)) return false;
        // А6: у частотному списку немає слів з апострофом, тож триграми апострофа штрафують «зв'язок» незаслужено.
        var scored = ApostropheFreeFormScore && normalized.Contains('\'') ? normalized.Replace("'", "") : normalized;
        return FormMinScore == double.NegativeInfinity || m.Score(scored) >= FormMinScore;
    }

    private int? LookupRank(LanguageModel model, string normalized) =>
        model.GetRank(normalized) ?? (IsForm(model.Lang, normalized) ? FormLookupRank : null);

    /// <summary>Ранг набраного: точний або (Ж16) за іншою формою слова.</summary>
    private int? SourceRank(LanguageModel model, string normalized)
    {
        if (LookupRank(model, normalized) is int r) return r;
        if (FormRankFactor <= 0 || WordForms.Rank(model, normalized) is not int form) return null;
        return (int)Math.Min(int.MaxValue, (long)form * FormRankFactor);
    }

    /// <summary>
    /// Логарифм імовірності слова в мові (для порівняння прочитань): за рангом у словнику — як у законі Ципфа
    /// (−ln ранг), а поза словником — штраф плюс оцінка триграм на всю довжину слова.
    /// </summary>
    public double WordLogProb(LanguageModel model, string normalized)
    {
        if (LookupRank(model, normalized) is int r) return -Math.Log(r);
        return OovLogProb + model.Score(normalized) * (normalized.Length + 1);
    }

    public const double DefaultOovLogProb = -4.0;
    public double OovLogProb { get; set; } = DefaultOovLogProb;

    /// <summary>
    /// Ж1: коли проходять і українське, і російське прочитання, обирається ймовірніше (WordLogProb), а мова
    /// контексту чи основна кирилична отримує стільки форы. double.PositiveInfinity — завжди вона (як до v1.5).
    /// </summary>
    public const double DefaultCyrillicContextBonus = 4.0;
    public const double DefaultCyrillicPrimaryBonus = 1.5;
    public double CyrillicContextBonus { get; set; } = DefaultCyrillicContextBonus;
    public double CyrillicPrimaryBonus { get; set; } = DefaultCyrillicPrimaryBonus;

    // Ж13: рішення для кількох слів разом. Виграш слова — WordLogProb прочитання в мові цілі мінус у мові набору.
    /// <summary>Скільки слів щонайбільше вирішуються разом (з поточним).</summary>
    public const int DefaultJointMaxWords = 4;
    public int JointMaxWords { get; set; } = DefaultJointMaxWords;

    /// <summary>Сумарний виграш групи, від якого вона перетворюється.</summary>
    public const double DefaultJointThreshold = 8.0;
    public double JointThreshold { get; set; } = DefaultJointThreshold;

    /// <summary>У групі має бути слово щонайменше з двох літер: самі однолітерні («f z») — слабкий доказ.</summary>
    public bool JointNeedsLongWord { get; set; } = true;

    /// <summary>Найменший виграш кожного слова групи.</summary>
    public const double DefaultJointMinWordGain = 1.0;
    public double JointMinWordGain { get; set; } = DefaultJointMinWordGain;

    /// <summary>
    /// Попереднє слово перетворюється разом із впевнено виправленим і тоді, коли не пройшло CanFollow, але його
    /// виграш не менший за цей. double.PositiveInfinity — вимкнено.
    /// </summary>
    public const double DefaultFollowGain = 3.0;
    public double FollowGain { get; set; } = DefaultFollowGain;

    /// <summary>
    /// Ж15: скільки додається до виграшу групи (Joint) у мові, якою щойно писали у вікні. З ним група може
    /// складатися й з одного слова, зокрема однолітерного.
    /// </summary>
    public const double DefaultWindowHintBonus = double.NegativeInfinity;
    public double WindowHintBonus { get; set; } = DefaultWindowHintBonus;

    /// <summary>Ж15: від скількох літер слово може перетворитися за мовою вікна без сусідів.</summary>
    public int WindowHintMinLetters { get; set; } = 1;

    /// <summary>Ж15: від скількох літер слово зі словника мови набору підтверджує мову вікна.</summary>
    public const int WindowConfirmMinLetters = 3;

    /// <summary>Набране — слово зі словника мови набору (від WindowConfirmMinLetters літер): підтверджує мову вікна.</summary>
    public bool IsConfirmedWord(IReadOnlyList<KeyStroke> keys, Lang source)
    {
        var models = _models;
        if (models is null || !models.TryGetValue(source, out var model)) return false;
        var text = _converter.Render(keys, source);
        if (!Converter.IsConvertible(text) || IsMixedCase(text)) return false;
        var norm = TextNormalizer.Normalize(text, source);
        return TextNormalizer.LetterCount(norm, source) >= WindowConfirmMinLetters && model.Contains(norm);
    }

    /// <summary>Попередні слова й після рішення за триграмами (лише за виграшем FollowGain).</summary>
    public bool FollowAfterTrigrams { get; set; } = true;

    /// <summary>Логарифм імовірності скорочення зі списку.</summary>
    public const double AbbreviationLogProb = -8.0;

    /// <summary>
    /// Виграш від перетворення слова з мови набору на target (Ж13): на скільки ймовірніше прочитання в target, ніж
    /// набране. null — слово не можна перетворити (цифри, мішаний регістр, винятки) або в target воно не схоже на
    /// слово (немає у словнику, не скорочення і не проходить правила триграм).
    /// </summary>
    public double? Gain(IReadOnlyList<KeyStroke> keys, Lang source, Lang target)
    {
        var models = _models;
        if (models is null || keys.Count == 0 || source == target) return null;
        if (!models.TryGetValue(source, out var sourceModel) || !models.TryGetValue(target, out var targetModel)) return null;
        var (start, end) = Core(keys);
        if (start == end) return null;
        for (int i = start; i < end; i++)
            if (VirtualKeys.IsDigit(keys[i].Vk)) return null;
        var sourceText = _converter.Render(keys, source);
        var targetText = _converter.Render(keys, target);
        if (!Converter.IsConvertible(sourceText) || !Converter.IsConvertible(targetText)) return null;
        if (sourceText.IndexOfAny(ForbiddenChars) >= 0 || sourceText.Contains(":/") || sourceText == targetText) return null;
        if (IsMixedCase(sourceText) || IsUnlistedAcronym(keys, sourceText, source, target, start, end)) return null;
        var sourceNorm = TextNormalizer.Normalize(sourceText, source);
        if (sourceNorm.Length == 0) return null;
        if (_options.ExcludedWords.Contains(sourceNorm) || IsKnown(sourceNorm)) return null;
        if (UseAbbreviations && Abbreviations.Matches(source, sourceNorm, sourceText)) return null;
        if (IsAcronymShaped(sourceText, start, end)) return EdgesAreMarks(targetText, start, end) ? -AbbreviationLogProb : null;
        if (!EdgesAreMarks(targetText, start, end) || ApostropheAtEdge(targetText, target)) return null;
        var tl = TextNormalizer.Normalize(targetText, target);
        if (!TextNormalizer.IsValidWord(tl, target)) return null;
        double targetLog;
        if (IsKnown(tl)) targetLog = 0;
        else if (UseAbbreviations && Abbreviations.Matches(target, tl, targetText)) targetLog = AbbreviationLogProb;
        else if (LookupRank(targetModel, tl) is int rank) targetLog = -Math.Log(rank);
        else if (TextNormalizer.LetterCount(tl, target) >= TrigramMinLength && targetModel.Score(tl) is var score && score >= TrigramFloor)
            targetLog = OovLogProb + score * (tl.Length + 1);
        else return null;
        double sourceLog = HasOddChars(sourceText, start, end)
            ? OovLogProb + sourceModel.Score(sourceNorm) * (sourceNorm.Length + 1) - OddCharsPenalty
            : SourceRank(sourceModel, sourceNorm) is int sourceRank
                ? -Math.Log(sourceRank)
                : OovLogProb + sourceModel.Score(sourceNorm) * (sourceNorm.Length + 1);
        return targetLog - sourceLog;
    }

    /// <summary>
    /// Символи, яких у звичайному слові не буває, але на клавішах кириличних літер (х, ї, Х, Ї, Б, Ю, апостроф,
    /// ґ): набране з ними — не слово мови набору, навіть якщо його літери щось означають («[d» — це «хв», а не «d»).
    /// </summary>
    private const string OddChars = "[]{}<>`~";
    public const double OddCharsPenalty = 5.0;

    private static bool HasOddChars(string text, int start, int end)
    {
        for (int i = start; i < end && i < text.Length; i++)
            if (OddChars.IndexOf(text[i]) >= 0) return true;
        return false;
    }

    /// <summary>Скорочення зі списку (Ж2: «розд.», «тис.», «грн») — як слово зі словника.</summary>
    public bool UseAbbreviations { get; set; } = true;

    /// <summary>
    /// Ж17: слово великими літерами до AcronymMaxLetters літер перетворюється лише тоді, коли в іншій розкладці
    /// воно — абревіатура зі списку (Core/Acronyms.cs). Вимкнено — як до v1.6: дві-три великі літери не чіпати.
    /// </summary>
    public bool UseAcronyms { get; set; } = true;

    public const int DefaultAcronymMaxLetters = 5;
    public int AcronymMaxLetters { get; set; } = DefaultAcronymMaxLetters;

    /// <summary>Літери слова (між знаками на краях), якщо їх 2+ і всі великі; інакше null.</summary>
    private static string? UpperLetters(string text, int start, int end)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = start; i < end && i < text.Length; i++)
        {
            char ch = text[i];
            if (TextNormalizer.IsApostrophe(ch)) return null;
            if (!char.IsLetter(ch)) continue;
            if (!char.IsUpper(ch)) return null;
            sb.Append(ch);
        }
        return sb.Length >= 2 ? sb.ToString() : null;
    }

    /// <summary>
    /// Мова, у якій набране великими — абревіатура зі списку. null — якщо це абревіатура мови набору або ні в
    /// якій іншій. Між українською й російською (США, ООН) — мова контексту, далі основна.
    /// </summary>
    private Lang? AcronymTarget(IReadOnlyList<KeyStroke> keys, Lang source, string upper, int start, int end, Lang? context)
    {
        if (Acronyms.Contains(source, upper)) return null;
        var found = new List<Lang>();
        foreach (var lang in EnabledLanguages())
        {
            if (lang == source) continue;
            var rendered = _converter.Render(keys, lang);
            if (!Converter.IsConvertible(rendered) || !EdgesAreMarks(rendered, start, end)) continue;
            if (UpperLetters(rendered, start, end) is string target && target.Length == upper.Length
                && (Acronyms.Contains(lang, target) || IsKnown(target)))
                found.Add(lang);
        }
        if (found.Count <= 1) return found.Count == 1 ? found[0] : null;
        if (context is Lang ctx && found.Contains(ctx)) return ctx;
        var primary = _options.EffectivePrimaryCyrillic;
        return found.Contains(primary) ? primary : found[0];
    }

    /// <summary>Слово великими до AcronymMaxLetters літер, яке не можна перетворити на target за списком абревіатур.</summary>
    private bool IsUnlistedAcronym(IReadOnlyList<KeyStroke> keys, string sourceText, Lang source, Lang target, int start, int end)
    {
        if (!UseAcronyms) return IsShortAbbreviation(sourceText);
        if (UpperLetters(sourceText, start, end) is not string upper || upper.Length > AcronymMaxLetters) return false;
        return AcronymTarget(keys, source, upper, start, end, target) != target;
    }

    /// <summary>Набране — коротке слово великими, яке підпадає під правило абревіатур.</summary>
    private bool IsAcronymShaped(string sourceText, int start, int end) =>
        UseAcronyms && UpperLetters(sourceText, start, end) is string up && up.Length <= AcronymMaxLetters;

    /// <summary>
    /// Ж9: слово поза словником від TypoMinLetters літер, яке після перетворення на відстані однієї одруківки від
    /// слова словника з рангом до TypoRankLimit («ghbdtnf» → «приветa»), — кандидат за правилом триграм, якщо набране
    /// саме не схоже на одруківку слова своєї мови. 0 — вимкнено.
    /// </summary>
    public const int DefaultTypoRankLimit = 100000;
    public int TypoRankLimit { get; set; } = DefaultTypoRankLimit;
    public const int DefaultTypoMinLetters = 6;
    public int TypoMinLetters { get; set; } = DefaultTypoMinLetters;

    /// <summary>Ж9: перетворене має бути схожішим на свою мову (триграми), ніж набране — на свою, щонайменше на стільки.</summary>
    public const double DefaultTypoMargin = 0.5;
    public double TypoMargin { get; set; } = DefaultTypoMargin;

    /// <summary>Ж9: набране — слово мови набору з одруківкою (сусід у словнику з рангом до TypoRankLimit).</summary>
    private bool IsSourceTypo(LanguageModel sourceModel, string sourceNorm) =>
        TypoRankLimit > 0 && sourceModel.NeighborRank(sourceNorm, TypoRankLimit) > 0;

    /// <summary>
    /// Ж14: слово, яке не пройшло жодного правила, перетворюється, якщо його виграш (Gain) не менший за цей.
    /// double.PositiveInfinity — вимкнено.
    /// </summary>
    public const double DefaultSingleGainThreshold = 8.0;
    public double SingleGainThreshold { get; set; } = DefaultSingleGainThreshold;
    public int SingleGainMinLetters { get; set; } = 2;

    public const int DefaultTrigramMinLength = 5;
    public const double DefaultTrigramMargin = 0.5;
    public const double DefaultTrigramFloor = -3.5;

    /// <summary>Від скількох літер діє правило триграм.</summary>
    public int TrigramMinLength { get; set; } = DefaultTrigramMinLength;

    /// <summary>На скільки (лог. імовірності на символ) перетворене слово має бути схожішим на свою мову, ніж набране — на свою.</summary>
    public double TrigramMargin { get; set; } = DefaultTrigramMargin;

    /// <summary>Нижча оцінка перетвореного слова — не слово взагалі.</summary>
    public double TrigramFloor { get; set; } = DefaultTrigramFloor;

    /// <summary>
    /// Попереднє слово (до 3 літер) перетворюється разом із наступним, лише якщо після перетворення воно серед
    /// стількох найчастіших слів. Підібрано стендом точності.
    /// </summary>
    public const int DefaultFollowRankLimit = 300;
    public int FollowRankLimit { get; set; } = DefaultFollowRankLimit;

    /// <summary>
    /// Попереднє слово, що саме є у словнику мови набору, перетворюється, лише якщо після перетворення воно
    /// частіше в стільки разів («s» → «і»). 0 — такі слова не чіпати.
    /// </summary>
    public const int DefaultFollowDominance = 10;
    public int FollowDominance { get; set; } = DefaultFollowDominance;

    /// <summary>Скільки попередніх слів щонайбільше перетворюється разом зі словом.</summary>
    public const int DefaultFollowMaxWords = 3;
    public int FollowMaxWords { get; set; } = DefaultFollowMaxWords;

    /// <summary>Найбільша пауза між словами (мс), після якої попередні слова вже не перетворюються.</summary>
    public const int FollowPauseMs = 5000;

    // ---- Словник сеансу (аудит 2026-11-11, рекомендація 2) ----

    /// <summary>
    /// Слова поза словником, які користувач двічі набрав і лишив (GitHub, назви, терміни): до кінця сеансу вони як
    /// «Мої слова» — набрані правильно не міняються, набрані не в тій розкладці виправляються. Лише в пам'яті.
    /// </summary>
    public bool UseSessionWords { get; set; } = true;
    /// <summary>Чи вчитися зараз (стенд вчиться лише з правильно набраних рядків).</summary>
    public bool SessionLearning { get; set; } = true;
    public const int SessionWordsLimit = 5000;
    public const int SessionWordRepeats = 2;
    private readonly HashSet<string> _sessionWords = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _sessionCounts = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<string> SessionWords => _sessionWords;

    private bool IsKnown(string normalized) =>
        _options.KnownWords.Contains(normalized) || (UseSessionWords && _sessionWords.Contains(normalized));

    /// <summary>Слово набрано й лишено без виправлення: врахувати для словника сеансу.</summary>
    public void NoteKeptWord(IReadOnlyList<KeyStroke> keys, Lang source)
    {
        if (!UseSessionWords || !SessionLearning || _models is not { } models || !models.TryGetValue(source, out var model)) return;
        if (SessionCandidate(keys, source, model) is not string norm || _sessionWords.Contains(norm)) return;
        int n = _sessionCounts.GetValueOrDefault(norm) + 1;
        if (n < SessionWordRepeats)
        {
            if (_sessionCounts.Count < SessionWordsLimit) _sessionCounts[norm] = n;
            return;
        }
        _sessionCounts.Remove(norm);
        if (_sessionWords.Count < SessionWordsLimit) _sessionWords.Add(norm);
    }

    /// <summary>Слово вручну перетворено: набране було помилкою, а не терміном.</summary>
    public void ForgetWord(IReadOnlyList<KeyStroke> keys, Lang source)
    {
        var norm = TextNormalizer.Normalize(_converter.Render(keys, source), source);
        _sessionCounts.Remove(norm);
        _sessionWords.Remove(norm);
    }

    public void ClearSessionWords()
    {
        _sessionCounts.Clear();
        _sessionWords.Clear();
    }

    private string? SessionCandidate(IReadOnlyList<KeyStroke> keys, Lang source, LanguageModel model)
    {
        var (start, end) = Core(keys);
        if (end - start < 3) return null;
        for (int i = start; i < end; i++)
            if (VirtualKeys.IsDigit(keys[i].Vk)) return null;
        var text = _converter.Render(keys, source);
        if (!Converter.IsConvertible(text)) return null;
        var norm = TextNormalizer.Normalize(text, source);
        if (!TextNormalizer.IsValidWord(norm, source) || TextNormalizer.LetterCount(norm, source) < 3) return null;
        if (LookupRank(model, norm) is not null || IsKnown(norm) || _options.ExcludedWords.Contains(norm)) return null;
        // Набране має бути схожим на свою мову, а не на іншу: інакше це сміття не в тій розкладці.
        foreach (var lang in EnabledLanguages())
            if (lang != source && Gain(keys, source, lang) is double g && g > 0) return null;
        return model.Score(norm) >= TrigramFloor ? norm : null;
    }

    // ---- Правила аудиту 2026-11-11 (А1–А6), перевірені стендом ----

    /// <summary>А1: «дві великі» (OAuth → Oauth) лише тоді, коли виправлене слово є у словнику хоч однієї мови.</summary>
    public bool TwoCapitalsNeedWord { get; set; } = true;

    /// <summary>А2: ціль, у якої на краях символи, що не бувають біля слова («руб.» → «he,/»), відкидається.</summary>
    public bool RejectJunkEdges { get; set; } = true;

    /// <summary>А3: мішаний регістр (ПшеРги → GitHub) — якщо всі частини є словами чи відомими абревіатурами.</summary>
    public bool UseCamelCase { get; set; } = true;
    public const int DefaultCamelPartRank = 30000;
    public int CamelPartRank { get; set; } = DefaultCamelPartRank;

    /// <summary>А4: абревіатура великими, неможлива в кирилиці (Ь, Ъ, початкові Й, Ы, И), — англійська.</summary>
    public bool UseAcronymShape { get; set; } = true;

    /// <summary>А5: знак у кінці («один,») дозволено, якщо клавіша дає знак в обох прочитаннях.</summary>
    public bool SharedTrailingMarks { get; set; } = true;

    /// <summary>А6: оцінка триграм словоформи — без апострофа.</summary>
    public bool ApostropheFreeFormScore { get; set; } = true;

    /// <summary>
    /// Як IsAllLetters, але до двох знаків у кінці дозволено, якщо клавіша дає знак в обох прочитаннях
    /// («jlby?» — «один,»): ядро слова тоді те саме в обох мовах.
    /// </summary>
    private bool IsLettersThenSharedMarks(string rendered, string sourceText, int start, int end)
    {
        if (!SharedTrailingMarks) return IsAllLetters(rendered, start, end);
        int stop = Math.Min(end, rendered.Length);
        for (int n = 0; n < 2 && stop > start + 1 && ".,;:!?".IndexOf(rendered[stop - 1]) >= 0
             && stop - 1 < sourceText.Length && !char.IsLetter(sourceText[stop - 1]); n++) stop--;
        return IsAllLetters(rendered, start, stop);
    }

    /// <summary>Слово (після виправлення регістру) є словом хоча б в одній увімкненій мові.</summary>
    public bool IsWordInAnyReading(IReadOnlyList<KeyStroke> keys)
    {
        var models = _models;
        if (models is null) return true;
        foreach (var lang in EnabledLanguages())
        {
            if (!models.TryGetValue(lang, out var m)) continue;
            var text = _converter.Render(keys, lang);
            if (!Converter.IsConvertible(text)) continue;
            var norm = TextNormalizer.Normalize(text, lang);
            // Технічні назви (OAuth, FFmpeg) мають свій регістр — для «двох великих» вони не слова словника.
            if (norm.Length > 0 && !LanguageModel.TechWords.Contains(norm)
                && (LookupRank(m, norm) is not null || IsKnown(norm))) return true;
        }
        return false;
    }

    private const string EdgeTrailOk = ".,;:!?)]}>\"'";
    private const string EdgeLeadOk = "([{<\"'";

    /// <summary>У перетвореному між знаками цифрового ряду є символи, які не бувають на краю слова («he,/»).</summary>
    private static bool HasJunkEdge(string rendered, int start, int end, Lang lang)
    {
        int stop = Math.Min(end, rendered.Length);
        int first = start, last = stop - 1;
        while (first < stop && !TextNormalizer.IsAlphabetLetter(rendered[first], lang))
        {
            if (EdgeLeadOk.IndexOf(rendered[first]) < 0) return true;
            first++;
        }
        while (last >= first && !TextNormalizer.IsAlphabetLetter(rendered[last], lang))
        {
            if (EdgeTrailOk.IndexOf(rendered[last]) < 0) return true;
            last--;
        }
        return false;
    }

    private Lang? CamelTarget(IReadOnlyList<KeyStroke> keys, Lang source, string sourceText, int start, int end)
    {
        var models = _models;
        if (models is null || !models.TryGetValue(source, out var sourceModel)) return null;
        var sourceNorm = TextNormalizer.Normalize(sourceText, source);
        if (sourceNorm.Length == 0 || sourceModel.Contains(sourceNorm) || IsKnown(sourceNorm)
            || _options.ExcludedWords.Contains(sourceNorm)) return null;
        Lang? found = null;
        foreach (var lang in EnabledLanguages())
        {
            if (lang == source || (source != Lang.En && lang != Lang.En) || !models.TryGetValue(lang, out var model)) continue;
            var rendered = _converter.Render(keys, lang);
            if (!Converter.IsConvertible(rendered) || !EdgesAreMarks(rendered, start, end)) continue;
            if (!AllCamelParts(rendered, start, end, lang, model)) continue;
            if (found is not null) return null;
            found = lang;
        }
        if (found is not null && AllCamelParts(sourceText, start, end, source, sourceModel)) return null;
        return found;
    }

    private bool AllCamelParts(string text, int start, int end, Lang lang, LanguageModel model)
    {
        int parts = 0;
        int i = start;
        int stop = Math.Min(end, text.Length);
        for (int n = 0; n < 2 && stop > i && ".,;:!?".IndexOf(text[stop - 1]) >= 0; n++) stop--;
        if (stop - i < 4) return false;
        while (i < stop)
        {
            if (!TextNormalizer.IsAlphabetLetter(text[i], lang)) return false;
            if (char.IsUpper(text[i]))
            {
                int k = i;
                while (k < stop && char.IsUpper(text[k]) && TextNormalizer.IsAlphabetLetter(text[k], lang)) k++;
                int acr = k < stop && char.IsLower(text[k]) ? k - 1 : k;
                if (acr - i >= 2)
                {
                    if (!Acronyms.Contains(lang, text[i..acr])) return false;
                    parts++;
                    i = acr;
                    continue;
                }
            }
            int j = i + 1;
            while (j < stop && char.IsLower(text[j]) && TextNormalizer.IsAlphabetLetter(text[j], lang)) j++;
            if (j < stop && !TextNormalizer.IsAlphabetLetter(text[j], lang)) return false;
            var part = text[i..j].ToLowerInvariant();
            if (part.Length < 3 || model.GetRank(part) is not int r || r > CamelPartRank) return false;
            parts++;
            i = j;
        }
        return parts >= 2;
    }

    private Lang? ShapeAcronymTarget(IReadOnlyList<KeyStroke> keys, Lang source, string upper, string sourceNorm,
        LanguageModel sourceModel, int start, int end)
    {
        if (!source.IsCyrillic() || !_converter.Has(Lang.En)) return null;
        bool impossible = upper.IndexOf('Ь') >= 0 || upper.IndexOf('Ъ') >= 0 || upper[0] is 'Й' or 'Ы'
            || (source == Lang.Uk && upper[0] == 'И');
        if (!impossible) return null;
        if (sourceModel.Contains(sourceNorm) || Acronyms.Contains(source, upper)) return null;
        var rendered = _converter.Render(keys, Lang.En);
        if (!Converter.IsConvertible(rendered) || !EdgesAreMarks(rendered, start, end)) return null;
        int stop = Math.Min(end, rendered.Length);
        if (stop - start < 2) return null;
        for (int i = start; i < stop; i++)
            if (!(rendered[i] is >= 'A' and <= 'Z')) return null;
        return Lang.En;
    }

    private readonly Converter _converter;
    private readonly EngineOptions _options;
    private volatile IReadOnlyDictionary<Lang, LanguageModel>? _models;

    public Detector(Converter converter, EngineOptions options, IReadOnlyDictionary<Lang, LanguageModel>? models = null)
    {
        _converter = converter;
        _options = options;
        _models = models;
    }

    /// <summary>Словники завантажено: до цього автоматика вимкнена.</summary>
    public bool Ready => _models is not null;

    public void SetModels(IReadOnlyDictionary<Lang, LanguageModel> models) => _models = models;

    /// <summary>Завантажені моделі (null — ще ні).</summary>
    public IReadOnlyDictionary<Lang, LanguageModel>? Models => _models;

    /// <summary>Мови, увімкнені для логіки (En, Uk, Ru за налаштуванням), для яких є таблиця.</summary>
    public IReadOnlyList<Lang> EnabledLanguages()
    {
        var list = new List<Lang>(3);
        foreach (var l in new[] { Lang.En, Lang.Uk, Lang.Ru })
        {
            if (l == Lang.Ru && !_options.RussianEnabled) continue;
            if (_converter.Has(l)) list.Add(l);
        }
        return list;
    }

    public enum Rule { None, Dictionary, Known, Trigrams }

    /// <param name="Abbreviation">Пройшло як скорочення зі списку (Rule.Dictionary), а не як слово словника.</param>
    public readonly record struct Candidate(Lang Lang, string Text, Rule Rule, int Impossible, bool Abbreviation = false);

    private static readonly char[] ForbiddenChars = { '@', '\\', '_', '#', '$', '%', '&', '=' };

    // Знаки з цифрового ряду (Shift+цифра), з якими слово лишається словом: «(привіт», «привіт!», «привіт?».
    // Оцінюються в мові, на яку перетворюємо: людина тисне клавішу знака тієї мови, якою думає.
    private const string LeadingMarks = "(\"";
    // Кома, крапка й крапка з комою можуть стояти лише після дужки чи лапок цифрового ряду («слово),»), див. Core.
    private const string TrailingMarks = "!?\");:.,";

    private static bool IsShiftedDigitRow(KeyStroke k) => k.Shift && k.Vk is >= VirtualKeys.D0 and <= VirtualKeys.D9;

    /// <summary>Клавіші розділових знаків, що можуть іти після дужки: «),» «).» «):» (у кирилиці це Б, Ю, Ж і крапка).</summary>
    private static bool IsPunctuationKey(KeyStroke k) =>
        k.Vk is VirtualKeys.OemComma or VirtualKeys.OemPeriod or VirtualKeys.Oem2 or VirtualKeys.Oem1;

    /// <summary>
    /// Межі слова без знаків цифрового ряду на краях. До двох клавіш розділових знаків після знака цифрового ряду
    /// («(учасники),», «word).») теж за межами: після дужки літера слова вже не йде (K-04, аудит 2026-11-11).
    /// </summary>
    private static (int Start, int End) Core(IReadOnlyList<KeyStroke> keys)
    {
        int start = 0, end = keys.Count;
        while (start < end && IsShiftedDigitRow(keys[start])) start++;
        if (StripAfterBracket)
        {
            int e = end;
            for (int n = 0; n < 2 && e > start + 1 && !IsShiftedDigitRow(keys[e - 1]) && IsPunctuationKey(keys[e - 1]); n++) e--;
            if (e < end && IsShiftedDigitRow(keys[e - 1])) end = e;
        }
        while (end > start && IsShiftedDigitRow(keys[end - 1])) end--;
        return (start, end);
    }

    /// <summary>K-04: знаки після дужки («правил),») — за межами слова. Статичне, бо Core статичний; для стенда.</summary>
    public static bool StripAfterBracket { get; set; } = true;

    /// <summary>
    /// Межі слова без знаків, набраних на літерних клавішах: до двох у кінці й один на початку, якщо в мові набору
    /// клавіша дає літеру, а в іншій увімкненій мові — розділовий знак (англійські «:» і «"» в українській — «Ж» і «Є»).
    /// </summary>
    private (int Start, int End) LetterKeyMarks(IReadOnlyList<KeyStroke> keys, Lang source, int start, int end)
    {
        bool IsMark(KeyStroke k)
        {
            var own = _converter.Render(new[] { k }, source);
            if (own.Length != 1 || !char.IsLetter(own[0])) return false;
            foreach (var lang in EnabledLanguages())
            {
                if (lang == source) continue;
                var other = _converter.Render(new[] { k }, lang);
                if (other.Length == 1 && (char.IsPunctuation(other[0]) || char.IsSymbol(other[0]))) return true;
            }
            return false;
        }
        int s = start, e = end;
        if (s < e && IsMark(keys[s])) s++;
        for (int n = 0; n < 2 && e > s && IsMark(keys[e - 1]); n++) e--;
        return (s, e);
    }

    /// <summary>Автоматичне рішення на пробілі. null — нічого не робити.</summary>
    public Lang? Decide(IReadOnlyList<KeyStroke> keys, Lang source) => Decide(keys, source, out _);

    /// <summary>
    /// Автоматичне рішення; rule — правило, за яким обрано мову (впевненість рішення); context — кирилична мова
    /// щойно набраних слів (українська чи російська), якщо відома.
    /// </summary>
    public Lang? Decide(IReadOnlyList<KeyStroke> keys, Lang source, out Rule rule, Lang? context = null) =>
        Decide(keys, source, out rule, out _, context);

    /// <summary>
    /// Те саме з причиною (Е11): за яким правилом виправлено або чому ні. Причина на саме рішення не впливає.
    /// </summary>
    public Lang? Decide(IReadOnlyList<KeyStroke> keys, Lang source, out Rule rule, out DecisionReason reason, Lang? context = null)
    {
        rule = Rule.None;
        reason = DecisionReason.NotReady;
        var models = _models;
        if (models is null) return null;
        reason = DecisionReason.NotAWord;
        if (keys.Count == 0) return null;
        reason = DecisionReason.NotReady;
        if (!models.TryGetValue(source, out var sourceModel)) return null;

        // 6.2: жорсткі правила.
        // Цифри й знаки цифрового ряду всередині слова — не чіпати; знаки на краях дозволені (див. Evaluate).
        var (start, end) = Core(keys);
        reason = DecisionReason.Symbols;
        if (start == end) return null;
        for (int i = start; i < end; i++)
            if (VirtualKeys.IsDigit(keys[i].Vk))
            {
                // Shift+цифра — знак (@, #, %), без Shift — цифра.
                reason = keys[i].Shift ? DecisionReason.Symbols : DecisionReason.Digits;
                return null;
            }

        var sourceText = _converter.Render(keys, source);
        reason = DecisionReason.Symbols;
        if (!Converter.IsConvertible(sourceText)) return null;
        if (sourceText.IndexOfAny(ForbiddenChars, start, end - start) >= 0 || sourceText.Contains(":/")) return null;

        var sourceNorm = TextNormalizer.Normalize(sourceText, source);
        if (sourceNorm.Length == 0) return null;
        // «руддщЖ» — це «hello:»: велика літера на краю буває знаком, набраним з Shift на літерній клавіші.
        bool marksOnLetters = false;
        // Лише ядро: «ршпр)Ж» — це «high):», велика Ж після дужки — двокрапка, а не регістр слова.
        if (IsMixedCase(sourceText[start..Math.Min(end, sourceText.Length)]) || (end == keys.Count && IsMixedCase(sourceText)))
        {
            var (ps, pe) = LetterKeyMarks(keys, source, start, end);
            reason = DecisionReason.MixedCase;
            if (pe - ps < 3 || (ps == start && pe == end) || IsMixedCase(sourceText[ps..pe]))
            {
                if (UseCamelCase && CamelTarget(keys, source, sourceText, start, end) is Lang camel)
                {
                    rule = Rule.Dictionary;
                    return Different(keys, sourceText, camel, DecisionReason.Dictionary, out reason);
                }
                return null;
            }
            marksOnLetters = true;
        }
        reason = DecisionReason.ExcludedWord;
        if (_options.ExcludedWords.Contains(sourceNorm)) return null;
        reason = DecisionReason.KnownWord;
        if (IsKnown(sourceNorm)) return null;
        // Скорочення мови набору лишається («тис.» — не «тыс.»).
        reason = DecisionReason.SourceAbbreviation;
        if (UseAbbreviations && Abbreviations.Matches(source, sourceNorm, sourceText)) return null;
        // Ж17: коротке слово великими літерами — лише за списком абревіатур («ЗВА» → «PDF»), інакше не чіпати.
        if (UseAcronyms && UpperLetters(sourceText, start, end) is string upper && upper.Length <= AcronymMaxLetters)
        {
            reason = DecisionReason.UnlistedAcronym;
            if (AcronymTarget(keys, source, upper, start, end, context) is not Lang acronymLang)
            {
                if (UseAcronymShape && ShapeAcronymTarget(keys, source, upper, sourceNorm, sourceModel, start, end) is Lang shaped)
                {
                    rule = Rule.Dictionary;
                    return Different(keys, sourceText, shaped, DecisionReason.Acronym, out reason);
                }
                return null;
            }
            rule = Rule.Dictionary;
            return Different(keys, sourceText, acronymLang, DecisionReason.Acronym, out reason);
        }

        var candidates = Evaluate(keys, source, sourceNorm, sourceModel, models);
        bool anyPassed = candidates.Any(c => c.Rule != Rule.None);
        // Знак на літерній клавіші — лише за словником: інакше «гаражЖ» міг би стати чим завгодно.
        if (marksOnLetters)
            candidates = candidates.Where(c => c.Rule is Rule.Dictionary or Rule.Known).ToList();
        // Між українською й російською: набране, схоже на словоформу своєї мови, або набране посеред тексту
        // цією ж мовою, не чіпаємо («тексті», «місті», «році»).
        bool nativeForm = false;
        if (source.IsCyrillic() && candidates.Any(c => c.Lang.IsCyrillic() && c.Rule != Rule.Known)
            && (context == source || sourceModel.Score(sourceNorm) >= CyrillicFormFloor))
        {
            candidates = candidates.Where(c => !c.Lang.IsCyrillic() || c.Rule == Rule.Known).ToList();
            nativeForm = true;
        }
        // Глосарій і особистий словник сильніші за словник мови, у якій набрано.
        var known = candidates.Where(c => c.Rule == Rule.Known).ToList();
        if (known.Count == 1)
        {
            rule = Rule.Known;
            return Different(keys, sourceText, known[0].Lang, DecisionReason.Known, out reason);
        }
        if (!HasOddChars(sourceText, start, end) && SourceRank(sourceModel, sourceNorm) is int sourceRank)
        {
            reason = DecisionReason.InDictionary;
            if (RankDominance <= 0) return null;
            int dominance = DominanceFor(TextNormalizer.LetterCount(sourceNorm, source));
            // Між українською й російською перевага рангу нічого не доводить («ті» — не «ты»).
            candidates = candidates.Where(c => c.Rule == Rule.Dictionary
                && (source == Lang.En || c.Lang == Lang.En)
                && models[c.Lang].GetRank(c.Text) is int rank && (long)rank * dominance <= sourceRank
                // Лише коли всі клавіші слова дають літери: «рух» — це не «he[».
                && IsLettersThenSharedMarks(_converter.Render(keys, c.Lang), sourceText, start, end)).ToList();
            if (candidates.Count == 0) return null;
        }
        // Коротке слово великими літерами — абревіатура (ШІ, ПК, HR), а не «IS» не в тій розкладці.
        // Знайдено стендом точності: «ШІ» було найчастішим хибним виправленням.
        reason = DecisionReason.UnlistedAcronym;
        if (IsShortAbbreviation(sourceText)) return null;
        if (Choose(candidates, context) is not Lang chosen)
        {
            // Ж14: жодне правило каскаду не спрацювало — одна оцінка (виграш за WordLogProb) для пар з англійською.
            if (!double.IsPositiveInfinity(SingleGainThreshold) && !marksOnLetters)
            {
                Lang? best = null;
                double bestGain = SingleGainThreshold;
                foreach (var lang in EnabledLanguages())
                {
                    if (lang == source || (source != Lang.En && lang != Lang.En)) continue;
                    var rendered = _converter.Render(keys, lang);
                    // Усі клавіші слова мають давати літери: «руб.» — це не «he,/».
                    if (!IsLettersThenSharedMarks(rendered, sourceText, start, end)) continue;
                    if (Gain(keys, source, lang) is double g && g >= bestGain && TextNormalizer.LetterCount(TextNormalizer.Normalize(rendered, lang), lang) >= SingleGainMinLetters)
                    {
                        bestGain = g;
                        best = lang;
                    }
                }
                if (best is Lang b)
                {
                    rule = Rule.Trigrams;
                    return Different(keys, sourceText, b, DecisionReason.Trigrams, out reason);
                }
            }
            reason = candidates.Any(c => c.Rule != Rule.None) ? DecisionReason.Ambiguous
                : anyPassed && nativeForm ? DecisionReason.NativeForm
                : anyPassed ? DecisionReason.MixedCase // відсіяв знак на літерній клавіші
                : TextNormalizer.LetterCount(sourceNorm, source) <= Math.Max(3, _options.MinWordLength - 1)
                    ? DecisionReason.ShortWord
                    : DecisionReason.NotAWord;
            return null;
        }
        var winner = candidates.FirstOrDefault(c => c.Lang == chosen);
        rule = winner.Rule;
        var why = rule switch
        {
            Rule.Known => DecisionReason.Known,
            Rule.Trigrams => DecisionReason.Trigrams,
            _ => winner.Abbreviation ? DecisionReason.Abbreviation : DecisionReason.Dictionary
        };
        return Different(keys, sourceText, chosen, why, out reason);
    }

    /// <summary>
    /// Попереднє слово, набране в тій самій розкладці, можна перетворити разом зі словом, яке щойно впевнено
    /// виправлено на target: поодинці воно неясне («z», «yt»), але після перетворення — часте слово мови target,
    /// а в мові набору або не слово, або значно рідше.
    /// </summary>
    /// <summary>K-10: слова з клавіш знаків у групі з упевненим словом.</summary>
    public bool FollowPunctuationWords { get; set; } = true;

    private bool PunctuationWordFollows(string targetText, Lang target, LanguageModel targetModel, int start, int end)
    {
        if (!EdgesAreMarks(targetText, start, end)) return false;
        var tl = TextNormalizer.Normalize(targetText, target);
        if (!TextNormalizer.IsValidWord(tl, target) || TextNormalizer.LetterCount(tl, target) != end - start) return false;
        return targetModel.GetRank(tl) is int rank && rank <= FollowRankLimit;
    }

    public bool CanFollow(IReadOnlyList<KeyStroke> keys, Lang source, Lang target)
    {
        var models = _models;
        if (models is null || keys.Count == 0 || source == target) return false;
        if (!models.TryGetValue(source, out var sourceModel) || !models.TryGetValue(target, out var targetModel)) return false;
        var (start, end) = Core(keys);
        if (start == end) return false;
        for (int i = start; i < end; i++)
            if (VirtualKeys.IsDigit(keys[i].Vk)) return false;

        var sourceText = _converter.Render(keys, source);
        var targetText = _converter.Render(keys, target);
        if (!Converter.IsConvertible(sourceText) || !Converter.IsConvertible(targetText)) return false;
        if (sourceText.IndexOfAny(ForbiddenChars) >= 0 || sourceText == targetText) return false;
        if (IsMixedCase(sourceText) || IsUnlistedAcronym(keys, sourceText, source, target, start, end)) return false;
        var sourceNorm = TextNormalizer.Normalize(sourceText, source);
        // K-10: слово лише з клавіш знаків («]]» — «її», «'» — «є») само не вирішується ніколи, а поруч
        // з упевненим словом — якщо в цільовій мові це часте слово.
        if (sourceNorm.Length == 0) return FollowPunctuationWords && PunctuationWordFollows(targetText, target, targetModel, start, end);
        if (_options.ExcludedWords.Contains(sourceNorm) || IsKnown(sourceNorm)) return false;
        if (IsAcronymShaped(sourceText, start, end)) return EdgesAreMarks(targetText, start, end);
        if (!EdgesAreMarks(targetText, start, end)) return false;
        var tl = TextNormalizer.Normalize(targetText, target);
        if (!TextNormalizer.IsValidWord(tl, target)) return false;
        if (IsKnown(tl)) return true;
        if (UseAbbreviations && Abbreviations.Matches(target, tl, targetText) && sourceModel.GetRank(sourceNorm) is null) return true;
        if (targetModel.GetRank(tl) is not int rank) return false;
        if (TextNormalizer.LetterCount(tl, target) <= 3 && rank > FollowRankLimit) return false;
        if (sourceModel.GetRank(sourceNorm) is int sourceRank)
            return FollowDominance > 0 && (long)rank * FollowDominance <= sourceRank;
        return true;
    }

    /// <summary>
    /// Слово, яке в обох розкладках виглядає однаково («стандарт» українською і російською), виправляти
    /// нема чого: заміна лише перемкнула б мову посеред тексту.
    /// </summary>
    private Lang? Different(IReadOnlyList<KeyStroke> keys, string sourceText, Lang target) =>
        _converter.Render(keys, target) == sourceText ? null : target;

    private Lang? Different(IReadOnlyList<KeyStroke> keys, string sourceText, Lang target, DecisionReason why,
        out DecisionReason reason)
    {
        var result = Different(keys, sourceText, target);
        reason = result is null ? DecisionReason.SameSpelling : why;
        return result;
    }

    private static bool IsAllLetters(string rendered, int start, int end)
    {
        for (int i = start; i < end && i < rendered.Length; i++)
            if (!char.IsLetter(rendered[i])) return false;
        return true;
    }

    /// <summary>Дві-три літери, усі великі.</summary>
    public static bool IsShortAbbreviation(string text)
    {
        int letters = 0;
        foreach (char ch in text)
        {
            if (!char.IsLetter(ch)) continue;
            if (!char.IsUpper(ch)) return false;
            letters++;
        }
        return letters is 2 or 3;
    }

    /// <summary>
    /// Слово в цій розкладці справжнє: є у словнику мови, а жодне перетворення не проходить правил.
    /// На такому слові зупиняється перетворення всієї фрази.
    /// </summary>
    public bool IsPlainSourceWord(IReadOnlyList<KeyStroke> keys, Lang source)
    {
        var models = _models;
        if (models is null || !models.TryGetValue(source, out var sourceModel)) return false;
        var sourceNorm = TextNormalizer.Normalize(_converter.Render(keys, source), source);
        if (sourceNorm.Length == 0) return false;
        if (!sourceModel.Contains(sourceNorm) && !IsKnown(sourceNorm)) return false;
        return Choose(Evaluate(keys, source, sourceNorm, sourceModel, models)) is null;
    }

    /// <summary>
    /// Найкращий кандидат для ручного перетворення (8.1): за 6.4–6.5, а якщо жоден не пройшов,
    /// то мова з найменшою кількістю неможливих біграм.
    /// </summary>
    public Lang BestManualTarget(IReadOnlyList<KeyStroke> keys, Lang source)
    {
        var langs = EnabledLanguages().Where(l => l != source).ToList();
        var fallback = source == Lang.En ? _options.EffectivePrimaryCyrillic : Lang.En;
        if (!langs.Contains(fallback) && langs.Count > 0) fallback = langs[0];
        var models = _models;
        if (models is null || !models.TryGetValue(source, out var sourceModel) || langs.Count == 0) return fallback;

        var sourceNorm = TextNormalizer.Normalize(_converter.Render(keys, source), source);
        var candidates = Evaluate(keys, source, sourceNorm, sourceModel, models);
        if (Choose(candidates) is Lang chosen) return chosen;

        Lang best = fallback;
        int bestScore = int.MaxValue;
        foreach (var lang in langs)
        {
            int score = int.MaxValue - 1;
            if (models.TryGetValue(lang, out var model))
            {
                var text = TextNormalizer.Normalize(_converter.Render(keys, lang), lang);
                if (TextNormalizer.IsValidWord(text, lang)) score = model.CountImpossible(text);
            }
            if (score < bestScore || (score == bestScore && lang == fallback))
            {
                best = lang;
                bestScore = score;
            }
        }
        return best;
    }

    /// <summary>Кандидати 6.4 (і ті, що не пройшли: Rule.None).</summary>
    public List<Candidate> Evaluate(IReadOnlyList<KeyStroke> keys, Lang source, string sourceNorm,
        LanguageModel sourceModel, IReadOnlyDictionary<Lang, LanguageModel> models)
    {
        var result = new List<Candidate>();
        double sourceScore = sourceModel.Score(sourceNorm);
        var (edgeStart, edgeEnd) = Core(keys);
        foreach (var lang in EnabledLanguages())
        {
            if (lang == source || !models.TryGetValue(lang, out var model)) continue;
            var rendered = _converter.Render(keys, lang);
            if (!Converter.IsConvertible(rendered)) continue;
            if (!EdgesAreMarks(rendered, edgeStart, edgeEnd)) continue;
            if (ApostropheAtEdge(rendered, lang)) continue;
            if (RejectJunkEdges && HasJunkEdge(rendered, edgeStart, edgeEnd, lang)) continue;
            var tl = TextNormalizer.Normalize(rendered, lang);
            if (!TextNormalizer.IsValidWord(tl, lang)) continue;
            int letters = TextNormalizer.LetterCount(tl, lang);
            int impossible = model.CountImpossible(tl);
            var rule = Rule.None;
            bool abbreviation = false;
            if (UseAbbreviations && !IsKnown(tl) && Abbreviations.Matches(lang, tl, rendered))
            {
                rule = Rule.Dictionary;
                abbreviation = true;
            }
            else if (letters >= _options.MinWordLength)
            {
                if (IsKnown(tl))
                    rule = Rule.Known;
                else if (model.GetRank(tl) is int rank && (letters > 3 || rank <= RankLimitFor(letters, lang)))
                    rule = Rule.Dictionary;
                // Ж7: словоформа з орфографічного словника, якої немає в частотному списку.
                else if (letters >= 4 && IsForm(lang, tl) && !sourceModel.Contains(sourceNorm) && !IsForm(source, sourceNorm))
                    rule = Rule.Trigrams;
                // Апостроф в англійському слові поза словником («ht'cnh») — це українська «є», а не слово.
                else if (lang == Lang.En && tl.Contains('\'')) { }
                // Слово поза словником: перетворене схоже на свою мову помітно більше, ніж набране — на свою.
                else if (letters >= TrigramMinLength && model.Score(tl) is var score && score >= TrigramFloor && score - sourceScore >= TrigramMargin)
                    rule = Rule.Trigrams;
                // Ж9: одна одруківка в слові іншої мови.
                else if (TypoRankLimit > 0 && letters >= TypoMinLetters && !tl.Contains('\'')
                         && model.Score(tl) - sourceScore >= TypoMargin
                         && model.NeighborRank(tl, TypoRankLimit) > 0 && !sourceModel.Contains(sourceNorm)
                         && !IsSourceTypo(sourceModel, sourceNorm))
                    rule = Rule.Trigrams;
            }
            result.Add(new Candidate(lang, tl, rule, impossible, abbreviation));
        }
        return result;
    }

    /// <summary>
    /// Українське чи російське слово не починається й не закінчується апострофом: у кириличних розкладках він на
    /// клавіші, де в іншій — «ё» чи «э» («to`» — це «ещё», а не «ещ'»). Нормалізація прибрала б апостроф і лишила
    /// уламок, який може бути у словнику. Усередині українського слова апостроф стоїть лише перед я, ю, є, ї:
    /// «К'лер» — це російське «Кёлер», набране в російській розкладці, а не українське слово.
    /// </summary>
    private static bool ApostropheAtEdge(string rendered, Lang lang)
    {
        if (lang == Lang.En) return false;
        int first = -1, last = -1;
        for (int i = 0; i < rendered.Length; i++)
        {
            if (!char.IsLetter(rendered[i]) && !TextNormalizer.IsApostrophe(rendered[i])) continue;
            if (first < 0) first = i;
            last = i;
        }
        if (first < 0) return false;
        if (TextNormalizer.IsApostrophe(rendered[first]) || TextNormalizer.IsApostrophe(rendered[last])) return true;
        if (lang != Lang.Uk || !LanguageModel.StrictUkApostrophe) return false;
        for (int i = first + 1; i < last; i++)
        {
            if (!TextNormalizer.IsApostrophe(rendered[i])) continue;
            if (!char.IsLetter(rendered[i - 1])) return true;
            if (char.ToLowerInvariant(rendered[i + 1]) is not ('я' or 'ю' or 'є' or 'ї')) return true;
        }
        return false;
    }

    private static bool EdgesAreMarks(string rendered, int start, int end)
    {
        for (int i = 0; i < start; i++)
            if (LeadingMarks.IndexOf(rendered[i]) < 0) return false;
        for (int i = end; i < rendered.Length; i++)
            if (TrailingMarks.IndexOf(rendered[i]) < 0) return false;
        return true;
    }

    /// <summary>
    /// Вибір 6.5. Між українською й російською, коли проходять обидві, — мова контексту (щойно набраних слів),
    /// а без нього — основна кирилична.
    /// </summary>
    public Lang? Choose(IReadOnlyList<Candidate> candidates, Lang? context = null)
    {
        var passed = candidates.Where(c => c.Rule != Rule.None).ToList();
        if (passed.Count == 0) return null;
        if (passed.Count == 1) return passed[0].Lang;

        var preferred = context is Lang ctx && ctx.IsCyrillic() ? ctx : _options.EffectivePrimaryCyrillic;
        bool bothCyrillic = passed.Count == 2 && passed.All(c => c.Lang.IsCyrillic());
        var byDictionary = passed.Where(c => c.Rule is Rule.Dictionary or Rule.Known).ToList();
        double bonus = context is not null ? CyrillicContextBonus : CyrillicPrimaryBonus;
        if (bothCyrillic && !double.IsPositiveInfinity(bonus) && passed.All(c => c.Rule != Rule.Known)
            && _models is { } models && models.TryGetValue(Lang.Uk, out var uk) && models.TryGetValue(Lang.Ru, out var ru))
        {
            var best = passed.Select(c => (c.Lang, Score: WordLogProb(c.Lang == Lang.Uk ? uk : ru, c.Text)
                + (c.Lang == preferred ? bonus : 0))).ToList();
            return best[0].Score >= best[1].Score ? best[0].Lang : best[1].Lang;
        }
        if (byDictionary.Count == 1)
        {
            var only = byDictionary[0];
            // Глосарій і особистий словник — завжди; словник іншої кириличної мови — лише без контексту.
            if (bothCyrillic && only.Rule != Rule.Known && only.Lang != preferred
                && (context is not null ? CyrillicPreferContext : CyrillicPreferPrimary))
                return preferred;
            return only.Lang;
        }
        if (byDictionary.Count == 2 && byDictionary.All(c => c.Lang.IsCyrillic())) return preferred;
        if (byDictionary.Count == 0 && bothCyrillic) return preferred;
        return null;
    }

    /// <summary>
    /// Ознака кириличної мови слова, набраного в розкладці lang: слово є у словнику лише однієї з двох мов.
    /// Для підказки контексту між українською й російською. null — не кирилиця, RU вимкнено або неясно.
    /// </summary>
    public Lang? CyrillicEvidence(IReadOnlyList<KeyStroke> keys, Lang lang)
    {
        var models = _models;
        if (models is null || !_options.RussianEnabled || !lang.IsCyrillic()) return null;
        if (!models.TryGetValue(Lang.Uk, out var uk) || !models.TryGetValue(Lang.Ru, out var ru)) return null;
        if (!_converter.Has(Lang.Uk) || !_converter.Has(Lang.Ru)) return null;
        var ukText = _converter.Render(keys, Lang.Uk);
        var ruText = _converter.Render(keys, Lang.Ru);
        if (!Converter.IsConvertible(ukText) || !Converter.IsConvertible(ruText)) return null;
        bool inUk = uk.Contains(TextNormalizer.Normalize(ukText, Lang.Uk));
        bool inRu = ru.Contains(TextNormalizer.Normalize(ruText, Lang.Ru));
        return inUk == inRu ? null : inUk ? Lang.Uk : Lang.Ru;
    }

    /// <summary>Велика літера не на першій позиції, і слово не все великими (iPhone, macOS).</summary>
    public static bool IsMixedCase(string text)
    {
        int letters = 0, upper = 0;
        bool upperInside = false;
        foreach (var ch in text)
        {
            if (!char.IsLetter(ch)) continue;
            if (char.IsUpper(ch))
            {
                upper++;
                if (letters > 0) upperInside = true;
            }
            letters++;
        }
        return upperInside && upper != letters;
    }
}
