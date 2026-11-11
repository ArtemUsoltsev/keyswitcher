namespace KeySwitcher.Core;

/// <summary>Коди віртуальних клавіш, потрібні ядру.</summary>
public static class VirtualKeys
{
    public const int Cancel = 0x03;
    public const int Back = 0x08;
    public const int Tab = 0x09;
    public const int Return = 0x0D;
    public const int Shift = 0x10;
    public const int Control = 0x11;
    public const int Menu = 0x12;
    public const int Pause = 0x13;
    public const int Capital = 0x14;
    public const int Escape = 0x1B;
    public const int Space = 0x20;
    public const int Prior = 0x21;
    public const int Next = 0x22;
    public const int End = 0x23;
    public const int Home = 0x24;
    public const int Left = 0x25;
    public const int Up = 0x26;
    public const int Right = 0x27;
    public const int Down = 0x28;
    public const int Insert = 0x2D;
    public const int Delete = 0x2E;
    public const int D0 = 0x30;
    public const int D9 = 0x39;
    public const int A = 0x41;
    public const int C = 0x43;
    public const int V = 0x56;
    public const int Z = 0x5A;
    public const int LWin = 0x5B;
    public const int RWin = 0x5C;
    public const int Apps = 0x5D;
    public const int NumPad0 = 0x60;
    public const int NumPad9 = 0x69;
    public const int F1 = 0x70;
    public const int F12 = 0x7B;
    public const int F24 = 0x87;
    public const int NumLock = 0x90;
    public const int Scroll = 0x91;
    public const int LShift = 0xA0;
    public const int RShift = 0xA1;
    public const int LControl = 0xA2;
    public const int RControl = 0xA3;
    public const int LMenu = 0xA4;
    public const int RMenu = 0xA5;
    public const int Oem1 = 0xBA;
    public const int OemPlus = 0xBB;
    public const int OemComma = 0xBC;
    public const int OemMinus = 0xBD;
    public const int OemPeriod = 0xBE;
    public const int Oem2 = 0xBF;
    public const int Oem3 = 0xC0;
    public const int Oem4 = 0xDB;
    public const int Oem5 = 0xDC;
    public const int Oem6 = 0xDD;
    public const int Oem7 = 0xDE;

    public static bool IsDigit(int vk) => vk is >= D0 and <= D9 or >= NumPad0 and <= NumPad9;

    public static bool IsLetterKey(int vk) => vk is >= A and <= Z;

    public static bool IsShift(int vk) => vk is Shift or LShift or RShift;

    public static bool IsControl(int vk) => vk is Control or LControl or RControl;

    public static bool IsAlt(int vk) => vk is Menu or LMenu or RMenu;

    public static bool IsWin(int vk) => vk is LWin or RWin;

    /// <summary>Клавіші-модифікатори та перемикачі, які самі по собі не впливають на слово.</summary>
    public static bool IsModifierOrToggle(int vk) =>
        IsShift(vk) || IsControl(vk) || IsAlt(vk) || IsWin(vk) || vk is Capital or NumLock;

    /// <summary>Базовий список «буквених» клавіш з розділу 4.3.</summary>
    public static readonly int[] DefaultWordKeys =
        Enumerable.Range(A, Z - A + 1)
            .Concat(new[] { Oem1, Oem7, Oem4, Oem6, OemComma, OemPeriod, Oem3, Oem5, Oem2, OemMinus })
            .ToArray();
}
