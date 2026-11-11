using Microsoft.Win32;

namespace KeySwitcher.Settings;

/// <summary>Автозапуск через HKCU\Software\Microsoft\Windows\CurrentVersion\Run.</summary>
internal static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "KeySwitcher";

    public static string Command => "\"" + Environment.ProcessPath + "\"";

    /// <summary>Увімкнено саме для цього exe (після переміщення файлу старий запис не рахується).</summary>
    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, false);
        return key?.GetValue(ValueName) is string value && Matches(value, Command);
    }

    /// <summary>
    /// Автозапуск для всіх користувачів задано адміністратором (інсталятор пише HKLM\...\Run).
    /// Тоді особистий перемикач не потрібен.
    /// </summary>
    public static bool IsMachineWide()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(RunKey, false);
            return key?.GetValue(ValueName) is string;
        }
        catch
        {
            return false;
        }
    }

    internal static bool Matches(string registered, string command) =>
        string.Equals(registered.Trim().Trim('"'), command.Trim().Trim('"'), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// S-09: автозапуск для всіх уже задав інсталятор (HKLM) — прибрати особистий запис HKCU, щоб програма не
    /// стартувала двічі (другий екземпляр однаково зупиниться, але з повідомленням). true — запис прибрано.
    /// </summary>
    public static bool RemoveUserDuplicate()
    {
        if (!IsMachineWide()) return false;
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, true);
        if (key?.GetValue(ValueName) is null) return false;
        key.DeleteValue(ValueName, false);
        return true;
    }

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, true);
        if (enabled) key.SetValue(ValueName, Command, RegistryValueKind.String);
        else if (key.GetValue(ValueName) is not null) key.DeleteValue(ValueName, false);
    }
}
