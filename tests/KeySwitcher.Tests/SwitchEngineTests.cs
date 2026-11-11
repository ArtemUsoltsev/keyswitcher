using KeySwitcher.Core;

namespace KeySwitcher.Tests;

public class SwitchEngineTests
{
    private sealed class FakeContext : IEngineContext
    {
        public long NowMs { get; set; } = 1000;
        public nint ForegroundWindow { get; set; } = 42;
        public Lang? CurrentLanguage { get; set; } = Lang.En;
        public bool IsAutoSuppressed { get; set; }
    }

    private readonly FakeContext _ctx = new();
    private readonly EngineOptions _options = new();
    private readonly SwitchEngine _engine;

    public SwitchEngineTests()
    {
        var conv = new Converter(FakeLayouts.All);
        var det = new Detector(conv, _options, TestData.Models);
        _engine = new SwitchEngine(conv, det, _options, _ctx);
    }

    private List<EngineCommand> Tap(int vk, bool extended = false)
    {
        var list = new List<EngineCommand>();
        list.AddRange(_engine.OnKeyDown(vk, extended).Commands);
        _ctx.NowMs += 10;
        list.AddRange(_engine.OnKeyUp(vk, extended).Commands);
        _ctx.NowMs += 10;
        return list;
    }

    private List<EngineCommand> Type(string enKeys)
    {
        var list = new List<EngineCommand>();
        foreach (var k in FakeLayouts.KeysFromEn(enKeys))
        {
            if (k.Shift) _engine.OnKeyDown(VirtualKeys.LShift);
            list.AddRange(Tap(k.Vk));
            if (k.Shift) _engine.OnKeyUp(VirtualKeys.LShift);
        }
        return list;
    }

    private (bool Swallowed, List<EngineCommand> Commands) Space()
    {
        var down = _engine.OnKeyDown(VirtualKeys.Space);
        var up = _engine.OnKeyUp(VirtualKeys.Space);
        return (down.Swallow, down.Commands.Concat(up.Commands).ToList());
    }

    private static ReplaceCommand Single(IEnumerable<EngineCommand> commands) =>
        Assert.Single(commands.OfType<ReplaceCommand>());

    [Fact]
    public void AutoCorrectsOnSpaceAndSwallowsIt()
    {
        Assert.Empty(Type("ghbdsn"));
        var (swallowed, commands) = Space();
        Assert.True(swallowed);
        var r = Single(commands);
        Assert.Equal(6, r.Backspaces);
        Assert.Equal("привіт ", r.Text);
        Assert.Equal(Lang.Uk, r.SwitchTo);
        Assert.Equal(ReplaceKind.Auto, r.Kind);
    }

    [Fact]
    public void PauseAfterAutoCorrectionUndoesAndAddsException()
    {
        Type("ghbdsn");
        Space();
        var down = _engine.OnKeyDown(VirtualKeys.Pause);
        Assert.True(down.Swallow);
        Assert.True(_engine.OnKeyUp(VirtualKeys.Pause).Swallow);
        var r = Single(down.Commands);
        Assert.Equal(7, r.Backspaces);
        Assert.Equal("ghbdsn ", r.Text);
        Assert.Equal(Lang.En, r.SwitchTo);
        Assert.Equal(ReplaceKind.Undo, r.Kind);
        Assert.Contains("ghbdsn", _options.ExcludedWords);
        Assert.Contains(down.Commands, c => c is AddExcludedWordCommand { Word: "ghbdsn" });
    }

    [Fact]
    public void BackspaceRemovesKeystroke()
    {
        Type("hel");
        Tap(VirtualKeys.Back);
        Assert.Equal(2, _engine.BufferKeys.Count);
        Type("lo");
        // Послідовність h e l, Backspace, l o дає "helo", не "hello".
        Assert.Equal("helo", Converter.Render(_engine.BufferKeys, FakeLayouts.English));
        var (swallowed, commands) = Space();
        Assert.False(swallowed);
        Assert.Empty(commands);
    }

    [Fact]
    public void MouseClickResetsBuffer()
    {
        Type("ntcn");
        _engine.OnMouseClick();
        var (swallowed, commands) = Space();
        Assert.False(swallowed);
        Assert.Empty(commands);
    }

    [Fact]
    public void ExcludedProcessDoesNothing()
    {
        _ctx.IsAutoSuppressed = true;
        Type("yt");
        var (swallowed, commands) = Space();
        Assert.False(swallowed);
        Assert.Empty(commands);
    }

    [Fact]
    public void PauseConvertsBufferAndCycles()
    {
        Type("ntcn");
        var r1 = Single(Tap(VirtualKeys.Pause));
        Assert.Equal(4, r1.Backspaces);
        Assert.Equal("тест", r1.Text);
        Assert.Equal(Lang.Uk, r1.SwitchTo);

        var r2 = Single(Tap(VirtualKeys.Pause));
        Assert.Equal(4, r2.Backspaces);
        Assert.Equal("ntcn", r2.Text);
        Assert.Equal(Lang.En, r2.SwitchTo);
    }

    [Fact]
    public void CtrlPauseArrivesAsCancelAndTogglesAuto()
    {
        _engine.OnKeyDown(VirtualKeys.LControl);
        var r = _engine.OnKeyDown(VirtualKeys.Cancel, extended: true);
        Assert.True(r.Swallow);
        Assert.IsType<ToggleAutoCommand>(Assert.Single(r.Commands));
        _engine.OnKeyUp(VirtualKeys.Cancel, true);
        _engine.OnKeyUp(VirtualKeys.LControl);
    }

    [Fact]
    public void ShiftPauseRequestsSelectionConversion()
    {
        _engine.OnKeyDown(VirtualKeys.LShift);
        var r = _engine.OnKeyDown(VirtualKeys.Pause);
        Assert.True(r.Swallow);
        Assert.IsType<ConvertSelectionCommand>(Assert.Single(r.Commands));
    }

    private List<EngineCommand> DoubleShift(int intervalMs)
    {
        var list = new List<EngineCommand>();
        list.AddRange(_engine.OnKeyDown(VirtualKeys.LShift).Commands);
        _ctx.NowMs += 50;
        list.AddRange(_engine.OnKeyUp(VirtualKeys.LShift).Commands);
        _ctx.NowMs += intervalMs - 50;
        list.AddRange(_engine.OnKeyDown(VirtualKeys.RShift).Commands);
        _ctx.NowMs += 50;
        list.AddRange(_engine.OnKeyUp(VirtualKeys.RShift).Commands);
        return list;
    }

    [Fact]
    public void DoubleShift200msConverts()
    {
        Type("ntcn");
        var r = Single(DoubleShift(200));
        Assert.Equal("тест", r.Text);
        Assert.Equal(Lang.Uk, r.SwitchTo);
    }

    [Fact]
    public void DoubleShift600msDoesNothing()
    {
        Type("ntcn");
        Assert.Empty(DoubleShift(600));
    }

    [Fact]
    public void ShiftLetterShiftDoesNothing()
    {
        Type("ntcn");
        var list = new List<EngineCommand>();
        list.AddRange(_engine.OnKeyDown(VirtualKeys.LShift).Commands);
        list.AddRange(_engine.OnKeyUp(VirtualKeys.LShift).Commands);
        list.AddRange(Tap('A'));
        list.AddRange(_engine.OnKeyDown(VirtualKeys.LShift).Commands);
        list.AddRange(_engine.OnKeyUp(VirtualKeys.LShift).Commands);
        Assert.Empty(list);
    }

    [Fact]
    public void ShiftHeldTooLongDoesNotCount()
    {
        Type("ntcn");
        _engine.OnKeyDown(VirtualKeys.LShift);
        _ctx.NowMs += 350;
        _engine.OnKeyUp(VirtualKeys.LShift);
        _ctx.NowMs += 20;
        _engine.OnKeyDown(VirtualKeys.LShift);
        _ctx.NowMs += 20;
        Assert.Empty(_engine.OnKeyUp(VirtualKeys.LShift).Commands);
    }

    [Fact]
    public void ShiftAutoRepeatIsNotSecondPress()
    {
        Type("ntcn");
        _engine.OnKeyDown(VirtualKeys.LShift);
        _ctx.NowMs += 30;
        _engine.OnKeyDown(VirtualKeys.LShift); // автоповтор
        _ctx.NowMs += 30;
        Assert.Empty(_engine.OnKeyUp(VirtualKeys.LShift).Commands);
    }

    [Fact]
    public void ManualConvertOfLastWordAfterSpace()
    {
        _options.AutoSwitch = false;
        Type("ntcn");
        Space();
        var r = Single(Tap(VirtualKeys.Pause));
        Assert.Equal(5, r.Backspaces);
        Assert.Equal("тест ", r.Text);
    }

    [Fact]
    public void ForegroundChangeResetsBuffer()
    {
        Type("ghb");
        _ctx.ForegroundWindow = 99;
        Type("dsn");
        Assert.Equal(3, _engine.BufferKeys.Count);
    }

    [Fact]
    public void CtrlShortcutResetsBuffer()
    {
        Type("ghbdsn");
        _engine.OnKeyDown(VirtualKeys.LControl);
        Tap('C');
        _engine.OnKeyUp(VirtualKeys.LControl);
        Assert.True(_engine.IsBufferEmpty);
    }

    [Fact]
    public void UnsupportedLayoutDoesNothing()
    {
        _ctx.CurrentLanguage = null;
        Type("ghbdsn");
        Assert.True(_engine.IsBufferEmpty);
        Assert.Empty(Space().Commands);
    }

    [Fact]
    public void RightCtrlAloneConverts()
    {
        _options.HotkeyConvertWord = Hotkey.Parse("Right Ctrl");
        Type("ntcn");
        var down = _engine.OnKeyDown(VirtualKeys.RControl);
        Assert.False(down.Swallow);
        var up = _engine.OnKeyUp(VirtualKeys.RControl);
        Assert.False(up.Swallow);
        Assert.Equal("тест", Single(up.Commands).Text);
    }
}

public class SwitchEngineManualTests
{
    private sealed class Ctx : IEngineContext
    {
        public long NowMs { get; set; } = 1000;
        public nint ForegroundWindow => 1;
        public Lang? CurrentLanguage { get; set; } = Lang.En;
        public bool IsAutoSuppressed => false;
    }

    [Fact]
    public void ManualConvertKeepsSeveralSpaces()
    {
        var options = new EngineOptions { AutoSwitch = false };
        var conv = new Converter(FakeLayouts.All);
        var engine = new SwitchEngine(conv, new Detector(conv, options, TestData.Models), options, new Ctx());
        foreach (var k in FakeLayouts.KeysFromEn("ntcn")) { engine.OnKeyDown(k.Vk); engine.OnKeyUp(k.Vk); }
        engine.OnKeyDown(VirtualKeys.Space); engine.OnKeyUp(VirtualKeys.Space);
        engine.OnKeyDown(VirtualKeys.Space); engine.OnKeyUp(VirtualKeys.Space);
        var r = Assert.IsType<ReplaceCommand>(Assert.Single(engine.OnKeyDown(VirtualKeys.Pause).Commands));
        Assert.Equal(6, r.Backspaces);
        Assert.Equal("тест  ", r.Text);
    }

    [Fact]
    public void ShiftF12HotkeyConverts()
    {
        var options = new EngineOptions { HotkeyConvertWord = Hotkey.Parse("Shift+F12") };
        var conv = new Converter(FakeLayouts.All);
        var engine = new SwitchEngine(conv, new Detector(conv, options, TestData.Models), options, new Ctx());
        foreach (var k in FakeLayouts.KeysFromEn("ntcn")) { engine.OnKeyDown(k.Vk); engine.OnKeyUp(k.Vk); }
        Assert.Empty(engine.OnKeyDown(VirtualKeys.F12).Commands); // без Shift: не гаряча клавіша, F12 скидає буфер
        engine.OnKeyUp(VirtualKeys.F12);
        foreach (var k in FakeLayouts.KeysFromEn("ntcn")) { engine.OnKeyDown(k.Vk); engine.OnKeyUp(k.Vk); }
        engine.OnKeyDown(VirtualKeys.LShift);
        var r = engine.OnKeyDown(VirtualKeys.F12);
        Assert.True(r.Swallow);
        Assert.Equal("тест", Assert.IsType<ReplaceCommand>(Assert.Single(r.Commands)).Text);
    }

    [Fact]
    public void CustomCtrlShiftCombinationConvertsSelection()
    {
        var options = new EngineOptions { HotkeyConvertSelection = Hotkey.Parse("Ctrl+Shift+Q") };
        var conv = new Converter(FakeLayouts.All);
        var engine = new SwitchEngine(conv, new Detector(conv, options, TestData.Models), options, new Ctx());
        engine.OnKeyDown(VirtualKeys.LControl);
        engine.OnKeyDown(VirtualKeys.LShift);
        var r = engine.OnKeyDown(VirtualKeys.A + ('Q' - 'A'));
        Assert.True(r.Swallow);
        Assert.IsType<ConvertSelectionCommand>(Assert.Single(r.Commands));
        Assert.True(engine.OnKeyUp(VirtualKeys.A + ('Q' - 'A')).Swallow);
    }

    [Fact]
    public void ManualModeConvertsOnlyByHotkey()
    {
        var options = new EngineOptions { AutoSwitch = false };
        var conv = new Converter(FakeLayouts.All);
        var engine = new SwitchEngine(conv, new Detector(conv, options, TestData.Models), options, new Ctx());
        foreach (var k in FakeLayouts.KeysFromEn("ghbdsn")) { engine.OnKeyDown(k.Vk); engine.OnKeyUp(k.Vk); }
        var space = engine.OnKeyDown(VirtualKeys.Space);
        Assert.False(space.Swallow);
        Assert.Empty(space.Commands);
        engine.OnKeyUp(VirtualKeys.Space);
        var r = Assert.IsType<ReplaceCommand>(Assert.Single(engine.OnKeyDown(VirtualKeys.Pause).Commands));
        Assert.Equal("привіт ", r.Text);
        Assert.Equal(ReplaceKind.Manual, r.Kind);
    }

    [Fact]
    public void SuspendedHotkeysPassThrough()
    {
        var options = new EngineOptions { HotkeysSuspended = true };
        var conv = new Converter(FakeLayouts.All);
        var engine = new SwitchEngine(conv, new Detector(conv, options, TestData.Models), options, new Ctx());
        var r = engine.OnKeyDown(VirtualKeys.Pause);
        Assert.False(r.Swallow);
        Assert.Empty(r.Commands);
        options.HotkeysSuspended = false;
        engine.OnKeyUp(VirtualKeys.Pause);
        Assert.True(engine.OnKeyDown(VirtualKeys.Pause).Swallow);
    }

    [Fact]
    public void ModelsNotLoadedMeansNoAutoButManualWorks()
    {
        var options = new EngineOptions();
        var conv = new Converter(FakeLayouts.All);
        var engine = new SwitchEngine(conv, new Detector(conv, options), options, new Ctx());
        foreach (var k in FakeLayouts.KeysFromEn("ghbdsn")) { engine.OnKeyDown(k.Vk); engine.OnKeyUp(k.Vk); }
        Assert.False(engine.OnKeyDown(VirtualKeys.Space).Swallow);
        engine.OnKeyUp(VirtualKeys.Space);
        var r = Assert.IsType<ReplaceCommand>(Assert.Single(engine.OnKeyDown(VirtualKeys.Pause).Commands));
        Assert.Equal("привіт ", r.Text);
    }
}
