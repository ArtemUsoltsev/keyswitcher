using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace KeySwitcher.UI;

/// <summary>
/// Логотип KeySwitcher, намальований кодом (вектор, чіткий у будь-якому розмірі):
/// синя плитка, на ній Кейсі — клавіша, половина жовта, половина блакитна, з усмішкою,
/// і дві жовті стрілки обміну. Менше 40 px — спрощений варіант без стрілок і рум'янцю.
/// Координати задано в сітці 256×256.
/// </summary>
internal static class AppLogo
{
    private static readonly Color TileTop = ColorTranslator.FromHtml("#4A86D0");
    private static readonly Color TileBottom = ColorTranslator.FromHtml("#2B5C9E");
    private static readonly Color CapYellow = ColorTranslator.FromHtml("#F8DE85");
    private static readonly Color CapYellowSide = ColorTranslator.FromHtml("#DDBB55");
    private static readonly Color CapBlue = ColorTranslator.FromHtml("#A9DCEB");
    private static readonly Color CapBlueSide = ColorTranslator.FromHtml("#77B6CB");
    private static readonly Color Ink = ColorTranslator.FromHtml("#3A2A20");
    private static readonly Color Mouth = ColorTranslator.FromHtml("#8A3434");
    private static readonly Color Tongue = ColorTranslator.FromHtml("#F08C8C");
    private static readonly Color Cheek = Color.FromArgb(150, 0xF2, 0x8F, 0x8F);
    private static readonly Color Arrow = ColorTranslator.FromHtml("#FFC83D");

    /// <summary>Розміри в .ico і для вікон.</summary>
    public static readonly int[] IconSizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };

    public static void Draw(Graphics g, RectangleF bounds)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        float scale = Math.Min(bounds.Width, bounds.Height) / 256f;
        g.TranslateTransform(bounds.X + (bounds.Width - 256 * scale) / 2, bounds.Y + (bounds.Height - 256 * scale) / 2);
        g.ScaleTransform(scale, scale);
        bool simple = 256 * scale < 39.5f;
        DrawTile(g);
        if (simple)
        {
            DrawKeycap(g, new RectangleF(44, 40, 168, 168), detailed: false);
        }
        else
        {
            DrawKeycap(g, new RectangleF(70, 66, 116, 116), detailed: 256 * scale >= 48);
            DrawArrows(g);
        }
        g.Restore(state);
    }

    private static void DrawTile(Graphics g)
    {
        var tile = new RectangleF(8, 8, 240, 240);
        using var path = Round(tile, 56);
        using var brush = new LinearGradientBrush(tile, TileTop, TileBottom, LinearGradientMode.Vertical);
        g.FillPath(brush, path);
    }

    private static void DrawKeycap(Graphics g, RectangleF r, bool detailed)
    {
        float radius = r.Width * 0.24f;
        float depth = r.Height * 0.09f;
        float mid = r.X + r.Width / 2;

        // Бічна грань клавіші (глибина) — темніші половини.
        var side = new RectangleF(r.X, r.Y + depth, r.Width, r.Height);
        using (var sidePath = Round(side, radius))
        {
            FillHalves(g, sidePath, side, mid, CapYellowSide, CapBlueSide);
        }
        // Верхня грань.
        using (var top = Round(r, radius))
        {
            FillHalves(g, top, r, mid, CapYellow, CapBlue);
        }

        // Обличчя.
        float cx = mid, s = r.Width / 116f;
        float eyeY = r.Y + 48 * s, eyeDx = 20 * s, eyeR = (detailed ? 8.5f : 11f) * s;
        using (var ink = new SolidBrush(Ink))
        {
            g.FillEllipse(ink, cx - eyeDx - eyeR, eyeY - eyeR, eyeR * 2, eyeR * 2);
            g.FillEllipse(ink, cx + eyeDx - eyeR, eyeY - eyeR, eyeR * 2, eyeR * 2);
        }
        if (detailed)
        {
            using var shine = new SolidBrush(Color.White);
            float hr = 3f * s;
            g.FillEllipse(shine, cx - eyeDx + 2 * s - hr, eyeY - 3 * s - hr, hr * 2, hr * 2);
            g.FillEllipse(shine, cx + eyeDx + 2 * s - hr, eyeY - 3 * s - hr, hr * 2, hr * 2);
            using var cheek = new SolidBrush(Cheek);
            float cr = 9 * s;
            g.FillEllipse(cheek, cx - 38 * s - cr, r.Y + 66 * s - cr * 0.7f, cr * 2, cr * 1.4f);
            g.FillEllipse(cheek, cx + 38 * s - cr, r.Y + 66 * s - cr * 0.7f, cr * 2, cr * 1.4f);

            // Відкрита усмішка з язиком.
            var mouth = new RectangleF(cx - 17 * s, r.Y + 52 * s, 34 * s, 30 * s);
            using var mouthBrush = new SolidBrush(Mouth);
            g.FillPie(mouthBrush, mouth.X, mouth.Y, mouth.Width, mouth.Height, 0, 180);
            using var tongue = new SolidBrush(Tongue);
            using var clip = g.Clip;
            using (var pie = new GraphicsPath())
            {
                pie.AddPie(mouth.X, mouth.Y, mouth.Width, mouth.Height, 0, 180);
                g.SetClip(pie, CombineMode.Intersect);
                g.FillEllipse(tongue, cx - 10 * s, r.Y + 70 * s, 20 * s, 14 * s);
            }
            g.Clip = clip;
        }
        else
        {
            using var pen = new Pen(Ink, 9 * s) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawArc(pen, cx - 24 * s, r.Y + 46 * s, 48 * s, 36 * s, 20, 140);
        }
    }

    private static void FillHalves(Graphics g, GraphicsPath shape, RectangleF r, float mid, Color left, Color right)
    {
        using var clip = g.Clip;
        g.SetClip(shape, CombineMode.Intersect);
        using (var l = new SolidBrush(left)) g.FillRectangle(l, r.X - 1, r.Y - 1, mid - r.X + 1, r.Height + 2);
        using (var rb = new SolidBrush(right)) g.FillRectangle(rb, mid, r.Y - 1, r.Right - mid + 1, r.Height + 2);
        g.Clip = clip;
    }

    /// <summary>Дві дуги-стрілки навколо клавіші: справа вгорі за годинниковою, зліва внизу назустріч.</summary>
    private static void DrawArrows(Graphics g)
    {
        var c = new PointF(128, 132);
        const float radius = 92, width = 17;
        using var pen = new Pen(Arrow, width) { StartCap = LineCap.Round, EndCap = LineCap.Flat };
        using var head = new SolidBrush(Arrow);
        foreach (float start in new[] { -95f, 85f })
        {
            const float sweep = 70f;
            g.DrawArc(pen, c.X - radius, c.Y - radius, radius * 2, radius * 2, start, sweep);
            // Наконечник наприкінці дуги, напрямок — дотична.
            double end = (start + sweep) * Math.PI / 180;
            var tip = new PointF(c.X + radius * (float)Math.Cos(end), c.Y + radius * (float)Math.Sin(end));
            var tangent = new PointF(-(float)Math.Sin(end), (float)Math.Cos(end));
            var normal = new PointF((float)Math.Cos(end), (float)Math.Sin(end));
            const float len = 30, half = 22;
            var point = new PointF(tip.X + tangent.X * len, tip.Y + tangent.Y * len);
            var a = new PointF(tip.X + normal.X * half, tip.Y + normal.Y * half);
            var b = new PointF(tip.X - normal.X * half, tip.Y - normal.Y * half);
            using var arrowPath = new GraphicsPath();
            arrowPath.AddPolygon(new[] { a, point, b });
            g.FillPath(head, arrowPath);
        }
    }

    private static GraphicsPath Round(RectangleF r, float radius)
    {
        float d = radius * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static Bitmap Render(int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        Draw(g, new RectangleF(0, 0, size, size));
        return bmp;
    }

    /// <summary>Іконка вікна (власник дескриптора — викликач: Dispose + DestroyIcon).</summary>
    public static Icon CreateIcon(int size)
    {
        using var bmp = Render(size);
        return Icon.FromHandle(bmp.GetHicon());
    }

    /// <summary>Багаторозмірна іконка для вікна (Windows сама вибере 16/24/32 для заголовка й панелі задач).</summary>
    public static Icon CreateWindowIcon()
    {
        var ms = new MemoryStream();
        WriteIco(ms);
        ms.Position = 0;
        return new Icon(ms);
    }

    /// <summary>Записати багаторозмірний .ico (PNG усередині) — для значка exe.</summary>
    public static void WriteIco(Stream output)
    {
        var images = IconSizes.Select(size =>
        {
            using var bmp = Render(size);
            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Png);
            return (size, data: ms.ToArray());
        }).ToList();

        using var w = new BinaryWriter(output, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write((ushort)0);
        w.Write((ushort)1);
        w.Write((ushort)images.Count);
        int offset = 6 + 16 * images.Count;
        foreach (var (size, data) in images)
        {
            w.Write((byte)(size >= 256 ? 0 : size));
            w.Write((byte)(size >= 256 ? 0 : size));
            w.Write((byte)0);
            w.Write((byte)0);
            w.Write((ushort)1);
            w.Write((ushort)32);
            w.Write(data.Length);
            w.Write(offset);
            offset += data.Length;
        }
        foreach (var (_, data) in images) w.Write(data);
    }
}
