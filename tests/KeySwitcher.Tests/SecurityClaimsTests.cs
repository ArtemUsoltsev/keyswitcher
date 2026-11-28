using System.Text;
using System.Text.RegularExpressions;
using KeySwitcher.Core;
using KeySwitcher.Infrastructure;
using KeySwitcher.Settings;

namespace KeySwitcher.Tests;

/// <summary>
/// Твердження з SECURITY.md, закріплені тестами: якщо код перестає їм відповідати, тест падає,
/// і документ треба оновити разом із кодом.
/// </summary>
public class SecurityClaimsTests
{
    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "KeySwitcher.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("не знайдено KeySwitcher.slnx");
    }

    private static string Src => Path.Combine(FindRoot(), "src", "KeySwitcher");

    private static IEnumerable<string> SourceFiles() =>
        Directory.GetFiles(Src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                        && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar));

    /// <summary>Файли (без шляху), де трапляється вираз; коментарі `//` не рахуються.</summary>
    private static SortedSet<string> FilesWith(string pattern)
    {
        var regex = new Regex(pattern, RegexOptions.Compiled);
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in SourceFiles())
            foreach (var line in File.ReadLines(file, Encoding.UTF8))
            {
                var code = line.TrimStart();
                if (code.StartsWith("//", StringComparison.Ordinal)) continue;
                if (regex.IsMatch(code)) found.Add(Path.GetFileName(file));
            }
        return found;
    }

    [Fact]
    public void ProgramHasNoNetworkCode()
    {
        var found = FilesWith(@"\bSystem\.Net\b|\bHttpClient\b|\bWebClient\b|\bWebRequest\b|\bSocket\b|\bTcpClient\b|\bTcpListener\b|\bUdpClient\b|\bDns\.|\bNamedPipe|\bWebSocket|\bSmtpClient\b|\bFtpWebRequest\b");
        Assert.True(found.Count == 0, "мережевий код: " + string.Join(", ", found));
    }

    [Fact]
    public void WebLinksAreOnlyOnAboutPage()
    {
        // Адреса в лапках — це посилання, яке відкриє браузер; у коментарях і довідці вони не рахуються.
        var found = FilesWith(@"""https?://");
        Assert.Equal(new[] { "AboutPage.cs" }, found);
    }

    [Fact]
    public void FilesAreDeletedOnlyByUpdates()
    {
        var found = FilesWith(@"\bFile\.Delete\b|\bDirectory\.Delete\b|\.Delete\(\s*(true|false)?\s*\)|\bDeleteFile\b|\bMoveFileEx\b|\bSHFileOperation\b");
        Assert.Equal(new[] { "Updates.cs" }, found);
    }

    [Fact]
    public void ProcessesAreStartedOnlyInKnownPlaces()
    {
        var found = FilesWith(@"\bProcess\.Start\b|\bShellExecute(Ex)?\(|\bCreateProcess\w*\(|\bWinExec\b");
        Assert.Equal(new[] { "AboutPage.cs", "Program.cs", "TrayApplication.cs", "Updates.cs", "UserGuide.cs" }, found);
    }

    [Fact]
    public void RegistryIsUsedOnlyForAutostartAndTheme()
    {
        var found = FilesWith(@"\bRegistry\.|\bRegistryKey\b");
        Assert.Equal(new[] { "Autostart.cs", "Theme.cs" }, found);
    }

    [Fact]
    public void NoCodeInjectionOrForeignMemoryAccess()
    {
        var found = FilesWith(@"\bWriteProcessMemory\b|\bReadProcessMemory\b|\bCreateRemoteThread\w*\b|\bVirtualAllocEx\b|\bQueueUserAPC\b|\bNtCreateThreadEx\b|\bSetThreadContext\b|\bLoadLibrary\w*\b|\bAssembly\.Load\w*\(|\bAssemblyLoadContext\b|\bCSharpScript\b");
        Assert.True(found.Count == 0, "впровадження чи завантаження коду: " + string.Join(", ", found));
    }

    [Fact]
    public void NativeLibrariesAreOnlySystemOnes()
    {
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "user32.dll", "kernel32.dll", "oleacc.dll", "ole32.dll", "shell32.dll", "shcore.dll", "dwmapi.dll", "wintrust.dll"
        };
        var import = new Regex(@"(DllImport|LibraryImport)\(\s*""(?<dll>[^""]+)""", RegexOptions.Compiled);
        var other = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        int count = 0;
        foreach (var file in SourceFiles())
            foreach (Match m in import.Matches(File.ReadAllText(file, Encoding.UTF8)))
            {
                count++;
                if (!allowed.Contains(m.Groups["dll"].Value)) other.Add(m.Groups["dll"].Value);
            }
        Assert.True(count > 0);
        Assert.True(other.Count == 0, "інші бібліотеки: " + string.Join(", ", other));
    }

    [Fact]
    public void NativeLibrariesAreLoadedOnlyFromSystem32()
    {
        // Бібліотека з іменем системної, підкладена поруч з exe, не завантажиться.
        var attribute = typeof(KeySwitcher.Native.Win32).Assembly
            .GetCustomAttributes(typeof(System.Runtime.InteropServices.DefaultDllImportSearchPathsAttribute), false)
            .Cast<System.Runtime.InteropServices.DefaultDllImportSearchPathsAttribute>().Single();
        Assert.Equal(System.Runtime.InteropServices.DllImportSearchPath.System32, attribute.Paths);
    }

    [Fact]
    public void SecurityAnalyzersAreEnabledInTheBuild()
    {
        var csproj = File.ReadAllText(Path.Combine(Src, "KeySwitcher.csproj"), Encoding.UTF8);
        Assert.Contains("<AnalysisModeSecurity>All</AnalysisModeSecurity>", csproj);
    }

    [Fact]
    public void ProcessesAreOpenedOnlyToReadTheirName()
    {
        // Єдиний виклик OpenProcess — з найменшим правом доступу.
        var win32 = File.ReadAllText(Path.Combine(Src, "Native", "Win32.cs"), Encoding.UTF8);
        var calls = Regex.Matches(win32, @"(?<!extern nint )\bOpenProcess\((?<access>[^,]+),");
        Assert.Single(calls);
        Assert.Equal("PROCESS_QUERY_LIMITED_INFORMATION", calls[0].Groups["access"].Value.Trim());
        Assert.Equal(new[] { "Win32.cs" }, FilesWith(@"\bOpenProcess\("));
    }

    [Fact]
    public void ProgramHasNoThirdPartyPackages()
    {
        var csproj = File.ReadAllText(Path.Combine(Src, "KeySwitcher.csproj"), Encoding.UTF8);
        Assert.DoesNotContain("PackageReference", csproj);
        Assert.DoesNotContain("<Reference ", csproj);
    }

    [Fact]
    public void ManifestAsksForNoElevation()
    {
        var manifest = File.ReadAllText(Path.Combine(Src, "app.manifest"), Encoding.UTF8);
        Assert.Contains(@"level=""asInvoker""", manifest);
        Assert.Contains(@"uiAccess=""false""", manifest);
    }

    [Fact]
    public void SupportReportHasNoWordsOrSnippets()
    {
        var settings = new AppSettings
        {
            LearnedWords = { "таємнеслово", "ДТЕК" },
            ExcludedWords = { "невиправляй" },
            ExcludedProcesses = { "keepass.exe" },
            UpdateFolder = @"\\server\share"
        };
        settings.ProcessLanguages["cmd.exe"] = "en";
        var stats = new Stats { CorrectedWords = 42 };
        stats.Record(new EngineDecision(DecisionReason.Dictionary, Lang.En, Lang.Uk));
        var recent = new[] { new DecisionEntry(new DateTime(2026, 11, 11, 10, 0, 0), "notepad.exe", new EngineDecision(DecisionReason.PasswordField)) };
        var input = new SupportReportInput("1.2.3+abc", @"C:\Users\ivan\Apps\KeySwitcher.exe", settings, new[] { "RussianEnabled" },
            stats, recent, new[] { "en", "uk" }, GlossaryCount: 7, SnippetCount: 3,
            LogTail: new[] { @"2026-11-11 10:00:00.000 INFO старт C:\Users\ivan\AppData" });

        var report = SupportReport.Build(input, new DateTime(2026, 11, 11, 12, 30, 0), userProfile: @"C:\Users\ivan");

        Assert.DoesNotContain("таємнеслово", report);
        Assert.DoesNotContain("ДТЕК", report);
        Assert.DoesNotContain("невиправляй", report);
        Assert.DoesNotContain("ivan", report);
        Assert.Contains("%USERPROFILE%", report);
        Assert.Contains("version: 1.2.3+abc", report);
        Assert.Contains("LearnedWords: 2 items", report);
        Assert.Contains("ExcludedWords: 1 items", report);
        Assert.Contains("ExcludedProcesses: keepass.exe", report);
        Assert.Contains("ProcessLanguages: cmd.exe=en", report);
        Assert.Contains("glossary_words: 7", report);
        Assert.Contains("snippets: 3", report);
        Assert.Contains("locked_by_policy: RussianEnabled", report);
        Assert.Contains("corrected_words: 42", report);
        Assert.Contains("Dictionary: made 1, undone 0", report);
        Assert.Contains("10:00:00 notepad.exe PasswordField", report);
        Assert.Contains("layouts: en, uk", report);
    }

    [Fact]
    public void SupportReportShowsOnlyCountsForEveryWordList()
    {
        // Кожен список рядків у налаштуваннях, крім імен програм, потрапляє у звіт лише кількістю —
        // і новий, доданий пізніше, теж.
        var settings = new AppSettings();
        const string marker = "маркерслово";
        foreach (var p in typeof(AppSettings).GetProperties().Where(p => p.PropertyType == typeof(List<string>)))
            ((List<string>)p.GetValue(settings)!).Add(marker);
        var lines = SupportReport.SettingsLines(settings).ToList();
        var leaked = lines.Where(l => l.Contains(marker)).ToList();
        Assert.Equal(new[] { "ExcludedProcesses: " + marker }, leaked);
    }

    [Theory]
    [InlineData(0, false, false)]
    [InlineData(59_999, false, false)]
    [InlineData(60_000, false, true)]
    [InlineData(60_000, true, false)]
    [InlineData(599_999, true, false)]
    [InlineData(600_000, true, true)]
    public void RestartAfterCrashOnlyWhenTheProgramHadTimeToWork(long uptimeMs, bool startedAfterCrash, bool expected) =>
        Assert.Equal(expected, Program.ShouldRestartAfterCrash(uptimeMs, startedAfterCrash));
}
