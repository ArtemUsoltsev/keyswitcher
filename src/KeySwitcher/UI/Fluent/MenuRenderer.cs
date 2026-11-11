using System.Drawing.Drawing2D;

namespace KeySwitcher.UI.Fluent;

/// <summary>
/// Контекстне меню трею у стилі Windows 11: тема системи, заокруглена підсвітка пункту,
/// позначка вибраного режиму — гліф Segoe Fluent Icons, заокруглені кути вікна меню (DWM).
/// </summary>
internal sealed class MenuRenderer : ToolStripProfessionalRenderer
{
    public MenuRenderer() : base(new FluentColors()) => RoundedEdges = false;

    private static Theme T => Theme.Current;

    /// <summary>Застосувати до меню (і повторно — після зміни теми Windows).</summary>
    public static void Apply(ContextMenuStrip menu)
    {
        Theme.Refresh();
        ApplyCurrent(menu);
    }

    /// <summary>Застосувати поточну тему, не перечитуючи системну.</summary>
    internal static void ApplyCurrent(ContextMenuStrip menu)
    {
        menu.Renderer = new MenuRenderer();
        menu.BackColor = MenuBack;
        var fore = T.IsHighContrast ? SystemColors.MenuText : T.Text;
        menu.ForeColor = fore;
        menu.Font = T.Body;
        menu.ShowImageMargin = true;
        menu.Padding = new Padding(4, 6, 4, 6);
        foreach (ToolStripItem item in menu.Items)
        {
            item.ForeColor = fore;
            if (item is ToolStripMenuItem mi)
            {
                mi.Padding = new Padding(4, 6, 4, 6);
                // Підменю — окреме вікно: та сама тема, інакше воно лишається світлим.
                if (mi.HasDropDownItems && mi.DropDown is ToolStripDropDownMenu sub)
                {
                    sub.Renderer = menu.Renderer;
                    sub.BackColor = MenuBack;
                    sub.ForeColor = fore;
                    foreach (ToolStripItem child in sub.Items) child.ForeColor = fore;
                    sub.HandleCreated -= OnHandleCreated;
                    sub.HandleCreated += OnHandleCreated;
                    if (sub.IsHandleCreated) Theme.ApplyWindowChrome(sub.Handle, T.IsDark, smallCorners: true);
                }
            }
        }
        menu.HandleCreated -= OnHandleCreated;
        menu.HandleCreated += OnHandleCreated;
        if (menu.IsHandleCreated) Theme.ApplyWindowChrome(menu.Handle, T.IsDark, smallCorners: true);
    }

    private static void OnHandleCreated(object? sender, EventArgs e)
    {
        if (sender is Control c) Theme.ApplyWindowChrome(c.Handle, T.IsDark, smallCorners: true);
    }

    private static Color MenuBack => T.IsHighContrast ? SystemColors.Menu : T.IsDark ? Theme.Hex("#2C2C2C") : Theme.Hex("#F9F9F9");

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) =>
        e.Graphics.Clear(MenuBack);

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        // Рамку малює DWM разом із заокругленими кутами.
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
    {
        // Без окремої смуги для значків — як у Windows 11.
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(2, 1, e.Item.Width - 4, e.Item.Height - 2);
        var hover = T.IsHighContrast ? SystemColors.Highlight : Theme.Blend(MenuBack, Color.FromArgb(T.IsDark ? 0x15 : 0x0C, T.IsDark ? Color.White : Color.Black));
        Draw.FillRound(g, hover, r, 4);
    }

    /// <summary>Колір тексту пункту: у контрастній темі — системні кольори меню й виділення.</summary>
    private static Color ItemFore(ToolStripItem item)
    {
        if (T.IsHighContrast)
            return !item.Enabled ? SystemColors.GrayText : item.Selected ? SystemColors.HighlightText : SystemColors.MenuText;
        return !item.Enabled ? T.TextDisabled : T.Text;
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = ItemFore(e.Item);
        base.OnRenderItemText(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var g = e.Graphics;
        var r = e.ImageRectangle;
        var box = new Rectangle(r.X + 4, 0, r.Width + 4, e.Item.Height);
        // У контрастній темі акцент (колір виділення) зливався б із підсвіченим пунктом.
        var color = T.IsHighContrast ? ItemFore(e.Item) : T.Accent;
        TextRenderer.DrawText(g, Glyph.Check, T.IconsSmall, box, color,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    /// <summary>Стрілка підменю: типова чорна не видна в темній темі.</summary>
    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        if (e.Item is not null) e.ArrowColor = ItemFore(e.Item);
        base.OnRenderArrow(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int y = e.Item.Height / 2;
        using var pen = new Pen(T.IsHighContrast ? SystemColors.MenuText : T.IsDark ? Theme.Hex("#3D3D3D") : Theme.Hex("#E0E0E0"));
        e.Graphics.DrawLine(pen, 4, y, e.Item.Width - 4, y);
    }

    private sealed class FluentColors : ProfessionalColorTable
    {
        public FluentColors() => UseSystemColors = false;
        public override Color ToolStripDropDownBackground => MenuBack;
        public override Color MenuBorder => MenuBack;
        public override Color MenuItemBorder => Color.Transparent;
        public override Color ImageMarginGradientBegin => MenuBack;
        public override Color ImageMarginGradientMiddle => MenuBack;
        public override Color ImageMarginGradientEnd => MenuBack;
    }
}
