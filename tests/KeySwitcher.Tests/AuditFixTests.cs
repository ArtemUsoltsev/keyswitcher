using KeySwitcher.Core;
using KeySwitcher.Settings;

namespace KeySwitcher.Tests;

/// <summary>Регресійні тести на знахідки аудиту 2026-11-09 (AUDIT.md, A-01…A-21).</summary>
public class AuditFixTests
{
    private sealed class Ctx : IEngineContext
    {
        public long NowMs { get; set; } = 1000;
        public nint ForegroundWindow => 7;
        public Lang? CurrentLanguage => Lang.En;
        public bool IsAutoSuppressed => false;

        /// <summary>Фізично натиснуті клавіші; null — стан невідомий (як без Win32).</summary>
        public HashSet<int>? Down { get; set; } = new();

        public bool? IsKeyDown(int vk) => Down?.Contains(vk);
    }

    private readonly Ctx _ctx = new();
    private readonly EngineOptions _options = new();
    private readonly SwitchEngine _engine;

    public AuditFixTests()
    {
        var conv = new Converter(FakeLayouts.All);
        var det = new Detector(conv, _options, TestData.Models);
        _engine = new SwitchEngine(conv, det, _options, _ctx);
    }

    private void Press(int vk)
    {
        _engine.OnKeyDown(vk);
        _ctx.Down?.Add(vk);
        _ctx.NowMs += 10;
    }

    private void Release(int vk)
    {
        _engine.OnKeyUp(vk);
        _ctx.Down?.Remove(vk);
        _ctx.NowMs += 10;
    }

    private void Type(string enKeys)
    {
        foreach (var k in FakeLayouts.KeysFromEn(enKeys))
        {
            Press(k.Vk);
            Release(k.Vk);
        }
    }

    private ReplaceCommand? SpaceReplace()
    {
        var down = _engine.OnKeyDown(VirtualKeys.Space);
        _engine.OnKeyUp(VirtualKeys.Space);
        return down.Commands.OfType<ReplaceCommand>().SingleOrDefault();
    }

    // A-01: keyup модифікатора загубився (Win+L, вікно адміністратора) — стан відновлюється сам.
    [Theory]
    [InlineData(VirtualKeys.LWin)]
    [InlineData(VirtualKeys.LControl)]
    [InlineData(VirtualKeys.RMenu)]
    public void LostModifierKeyUpIsResynced(int modifier)
    {
        Press(modifier);
        _ctx.Down!.Remove(modifier); // відпустили, але хук цього не побачив
        Type("ghbdsn");
        Assert.False(_engine.Modifiers.AnyModifier);
        Assert.Equal("привіт ", SpaceReplace()?.Text);
    }

    [Fact]
    public void HeldModifierIsNotDroppedByResync()
    {
        Press(VirtualKeys.LControl);
        Press(VirtualKeys.A);
        Assert.True(_engine.Modifiers.Ctrl);
    }

    [Fact]
    public void UnknownPhysicalStateKeepsTrackedState()
    {
        _ctx.Down = null;
        Press(VirtualKeys.LShift);
        Press(VirtualKeys.A);
        Assert.True(_engine.Modifiers.Shift);
    }

    [Fact]
    public void ResetInputStateClearsEverything()
    {
        Press(VirtualKeys.LControl);
        Type("ntcn");
        _engine.ResetInputState();
        Assert.False(_engine.Modifiers.AnyModifier);
        Assert.True(_engine.IsBufferEmpty);
        Assert.Null(_engine.LastWord);
    }

    // A-03: утримана гаряча клавіша (автоповтор) виконує дію лише раз, але поглинається вся.
    [Fact]
    public void HotkeyAutoRepeatRunsActionOnce()
    {
        Press(VirtualKeys.LControl);
        var first = _engine.OnKeyDown(VirtualKeys.Cancel, extended: true);
        Assert.True(first.Swallow);
        Assert.Single(first.Commands.OfType<ToggleAutoCommand>());
        for (int i = 0; i < 20; i++)
        {
            var repeat = _engine.OnKeyDown(VirtualKeys.Cancel, extended: true);
            Assert.True(repeat.Swallow);
            Assert.Empty(repeat.Commands);
        }
        Assert.True(_engine.OnKeyUp(VirtualKeys.Cancel, extended: true).Swallow);
        Release(VirtualKeys.LControl);

        // Наступне натискання знову працює.
        Press(VirtualKeys.LControl);
        Assert.Single(_engine.OnKeyDown(VirtualKeys.Cancel, extended: true).Commands.OfType<ToggleAutoCommand>());
    }

    [Fact]
    public void PauseAutoRepeatDoesNotCycleLanguages()
    {
        Type("ntcn");
        var first = _engine.OnKeyDown(VirtualKeys.Pause);
        Assert.Single(first.Commands.OfType<ReplaceCommand>());
        Assert.Empty(_engine.OnKeyDown(VirtualKeys.Pause).Commands);
        Assert.Empty(_engine.OnKeyDown(VirtualKeys.Pause).Commands);
    }

    // A-10: Right Ctrl + коліщатко (масштаб) і довге утримання Right Ctrl — не «окреме натискання».
    [Fact]
    public void RightCtrlWithWheelDoesNothing()
    {
        _options.HotkeyToggleAuto = Hotkey.RightCtrlAlone;
        Press(VirtualKeys.RControl);
        _engine.OnMouseWheel();
        Assert.Empty(_engine.OnKeyUp(VirtualKeys.RControl).Commands);
    }

    [Fact]
    public void RightCtrlHeldLongDoesNothing()
    {
        _options.HotkeyToggleAuto = Hotkey.RightCtrlAlone;
        Press(VirtualKeys.RControl);
        _ctx.NowMs += SwitchEngine.RightCtrlMaxHoldMs + 100;
        Assert.Empty(_engine.OnKeyUp(VirtualKeys.RControl).Commands);
    }

    [Fact]
    public void RightCtrlQuickTapStillWorks()
    {
        _options.HotkeyToggleAuto = Hotkey.RightCtrlAlone;
        Press(VirtualKeys.RControl);
        Assert.Single(_engine.OnKeyUp(VirtualKeys.RControl).Commands.OfType<ToggleAutoCommand>());
    }

    // A-11: винятки нормалізуються так само, як слова в детекторі.
    [Theory]
    [InlineData("М’ята", "м'ята")]
    [InlineData("ok!", "ok")]
    [InlineData("  Привет ", "привет")]
    [InlineData("мʼята", "м'ята")]
    [InlineData("123", "123")]
    public void ExclusionWordsAreNormalized(string input, string expected) =>
        Assert.Equal(expected, TextNormalizer.NormalizeExclusion(input));

    // A-13: будь-яка англійська розкладка, а не лише США.
    [Theory]
    [InlineData(0x0409, Lang.En)]
    [InlineData(0x0809, Lang.En)]
    [InlineData(0x1009, Lang.En)]
    [InlineData(0x0422, Lang.Uk)]
    [InlineData(0x0419, Lang.Ru)]
    [InlineData(0x0819, Lang.Ru)]
    public void LanguageByPrimaryLangId(int langId, Lang expected) =>
        Assert.Equal(expected, LangExtensions.FromLangId(langId));

    [Fact]
    public void OtherLanguagesAreIgnored() => Assert.Null(LangExtensions.FromLangId(0x0407));

    // A-20: автозапуск рахується увімкненим лише для поточного шляху до exe.
    [Theory]
    [InlineData("\"C:\\Apps\\KeySwitcher.exe\"", "\"C:\\Apps\\KeySwitcher.exe\"", true)]
    [InlineData("C:\\apps\\keyswitcher.exe", "\"C:\\Apps\\KeySwitcher.exe\"", true)]
    [InlineData("\"C:\\Old\\KeySwitcher.exe\"", "\"C:\\Apps\\KeySwitcher.exe\"", false)]
    public void AutostartMatchesOnlySamePath(string registered, string command, bool expected) =>
        Assert.Equal(expected, Autostart.Matches(registered, command));
}

public class SettingsStoreLockTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "KeySwitcherTests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    // A-14: заблокований файл не валить старт і не перейменовується.
    [Fact]
    public void LockedFileGivesDefaultsAndIsKept()
    {
        var store = new SettingsStore(_dir);
        store.Save(new AppSettings { MinWordLength = 4 });
        AppSettings loaded;
        using (new FileStream(store.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            loaded = store.Load();
        Assert.Equal(2, loaded.MinWordLength);
        Assert.True(File.Exists(store.FilePath));
        Assert.False(File.Exists(store.BrokenPath));
        Assert.Equal(4, store.Load().MinWordLength);
    }

    [Fact]
    public void DuplicateHotkeysAreRejected()
    {
        var s = new AppSettings { HotkeyConvertWord = "Ctrl+Shift+Q", HotkeyConvertSelection = "Ctrl+Shift+Q" };
        Assert.NotNull(s.ValidateHotkeys());
        s.HotkeyConvertSelection = "Shift+Pause";
        Assert.Null(s.ValidateHotkeys());
    }
}
