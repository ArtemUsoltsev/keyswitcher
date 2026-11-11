namespace KeySwitcher.Core;

/// <summary>Буфер натискань поточного слова (лише в пам'яті).</summary>
public sealed class WordBuffer
{
    public const int MaxLength = 64;

    private readonly List<KeyStroke> _keys = new(MaxLength);

    public IReadOnlyList<KeyStroke> Keys => _keys;
    public int Count => _keys.Count;
    public bool IsEmpty => _keys.Count == 0;

    /// <summary>Мова розкладки на початку слова.</summary>
    public Lang? Lang { get; set; }

    /// <summary>Активне вікно на початку слова.</summary>
    public nint Window { get; set; }

    /// <summary>Переповнення: слово довше за 64 натискання, чекаємо наступного пробілу.</summary>
    public bool Overflow { get; private set; }

    public void Add(KeyStroke key)
    {
        if (Overflow) return;
        if (_keys.Count >= MaxLength)
        {
            _keys.Clear();
            Overflow = true;
            return;
        }
        _keys.Add(key);
    }

    public void RemoveLast()
    {
        if (_keys.Count > 0) _keys.RemoveAt(_keys.Count - 1);
    }

    public KeyStroke[] Snapshot() => _keys.ToArray();

    public void Clear()
    {
        _keys.Clear();
        Overflow = false;
        Lang = null;
        Window = 0;
    }
}
