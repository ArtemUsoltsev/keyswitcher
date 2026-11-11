using KeySwitcher.Core;
using KeySwitcher.Settings;
using KeySwitcher.UI;

namespace KeySwitcher.Tests;

/// <summary>Функції v1.2: апостроф, CapsLock, глосарій і особистий словник, Ctrl, пауза, транслітерація, регістр.</summary>
public class FeatureTests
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

    public FeatureTests()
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

    private List<EngineCommand> Space()
    {
        var list = _engine.OnKeyDown(VirtualKeys.Space).Commands.ToList();
        list.AddRange(_engine.OnKeyUp(VirtualKeys.Space).Commands);
        return list;
    }

    // ---- Апостроф ----

    [Theory]
    [InlineData(Lang.Uk, "п'ять")]
    [InlineData(Lang.Uk, "пам'ять")]
    [InlineData(Lang.En, "don't")]
    public void DictionaryFindsWordsWithApostrophe(Lang lang, string word)
    {
        Assert.NotNull(TestData.Models[lang].GetRank(word));
        Assert.True(TestData.Models[lang].Contains(word));
    }

    [Fact]
    public void ApostropheWordTypedInWrongLayoutIsConverted()
    {
        // don't у кириличній розкладці: ' — це клавіша є.
        _ctx.CurrentLanguage = Lang.Uk;
        Type("don't");
        var replace = Assert.Single(Space().OfType<ReplaceCommand>());
        Assert.Equal("don't ", replace.Text);
        Assert.Equal(Lang.En, replace.SwitchTo);
    }

    [Fact]
    public void ApostropheWordTypedCorrectlyIsKept()
    {
        Type("don't");
        Assert.Empty(Space().OfType<ReplaceCommand>());
    }

    // ---- CapsLock ----

    [Fact]
    public void CapsAccidentInRightLayoutFixesCaseAndTurnsCapsOff()
    {
        _ctx.CurrentLanguage = Lang.Uk;
        Tap(VirtualKeys.Capital);
        Type("Ghbdsn"); // у кириличній розкладці з CapsLock: пРИВІТ
        var commands = Space();
        var replace = Assert.Single(commands.OfType<ReplaceCommand>());
        Assert.Equal("Привіт ", replace.Text);
        Assert.Equal(6, replace.Backspaces);
        Assert.Contains(commands, c => c is CapsLockOffCommand);
        Assert.False(_engine.Modifiers.Caps);
    }

    [Fact]
    public void CapsAccidentInWrongLayoutAlsoSwitchesLanguage()
    {
        Tap(VirtualKeys.Capital);
        Type("Ghbdsn"); // gHBDSN
        var replace = Assert.Single(Space().OfType<ReplaceCommand>());
        Assert.Equal("Привіт ", replace.Text);
        Assert.Equal(Lang.Uk, replace.SwitchTo);
    }

    [Fact]
    public void WholeWordInCapitalsIsNotACapsAccident()
    {
        _ctx.CurrentLanguage = Lang.Uk;
        Tap(VirtualKeys.Capital);
        Type("ghbdsn"); // ПРИВІТ — навмисно великими
        var commands = Space();
        Assert.DoesNotContain(commands, c => c is CapsLockOffCommand);
        Assert.Empty(commands.OfType<ReplaceCommand>());
    }

    [Fact]
    public void CapsFixRespectsSettingAndPasswordFields()
    {
        _ctx.CurrentLanguage = Lang.Uk;
        _options.FixCapsLock = false;
        Tap(VirtualKeys.Capital);
        Type("Ghbdsn");
        Assert.Empty(Space().OfType<ReplaceCommand>());

        _options.FixCapsLock = true;
        _ctx.IsAutoSuppressed = true;
        Type("Ghbdsn");
        Assert.Empty(Space().OfType<ReplaceCommand>());
    }

    [Fact]
    public void UndoCapsFixRestoresOriginalWithoutExclusion()
    {
        _ctx.CurrentLanguage = Lang.Uk;
        Tap(VirtualKeys.Capital);
        Type("Ghbdsn");
        Space();
        var undo = Tap(VirtualKeys.Pause);
        var replace = Assert.Single(undo.OfType<ReplaceCommand>());
        Assert.Equal(ReplaceKind.Undo, replace.Kind);
        Assert.Equal("пРИВІТ ", replace.Text);
        Assert.DoesNotContain(undo, c => c is AddExcludedWordCommand);
    }

    // ---- Глосарій і особистий словник ----

    [Fact]
    public void KnownWordIsRecognisedInWrongLayout()
    {
        _options.KnownWords.Add("дтек");
        Type("LNTR");
        var replace = Assert.Single(Space().OfType<ReplaceCommand>());
        Assert.Equal("ДТЕК ", replace.Text);
    }

    [Fact]
    public void KnownWordTypedCorrectlyIsKept()
    {
        _options.KnownWords.Add("ghbdsn");
        Type("ghbdsn");
        Assert.Empty(Space().OfType<ReplaceCommand>());
    }

    [Fact]
    public void ManualConversionThenTypingOnProducesLearnCommand()
    {
        Type("lntr"); // дтек — немає в словнику, автоматика не спрацює
        Assert.Empty(Space().OfType<ReplaceCommand>());
        var manual = Tap(VirtualKeys.Pause);
        Assert.Equal("дтек ", Assert.Single(manual.OfType<ReplaceCommand>()).Text);
        var next = Type("f");
        var learn = Assert.Single(next.OfType<LearnWordCommand>());
        Assert.Equal("дтек", learn.Word);
        Assert.Equal(Lang.Uk, learn.Lang);
    }

    [Fact]
    public void CyclingBackToOriginalLanguageLearnsNothing()
    {
        Type("lntr");
        Space();
        Tap(VirtualKeys.Pause); // → UK
        Tap(VirtualKeys.Pause); // → EN (RU вимкнено)
        Assert.Empty(Type("f").OfType<LearnWordCommand>());
    }

    [Fact]
    public void DeletingConvertedWordLearnsNothing()
    {
        Type("lntr");
        Space();
        Tap(VirtualKeys.Pause);
        Assert.Empty(Tap(VirtualKeys.Back).OfType<LearnWordCommand>());
        Assert.Empty(Type("f").OfType<LearnWordCommand>());
    }

    [Fact]
    public void GlossaryParsesWordsSkipsCommentsAndBlankLines()
    {
        var words = Glossary.Parse(new[] { "﻿# коментар", "", "  ДТЕК ", "SAP", "Укренерго" }).ToList();
        Assert.Equal(new[] { "дтек", "sap", "укренерго" }, words);
    }

    [Fact]
    public void GlossaryLoadsFromFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ks-glossary-{Guid.NewGuid():N}.txt");
        File.WriteAllLines(path, new[] { "ДТЕК", "# x", "Укренерго" });
        try
        {
            var words = Glossary.Load(new[] { path, path + ".missing" });
            Assert.Equal(2, words.Count);
            Assert.Contains("укренерго", words);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ---- Мова клавішею Ctrl ----

    [Fact]
    public void SingleCtrlPressSwitchesLanguageWhenEnabled()
    {
        Assert.Empty(Tap(VirtualKeys.LControl).OfType<SwitchLayoutCommand>());
        _options.CtrlSwitchesLayout = true;
        Assert.Equal(Lang.En, Assert.Single(Tap(VirtualKeys.LControl).OfType<SwitchLayoutCommand>()).Lang);
        Assert.Equal(Lang.Uk, Assert.Single(Tap(VirtualKeys.RControl).OfType<SwitchLayoutCommand>()).Lang);
    }

    [Fact]
    public void CtrlUsedAsModifierDoesNotSwitch()
    {
        _options.CtrlSwitchesLayout = true;
        _engine.OnKeyDown(VirtualKeys.LControl);
        Tap(VirtualKeys.C);
        Assert.Empty(_engine.OnKeyUp(VirtualKeys.LControl).Commands.OfType<SwitchLayoutCommand>());

        _engine.OnKeyDown(VirtualKeys.LControl);
        _ctx.NowMs += 900; // довге утримання — не окреме натискання
        Assert.Empty(_engine.OnKeyUp(VirtualKeys.LControl).Commands.OfType<SwitchLayoutCommand>());
    }

    [Fact]
    public void CtrlSwitchingConflictsWithRightCtrlHotkey()
    {
        var s = new AppSettings { CtrlSwitchesLayout = true, HotkeyConvertWord = "Right Ctrl" };
        Assert.NotNull(s.ValidateHotkeys());
        s.HotkeyConvertWord = "Pause";
        Assert.Null(s.ValidateHotkeys());
    }

    // ---- Пауза ----

    [Fact]
    public void PausedEngineDoesNothing()
    {
        _options.Paused = true;
        Type("ghbdsn");
        Assert.Empty(Space());
        Assert.Empty(Tap(VirtualKeys.Pause));
        _options.CtrlSwitchesLayout = true;
        Assert.Empty(Tap(VirtualKeys.LControl));
    }

    [Fact]
    public void ResumedEngineWorksAgain()
    {
        _options.Paused = true;
        Type("ghbdsn");
        Space();
        _options.Paused = false;
        Type("ghbdsn");
        Assert.Single(Space().OfType<ReplaceCommand>());
    }

    // ---- Нові гарячі клавіші ----

    [Fact]
    public void SelectionHotkeysProduceTheirActions()
    {
        _engine.OnKeyDown(VirtualKeys.LMenu);
        var translit = _engine.OnKeyDown(VirtualKeys.Pause);
        _engine.OnKeyUp(VirtualKeys.Pause);
        _engine.OnKeyUp(VirtualKeys.LMenu);
        Assert.True(translit.Swallow);
        Assert.Equal(SelectionAction.Transliterate, Assert.Single(translit.Commands.OfType<ConvertSelectionCommand>()).Action);

        _engine.OnKeyDown(VirtualKeys.LControl);
        _engine.OnKeyDown(VirtualKeys.LShift);
        var change = _engine.OnKeyDown(VirtualKeys.Cancel, extended: true); // Ctrl+Pause приходить як VK_CANCEL
        Assert.Equal(SelectionAction.ChangeCase, Assert.Single(change.Commands.OfType<ConvertSelectionCommand>()).Action);
    }

    [Fact]
    public void NewHotkeysHaveDistinctValidDefaults()
    {
        Assert.Null(new AppSettings().ValidateHotkeys());
    }

    // ---- Транслітерація (КМУ 2010) ----

    [Theory]
    [InlineData("Шевченко Олександр", "Shevchenko Oleksandr")]
    [InlineData("Київ", "Kyiv")]
    [InlineData("Згорани", "Zghorany")]
    [InlineData("Знам'янка", "Znamianka")]
    [InlineData("Знам’янка", "Znamianka")]
    [InlineData("Юрій", "Yurii")]
    [InlineData("Їжакевич", "Yizhakevych")]
    [InlineData("Короп'є", "Koropie")]
    [InlineData("Єнакієве", "Yenakiieve")]
    [InlineData("Гаївка", "Haivka")]
    [InlineData("Щербухи", "Shcherbukhy")]
    [InlineData("Розгон", "Rozghon")]
    [InlineData("Ярошенко", "Yaroshenko")]
    [InlineData("Ґорґани", "Gorgany")]
    [InlineData("ЩУКА", "SHCHUKA")]
    [InlineData("Hello, Київ!", "Hello, Kyiv!")]
    [InlineData("Я", "Ya")]
    public void TransliteratesByOfficialRules(string source, string expected)
    {
        Assert.Equal(expected, TextTransforms.Transliterate(source));
    }

    // ---- Регістр ----

    [Fact]
    public void CaseCyclesLowerUpperSentence()
    {
        var a = TextTransforms.CycleCase("привіт світ");
        Assert.Equal("ПРИВІТ СВІТ", a);
        var b = TextTransforms.CycleCase(a);
        Assert.Equal("Привіт світ", b);
        Assert.Equal("привіт світ", TextTransforms.CycleCase(b));
    }

    [Fact]
    public void SentenceCaseCapitalisesEachSentence()
    {
        Assert.Equal("Перше речення. Друге! Третє? Так, 3.5 кг",
            TextTransforms.ApplyCase("ПЕРШЕ РЕЧЕННЯ. ДРУГЕ! ТРЕТЄ? ТАК, 3.5 КГ", TextTransforms.CaseKind.Sentence));
    }

    [Fact]
    public void MixedCaseBecomesLower()
    {
        Assert.Equal("iphone", TextTransforms.CycleCase("iPhone"));
    }

    // ---- Лічильник ----

    [Theory]
    [InlineData(1, "1 слово")]
    [InlineData(3, "3 слова")]
    [InlineData(5, "5 слів")]
    [InlineData(11, "11 слів")]
    [InlineData(21, "21 слово")]
    [InlineData(1284, "1 284 слова")]
    public void PluralFormsAreUkrainian(long n, string expected)
    {
        Assert.Equal(expected, SettingsForm.Plural(n, "слово", "слова", "слів"));
    }

    [Fact]
    public void StatsSaveAndLoad()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"ks-stats-{Guid.NewGuid():N}");
        try
        {
            var store = new StatsStore(dir);
            Assert.Equal(0, store.Load().CorrectedWords);
            store.Save(new Stats { CorrectedWords = 42 });
            Assert.Equal(42, store.Load().CorrectedWords);
            Assert.Equal("Кейсі виправив 42 слова", AboutPage.StatsText(store.Load()).Title);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void SanitizeNormalisesLearnedWords()
    {
        var s = new AppSettings { LearnedWords = new() { "  ДТЕК ", "дтек", "", "Кейсі" } };
        s.Sanitize();
        Assert.Equal(new[] { "дтек", "кейсі" }, s.LearnedWords);
    }
}
