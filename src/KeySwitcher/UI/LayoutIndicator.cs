using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using KeySwitcher.Core;
using KeySwitcher.Native;
using KeySwitcher.UI.Fluent;

namespace KeySwitcher.UI;

/// <summary>
/// Плашка з мовою (EN / UA / RU) біля текстового курсора на мить після перемикання розкладки.
/// Не забирає фокус і пропускає клацання крізь себе. Якщо програма не повідомляє, де курсор, — не показується.
/// </summary>
internal sealed class LayoutIndicator : ClickThroughWindow
{
    public const int VisibleMs = 900;

    private readonly System.Windows.Forms.Timer _hide = new() { Interval = VisibleMs };
    private Lang _lang;

    public LayoutIndicator()
    {
        _hide.Tick += (_, _) => { _hide.Stop(); Hide(); };
    }

    public static string Label(Lang lang) => lang switch { Lang.En => "EN", Lang.Uk => "UA", _ => "RU" };

    public static Color Back(Lang lang) => lang switch
    {
        Lang.En => ColorTranslator.FromHtml("#1F4E79"),
        Lang.Uk => ColorTranslator.FromHtml("#F2C200"),
        _ => ColorTranslator.FromHtml("#6B6B6B")
    };

    /// <summary>Показати мову біля курсора активного вікна. false — курсор не знайдено.</summary>
    public bool ShowFor(Lang lang)
    {
        if (CaretRectangle() is not { } caret) return false;
        _lang = lang;
        var screen = Screen.FromPoint(caret.Location).WorkingArea;
        int w = LogicalToDeviceUnits(34), h = LogicalToDeviceUnits(22), gap = LogicalToDeviceUnits(4);
        int x = Math.Clamp(caret.Left, screen.Left, Math.Max(screen.Left, screen.Right - w));
        int y = caret.Bottom + gap;
        if (y + h > screen.Bottom) y = caret.Top - h - gap;
        Bounds = new Rectangle(x, y, w, h);
        SetRoundRegion(w, h, LogicalToDeviceUnits(5));
        Invalidate();
        if (!Visible) Show();
        // Поверх усього, не активуючи (Show сам по собі може лишити вікно під повноекранним).
        Win32.SetWindowPos(Handle, Win32.HWND_TOPMOST, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
        _hide.Stop();
        _hide.Start();
        return true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var back = Back(_lang);
        g.Clear(back);
        var fore = _lang == Lang.Uk ? Color.FromArgb(0x20, 0x20, 0x20) : Color.White;
        TextRenderer.DrawText(g, Label(_lang), Theme.Current.BodyStrong, ClientRectangle, fore,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
    }

    /// <summary>
    /// Прямокутник текстового курсора на екрані (фізичні пікселі): спершу класичний caret Win32, далі MSAA
    /// OBJID_CARET (браузери, Office). null — програма не повідомляє.
    /// </summary>
    public static Rectangle? CaretRectangle()
    {
        var fg = Win32.GetForegroundWindow();
        if (fg == 0) return null;
        uint tid = Win32.GetWindowThreadProcessId(fg, out _);
        var info = new Win32.GUITHREADINFO { cbSize = Marshal.SizeOf<Win32.GUITHREADINFO>() };
        if (!Win32.GetGUIThreadInfo(tid, ref info)) return null;

        if (info.hwndCaret != 0 && info.rcCaret.Bottom > info.rcCaret.Top)
        {
            // Початок клієнтської області — у фізичних пікселях (KeySwitcher — Per-Monitor V2), а сам курсор
            // програма без підтримки DPI повідомляє у своїх логічних: масштабуємо його окремо.
            var origin = new Win32.POINT { X = 0, Y = 0 };
            if (Win32.ClientToScreen(info.hwndCaret, ref origin))
            {
                var client = Rectangle.FromLTRB(info.rcCaret.Left, info.rcCaret.Top, info.rcCaret.Right, info.rcCaret.Bottom);
                return NativeUi.CaretToScreen(client, new Point(origin.X, origin.Y),
                    NativeUi.WindowDpi(info.hwndCaret), NativeUi.MonitorDpi(info.hwndCaret));
            }
        }

        var target = info.hwndFocus != 0 ? info.hwndFocus : fg;
        Accessibility.IAccessible? acc = null;
        try
        {
            var iid = Win32.IID_IAccessible;
            if (Win32.AccessibleObjectFromWindow(target, Win32.OBJID_CARET, ref iid, out acc) != 0 || acc is null) return null;
            acc.accLocation(out int l, out int t, out int w, out int h, 0);
            if (h <= 0 || (l == 0 && t == 0)) return null;
            return new Rectangle(l, t, Math.Max(1, w), h);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (acc is not null && Marshal.IsComObject(acc)) Marshal.ReleaseComObject(acc);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _hide.Dispose();
        base.Dispose(disposing);
    }
}
