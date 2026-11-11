using KeySwitcher.Core;

namespace KeySwitcher.Tests;

/// <summary>Правила аудиту 2026-11-11 (AUDIT-2026-11-11.md, розділ 3.5) і H-01: навчання словника в полі пароля.</summary>
public class AuditAccuracyTests
{
    private sealed class Ctx : IEngineContext
    {
        public long NowMs { get; set; } = 1000;
        public nint ForegroundWindow { get; set; } = 7;
        public Lang? CurrentLanguage { get; set; } = Lang.En;
        public bool IsAutoSuppressed { get; set; }
    }

    private static Detector NewDetector(Action<Detector>? tune = null)
    {
        var d = new Detector(new Converter(FakeLayouts.All), new EngineOptions(), TestData.Models);
        tune?.Invoke(d);
        return d;
    }

    private static (SwitchEngine Engine, Ctx Ctx, Detector Detector) NewEngine(Lang start)
    {
        var conv = new Converter(FakeLayouts.All);
        var options = new EngineOptions();
        var det = new Detector(conv, options, TestData.Models);
        var ctx = new Ctx { CurrentLanguage = start };
        return (new SwitchEngine(conv, det, options, ctx), ctx, det);
    }

    private static List<EngineCommand> Press(SwitchEngine e, Ctx ctx, KeyStroke k)
    {
        var list = new List<EngineCommand>();
        if (k.Shift) e.OnKeyDown(VirtualKeys.LShift);
        list.AddRange(e.OnKeyDown(k.Vk).Commands);
        list.AddRange(e.OnKeyUp(k.Vk).Commands);
        if (k.Shift) e.OnKeyUp(VirtualKeys.LShift);
        ctx.NowMs += 150;
        return list;
    }

    private static List<EngineCommand> Type(SwitchEngine e, Ctx ctx, IEnumerable<KeyStroke> keys)
    {
        var list = new List<EngineCommand>();
        foreach (var k in keys) list.AddRange(Press(e, ctx, k));
        return list;
    }

    private static readonly KeyStroke Space = new(VirtualKeys.Space, false, false);

    // ---- А1: дві великі лише для слова зі словника ----

    [Theory]
    [InlineData("OAuth")]
    [InlineData("FFmpeg")]
    [InlineData("ECharts")]
    public void TwoCapitalsKeepNamesOutsideDictionary(string word)
    {
        var (e, ctx, _) = NewEngine(Lang.En);
        var cmds = Type(e, ctx, FakeLayouts.KeysFromEn(word).Append(Space));
        Assert.Empty(cmds.OfType<ReplaceCommand>());
    }

    [Fact]
    public void TwoCapitalsStillFixDictionaryWords()
    {
        var (e, ctx, _) = NewEngine(Lang.En);
        var cmds = Type(e, ctx, FakeLayouts.KeysFromEn("HEllo").Append(Space));
        Assert.Equal("Hello ", Assert.Single(cmds.OfType<ReplaceCommand>()).Text);
    }

    [Fact]
    public void TwoCapitalsOldBehaviourWithoutRule()
    {
        var (e, ctx, det) = NewEngine(Lang.En);
        det.TwoCapitalsNeedWord = false;
        var cmds = Type(e, ctx, FakeLayouts.KeysFromEn("OAuth").Append(Space));
        Assert.Equal("Oauth ", Assert.Single(cmds.OfType<ReplaceCommand>()).Text);
    }

    // ---- А2: сміття на краях перетвореного ----

    [Fact]
    public void AbbreviationWithJunkInOtherReadingIsKept()
    {
        var keys = FakeLayouts.KeysFrom(FakeLayouts.Ukrainian, "руб.");
        Assert.Null(NewDetector().Decide(keys, Lang.Uk));
    }

    // ---- А3: мішаний регістр ----

    [Theory]
    [InlineData("GitHub")]
    [InlineData("PowerShell")]
    public void CamelCaseNamesAreFixed(string word)
    {
        var keys = FakeLayouts.KeysFromEn(word);
        Assert.Equal(Lang.En, NewDetector().Decide(keys, Lang.Uk));
        Assert.Null(NewDetector(d => d.UseCamelCase = false).Decide(keys, Lang.Uk));
    }

    [Theory]
    [InlineData("GitHub")]
    [InlineData("iPhone")]
    [InlineData("McDonald")]
    public void CamelCaseTypedCorrectlyIsKept(string word)
    {
        Assert.Null(NewDetector().Decide(FakeLayouts.KeysFromEn(word), Lang.En));
    }

    // ---- А4: абревіатура, неможлива в кирилиці ----

    [Theory]
    [InlineData("BTS")]   // ИЕІ: початкове И
    [InlineData("MSI")]   // ЬІШ: м'який знак
    public void AcronymImpossibleInCyrillicIsFixed(string word)
    {
        var keys = FakeLayouts.KeysFromEn(word);
        Assert.Equal(Lang.En, NewDetector().Decide(keys, Lang.Uk));
        Assert.Null(NewDetector(d => d.UseAcronymShape = false).Decide(keys, Lang.Uk));
    }

    [Theory]
    [InlineData("ПДФ")]
    [InlineData("ЗСУ")]
    public void CyrillicAcronymsAreKept(string word)
    {
        Assert.Null(NewDetector().Decide(FakeLayouts.KeysFrom(FakeLayouts.Ukrainian, word), Lang.Uk));
    }

    // ---- H-01: поле пароля не навчає особистий словник ----

    [Fact]
    public void ManualConversionInPasswordFieldLearnsNothing()
    {
        var (e, ctx, _) = NewEngine(Lang.En);
        ctx.IsAutoSuppressed = true;
        Type(e, ctx, FakeLayouts.KeysFromEn("lntr").Append(Space));
        var manual = Press(e, ctx, new KeyStroke(VirtualKeys.Pause, false, false));
        Assert.Single(manual.OfType<ReplaceCommand>());
        var next = Type(e, ctx, FakeLayouts.KeysFromEn("f"));
        Assert.Empty(next.OfType<LearnWordCommand>());
    }

    [Fact]
    public void ManualConversionOutsidePasswordFieldStillLearns()
    {
        var (e, ctx, _) = NewEngine(Lang.En);
        Type(e, ctx, FakeLayouts.KeysFromEn("lntr").Append(Space));
        Press(e, ctx, new KeyStroke(VirtualKeys.Pause, false, false));
        var next = Type(e, ctx, FakeLayouts.KeysFromEn("f"));
        Assert.Single(next.OfType<LearnWordCommand>());
    }
}

/// <summary>Другий рівень аудиту: знаки після дужки (K-04), слова з клавіш знаків у групі (K-10), технічні слова (K-03).</summary>
public class AuditAccuracyLevel2Tests
{
    private static Detector NewDetector() =>
        new(new Converter(FakeLayouts.All), new EngineOptions(), TestData.Models);

    [Theory]
    [InlineData("правил),")]
    [InlineData("(учасники),")]
    [InlineData("слова).")]
    public void UkrainianWordWithBracketAndMarkIsFixed(string word)
    {
        var keys = FakeLayouts.KeysFrom(FakeLayouts.Ukrainian, word);
        Assert.Equal(Lang.Uk, NewDetector().Decide(keys, Lang.En));
        Assert.Null(NewDetector().Decide(keys, Lang.Uk));
    }

    [Theory]
    [InlineData("high):")]
    [InlineData("word).")]
    [InlineData("(Claude),")]
    public void EnglishWordWithBracketAndMarkIsFixed(string word)
    {
        var keys = FakeLayouts.KeysFromEn(word);
        Assert.Equal(Lang.En, NewDetector().Decide(keys, Lang.Uk));
        Assert.Null(NewDetector().Decide(keys, Lang.En));
    }

    [Theory]
    [InlineData("дуб")]
    [InlineData("хліб.")]
    [InlineData("люблю")]
    public void WordsEndingOnPunctuationKeysAreKept(string word)
    {
        Assert.Null(NewDetector().Decide(FakeLayouts.KeysFrom(FakeLayouts.Ukrainian, word), Lang.Uk));
    }

    [Theory]
    [InlineData("https")]
    [InlineData("json")]
    [InlineData("github")]
    public void TechWordsTypedCorrectlyAreKept(string word)
    {
        Assert.Null(NewDetector().Decide(FakeLayouts.KeysFromEn(word), Lang.En));
    }

    [Theory]
    [InlineData("https")]
    [InlineData("powershell")]
    public void TechWordsInWrongLayoutAreFixed(string word)
    {
        Assert.Equal(Lang.En, NewDetector().Decide(FakeLayouts.KeysFromEn(word), Lang.Uk));
    }

    [Fact]
    public void PunctuationOnlyWordFollowsConfidentWord()
    {
        var det = NewDetector();
        var keys = FakeLayouts.KeysFrom(FakeLayouts.Ukrainian, "її");
        Assert.Null(det.Decide(keys, Lang.En));            // поодинці — ніколи
        Assert.True(det.CanFollow(keys, Lang.En, Lang.Uk)); // у групі — так
    }
}

/// <summary>Словник сеансу: слово поза словником, двічі набране й лишене.</summary>
public class SessionWordsTests
{
    private static Detector NewDetector() =>
        new(new Converter(FakeLayouts.All), new EngineOptions(), TestData.Models);

    [Theory]
    [InlineData("Groq")]
    [InlineData("Kriz")]
    public void WordKeptTwiceIsLearnedForSession(string word)
    {
        var det = NewDetector();
        var keys = FakeLayouts.KeysFromEn(word);
        Assert.Null(det.Decide(keys, Lang.Uk)); // без сеансу — не виправляється
        det.NoteKeptWord(keys, Lang.En);
        Assert.Empty(det.SessionWords);
        det.NoteKeptWord(keys, Lang.En);
        Assert.Contains(word.ToLowerInvariant(), det.SessionWords);
        Assert.Equal(Lang.En, det.Decide(keys, Lang.Uk));
        Assert.Null(det.Decide(keys, Lang.En));
    }

    [Fact]
    public void ManualConversionForgetsWord()
    {
        var det = NewDetector();
        var keys = FakeLayouts.KeysFromEn("Ukrenergo");
        det.NoteKeptWord(keys, Lang.En);
        det.NoteKeptWord(keys, Lang.En);
        det.ForgetWord(keys, Lang.En);
        Assert.Empty(det.SessionWords);
    }

    [Fact]
    public void WrongLayoutGarbageIsNotLearned()
    {
        var det = NewDetector();
        var keys = FakeLayouts.KeysFromEn("ghbdsn"); // «привіт» у чужій розкладці
        det.NoteKeptWord(keys, Lang.En);
        det.NoteKeptWord(keys, Lang.En);
        Assert.Empty(det.SessionWords);
    }

    [Fact]
    public void DictionaryWordsAreNotCounted()
    {
        var det = NewDetector();
        var keys = FakeLayouts.KeysFromEn("hello");
        det.NoteKeptWord(keys, Lang.En);
        det.NoteKeptWord(keys, Lang.En);
        Assert.Empty(det.SessionWords);
    }
}

/// <summary>Апостроф усередині українського слова — лише перед я, ю, є, ї (стенд на розкладках Windows: «Кёлер» → «К'лер»).</summary>
public class UkApostropheTests
{
    [Theory]
    [InlineData("п'ять", true)]
    [InlineData("з'їзд", true)]
    [InlineData("бар'єр", true)]
    [InlineData("сім'ю", true)]
    [InlineData("к'лер", false)]
    [InlineData("ещ'", false)]
    [InlineData("'ять", false)]
    public void ApostropheOnlyBeforeIotatedVowels(string word, bool valid) =>
        Assert.Equal(valid, LanguageModel.IsUkApostropheValid(word));

    [Fact]
    public void WordWithoutApostropheIsFoundOnlyForValidApostrophe()
    {
        var uk = TestData.Models[Lang.Uk];
        Assert.NotNull(uk.GetRank("клер"));   // ім'я є у словнику
        Assert.Null(uk.GetRank("к'лер"));     // але «К'лер» — не воно
        Assert.NotNull(uk.GetRank("п'ять"));  // «пять» у словнику без апострофа
    }

    [LayoutFact(Lang.Ru)]
    public void RussianWordWithYoIsKept()
    {
        var service = new KeySwitcher.Layouts.LayoutService();
        if (!service.Has(Lang.Uk)) return;
        var tables = service.BuildTables().ToList();
        var ru = tables.First(t => t.Lang == Lang.Ru);
        var det = new Detector(new Converter(tables), new EngineOptions { RussianEnabled = true }, TestData.Models);
        Assert.Null(det.Decide(FakeLayouts.KeysFrom(ru, "Кёлер"), Lang.Ru));
        Assert.Null(det.Decide(FakeLayouts.KeysFrom(ru, "Кёлер),"), Lang.Ru));
    }
}
