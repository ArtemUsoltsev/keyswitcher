using System.Runtime.InteropServices;

namespace KeySwitcher.Native;

/// <summary>
/// Запити доступності (MSAA) до вікон інших програм. Кожен — виклик до чужого процесу без обмеження часу,
/// тому вони блокують потік: викликати лише через <see cref="Infrastructure.RemoteCallWorker"/>, ніколи з
/// UI-потоку чи потоку хуків.
/// </summary>
internal static class Msaa
{
    private const int ErrorAccessDenied = 5;

    /// <summary>
    /// Вікно відповідає на повідомлення. Призупинений процес не відповідає, а запит об'єкта доступності в його
    /// вікна триває до 30 с і не скасовується — тому спершу коротка перевірка. Вікно програми з вищими правами
    /// перевірити не можна (UIPI): для нього відповідь «так», як і було.
    /// </summary>
    public static bool Responds(nint hwnd, uint timeoutMs)
    {
        if (hwnd == 0) return false;
        if (Win32.SendMessageTimeout(hwnd, Win32.WM_NULL, 0, 0, Win32.SMTO_ABORTIFHUNG, timeoutMs, out _) != 0) return true;
        return Marshal.GetLastWin32Error() == ErrorAccessDenied;
    }

    /// <summary>
    /// Вікно екрана блокування чи входу. Windows призупиняє ці процеси одразу після розблокування, і виклик,
    /// що застав цю мить, не повертається; поле пароля там однаково на захищеному робочому столі.
    /// </summary>
    public static bool IsLockScreen(nint hwnd)
    {
        if (hwnd == 0) return false;
        Win32.GetWindowThreadProcessId(hwnd, out uint pid);
        var name = Win32.ProcessImageName(pid);
        return string.Equals(name, "LockApp.exe", StringComparison.OrdinalIgnoreCase)
               || string.Equals(name, "LogonUI.exe", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Елемент, на який перейшов фокус (подія EVENT_OBJECT_FOCUS), позначено як пароль
    /// (MSAA STATE_SYSTEM_PROTECTED; UIA IsPassword дає той самий прапорець).
    /// </summary>
    public static bool IsPasswordElement(nint hwnd, int idObject, int idChild, uint respondTimeoutMs)
    {
        if (IsLockScreen(hwnd) || !Responds(hwnd, respondTimeoutMs)) return false;
        Accessibility.IAccessible? acc = null;
        try
        {
            if (Win32.AccessibleObjectFromEvent(hwnd, idObject, idChild, out acc, out var child) != 0 || acc is null) return false;
            if (child is not null && IsProtected(acc, child)) return true;
            // Фокус на самому вікні чи документі: спитати, який елемент усередині справді у фокусі.
            if (child is int id && id == 0)
            {
                switch (acc.accFocus)
                {
                    case int focusedChild when focusedChild != 0:
                        return IsProtected(acc, focusedChild);
                    case Accessibility.IAccessible inner:
                        try { return IsProtected(inner, 0); }
                        finally { Release(inner); }
                }
            }
            return false;
        }
        finally
        {
            Release(acc);
        }
    }

    /// <summary>Прямокутник текстового курсора вікна на екрані за MSAA OBJID_CARET (браузери, Office).</summary>
    public static Rectangle? CaretRectangle(nint target, uint respondTimeoutMs)
    {
        if (IsLockScreen(target) || !Responds(target, respondTimeoutMs)) return null;
        Accessibility.IAccessible? acc = null;
        try
        {
            var iid = Win32.IID_IAccessible;
            if (Win32.AccessibleObjectFromWindow(target, Win32.OBJID_CARET, ref iid, out acc) != 0 || acc is null) return null;
            acc.accLocation(out int l, out int t, out int w, out int h, 0);
            if (h <= 0 || (l == 0 && t == 0)) return null;
            return new Rectangle(l, t, Math.Max(1, w), h);
        }
        finally
        {
            Release(acc);
        }
    }

    private static bool IsProtected(Accessibility.IAccessible acc, object child) =>
        acc.get_accState(child) is int state && (state & Win32.STATE_SYSTEM_PROTECTED) != 0;

    private static void Release(Accessibility.IAccessible? acc)
    {
        try
        {
            if (acc is not null && Marshal.IsComObject(acc)) Marshal.ReleaseComObject(acc);
        }
        catch (Exception)
        {
            // Звільнення — теж виклик до чужого процесу: його могло скасувати обмеження часу.
        }
    }
}
