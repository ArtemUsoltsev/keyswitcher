using System.Text;
using KeySwitcher.Core;
using KeySwitcher.Native;

namespace KeySwitcher.Layouts;

/// <summary>Таблиця клавіша→символ, побудована з ToUnicodeEx для конкретної HKL (розділ 5.2).</summary>
internal sealed class WindowsLayoutTable : DictionaryLayoutTable
{
    private const uint DontChangeKeyboardState = 0x4;

    public nint Hkl { get; }

    private WindowsLayoutTable(Lang lang, nint hkl) : base(lang) => Hkl = hkl;

    public static WindowsLayoutTable Build(Lang lang, nint hkl)
    {
        var table = new WindowsLayoutTable(lang, hkl);
        var state = new byte[256];
        var buf = new StringBuilder(8);
        for (int vk = 0x20; vk <= 0xFE; vk++)
        {
            // Цифрову клавіатуру не беремо: вона дублює цифри верхнього ряду.
            if (vk is >= 0x60 and <= 0x6F) continue;
            uint scan = Win32.MapVirtualKeyEx((uint)vk, Win32.MAPVK_VK_TO_VSC, hkl);
            if (scan == 0) continue;
            foreach (bool shift in new[] { false, true })
            {
                Array.Clear(state);
                if (shift) state[VirtualKeys.Shift] = 0x80;
                buf.Clear();
                int rc = Win32.ToUnicodeEx((uint)vk, scan, state, buf, 8, DontChangeKeyboardState, hkl);
                if (rc < 0)
                {
                    // Мертва клавіша: ще раз, щоб скинути її стан, у таблицю не пишемо.
                    buf.Clear();
                    Win32.ToUnicodeEx((uint)vk, scan, state, buf, 8, DontChangeKeyboardState, hkl);
                    continue;
                }
                if (rc == 1 && buf.Length >= 1)
                {
                    char ch = buf[0];
                    if (!char.IsControl(ch)) table.Set(vk, shift, ch);
                }
            }
        }
        return table;
    }
}
