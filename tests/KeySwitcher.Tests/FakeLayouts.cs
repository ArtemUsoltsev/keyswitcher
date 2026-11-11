using KeySwitcher.Core;

namespace KeySwitcher.Tests;

/// <summary>
/// Жорсткі таблиці EN/UK/RU лише для клавіш, однакових в усіх версіях Windows (розділ 5.3).
/// Клавіші ` і \ навмисно не додано.
/// </summary>
public static class FakeLayouts
{
    // VK у порядку рядків таблиці 5.3.
    private static readonly int[] Vks =
    {
        'Q', 'W', 'E', 'R', 'T', 'Y', 'U', 'I', 'O', 'P',
        'A', 'S', 'D', 'F', 'G', 'H', 'J', 'K', 'L',
        'Z', 'X', 'C', 'V', 'B', 'N', 'M',
        VirtualKeys.Oem4, VirtualKeys.Oem6, VirtualKeys.Oem1, VirtualKeys.Oem7,
        VirtualKeys.OemComma, VirtualKeys.OemPeriod, VirtualKeys.Oem2
    };

    private const string En = "qwertyuiopasdfghjklzxcvbnm[];',./";
    private const string Uk = "йцукенгшщзфівапролдячсмитьхїжєбю.";
    private const string Ru = "йцукенгшщзфывапролдячсмитьхъжэбю.";

    private const string EnShiftPunct = "{}:\"<>?";

    public static readonly ILayoutTable English = Build(Lang.En, En);
    public static readonly ILayoutTable Ukrainian = Build(Lang.Uk, Uk);
    public static readonly ILayoutTable Russian = Build(Lang.Ru, Ru);

    public static readonly ILayoutTable[] All = { English, Ukrainian, Russian };

    /// <summary>Клавіші, які таблиці 5.3 описують (для порівняння з реальними розкладками).</summary>
    public static IReadOnlyList<int> Keys => Vks;

    public static ILayoutTable For(Lang lang) => lang switch
    {
        Lang.En => English,
        Lang.Uk => Ukrainian,
        _ => Russian
    };

    private static ILayoutTable Build(Lang lang, string plain)
    {
        var t = new DictionaryLayoutTable(lang);
        for (int i = 0; i < Vks.Length; i++)
        {
            char ch = plain[i];
            t.Set(Vks[i], false, ch);
            char shifted;
            if (char.IsLetter(ch)) shifted = char.ToUpper(ch);
            else if (lang == Lang.En) shifted = EnShiftPunct["[];',./".IndexOf(ch)];
            else shifted = ','; // UK/RU: '/' (крапка) + Shift = кома
            t.Set(Vks[i], true, shifted);
        }
        // Цифровий ряд: до Keys не входить (порівняння з реальними розкладками його не охоплює).
        string digitShift = lang == Lang.En ? ")!@#$%^&*(" : ")!\"№;%:?*(";
        for (int d = 0; d < 10; d++)
        {
            t.Set(VirtualKeys.D0 + d, false, (char)('0' + d));
            t.Set(VirtualKeys.D0 + d, true, digitShift[d]);
        }
        return t;
    }

    /// <summary>Натискання, що в EN дали б цей текст (великі літери = Shift).</summary>
    public static KeyStroke[] KeysFromEn(string text) => KeysFrom(English, text);

    public static KeyStroke[] KeysFrom(ILayoutTable table, string text)
    {
        var result = new KeyStroke[text.Length];
        for (int i = 0; i < text.Length; i++)
        {
            var e = table.Entries.First(x => x.Ch == text[i]);
            result[i] = new KeyStroke(e.Vk, e.Shift, false);
        }
        return result;
    }
}
