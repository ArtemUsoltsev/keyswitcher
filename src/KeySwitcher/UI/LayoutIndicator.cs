using System.Drawing.Drawing2D;
using KeySwitcher.Core;
using KeySwitcher.Infrastructure;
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
    private int _request;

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

    /// <summary>
    /// Показати мову біля курсора активного вікна. Де курсор, програма може відповісти не одразу
    /// (<see cref="CaretLocator"/>): плашка з'являється після відповіді; курсор не знайдено — не з'являється.
    /// </summary>
    public void ShowFor(Lang lang)
    {
        int request = ++_request;
        CaretLocator.Find(caret =>
        {
            // Поки чекали, мову перемкнули ще раз — важить лише останній запит.
            if (request != _request || IsDisposed || caret is not { } found) return;
            try
            {
                Place(lang, found);
            }
            catch (Exception ex)
            {
                Log.Error("індикатор мови", ex);
            }
        });
    }

    private void Place(Lang lang, Rectangle caret)
    {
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

    protected override void Dispose(bool disposing)
    {
        if (disposing) _hide.Dispose();
        base.Dispose(disposing);
    }
}
