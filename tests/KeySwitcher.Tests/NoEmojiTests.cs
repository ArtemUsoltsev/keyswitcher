using System.Text;

namespace KeySwitcher.Tests;

public class NoEmojiTests
{
    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "KeySwitcher.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("не знайдено KeySwitcher.slnx");
    }

    private static bool IsEmoji(int cp) => cp is >= 0x1F300 and <= 0x1FAFF or >= 0x2600 and <= 0x27BF;

    [Fact]
    public void SourceHasNoEmoji()
    {
        var src = Path.Combine(FindRoot(), "src");
        var files = Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                        && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .ToList();
        Assert.NotEmpty(files);
        var found = new List<string>();
        foreach (var file in files)
        {
            var text = File.ReadAllText(file, Encoding.UTF8);
            for (int i = 0; i < text.Length; i++)
            {
                int cp;
                if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    cp = char.ConvertToUtf32(text[i], text[i + 1]);
                    i++;
                }
                else cp = text[i];
                if (IsEmoji(cp)) found.Add($"{Path.GetFileName(file)}: U+{cp:X4}");
            }
        }
        Assert.True(found.Count == 0, string.Join("\n", found));
    }

    [Fact]
    public void DetectorOfEmojiWorks()
    {
        Assert.True(IsEmoji(0x1F600));
        Assert.True(IsEmoji(0x2705));
        Assert.False(IsEmoji(0x2014)); // тире
        Assert.False(IsEmoji(0x2192)); // стрілка
    }
}
