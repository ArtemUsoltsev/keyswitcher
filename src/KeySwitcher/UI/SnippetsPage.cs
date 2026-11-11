using System.Drawing.Drawing2D;
using KeySwitcher.Core;
using KeySwitcher.Settings;
using KeySwitcher.UI.Fluent;
using static KeySwitcher.Infrastructure.Loc;

namespace KeySwitcher.UI;

/// <summary>
/// Сторінка «Сніпети» вікна налаштувань: увімкнення, префікс, список (додати, змінити, видалити).
/// Зберігає snippets.json сама, окремо від settings.json, і повідомляє запущений хост.
/// </summary>
internal static class SnippetsPage
{
    /// <summary>Найдовший префікс (символів).</summary>
    public const int MaxPrefixLength = 3;

    /// <summary>Незбережений текст редактора: індекс зміненого сніпета (-1 — новий), скорочення й текст як набрано.</summary>
    internal sealed record Draft(int Index, string Abbreviation, string Text);

    /// <summary>Розкладки Windows для перевірки префікса (лише коли префікс змінюють).</summary>
    private static IReadOnlyCollection<ILayoutTable> WindowsTables()
    {
        try { return new Layouts.LayoutService().BuildTables().ToList(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return Array.Empty<ILayoutTable>();
        }
    }

    /// <summary>
    /// Помилка префікса або null. Префікс має потрапити в буфер слова: інакше ядро ніколи не побачить
    /// скорочення разом із ним (наприклад, «=» завершує слово, як пробіл).
    /// </summary>
    public static string? PrefixError(string text, IReadOnlyCollection<ILayoutTable> tables)
    {
        var p = text.Trim();
        if (p.Length == 0 || p.Any(char.IsWhiteSpace) || p.Length > MaxPrefixLength)
            return L("Префікс — від одного до трьох знаків без пробілів");
        if (!Snippets.IsPrefixTypable(p, tables))
            return L("Префікс «{0}» не спрацює: його знаки мають набиратися клавішами літер, цифр чи ; ' [ ] , . / - в одній розкладці. Наприклад, ;", p);
        return null;
    }

    /// <summary>Будує сторінку; повертає редактор (щоб вікно могло зберегти незбережений текст).</summary>
    public static Editor Build(PagePanel page, SnippetStore? store = null, Draft? draft = null,
        Func<IReadOnlyCollection<ILayoutTable>>? tables = null)
    {
        store ??= new SnippetStore();
        tables ??= WindowsTables;
        var settings = store.Load();

        void Save()
        {
            try
            {
                store.SaveAndNotify(settings);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Infrastructure.Log.Error("не вдалося зберегти snippets.json", ex);
            }
        }

        page.Add(new Paragraph(L("Наберіть скорочення з префіксом, наприклад «;адр», і натисніть пробіл, Tab чи Enter — воно заміниться повним текстом. Розкладка неважлива: «;flh» теж спрацює. Backspace чи Pause одразу після цього повертає скорочення. У полях пароля, у виключених програмах і на паузі сніпети не діють.")), 0);

        var enabled = new ToggleSwitch { Name = "SnippetsEnabled", Checked = settings.Enabled };
        enabled.CheckedChanged += (_, _) => { settings.Enabled = enabled.Checked; Save(); };
        page.Add(new SettingRow(Glyph.Text, L("Сніпети"), L("Розгортати скорочення в повний текст"), enabled), 12);

        var prefix = new TextField(L("Префікс")) { Name = "SnippetsPrefix" };
        prefix.Width = prefix.LogicalToDeviceUnits(80);
        prefix.Box.MaxLength = MaxPrefixLength;
        prefix.Box.Text = settings.Prefix;
        var list = new SnippetList(settings) { Name = "SnippetsList" };
        var prefixRow = page.Add(new SettingRow(Glyph.Characters, L("Префікс"),
            L("Символи перед скороченням, щоб звичайні слова не розгорталися. Найкраще — знак, з якого слова не починаються"), prefix));
        IReadOnlyCollection<ILayoutTable>? layoutTables = null;
        prefix.Box.TextChanged += (_, _) =>
        {
            var error = PrefixError(prefix.Box.Text, layoutTables ??= tables());
            prefixRow.Error = error ?? string.Empty;
            if (error is not null) return;
            settings.Prefix = prefix.Box.Text.Trim();
            list.Invalidate(true);
            Save();
        };

        page.Add(new SectionHeader(L("Мої сніпети")), 16);
        page.Add(list, 8);

        var editor = new Editor { Name = "SnippetEditor" };
        page.Add(editor, 8);
        if (draft is not null) editor.Restore(draft, settings);

        list.EditRequested += i => editor.BeginEdit(i, settings.Items[i]);
        list.Removed += i =>
        {
            settings.Items.RemoveAt(i);
            editor.Cancel();
            list.Rebuild();
            Save();
        };
        editor.Submitted += (index, entry) =>
        {
            int same = settings.Items.FindIndex(x => string.Equals(x.Abbreviation, entry.Abbreviation, StringComparison.OrdinalIgnoreCase));
            if (same >= 0 && same != index) return L("Сніпет з таким скороченням уже є");
            if (index >= 0 && index < settings.Items.Count) settings.Items[index] = entry;
            else settings.Items.Add(entry);
            list.Rebuild();
            Save();
            return null;
        };
        return editor;
    }

    /// <summary>Перший рядок тексту, скорочений для списку.</summary>
    public static string Preview(string text)
    {
        var lines = Snippets.NormalizeText(text).Split('\n');
        var first = lines[0].Trim();
        if (first.Length > 80) first = first[..80] + "…";
        return lines.Length > 1 ? L("{0} (+{1} ряд.)", first, lines.Length - 1) : first;
    }

    /// <summary>Список сніпетів: скорочення з префіксом, перший рядок тексту, «змінити» й «видалити».</summary>
    private sealed class SnippetList : Card
    {
        private readonly SnippetSettings _settings;
        public event Action<int>? EditRequested;
        public event Action<int>? Removed;

        public SnippetList(SnippetSettings settings)
        {
            _settings = settings;
            AccessibleRole = AccessibleRole.List;
            AccessibleName = L("Мої сніпети");
            Rebuild();
        }

        private int RowH => S(52);

        public void Rebuild()
        {
            foreach (var row in Controls.OfType<SnippetRow>().ToList()) { Controls.Remove(row); row.Dispose(); }
            for (int i = 0; i < _settings.Items.Count; i++)
            {
                int index = i;
                var row = new SnippetRow(_settings, index);
                row.EditRequested += () => EditRequested?.Invoke(index);
                row.Removed += () => Removed?.Invoke(index);
                Controls.Add(row);
            }
            Parent?.PerformLayout();
            PerformLayout();
            Invalidate();
        }

        public override int MeasureHeight(int width) => S(8) + Math.Max(1, _settings.Items.Count) * RowH + S(8);

        protected override void OnLayout(LayoutEventArgs levent)
        {
            int y = S(8);
            foreach (var row in Controls.OfType<SnippetRow>())
            {
                row.SetBounds(S(8), y, Width - S(16), RowH);
                y += RowH;
            }
            base.OnLayout(levent);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (_settings.Items.Count == 0)
                Draw.Text(e.Graphics, L("Список порожній. Додайте перший сніпет нижче."), T.Body,
                    new Rectangle(S(24), S(8), Width - S(48), RowH), T.TextSecondary);
        }
    }

    private sealed class SnippetRow : FluentControl
    {
        private readonly SnippetSettings _settings;
        private readonly int _index;
        private readonly FluentButton _edit;
        private readonly FluentButton _remove;
        public event Action? EditRequested;
        public event Action? Removed;

        public SnippetRow(SnippetSettings settings, int index)
        {
            _settings = settings;
            _index = index;
            var item = settings.Items[index];
            AccessibleRole = AccessibleRole.ListItem;
            AccessibleName = item.Abbreviation;
            AccessibleDescription = Preview(item.Text);
            _edit = new FluentButton(string.Empty, glyph: Glyph.Edit) { AccessibleName = L("Змінити {0}", item.Abbreviation) };
            _remove = new FluentButton(string.Empty, glyph: Glyph.Delete) { AccessibleName = L("Видалити {0}", item.Abbreviation) };
            _edit.Click += (_, _) => EditRequested?.Invoke();
            _remove.Click += (_, _) => Removed?.Invoke();
            DoubleClick += (_, _) => EditRequested?.Invoke();
            Controls.Add(_edit);
            Controls.Add(_remove);
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            _remove.Location = new Point(Width - _remove.Width - S(8), (Height - _remove.Height) / 2);
            _edit.Location = new Point(_remove.Left - _edit.Width - S(4), _remove.Top);
            base.OnLayout(levent);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (Hover) Draw.Hover(g, new RectangleF(0, 0, Width, Height), S(4));
            if (_index >= _settings.Items.Count) return;
            var item = _settings.Items[_index];
            int keyW = S(150);
            var key = _settings.Prefix + item.Abbreviation;
            Draw.Text(g, key, T.BodyStrong, new Rectangle(S(16), 0, keyW - S(8), Height), T.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            Draw.Text(g, Preview(item.Text), T.Body, new Rectangle(S(16) + keyW, 0, Width - keyW - S(16) - S(96), Height), T.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>Картка додавання чи зміни сніпета: скорочення, багаторядковий текст, кнопки.</summary>
    internal sealed class Editor : Card
    {
        private readonly TextField _abbr = new(L("Скорочення без префікса, наприклад адр")) { Name = "SnippetAbbreviation" };
        private readonly MultilineField _text = new(L("Повний текст. Може бути на кількох рядках")) { Name = "SnippetText" };
        private readonly FluentButton _submit = new(L("Додати"), accent: true, glyph: Glyph.Add) { Name = "SnippetSubmit" };
        private readonly FluentButton _cancel = new(L("Скасувати")) { Name = "SnippetCancel", Visible = false };
        private string _error = string.Empty;
        private int _index = -1;
        private SnippetEntry? _original;

        /// <summary>Індекс зміненого сніпета (-1 — новий) і запис; повертає текст помилки або null.</summary>
        public event Func<int, SnippetEntry, string?>? Submitted;

        /// <summary>Набране, але не додане (не збережене); null — нічого не втрачається.</summary>
        public Draft? CurrentDraft
        {
            get
            {
                var abbr = _abbr.Box.Text;
                var text = _text.Box.Text;
                if (_index < 0)
                    return abbr.Trim().Length == 0 && text.Trim().Length == 0 ? null : new Draft(-1, abbr, text);
                if (_original is { } o && Snippets.NormalizeAbbreviation(abbr) == o.Abbreviation
                                       && Snippets.NormalizeText(text) == Snippets.NormalizeText(o.Text))
                    return null;
                return new Draft(_index, abbr, text);
            }
        }

        /// <summary>Повернути незбережений текст (після зміни теми чи повернення на сторінку).</summary>
        public void Restore(Draft draft, SnippetSettings settings)
        {
            if (draft.Index >= 0 && draft.Index < settings.Items.Count) BeginEdit(draft.Index, settings.Items[draft.Index]);
            _abbr.Box.Text = draft.Abbreviation;
            _text.Box.Text = draft.Text;
        }

        public Editor()
        {
            _abbr.BackColor = T.Card;
            _abbr.Box.MaxLength = Snippets.MaxAbbreviationLength;
            _abbr.Box.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Enter) { _text.Box.Focus(); e.SuppressKeyPress = true; }
            };
            _submit.Click += (_, _) => Submit();
            _cancel.Click += (_, _) => Cancel();
            Controls.Add(_abbr);
            Controls.Add(_text);
            Controls.Add(_submit);
            Controls.Add(_cancel);
        }

        public void BeginEdit(int index, SnippetEntry entry)
        {
            _index = index;
            _original = entry;
            _abbr.Box.Text = entry.Abbreviation;
            _text.Box.Text = Snippets.ToWindowsText(entry.Text);
            _submit.Text = L("Зберегти");
            _submit.IconGlyph = Glyph.Check;
            _cancel.Visible = true;
            SetError(string.Empty);
            Invalidate();
            PerformLayout();
            _text.Box.Focus();
        }

        public void Cancel()
        {
            _index = -1;
            _original = null;
            _abbr.Box.Clear();
            _text.Box.Clear();
            _submit.Text = L("Додати");
            _submit.IconGlyph = Glyph.Add;
            _cancel.Visible = false;
            SetError(string.Empty);
            PerformLayout();
        }

        private void Submit()
        {
            var abbr = Snippets.NormalizeAbbreviation(_abbr.Box.Text);
            var text = Snippets.NormalizeText(_text.Box.Text);
            if (abbr.Length == 0) { SetError(L("Вкажіть скорочення")); _abbr.Box.Focus(); return; }
            if (text.Trim().Length == 0) { SetError(L("Вкажіть текст")); _text.Box.Focus(); return; }
            var error = Submitted?.Invoke(_index, new SnippetEntry { Abbreviation = abbr, Text = text });
            if (error is not null) { SetError(error); return; }
            Cancel();
            _abbr.Box.Focus();
        }

        private void SetError(string error)
        {
            _error = error;
            Parent?.PerformLayout();
            Invalidate();
        }

        private int ErrorH => _error.Length == 0 ? 0 : S(24);

        private int CaptionH => S(22);

        public override int MeasureHeight(int width) =>
            S(12) + CaptionH + S(32) + S(10) + CaptionH + S(120) + S(12) + ErrorH + S(32) + S(16);

        protected override void OnLayout(LayoutEventArgs levent)
        {
            int x = S(16), w = Width - S(32), y = S(12) + CaptionH;
            _abbr.SetBounds(x, y, Math.Min(w, S(320)), S(32));
            y += S(32) + S(10) + CaptionH;
            _text.SetBounds(x, y, w, S(120));
            y += S(120) + S(12) + ErrorH;
            _submit.Location = new Point(x, y);
            _cancel.Location = new Point(_submit.Right + S(8), y);
            base.OnLayout(levent);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var title = _index >= 0 ? L("Скорочення (зміна сніпета)") : L("Скорочення");
            Draw.Text(e.Graphics, title, T.Caption, new Rectangle(S(16), _abbr.Top - CaptionH, Width - S(32), CaptionH), T.TextSecondary);
            Draw.Text(e.Graphics, L("Текст"), T.Caption, new Rectangle(S(16), _text.Top - CaptionH, Width - S(32), CaptionH), T.TextSecondary);
            if (_error.Length > 0)
                Draw.Text(e.Graphics, _error, T.Body, new Rectangle(S(16), _text.Bottom + S(4), Width - S(32), S(24)), T.Danger);
        }
    }

    /// <summary>Багаторядкове поле в стилі <see cref="TextField"/>.</summary>
    private sealed class MultilineField : Panel
    {
        public TextBox Box { get; } = new()
        {
            BorderStyle = BorderStyle.None,
            Multiline = true,
            AcceptsReturn = true,
            WordWrap = true,
            ScrollBars = ScrollBars.None // колесо й курсор прокручують і так; системна смуга не має темної теми
        };

        public MultilineField(string placeholder)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            var t = Theme.Current;
            Box.Font = t.Body;
            Box.PlaceholderText = placeholder;
            Box.AccessibleName = placeholder;
            Box.BackColor = t.Control;
            Box.ForeColor = t.Text;
            Box.GotFocus += (_, _) => Invalidate();
            Box.LostFocus += (_, _) => Invalidate();
            BackColor = t.Control;
            Controls.Add(Box);
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            int pad = LogicalToDeviceUnits(10), top = LogicalToDeviceUnits(6);
            Box.SetBounds(pad, top, Width - pad - LogicalToDeviceUnits(4), Height - top * 2);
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
}
