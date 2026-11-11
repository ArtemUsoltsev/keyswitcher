using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace KeySwitcher.UI.Fluent;

/// <summary>
/// Палітра і шрифти в стилі Windows 11 (Fluent): світла, темна і висока контрастність за системою.
/// Значення кольорів — з токенів WinUI (SolidBackgroundFillColorBase, CardBackgroundFillColorDefault тощо).
/// </summary>
internal sealed class Theme
{
    public bool IsDark { get; private init; }
    public bool IsHighContrast { get; private init; }

    public Color Window { get; private init; }        // фон вікна (Mica-подібний)
    public Color Nav { get; private init; }           // фон навігації
    public Color Card { get; private init; }
    public Color CardHover { get; private init; }
    public Color CardStroke { get; private init; }
    public Color Text { get; private init; }
    public Color TextSecondary { get; private init; }
    public Color TextDisabled { get; private init; }
    public Color Accent { get; private init; }
    public Color OnAccent { get; private init; }
    public Color Subtle { get; private init; }        // підсвітка при наведенні
    public Color SubtlePressed { get; private init; }
    public Color Control { get; private init; }       // фон кнопок і полів
    public Color ControlStroke { get; private init; }
    public Color Danger { get; private init; }
    public Color Keycap { get; private init; }

    /// <summary>Рамка картки: у темній темі — напівпрозора тінь, у контрастній — системний колір тексту.</summary>
    public Color CardBorder => IsHighContrast ? CardStroke : IsDark ? Color.FromArgb(0x30, 0, 0, 0) : CardStroke;

    /// <summary>Тонкий роздільник усередині картки.</summary>
    public Color Divider => IsHighContrast ? CardStroke : IsDark ? Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF) : CardStroke;

    /// <summary>Рамка наведення в контрастній темі.</summary>
    public Color HoverStroke => IsHighContrast ? SystemColors.Highlight : ControlStroke;

    public Font Body { get; }
    public Font BodyStrong { get; }
    public Font Caption { get; }
    public Font Subtitle { get; }
    public Font Title { get; }
    public Font Icons { get; }
    public Font IconsSmall { get; }

    private Theme()
    {
        string text = Pick("Segoe UI Variable Text", "Segoe UI");
        string display = Pick("Segoe UI Variable Display", "Segoe UI");
        Body = new Font(text, 10f);
        BodyStrong = new Font(Pick("Segoe UI Variable Text Semibold", "Segoe UI Semibold"), 10f);
        Caption = new Font(text, 8.75f);
        Subtitle = new Font(Pick("Segoe UI Variable Display Semibold", "Segoe UI Semibold"), 14f);
        Title = new Font(Pick("Segoe UI Variable Display Semibold", "Segoe UI Semibold"), 21f);
        string icons = Pick("Segoe Fluent Icons", "Segoe MDL2 Assets");
        Icons = new Font(icons, 12f);
        IconsSmall = new Font(icons, 9f);
        _ = display;
    }

    public static Theme Current { get; private set; } = Create();

    /// <summary>Перечитати системні налаштування (після зміни теми Windows).</summary>
    public static Theme Refresh(bool? forceDark = null) => Current = Create(forceDark);

    private static Theme Create(bool? forceDark = null)
    {
        if (forceDark is null && SystemInformation.HighContrast)
        {
            return new Theme
            {
                IsHighContrast = true,
                IsDark = SystemColors.Window.GetBrightness() < 0.5f,
                Window = SystemColors.Window,
                Nav = SystemColors.Window,
                Card = SystemColors.Window,
                CardHover = SystemColors.Window,
                CardStroke = SystemColors.WindowText,
                Text = SystemColors.WindowText,
                TextSecondary = SystemColors.WindowText,
                TextDisabled = SystemColors.GrayText,
                Accent = SystemColors.Highlight,
                OnAccent = SystemColors.HighlightText,
                // Заливка наведення в контрастній темі ховала б текст: наведення там — рамка (Draw.Hover).
                Subtle = SystemColors.Window,
                SubtlePressed = SystemColors.Window,
                Control = SystemColors.Window,
                ControlStroke = SystemColors.WindowText,
                Danger = SystemColors.WindowText,
                Keycap = SystemColors.Window
            };
        }

        bool dark = forceDark ?? IsSystemDark();
        var accent = SystemAccent();
        if (dark)
        {
            return new Theme
            {
                IsDark = true,
                Window = Hex("#202020"),
                Nav = Hex("#202020"),
                Card = Hex("#2B2B2B"),
                CardHover = Hex("#323232"),
                CardStroke = Hex("#1C1C1C"),
                Text = Hex("#FFFFFF"),
                TextSecondary = Hex("#C5C5C5"),
                TextDisabled = Hex("#787878"),
                Accent = Lighten(accent, 0.45f),
                OnAccent = Hex("#000000"),
                Subtle = Color.FromArgb(0x0F, 0xFF, 0xFF, 0xFF),
                SubtlePressed = Color.FromArgb(0x0A, 0xFF, 0xFF, 0xFF),
                Control = Hex("#2D2D2D"),
                ControlStroke = Hex("#3A3A3A"),
                Danger = Hex("#FF99A4"),
                Keycap = Hex("#383838")
            };
        }
        return new Theme
        {
            IsDark = false,
            Window = Hex("#F3F3F3"),
            Nav = Hex("#F3F3F3"),
            Card = Hex("#FBFBFB"),
            CardHover = Hex("#F6F6F6"),
            CardStroke = Hex("#E5E5E5"),
            Text = Hex("#1A1A1A"),
            TextSecondary = Hex("#5D5D5D"),
            TextDisabled = Hex("#A0A0A0"),
            Accent = Darken(accent, 0.1f),
            OnAccent = Hex("#FFFFFF"),
            Subtle = Color.FromArgb(0x09, 0x00, 0x00, 0x00),
            SubtlePressed = Color.FromArgb(0x06, 0x00, 0x00, 0x00),
            Control = Hex("#FFFFFF"),
            ControlStroke = Hex("#D9D9D9"),
            Danger = Hex("#C42B1C"),
            Keycap = Hex("#F0F0F0")
        };
    }

    public static bool IsSystemDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    private static Color SystemAccent()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (key?.GetValue("AccentColor") is int abgr)
            {
                var c = Color.FromArgb(255, abgr & 0xFF, (abgr >> 8) & 0xFF, (abgr >> 16) & 0xFF);
                // Надто світлий або сірий акцент погано читається на кнопці — тоді стандартний синій.
                if (c.GetSaturation() > 0.25f && c.GetBrightness() is > 0.2f and < 0.75f) return c;
            }
        }
        catch { }
        return Hex("#005FB8");
    }

    private static string Pick(string preferred, string fallback)
    {
        using var probe = new Font(preferred, 10f);
        return probe.Name.Equals(preferred, StringComparison.OrdinalIgnoreCase) ? preferred : fallback;
    }

    public static Color Hex(string hex) => ColorTranslator.FromHtml(hex);

    private static Color Lighten(Color c, float t) => Color.FromArgb(c.A,
        (int)(c.R + (255 - c.R) * t), (int)(c.G + (255 - c.G) * t), (int)(c.B + (255 - c.B) * t));

    private static Color Darken(Color c, float t) => Color.FromArgb(c.A,
        (int)(c.R * (1 - t)), (int)(c.G * (1 - t)), (int)(c.B * (1 - t)));

    /// <summary>Накладає напівпрозорий колір на непрозорий фон (для ефектів наведення).</summary>
    public static Color Blend(Color back, Color overlay)
    {
        float a = overlay.A / 255f;
        return Color.FromArgb(255,
            (int)(back.R + (overlay.R - back.R) * a),
            (int)(back.G + (overlay.G - back.G) * a),
            (int)(back.B + (overlay.B - back.B) * a));
    }

    // ---- Вікно: темний заголовок, заокруглені кути, Mica-фон заголовка ----

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    private const int DWMWCP_ROUND = 2;
    private const int DWMWCP_ROUNDSMALL = 3;
    private const int DWMSBT_MAINWINDOW = 2;

    public static void ApplyWindowChrome(nint hwnd, bool dark, bool smallCorners = false)
    {
        try
        {
            int on = dark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int));
            int corner = smallCorners ? DWMWCP_ROUNDSMALL : DWMWCP_ROUND;
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
            int backdrop = DWMSBT_MAINWINDOW;
            DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
        }
        catch
        {
            // Windows 10: атрибутів немає — вікно лишається стандартним.
        }
    }
}

/// <summary>Гліфи шрифту Segoe Fluent Icons (системні векторні іконки Windows 11).</summary>
internal static class Glyph
{
    public const string Settings = "";
    public const string Globe = "";
    public const string Keyboard = "";
    public const string Blocked = "";
    public const string Info = "";
    public const string Sync = "";
    public const string Power = "";
    public const string Ruler = "";
    public const string Language = "";
    public const string Shift = "";
    public const string Delete = "";
    public const string Add = "";
    public const string Clear = "";
    public const string Check = "";
    public const string App = "";
    public const string Text = "";
    public const string Selection = "";
    public const string Swap = "";
    public const string Link = "";
    public const string Edit = "";
    public const string Exit = "";
    public const string Folder = "";
    public const string Auto = "";
    public const string Pause = "";
    public const string Characters = "";
    public const string Font = "";
    public const string Dictionary = "";
    public const string View = "";
    public const string Diagnostic = "";
    public const string Hand = "";
    public const string Volume = "";
    public const string Update = "";
    public const string Upload = "";
    public const string Paste = "\uE77F";
    public const string Help = "\uE736";
    public const string Download = "";
}
