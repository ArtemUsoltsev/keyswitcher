using KeySwitcher.UI.Fluent;
using static KeySwitcher.Infrastructure.Loc;

namespace KeySwitcher.UI;

/// <summary>
/// Картка списку слів (Мої слова, Не виправляти, Програми): намальований список з прокруткою
/// (<see cref="WordListView"/>), поле додавання, «Додати» і необов'язкова друга кнопка.
/// Додавання й видалення не перестворюють елементів — змінюється лише модель і перемальовується список.
/// </summary>
internal sealed class ListCard : Card
{
    private readonly WordListModel _model;
    private readonly WordListView _view;
    private readonly TextField _input;
    private readonly FluentButton _add;
    private readonly FluentButton? _extra;
    private readonly Func<string?>? _extraAction;
    private bool _readOnly;

    public event Action? Changed;

    public ListCard(string placeholder, IEnumerable<string> items, Func<string, string> normalize,
        (string Text, Func<string?> Action)? extra = null, string extraGlyph = Glyph.App)
    {
        _model = new WordListModel(items, normalize);
        _view = new WordListView(_model) { AccessibleName = placeholder };
        _view.RemoveRequested += Remove;
        _input = new TextField(placeholder);
        _input.BackColor = T.Card;
        _add = new FluentButton(L("Додати"), accent: true, glyph: Glyph.Add);
        _add.Click += (_, _) => AddItem(_input.Box.Text);
        _input.Box.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { AddItem(_input.Box.Text); e.SuppressKeyPress = true; }
            // Однорядкове поле обрізає вставлений список на першому рядку: список додається одразу весь.
            else if (e.KeyData is (Keys.Control | Keys.V) or (Keys.Shift | Keys.Insert)
                     && ClipboardText() is string list && WordListModel.IsList(list))
            {
                AddItem(list);
                e.SuppressKeyPress = true;
            }
        };
        Controls.Add(_view);
        Controls.Add(_input);
        Controls.Add(_add);
        if (extra is { } x)
        {
            _extraAction = x.Action;
            _extra = new FluentButton(x.Text, glyph: extraGlyph);
            _extra.Click += (_, _) => { var picked = _extraAction(); if (picked is not null) AddItem(picked); };
            Controls.Add(_extra);
        }
    }

    public IReadOnlyList<string> Items => _model.Items;

    internal WordListView View => _view;

    internal string InputText
    {
        get => _input.Box.Text;
        set => _input.Box.Text = value;
    }

    /// <summary>Список задано адміністратором: лише перегляд.</summary>
    public bool ReadOnly
    {
        get => _readOnly;
        set
        {
            _readOnly = value;
            _view.ReadOnly = value;
            _input.Visible = _add.Visible = !value;
            if (_extra is not null) _extra.Visible = !value;
            Parent?.PerformLayout();
            PerformLayout();
            Invalidate();
        }
    }

    /// <summary>Текст із буфера обміну для «Вставити список»: слова через рядок, кому, крапку з комою чи Tab.</summary>
    public static string? ClipboardText()
    {
        try { return Clipboard.ContainsText() ? Clipboard.GetText() : null; }
        catch (System.Runtime.InteropServices.ExternalException) { return null; }
    }

    /// <summary>Вміст змінив хост (вивчене слово, виняток після скасування): без події Changed і без втрати набраного.</summary>
    public void SetItems(IEnumerable<string> items)
    {
        int before = _model.Count;
        if (!_model.SetItems(items)) return;
        _view.ItemsChanged();
        HeightMaybeChanged(before);
    }

    /// <summary>Додає одне слово або цілий список (через рядок, кому, крапку з комою чи Tab).</summary>
    internal void AddItem(string raw)
    {
        int before = _model.Count;
        if (_model.Add(raw) > 0)
        {
            _view.ItemsChanged(ensureVisible: _model.Count - 1);
            HeightMaybeChanged(before);
            Changed?.Invoke();
        }
        _input.Box.Clear();
        if (_input.Visible && _input.CanFocus) _input.Box.Focus();
    }

    internal void RemoveAt(int index) => Remove(index);

    private void Remove(int index)
    {
        if (_readOnly) return;
        int before = _model.Count;
        if (!_model.RemoveAt(index)) return;
        _view.ItemsChanged();
        HeightMaybeChanged(before);
        Changed?.Invoke();
    }

    /// <summary>Висота картки залежить лише від кількості видимих рядків (до <see cref="WordListView.MaxVisibleRows"/>).</summary>
    private void HeightMaybeChanged(int before)
    {
        static int Rows(int n) => Math.Max(1, Math.Min(n, WordListView.MaxVisibleRows));
        if (Rows(before) == Rows(_model.Count)) return;
        Parent?.PerformLayout();
        PerformLayout();
        Invalidate();
    }

    private int ButtonsWidth => _add.Width + (_extra is null ? 0 : _extra.Width + S(8));

    /// <summary>Вузька картка: кнопки переходять під поле, а не вилазять за край.</summary>
    private bool Wrapped(int width) => width - S(32) - ButtonsWidth - S(8) < S(160);

    private int BottomH(int width) => _readOnly ? S(36) : Wrapped(width) ? S(32) + S(8) + S(32) + S(16) : S(32) + S(16);

    public override int MeasureHeight(int width) => S(12) + _view.PreferredHeight + S(12) + BottomH(width);

    protected override void OnLayout(LayoutEventArgs levent)
    {
        _view.SetBounds(S(8), S(12), Math.Max(0, Width - S(16)), _view.PreferredHeight);
        int y = _view.Bottom + S(12);
        int x = S(16);
        if (Wrapped(Width))
        {
            _input.SetBounds(x, y, Math.Max(S(80), Width - x - S(16)), S(32));
            y += S(32) + S(8);
            _add.Location = new Point(x, y);
        }
        else
        {
            _input.SetBounds(x, y, Width - x - S(16) - ButtonsWidth - S(8), S(32));
            _add.Location = new Point(_input.Right + S(8), y);
        }
        if (_extra is not null) _extra.Location = new Point(_add.Right + S(8), _add.Top);
        base.OnLayout(levent);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        int sepY = _view.Bottom + S(6);
        using var pen = new Pen(T.CardBorder);
        e.Graphics.DrawLine(pen, 0, sepY, Width, sepY);
        if (_readOnly)
            Draw.Text(e.Graphics, SettingsForm.LockedCaption, T.Caption, new Rectangle(S(24), sepY + S(6), Width - S(48), S(24)), T.TextSecondary);
    }
}
