using KeySwitcher.Settings;

namespace KeySwitcher.UI;

/// <summary>
/// U-02: хибна гаряча клавіша не блокує збереження решти налаштувань. Змінене значення, через яке
/// перевірка не проходить, відкидається (лишається попереднє), а все інше зберігається.
/// </summary>
internal static class HotkeyGuard
{
    /// <summary>Параметри, від яких залежить перевірка гарячих клавіш (назви — як властивості AppSettings).</summary>
    public static readonly (string Name, Func<AppSettings, string> Get, Action<AppSettings, string> Set)[] Hotkeys =
    {
        (nameof(AppSettings.HotkeyConvertWord), s => s.HotkeyConvertWord, (s, v) => s.HotkeyConvertWord = v),
        (nameof(AppSettings.HotkeyConvertPhrase), s => s.HotkeyConvertPhrase, (s, v) => s.HotkeyConvertPhrase = v),
        (nameof(AppSettings.HotkeyConvertSelection), s => s.HotkeyConvertSelection, (s, v) => s.HotkeyConvertSelection = v),
        (nameof(AppSettings.HotkeyToggleAuto), s => s.HotkeyToggleAuto, (s, v) => s.HotkeyToggleAuto = v),
        (nameof(AppSettings.HotkeyTransliterate), s => s.HotkeyTransliterate, (s, v) => s.HotkeyTransliterate = v),
        (nameof(AppSettings.HotkeyChangeCase), s => s.HotkeyChangeCase, (s, v) => s.HotkeyChangeCase = v),
        (nameof(AppSettings.HotkeyConvertClipboard), s => s.HotkeyConvertClipboard, (s, v) => s.HotkeyConvertClipboard = v)
    };

    /// <summary>Результат: що зберегти, текст помилки й відкинуті параметри (їм треба повернути старе значення).</summary>
    public sealed record Result(AppSettings Settings, string? Error, IReadOnlyList<string> Rejected);

    public static Result Resolve(AppSettings previous, AppSettings proposed)
    {
        var error = proposed.ValidateHotkeys();
        if (error is null) return new Result(proposed, null, Array.Empty<string>());

        var result = proposed.Clone();
        var rejected = new List<string>();
        foreach (var (name, get, set) in Hotkeys)
        {
            if (Same(get(previous), get(proposed))) continue;
            set(result, get(previous));
            rejected.Add(name);
        }
        if (previous.CtrlSwitchesLayout != proposed.CtrlSwitchesLayout)
        {
            result.CtrlSwitchesLayout = previous.CtrlSwitchesLayout;
            rejected.Add(nameof(AppSettings.CtrlSwitchesLayout));
        }

        // Попереднє теж було хибним (наприклад, задане policy.json): гарячі клавіші лишаються як були,
        // помилку показуємо, а решта налаштувань усе одно зберігається.
        if (result.ValidateHotkeys() is not null)
        {
            foreach (var (_, get, set) in Hotkeys) set(result, get(previous));
            result.CtrlSwitchesLayout = previous.CtrlSwitchesLayout;
        }
        return new Result(result, error, rejected);
    }

    private static bool Same(string a, string b) =>
        Core.Hotkey.Parse(a).Equals(Core.Hotkey.Parse(b));
}
