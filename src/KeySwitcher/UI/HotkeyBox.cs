using System.ComponentModel;
using System.Drawing.Drawing2D;
using KeySwitcher.Core;
using KeySwitcher.Native;
using KeySwitcher.UI.Fluent;
using static KeySwitcher.Infrastructure.Loc;

namespace KeySwitcher.UI;

/// <summary>
/// Поле запису гарячої клавіші: клацнути й натиснути комбінацію; показується «клавішами» (Ctrl + Shift + Q).
/// Right Ctrl, натиснутий і відпущений окремо, записується як «Right Ctrl».
/// Під час запису гарячі клавіші застосунку вимкнені (TrayApplication).
/// Клавіатура: Tab / Shift+Tab — перехід далі, Esc — скасувати набір, Backspace або Delete — очистити.
/// </summary>
internal sealed class HotkeyBox : FluentControl
{
    private Hotkey _value = Hotkey.None;
    private bool _rightCtrlAlone;
    private string? _partial;   // «Ctrl+Shift+…» під час набору
    private string? _hint;      // повідомлення про непридатну клавішу
    private bool _lastExtended; // біт 24 lParam останнього WM_KEYDOWN (відрізняє Ctrl+Pause від Ctrl+Scroll Lock)

    public event Action? ValueChanged;

    public HotkeyBox()
    {
        Focusable();
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.Text;
        Size = new Size(S(230), S(32));
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Hotkey Value
    {
        get => _value;
        set
        {
            _value = value;
            _partial = null;
            _hint = null;
            AccessibleDescription = value.DisplayText;
            Invalidate();
        }
    }

    /// <summary>Записати комбінацію так, ніби її натиснув користувач (подія ValueChanged).</summary>
    internal void Record(Hotkey value)
    {
        Value = value;
        ValueChanged?.Invoke();
    }

    /// <summary>Іде набір комбінації (Esc скасовує його, а не закриває вікно).</summary>
    public bool IsRecording => _partial is not null || _hint is not null;

    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) switch
        {
            Keys.Tab => (keyData & (Keys.Control | Keys.Alt)) != 0, // Tab і Shift+Tab — навігація
            Keys.Escape => IsRecording,
            _ => true
        };

    protected override bool ProcessKeyMessage(ref Message m)
    {
        const int WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104;
        if (m.Msg is WM_KEYDOWN or WM_SYSKEYDOWN)
            _lastExtended = (((long)m.LParam >> 24) & 1) != 0;
        return base.ProcessKeyMessage(ref m);
    }

    protected override void OnClick(EventArgs e) { Focus(); base.OnClick(e); }

    protected override void OnLostFocus(EventArgs e)
    {
        _partial = null;
        _hint = null;
        base.OnLostFocus(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        e.Handled = true;
        e.SuppressKeyPress = true;
        var key = e.KeyCode;
        _hint = null;

        if (key == Keys.Escape)
        {
            _partial = null;
            Invalidate();
            return;
        }
        if (key is Keys.Back or Keys.Delete && !e.Control && !e.Shift && !e.Alt)
        {
            Value = Hotkey.None;
            ValueChanged?.Invoke();
            return;
        }

        if (key is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin
            or Keys.LControlKey or Keys.RControlKey or Keys.LShiftKey or Keys.RShiftKey or Keys.LMenu or Keys.RMenu)
        {
            _rightCtrlAlone = key is Keys.ControlKey or Keys.RControlKey && !e.Shift && !e.Alt
                              && (Win32.GetKeyState(VirtualKeys.RControl) & 0x8000) != 0;
            _partial = Prefix(e);
            Invalidate();
            return;
        }
        _rightCtrlAlone = false;

        if ((Win32.GetKeyState(VirtualKeys.LWin) & 0x8000) != 0 || (Win32.GetKeyState(VirtualKeys.RWin) & 0x8000) != 0)
        {
            _hint = L("Win не підтримується");
            Invalidate();
            return;
        }

        // Ctrl+Pause і Ctrl+Scroll Lock обидва приходять як Cancel; розрізняє їх лише прапорець extended —
        // так само, як у хуку (Hotkey.NormalizeVk).
        int vk = Hotkey.NormalizeVk((int)key, _lastExtended);

        if (!Hotkey.IsSupportedKey(vk))
        {
            _hint = L("Цю клавішу не можна використати");
            Invalidate();
            return;
        }
        Value = new Hotkey(vk, e.Control, e.Shift, e.Alt);
        ValueChanged?.Invoke();
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        e.Handled = true;
        if (_rightCtrlAlone && e.KeyCode is Keys.ControlKey or Keys.RControlKey)
        {
            _rightCtrlAlone = false;
            Value = Hotkey.RightCtrlAlone;
            ValueChanged?.Invoke();
            return;
        }
        if (!e.Control && !e.Shift && !e.Alt && _partial is not null)
        {
            _partial = null;
            Invalidate();
        }
    }

    private static string Prefix(KeyEventArgs e) =>
        (e.Control ? "Ctrl+" : "") + (e.Shift ? "Shift+" : "") + (e.Alt ? "Alt+" : "");

    private static IEnumerable<string> Caps(Hotkey h)
    {
        if (h.IsRightCtrlAlone) { yield return "Right Ctrl"; yield break; }
        if (h.Ctrl) yield return "Ctrl";
        if (h.Shift) yield return "Shift";
        if (h.Alt) yield return "Alt";
        yield return Hotkey.KeyName(h.Vk);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        bool hover = Hover && !Focused;
        Draw.FillRound(g, hover ? Theme.Blend(T.Control, T.Subtle) : T.Control, r, S(4));
        Draw.StrokeRound(g, Focused ? T.Accent : hover && T.IsHighContrast ? T.HoverStroke : T.ControlStroke, r, S(4),
            Focused || (hover && T.IsHighContrast) ? 1.5f : 1f);

        if (Focused && (_partial is not null || _hint is not null))
        {
            var text = _hint ?? (_partial + "…");
            Draw.Text(g, text, T.Body, new Rectangle(S(10), 0, Width - S(20), Height), _hint is null ? T.Text : T.Danger);
            return;
        }
        if (Focused && _value.IsNone)
        {
            Draw.Text(g, L("Натисніть комбінацію…"), T.Body, new Rectangle(S(10), 0, Width - S(20), Height), T.TextSecondary);
            return;
        }
        if (_value.IsNone)
        {
            Draw.Text(g, L("Не призначено"), T.Body, new Rectangle(S(10), 0, Width - S(20), Height), T.TextSecondary);
            return;
        }

        int x = S(8);
        foreach (var cap in Caps(_value))
        {
            int w = TextRenderer.MeasureText(cap, T.Caption).Width + S(12);
            var kr = new RectangleF(x, S(5), w, Height - S(10));
            Draw.FillRound(g, T.Keycap, kr, S(3));
            Draw.StrokeRound(g, T.ControlStroke, kr, S(3));
            Draw.Text(g, cap, T.Caption, Rectangle.Round(kr), T.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            x += w + S(6);
        }
        if (Focused)
            Draw.Text(g, L("змінити: натисніть нову"), T.Caption, new Rectangle(x + S(2), 0, Width - x - S(6), Height), T.TextSecondary);
    }
}
