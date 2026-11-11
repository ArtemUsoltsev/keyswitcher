using System.Reflection;
using System.Text.RegularExpressions;
using KeySwitcher.Infrastructure;

namespace KeySwitcher.Tests;

/// <summary>Повна інструкція: обидві мови вбудовані, однакові розділи, без емоджі, промпт для Copilot на місці.</summary>
public class UserGuideTests
{
    private static string Guide(bool english)
    {
        using var stream = typeof(UserGuide).Assembly.GetManifestResourceStream(UserGuide.ResourceName(english));
        Assert.NotNull(stream);
        using var reader = new StreamReader(stream!);
        return reader.ReadToEnd();
    }

    private static string[] Ids(string html) =>
        Regex.Matches(html, "id=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToArray();

    [Fact]
    public void BothLanguagesHaveTheSameSections()
    {
        var uk = Ids(Guide(false));
        Assert.Contains("copilot", uk);
        Assert.Contains("storage", uk);
        Assert.Equal(uk, Ids(Guide(true)));
    }

    [Fact]
    public void EveryLinkPointsToASection()
    {
        foreach (var english in new[] { false, true })
        {
            var html = Guide(english);
            var ids = Ids(html).ToHashSet();
            foreach (Match m in Regex.Matches(html, "href=\"#([^\"]+)\""))
                Assert.Contains(m.Groups[1].Value, ids);
        }
    }

    [Fact]
    public void GuideHasNoEmojiAndNoExternalResources()
    {
        foreach (var english in new[] { false, true })
        {
            var html = Guide(english);
            Assert.DoesNotMatch(@"[☀-➿]|\uD83C|\uD83D|\uD83E", html);
            Assert.DoesNotMatch("(src|href)=\"https?://", html);
        }
    }

    [Fact]
    public void GuideMentionsNewSettingButtons()
    {
        Assert.Contains("Вставити список", Guide(false));
        Assert.Contains(Loc.Table.TryGetValue("Вставити список", out var en) ? en : "Paste list", Guide(true));
    }
}
