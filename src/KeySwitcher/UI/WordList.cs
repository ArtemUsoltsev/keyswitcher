using System.Drawing.Drawing2D;
using KeySwitcher.UI.Fluent;
using static KeySwitcher.Infrastructure.Loc;

namespace KeySwitcher.UI;

/// <summary>
/// Список слів без інтерфейсу: порядок додавання, без повторів (без урахування регістру).
/// Перевірка повтору — через хеш-множину, тож вставка 10 000 слів не квадратична.
/// </summary>
internal sealed class WordListModel
{
    /// <summary>Роздільники списку при вставці: рядок, кома, крапка з комою, Tab.</summary>
    public static readonly char[] Separators = { '\r', '\n', ',', ';', '\t' };

    private readonly List<string> _items = new();
    private readonly HashSet<string> _set = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, string> _normalize;

    public WordListModel(IEnumerable<string> items, Func<string, string> normalize)
    {
        _normalize = normalize;
        foreach (var item in items) AddOne(item);
    }

    public IReadOnlyList<string> Items => _items;
    public int Count => _items.Count;
    public string this[int index] => _items[index];

    public static bool IsList(string text) => text.IndexOfAny(Separators) >= 0;

    public bool Contains(string item) => _set.Contains(item);

    /// <summary>Додає одне слово або цілий список; повертає, скільки слів справді додано.</summary>
    public int Add(string? raw)
    {
        int added = 0;
        foreach (var part in (raw ?? string.Empty).Split(Separators, StringSplitOptions.RemoveEmptyEntries))
            if (AddOne(_normalize(part))) added++;
        return added;
    }

    private bool AddOne(string item)
    {
        if (string.IsNullOrWhiteSpace(item) || !_set.Add(item)) return false;
        _items.Add(item);
        return true;
    }

    public bool RemoveAt(int index)
    {
        if (index < 0 || index >= _items.Count) return false;
        _set.Remove(_items[index]);
        _items.RemoveAt(index);
        return true;
    }

    /// <summary>Замінити весь вміст (зміни, зроблені хостом). false — нічого не змінилося.</summary>
    public bool SetItems(IEnumerable<string> items)
    {
        var list = items.ToList();
        if (list.SequenceEqual(_items, StringComparer.Ordinal)) return false;
        _items.Clear();
        _set.Clear();
        foreach (var item in list) AddOne(item);
        return true;
    }
}

/// <summary>
/// Один намальований елемент на весь список (U-01): рядки, кнопка видалення в рядку, власна смуга прокрутки,
/// клавіатура (стрілки, Home/End, PageUp/PageDown, Delete). Скільки б не було слів — одне вікно.
/// </summary>
internal sealed class WordListView : FluentControl
{
    /// <summary>Більше рядків не показується: далі список прокручується всередині картки.</summary>
    public const int MaxVisibleRows = 8;

    private readonly WordListModel _model;
    private int _offset;
    private int _selected = -1;
    private int _hoverRow = -1;
    private bool _hoverRemove;
    private int _pressedRemove = -1;
    private bool _hoverScroll;
    private bool _dragging;
    private int _dragStartY, _dragStartOffset;
    private bool _readOnly;

    /// <summary>Користувач просить видалити рядок (кнопкою, Delete чи диктором).</summary>
    public event Action<int>? RemoveRequested;

    public WordListView(WordListModel model)
    {
        _model = model;
        Focusable();
        AccessibleRole = AccessibleRole.List;
    }

    public bool ReadOnly
    {
        get => _readOnly;
        set { _readOnly = value; Invalidate(); }
    }

    public int RowHeight => S(40);
    public int VisibleRows => Math.Max(1, Math.Min(_model.Count, MaxVisibleRows));
    public int PreferredHeight => VisibleRows * RowHeight;
    private int ContentHeight => _model.Count * RowHeight;
    private int MaxOffset => Math.Max(0, ContentHeight - Height);
    private bool HasScroll => ContentHeight > Height && Height > 0;
    private int ScrollZone => HasScroll ? S(14) : 0;
    private int RowsRight => Width - ScrollZone;

    internal int SelectedIndex
    {
        get => _selected;
        set => SelectRow(value);
    }

    internal int Offset => _offset;

    /// <summary>Список змінився: поправити виділення й прокрутку; ensureVisible — показати цей рядок.</summary>
    public void ItemsChanged(int ensureVisible = -1)
    {
        if (_selected >= _model.Count) _selected = _model.Count - 1;
        _hoverRow = -1;
        _hoverRemove = false;
        _pressedRemove = -1;
        SetOffset(_offset);
        if (ensureVisible >= 0) EnsureVisible(ensureVisible);
        Invalidate();
        if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.Reorder, -1);
    }

    private bool SetOffset(int value)
    {
        value = Math.Clamp(value, 0, MaxOffset);
        if (value == _offset) return false;
        _offset = value;
        Invalidate();
        return true;
    }

    private void EnsureVisible(int index)
    {
        if (index < 0 || index >= _model.Count || Height <= 0) return;
        int top = index * RowHeight;
        if (top < _offset) SetOffset(top);
        else if (top + RowHeight > _offset + Height) SetOffset(top + RowHeight - Height);
    }

    private void SelectRow(int index)
    {
        if (_model.Count == 0) { _selected = -1; return; }
        index = Math.Clamp(index, 0, _model.Count - 1);
        EnsureVisible(index);
        if (index == _selected) return;
        _selected = index;
        Invalidate();
        if (IsHandleCreated)
        {
            AccessibilityNotifyClients(AccessibleEvents.Selection, index);
            if (Focused) AccessibilityNotifyClients(AccessibleEvents.Focus, index);
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        SetOffset(_offset);
    }

    // ---- Геометрія ----

    private int RowAt(int y)
    {
        if (y < 0 || y >= Height) return -1;
        int i = (y + _offset) / RowHeight;
        return i < _model.Count ? i : -1;
    }

    private Rectangle RowRect(int index) => new(0, index * RowHeight - _offset, RowsRight, RowHeight);

    private Rectangle RemoveRect(int index)
    {
        var row = RowRect(index);
        int size = S(32);
        return new Rectangle(row.Right - S(8) - size, row.Y + (row.Height - size) / 2, size, size);
    }

    private (int Y, int H) Thumb()
    {
        int h = Math.Max(S(24), (int)((long)Height * Height / Math.Max(1, ContentHeight)));
        int y = MaxOffset == 0 ? 0 : (int)((long)(Height - h) * _offset / MaxOffset);
        return (y, h);
    }

    // ---- Миша ----

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_dragging)
        {
            var (_, h) = Thumb();
            int track = Math.Max(1, Height - h);
            SetOffset(_dragStartOffset + (int)((long)(e.Y - _dragStartY) * MaxOffset / track));
        }
        else
        {
            bool scroll = HasScroll && e.X >= RowsRight;
            int row = scroll ? -1 : RowAt(e.Y);
            bool remove = row >= 0 && !_readOnly && RemoveRect(row).Contains(e.Location);
            if (row != _hoverRow || remove != _hoverRemove || scroll != _hoverScroll)
            {
                _hoverRow = row;
                _hoverRemove = remove;
                _hoverScroll = scroll;
                Cursor = remove ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hoverRow = -1;
        _hoverRemove = false;
        _hoverScroll = false;
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();
        if (HasScroll && e.X >= RowsRight)
        {
            var (ty, th) = Thumb();
            if (e.Y >= ty && e.Y < ty + th)
            {
                _dragging = true;
                _dragStartY = e.Y;
                _dragStartOffset = _offset;
                Capture = true;
            }
            else
            {
                SetOffset(_offset + (e.Y < ty ? -Height : Height));
            }
            return;
        }
        int row = RowAt(e.Y);
        if (row < 0) return;
        if (!_readOnly && RemoveRect(row).Contains(e.Location)) _pressedRemove = row;
        else SelectRow(row);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_dragging)
        {
            _dragging = false;
            Capture = false;
            Invalidate();
            return;
        }
        int pressed = _pressedRemove;
        _pressedRemove = -1;
        if (pressed >= 0 && RowAt(e.Y) == pressed && RemoveRect(pressed).Contains(e.Location))
            RemoveRequested?.Invoke(pressed);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        int lines = SystemInformation.MouseWheelScrollLines;
        if (lines <= 0) lines = 3;
        int delta = -e.Delta * lines * RowHeight / 120 / 2;
        // Список уже в кінці — колесо прокручує сторінку (Windows передає непрочитане колесо батьківському вікну).
        if (SetOffset(_offset + delta) && e is HandledMouseEventArgs handled) handled.Handled = true;
        base.OnMouseWheel(e);
    }

    // ---- Клавіатура ----

    protected override bool IsInputKey(Keys keyData) =>
        (keyData & ~Keys.Shift) is Keys.Up or Keys.Down or Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown or Keys.Delete
        || base.IsInputKey(keyData);

    protected override void OnGotFocus(EventArgs e)
    {
        if (_selected < 0 && _model.Count > 0) SelectRow(_offset / Math.Max(1, RowHeight));
        base.OnGotFocus(e);
        if (_selected >= 0 && IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.Focus, _selected);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        int page = Math.Max(1, Height / Math.Max(1, RowHeight) - 1);
        switch (e.KeyCode)
        {
            case Keys.Up: SelectRow(_selected - 1); e.Handled = true; break;
            case Keys.Down: SelectRow(_selected + 1); e.Handled = true; break;
            case Keys.Home: SelectRow(0); e.Handled = true; break;
            case Keys.End: SelectRow(_model.Count - 1); e.Handled = true; break;
            case Keys.PageUp: SelectRow(_selected - page); e.Handled = true; break;
            case Keys.PageDown: SelectRow(_selected + page); e.Handled = true; break;
            case Keys.Delete when !_readOnly && _selected >= 0:
                RemoveRequested?.Invoke(_selected);
                e.Handled = true;
                break;
        }
        base.OnKeyDown(e);
    }

    // ---- Малювання ----

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? T.Card);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (_model.Count == 0)
        {
            Draw.Text(g, L("Список порожній"), T.Body, new Rectangle(S(16), 0, Width - S(32), Height), T.TextSecondary);
            return;
        }

        int first = _offset / RowHeight;
        for (int i = first; i < _model.Count; i++)
        {
            var row = RowRect(i);
            if (row.Y >= Height) break;
            if (i == _hoverRow && !_hoverRemove) Draw.Hover(g, row, S(4));
            int textRight = _readOnly ? row.Right - S(16) : RemoveRect(i).Left - S(8);
            Draw.Text(g, _model[i], T.Body, new Rectangle(S(16), row.Y, Math.Max(0, textRight - S(16)), row.Height), T.Text);
            if (!_readOnly)
            {
                var r = RemoveRect(i);
                if (i == _hoverRow && _hoverRemove) Draw.Hover(g, r, S(4), pressed: _pressedRemove == i);
                Draw.Icon(g, Glyph.Delete, T.IconsSmall, r, i == _hoverRow ? T.Text : T.TextSecondary);
            }
            if (i == _selected && Focused)
                Draw.StrokeRound(g, T.Text, new RectangleF(row.X + 1, row.Y + 1, row.Width - 3, row.Height - 3), S(4), 2f);
        }

        if (HasScroll)
        {
            var (ty, th) = Thumb();
            int w = _hoverScroll || _dragging ? S(6) : S(3);
            var thumb = new RectangleF(Width - S(4) - w, ty + S(2), w, th - S(4));
            var color = T.IsHighContrast ? T.Text : Color.FromArgb(T.IsDark ? 0x8B : 0x72, T.Text);
            Draw.FillRound(g, color, thumb, w / 2f);
        }
    }

    // ---- Екранний диктор ----

    protected override AccessibleObject CreateAccessibilityInstance() => new ListAccessible(this);

    private sealed class ListAccessible : ControlAccessibleObject
    {
        private readonly WordListView _owner;

        public ListAccessible(WordListView owner) : base(owner)
        {
            _owner = owner;
        }

        public override AccessibleRole Role => AccessibleRole.List;

        public override string? Value
        {
            get => L("Слів: {0}", _owner._model.Count);
            set { }
        }

        public override int GetChildCount() => _owner._model.Count;

        public override AccessibleObject? GetChild(int index) =>
            index >= 0 && index < _owner._model.Count ? new ItemAccessible(_owner, this, index) : null;

        public override AccessibleObject? GetFocused() => _owner.Focused && _owner._selected >= 0 ? GetChild(_owner._selected) : null;

        public override AccessibleObject? GetSelected() => _owner._selected >= 0 ? GetChild(_owner._selected) : null;
    }

    private sealed class ItemAccessible : AccessibleObject
    {
        private readonly WordListView _owner;
        private readonly AccessibleObject _parent;
        private readonly int _index;

        public ItemAccessible(WordListView owner, AccessibleObject parent, int index)
        {
            _owner = owner;
            _parent = parent;
            _index = index;
        }

        public override string? Name
        {
            get => _index < _owner._model.Count ? _owner._model[_index] : null;
            set { }
        }

        public override AccessibleRole Role => AccessibleRole.ListItem;

        public override AccessibleObject? Parent => _parent;

        public override AccessibleStates State
        {
            get
            {
                var s = AccessibleStates.Selectable | AccessibleStates.Focusable;
                if (_index == _owner._selected) s |= AccessibleStates.Selected;
                if (_index == _owner._selected && _owner.Focused) s |= AccessibleStates.Focused;
                var row = _owner.RowRect(_index);
                if (row.Bottom <= 0 || row.Top >= _owner.Height) s |= AccessibleStates.Offscreen;
                return s;
            }
        }

        public override Rectangle Bounds
        {
            get
            {
                if (!_owner.IsHandleCreated) return Rectangle.Empty;
                var row = Rectangle.Intersect(_owner.RowRect(_index), _owner.ClientRectangle);
                return row.IsEmpty ? Rectangle.Empty : _owner.RectangleToScreen(row);
            }
        }

        public override string? DefaultAction => _owner._readOnly ? null : L("Видалити");

        public override void DoDefaultAction()
        {
            if (!_owner._readOnly && _index < _owner._model.Count) _owner.RemoveRequested?.Invoke(_index);
        }

        public override void Select(AccessibleSelection flags)
        {
            if ((flags & (AccessibleSelection.TakeSelection | AccessibleSelection.AddSelection)) != 0) _owner.SelectRow(_index);
            if ((flags & AccessibleSelection.TakeFocus) != 0) _owner.Focus();
        }
    }
}
