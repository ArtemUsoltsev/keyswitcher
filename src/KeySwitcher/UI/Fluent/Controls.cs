using System.ComponentModel;
using System.Drawing.Drawing2D;
using static KeySwitcher.Infrastructure.Loc;

namespace KeySwitcher.UI.Fluent;

/// <summary>Спільне для намальованих кодом елементів: тема, масштаб, заокруглені прямокутники.</summary>
internal static class Draw
{
    public static GraphicsPath Round(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0.5f) { path.AddRectangle(r); return path; }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void FillRound(Graphics g, Color color, RectangleF r, float radius)
    {
        using var path = Round(r, radius);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    public static void StrokeRound(Graphics g, Color color, RectangleF r, float radius, float width = 1f)
    {
        using var path = Round(r, radius);
        using var pen = new Pen(color, width);
        g.DrawPath(pen, path);
    }

    public static void Text(Graphics g, string text, Font font, Rectangle bounds, Color color,
        TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix) =>
        TextRenderer.DrawText(g, text, font, bounds, color, flags);

    public static void Icon(Graphics g, string glyph, Font font, Rectangle bounds, Color color) =>
        TextRenderer.DrawText(g, glyph, font, bounds, color,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);

    public static void Focus(Graphics g, Control c, float radius)
    {
        var t = Theme.Current;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        StrokeRound(g, t.Text, new RectangleF(1, 1, c.Width - 3, c.Height - 3), radius, 2f);
    }

    /// <summary>
    /// Підсвітка наведення: напівпрозора заливка, а в контрастній темі — рамка системного кольору виділення
    /// (заливка кольором виділення сховала б текст звичайного кольору).
    /// </summary>
    public static void Hover(Graphics g, RectangleF r, float radius, bool pressed = false)
    {
        var t = Theme.Current;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (t.IsHighContrast)
            StrokeRound(g, SystemColors.Highlight, new RectangleF(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2), radius, 2f);
        else
            FillRound(g, pressed ? t.SubtlePressed : t.Subtle, r, radius);
    }
}

/// <summary>Базовий намальований елемент: подвійна буферизація, наведення, натискання.</summary>
internal abstract class FluentControl : Control
{
    protected bool Hover;
    protected bool Pressed;

    protected FluentControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        // Типово елемент лише малює (рядок списку, підпис): Tab на ньому не зупиняється.
        // Елементи, з якими працюють з клавіатури, вмикають це через Focusable().
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        BackColor = Color.Transparent;
    }

    /// <summary>Елемент приймає фокус і стоїть у порядку обходу Tab.</summary>
    protected void Focusable()
    {
        SetStyle(ControlStyles.Selectable, true);
        TabStop = true;
    }

    protected Theme T => Theme.Current;
    protected int S(int v) => LogicalToDeviceUnits(v);

    /// <summary>
    /// Per-Monitor V2: вікно перейшло на монітор з іншим масштабом. Розмір, заданий у конструкторі в пікселях
    /// старого масштабу, перераховується; положення задає батьківський елемент у своєму OnLayout.
    /// </summary>
    protected override void RescaleConstantsForDpi(int deviceDpiOld, int deviceDpiNew)
    {
        base.RescaleConstantsForDpi(deviceDpiOld, deviceDpiNew);
        if (deviceDpiOld > 0 && deviceDpiOld != deviceDpiNew)
            Size = new Size(Width * deviceDpiNew / deviceDpiOld, Height * deviceDpiNew / deviceDpiOld);
    }

    protected override void OnMouseEnter(EventArgs e) { Hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { Hover = false; Pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { Pressed = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { Pressed = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
}

/// <summary>
/// Кнопка: акцентна або звичайна, з необов'язковою іконкою. IButtonControl — щоб працювали AcceptButton
/// і CancelButton форми (Enter і Esc) та Enter на кнопці у фокусі.
/// </summary>
internal sealed class FluentButton : FluentControl, IButtonControl
{
    public bool Accent { get; set; }
    public string? IconGlyph { get; set; }

    public FluentButton(string text, bool accent = false, string? glyph = null)
    {
        Text = text;
        Accent = accent;
        IconGlyph = glyph;
        Focusable();
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.PushButton;
        AccessibleName = string.IsNullOrEmpty(text) ? null : text;
        Size = PreferredSize;
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        int w = S(12) * 2;
        if (!string.IsNullOrEmpty(Text)) w += TextRenderer.MeasureText(Text, T.Body).Width;
        if (IconGlyph is not null) w += S(16) + (string.IsNullOrEmpty(Text) ? 0 : S(8));
        if (string.IsNullOrEmpty(Text)) w = S(32);
        return new Size(w, S(32));
    }

    protected override void OnTextChanged(EventArgs e) { Size = PreferredSize; base.OnTextChanged(e); }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public DialogResult DialogResult { get; set; }

    public void NotifyDefault(bool value) { }

    public void PerformClick()
    {
        if (Enabled && Visible) OnClick(EventArgs.Empty);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter) { OnClick(EventArgs.Empty); e.Handled = true; }
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        Color back, fore, stroke;
        if (!Enabled)
        {
            back = T.Control; fore = T.TextDisabled; stroke = T.ControlStroke;
        }
        else if (Accent)
        {
            back = Pressed ? Theme.Blend(T.Accent, Color.FromArgb(40, T.Window)) : Hover ? Theme.Blend(T.Accent, Color.FromArgb(25, T.Window)) : T.Accent;
            fore = T.OnAccent; stroke = back;
        }
        else
        {
            back = Pressed ? Theme.Blend(T.Control, T.SubtlePressed) : Hover ? Theme.Blend(T.Control, T.Subtle) : T.Control;
            fore = T.Text; stroke = T.IsHighContrast && (Hover || Pressed) ? T.HoverStroke : T.ControlStroke;
        }
        Draw.FillRound(g, back, r, S(4));
        Draw.StrokeRound(g, stroke, r, S(4), T.IsHighContrast && Hover ? 2f : 1f);

        int x = S(12);
        if (string.IsNullOrEmpty(Text) && IconGlyph is not null)
        {
            Draw.Icon(g, IconGlyph, T.IconsSmall, ClientRectangle, fore);
        }
        else
        {
            int contentW = TextRenderer.MeasureText(Text, T.Body).Width + (IconGlyph is null ? 0 : S(24));
            x = (Width - contentW) / 2;
            if (IconGlyph is not null)
            {
                Draw.Icon(g, IconGlyph, T.IconsSmall, new Rectangle(x, 0, S(16), Height), fore);
                x += S(24);
            }
            Draw.Text(g, Text, T.Body, new Rectangle(x, 0, Width - x, Height), fore);
        }
        if (Focused) Draw.Focus(g, this, S(5));
    }
}

/// <summary>Перемикач «Увімк./Вимк.» як у Параметрах Windows 11.</summary>
internal sealed class ToggleSwitch : FluentControl
{
    private bool _checked;
    public event EventHandler? CheckedChanged;

    public ToggleSwitch()
    {
        Focusable();
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.CheckButton;
        Size = new Size(S(96), S(32));
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            Invalidate();
            if (IsHandleCreated)
            {
                AccessibilityNotifyClients(AccessibleEvents.StateChange, -1);
                AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
            }
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    internal string StateText => _checked ? L("Увімкнено") : L("Вимкнено");

    protected override AccessibleObject CreateAccessibilityInstance() => new ToggleAccessible(this);

    /// <summary>Екранний диктор: «перемикач, позначено» і значення «Увімкнено»/«Вимкнено».</summary>
    private sealed class ToggleAccessible : ControlAccessibleObject
    {
        private readonly ToggleSwitch _owner;

        public ToggleAccessible(ToggleSwitch owner) : base(owner)
        {
            _owner = owner;
        }

        public override AccessibleRole Role => AccessibleRole.CheckButton;

        public override AccessibleStates State
        {
            get
            {
                var s = AccessibleStates.Focusable;
                if (_owner._checked) s |= AccessibleStates.Checked;
                if (_owner.Focused) s |= AccessibleStates.Focused;
                if (!_owner.Enabled) s |= AccessibleStates.Unavailable;
                return s;
            }
        }

        public override string? Value
        {
            get => _owner.StateText;
            set { }
        }

        public override string DefaultAction => _owner._checked ? L("Вимкнути") : L("Увімкнути");

        public override void DoDefaultAction()
        {
            if (_owner.Enabled) _owner.Checked = !_owner.Checked;
        }
    }

    protected override void OnClick(EventArgs e) { if (Enabled) Checked = !Checked; base.OnClick(e); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Space && Enabled) { Checked = !Checked; e.Handled = true; }
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int tw = S(40), th = S(20);
        var track = new RectangleF(Width - tw - S(2), (Height - th) / 2f, tw, th);
        var label = Checked ? L("Увімк.") : L("Вимк.");
        Draw.Text(g, label, T.Body, new Rectangle(0, 0, (int)track.X - S(10), Height), Enabled ? T.Text : T.TextDisabled,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        float knob = Hover && Enabled ? S(14) : S(12);
        if (Checked)
        {
            var fill = Enabled ? (Hover ? Theme.Blend(T.Accent, Color.FromArgb(25, T.Window)) : T.Accent) : T.TextDisabled;
            Draw.FillRound(g, fill, track, th / 2f);
            using var b = new SolidBrush(Enabled ? T.OnAccent : T.Card);
            g.FillEllipse(b, track.Right - th / 2f - knob / 2f, track.Y + (th - knob) / 2f, knob, knob);
        }
        else
        {
            if (Hover && Enabled) Draw.Hover(g, track, th / 2f);
            var stroke = Enabled ? T.TextSecondary : T.TextDisabled;
            Draw.StrokeRound(g, stroke, new RectangleF(track.X + 0.5f, track.Y + 0.5f, track.Width - 1, track.Height - 1), th / 2f);
            using var b = new SolidBrush(stroke);
            g.FillEllipse(b, track.X + th / 2f - knob / 2f, track.Y + (th - knob) / 2f, knob, knob);
        }
        if (Focused)
            Draw.StrokeRound(g, T.Text, new RectangleF(track.X - S(3), track.Y - S(3), track.Width + S(6), track.Height + S(6)), th / 2f + S(3), 2f);
    }
}

/// <summary>Сегментований вибір з кількох варіантів (замість випадаючих списків і лічильників).</summary>
internal sealed class Segmented : FluentControl
{
    private readonly string[] _items;
    private int _selected;
    private int _hoverIndex = -1;
    public event EventHandler? SelectedChanged;

    public Segmented(params string[] items)
    {
        _items = items;
        Focusable();
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.List;
        Size = PreferredSize;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SelectedIndex
    {
        get => _selected;
        set
        {
            value = Math.Clamp(value, 0, _items.Length - 1);
            if (_selected == value) return;
            _selected = value;
            Invalidate();
            if (IsHandleCreated)
            {
                AccessibilityNotifyClients(AccessibleEvents.Selection, value);
                AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
            }
            SelectedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    internal IReadOnlyList<string> Items => _items;

    private RectangleF SegmentBounds(int i)
    {
        float seg = (Width - S(4)) / (float)_items.Length;
        return new RectangleF(S(2) + i * seg, S(2), seg, Height - S(4));
    }

    protected override AccessibleObject CreateAccessibilityInstance() => new SegmentedAccessible(this);

    /// <summary>Екранний диктор: група перемикачів, кожен варіант — окремий елемент зі станом «вибрано».</summary>
    private sealed class SegmentedAccessible : ControlAccessibleObject
    {
        private readonly Segmented _owner;

        public SegmentedAccessible(Segmented owner) : base(owner)
        {
            _owner = owner;
        }

        public override AccessibleRole Role => AccessibleRole.List;

        public override string? Value
        {
            get => _owner._items[_owner._selected];
            set { }
        }

        public override AccessibleStates State
        {
            get
            {
                var s = AccessibleStates.Focusable;
                if (_owner.Focused) s |= AccessibleStates.Focused;
                if (!_owner.Enabled) s |= AccessibleStates.Unavailable;
                return s;
            }
        }

        public override int GetChildCount() => _owner._items.Length;

        public override AccessibleObject? GetChild(int index) =>
            index >= 0 && index < _owner._items.Length ? new SegmentAccessible(_owner, this, index) : null;

        public override AccessibleObject? GetFocused() => _owner.Focused ? GetChild(_owner._selected) : null;

        public override AccessibleObject? GetSelected() => GetChild(_owner._selected);
    }

    private sealed class SegmentAccessible : AccessibleObject
    {
        private readonly Segmented _owner;
        private readonly AccessibleObject _parent;
        private readonly int _index;

        public SegmentAccessible(Segmented owner, AccessibleObject parent, int index)
        {
            _owner = owner;
            _parent = parent;
            _index = index;
        }

        public override string? Name
        {
            get => _owner._items[_index];
            set { }
        }

        public override AccessibleRole Role => AccessibleRole.RadioButton;

        public override AccessibleObject? Parent => _parent;

        public override AccessibleStates State
        {
            get
            {
                var s = AccessibleStates.Selectable | AccessibleStates.Focusable;
                if (_index == _owner._selected) s |= AccessibleStates.Checked | AccessibleStates.Selected;
                if (_index == _owner._selected && _owner.Focused) s |= AccessibleStates.Focused;
                if (!_owner.Enabled) s |= AccessibleStates.Unavailable;
                return s;
            }
        }

        public override Rectangle Bounds =>
            _owner.IsHandleCreated ? _owner.RectangleToScreen(Rectangle.Round(_owner.SegmentBounds(_index))) : Rectangle.Empty;

        public override string DefaultAction => L("Вибрати");

        public override void DoDefaultAction()
        {
            if (_owner.Enabled) _owner.SelectedIndex = _index;
        }

        public override void Select(AccessibleSelection flags)
        {
            if ((flags & (AccessibleSelection.TakeSelection | AccessibleSelection.AddSelection)) != 0 && _owner.Enabled)
                _owner.SelectedIndex = _index;
            if ((flags & AccessibleSelection.TakeFocus) != 0) _owner.Focus();
        }
    }

    private int SegmentWidth => _items.Max(i => TextRenderer.MeasureText(i, T.Body).Width) + S(24);

    public override Size GetPreferredSize(Size proposedSize) => new(SegmentWidth * _items.Length + S(4), S(32));

    private int IndexAt(int x) => Math.Clamp((x - S(2)) / Math.Max(1, (Width - S(4)) / _items.Length), 0, _items.Length - 1);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int i = IndexAt(e.X);
        if (i != _hoverIndex) { _hoverIndex = i; Invalidate(); }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e) { _hoverIndex = -1; base.OnMouseLeave(e); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        if (Enabled) { SelectedIndex = IndexAt(e.X); Focus(); }
        base.OnMouseClick(e);
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!Enabled) return;
        if (e.KeyCode == Keys.Left) { SelectedIndex--; e.Handled = true; }
        if (e.KeyCode == Keys.Right) { SelectedIndex++; e.Handled = true; }
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var outer = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        Draw.FillRound(g, T.Control, outer, S(5));
        Draw.StrokeRound(g, T.ControlStroke, outer, S(5));
        for (int i = 0; i < _items.Length; i++)
        {
            var r = SegmentBounds(i);
            Color fore = Enabled ? T.Text : T.TextDisabled;
            if (i == _selected)
            {
                Draw.FillRound(g, Enabled ? T.Accent : T.TextDisabled, r, S(4));
                fore = T.OnAccent;
            }
            else if (i == _hoverIndex && Enabled)
            {
                Draw.Hover(g, r, S(4));
            }
            Draw.Text(g, _items[i], i == _selected ? T.BodyStrong : T.Body, Rectangle.Round(r), fore,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
        if (Focused) Draw.Focus(g, this, S(6));
    }
}

/// <summary>Однорядкове поле введення з заокругленою рамкою й акцентною лінією знизу у фокусі.</summary>
internal sealed class TextField : Panel
{
    public TextBox Box { get; } = new() { BorderStyle = BorderStyle.None };

    public TextField(string placeholder)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        var t = Theme.Current;
        Box.Font = t.Body;
        Box.PlaceholderText = placeholder;
        Box.AccessibleName = placeholder;
        Box.GotFocus += (_, _) => Invalidate();
        Box.LostFocus += (_, _) => Invalidate();
        Controls.Add(Box);
        Size = new Size(LogicalToDeviceUnits(220), LogicalToDeviceUnits(32));
        ApplyTheme();
    }

    public void ApplyTheme()
    {
        var t = Theme.Current;
        BackColor = t.Control;
        Box.BackColor = t.Control;
        Box.ForeColor = t.Text;
        Invalidate();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        int pad = LogicalToDeviceUnits(10);
        Box.SetBounds(pad, (Height - Box.Height) / 2, Width - pad * 2, Box.Height);
        base.OnLayout(levent);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var t = Theme.Current;
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? t.Card);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        Draw.FillRound(g, t.Control, r, LogicalToDeviceUnits(4));
        Draw.StrokeRound(g, t.ControlStroke, r, LogicalToDeviceUnits(4));
        if (Box.Focused)
        {
            using var pen = new Pen(t.Accent, LogicalToDeviceUnits(2));
            g.SmoothingMode = SmoothingMode.None;
            g.DrawLine(pen, LogicalToDeviceUnits(3), Height - LogicalToDeviceUnits(1), Width - LogicalToDeviceUnits(4), Height - LogicalToDeviceUnits(1));
        }
    }
}

/// <summary>Пункт бокової навігації: іконка, підпис, акцентна риска для вибраного.</summary>
internal sealed class NavItem : FluentControl
{
    public string IconGlyph { get; }
    private bool _selected;

    public NavItem(string text, string glyph)
    {
        Text = text;
        IconGlyph = glyph;
        Focusable();
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.PageTab;
        AccessibleName = text;
        Height = S(38);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Selected
    {
        get => _selected;
        set { _selected = value; Invalidate(); }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter) { OnClick(EventArgs.Empty); e.Handled = true; }
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0, S(2), Width, Height - S(4));
        if (_selected) Draw.FillRound(g, Theme.Blend(T.Nav, Color.FromArgb(T.IsDark ? 0x12 : 0x0C, T.IsDark ? Color.White : Color.Black)), r, S(4));
        else if (Hover) Draw.Hover(g, r, S(4));
        if (_selected)
            Draw.FillRound(g, T.Accent, new RectangleF(0, Height / 2f - S(8), S(3), S(16)), S(2));
        Draw.Icon(g, IconGlyph, T.Icons, new Rectangle(S(12), 0, S(20), Height), T.Text);
        Draw.Text(g, Text, T.Body, new Rectangle(S(44), 0, Width - S(48), Height), T.Text);
        if (Focused) Draw.Focus(g, this, S(5));
    }
}

/// <summary>Елемент сторінки, що сам рахує свою висоту за шириною.</summary>
internal interface IAutoHeight
{
    int MeasureHeight(int width);
}

/// <summary>Картка: заокруглений прямокутник з тонкою рамкою.</summary>
internal class Card : Panel, IAutoHeight
{
    public Card()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Theme.Current.Card;
    }

    protected Theme T => Theme.Current;
    protected int S(int v) => LogicalToDeviceUnits(v);

    public virtual int MeasureHeight(int width) => Height;

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? T.Window);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        Draw.FillRound(g, T.Card, r, S(6));
        Draw.StrokeRound(g, T.CardBorder, r, S(6));
    }
}

/// <summary>
/// Рядок налаштування як у Параметрах Windows 11: іконка, назва, опис, елемент керування праворуч.
/// </summary>
internal sealed class SettingRow : Card
{
    private readonly string _glyph;
    private readonly string _title;
    private string _description;
    private string _error = string.Empty;
    public Control? Trailing { get; }

    public SettingRow(string glyph, string title, string description, Control? trailing)
    {
        _glyph = glyph;
        _title = title;
        _description = description;
        Trailing = trailing;
        AccessibleName = title;
        AccessibleDescription = description;
        if (trailing is not null)
        {
            trailing.AccessibleName ??= title;
            Controls.Add(trailing);
        }
    }

    public string Description
    {
        get => _description;
        set { _description = value; UpdateAccessible(); Invalidate(); Parent?.PerformLayout(); }
    }

    /// <summary>Помилка під описом (червоним); порожньо — немає.</summary>
    public string Error
    {
        get => _error;
        set
        {
            value ??= string.Empty;
            if (_error == value) return;
            _error = value;
            UpdateAccessible();
            Invalidate();
            Parent?.PerformLayout();
            PerformLayout();
        }
    }

    private void UpdateAccessible() =>
        AccessibleDescription = _error.Length == 0 ? _description : _description + ". " + _error;

    private int TextLeft => S(56);

    /// <summary>Вузький рядок: елемент керування переходить під текст, а не налазить на нього.</summary>
    private bool Stacked(int width) => Trailing is not null && width - TextLeft - Trailing.Width - S(32) < S(160);

    private int TextWidth(int width) => Stacked(width)
        ? Math.Max(S(80), width - TextLeft - S(16))
        : Math.Max(S(80), width - TextLeft - (Trailing?.Width ?? 0) - S(32));

    private const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;

    private (int Title, int Description, int Error) TextHeights(int width)
    {
        int w = TextWidth(width);
        int titleH = TextRenderer.MeasureText(_title, T.Body).Height;
        int descH = string.IsNullOrEmpty(_description) ? 0 : TextRenderer.MeasureText(_description, T.Caption, new Size(w, int.MaxValue), Wrap).Height;
        int errorH = _error.Length == 0 ? 0 : S(4) + TextRenderer.MeasureText(_error, T.Caption, new Size(w, int.MaxValue), Wrap).Height;
        return (titleH, descH, errorH);
    }

    public override int MeasureHeight(int width)
    {
        var (titleH, descH, errorH) = TextHeights(width);
        int text = titleH + descH + errorH;
        if (Stacked(width)) return S(16) + text + S(8) + Trailing!.Height + S(16);
        return Math.Max(S(68), S(20) + text + S(20));
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        if (Trailing is not null)
        {
            if (Stacked(Width))
            {
                var (titleH, descH, errorH) = TextHeights(Width);
                Trailing.Location = new Point(TextLeft, S(16) + titleH + descH + errorH + S(8));
            }
            else
            {
                Trailing.Location = new Point(Width - Trailing.Width - S(16), (Height - Trailing.Height) / 2);
            }
        }
        base.OnLayout(levent);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var (titleH, descH, errorH) = TextHeights(Width);
        bool stacked = Stacked(Width);
        int top = stacked ? S(16) : (Height - titleH - descH - errorH) / 2;
        int w = TextWidth(Width);
        Draw.Icon(g, _glyph, T.Icons, stacked ? new Rectangle(S(16), top, S(24), titleH) : new Rectangle(S(16), 0, S(24), Height), T.Text);
        Draw.Text(g, _title, T.Body, new Rectangle(TextLeft, top, w, titleH), T.Text);
        if (descH > 0)
            Draw.Text(g, _description, T.Caption, new Rectangle(TextLeft, top + titleH, w, descH), T.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.Top | Wrap);
        if (errorH > 0)
            Draw.Text(g, _error, T.Caption, new Rectangle(TextLeft, top + titleH + descH + S(4), w, errorH - S(4)), T.Danger,
                TextFormatFlags.Left | TextFormatFlags.Top | Wrap);
    }
}

/// <summary>Заголовок групи налаштувань (семибольд, без рамки — групує типографіка). Фокус не приймає.</summary>
internal sealed class SectionHeader : Control, IAutoHeight
{
    public SectionHeader(string text)
    {
        Text = text;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        AccessibleRole = AccessibleRole.StaticText;
        AccessibleName = text;
    }

    public int MeasureHeight(int width) => TextRenderer.MeasureText(Text, Theme.Current.BodyStrong).Height + LogicalToDeviceUnits(14);

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor ?? Theme.Current.Window);
        Draw.Text(e.Graphics, Text, Theme.Current.BodyStrong,
            new Rectangle(LogicalToDeviceUnits(2), LogicalToDeviceUnits(10), Width, Height - LogicalToDeviceUnits(10)),
            Theme.Current.Text, TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPrefix);
    }
}

/// <summary>Абзац тексту на сторінці (з переносом рядків). Фокус не приймає.</summary>
internal sealed class Paragraph : Control, IAutoHeight
{
    private readonly bool _secondary;
    private readonly Func<Theme, Font> _font;

    public Paragraph(string text, bool secondary = true, Func<Theme, Font>? font = null)
    {
        Text = text;
        _secondary = secondary;
        _font = font ?? (t => t.Body);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        AccessibleRole = AccessibleRole.StaticText;
        AccessibleName = text;
    }

    public Color? Color { get; set; }

    public int MeasureHeight(int width) => string.IsNullOrEmpty(Text) ? 0 :
        TextRenderer.MeasureText(Text, _font(Theme.Current), new Size(width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height
        + LogicalToDeviceUnits(4);

    protected override void OnTextChanged(EventArgs e) { AccessibleName = Text; Invalidate(); Parent?.PerformLayout(); base.OnTextChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var t = Theme.Current;
        e.Graphics.Clear(Parent?.BackColor ?? t.Window);
        Draw.Text(e.Graphics, Text, _font(t), ClientRectangle, Color ?? (_secondary ? t.TextSecondary : t.Text),
            TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
    }
}

/// <summary>Сторінка: прокручуваний стовпчик елементів на всю ширину з однаковими відступами.</summary>
internal sealed class PagePanel : Panel
{
    private readonly Dictionary<Control, int> _gapBefore = new();

    public PagePanel()
    {
        AutoScroll = true;
        DoubleBuffered = true;
        BackColor = Theme.Current.Window;
        Padding = new Padding(LogicalToDeviceUnits(28), LogicalToDeviceUnits(20), LogicalToDeviceUnits(28), LogicalToDeviceUnits(28));
    }

    public T Add<T>(T control, int gapBefore = 4) where T : Control
    {
        _gapBefore[control] = LogicalToDeviceUnits(gapBefore);
        Controls.Add(control);
        return control;
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        int width = ClientSize.Width - Padding.Horizontal;
        int y = Padding.Top + AutoScrollPosition.Y;
        foreach (Control c in Controls)
        {
            // Поки вікно ще не показане, Visible хибне для всіх: тоді розкладаємо все (і для DrawToBitmap).
            if (!c.Visible && Visible) continue;
            y += _gapBefore.GetValueOrDefault(c);
            int h = c is IAutoHeight a ? a.MeasureHeight(width) : c.Height;
            c.SetBounds(Padding.Left, y, c is IAutoHeight ? width : c.Width, h);
            y += h;
        }
        AutoScrollMinSize = new Size(0, y - AutoScrollPosition.Y + Padding.Bottom);
        base.OnLayout(levent);
    }
}
