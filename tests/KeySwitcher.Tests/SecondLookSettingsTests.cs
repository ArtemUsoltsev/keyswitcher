using KeySwitcher.Core;
using KeySwitcher.Settings;

namespace KeySwitcher.Tests;

/// <summary>Налаштування й оточення другого кола ідей (Е1, Е3, Е7–Е10).</summary>
public class SecondLookSettingsTests
{
    [Fact]
    public void NewOptionsHaveSafeDefaults()
    {
        var s = new AppSettings();
        Assert.True(s.FixBeforeEnter);
        Assert.False(s.FixSingleWordBeforeEnter); // єдине слово + Enter — це типовий пароль
        Assert.True(s.BackspaceUndo);
        Assert.True(s.PauseInFullscreen);
        Assert.Equal("Ctrl+Alt+Pause", s.HotkeyConvertPhrase);
        Assert.Null(s.ValidateHotkeys());
    }

    [Fact]
    public void EngineDefaultsMatchSettingsDefaults()
    {
        var s = new AppSettings();
        var o = new EngineOptions();
        Assert.Equal(s.FixBeforeEnter, o.FixBeforeEnter);
        Assert.Equal(s.FixSingleWordBeforeEnter, o.FixSingleWordBeforeEnter);
        Assert.Equal(s.BackspaceUndo, o.BackspaceUndo);
        Assert.Equal(Hotkey.Parse(s.HotkeyConvertPhrase), o.HotkeyConvertPhrase);
    }

    [Fact]
    public void PhraseHotkeyTakesPartInDuplicateCheck()
    {
        var s = new AppSettings { HotkeyConvertPhrase = "Pause" };
        Assert.NotNull(s.ValidateHotkeys());
        Assert.Null(new AppSettings { HotkeyConvertPhrase = "" }.ValidateHotkeys());
    }

    [Fact]
    public void OldSettingsFileKeepsNewDefaults()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ks-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "settings.json");
            File.WriteAllText(file, "{\"AutoSwitch\":false,\"ExcludedProcesses\":[\"code.exe\"]}");
            var s = new SettingsStore(dir).Load();
            Assert.False(s.AutoSwitch);
            Assert.True(s.FixBeforeEnter);
            Assert.False(s.FixSingleWordBeforeEnter);
            Assert.True(s.BackspaceUndo);
            Assert.Equal("Ctrl+Alt+Pause", s.HotkeyConvertPhrase);
            Assert.False(s.DefaultExclusionsApplied);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void DefaultExclusionsAreAddedOnceAndKeepUserEntries()
    {
        var s = new AppSettings();
        s.ExcludedProcesses.Add("code.exe");
        s.ExcludedProcesses.Add("MSTSC.EXE");
        Assert.True(s.ApplyDefaultExclusions());
        Assert.Contains("code.exe", s.ExcludedProcesses);
        Assert.Contains("KeePass.exe", s.ExcludedProcesses);
        Assert.Contains("vmconnect.exe", s.ExcludedProcesses);
        Assert.Single(s.ExcludedProcesses, p => p.Equals("mstsc.exe", StringComparison.OrdinalIgnoreCase));

        // Користувач прибрав програму — вона не повертається.
        s.ExcludedProcesses.Remove("KeePass.exe");
        Assert.False(s.ApplyDefaultExclusions());
        Assert.DoesNotContain("KeePass.exe", s.ExcludedProcesses);
    }

    [Fact]
    public void DefaultExclusionsSurviveSaveAndLoad()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ks-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new SettingsStore(dir);
            var s = new AppSettings();
            s.ApplyDefaultExclusions();
            s.ExcludedProcesses.Remove("mstsc.exe");
            store.Save(s);
            var loaded = store.Load();
            Assert.True(loaded.DefaultExclusionsApplied);
            Assert.False(loaded.ApplyDefaultExclusions());
            Assert.DoesNotContain("mstsc.exe", loaded.ExcludedProcesses);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Theory]
    [InlineData(1, false, false)] // QUNS_NOT_PRESENT
    [InlineData(2, true, false)] // QUNS_BUSY: вікно на весь екран — лише автоматика
    [InlineData(3, true, true)] // QUNS_RUNNING_D3D_FULL_SCREEN: гра — повна пауза
    [InlineData(4, true, true)] // QUNS_PRESENTATION_MODE
    [InlineData(5, false, false)] // QUNS_ACCEPTS_NOTIFICATIONS
    [InlineData(6, false, false)] // QUNS_QUIET_TIME
    [InlineData(7, false, false)] // QUNS_APP
    public void FullscreenStates(int state, bool fullscreen, bool fullPause)
    {
        Assert.Equal(fullscreen, KeySwitcherHost.IsFullscreenState(state));
        Assert.Equal(fullPause, KeySwitcherHost.IsFullPauseState(state));
    }

    [Theory]
    [InlineData("WINWORD.EXE", true)]
    [InlineData("code.exe", true)]
    [InlineData("explorer.exe", false)]
    [InlineData("KeySwitcher.exe", false)]
    [InlineData("keyswitcher.EXE", false)]
    [InlineData("ShellExperienceHost.exe", false)]
    [InlineData("?", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void TrayOffersOnlyRealPrograms(string? process, bool expected)
    {
        Assert.Equal(expected, TrayApplication.IsExcludableProcess(process, "KeySwitcher.exe"));
    }

    [Fact]
    public void TrayItemTextNamesTheProgram()
    {
        Assert.Equal("Не виправляти в «WINWORD»", TrayApplication.ExcludeItemText("WINWORD.EXE"));
        Assert.True(TrayApplication.ExcludeItemText(new string('a', 80) + ".exe").Length < 50);
    }
}
