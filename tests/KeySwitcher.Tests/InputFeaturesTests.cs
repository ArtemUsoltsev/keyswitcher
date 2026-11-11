using System.Text;
using KeySwitcher.Core;
using KeySwitcher.Settings;
using KeySwitcher.UI;

namespace KeySwitcher.Tests;

/// <summary>Функції набору: А4 (дві великі), А6 (підказка), Б3 (буфер), В3 (CapsLock), Д3 (сповіщення).</summary>
public class InputFeaturesTests
{
    private sealed class Ctx : IEngineContext
    {
        public long NowMs { get; set; } = 1000;
        public nint ForegroundWindow { get; set; } = 7;
        public Lang? CurrentLanguage { get; set; } = Lang.En;
        public bool IsAutoSuppressed { get; set; }
    }

    /// <summary>Друкує натискання, виконує заміни над текстом і перемикає розкладку, як хост.</summary>
    private sealed class Typist
    {
        public readonly Ctx Ctx = new();
        public readonly EngineOptions Options = new();
        public readonly SwitchEngine Engine;
        public readonly StringBuilder Text = new();
        public readonly List<EngineCommand> Commands = new();
        private readonly Converter _conv = new(FakeLayouts.All);

        public Typist(Lang start, Action<EngineOptions>? setup = null)
        {
            setup?.Invoke(Options);
            Ctx.CurrentLanguage = start;
            Engine = new SwitchEngine(_conv, new Detector(_conv, Options, TestData.Models), Options, Ctx);
        }

        public IEnumerable<ReplaceCommand> Replaces => Commands.OfType<ReplaceCommand>();
        public string? Suggested => Commands.OfType<ShowSuggestionCommand>().LastOrDefault()?.Text;
        public int Hidden => Commands.OfType<HideSuggestionCommand>().Count();

        private void Apply(EngineResult r)
        {
            foreach (var c in r.Commands)
            {
                Commands.Add(c);
                if (c is ReplaceCommand rc)
                {
                    Text.Length = Math.Max(0, Text.Length - rc.Backspaces);
                    Text.Append(rc.Text);
                    Ctx.CurrentLanguage = rc.SwitchTo;
                }
                else if (c is SwitchLayoutCommand sw) Ctx.CurrentLanguage = sw.Lang;
            }
        }

        /// <summary>Натиснути клавішу; true — її поглинуто.</summary>
        public bool Press(KeyStroke k, char? literal)
        {
            if (k.Shift) Engine.OnKeyDown(VirtualKeys.LShift);
            var down = Engine.OnKeyDown(k.Vk);
            if (!down.Swallow)
            {
                if (literal is char ch) Text.Append(ch);
                else if (k.Vk == VirtualKeys.Back) Text.Length = Math.Max(0, Text.Length - 1);
                else if (k.Vk != VirtualKeys.Capital) Text.Append(_conv.Render(new[] { k with { Caps = Engine.Modifiers.Caps } }, Ctx.CurrentLanguage!.Value));
            }
            Apply(down);
            var up = Engine.OnKeyUp(k.Vk);
            Apply(up);
            if (k.Shift) Engine.OnKeyUp(VirtualKeys.LShift);
            Ctx.NowMs += 150;
            return down.Swallow;
        }

        public Typist Type(string enKeys) => TypeAs(Lang.En, enKeys);

        public Typist TypeAs(Lang lang, string text)
        {
            foreach (char ch in text)
            {
                if (ch == ' ') Press(new KeyStroke(VirtualKeys.Space, false, false), ' ');
                else Press(FakeLayouts.KeysFrom(FakeLayouts.For(lang), ch.ToString())[0], null);
            }
            return this;
        }

        public bool Tab() => Press(new KeyStroke(VirtualKeys.Tab, false, false), '\t');
        public bool Enter() => Press(new KeyStroke(VirtualKeys.Return, false, false), '\n');
        public bool Backspace() => Press(new KeyStroke(VirtualKeys.Back, false, false), null);
        public bool CapsLock(bool shift = false) => Press(new KeyStroke(VirtualKeys.Capital, shift, false), null);

        public Typist Wait(int ms)
        {
            Ctx.NowMs += ms;
            return this;
        }

        public override string ToString() => Text.ToString();
    }

    // ---- А4: дві великі на початку слова ----

    [Fact]
    public void TwoCapitalsAreFixed()
    {
        var t = new Typist(Lang.Uk).TypeAs(Lang.Uk, "ПРивіт ");
        Assert.Equal("Привіт ", t.ToString());
        Assert.Equal(ReplaceKind.Auto, t.Replaces.Single().Kind);
    }

    [Theory]
    [InlineData("THe ", "The ")]
    [InlineData("HEllo ", "Hello ")]
    public void TwoCapitalsInEnglish(string typed, string expected)
    {
        Assert.Equal(expected, new Typist(Lang.En).Type(typed).ToString());
    }

    [Fact]
    public void TwoCapitalsInWrongLayoutAreFixedTogether()
    {
        var t = new Typist(Lang.En).Type("GHbdsn ");
        Assert.Equal("Привіт ", t.ToString());
        Assert.Equal(Lang.Uk, t.Ctx.CurrentLanguage);
    }

    [Theory]
    [InlineData("IT ")]        // два символи — абревіатура
    [InlineData("PDF ")]
    [InlineData("PDFs ")]      // три великі
    [InlineData("iPhone ")]
    [InlineData("IPhone ")]    // IP — абревіатура зі списку
    [InlineData("IDs ")]
    [InlineData("TVs ")]
    [InlineData("HeLlo ")]     // велика не лише на початку
    [InlineData("Hello ")]
    public void TwoCapitalsLeaveOtherWordsAlone(string typed)
    {
        var t = new Typist(Lang.En).Type(typed);
        Assert.Equal(typed, t.ToString());
        Assert.Empty(t.Replaces);
    }

    [Fact]
    public void TwoCapitalsAcronymInCyrillicIsKept()
    {
        var t = new Typist(Lang.Uk).TypeAs(Lang.Uk, "ПКшка ");
        Assert.Equal("ПКшка ", t.ToString());
    }

    [Fact]
    public void TwoCapitalsCanBeTurnedOff()
    {
        var t = new Typist(Lang.Uk, o => o.FixTwoCapitals = false).TypeAs(Lang.Uk, "ПРивіт ");
        Assert.Equal("ПРивіт ", t.ToString());
    }

    [Fact]
    public void TwoCapitalsFixIsUndoneByBackspace()
    {
        var t = new Typist(Lang.Uk).TypeAs(Lang.Uk, "ПРивіт ");
        Assert.True(t.Backspace());
        Assert.Equal("ПРивіт ", t.ToString());
        Assert.Empty(t.Options.ExcludedWords); // мова та сама — у винятки не потрапляє
    }

    [Fact]
    public void TwoCapitalsIsNotDoneInManualMode()
    {
        var t = new Typist(Lang.Uk, o => o.AutoSwitch = false).TypeAs(Lang.Uk, "ПРивіт ");
        Assert.Equal("ПРивіт ", t.ToString());
    }

    // ---- А6: режим підказки ----

    private static Typist Suggesting(Lang start = Lang.En) => new(start, o => o.SuggestOnly = true);

    [Fact]
    public void SuggestionIsShownInsteadOfReplace()
    {
        var t = Suggesting().Type("ghbdsn ");
        Assert.Equal("ghbdsn ", t.ToString());
        Assert.Empty(t.Replaces);
        Assert.Equal("привіт", t.Suggested);
        Assert.True(t.Engine.HasSuggestion);
        Assert.Equal(Lang.En, t.Ctx.CurrentLanguage);
    }

    [Fact]
    public void TabAcceptsSuggestion()
    {
        var t = Suggesting().Type("ghbdsn ");
        Assert.True(t.Tab());
        Assert.Equal("привіт ", t.ToString());
        Assert.Equal(Lang.Uk, t.Ctx.CurrentLanguage);
        Assert.Equal(1, t.Hidden);
        Assert.False(t.Engine.HasSuggestion);
        // Далі набір іде вже українською, і підказок немає.
        t.TypeAs(Lang.Uk, "світ ");
        Assert.Equal("привіт світ ", t.ToString());
    }

    [Fact]
    public void AcceptedSuggestionCanBeUndoneByBackspace()
    {
        var t = Suggesting().Type("ghbdsn ");
        t.Tab();
        Assert.True(t.Backspace());
        Assert.Equal("ghbdsn ", t.ToString());
    }

    [Fact]
    public void OtherKeyHidesSuggestionAndTabIsNotSwallowed()
    {
        var t = Suggesting().Type("ghbdsn ").Type("a");
        Assert.Equal(1, t.Hidden);
        Assert.False(t.Engine.HasSuggestion);
        Assert.False(t.Tab());
        Assert.Equal("ghbdsn a\t", t.ToString());
    }

    [Fact]
    public void SuggestionExpiresAfterThreeSeconds()
    {
        var t = Suggesting().Type("ghbdsn ").Wait(SwitchEngine.SuggestionMs + 100);
        Assert.False(t.Tab());
        Assert.Equal("ghbdsn \t", t.ToString());
        Assert.Equal(1, t.Hidden);
    }

    [Fact]
    public void TabWithoutSuggestionIsNotSwallowed()
    {
        var t = Suggesting().Type("hello ");
        Assert.Null(t.Suggested);
        Assert.False(t.Tab());
        Assert.Equal("hello \t", t.ToString());
    }

    [Fact]
    public void CancelledSuggestionLeavesTab()
    {
        var t = Suggesting().Type("ghbdsn ");
        Assert.True(t.Engine.CancelSuggestion()); // плашку не вдалося показати
        Assert.False(t.Tab());
    }

    [Fact]
    public void ShiftTabDoesNotAccept()
    {
        var t = Suggesting().Type("ghbdsn ");
        Assert.False(t.Press(new KeyStroke(VirtualKeys.Tab, true, false), '\t'));
        Assert.Equal("ghbdsn \t", t.ToString());
    }

    [Fact]
    public void ClickHidesSuggestion()
    {
        var t = Suggesting().Type("ghbdsn ");
        var r = t.Engine.OnMouseClick();
        Assert.Contains(r.Commands, c => c is HideSuggestionCommand);
        Assert.False(t.Engine.HasSuggestion);
    }

    [Fact]
    public void SuggestionCoversPrecedingWords()
    {
        var t = Suggesting().Type("z yt pyf./ ");
        Assert.Equal("я не знаю.", t.Suggested);
        Assert.True(t.Tab());
        Assert.Equal("я не знаю. ", t.ToString());
    }

    [Fact]
    public void RejectedSuggestionKeepsPhraseForHotkey()
    {
        // Підказку відхилено: фраза лишається, і її можна перетворити гарячою клавішею.
        var t = Suggesting().Type("z yt pyf./ ").Type("a");
        Assert.Equal(3, t.Engine.PhraseWordCount); // z, yt, pyf./ (а «a» — у буфері)
    }

    [Fact]
    public void SuggestModeDoesNotFixBeforeEnter()
    {
        var t = Suggesting().Type("hello ghbdsn");
        Assert.False(t.Enter());
        Assert.Equal("hello ghbdsn\n", t.ToString());
    }

    [Fact]
    public void SuggestionFixesCaseToo()
    {
        var t = new Typist(Lang.Uk, o => o.SuggestOnly = true).TypeAs(Lang.Uk, "ПРивіт ");
        Assert.Equal("Привіт", t.Suggested);
        Assert.Equal("ПРивіт ", t.ToString());
        Assert.True(t.Tab());
        Assert.Equal("Привіт ", t.ToString());
    }

    [Fact]
    public void ManualModeShowsNoSuggestion()
    {
        var t = new Typist(Lang.En, o => { o.SuggestOnly = true; o.AutoSwitch = false; }).Type("ghbdsn ");
        Assert.Null(t.Suggested);
    }

    // ---- Б3: буфер обміну ----

    [Fact]
    public void ClipboardHotkeyIsOffByDefault()
    {
        Assert.True(new EngineOptions().HotkeyConvertClipboard.IsNone);
        Assert.Equal("None", new AppSettings().HotkeyConvertClipboard);
    }

    [Fact]
    public void ClipboardHotkeyIsSwallowedAndCommanded()
    {
        var t = new Typist(Lang.En, o => o.HotkeyConvertClipboard = Hotkey.Parse("Ctrl+Shift+V"));
        t.Engine.OnKeyDown(VirtualKeys.LControl);
        t.Engine.OnKeyDown(VirtualKeys.LShift);
        var r = t.Engine.OnKeyDown(0x56);
        Assert.True(r.Swallow);
        Assert.IsType<ConvertClipboardCommand>(Assert.Single(r.Commands));
        Assert.True(t.Engine.OnKeyUp(0x56).Swallow);
    }

    [Fact]
    public void ClipboardHotkeyTakesPartInDuplicateCheck()
    {
        Assert.NotNull(new AppSettings { HotkeyConvertClipboard = "Pause" }.ValidateHotkeys());
        Assert.Null(new AppSettings { HotkeyConvertClipboard = "Ctrl+Shift+V" }.ValidateHotkeys());
    }

    // ---- В3: CapsLock перемикає мову ----

    [Fact]
    public void CapsLockSwitchesLayoutWhenEnabled()
    {
        var t = new Typist(Lang.En, o => o.CapsLockSwitchesLayout = true);
        Assert.True(t.CapsLock());
        Assert.Equal(Lang.Uk, t.Ctx.CurrentLanguage);
        Assert.False(t.Engine.Modifiers.Caps);
        Assert.True(t.CapsLock());
        Assert.Equal(Lang.En, t.Ctx.CurrentLanguage);
    }

    [Fact]
    public void CapsLockCyclesThroughRussianWhenEnabled()
    {
        var t = new Typist(Lang.Uk, o => { o.CapsLockSwitchesLayout = true; o.RussianEnabled = true; });
        t.CapsLock();
        Assert.Equal(Lang.Ru, t.Ctx.CurrentLanguage);
        t.CapsLock();
        Assert.Equal(Lang.En, t.Ctx.CurrentLanguage);
    }

    [Fact]
    public void CapsLockAutoRepeatSwitchesOnce()
    {
        var t = new Typist(Lang.En, o => o.CapsLockSwitchesLayout = true);
        var first = t.Engine.OnKeyDown(VirtualKeys.Capital);
        var repeat = t.Engine.OnKeyDown(VirtualKeys.Capital);
        Assert.Single(first.Commands);
        Assert.True(repeat.Swallow);
        Assert.Empty(repeat.Commands);
        Assert.True(t.Engine.OnKeyUp(VirtualKeys.Capital).Swallow);
    }

    [Fact]
    public void ShiftCapsLockIsOrdinaryCapsLock()
    {
        var t = new Typist(Lang.En, o => o.CapsLockSwitchesLayout = true);
        Assert.False(t.CapsLock(shift: true));
        Assert.True(t.Engine.Modifiers.Caps);
        Assert.Equal(Lang.En, t.Ctx.CurrentLanguage);
    }

    [Fact]
    public void CapsLockIsOrdinaryWhenOptionIsOff()
    {
        var t = new Typist(Lang.En);
        Assert.False(t.CapsLock());
        Assert.True(t.Engine.Modifiers.Caps);
        Assert.Empty(t.Commands);
    }

    [Fact]
    public void CapsAccidentIsStillFixedWithCapsSwitch()
    {
        // CapsLock, увімкнений через Shift+CapsLock, і слово з Shift на першій літері: пРИВІТ → Привіт.
        var t = new Typist(Lang.En, o => o.CapsLockSwitchesLayout = true);
        t.CapsLock(shift: true);
        t.Type("Ghbdsn ");
        Assert.Equal("Привіт ", t.ToString());
        Assert.Contains(t.Commands, c => c is CapsLockOffCommand);
        Assert.False(t.Engine.Modifiers.Caps);
    }

    [Fact]
    public void CapsLockSwitchResetsWord()
    {
        var t = new Typist(Lang.En, o => o.CapsLockSwitchesLayout = true).Type("ghb");
        t.CapsLock();
        Assert.True(t.Engine.IsBufferEmpty);
    }

    // ---- Д3 і налаштування ----

    [Fact]
    public void NewSettingsHaveDefaults()
    {
        var s = new AppSettings();
        var o = new EngineOptions();
        Assert.True(s.FixTwoCapitals);
        Assert.False(s.SuggestMode);
        Assert.False(s.CapsLockSwitchesLayout);
        Assert.False(s.SoundOnCorrection);
        Assert.False(s.FlashIconOnCorrection);
        Assert.Equal(s.FixTwoCapitals, o.FixTwoCapitals);
        Assert.Equal(s.SuggestMode, o.SuggestOnly);
        Assert.Equal(s.CapsLockSwitchesLayout, o.CapsLockSwitchesLayout);
    }

    [Theory]
    [InlineData(true, false, 0)]
    [InlineData(true, true, 1)]
    [InlineData(false, true, 2)]
    [InlineData(false, false, 2)]
    public void ModeIndexCoversThreeModes(bool auto, bool suggest, int index)
    {
        Assert.Equal(index, SettingsForm.ModeIndex(new AppSettings { AutoSwitch = auto, SuggestMode = suggest }));
    }

    [Fact]
    public void CorrectionSoundIsShortQuietWave()
    {
        var wav = CorrectionSound.Build();
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal("WAVE", Encoding.ASCII.GetString(wav, 8, 4));
        Assert.Equal(wav.Length - 8, BitConverter.ToInt32(wav, 4));
        int peak = 0;
        for (int i = 44; i + 1 < wav.Length; i += 2) peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(wav, i)));
        Assert.InRange(peak, 1000, short.MaxValue / 5); // чутно, але тихо
        Assert.InRange((wav.Length - 44) / 2, 22050 / 20, 22050 / 10); // 50–100 мс
    }

    [Fact]
    public void HighlightedTrayIconDiffers()
    {
        using var plain = TrayIconRenderer.Create(Lang.Uk, true, 32);
        using var lit = TrayIconRenderer.Create(Lang.Uk, true, 32, highlight: true);
        using var a = plain.ToBitmap();
        using var b = lit.ToBitmap();
        Assert.NotEqual(a.GetPixel(1, 16), b.GetPixel(1, 16));
        Assert.Equal(TrayIconRenderer.HighlightColor.G, b.GetPixel(1, 16).G);
    }

    [Fact]
    public void SuggestionLabelEndsWithQuestionMark()
    {
        Assert.Equal("привіт?", SuggestionIndicator.Label("привіт "));
        Assert.True(SuggestionIndicator.Label(new string('а', 100)).Length <= 41);
    }
}
