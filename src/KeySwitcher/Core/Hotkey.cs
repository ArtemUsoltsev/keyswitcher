using static KeySwitcher.Infrastructure.Loc;

namespace KeySwitcher.Core;

/// <summary>
/// Гаряча клавіша: будь-яка клавіша з Ctrl/Shift/Alt (без Win), або окреме натискання Right Ctrl.
/// Текстовий формат: "Ctrl+Shift+Alt+Key", "Right Ctrl", "None".
/// </summary>
public readonly record struct Hotkey(int Vk, bool Ctrl, bool Shift, bool Alt)
{
    /// <summary>Псевдо-VK для «Right Ctrl, натиснутий окремо».</summary>
    public const int RightCtrlAloneVk = -1;

    public static readonly Hotkey None = new(0, false, false, false);
    public static readonly Hotkey RightCtrlAlone = new(RightCtrlAloneVk, false, false, false);

    public bool IsNone => Vk == 0;
    public bool IsRightCtrlAlone => Vk == RightCtrlAloneVk;

    private static readonly Dictionary<int, string> Names = BuildNames();
    private static readonly Dictionary<string, int> ByName =
        Names.ToDictionary(p => p.Value, p => p.Key, StringComparer.OrdinalIgnoreCase);

    private static Dictionary<int, string> BuildNames()
    {
        var d = new Dictionary<int, string>
        {
            [VirtualKeys.Pause] = "Pause",
            [VirtualKeys.Scroll] = "Scroll Lock",
            [VirtualKeys.Insert] = "Insert",
            [VirtualKeys.Delete] = "Delete",
            [VirtualKeys.Home] = "Home",
            [VirtualKeys.End] = "End",
            [VirtualKeys.Prior] = "Page Up",
            [VirtualKeys.Next] = "Page Down",
            [VirtualKeys.Left] = "Left",
            [VirtualKeys.Right] = "Right",
            [VirtualKeys.Up] = "Up",
            [VirtualKeys.Down] = "Down",
            [VirtualKeys.Space] = "Space",
            [VirtualKeys.Tab] = "Tab",
            [VirtualKeys.Return] = "Enter",
            [VirtualKeys.Escape] = "Esc",
            [VirtualKeys.Back] = "Backspace",
            [VirtualKeys.Apps] = "Menu",
            [VirtualKeys.Oem3] = "`",
            [VirtualKeys.OemMinus] = "-",
            [VirtualKeys.OemPlus] = "=",
            [VirtualKeys.Oem4] = "[",
            [VirtualKeys.Oem6] = "]",
            [VirtualKeys.Oem5] = "\\",
            [VirtualKeys.Oem1] = ";",
            [VirtualKeys.Oem7] = "'",
            [VirtualKeys.OemComma] = ",",
            [VirtualKeys.OemPeriod] = ".",
            [VirtualKeys.Oem2] = "/",
        };
        for (int vk = VirtualKeys.A; vk <= VirtualKeys.Z; vk++) d[vk] = ((char)vk).ToString();
        for (int vk = VirtualKeys.D0; vk <= VirtualKeys.D9; vk++) d[vk] = ((char)vk).ToString();
        for (int i = 0; i <= 9; i++) d[VirtualKeys.NumPad0 + i] = "NumPad" + i;
        for (int i = 0; i < 24; i++) d[VirtualKeys.F1 + i] = "F" + (i + 1);
        return d;
    }

    /// <summary>Чи можна цю клавішу (без модифікаторів) записати як гарячу.</summary>
    public static bool IsSupportedKey(int vk) => Names.ContainsKey(NormalizeVk(vk, false));

    /// <summary>
    /// Ctrl+Pause приходить як VK_CANCEL з прапорцем extended, Ctrl+Scroll Lock — як VK_CANCEL без нього.
    /// </summary>
    public static int NormalizeVk(int vk, bool extended) =>
        vk == VirtualKeys.Cancel ? (extended ? VirtualKeys.Pause : VirtualKeys.Scroll) : vk;

    public static string KeyName(int vk) => Names.TryGetValue(vk, out var n) ? n : $"VK{vk:X2}";

    public static Hotkey Parse(string? text)
    {
        var s = (text ?? string.Empty).Trim();
        if (s.Length == 0 || s.Equals("None", StringComparison.OrdinalIgnoreCase)) return None;
        if (s.Equals("Right Ctrl", StringComparison.OrdinalIgnoreCase)) return RightCtrlAlone;

        bool ctrl = false, shift = false, alt = false;
        // Ім'я клавіші — останній фрагмент; клавіші "+" окремо немає (це "="), тож розділяти безпечно.
        var parts = s.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return None;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].ToLowerInvariant())
            {
                case "ctrl": ctrl = true; break;
                case "shift": shift = true; break;
                case "alt": alt = true; break;
                default: return None;
            }
        }
        var keyName = parts[^1];
        int vk;
        if (ByName.TryGetValue(keyName, out var known)) vk = known;
        else if (keyName.StartsWith("VK", StringComparison.OrdinalIgnoreCase)
                 && int.TryParse(keyName.AsSpan(2), System.Globalization.NumberStyles.HexNumber, null, out var raw)
                 && raw is > 0 and < 0xFF) vk = raw;
        else return None;
        if (VirtualKeys.IsModifierOrToggle(vk)) return None;
        return new Hotkey(vk, ctrl, shift, alt);
    }

    public override string ToString()
    {
        if (IsNone) return "None";
        if (IsRightCtrlAlone) return "Right Ctrl";
        return (Ctrl ? "Ctrl+" : "") + (Shift ? "Shift+" : "") + (Alt ? "Alt+" : "") + KeyName(Vk);
    }

    /// <summary>Текст для інтерфейсу.</summary>
    public string DisplayText => IsNone ? L("немає") : IsRightCtrlAlone ? L("Right Ctrl (окреме натискання)") : ToString();

    /// <summary>Чи відповідає keydown цій гарячій клавіші (Right Ctrl розпізнається окремо).</summary>
    public bool MatchesKeyDown(int vk, bool extended, ModifierState mods)
    {
        if (IsNone || IsRightCtrlAlone) return false;
        if (NormalizeVk(vk, extended) != Vk) return false;
        return mods.Shift == Shift && mods.Ctrl == Ctrl && mods.Alt == Alt && !mods.Win;
    }

    /// <summary>Клавіші, що друкують або редагують текст: без Ctrl/Alt їх займати не можна.</summary>
    private static bool IsTypingKey(int vk) =>
        VirtualKeys.IsLetterKey(vk) || VirtualKeys.IsDigit(vk) || VirtualKeys.DefaultWordKeys.Contains(vk)
        || vk is VirtualKeys.OemPlus or VirtualKeys.Space or VirtualKeys.Tab or VirtualKeys.Return
            or VirtualKeys.Escape or VirtualKeys.Back or VirtualKeys.Delete or VirtualKeys.Insert
            or VirtualKeys.Home or VirtualKeys.End or VirtualKeys.Prior or VirtualKeys.Next
            or VirtualKeys.Left or VirtualKeys.Right or VirtualKeys.Up or VirtualKeys.Down or VirtualKeys.Apps;

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "Ctrl+A", "Ctrl+C", "Ctrl+V", "Ctrl+X", "Ctrl+Z", "Ctrl+Y", "Ctrl+S", "Ctrl+F", "Ctrl+P",
        "Ctrl+N", "Ctrl+O", "Ctrl+W", "Ctrl+T", "Ctrl+Insert", "Shift+Insert", "Shift+Delete",
        "Ctrl+Esc", "Ctrl+Shift+Esc", "Alt+Tab", "Alt+Shift+Tab", "Alt+F4", "Alt+Esc", "Alt+Space",
        "Ctrl+Tab", "Ctrl+Shift+Tab"
    };

    /// <summary>null — комбінацію можна використовувати; інакше пояснення українською.</summary>
    public string? Validate()
    {
        if (IsNone || IsRightCtrlAlone) return null;
        if (Reserved.Contains(ToString()))
            return L("{0} уже використовується Windows або більшістю програм.", this);
        if (IsTypingKey(Vk) && !Ctrl && !Alt)
            return L("{0} друкує або редагує текст. Додайте Ctrl або Alt.", this);
        if (Ctrl && Alt && IsTypingKey(Vk))
            return L("{0} збігається з AltGr: у розширеній українській розкладці так набираються символи (наприклад, ґ).", this);
        return null;
    }
}

/// <summary>
/// Подвійний Shift: два натискання будь-якого Shift, інтервал між keydown не більше 400 мс,
/// кожне утримання не більше 300 мс, без інших клавіш між ними. Спрацювання на keyup другого.
/// </summary>
public sealed class DoubleShiftDetector
{
    public const int MaxIntervalMs = 400;
    public const int MaxHoldMs = 300;

    private enum State { Idle, FirstDown, FirstReleased, SecondDown }

    private State _state = State.Idle;
    private long _firstDown;
    private long _secondDown;

    public void OnShiftDown(long now, bool isRepeat)
    {
        if (isRepeat) return;
        if (_state == State.FirstReleased && now - _firstDown <= MaxIntervalMs)
        {
            _state = State.SecondDown;
            _secondDown = now;
        }
        else
        {
            _state = State.FirstDown;
            _firstDown = now;
        }
    }

    /// <summary>Повертає true, якщо подвійний Shift спрацював.</summary>
    public bool OnShiftUp(long now)
    {
        switch (_state)
        {
            case State.FirstDown:
                _state = now - _firstDown <= MaxHoldMs ? State.FirstReleased : State.Idle;
                return false;
            case State.SecondDown:
                _state = State.Idle;
                return now - _secondDown <= MaxHoldMs;
            default:
                return false;
        }
    }

    public void OnOtherInput() => _state = State.Idle;
}
