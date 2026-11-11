using System.Drawing.Drawing2D;
using System.Drawing.Text;
using KeySwitcher.Core;
using KeySwitcher.Native;

namespace KeySwitcher.UI;

/// <summary>
/// Малює іконку трею з кодом мови і безпечно замінює її в NotifyIcon:
/// GDI-дескриптор старої іконки звільняється DestroyIcon лише після встановлення нової.
/// </summary>
internal sealed class TrayIconRenderer : IDisposable
{
    private static readonly Color EnBack = ColorTranslator.FromHtml("#1F4E79");
    private static readonly Color UaBack = ColorTranslator.FromHtml("#F2C200");
    private static readonly Color RuBack = ColorTranslator.FromHtml("#6B6B6B");
    private static readonly Color NoneBack = ColorTranslator.FromHtml("#404040");

    /// <summary>Колір рамки підсвічування (Д3).</summary>
    public static readonly Color HighlightColor = ColorTranslator.FromHtml("#22C55E");

    private Icon? _current;

    /// <summary>Точний розмір малої іконки для поточного масштабу (16, 20, 24, 32…) — без розтягування й розмиття.</summary>
    public static int PreferredSize => Math.Max(16, SystemInformation.SmallIconSize.Width);

    /// <summary>Створює нову іконку (власник дескриптора — викликач).</summary>
    /// <param name="highlight">Д3: значок на мить підсвічено після автовиправлення (світла рамка).</param>
    public static Icon Create(Lang? lang, bool enabled, int size, bool highlight = false)
    {
        var back = lang switch
        {
            Lang.En => EnBack,
            Lang.Uk => UaBack,
            Lang.Ru => RuBack,
            _ => NoneBack
        };
        var fore = lang == Lang.Uk ? Color.FromArgb(0x20, 0x20, 0x20) : Color.White;
        if (!enabled)
        {
            back = Color.FromArgb(128, back);
            fore = Color.FromArgb(160, fore);
        }
        var text = lang?.Badge() ?? "--";

        using var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            // Заокруглений квадрат, як значки Windows 11.
            float r = size / 5f;
            using (var path = new GraphicsPath())
            using (var brush = new SolidBrush(back))
            {
                path.AddArc(0, 0, r * 2, r * 2, 180, 90);
                path.AddArc(size - r * 2, 0, r * 2, r * 2, 270, 90);
                path.AddArc(size - r * 2, size - r * 2, r * 2, r * 2, 0, 90);
                path.AddArc(0, size - r * 2, r * 2, r * 2, 90, 90);
                path.CloseFigure();
                g.FillPath(brush, path);
                if (highlight)
                {
                    // Яскрава рамка й світліший фон: помітно на будь-якому кольорі мови.
                    float w = Math.Max(2f, size / 8f);
                    using var glow = new SolidBrush(Color.FromArgb(70, Color.White));
                    g.FillPath(glow, path);
                    using var pen = new Pen(HighlightColor, w) { Alignment = PenAlignment.Inset };
                    g.DrawPath(pen, path);
                }
            }

            // Підбираємо найбільший кегль, що вміщається.
            using var format = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
                FormatFlags = StringFormatFlags.NoWrap
            };
            float px = size * 0.75f;
            Font font = new("Segoe UI", px, FontStyle.Bold, GraphicsUnit.Pixel);
            while (px > 5 && g.MeasureString(text, font, int.MaxValue, StringFormat.GenericTypographic).Width > size - 1)
            {
                font.Dispose();
                px -= 0.5f;
                font = new Font("Segoe UI", px, FontStyle.Bold, GraphicsUnit.Pixel);
            }
            using (font)
            using (var textBrush = new SolidBrush(fore))
                g.DrawString(text, font, textBrush, new RectangleF(-1, 0, size + 2, size + 1), format);
        }
        var hIcon = bmp.GetHicon();
        return Icon.FromHandle(hIcon);
    }

    /// <summary>Встановлює нову іконку і лише потім звільняє стару.</summary>
    public void Apply(NotifyIcon target, Lang? lang, bool enabled, bool highlight = false)
    {
        var next = Create(lang, enabled, PreferredSize, highlight);
        target.Icon = next;
        var old = _current;
        _current = next;
        Release(old);
    }

    private static void Release(Icon? icon)
    {
        if (icon is null) return;
        var handle = icon.Handle;
        icon.Dispose();
        Win32.DestroyIcon(handle);
    }

    public void Dispose()
    {
        Release(_current);
        _current = null;
    }
}
