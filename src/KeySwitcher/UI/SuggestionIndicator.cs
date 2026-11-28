using System.Drawing.Drawing2D;
using KeySwitcher.Core;
using KeySwitcher.Infrastructure;
using KeySwitcher.Native;
using KeySwitcher.UI.Fluent;

namespace KeySwitcher.UI;

/// <summary>
/// Режим підказки (А6): плашка «привіт?» біля текстового курсора з позначкою клавіші Tab. Не забирає фокус
/// і пропускає клацання крізь себе. Зникає сама через <see cref="SwitchEngine.SuggestionMs"/>.
/// </summary>
internal sealed class SuggestionIndicator : ClickThroughWindow
{
    private readonly System.Windows.Forms.Timer _hide = new() { Interval = SwitchEngine.SuggestionMs };
    private string _text = string.Empty;
    private int _request;

    /// <summary>Плашка зникла сама (час вийшов).</summary>
    public event Action? Expired;

    public SuggestionIndicator()
    {
        _hide.Tick += (_, _) =>
        {
            _hide.Stop();
            Hide();
            Expired?.Invoke();
        };
    }

    /// <summary>Текст плашки: «привіт?» (довгий — скорочується з початку).</summary>
    public static string Label(string text)
    {
        text = text.Trim();
        if (text.Length > 40) text = "…" + text[^39..];
        return text + "?";
    }

    /// <summary>Розмір плашки для тексту (пікселі пристрою).</summary>
    public Size Measure(string text)
    {
        var t = Theme.Current;
        var main = TextRenderer.MeasureText(Label(text), t.BodyStrong, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        var key = TextRenderer.MeasureText("Tab", t.Caption, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        int w = LogicalToDeviceUnits(10) + main.Width + LogicalToDeviceUnits(10) + key.Width + LogicalToDeviceUnits(12) + LogicalToDeviceUnits(8);
        return new Size(w, LogicalToDeviceUnits(28));
    }

    /// <summary>
    /// Показати підказку біля курсора активного вікна. Де курсор, програма може відповісти не одразу
    /// (<see cref="CaretLocator"/>): плашка з'являється після відповіді. Курсор не знайдено або показати
    /// не вдалось — викликається <paramref name="notShown"/> (підказку треба скасувати). Якщо поки чекали,
    /// підказку сховали чи замінили, не відбувається нічого.
    /// </summary>
    public void ShowFor(string text, Action notShown)
    {
        int request = ++_request;
        CaretLocator.Find(caret =>
        {
            if (request != _request || IsDisposed) return;
            if (caret is not { } found)
            {
                notShown();
                return;
            }
            try
            {
                Place(text, found);
            }
            catch (Exception ex)
            {
                notShown();
                Log.Error("плашка підказки", ex);
            }
        });
    }

    private void Place(string text, Rectangle caret)
    {
        SetText(text);
        var screen = Screen.FromPoint(caret.Location).WorkingArea;
        int x = Math.Clamp(caret.Left, screen.Left, Math.Max(screen.Left, screen.Right - Width));
        int y = caret.Bottom + LogicalToDeviceUnits(4);
        if (y + Height > screen.Bottom) y = caret.Top - Height - LogicalToDeviceUnits(4);
        Location = new Point(x, y);
        if (!Visible) Show();
        Win32.SetWindowPos(Handle, Win32.HWND_TOPMOST, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
        _hide.Stop();
        _hide.Start();
    }

    /// <summary>Задати текст і розмір без показу (і для перевірки вигляду).</summary>
    public void SetText(string text)
    {
        _text = text;
        Size = Measure(text);
        SetRoundRegion(Width, Height, LogicalToDeviceUnits(6));
        Invalidate();
    }

    public void HideNow()
    {
        _request++;
        _hide.Stop();
        if (Visible) Hide();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var t = Theme.Current;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(t.Card);
        Draw.StrokeRound(g, t.Accent, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), LogicalToDeviceUnits(6), LogicalToDeviceUnits(1));

        var label = Label(_text);
        var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        var main = TextRenderer.MeasureText(label, t.BodyStrong, Size.Empty, flags);
        int x = LogicalToDeviceUnits(10);
        TextRenderer.DrawText(g, label, t.BodyStrong, new Rectangle(x, 0, main.Width + 2, Height), t.Text, flags);

        // Клавіша Tab — маленький «кейкап».
        var key = TextRenderer.MeasureText("Tab", t.Caption, Size.Empty, flags);
        int kx = x + main.Width + LogicalToDeviceUnits(10);
        int kh = LogicalToDeviceUnits(18);
        var keyRect = new RectangleF(kx, (Height - kh) / 2f, key.Width + LogicalToDeviceUnits(12), kh);
        Draw.FillRound(g, t.Keycap, keyRect, LogicalToDeviceUnits(3));
        TextRenderer.DrawText(g, "Tab", t.Caption, Rectangle.Round(keyRect), t.TextSecondary,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _hide.Dispose();
        base.Dispose(disposing);
    }
}
