namespace KeySwitcher.Core;

/// <summary>Правило, за яким зроблено автовиправлення (для підлаштування під користувача, Ж11).</summary>
public enum CorrectionKind
{
    /// <summary>Словник, глосарій, скорочення, абревіатури — сильні правила, їх не підлаштовуємо.</summary>
    Dictionary,

    /// <summary>Слово поза словником: триграми, одруківка, одна оцінка.</summary>
    Trigrams,

    /// <summary>Кілька слів разом: попередні слова, рядок разом, мова вікна.</summary>
    Group,
}

/// <summary>
/// Ж11: підлаштування порогів під користувача. Рахує (лише числа, у пам'яті, без тексту), скільки автовиправлень
/// кожного виду зроблено і скільки з них скасовано. Якщо слабке правило скасовують часто, його поріг піднімається:
/// цьому користувачеві воно шкодить більше, ніж допомагає. Скидається з перезапуском програми.
/// </summary>
public sealed class UserAdaptation
{
    /// <summary>Від скількох скасувань правило вважається помилковим для цього користувача.</summary>
    public const int MinUndos = 3;

    /// <summary>Частка скасувань, від якої поріг піднімається.</summary>
    public const double MaxUndoRate = 0.2;

    /// <summary>На скільки піднімається поріг триграм (лог. імовірності на символ).</summary>
    public const double TrigramMarginStep = 0.5;

    /// <summary>На скільки піднімаються пороги групи слів (виграш, лог. імовірності).</summary>
    public const double GroupGainStep = 4.0;

    private readonly long[] _fixed = new long[3];
    private readonly long[] _undone = new long[3];
    private readonly double _trigramMargin, _jointThreshold, _followGain, _windowHintBonus, _singleGain;

    /// <summary>Запам'ятати вихідні (підібрані стендом) пороги детектора.</summary>
    public UserAdaptation(Detector detector)
    {
        _trigramMargin = detector.TrigramMargin;
        _jointThreshold = detector.JointThreshold;
        _followGain = detector.FollowGain;
        _windowHintBonus = detector.WindowHintBonus;
        _singleGain = detector.SingleGainThreshold;
    }

    public long Fixed(CorrectionKind kind) => _fixed[(int)kind];
    public long Undone(CorrectionKind kind) => _undone[(int)kind];

    public void OnFixed(CorrectionKind kind) => _fixed[(int)kind]++;

    public void OnUndone(CorrectionKind kind) => _undone[(int)kind]++;

    /// <summary>Правило цього виду цьому користувачеві часто шкодить.</summary>
    public bool IsTightened(CorrectionKind kind) =>
        kind != CorrectionKind.Dictionary && _undone[(int)kind] >= MinUndos
        && _undone[(int)kind] >= MaxUndoRate * Math.Max(1, _fixed[(int)kind]);

    /// <summary>Виставити пороги детектора за поточною статистикою.</summary>
    public void Apply(Detector detector)
    {
        bool trigrams = IsTightened(CorrectionKind.Trigrams);
        bool group = IsTightened(CorrectionKind.Group);
        detector.TrigramMargin = _trigramMargin + (trigrams ? TrigramMarginStep : 0);
        detector.SingleGainThreshold = _singleGain + (trigrams ? GroupGainStep : 0);
        detector.JointThreshold = _jointThreshold + (group ? GroupGainStep : 0);
        detector.FollowGain = _followGain + (group ? GroupGainStep : 0);
        detector.WindowHintBonus = _windowHintBonus - (group ? GroupGainStep : 0);
    }
}
