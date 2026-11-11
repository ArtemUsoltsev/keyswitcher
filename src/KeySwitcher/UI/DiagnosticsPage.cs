using System.Drawing.Drawing2D;
using System.Globalization;
using KeySwitcher.Core;
using KeySwitcher.Settings;
using KeySwitcher.UI.Fluent;
using static KeySwitcher.Infrastructure.Loc;

namespace KeySwitcher.UI;

/// <summary>
/// Сторінка «Діагностика»: статистика скасувань за правилами (Ж18) і «Чому не спрацювало» — останні рішення
/// без тексту слів (Е11).
/// </summary>
internal static class DiagnosticsPage
{
    private static readonly CultureInfo UkCulture = new("uk-UA");
    private static readonly CultureInfo EnCulture = new("en-GB");

    /// <summary>Формат дат і чисел мовою інтерфейсу.</summary>
    private static CultureInfo Uk => IsEnglish ? EnCulture : UkCulture;

    public static (TableCard Rules, TableCard Recent) Build(PagePanel page, Stats stats,
        IReadOnlyList<DecisionEntry> recent, Action? resetStats, Action? saveReport = null)
    {
        page.Add(new SectionHeader(L("Чому не спрацювало")), 8);
        page.Add(new Paragraph(L("Останні {0} рішень щодо набраних слів: що сталося і чому. Самих слів тут немає — лише час, програма й причина. Список живе лише в пам'яті й зникає після виходу з програми.",
            DecisionLog.DefaultCapacity)), 0);
        var recentTable = page.Add(new TableCard(new[] { L("Час"), L("Програма"), L("Результат"), L("Причина") },
            new[] { 1.15f, 1.65f, 2.0f, 2.7f }, new[] { false, false, false, false },
            L("Поки що порожньо. Наберіть кілька слів у будь-якій програмі — тут з'явиться, що з ними сталося."))
        {
            Name = "RecentDecisions",
            FitColumns = true,
            AccessibleName = L("Останні рішення")
        }, 8);
        recentTable.SetRows(RecentRows(recent));

        page.Add(new SectionHeader(L("Виправлення за правилами")), 16);
        page.Add(new Paragraph(L("Скільки автовиправлень зроблено за кожним правилом і скільки з них ви скасували клавішею Pause чи Backspace. Велика частка скасувань показує, яке правило помиляється. Лише числа, рахуємо з {0}.",
            stats.RulesSince.ToString("d MMMM yyyy", Uk))), 0);
        var rulesTable = page.Add(new TableCard(new[] { L("Правило"), L("Виправлено"), L("Скасовано"), L("Частка скасувань") },
            new[] { 2.6f, 1.1f, 1.1f, 1.4f }, new[] { false, true, true, true }, string.Empty)
        {
            Name = "RuleStats",
            AccessibleName = L("Виправлення за правилами")
        }, 8);
        rulesTable.SetRows(RuleRows(stats));

        var reset = new FluentButton(L("Скинути"), glyph: Glyph.Delete) { Name = "ResetRuleStats", AccessibleName = L("Скинути статистику") };
        reset.Enabled = resetStats is not null;
        reset.Click += (_, _) =>
        {
            resetStats?.Invoke();
            rulesTable.SetRows(RuleRows(stats));
        };
        page.Add(new SettingRow(Glyph.Clear, L("Скинути статистику"),
            L("Обнулити лічильники за правилами. Загальне число виправлень на сторінці «Про програму» не зміниться"), reset), 4);

        page.Add(new SectionHeader(L("Звіт для підтримки")), 16);
        var report = new FluentButton(L("Зберегти у файл…"), glyph: Glyph.Upload) { Name = "SupportReport", AccessibleName = L("Зберегти звіт для підтримки") };
        report.Enabled = saveReport is not null;
        report.Click += (_, _) => saveReport?.Invoke();
        page.Add(new SettingRow(Glyph.Upload, L("Якщо щось працює не так"),
            L("Файл із версією програми й Windows, розкладками, налаштуваннями, лічильниками й кінцем журналу. Слів зі списків, сніпетів і набраного тексту в ньому немає. Програма нікуди його не надсилає — передайте файл адміністратору самі"), report), 4);
        return (rulesTable, recentTable);
    }

    public static IReadOnlyList<TableRow> RuleRows(Stats stats) =>
        Stats.RuleKeys.Select(key =>
        {
            var c = stats.Rule(key);
            string rate = c.UndoRate is double r ? (r * 100).ToString(r is > 0 and < 0.1 ? "0.0" : "0", Uk) + " %" : "—";
            return new TableRow(new[] { RuleName(key), c.Made.ToString("N0", Uk), c.Undone.ToString("N0", Uk), rate });
        }).ToList();

    public static IReadOnlyList<TableRow> RecentRows(IReadOnlyList<DecisionEntry> recent) =>
        recent.Select(e => new TableRow(
            new[] { e.Time.ToString("HH:mm:ss", Uk), e.Process, Outcome(e.Decision), Reason(e.Decision) },
            e.Decision.IsCorrection ? DotKind.Corrected : e.Decision.Reason == DecisionReason.Undone ? DotKind.Undone : DotKind.Skipped))
            .ToList();

    public static string RuleName(string key) => key switch
    {
        nameof(DecisionReason.Dictionary) => L("Словник"),
        nameof(DecisionReason.Trigrams) => L("Схоже на слово (триграми)"),
        nameof(DecisionReason.Known) => L("Мої слова і глосарій"),
        Stats.Preceding => L("Попередні короткі слова"),
        nameof(DecisionReason.Joint) => L("Рядок разом"),
        nameof(DecisionReason.Acronym) => L("Абревіатури"),
        nameof(DecisionReason.Abbreviation) => L("Скорочення"),
        nameof(DecisionReason.CapsLock) => L("Випадковий CapsLock"),
        _ => key
    };

    private static string LangName(Lang? lang) => lang switch
    {
        Lang.En => "EN",
        Lang.Uk => "UA",
        Lang.Ru => "RU",
        _ => "?"
    };

    public static string Outcome(EngineDecision d)
    {
        if (d.IsCorrection) return L("Виправлено {0} → {1}", LangName(d.Source), LangName(d.Target));
        if (d.Reason == DecisionReason.Undone) return L("Скасовано");
        return L("Не виправлено");
    }

    public static string Reason(EngineDecision d)
    {
        var text = Describe(d.Reason);
        if (d.Reason == DecisionReason.Undone)
        {
            text = L("{0}; було: {1}", d.ByBackspace ? "Backspace" : L("гаряча клавіша"), Describe(d.Undid));
            if (d.Preceding > 0) text += L(", слів: {0}", d.Preceding + 1);
            return text;
        }
        if (d.IsCorrection && d.Preceding > 0 && d.Reason != DecisionReason.Joint)
            text += L(", і попередні слова: {0}", d.Preceding);
        if (d.Reason == DecisionReason.Joint) text += L(" (слів: {0})", d.Preceding + 1);
        return text;
    }

    /// <summary>Причина простими словами.</summary>
    public static string Describe(DecisionReason reason) => reason switch
    {
        DecisionReason.Dictionary => L("за словником"),
        DecisionReason.Known => L("за моїми словами чи глосарієм"),
        DecisionReason.Trigrams => L("схоже на слово (триграми)"),
        DecisionReason.Acronym => L("за списком абревіатур"),
        DecisionReason.Abbreviation => L("за списком скорочень"),
        DecisionReason.Joint => L("кілька слів разом"),
        DecisionReason.CapsLock => L("випадковий CapsLock"),
        DecisionReason.Undone => L("скасовано"),
        DecisionReason.Paused => L("програму призупинено"),
        DecisionReason.Fullscreen => L("повний екран"),
        DecisionReason.ExcludedProgram => L("програма у виключеннях"),
        DecisionReason.PasswordField => L("поле пароля"),
        DecisionReason.Suppressed => L("автоматику тут вимкнено"),
        DecisionReason.ManualMode => L("ручний режим"),
        DecisionReason.NotReady => L("словники ще завантажуються"),
        DecisionReason.TooLong => L("задовге слово"),
        DecisionReason.SingleWordBeforeEnter => L("єдине слово перед Enter чи Tab не чіпається"),
        DecisionReason.EnterOff => L("перевірку перед Enter і Tab вимкнено"),
        DecisionReason.ShortWord => L("коротке слово"),
        DecisionReason.InDictionary => L("слово є в словнику"),
        DecisionReason.UnlistedAcronym => L("великі літери поза списком абревіатур"),
        DecisionReason.MixedCase => L("мішаний регістр"),
        DecisionReason.Digits => L("цифри в слові"),
        DecisionReason.Symbols => L("знаки, адреса чи шлях"),
        DecisionReason.ExcludedWord => L("слово у винятках"),
        DecisionReason.KnownWord => L("слово з моїх слів чи глосарію"),
        DecisionReason.SourceAbbreviation => L("скорочення мови набору"),
        DecisionReason.SameSpelling => L("в обох розкладках однакове"),
        DecisionReason.NativeForm => L("схоже на слово мови набору"),
        DecisionReason.Ambiguous => L("неясно, яка мова"),
        DecisionReason.NotAWord => L("не схоже на слово іншої мови"),
        _ => "—"
    };
}

internal enum DotKind { None, Corrected, Skipped, Undone }

internal sealed record TableRow(string[] Cells, DotKind Dot = DotKind.None);

/// <summary>Таблиця в картці: рядок заголовків, рядки з тонкими роздільниками, кружечок стану в першій колонці.</summary>
internal sealed class TableCard : Card
{
    private readonly string[] _headers;
    private readonly float[] _weights;
    private readonly bool[] _rightAligned;
    private readonly string _emptyText;
    private IReadOnlyList<TableRow> _rows = Array.Empty<TableRow>();

    public TableCard(string[] headers, float[] weights, bool[] rightAligned, string emptyText)
    {
        _headers = headers;
        _weights = weights;
        _rightAligned = rightAligned;
        _emptyText = emptyText;
        AccessibleRole = AccessibleRole.Table;
    }

    public IReadOnlyList<TableRow> Rows => _rows;

    public void SetRows(IReadOnlyList<TableRow> rows)
    {
        _rows = rows;
        AccessibleDescription = string.Join("; ", rows.Select(r => string.Join(", ", r.Cells)));
        Invalidate();
        Parent?.PerformLayout();
    }

    private int RowHeight => S(34);
    private int Pad => S(16);
    private bool HasDots => _rows.Any(r => r.Dot != DotKind.None);

    public override int MeasureHeight(int width)
    {
        if (_rows.Count == 0 && _emptyText.Length > 0)
            return S(24) + TextRenderer.MeasureText(_emptyText, T.Body, new Size(Math.Max(S(80), width - 2 * Pad), int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + S(24);
        var edges = ColumnEdges(width);
        return S(8) + RowHeight + _rows.Sum(r => HeightOf(r.Cells, edges, T.Body)) + S(8);
    }

    private const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;

    /// <summary>Остання колонка переноситься на кілька рядків, решта — обрізається з трикрапкою.</summary>
    private int LastTextHeight(string text, int[] edges, Font font)
    {
        int w = Math.Max(S(40), edges[^1] - edges[^2] - S(8));
        return TextRenderer.MeasureText(text, font, new Size(w, int.MaxValue), Wrap).Height;
    }

    private int HeightOf(string[] cells, int[] edges, Font font) =>
        cells.Length < _weights.Length ? RowHeight : Math.Max(RowHeight, LastTextHeight(cells[^1], edges, font) + S(16));

    /// <summary>Ширини колонок за вмістом, крім останньої (їй — решта); інакше — за вагами.</summary>
    public bool FitColumns { get; init; }

    private int[] ColumnEdges(int width)
    {
        float total = _weights.Sum();
        int usable = width - 2 * Pad;
        var edges = new int[_weights.Length + 1];
        edges[0] = Pad;
        if (FitColumns && _rows.Count > 0)
        {
            int dotSpace = HasDots ? S(18) : 0;
            int x = Pad;
            for (int i = 0; i < _weights.Length - 1; i++)
            {
                int w = TextRenderer.MeasureText(_headers[i], T.Caption).Width;
                foreach (var row in _rows)
                    if (i < row.Cells.Length) w = Math.Max(w, TextRenderer.MeasureText(row.Cells[i], T.Body).Width);
                x += w + S(16) + (i == 0 ? dotSpace : 0);
                edges[i + 1] = x;
            }
            edges[^1] = Pad + usable;
            if (edges[^1] - edges[^2] >= usable * 0.3) return edges;
        }
        float acc = 0;
        for (int i = 0; i < _weights.Length; i++)
        {
            acc += _weights[i];
            edges[i + 1] = Pad + (int)Math.Round(usable * acc / total);
        }
        return edges;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        if (_rows.Count == 0 && _emptyText.Length > 0)
        {
            Draw.Text(g, _emptyText, T.Body, new Rectangle(Pad, S(24), Width - 2 * Pad, Height - S(48)), T.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            return;
        }
        var edges = ColumnEdges(Width);
        int dotSpace = HasDots ? S(18) : 0;
        int y = S(8);
        DrawRow(g, _headers, y, RowHeight, edges, T.Caption, T.TextSecondary, DotKind.None, dotSpace);
        y += RowHeight;
        using var pen = new Pen(T.Divider);
        foreach (var row in _rows)
        {
            int h = HeightOf(row.Cells, edges, T.Body);
            g.DrawLine(pen, Pad, y, Width - Pad, y);
            DrawRow(g, row.Cells, y, h, edges, T.Body, T.Text, row.Dot, dotSpace);
            y += h;
        }
    }

    private void DrawRow(Graphics g, string[] cells, int y, int rowHeight, int[] edges, Font font, Color color, DotKind dot, int dotSpace)
    {
        for (int i = 0; i < cells.Length && i < _weights.Length; i++)
        {
            int left = edges[i] + (i == 0 ? dotSpace : 0);
            var bounds = new Rectangle(left, y, edges[i + 1] - left - S(8), rowHeight);
            if (i == _weights.Length - 1 && !_rightAligned[i])
            {
                int th = LastTextHeight(cells[i], edges, font);
                Draw.Text(g, cells[i], font, new Rectangle(left, y + (rowHeight - th) / 2, bounds.Width, th), color,
                    TextFormatFlags.Left | TextFormatFlags.Top | Wrap);
                continue;
            }
            if (i == 0 && dot != DotKind.None)
            {
                var c = dot switch
                {
                    DotKind.Corrected => T.Accent,
                    DotKind.Undone => T.Danger,
                    _ => T.TextDisabled
                };
                g.SmoothingMode = SmoothingMode.AntiAlias;
                int d = S(8);
                using var brush = new SolidBrush(c);
                g.FillEllipse(brush, edges[0], y + (rowHeight - d) / 2, d, d);
            }
            var flags = (_rightAligned[i] ? TextFormatFlags.Right : TextFormatFlags.Left)
                        | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            Draw.Text(g, cells[i], font, bounds, color, flags);
        }
    }
}
