using KeySwitcher.Core;

namespace KeySwitcher.Tests;

/// <summary>Функції v1.3 («другий погляд»): знаки біля слова, Enter і Tab, Backspace-скасування, фраза.</summary>
public class SecondLookTests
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
    private readonly Detector _detector;
    private readonly SwitchEngine _engine;

    public SecondLookTests()
    {
        var conv = new Converter(FakeLayouts.All);
        _detector = new Detector(conv, _options, TestData.Models);
        _engine = new SwitchEngine(conv, _detector, _options, _ctx);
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

    private List<EngineCommand> Space() => Tap(VirtualKeys.Space);

    private List<EngineCommand> PhraseHotkey()
    {
        _engine.OnKeyDown(VirtualKeys.LControl);
        _engine.OnKeyDown(VirtualKeys.LMenu);
        var down = _engine.OnKeyDown(VirtualKeys.Cancel, extended: true); // Ctrl+Pause приходить як VK_CANCEL
        _engine.OnKeyUp(VirtualKeys.Cancel, extended: true);
        _engine.OnKeyUp(VirtualKeys.LMenu);
        _engine.OnKeyUp(VirtualKeys.LControl);
        Assert.True(down.Swallow);
        return down.Commands.ToList();
    }

    private static ReplaceCommand Single(IEnumerable<EngineCommand> commands) =>
        Assert.Single(commands.OfType<ReplaceCommand>());

    // ---- Е2: знаки цифрового ряду на краях слова ----

    [Theory]
    [InlineData("ghbdsn!")]
    [InlineData("ghbdsn!!")]
    [InlineData("(ghbdsn)")]
    [InlineData("ghbdsn&")] // Shift+7 в українській — знак питання
    [InlineData("ghbdsn$")] // Shift+4 — крапка з комою
    [InlineData("@ghbdsn@")] // Shift+2 — лапки
    public void WordWithMarksAroundIsRecognised(string typed)
    {
        Assert.Equal(Lang.Uk, _detector.Decide(FakeLayouts.KeysFromEn(typed), Lang.En));
    }

    [Theory]
    [InlineData("ghbdsn#")] // № — не розділовий знак
    [InlineData("ghbdsn1")] // цифра без Shift
    [InlineData("gh!bdsn")] // знак усередині слова
    [InlineData("gh1bdsn")]
    [InlineData("!ghbdsn")] // знак оклику перед словом не ставлять
    [InlineData("hello!")]  // справжнє слово мови набору
    [InlineData("!!!")]
    public void SuspiciousMarksLeaveWordAlone(string typed)
    {
        Assert.Null(_detector.Decide(FakeLayouts.KeysFromEn(typed), Lang.En));
    }

    [Fact]
    public void MarksWorkFromCyrillicToo()
    {
        Assert.Equal(Lang.En, _detector.Decide(FakeLayouts.KeysFrom(FakeLayouts.Ukrainian, "руддщ!"), Lang.Uk));
        // Shift+4 в англійській — знак долара: схоже на код, не чіпаємо.
        Assert.Null(_detector.Decide(FakeLayouts.KeysFrom(FakeLayouts.Ukrainian, "руддщ;"), Lang.Uk));
    }

    [Fact]
    public void MarkIsTypedInTargetLanguage()
    {
        Type("ghbdsn&");
        var r = Single(Space());
        Assert.Equal(7, r.Backspaces);
        Assert.Equal("привіт? ", r.Text);
    }

    // ---- Е1: Enter і Tab ----

    [Theory]
    [InlineData(VirtualKeys.Return)]
    [InlineData(VirtualKeys.Tab)]
    public void LastWordOfMessageIsFixedBeforeEnterAndTab(int vk)
    {
        Type("hello");
        Space();
        Type("ghbdsn");
        var down = _engine.OnKeyDown(vk);
        Assert.True(down.Swallow);
        var r = Single(down.Commands);
        Assert.Equal(6, r.Backspaces);
        Assert.Equal("привіт", r.Text); // без пробілу
        Assert.Equal(Lang.Uk, r.SwitchTo);
        Assert.Equal(vk, r.ReplayVk);
        // Відпускання не поглинається рушієм: клавішу відтворює хост, і повторне натискання проходить.
        Assert.False(_engine.OnKeyUp(vk).Swallow);
        var replayed = _engine.OnKeyDown(vk);
        Assert.False(replayed.Swallow);
        Assert.Empty(replayed.Commands);
    }

    [Theory]
    [InlineData(VirtualKeys.Return)]
    [InlineData(VirtualKeys.Tab)]
    public void SingleWordBeforeEnterIsNeverTouchedByDefault(int vk)
    {
        // Пароль чи логін: одне слово й Enter. Навіть якщо воно схоже на слово в іншій розкладці.
        Type("ghbdsn");
        var down = _engine.OnKeyDown(vk);
        Assert.False(down.Swallow);
        Assert.Empty(down.Commands);
    }

    [Fact]
    public void SingleWordBeforeEnterIsFixedOnlyWhenAllowed()
    {
        _options.FixSingleWordBeforeEnter = true;
        Type("ghbdsn");
        var down = _engine.OnKeyDown(VirtualKeys.Return);
        Assert.True(down.Swallow);
        Assert.Equal("привіт", Single(down.Commands).Text);
    }

    [Fact]
    public void EnterDoesNothingInPasswordFieldEvenWhenAllowed()
    {
        _options.FixSingleWordBeforeEnter = true;
        _ctx.IsAutoSuppressed = true;
        Type("hello");
        Space();
        Type("ghbdsn");
        var down = _engine.OnKeyDown(VirtualKeys.Return);
        Assert.False(down.Swallow);
        Assert.Empty(down.Commands);
    }

    [Fact]
    public void EnterFixCanBeSwitchedOff()
    {
        _options.FixBeforeEnter = false;
        Type("hello");
        Space();
        Type("ghbdsn");
        Assert.Empty(_engine.OnKeyDown(VirtualKeys.Return).Commands);
    }

    [Fact]
    public void EnterDoesNothingInManualMode()
    {
        _options.AutoSwitch = false;
        Type("hello");
        Space();
        Type("ghbdsn");
        Assert.Empty(_engine.OnKeyDown(VirtualKeys.Return).Commands);
    }

    [Fact]
    public void EnterStartsNewContext()
    {
        Type("hello");
        Space();
        Type("hello");
        Tap(VirtualKeys.Return);
        // Після Enter нове поле: перше слово знову «єдине».
        Type("ghbdsn");
        Assert.Empty(_engine.OnKeyDown(VirtualKeys.Return).Commands);
    }

    [Fact]
    public void CorrectLastWordPassesEnterThrough()
    {
        Type("hello");
        Space();
        Type("world");
        var down = _engine.OnKeyDown(VirtualKeys.Return);
        Assert.False(down.Swallow);
        Assert.Empty(down.Commands);
    }

    // ---- Е10: Backspace одразу після автовиправлення ----

    [Fact]
    public void BackspaceRightAfterCorrectionRestoresTypedWord()
    {
        Type("ghbdsn");
        Space();
        var down = _engine.OnKeyDown(VirtualKeys.Back);
        Assert.True(down.Swallow);
        Assert.True(_engine.OnKeyUp(VirtualKeys.Back).Swallow);
        var r = Single(down.Commands);
        Assert.Equal(7, r.Backspaces);
        Assert.Equal("ghbdsn ", r.Text);
        Assert.Equal(Lang.En, r.SwitchTo);
        Assert.Equal(ReplaceKind.Undo, r.Kind);
        // На відміну від гарячої клавіші, слово не йде у винятки.
        Assert.Empty(down.Commands.OfType<AddExcludedWordCommand>());
        Assert.DoesNotContain("ghbdsn", _options.ExcludedWords);

        // Наступний Backspace стирає як звичайно.
        var second = _engine.OnKeyDown(VirtualKeys.Back);
        Assert.False(second.Swallow);
        Assert.Empty(second.Commands);
    }

    [Fact]
    public void BackspaceLaterJustDeletes()
    {
        Type("ghbdsn");
        Space();
        _ctx.NowMs += SwitchEngine.BackspaceUndoWindowMs + 100;
        var down = _engine.OnKeyDown(VirtualKeys.Back);
        Assert.False(down.Swallow);
        Assert.Empty(down.Commands);
    }

    [Fact]
    public void BackspaceUndoCanBeSwitchedOff()
    {
        _options.BackspaceUndo = false;
        Type("ghbdsn");
        Space();
        Assert.False(_engine.OnKeyDown(VirtualKeys.Back).Swallow);
    }

    [Fact]
    public void BackspaceAfterUncorrectedWordJustDeletes()
    {
        Type("hello");
        Space();
        Assert.False(_engine.OnKeyDown(VirtualKeys.Back).Swallow);
    }

    // ---- Е3: уся фраза ----

    [Fact]
    public void PhraseHotkeyConvertsAllWordsTypedInWrongLayout()
    {
        _options.AutoSwitch = false;
        Type("ghbdsn");
        Space();
        Type("cdsn");
        var r = Single(PhraseHotkey());
        Assert.Equal(11, r.Backspaces);
        Assert.Equal("привіт світ", r.Text);
        Assert.Equal(Lang.Uk, r.SwitchTo);
        Assert.Equal(ReplaceKind.Manual, r.Kind);
    }

    [Fact]
    public void PhraseKeepsTrailingSpace()
    {
        _options.AutoSwitch = false;
        Type("ghbdsn");
        Space();
        Type("cdsn");
        Space();
        var r = Single(PhraseHotkey());
        Assert.Equal(12, r.Backspaces);
        Assert.Equal("привіт світ ", r.Text);
    }

    [Fact]
    public void PhraseStopsAtRealWordOfTypingLanguage()
    {
        _options.AutoSwitch = false;
        Type("hello");
        Space();
        Type("ghbdsn");
        Space();
        Type("cdsn");
        var r = Single(PhraseHotkey());
        Assert.Equal(11, r.Backspaces);
        Assert.Equal("привіт світ", r.Text);
    }

    [Fact]
    public void RepeatedPhraseHotkeyCyclesSameWords()
    {
        _options.AutoSwitch = false;
        _options.RussianEnabled = false;
        Type("hello");
        Space();
        Type("ghbdsn");
        Space();
        Type("cdsn");
        PhraseHotkey();
        _ctx.CurrentLanguage = Lang.Uk;
        var back = Single(PhraseHotkey());
        Assert.Equal(11, back.Backspaces);
        Assert.Equal("ghbdsn cdsn", back.Text);
        Assert.Equal(Lang.En, back.SwitchTo);
    }

    [Fact]
    public void PhraseDoesNotCrossEnterOrWindow()
    {
        _options.AutoSwitch = false;
        Type("ghbdsn");
        Tap(VirtualKeys.Return);
        Type("cdsn");
        var r = Single(PhraseHotkey());
        Assert.Equal(4, r.Backspaces);

        Type("ghbdsn");
        Space();
        _ctx.ForegroundWindow = 77;
        Assert.Empty(PhraseHotkey());
    }

    [Fact]
    public void PhraseHistoryIsBounded()
    {
        _options.AutoSwitch = false;
        for (int i = 0; i < SwitchEngine.PhraseMaxWords + 20; i++)
        {
            Type("hello");
            Space();
        }
        Assert.True(_engine.PhraseWordCount <= SwitchEngine.PhraseMaxWords);
    }

    [Fact]
    public void PhraseAfterAutoCorrectionTakesWholeLine()
    {
        // Автомат виправив обидва слова, а людина хотіла саме латиницю: одна клавіша повертає все.
        Type("ghbdsn");
        Space();
        _ctx.CurrentLanguage = Lang.Uk;
        Type("cdsn");
        Space();
        var r = Single(PhraseHotkey());
        Assert.Equal(12, r.Backspaces);
        Assert.Equal("ghbdsn cdsn ", r.Text);
        Assert.Equal(Lang.En, r.SwitchTo);
    }
}
