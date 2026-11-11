namespace KeySwitcher.Core;

/// <summary>
/// Чому слово виправлено чи не виправлено (Е11, Ж18). Лише для діагностики й статистики: на самі рішення не впливає.
/// </summary>
public enum DecisionReason
{
    None,

    // Виправлено за правилом.
    Dictionary,
    Known,
    Trigrams,
    Acronym,
    Abbreviation,
    Joint,
    CapsLock,

    /// <summary>Автовиправлення скасовано (Pause або Backspace).</summary>
    Undone,

    // Не виправлено: умови, а не саме слово.
    Paused,
    Fullscreen,
    ExcludedProgram,
    PasswordField,
    Suppressed,
    ManualMode,
    NotReady,
    TooLong,
    SingleWordBeforeEnter,
    EnterOff,

    // Не виправлено: саме слово.
    ShortWord,
    InDictionary,
    UnlistedAcronym,
    MixedCase,
    Digits,
    Symbols,
    ExcludedWord,
    KnownWord,
    SourceAbbreviation,
    SameSpelling,
    NativeForm,
    Ambiguous,
    NotAWord
}

public static class DecisionReasons
{
    /// <summary>Причина означає зроблене автовиправлення.</summary>
    public static bool IsCorrection(this DecisionReason reason) =>
        reason is DecisionReason.Dictionary or DecisionReason.Known or DecisionReason.Trigrams or DecisionReason.Acronym
            or DecisionReason.Abbreviation or DecisionReason.Joint or DecisionReason.CapsLock;
}

/// <summary>
/// Рішення ядра на кінці слова або скасування — без тексту слова.
/// </summary>
/// <param name="Source">Розкладка, у якій набрано (null — невідомо, наприклад під час паузи).</param>
/// <param name="Target">Мова, на яку виправлено.</param>
/// <param name="Preceding">Скільки попередніх слів виправлено (чи скасовано) разом із цим.</param>
/// <param name="Undid">Для скасування: за яким правилом було виправлення.</param>
/// <param name="ByBackspace">Скасовано клавішею Backspace, а не гарячою клавішею.</param>
public sealed record EngineDecision(DecisionReason Reason, Lang? Source = null, Lang? Target = null, int Preceding = 0,
    DecisionReason Undid = DecisionReason.None, bool ByBackspace = false)
{
    public bool IsCorrection => Reason.IsCorrection();
}

/// <summary>Рішення для сторінки «Чому не спрацювало»: час, програма, рішення. Тексту слова немає.</summary>
public sealed record DecisionEntry(DateTime Time, string Process, EngineDecision Decision);

/// <summary>Останні рішення (Е11). Лише в пам'яті, на диск не пишеться. Не потокобезпечний: один потік.</summary>
public sealed class DecisionLog
{
    public const int DefaultCapacity = 20;
    private readonly Queue<DecisionEntry> _entries = new();

    public DecisionLog(int capacity = DefaultCapacity) => Capacity = Math.Max(1, capacity);

    public int Capacity { get; }
    public int Count => _entries.Count;

    public void Add(DecisionEntry entry)
    {
        _entries.Enqueue(entry);
        while (_entries.Count > Capacity) _entries.Dequeue();
    }

    /// <summary>Від найновішого до найдавнішого.</summary>
    public IReadOnlyList<DecisionEntry> Snapshot() => _entries.Reverse().ToList();

    public void Clear() => _entries.Clear();
}
