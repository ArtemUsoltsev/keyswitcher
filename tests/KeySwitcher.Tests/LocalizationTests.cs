using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using KeySwitcher.Infrastructure;

namespace KeySwitcher.Tests;

/// <summary>Г7: англійський інтерфейс — кожен текст L("…") має переклад, а тексти інтерфейсу не лишились без L.</summary>
public class LocalizationTests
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

    /// <summary>Файли, де українські рядки — дані чи журнал, а не інтерфейс.</summary>
    private static readonly string[] NotUi =
    {
        "Abbreviations.cs", "Acronyms.cs", "WordForms.cs", "TextTransforms.cs", "TextNormalizer.cs",
        "SelfTestRunner.cs", "Log.cs", "Loc.cs", "LanguageModel.cs", "Detector.cs", "SwitchEngine.cs"
    };

    private static readonly Regex Literal = new(@"(?<prefix>\$?@?)""(?<text>(?:[^""\\]|\\.)*)""", RegexOptions.Compiled);
    private static readonly Regex Cyrillic = new(@"[Ѐ-ӿ]", RegexOptions.Compiled);
    private static readonly Regex LCall = new(@"\bL\(\s*""(?<text>(?:[^""\\]|\\.)*)""", RegexOptions.Compiled);

    private static string Unescape(string s) => Regex.Unescape(s);

    [Fact]
    public void EveryLocalizedTextHasEnglish()
    {
        var missing = new List<string>();
        foreach (var file in SourceFiles().Where(f => Path.GetFileName(f) != "Loc.cs"))
            foreach (Match m in LCall.Matches(File.ReadAllText(file, Encoding.UTF8)))
            {
                var text = Unescape(m.Groups["text"].Value);
                if (!Loc.Table.ContainsKey(text)) missing.Add($"{Path.GetFileName(file)}: {text}");
            }
        Assert.True(missing.Count == 0, "Без перекладу:\n" + string.Join("\n", missing.Distinct()));
    }

    [Fact]
    public void EnglishTextsHaveNoCyrillicAndKeepPlaceholders()
    {
        var bad = new List<string>();
        foreach (var (uk, en) in Loc.Table)
        {
            if (Cyrillic.IsMatch(en)) bad.Add("кирилиця: " + en);
            var ph = new Regex(@"\{\d+[^}]*\}");
            var a = ph.Matches(uk).Select(m => m.Value).Order();
            var b = ph.Matches(en).Select(m => m.Value).Order();
            if (!a.SequenceEqual(b)) bad.Add("підстановки: " + uk + " / " + en);
        }
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Fact]
    public void UiTextsGoThroughL()
    {
        var raw = new List<string>();
        foreach (var file in SourceFiles())
        {
            if (NotUi.Contains(Path.GetFileName(file))) continue;
            var lines = File.ReadAllLines(file, Encoding.UTF8);
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                var trimmed = line.TrimStart();
                if (trimmed.StartsWith("//") || trimmed.StartsWith("///") || trimmed.StartsWith("*")) continue;
                // «// журнал» — текст лише для журналу; «// без перекладу» — свідомо українською (назва мови,
                // українські форми множини в гілці лише для української).
                if (line.Contains("Log.") || line.TrimEnd().EndsWith("// журнал") || line.TrimEnd().EndsWith("// без перекладу")) continue;
                foreach (Match m in Literal.Matches(line))
                {
                    if (!Cyrillic.IsMatch(m.Groups["text"].Value)) continue;
                    var before = line[..m.Index].TrimEnd();
                    if (before.EndsWith("L(") || before.EndsWith("L(@")) continue;
                    // Коментар у кінці рядка.
                    int comment = line.IndexOf("//", StringComparison.Ordinal);
                    if (comment >= 0 && comment < m.Index) continue;
                    raw.Add($"{Path.GetFileName(file)}:{i + 1}: {m.Value}");
                }
            }
        }
        Assert.True(raw.Count == 0, "Український текст без L():\n" + string.Join("\n", raw));
    }

    [Theory]
    [InlineData("auto", "uk-UA", "uk")]
    [InlineData("auto", "ru-RU", "uk")]
    [InlineData("auto", "en-US", "en")]
    [InlineData("auto", "de-DE", "en")]
    [InlineData("en", "uk-UA", "en")]
    [InlineData("uk", "en-US", "uk")]
    public void LanguageIsResolved(string setting, string culture, string expected)
    {
        Assert.Equal(expected, Loc.Resolve(setting, new CultureInfo(culture)));
    }

    [Fact]
    public void UnescapeHandlesNewLines()
    {
        Assert.Equal("a\nb\tc\\", Loc.Unescape(@"a\nb\tc\\"));
    }
}
