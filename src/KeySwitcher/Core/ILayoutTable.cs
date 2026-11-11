namespace KeySwitcher.Core;

/// <summary>Таблиця клавіша→символ однієї розкладки. CapsLock не враховує (це правило Converter).</summary>
public interface ILayoutTable
{
    Lang Lang { get; }

    /// <summary>Символ для VK з Shift/без Shift або null, якщо клавіша нічого не дає.</summary>
    char? GetChar(int vk, bool shift);

    /// <summary>Усі відомі пари (VK, Shift) → символ, для зворотного Parse.</summary>
    IEnumerable<(int Vk, bool Shift, char Ch)> Entries { get; }
}

/// <summary>Проста таблиця на словнику, для тестів і як основа для WindowsLayoutTable.</summary>
public class DictionaryLayoutTable : ILayoutTable
{
    private readonly Dictionary<(int Vk, bool Shift), char> _map = new();

    public DictionaryLayoutTable(Lang lang) => Lang = lang;

    public Lang Lang { get; }

    public void Set(int vk, bool shift, char ch) => _map[(vk, shift)] = ch;

    public char? GetChar(int vk, bool shift) => _map.TryGetValue((vk, shift), out var ch) ? ch : null;

    public IEnumerable<(int Vk, bool Shift, char Ch)> Entries =>
        _map.Select(kv => (kv.Key.Vk, kv.Key.Shift, kv.Value));
}
