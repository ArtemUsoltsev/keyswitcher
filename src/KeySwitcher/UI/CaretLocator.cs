using System.Runtime.InteropServices;
using KeySwitcher.Infrastructure;
using KeySwitcher.Native;

namespace KeySwitcher.UI;

/// <summary>
/// Де текстовий курсор активного вікна (фізичні пікселі екрана): спершу класичний caret Win32 — це місцевий
/// запит, відповідь одразу; далі MSAA OBJID_CARET (браузери, Office) — запит до чужого процесу, тому він іде
/// через <see cref="RemoteCallWorker"/>, а відповідь приходить пізніше.
/// </summary>
internal static class CaretLocator
{
    /// <summary>Скільки чекати відповіді програми. Довше плашка біля курсора вже не до речі.</summary>
    public const int BudgetMs = 300;

    private const uint RespondTimeoutMs = 150;

    /// <summary>
    /// Знайти курсор. <paramref name="done"/> викликається рівно один раз у потоці виклику (UI): одразу або
    /// після відповіді програми; null — програма не повідомляє, де курсор, або не відповіла вчасно.
    /// </summary>
    public static void Find(Action<Rectangle?> done)
    {
        var fg = Win32.GetForegroundWindow();
        if (fg == 0)
        {
            done(null);
            return;
        }
        uint tid = Win32.GetWindowThreadProcessId(fg, out _);
        var info = new Win32.GUITHREADINFO { cbSize = Marshal.SizeOf<Win32.GUITHREADINFO>() };
        if (!Win32.GetGUIThreadInfo(tid, ref info))
        {
            done(null);
            return;
        }

        if (info.hwndCaret != 0 && info.rcCaret.Bottom > info.rcCaret.Top)
        {
            // Початок клієнтської області — у фізичних пікселях (KeySwitcher — Per-Monitor V2), а сам курсор
            // програма без підтримки DPI повідомляє у своїх логічних: масштабуємо його окремо.
            var origin = new Win32.POINT { X = 0, Y = 0 };
            if (Win32.ClientToScreen(info.hwndCaret, ref origin))
            {
                var client = Rectangle.FromLTRB(info.rcCaret.Left, info.rcCaret.Top, info.rcCaret.Right, info.rcCaret.Bottom);
                done(NativeUi.CaretToScreen(client, new Point(origin.X, origin.Y),
                    NativeUi.WindowDpi(info.hwndCaret), NativeUi.MonitorDpi(info.hwndCaret)));
                return;
            }
        }

        var target = info.hwndFocus != 0 ? info.hwndFocus : fg;
        RemoteCallWorker.Shared.Run(() => Msaa.CaretRectangle(target, RespondTimeoutMs), null, BudgetMs,
            SynchronizationContext.Current, done);
    }
}
