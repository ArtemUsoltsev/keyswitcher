using KeySwitcher.Core;
using KeySwitcher.Native;

namespace KeySwitcher.Input;

/// <summary>SendInput: Backspace, Unicode-текст, скорочення. Усе з маркером KSWC.</summary>
internal static class InputSender
{
    /// <summary>Backspace × count, потім текст — одним викликом SendInput.</summary>
    public static bool SendReplace(int backspaces, string text)
    {
        var inputs = new List<Win32.INPUT>(backspaces * 2 + text.Length * 2);
        for (int i = 0; i < backspaces; i++)
        {
            inputs.Add(Win32.KeyInput(VirtualKeys.Back, false, Win32.InjectionMarker));
            inputs.Add(Win32.KeyInput(VirtualKeys.Back, true, Win32.InjectionMarker));
        }
        foreach (var ch in text)
        {
            inputs.Add(Win32.UnicodeInput(ch, false, Win32.InjectionMarker));
            inputs.Add(Win32.UnicodeInput(ch, true, Win32.InjectionMarker));
        }
        var arr = inputs.ToArray();
        return Win32.Send(arr) == arr.Length;
    }

    /// <summary>Ctrl+клавіша (Ctrl+C, Ctrl+V).</summary>
    public static bool SendCtrlChord(int vk)
    {
        var arr = new[]
        {
            Win32.KeyInput(VirtualKeys.LControl, false, Win32.InjectionMarker),
            Win32.KeyInput((ushort)vk, false, Win32.InjectionMarker),
            Win32.KeyInput((ushort)vk, true, Win32.InjectionMarker),
            Win32.KeyInput(VirtualKeys.LControl, true, Win32.InjectionMarker)
        };
        return Win32.Send(arr) == arr.Length;
    }

    /// <summary>Одне натискання клавіші (наприклад, CapsLock).</summary>
    public static void SendTap(int vk) =>
        Win32.Send(new[]
        {
            Win32.KeyInput((ushort)vk, false, Win32.InjectionMarker),
            Win32.KeyInput((ushort)vk, true, Win32.InjectionMarker)
        });

    /// <summary>Shift+← count разів: знову виділити щойно вставлений текст.</summary>
    public static void SendSelectBack(int count)
    {
        var inputs = new List<Win32.INPUT>(count * 2 + 2) { Win32.KeyInput(VirtualKeys.LShift, false, Win32.InjectionMarker) };
        for (int i = 0; i < count; i++)
        {
            inputs.Add(Win32.KeyInput(VirtualKeys.Left, false, Win32.InjectionMarker, true));
            inputs.Add(Win32.KeyInput(VirtualKeys.Left, true, Win32.InjectionMarker, true));
        }
        inputs.Add(Win32.KeyInput(VirtualKeys.LShift, true, Win32.InjectionMarker));
        Win32.Send(inputs.ToArray());
    }

    /// <summary>keyup для модифікаторів, які користувач ще тримає.</summary>
    public static void SendKeyUps(IEnumerable<int> vks)
    {
        var arr = vks.Select(vk => Win32.KeyInput((ushort)vk, true, Win32.InjectionMarker)).ToArray();
        Win32.Send(arr);
    }

    /// <summary>
    /// Натискання невикористаної клавіші 0xE8, щоб відпускання Alt після поглиненої гарячої клавіші
    /// не активувало меню програми.
    /// </summary>
    public static void SendMenuMask() =>
        Win32.Send(new[]
        {
            Win32.KeyInput(0xE8, false, Win32.InjectionMarker),
            Win32.KeyInput(0xE8, true, Win32.InjectionMarker)
        });

    /// <summary>
    /// Повторити клавіші, затримані на час заміни слова, з маркером KSWR: програма отримає їх як звичайні,
    /// а ядро побачить і врахує в наступному слові.
    /// </summary>
    public static void SendReplay(IReadOnlyList<(int Vk, bool Extended, bool Down)> keys)
    {
        var arr = keys.Select(k =>
        {
            var input = Win32.KeyInput((ushort)k.Vk, !k.Down, Win32.ReplayMarker, k.Extended);
            input.U.ki.wScan = (ushort)Win32.MapVirtualKeyEx((uint)k.Vk, Win32.MAPVK_VK_TO_VSC, 0);
            return input;
        }).ToArray();
        Win32.Send(arr);
    }

    /// <summary>Натискання без маркера, як справжня клавіатура (лише для самоперевірки).</summary>
    public static void SendRawKey(int vk, bool up, bool extended = false) =>
        Win32.Send(new[] { Win32.KeyInput((ushort)vk, up, 0, extended) });
}
