using System.Buffers.Binary;

namespace KeySwitcher.Core;

/// <summary>
/// Ж7: фільтр Блума словоформ орфографічного словника (Hunspell uk_UA, ru_RU, SCOWL en_US), ~1 % хибних «так».
/// Генерується <c>scripts/build-forms.py</c>; формат і хеш мають збігатися з ним.
/// Слова — у нижньому регістрі, апостроф — <c>'</c>, від 3 символів.
/// </summary>
public sealed class FormFilter
{
    private const int HeaderSize = 20;
    private readonly byte[] _bits;
    private readonly ulong _m;
    private readonly int _k;

    private FormFilter(byte[] bits, ulong m, int k, int count)
    {
        _bits = bits;
        _m = m;
        _k = k;
        Count = count;
    }

    /// <summary>Скільки словоформ у фільтрі.</summary>
    public int Count { get; }

    /// <summary>Розмір бітового масиву в байтах.</summary>
    public int SizeBytes => _bits.Length;

    public static FormFilter FromStream(Stream stream)
    {
        Span<byte> header = stackalloc byte[HeaderSize];
        stream.ReadExactly(header);
        if (header[0] != (byte)'K' || header[1] != (byte)'S' || header[2] != (byte)'B' || header[3] != (byte)'F' || header[4] != 1)
            throw new InvalidDataException("не фільтр словоформ KSBF версії 1"); // журнал
        int k = header[5];
        ulong m = BinaryPrimitives.ReadUInt64LittleEndian(header[8..]);
        int count = (int)BinaryPrimitives.ReadUInt32LittleEndian(header[16..]);
        if (k is < 1 or > 30 || m == 0 || m % 8 != 0 || m / 8 > int.MaxValue)
            throw new InvalidDataException("пошкоджений заголовок фільтра словоформ"); // журнал
        var bits = new byte[m / 8];
        stream.ReadExactly(bits);
        return new FormFilter(bits, m, k, count);
    }

    public static FormFilter FromFile(string path)
    {
        using var stream = File.OpenRead(path);
        return FromStream(stream);
    }

    /// <summary>Чи є словоформа (або вона ж без апострофа — у словниках бувають обидва написання).</summary>
    public bool Contains(string word)
    {
        if (word.Length < 3) return false;
        if (Test(Hash(word, skipApostrophe: false))) return true;
        return word.Contains('\'') && Test(Hash(word, skipApostrophe: true));
    }

    private bool Test(ulong h)
    {
        ulong h1 = h & 0xFFFFFFFF, h2 = (h >> 32) | 1;
        for (int i = 0; i < _k; i++)
        {
            ulong idx = (h1 + (ulong)i * h2) % _m;
            if ((_bits[idx >> 3] & (1 << (int)(idx & 7))) == 0) return false;
        }
        return true;
    }

    /// <summary>FNV-1a 64 над UTF-8 слова без виділення пам'яті.</summary>
    private static ulong Hash(string word, bool skipApostrophe)
    {
        ulong h = 0xcbf29ce484222325;
        foreach (char c in word)
        {
            if (skipApostrophe && c == '\'') continue;
            if (c < 0x80) h = Step(h, (byte)c);
            else if (c < 0x800)
            {
                h = Step(h, (byte)(0xC0 | (c >> 6)));
                h = Step(h, (byte)(0x80 | (c & 0x3F)));
            }
            else
            {
                h = Step(h, (byte)(0xE0 | (c >> 12)));
                h = Step(h, (byte)(0x80 | ((c >> 6) & 0x3F)));
                h = Step(h, (byte)(0x80 | (c & 0x3F)));
            }
        }
        return h;
    }

    private static ulong Step(ulong h, byte b) => (h ^ b) * 0x100000001b3;
}
