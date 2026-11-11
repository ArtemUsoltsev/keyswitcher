using System.Drawing.Drawing2D;
using KeySwitcher.Core;
using KeySwitcher.Infrastructure;
using KeySwitcher.Settings;
using KeySwitcher.UI.Fluent;
using static KeySwitcher.Infrastructure.Loc;

namespace KeySwitcher.UI;

/// <summary>Знайомство з Кейсі: показується після першого запуску й з меню трею («Як користуватися»).</summary>
internal sealed class WelcomeForm : Form
{
    public event Action? OpenSettingsRequested;

    public WelcomeForm(AppSettings settings)
    {
        var t = Theme.Current;
        Text = L("KeySwitcher — знайомство");
        Name = "WelcomeForm";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        AutoScaleMode = AutoScaleMode.None;
        KeyPreview = true;
        BackColor = t.Window;
        ForeColor = t.Text;
        Font = t.Body;
        Icon = AppLogo.CreateWindowIcon();
        ClientSize = new Size(S(640), S(420));

        var mascot = new MascotView { Bounds = new Rectangle(S(16), S(40), S(200), S(200)) };
        Controls.Add(mascot);

        int x = S(232), w = ClientSize.Width - x - S(28);
        int y = S(28);
        y = AddText(L("Привіт! Я Кейсі"), t.Title, t.Text, x, y, w) + S(6);
        y = AddText(L("Я виправляю слова, набрані не в тій розкладці: ghbdsn стає «привіт», а руддщ — «hello». Просто набирайте як звичайно, я спрацюю після пробілу."),
            t.Body, t.Text, x, y, w) + S(14);

        var lines = new List<(string Keys, string What)>
        {
            (KeysText(settings.HotkeyConvertWord, settings.DoubleShiftConvert ? L("двічі Shift") : null),
                L("перетворити останнє слово або скасувати моє виправлення")),
            (KeysText(settings.HotkeyConvertPhrase), L("перетворити всю щойно набрану фразу")),
            (KeysText(settings.HotkeyConvertSelection), L("перетворити виділений текст")),
            (KeysText(settings.HotkeyTransliterate), L("транслітерація: Шевченко → Shevchenko")),
            (KeysText(settings.HotkeyChangeCase), L("регістр виділеного: малі, ВЕЛИКІ, Як у реченні")),
        };
        foreach (var (keys, what) in lines.Where(l => l.Keys.Length > 0))
        {
            int h = TextRenderer.MeasureText(keys, t.BodyStrong).Height;
            var label = new Label
            {
                Text = keys, Font = t.BodyStrong, ForeColor = t.Text, BackColor = t.Window, AutoSize = false,
                Bounds = new Rectangle(x, y, S(150), h), UseMnemonic = false
            };
            Controls.Add(label);
            y = Math.Max(y + h, AddText(what, t.Body, t.TextSecondary, x + S(156), y, w - S(156))) + S(6);
        }
        y += S(10);
        y = AddText(L("Я живу в треї біля годинника: значок показує мову (EN, UA, RU), подвійне клацання вмикає ручний режим. У Windows 11 значок спершу ховається під стрілкою «^» — його можна перетягнути на панель завдань."),
            t.Caption, t.TextSecondary, x, y, w);

        var ok = new FluentButton(L("Зрозуміло"), accent: true) { Name = "WelcomeOk" };
        var open = new FluentButton(L("Налаштування"), glyph: Glyph.Settings) { Name = "WelcomeSettings" };
        var guide = new FluentButton(L("Повна інструкція"), glyph: Glyph.Help) { Name = "WelcomeGuide" };
        int buttonsTop = Math.Max(y + S(18), mascot.Bottom + S(18));
        ClientSize = new Size(ClientSize.Width, buttonsTop + ok.Height + S(20));
        ok.Location = new Point(ClientSize.Width - S(24) - ok.Width, buttonsTop);
        open.Location = new Point(ok.Left - S(8) - open.Width, ok.Top);
        guide.Location = new Point(open.Left - S(8) - guide.Width, ok.Top);
        guide.Click += (_, _) => UserGuide.Open();
        ok.Click += (_, _) => Close();
        open.Click += (_, _) =>
        {
            OpenSettingsRequested?.Invoke();
            Close();
        };
        Controls.Add(ok);
        Controls.Add(open);
        Controls.Add(guide);
        // Enter натискає кнопку у фокусі (за замовчуванням — «Зрозуміло»), а не завжди закриває вікно.
        AcceptButton = ok;
        ActiveControl = ok;
    }

    private int S(int v) => LogicalToDeviceUnits(v);

    private static string KeysText(string hotkey, string? extra = null)
    {
        var key = Hotkey.Parse(hotkey);
        var parts = new List<string>();
        if (!key.IsNone) parts.Add(key.IsRightCtrlAlone ? "Right Ctrl" : key.ToString());
        if (extra is not null) parts.Add(extra);
        return string.Join(L(" або "), parts);
    }

    private int AddText(string text, Font font, Color color, int x, int y, int width)
    {
        var size = TextRenderer.MeasureText(text, font, new Size(width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        Controls.Add(new Label
        {
            Text = text, Font = font, ForeColor = color, BackColor = Theme.Current.Window, AutoSize = false,
            Bounds = new Rectangle(x, y, width, size.Height + S(2)), UseMnemonic = false
        });
        return y + size.Height + S(2);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyWindowChrome(Handle, Theme.Current.IsDark, smallCorners: false);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        var icon = Icon;
        Icon = null;
        icon?.Dispose();
        base.OnFormClosed(e);
    }

    private sealed class MascotView : Control
    {
        public MascotView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            AccessibleRole = AccessibleRole.Graphic;
            AccessibleName = L("Кейсі, талісман KeySwitcher");
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Current.Window);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (AboutPage.Mascot.Value is { } image) g.DrawImage(image, ClientRectangle);
            else AppLogo.Draw(g, ClientRectangle);
        }
    }
}
