using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Reflection;
using KeySwitcher.Infrastructure;
using KeySwitcher.Settings;
using KeySwitcher.UI.Fluent;
using static KeySwitcher.Infrastructure.Loc;

namespace KeySwitcher.UI;

/// <summary>Сторінка «Про програму»: талісман Кейсі, ліцензії, джерела словників.</summary>
internal static class AboutPage
{
    public static string Credit => L("Створено Академією ДТЕК для хороших людей");

    public static string FreeLicense =>
        L("Проєкт повністю безкоштовний. Його можна вільно використовувати, змінювати й поширювати — жодних прав на нього ми не висуваємо (The Unlicense, суспільне надбання).");

    public static string Version =>
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";

    public static void Build(PagePanel page, Stats? stats = null)
    {
        page.Add(new AboutHero(), 8);
        if (stats is not null)
        {
            var (title, description) = StatsText(stats);
            page.Add(new SettingRow(Glyph.Check, title, description, null) { Name = "Stats" }, 8);
        }

        page.Add(GuideRow(L("Інструкція"),
            L("Усе, що вміє KeySwitcher: режими, гарячі клавіші, словник, сніпети, налаштування, де що зберігається.")), 8);

        page.Add(new SectionHeader(L("Ліцензія")), 16);
        page.Add(LinkRow(Glyph.Info, L("Вільне програмне забезпечення"), FreeLicense,
            L("Текст ліцензії"), "https://unlicense.org/"));

        page.Add(new SectionHeader(L("Словники")), 16);
        page.Add(LinkRow(Glyph.Text, "FrequencyWords (Hermit Dave)",
            L("Вбудовані частотні словники — не наші, ліцензія CC BY-SA 4.0. Поширюючи програму, залишайте цю згадку."),
            L("Джерело"), "https://github.com/hermitdave/FrequencyWords"));
        page.Add(LinkRow(Glyph.Link, "CC BY-SA 4.0", L("Умови ліцензії словників."),
            L("Відкрити"), "https://creativecommons.org/licenses/by-sa/4.0/"));
        page.Add(LinkRow(Glyph.Text, L("Словоформи Hunspell"),
            L("Фільтри словоформ (змінені версії) зі словників dict_uk (MPL 1.1), ru_RU © 1997–2008 О. І. Лебедєв (BSD) і SCOWL © 2000–2026 Kevin Atkinson. Повні умови — у файлі THIRD-PARTY-NOTICES.txt поруч із програмою."),
            L("Джерело"), "https://github.com/brown-uk/dict_uk"));
    }

    /// <summary>Лічильник для сторінки: лише число й приблизний час, без тексту.</summary>
    public static (string Title, string Description) StatsText(Stats stats)
    {
        var culture = new System.Globalization.CultureInfo(IsEnglish ? "en-GB" : "uk-UA");
        var since = stats.Since.ToString("d MMMM yyyy", culture);
        if (stats.CorrectedWords <= 0)
            return (L("Кейсі ще нічого не виправляв"), L("Набирайте як звичайно: щойно слово потрапить не в ту розкладку, він його виправить."));
        var saved = stats.Saved;
        string time = saved.TotalMinutes < 1 ? L("менше хвилини")
            : saved.TotalHours < 1 ? L("{0} хв", (int)saved.TotalMinutes)
            : L("{0} год {1} хв", (int)saved.TotalHours, saved.Minutes);
        string title;
        if (IsEnglish)
        {
            var count = stats.CorrectedWords.ToString("N0", culture);
            title = stats.CorrectedWords == 1 ? L("Кейсі виправив {0} слово", count) : L("Кейсі виправив {0} слів", count);
        }
        else
        {
            title = L("Кейсі виправив {0}", SettingsForm.Plural(stats.CorrectedWords, "слово", "слова", "слів")); // без перекладу
        }
        return (title,
            L("Це приблизно {0}, які не довелося передруковувати. Рахуємо з {1}; самих слів програма не зберігає.", time, since));
    }

    private static void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { /* браузер недоступний — не критично */ }
    }

    /// <summary>Рядок із кнопкою, що відкриває повну інструкцію.</summary>
    public static SettingRow GuideRow(string title, string description)
    {
        var open = new FluentButton(L("Відкрити інструкцію"), glyph: Glyph.Help) { AccessibleName = title };
        open.Click += (_, _) => UserGuide.Open();
        return new SettingRow(Glyph.Help, title, description, open);
    }

    private static SettingRow LinkRow(string glyph, string title, string description, string button, string url)
    {
        var open = new FluentButton(button, glyph: Glyph.Link) { AccessibleName = $"{button}: {title}" };
        open.Click += (_, _) => Open(url);
        return new SettingRow(glyph, title, description, open);
    }

    /// <summary>Талісман Кейсі (Midjourney, фон прибрано), вбудований ресурс 384×384 з прозорістю.</summary>
    internal static readonly Lazy<Image?> Mascot = new(() =>
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("KeySwitcher.keysy.png");
        return stream is null ? null : new Bitmap(stream);
    });

    /// <summary>Шапка: Кейсі, назва, версія, рядок про авторів.</summary>
    private sealed class AboutHero : Card
    {
        public AboutHero()
        {
            AccessibleRole = AccessibleRole.StaticText;
            AccessibleName = $"KeySwitcher {Version}. {Credit}";
        }

        public override int MeasureHeight(int width) => S(156);

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int size = S(136);
            var box = new Rectangle(S(12), (Height - size) / 2, size, size);
            if (Mascot.Value is { } image)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(image, box);
            }
            else
            {
                AppLogo.Draw(g, Rectangle.Inflate(box, -S(24), -S(24)));
            }

            int x = box.Right + S(12);
            int w = Width - x - S(16);
            int titleH = TextRenderer.MeasureText("KeySwitcher", T.Subtitle).Height;
            int y = (Height - (titleH + S(26) + S(28) + S(20))) / 2;
            Draw.Text(g, "KeySwitcher", T.Subtitle, new Rectangle(x, y, w, titleH), T.Text);
            y += titleH;
            Draw.Text(g, L("Версія {0}  ·  перемикач розкладки EN / UA / RU", Version), T.Caption,
                new Rectangle(x, y, w, S(20)), T.TextSecondary);
            y += S(26);
            Draw.Text(g, Credit, T.BodyStrong, new Rectangle(x, y, w, S(24)), T.Text);
            y += S(28);
            Draw.Text(g, L("Привіт! Я Кейсі — виправляю слова, набрані не в тій розкладці."), T.Caption,
                new Rectangle(x, y, w, S(20)), T.TextSecondary);
        }
    }
}
