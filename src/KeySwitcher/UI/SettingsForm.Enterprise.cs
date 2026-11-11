using System.Text;
using KeySwitcher.Core;
using KeySwitcher.Infrastructure;
using KeySwitcher.Settings;
using KeySwitcher.UI.Fluent;
using static KeySwitcher.Infrastructure.Loc;

namespace KeySwitcher.UI;

/// <summary>
/// Частина вікна налаштувань для розгортання в компанії: блокування адміністратором (Г5), оновлення з теки (Г6),
/// експорт та імпорт (Д4), мова для програми (В4).
/// </summary>
internal sealed partial class SettingsForm
{
    public const string PageTransfer = "transfer";
    public static string LockedCaption => L("Встановлено адміністратором");

    private ProcessLanguageCard _processLanguages = null!;
    private TextField _updateFolder = null!;
    private SettingRow _updateStatus = null!;

    /// <summary>Назви елементів керування, що не збігаються з назвою параметра.</summary>
    private static readonly Dictionary<string, string> ControlToSetting = new()
    {
        ["Mode"] = nameof(AppSettings.AutoSwitch)
    };

    private bool IsLocked(string setting) => _info.Locked.Contains(setting);

    private void BuildProcessLanguages(PagePanel page)
    {
        page.Add(new SectionHeader(L("Мова для програми")), 16);
        page.Add(new Paragraph(L("Коли вікно цієї програми стає активним, розкладка перемикається на задану мову: наприклад, консоль і редактор коду — завжди англійська.")), 0);
        var langs = new List<Lang> { Lang.En, Lang.Uk };
        if (_russianInstalled) langs.Add(Lang.Ru);
        _processLanguages = page.Add(new ProcessLanguageCard(_settings.ProcessLanguages, langs, () => ProcessPicker.Pick(this))
        {
            Name = nameof(AppSettings.ProcessLanguages)
        }, 8);
        _processLanguages.Changed += Changed;
    }

    private void BuildTransfer(PagePanel page)
    {
        if (_info.Locked.Count > 0)
            page.Add(new Paragraph(L("Частину налаштувань задав адміністратор вашої організації. Вони позначені написом «{0}», і змінити їх тут не можна.", LockedCaption)), 4);

        page.Add(new SectionHeader(L("Перенесення налаштувань")), 8);
        var export = new FluentButton(L("Зберегти у файл…"), glyph: Glyph.Upload) { Name = "Export" };
        export.Click += (_, _) => ExportSettings();
        page.Add(new SettingRow(Glyph.Upload, L("Експорт"),
            L("Мої слова, винятки, програми, мови програм, гарячі клавіші й корпоративний глосарій — в один файл"), export));
        var import = new FluentButton(L("Відкрити файл…"), glyph: Glyph.Download) { Name = "Import" };
        import.Click += (_, _) => ImportSettings();
        page.Add(new SettingRow(Glyph.Download, L("Імпорт"),
            L("Слова й винятки з файла додаються до ваших, гарячі клавіші замінюються. Перед змінами буде показано, що зміниться"), import));

        page.Add(new SectionHeader(L("Оновлення")), 16);
        _updateFolder = new TextField(L("\\\\сервер\\KeySwitcher")) { Name = nameof(AppSettings.UpdateFolder), BackColor = Theme.Current.Card };
        _updateFolder.Width = LogicalToDeviceUnits(240);
        _updateFolder.Box.Text = _settings.UpdateFolder;
        _updateFolder.Box.AccessibleName = L("Тека з оновленнями");
        _updateFolder.Box.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Changed(); }
        };
        _updateFolder.Box.Leave += (_, _) => Changed();
        page.Add(new SettingRow(Glyph.Folder, L("Тека з оновленнями"),
            L("Локальна чи мережева тека, де лежать version.txt і MSI нової версії. Програма заглядає туди при запуску й раз на добу; інтернет не потрібен"),
            _updateFolder));

        var check = new FluentButton(L("Перевірити"), glyph: Glyph.Update) { Name = "CheckUpdates", Enabled = _info.CheckUpdates is not null };
        _updateStatus = page.Add(new SettingRow(Glyph.Update, L("Перевірити зараз"),
            L("Встановлено версію {0}", AboutPage.Version), check));
        check.Click += async (_, _) =>
        {
            if (_info.CheckUpdates is null) return;
            Changed();
            check.Enabled = false;
            _updateStatus.Description = L("Перевіряю…");
            try
            {
                var status = await _info.CheckUpdates(_settings.UpdateFolder);
                if (!_updateStatus.IsDisposed)
                    _updateStatus.Description = status.Length > 0 ? status : L("Нових версій немає");
            }
            finally
            {
                if (!check.IsDisposed) check.Enabled = true;
            }
        };
    }

    private void CollectEnterprise(AppSettings s)
    {
        if (_processLanguages is { IsDisposed: false, ReadOnly: false })
            s.ProcessLanguages = new Dictionary<string, string>(_processLanguages.Map, StringComparer.OrdinalIgnoreCase);
        if (_updateFolder is { IsDisposed: false, Enabled: true }) s.UpdateFolder = _updateFolder.Box.Text.Trim();
    }

    /// <summary>S-11 для цієї частини вікна: мови програм і тека оновлень (поле, у якому зараз пишуть, не чіпається).</summary>
    private void ApplyHostEnterprise(AppSettings old, AppSettings next)
    {
        if (_processLanguages is { IsDisposed: false } && !SameMap(old.ProcessLanguages, next.ProcessLanguages))
            _processLanguages.SetMap(next.ProcessLanguages);
        if (_updateFolder is { IsDisposed: false } && old.UpdateFolder != next.UpdateFolder && !_updateFolder.Box.Focused)
            _updateFolder.Box.Text = next.UpdateFolder;
    }

    private static bool SameMap(IReadOnlyDictionary<string, string> a, IReadOnlyDictionary<string, string> b) =>
        a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && v == kv.Value);

    /// <summary>Заблоковані адміністратором параметри: елемент неактивний, підпис «Встановлено адміністратором».</summary>
    private void ApplyLocks(Control root)
    {
        if (_info.Locked.Count == 0) return;
        foreach (var control in Descendants(root).ToList())
        {
            switch (control)
            {
                case SettingRow { Trailing: { } trailing } row when LockedSettingOf(trailing) is not null:
                    trailing.Enabled = false;
                    row.Description = LockedCaption + ". " + row.Description;
                    break;
                case ListCard list when IsLocked(list.Name):
                    list.ReadOnly = true;
                    break;
                case ProcessLanguageCard card when IsLocked(card.Name):
                    card.ReadOnly = true;
                    break;
            }
        }
    }

    private string? LockedSettingOf(Control trailing)
    {
        foreach (var c in Descendants(trailing).Prepend(trailing))
        {
            if (string.IsNullOrEmpty(c.Name)) continue;
            var setting = ControlToSetting.GetValueOrDefault(c.Name, c.Name);
            if (IsLocked(setting)) return setting;
        }
        return null;
    }

    internal static IEnumerable<Control> Descendants(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }

    private void ExportSettings()
    {
        using var dlg = new SaveFileDialog
        {
            Title = L("Експорт налаштувань KeySwitcher"),
            Filter = L("Налаштування KeySwitcher (*.json)|*.json"),
            FileName = L("KeySwitcher-налаштування.json"),
            DefaultExt = "json",
            AddExtension = true,
            OverwritePrompt = true
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            SettingsTransfer.ExportToFile(dlg.FileName, Collect(), _info.GlossaryWords, AboutPage.Version);
            Log.Info("налаштування експортовано");
            MessageBox.Show(this, L("Налаштування збережено у файл:\n{0}", dlg.FileName), "KeySwitcher",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("експорт налаштувань", ex);
            MessageBox.Show(this, L("Не вдалося зберегти файл: {0}", ex.Message), "KeySwitcher",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void SaveSupportReport()
    {
        if (_info.SupportReport is not { } build) return;
        using var dlg = new SaveFileDialog
        {
            Title = L("Звіт для підтримки KeySwitcher"),
            Filter = L("Текстовий файл (*.txt)|*.txt"),
            FileName = $"KeySwitcher-report-{DateTime.Now:yyyyMMdd-HHmm}.txt",
            DefaultExt = "txt",
            AddExtension = true,
            OverwritePrompt = true
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            Infrastructure.SupportReport.Save(dlg.FileName, build());
            Log.Info("звіт для підтримки збережено");
            MessageBox.Show(this, L("Звіт збережено у файл:\n{0}\nПередайте його адміністратору чи тому, хто підтримує програму. Програма сама нікуди його не надсилає.", dlg.FileName),
                "KeySwitcher", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("звіт для підтримки", ex);
            MessageBox.Show(this, L("Не вдалося зберегти файл: {0}", ex.Message), "KeySwitcher",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void ImportSettings()
    {
        using var dlg = new OpenFileDialog
        {
            Title = L("Імпорт налаштувань KeySwitcher"),
            Filter = L("Налаштування KeySwitcher (*.json)|*.json|Усі файли (*.*)|*.*")
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        SettingsTransferFile file;
        try
        {
            var info = new FileInfo(dlg.FileName);
            if (info.Length > 16 * 1024 * 1024) throw new FormatException(L("файл завеликий для налаштувань"));
            file = SettingsTransfer.Parse(File.ReadAllText(dlg.FileName, Encoding.UTF8));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            Log.Error("імпорт налаштувань", ex);
            MessageBox.Show(this, L("Не вдалося прочитати файл: {0}", ex.Message), "KeySwitcher",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var (result, summary) = SettingsTransfer.Apply(Collect(), file, _info.Locked, _info.GlossaryWords);
        var text = SettingsTransfer.Describe(summary);
        if (!summary.HasChanges)
        {
            MessageBox.Show(this, text, L("KeySwitcher — імпорт"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (MessageBox.Show(this, L("{0}\n\nЗастосувати?", text), L("KeySwitcher — імпорт"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        _settings = result;
        Saved?.Invoke(result.Clone());
        Log.Info("налаштування імпортовано");
        ShowPage(_page);
    }
}
