using KeySwitcher.Core;
using KeySwitcher.Infrastructure;
using KeySwitcher.Settings;
using KeySwitcher.UI;

namespace KeySwitcher.Tests;

/// <summary>Розгортання в компанії: policy.json (Г5), оновлення з теки (Г6), експорт-імпорт (Д4), мова для програми (В4).</summary>
public class EnterpriseTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ks-enterprise-" + Guid.NewGuid().ToString("N"));

    public EnterpriseTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    // ---- Г5: policy.json ----

    private const string SamplePolicy = """
        {
          // коментарі дозволені
          "defaults": { "ExcludedProcesses": ["1cv8.exe"], "minWordLength": 3, "ProcessLanguages": { "cmd.exe": "en" } },
          "locked": { "RussianEnabled": false, "AutoSwitch": true, "UpdateFolder": "\\\\srv\\ks" },
        }
        """;

    [Fact]
    public void PolicyParsesDefaultsAndLockedCaseInsensitive()
    {
        var p = Policy.Parse(SamplePolicy);
        Assert.Empty(p.Warnings);
        Assert.True(p.IsLocked("RussianEnabled"));
        Assert.True(p.IsLocked("autoswitch"));
        Assert.False(p.IsLocked("ExcludedProcesses"));
        Assert.Contains("MinWordLength", p.DefaultKeys);
        Assert.Equal(new[] { "AutoSwitch", "RussianEnabled", "UpdateFolder" }, p.LockedKeys.Order());
    }

    [Fact]
    public void PolicySkipsUnknownKeysAndWrongTypesButKeepsTheRest()
    {
        var p = Policy.Parse("""{ "locked": { "NoSuchSetting": 1, "AutoSwitch": "так", "FixCapsLock": false }, "extra": {} }""");
        Assert.Equal(3, p.Warnings.Count);
        Assert.False(p.IsLocked("AutoSwitch"));
        Assert.True(p.IsLocked("FixCapsLock"));
    }

    [Fact]
    public void PolicyCannotTouchServiceFields()
    {
        var p = Policy.Parse("""{ "locked": { "AppliedPolicyDefaults": [], "DefaultExclusionsApplied": true } }""");
        Assert.True(p.IsEmpty);
        Assert.Equal(2, p.Warnings.Count);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("[1, 2]")]
    [InlineData("""{ "locked": [ "AutoSwitch" ] }""")]
    public void BrokenPolicyThrowsFormatException(string json)
    {
        Assert.Throws<FormatException>(() => Policy.Parse(json));
    }

    [Fact]
    public void BrokenPolicyFileIsIgnoredNotFatal()
    {
        var path = Path.Combine(_dir, "policy.json");
        File.WriteAllText(path, "{ \"locked\": { \"AutoSwitch\": false ");
        var p = Policy.Load(path);
        Assert.True(p.IsEmpty);
        var s = new AppSettings();
        p.Enforce(s);
        Assert.True(s.AutoSwitch);
        Assert.Same(Policy.Empty, Policy.Load(Path.Combine(_dir, "missing.json")));
    }

    [Fact]
    public void LockedValuesWinOverUserChoice()
    {
        var p = Policy.Parse(SamplePolicy);
        var s = new AppSettings { RussianEnabled = true, AutoSwitch = false, UpdateFolder = @"C:\mine" };
        p.Enforce(s);
        Assert.False(s.RussianEnabled);
        Assert.True(s.AutoSwitch);
        Assert.Equal(@"\\srv\ks", s.UpdateFolder);
    }

    [Fact]
    public void DefaultsApplyOnceAndListsAreMerged()
    {
        var p = Policy.Parse(SamplePolicy);
        var s = new AppSettings();
        s.ExcludedProcesses.Add("code.exe");
        Assert.True(p.ApplyDefaults(s));
        Assert.Equal(new[] { "code.exe", "1cv8.exe" }, s.ExcludedProcesses);
        Assert.Equal(3, s.MinWordLength);
        Assert.Equal("en", s.ProcessLanguages["CMD.EXE"]);

        // Користувач змінив — повторний запуск не повертає типового значення.
        s.MinWordLength = 4;
        s.ExcludedProcesses.Remove("1cv8.exe");
        Assert.False(p.ApplyDefaults(s));
        Assert.Equal(4, s.MinWordLength);
        Assert.DoesNotContain("1cv8.exe", s.ExcludedProcesses);

        // Адміністратор змінив значення — нове застосовується ще раз.
        var changed = Policy.Parse("""{ "defaults": { "MinWordLength": 5, "ExcludedProcesses": ["1cv8.exe"], "ProcessLanguages": { "cmd.exe": "en" } } }""");
        Assert.True(changed.ApplyDefaults(s));
        Assert.Equal(5, s.MinWordLength);
        Assert.DoesNotContain("1cv8.exe", s.ExcludedProcesses);
    }

    [Fact]
    public void LockedKeyIsNotTreatedAsDefault()
    {
        var p = Policy.Parse("""{ "defaults": { "AutoSwitch": false }, "locked": { "AutoSwitch": true } }""");
        var s = new AppSettings();
        p.ApplyDefaults(s);
        p.Enforce(s);
        Assert.True(s.AutoSwitch);
    }

    [Fact]
    public void LockedHotkeyIsSanitized()
    {
        var p = Policy.Parse("""{ "locked": { "HotkeyConvertWord": "ctrl+shift+q" } }""");
        var s = new AppSettings();
        p.Enforce(s);
        Assert.Equal(Hotkey.Parse("Ctrl+Shift+Q").ToString(), s.HotkeyConvertWord);
    }

    [Theory]
    [InlineData("Ctrl+C")]        // зайнято Windows
    [InlineData("Q")]             // друкує текст
    [InlineData("Ctrl+Alt+Q")]    // AltGr
    [InlineData("Ctrl+Bogus")]    // не розпізнано (Parse дав би «немає»)
    [InlineData("Hyper+F5")]
    public void InvalidHotkeysFromPolicyAreSkipped(string hotkey)
    {
        var p = Policy.Parse($$"""{ "locked": { "HotkeyConvertWord": "{{hotkey}}" }, "defaults": { "HotkeyChangeCase": "{{hotkey}}" } }""");
        Assert.Equal(2, p.Warnings.Count);
        Assert.True(p.IsEmpty);
        var s = new AppSettings();
        p.Enforce(s);
        Assert.Equal("Pause", s.HotkeyConvertWord);
    }

    [Theory]
    [InlineData("None")]
    [InlineData("")]
    [InlineData("Right Ctrl")]
    [InlineData("Ctrl+Shift+F9")]
    public void ValidHotkeysFromPolicyAreKept(string hotkey)
    {
        var p = Policy.Parse($$"""{ "locked": { "HotkeyConvertWord": "{{hotkey}}" } }""");
        Assert.Empty(p.Warnings);
        Assert.True(p.IsLocked("HotkeyConvertWord"));
    }

    [Fact]
    public void NewlyAppliedDefaultsAreReported()
    {
        var p = Policy.Parse("""{ "defaults": { "StartWithWindows": true, "MinWordLength": 3 } }""");
        var s = new AppSettings();
        var applied = new List<string>();
        Assert.True(p.ApplyDefaults(s, applied));
        Assert.Equal(new[] { "MinWordLength", "StartWithWindows" }, applied.Order());
        Assert.True(s.StartWithWindows);

        // Удруге не застосовується — і реєстр не чіпається.
        applied.Clear();
        s.StartWithWindows = false;
        Assert.False(p.ApplyDefaults(s, applied));
        Assert.Empty(applied);
        Assert.False(s.StartWithWindows);
    }

    [Fact]
    public void PolicyCannotSetDeclinedUpdate()
    {
        var p = Policy.Parse("""{ "locked": { "DeclinedUpdateVersion": "9.9.9" } }""");
        Assert.True(p.IsEmpty);
        Assert.Single(p.Warnings);
    }

    // ---- S-01: права на файли адміністратора ----

    private const string AdminFolderSddl = "O:BAG:SYD:PAI(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1200a9;;;BU)";

    [Fact]
    public void InstallerFolderPermissionsAreTrusted()
    {
        Assert.Null(AdminFileTrust.Evaluate(AdminFolderSddl));
        // Файл, створений адміністратором у такій теці: спадковані права, власник — Адміністратори.
        Assert.Null(AdminFileTrust.Evaluate("O:BAG:SYD:AI(A;ID;FA;;;SY)(A;ID;FA;;;BA)(A;ID;0x1200a9;;;BU)"));
        // Власник — SYSTEM чи TrustedInstaller; CREATOR OWNER лише для вкладених.
        Assert.Null(AdminFileTrust.Evaluate("O:SYG:SYD:(A;;FA;;;SY)(A;OICIIO;FA;;;CO)(A;;FR;;;WD)"));
        Assert.Null(AdminFileTrust.Evaluate("O:S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464D:(A;;FA;;;SY)"));
    }

    [Theory]
    [InlineData("O:S-1-5-21-1-2-3-1001G:SYD:(A;;FA;;;SY)(A;;FA;;;BA)", "власник")]          // створив звичайний користувач
    [InlineData("O:BAG:SYD:(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;CI;0x100116;;;BU)", "може")] // типові права ProgramData: Users додають файли
    [InlineData("O:BAG:SYD:(A;;FA;;;SY)(A;;FA;;;BA)(A;;0x1301bf;;;AU)", "може")]           // Authenticated Users — змінювати
    [InlineData("O:BAG:SYD:(A;;FA;;;BA)(A;;GW;;;BU)", "може")]                              // GENERIC_WRITE
    [InlineData("O:BAG:SYD:(A;;FA;;;BA)(A;;WD;;;WD)", "може")]                              // Everyone змінює права
    [InlineData("O:BAG:SY", "списку доступу")]                                             // DACL немає — доступ усім
    public void WritableOrForeignOwnedFilesAreNotTrusted(string sddl, string reason)
    {
        Assert.Contains(reason, AdminFileTrust.Evaluate(sddl));
    }

    [Fact]
    public void UserWritableFileIsNotTrusted()
    {
        var path = Path.Combine(_dir, "policy.json");
        File.WriteAllText(path, """{ "locked": { "AutoSwitch": false } }""");
        // Тимчасова тека користувача: власник і права запису — у нього.
        Assert.NotNull(AdminFileTrust.Check(path));
        Assert.True(Policy.Load(path, requireAdminOwned: true).IsEmpty);
        Assert.True(Policy.Load(path, requireAdminOwned: false).IsLocked("AutoSwitch"));
        Assert.False(AdminFileTrust.AppliesTo(path));
        Assert.True(AdminFileTrust.AppliesTo(Policy.DefaultPath));

        var glossary = Path.Combine(_dir, "glossary.txt");
        File.WriteAllText(glossary, "ДТЕК\n");
        Assert.Empty(Glossary.Load(new[] { glossary }, _ => true));
        Assert.Contains("дтек", Glossary.Load(new[] { glossary }, _ => false));
        Assert.Contains("дтек", Glossary.Load(new[] { glossary })); // не в ProgramData — без перевірки
    }

    // ---- S-07: блокування режиму підказки ----

    [Fact]
    public void LockedSuggestModeLimitsModeMenu()
    {
        Assert.Equal((true, true, true), TrayApplication.ModeItemsEnabled(Policy.Empty, suggestMode: false));
        Assert.Equal((false, false, false),
            TrayApplication.ModeItemsEnabled(Policy.Parse("""{ "locked": { "AutoSwitch": true } }"""), false));
        var suggestLocked = Policy.Parse("""{ "locked": { "SuggestMode": true } }""");
        Assert.Equal((false, true, true), TrayApplication.ModeItemsEnabled(suggestLocked, suggestMode: true));
        var suggestOff = Policy.Parse("""{ "locked": { "SuggestMode": false } }""");
        Assert.Equal((true, false, true), TrayApplication.ModeItemsEnabled(suggestOff, suggestMode: false));
    }

    [Fact]
    public void SamplePolicyFileInRepositoryIsValid()
    {
        var path = Path.Combine(RepoRoot(), "installer", "policy.example.json");
        var p = Policy.Parse(File.ReadAllText(path));
        Assert.Empty(p.Warnings);
        Assert.False(p.IsEmpty);
    }

    [Fact]
    public void SettingsFormDisablesLockedControls()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var locked = new HashSet<string>
                {
                    "AutoSwitch", "RussianEnabled", "ExcludedProcesses", "ProcessLanguages", "UpdateFolder", "HotkeyConvertWord"
                };
                var info = SettingsInfo.Empty with { Locked = locked };
                using var form = new SettingsForm(new AppSettings(), russianInstalled: true, info: info);
                Assert.False(Find(form, "Mode").Enabled);
                Assert.True(Find(form, "MinWordLength").Enabled);

                form.Navigate(SettingsForm.PageLanguages);
                Assert.False(Find(form, "RussianEnabled").Enabled);
                Assert.True(((ProcessLanguageCard)Find(form, "ProcessLanguages")).ReadOnly);

                form.Navigate(SettingsForm.PageExclusions);
                Assert.True((bool)Find(form, "ExcludedProcesses").GetType().GetProperty("ReadOnly")!.GetValue(Find(form, "ExcludedProcesses"))!);
                Assert.False((bool)Find(form, "ExcludedWords").GetType().GetProperty("ReadOnly")!.GetValue(Find(form, "ExcludedWords"))!);

                form.Navigate(SettingsForm.PageHotkeys);
                Assert.False(Find(form, "HotkeyConvertWord").Parent!.Enabled);
                Assert.True(Find(form, "HotkeyConvertSelection").Parent!.Enabled);

                form.Navigate(SettingsForm.PageTransfer);
                Assert.False(Find(form, "UpdateFolder").Enabled);
                Assert.True(Find(form, "Export").Enabled);
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw new Xunit.Sdk.XunitException(error.ToString());
    }

    private static Control Find(Control root, string name) =>
        root.Controls.Find(name, searchAllChildren: true).FirstOrDefault()
        ?? throw new InvalidOperationException("немає елемента " + name);

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "KeySwitcher.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("корінь репозиторію не знайдено");
    }

    // ---- Д4: експорт та імпорт ----

    private static AppSettings Rich()
    {
        var s = new AppSettings { HotkeyConvertWord = "Ctrl+Shift+Q", HotkeyTransliterate = "" };
        s.LearnedWords.AddRange(new[] { "ДТЕК", "Кейсі" });
        s.ExcludedWords.Add("ghbdtn");
        s.ExcludedProcesses.Add("devenv.exe");
        s.ProcessLanguages["code.exe"] = "en";
        s.ProcessLanguages["outlook.exe"] = "uk";
        s.Sanitize();
        return s;
    }

    [Fact]
    public void ExportImportRoundTrip()
    {
        var source = Rich();
        var json = SettingsTransfer.Export(source, new[] { "LNTR-free", "Енергоатом" }, "1.6.0");
        var file = SettingsTransfer.Parse(json);
        var (result, summary) = SettingsTransfer.Apply(new AppSettings(), file);

        Assert.True(summary.HasChanges);
        Assert.Null(summary.HotkeyError);
        Assert.Equal(source.ExcludedWords, result.ExcludedWords);
        Assert.Equal(source.ExcludedProcesses, result.ExcludedProcesses);
        Assert.Equal(source.ProcessLanguages.OrderBy(k => k.Key), result.ProcessLanguages.OrderBy(k => k.Key));
        Assert.Equal("Ctrl+Shift+Q", result.HotkeyConvertWord);
        Assert.Equal("None", result.HotkeyTransliterate);
        foreach (var p in SettingsTransfer.HotkeyProperties)
            Assert.Equal(p.GetValue(source), p.GetValue(result));
        // Глосарій чужого комп'ютера стає особистим словником.
        Assert.Contains("дтек", result.LearnedWords);
        Assert.Contains("енергоатом", result.LearnedWords);

        // Повторний імпорт нічого не додає.
        var (_, again) = SettingsTransfer.Apply(result, file);
        Assert.False(again.HasChanges);
    }

    [Fact]
    public void ImportMergesListsAndDoesNotChangeOriginal()
    {
        var mine = new AppSettings();
        mine.ExcludedWords.Add("mine");
        var file = SettingsTransfer.Parse(SettingsTransfer.Export(Rich()));
        var (result, summary) = SettingsTransfer.Apply(mine, file);
        Assert.Equal(new[] { "mine", "ghbdtn" }, result.ExcludedWords);
        Assert.Equal(1, summary.ExcludedWordsAdded);
        Assert.Equal(new[] { "mine" }, mine.ExcludedWords);
    }

    [Fact]
    public void ImportSkipsLockedSettings()
    {
        var file = SettingsTransfer.Parse(SettingsTransfer.Export(Rich()));
        var locked = new HashSet<string> { "ExcludedProcesses", "HotkeyConvertWord" };
        var (result, summary) = SettingsTransfer.Apply(new AppSettings(), file, locked);
        Assert.DoesNotContain("devenv.exe", result.ExcludedProcesses);
        Assert.Equal("Pause", result.HotkeyConvertWord);
        Assert.Equal(new[] { "ExcludedProcesses", "HotkeyConvertWord" }, summary.SkippedLocked.Order());
        Assert.Contains("встановлено адміністратором", SettingsTransfer.Describe(summary));
    }

    [Fact]
    public void ImportWithConflictingHotkeysKeepsOwn()
    {
        var other = new AppSettings { HotkeyConvertSelection = "Pause" }; // збігається з «перетворити слово»
        var file = SettingsTransfer.Parse(SettingsTransfer.Export(other));
        var mine = new AppSettings { HotkeyConvertWord = "F8" };
        var (result, summary) = SettingsTransfer.Apply(mine, file);
        Assert.NotNull(summary.HotkeyError);
        Assert.Equal(0, summary.HotkeysChanged);
        Assert.Equal("F8", result.HotkeyConvertWord);
        Assert.Equal("Shift+Pause", result.HotkeyConvertSelection);
    }

    [Fact]
    public void LocalGlossaryWordsAreNotDuplicated()
    {
        var file = SettingsTransfer.Parse(SettingsTransfer.Export(new AppSettings(), new[] { "ДТЕК" }));
        var local = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "дтек" };
        var (result, _) = SettingsTransfer.Apply(new AppSettings(), file, localGlossary: local);
        Assert.Empty(result.LearnedWords);
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("""{ "AutoSwitch": true }""")]
    [InlineData("""{ "Format": "KeySwitcher.Settings", "FormatVersion": 99 }""")]
    public void ForeignOrBrokenFileIsRejected(string json)
    {
        Assert.Throws<FormatException>(() => SettingsTransfer.Parse(json));
    }

    [Fact]
    public void ExportToFileWritesUtf8WithoutBom()
    {
        var path = Path.Combine(_dir, "export.json");
        SettingsTransfer.ExportToFile(path, Rich(), null, "1.6.0");
        var bytes = File.ReadAllBytes(path);
        Assert.NotEqual(0xEF, bytes[0]);
        Assert.Contains("\"ghbdtn\"", File.ReadAllText(path));
        Assert.Contains("дтек", File.ReadAllText(path)); // кирилиця не екранується
        Assert.False(File.Exists(path + ".tmp"));
    }

    // ---- Г6: оновлення з теки ----

    [Theory]
    [InlineData("1.7.0", "1.7.0.0")]
    [InlineData("v1.7", "1.7.0.0")]
    [InlineData(" 2.0.1-beta ", "2.0.1.0")]
    [InlineData("3", "3.0.0.0")]
    [InlineData("\uFEFF1.6.1", "1.6.1.0")]
    public void VersionsAreParsed(string text, string expected)
    {
        Assert.Equal(Version.Parse(expected), Updates.ParseVersion(text));
    }

    [Theory]
    [InlineData("")]
    [InlineData("версія")]
    [InlineData("..")]
    public void BadVersionsAreRejected(string text)
    {
        Assert.Null(Updates.ParseVersion(text));
    }

    [Theory]
    [InlineData("1.7.0", "1.6.0", true)]
    [InlineData("1.6.0", "1.6.0.0", false)]
    [InlineData("1.6", "1.6.0", false)]
    [InlineData("1.6.0.1", "1.6.0", true)]
    [InlineData("1.10.0", "1.9.9", true)]
    [InlineData("1.5.9", "1.6.0", false)]
    public void VersionComparison(string candidate, string current, bool newer)
    {
        Assert.Equal(newer, Updates.IsNewer(Updates.ParseVersion(candidate)!, Version.Parse(current)));
    }

    private const string Hash = "3f5a0000000000000000000000000000000000000000000000000000000000ab"; // DevSkim: ignore DS173237 - вигадана контрольна сума для тесту

    [Fact]
    public void VersionFileGivesMsiName()
    {
        Assert.Equal(new VersionFileInfo(new Version(1, 7, 0, 0), "KeySwitcher-1.7.0.msi", null), Updates.ParseVersionFile(new[] { "# коментар", "", "1.7.0" }));
        Assert.Equal(new VersionFileInfo(new Version(1, 7, 0, 0), "ks.msi", null), Updates.ParseVersionFile(new[] { "1.7.0", "ks.msi" }));
        Assert.Null(Updates.ParseVersionFile(new[] { "1.7.0", @"..\..\evil.msi" }));
        Assert.Null(Updates.ParseVersionFile(new[] { "1.7.0", @"C:\evil.msi" }));
        Assert.Null(Updates.ParseVersionFile(new[] { "1.7.0", "setup.exe" }));
        Assert.Null(Updates.ParseVersionFile(Array.Empty<string>()));
    }

    [Fact]
    public void VersionFileGivesHashAnywhere()
    {
        var expected = new VersionFileInfo(new Version(1, 8, 0, 0), "ks.msi", Hash);
        Assert.Equal(expected, Updates.ParseVersionFile(new[] { "1.8.0", "ks.msi", "sha256: " + Hash }));
        Assert.Equal(expected, Updates.ParseVersionFile(new[] { "SHA256=" + Hash.ToUpperInvariant(), "1.8.0", "ks.msi" }));
        Assert.Equal(new VersionFileInfo(new Version(1, 8, 0, 0), "KeySwitcher-1.8.0.msi", Hash),
            Updates.ParseVersionFile(new[] { "1.8.0", "sha-256: " + Hash }));
        // Хеш не з 64 hex чи двічі — файл битий.
        Assert.Null(Updates.ParseVersionFile(new[] { "1.8.0", "sha256: abc" }));
        Assert.Null(Updates.ParseVersionFile(new[] { "1.8.0", "sha256: " + Hash, "sha256: " + Hash }));
    }

    [Theory]
    [InlineData("a%PATH%.msi")]
    [InlineData("a&calc.msi")]
    [InlineData("a^b.msi")]
    [InlineData("a!b!.msi")]
    public void MsiNamesWithShellCharactersAreRejected(string name)
    {
        Assert.Null(Updates.ParseVersionFile(new[] { "1.8.0", name, "sha256: " + Hash }));
    }

    [Theory]
    [InlineData(@"\\server\share\KeySwitcher", true)]
    [InlineData(@"C:\Updates", true)]
    [InlineData(@"Updates", false)]
    [InlineData(@"http://server/ks", false)] // DevSkim: ignore DS137138 - тест перевіряє, що адресу http відкинуто
    [InlineData(@"file://server/ks", false)]
    [InlineData(@"C:\%TEMP%", false)]
    [InlineData("", false)]
    public void OnlyLocalOrUncFoldersAreAllowed(string folder, bool allowed)
    {
        Assert.Equal(allowed, Updates.IsAllowedFolder(folder));
    }

    [Fact]
    public void CheckFindsNewerMsiInFolder()
    {
        File.WriteAllText(Path.Combine(_dir, "version.txt"), "1.7.0\nsha256: " + Hash + "\n");
        string? status = null;
        Assert.Null(Updates.Check(_dir, new Version(1, 6, 0), s => status = s)); // MSI ще немає
        Assert.Contains("KeySwitcher-1.7.0.msi", status);

        File.WriteAllText(Path.Combine(_dir, "KeySwitcher-1.7.0.msi"), "msi");
        var update = Updates.Check(_dir, new Version(1, 6, 0));
        Assert.NotNull(update);
        Assert.Equal(new Version(1, 7, 0, 0), update!.Version);
        Assert.Equal(Path.Combine(_dir, "KeySwitcher-1.7.0.msi"), update.MsiPath);
        Assert.Equal(Hash, update.Sha256);

        Assert.Null(Updates.Check(_dir, new Version(1, 7, 0), s => status = s));
        Assert.Contains("найновішу", status);
        Assert.Equal(UpdateCheckOutcome.Failed, Updates.CheckFolder(Path.Combine(_dir, "missing"), new Version(1, 0)).Outcome);
        Assert.Equal(UpdateCheckOutcome.NotConfigured, Updates.CheckFolder("", new Version(1, 0)).Outcome);
    }

    [Fact]
    public void UpdateWithoutHashIsNotOffered()
    {
        File.WriteAllText(Path.Combine(_dir, "version.txt"), "1.7.0\n");
        File.WriteAllText(Path.Combine(_dir, "KeySwitcher-1.7.0.msi"), "msi");
        var result = Updates.CheckFolder(_dir, new Version(1, 6, 0));
        Assert.Equal(UpdateCheckOutcome.Refused, result.Outcome);
        Assert.Null(result.Update);
        Assert.Contains("sha256", result.Status);
    }

    private UpdateInfo WriteMsi(string content, string? hash = null)
    {
        var src = Path.Combine(_dir, "share");
        Directory.CreateDirectory(src);
        var msi = Path.Combine(src, "KeySwitcher 1.8.0.msi");
        File.WriteAllText(msi, content);
        return new UpdateInfo(new Version(1, 8, 0), msi, hash ?? Updates.Sha256Of(msi));
    }

    [Fact]
    public void PrepareInstallCopiesAndVerifiesHash()
    {
        var update = WriteMsi("справжній msi");
        var work = Path.Combine(_dir, "work");
        var copy = Updates.PrepareInstall(update, work, ownExePath: null, _ => false, _ => null);
        Assert.Equal(Path.Combine(work, "KeySwitcher-1.8.0.msi"), copy);
        Assert.Equal("справжній msi", File.ReadAllText(copy));
    }

    [Fact]
    public void PrepareInstallRefusesWrongHashAndRemovesCopy()
    {
        var update = WriteMsi("підмінений msi", hash: Hash);
        var work = Path.Combine(_dir, "work");
        var ex = Assert.Throws<UpdateRefusedException>(() => Updates.PrepareInstall(update, work, null, _ => false, _ => null));
        Assert.Contains("Контрольна сума", ex.Message);
        Assert.Empty(Directory.GetFiles(work));
    }

    [Fact]
    public void PrepareInstallRefusesMissingMsi()
    {
        var update = new UpdateInfo(new Version(1, 8, 0), Path.Combine(_dir, "nope.msi"), Hash);
        Assert.Throws<UpdateRefusedException>(() => Updates.PrepareInstall(update, Path.Combine(_dir, "work"), null, _ => false, _ => null));
    }

    [Fact]
    public void SignedAppRequiresMsiSignedBySamePublisher()
    {
        const string exe = "app.exe", msi = "x.msi";
        // Програма не підписана — достатньо хешу.
        Assert.Null(Updates.SignatureError(msi, exe, _ => false, _ => null));
        Assert.Null(Updates.SignatureError(msi, null, _ => true, _ => "CN=A"));
        // Програма підписана, MSI — ні.
        Assert.NotNull(Updates.SignatureError(msi, exe, p => p == exe, _ => "CN=A"));
        // Обидва підписані, але різними видавцями.
        Assert.Contains("CN=B", Updates.SignatureError(msi, exe, _ => true, p => p == exe ? "CN=A" : "CN=B"));
        // Той самий видавець.
        Assert.Null(Updates.SignatureError(msi, exe, _ => true, _ => "CN=A, O=DTEK"));

        // Справжній підпис з хешем, що не збігся, теж не рятує: хеш перевіряється першим.
        var update = WriteMsi("msi", hash: Hash);
        Assert.Throws<UpdateRefusedException>(() => Updates.PrepareInstall(update, Path.Combine(_dir, "w"), exe, _ => true, _ => "CN=A"));
    }

    [Fact]
    public void AuthenticodeRejectsUnsignedFileAndAcceptsSignedOne()
    {
        var plain = Path.Combine(_dir, "plain.msi");
        File.WriteAllText(plain, "not signed");
        Assert.False(Authenticode.Verify(plain));
        Assert.Null(Authenticode.SignerSubject(plain));

        // dotnet.exe має вбудований підпис Microsoft (тести запускає саме він).
        var dotnet = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");
        if (!File.Exists(dotnet)) return;
        Assert.True(Authenticode.Verify(dotnet));
        Assert.Contains("Microsoft", Authenticode.SignerSubject(dotnet));
    }

    [Fact]
    public void InstallArgumentsRunMsiexecDirectlyWithoutRestart()
    {
        var args = Updates.InstallArguments(@"C:\Users\Іван\AppData\Local\KeySwitcher\update\KeySwitcher-1.8.0.msi", @"C:\log & x.log");
        Assert.Equal(new[] { "/i", @"C:\Users\Іван\AppData\Local\KeySwitcher\update\KeySwitcher-1.8.0.msi", "/passive", "/norestart",
            "KS_RELAUNCH=1", "/l*v", @"C:\log & x.log" }, args);
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(1602, "скасовано")]
    [InlineData(3010, "перезавантажте")]
    [InlineData(1618, "інше встановлення")]
    [InlineData(1603, "1603")]
    public void MsiexecCodesAreExplained(int code, string? expected)
    {
        var text = Updates.DescribeExitCode(code, "install.log");
        if (expected is null) Assert.Null(text);
        else Assert.Contains(expected, text);
    }

    [Fact]
    public void InstalledCopyIsUnderProgramFiles()
    {
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        Assert.True(Updates.IsInstalledCopy(Path.Combine(pf, "KeySwitcher", "KeySwitcher.exe")));
        Assert.False(Updates.IsInstalledCopy(Path.Combine(_dir, "KeySwitcher.exe")));
        Assert.False(Updates.IsInstalledCopy(pf + "Evil\\KeySwitcher.exe"));
        Assert.False(Updates.IsInstalledCopy(null));
    }

    [Fact]
    public void CurrentVersionMatchesAboutPage()
    {
        Assert.Equal(AboutPage.Version, Updates.CurrentVersion.ToString(3));
    }

    // ---- В4: мова для програми ----

    [Fact]
    public void LanguageIsResolvedByProcessName()
    {
        var map = ProcessLanguageMap.Sanitize(new Dictionary<string, string>
        {
            ["Code"] = "en", ["OUTLOOK.EXE"] = "UK", ["bad.exe"] = "de", [""] = "en", ["a/b.exe"] = "en"
        });
        Assert.Equal(2, map.Count);
        Assert.Equal(Lang.En, ProcessLanguageMap.Resolve(map, "code.exe"));
        Assert.Equal(Lang.En, ProcessLanguageMap.Resolve(map, @"C:\Program Files\VS Code\Code.exe"));
        Assert.Equal(Lang.Uk, ProcessLanguageMap.Resolve(map, "outlook"));
        Assert.Null(ProcessLanguageMap.Resolve(map, "notepad.exe"));
        Assert.Null(ProcessLanguageMap.Resolve(map, null));
    }

    [Fact]
    public void SwitchOnlyWhenNeededAndInstalled()
    {
        var map = new Dictionary<string, string> { ["code.exe"] = "en", ["1cv8.exe"] = "ru" };
        Func<Lang, bool> noRussian = l => l != Lang.Ru;
        Assert.Equal(Lang.En, ProcessLanguageMap.Decide(map, "code.exe", Lang.Uk, noRussian));
        Assert.Null(ProcessLanguageMap.Decide(map, "code.exe", Lang.En, noRussian)); // уже англійська
        Assert.Null(ProcessLanguageMap.Decide(map, "1cv8.exe", Lang.Uk, noRussian)); // розкладки немає
        Assert.Null(ProcessLanguageMap.Decide(map, "notepad.exe", Lang.Uk, noRussian));
    }

    [Fact]
    public void ProcessLanguagesSurviveSaveLoadAndClone()
    {
        var store = new SettingsStore(_dir);
        var s = new AppSettings();
        s.ProcessLanguages["code.exe"] = "en";
        store.Save(s);
        var loaded = store.Load();
        Assert.Equal("en", loaded.ProcessLanguages["CODE.EXE"]);
        var copy = loaded.Clone();
        copy.ProcessLanguages["x.exe"] = "uk";
        Assert.False(loaded.ProcessLanguages.ContainsKey("x.exe"));
    }
}
