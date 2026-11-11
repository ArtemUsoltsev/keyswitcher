using System.Drawing.Drawing2D;
using KeySwitcher.Core;
using KeySwitcher.Settings;
using KeySwitcher.UI.Fluent;
using static KeySwitcher.Infrastructure.Loc;

namespace KeySwitcher.UI;

/// <summary>
/// Список «програма → мова» (В4): рядки з назвою процесу, мовою й кнопкою видалення; знизу — поле назви,
/// вибір мови, «Додати» і «Вибрати з відкритих…».
/// </summary>
internal sealed class ProcessLanguageCard : Card
{
    private readonly Dictionary<string, string> _map;
    private readonly Lang[] _langs;
    private readonly TextField _input;
    private readonly Segmented _lang;
    private readonly FluentButton _add;
    private readonly FluentButton _pick;
    private readonly Func<string?> _picker;
    private bool _readOnly;

    public event Action? Changed;

    public ProcessLanguageCard(IReadOnlyDictionary<string, string> map, IReadOnlyList<Lang> langs, Func<string?> picker)
    {
        _map = new Dictionary<string, string>(map.ToDictionary(kv => kv.Key, kv => kv.Value), StringComparer.OrdinalIgnoreCase);
        _langs = langs.ToArray();
        _picker = picker;
        _input = new TextField(L("Програма, наприклад code.exe")) { BackColor = T.Card };
        _lang = new Segmented(_langs.Select(LayoutIndicator.Label).ToArray()) { Name = "ProcessLanguage", AccessibleName = L("Мова") };
        _add = new FluentButton(L("Додати"), accent: true, glyph: Glyph.Add);
        _pick = new FluentButton(L("Вибрати з відкритих…"), glyph: Glyph.App);
        _add.Click += (_, _) => AddItem(_input.Box.Text);
        _pick.Click += (_, _) =>
        {
            if (_picker() is { } name) AddItem(name);
        };
        _input.Box.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { AddItem(_input.Box.Text); e.SuppressKeyPress = true; }
        };
        Controls.Add(_input);
        Controls.Add(_lang);
        Controls.Add(_add);
        Controls.Add(_pick);
        Rebuild();
    }

    public IReadOnlyDictionary<string, string> Map => _map;

    /// <summary>Вміст змінено поза вікном (хостом): без події Changed.</summary>
    public void SetMap(IReadOnlyDictionary<string, string> map)
    {
        _map.Clear();
        foreach (var (process, code) in map) _map[process] = code;
        Rebuild();
    }

    /// <summary>Список задано адміністратором: лише перегляд.</summary>
    public bool ReadOnly
    {
        get => _readOnly;
        set
        {
            _readOnly = value;
            _input.Visible = _lang.Visible = _add.Visible = _pick.Visible = !value;
            Rebuild();
        }
    }

    private void AddItem(string raw)
    {
        var name = ProcessLanguageMap.NormalizeProcess(raw);
        if (name.Length == 0) return;
        var code = _langs[Math.Clamp(_lang.SelectedIndex, 0, _langs.Length - 1)].Code();
        if (!_map.TryGetValue(name, out var old) || old != code)
        {
            _map[name] = code;
            Rebuild();
            Changed?.Invoke();
        }
        _input.Box.Clear();
        _input.Box.Focus();
    }

    private void Rebuild()
    {
        foreach (var row in Controls.OfType<Row>().ToList()) { Controls.Remove(row); row.Dispose(); }
        foreach (var (process, code) in _map.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            var label = LangExtensions.FromCode(code) is Lang l ? LayoutIndicator.Label(l) : code.ToUpperInvariant();
            var row = new Row(process, label, !_readOnly);
            row.Removed += () =>
            {
                _map.Remove(process);
                Rebuild();
                Changed?.Invoke();
            };
            Controls.Add(row);
        }
        Parent?.PerformLayout();
        PerformLayout();
        Invalidate();
    }

    private int RowH => S(40);
    private int ListH => S(12) + Math.Max(1, _map.Count) * RowH + S(12);

    public override int MeasureHeight(int width) => ListH + (_readOnly ? S(36) : S(32) + S(8) + S(32) + S(16));

    protected override void OnLayout(LayoutEventArgs levent)
    {
        int y = S(12);
        foreach (var row in Controls.OfType<Row>())
        {
            row.SetBounds(S(8), y, Width - S(16), RowH);
            y += RowH;
        }
        y = ListH;
        int x = S(16);
        _lang.Location = new Point(Width - S(16) - _lang.Width, y);
        _input.SetBounds(x, y, Math.Max(S(140), _lang.Left - S(8) - x), S(32));
        y += S(32) + S(8);
        _add.Location = new Point(x, y);
        _pick.Location = new Point(_add.Right + S(8), y);
        base.OnLayout(levent);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_map.Count == 0)
            Draw.Text(e.Graphics, L("Список порожній"), T.Body, new Rectangle(S(24), S(12), Width - S(48), RowH), T.TextSecondary);
        int sepY = ListH - S(6);
        using var pen = new Pen(T.CardBorder);
        e.Graphics.DrawLine(pen, 0, sepY, Width, sepY);
        if (_readOnly)
            Draw.Text(e.Graphics, SettingsForm.LockedCaption, T.Caption, new Rectangle(S(24), ListH, Width - S(48), S(24)), T.TextSecondary);
    }

    /// <summary>Рядок: назва програми, мова і кнопка видалення.</summary>
    private sealed class Row : FluentControl
    {
        private readonly string _lang;
        private readonly FluentButton _remove;
        public event Action? Removed;

        public Row(string process, string lang, bool removable)
        {
            Text = process;
            _lang = lang;
            AccessibleRole = AccessibleRole.ListItem;
            AccessibleName = $"{process}: {lang}";
            _remove = new FluentButton(string.Empty, glyph: Glyph.Delete) { AccessibleName = L("Видалити {0}", process), Visible = removable };
            _remove.Click += (_, _) => Removed?.Invoke();
            Controls.Add(_remove);
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            _remove.Location = new Point(Width - _remove.Width - S(8), (Height - _remove.Height) / 2);
            base.OnLayout(levent);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (Hover) Draw.Hover(g, new RectangleF(0, 0, Width, Height), S(4));
            int badgeW = S(40), badgeH = S(22);
            int badgeX = Width - S(56) - badgeW;
            Draw.Text(g, Text, T.Body, new Rectangle(S(16), 0, Math.Max(0, badgeX - S(24)), Height), T.Text);
            var badge = new RectangleF(badgeX, (Height - badgeH) / 2f, badgeW, badgeH);
            Draw.FillRound(g, T.Control, badge, S(4));
            Draw.StrokeRound(g, T.ControlStroke, badge, S(4));
            Draw.Text(g, _lang, T.Caption, Rectangle.Round(badge), T.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }
}
