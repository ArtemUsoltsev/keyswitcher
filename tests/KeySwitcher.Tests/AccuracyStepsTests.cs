using System.Text;
using KeySwitcher.Core;

namespace KeySwitcher.Tests;

/// <summary>Покращення точності v1.4.0 і далі: набір клавішами через SwitchEngine з виконанням замін.</summary>
public class AccuracyStepsTests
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
        public readonly Detector Detector;
        public readonly StringBuilder Text = new();
        public readonly List<ReplaceCommand> Replaces = new();
        private readonly Converter _conv = new(FakeLayouts.All);

        public Typist(Lang start, bool russian = false)
        {
            Options.RussianEnabled = russian;
            Ctx.CurrentLanguage = start;
            Detector = new Detector(_conv, Options, TestData.Models);
            Engine = new SwitchEngine(_conv, Detector, Options, Ctx);
        }

        private void Apply(EngineResult r)
        {
            foreach (var c in r.Commands)
                if (c is ReplaceCommand rc)
                {
                    Replaces.Add(rc);
                    Text.Length = Math.Max(0, Text.Length - rc.Backspaces);
                    Text.Append(rc.Text);
                    Ctx.CurrentLanguage = rc.SwitchTo;
                }
        }

        private void Press(KeyStroke k, char? literal)
        {
            if (k.Shift) Engine.OnKeyDown(VirtualKeys.LShift);
            var down = Engine.OnKeyDown(k.Vk);
            if (!down.Swallow)
            {
                if (literal is char ch) Text.Append(ch);
                else if (k.Vk == VirtualKeys.Back) Text.Length = Math.Max(0, Text.Length - 1);
                else Text.Append(_conv.Render(new[] { k }, Ctx.CurrentLanguage!.Value));
            }
            Apply(down);
            Apply(Engine.OnKeyUp(k.Vk));
            if (k.Shift) Engine.OnKeyUp(VirtualKeys.LShift);
            Ctx.NowMs += 150;
        }

        /// <summary>Натиснути клавіші, які в англійській розкладці дали б enKeys (пробіл — пробіл).</summary>
        public Typist Type(string enKeys)
        {
            foreach (char ch in enKeys)
            {
                if (ch == ' ') Press(new KeyStroke(VirtualKeys.Space, false, false), ' ');
                else Press(FakeLayouts.KeysFromEn(ch.ToString())[0], null);
            }
            return this;
        }

        /// <summary>Набрати текст у розкладці його мови (натискання того ж, що дали б ці літери).</summary>
        public Typist TypeAs(Lang lang, string text)
        {
            foreach (char ch in text)
            {
                if (ch == ' ') Press(new KeyStroke(VirtualKeys.Space, false, false), ' ');
                else Press(FakeLayouts.KeysFrom(FakeLayouts.For(lang), ch.ToString())[0], null);
            }
            return this;
        }

        public Typist Enter()
        {
            Press(new KeyStroke(VirtualKeys.Return, false, false), '\n');
            return this;
        }

        public Typist Backspace()
        {
            Press(new KeyStroke(VirtualKeys.Back, false, false), null);
            return this;
        }

        public Typist Click()
        {
            Engine.OnMouseClick();
            return this;
        }

        public Typist Wait(int ms)
        {
            Ctx.NowMs += ms;
            return this;
        }

        public override string ToString() => Text.ToString();
    }

    // --- Крок 2: попередні короткі слова ---

    [Fact]
    public void PrecedingShortWordsAreConvertedWithConfidentWord()
    {
        var t = new Typist(Lang.En).Type("z yt pyf./ ");
        Assert.Equal("я не знаю. ", t.ToString());
        Assert.Equal(Lang.Uk, t.Ctx.CurrentLanguage);
    }

    [Fact]
    public void OneLetterWordsAreTakenTogether()
    {
        var t = new Typist(Lang.En).Type("f z ghbdsn ");
        Assert.Equal("а я привіт ", t.ToString());
        Assert.Equal(3, t.Replaces.Single().Words);
    }

    [Fact]
    public void RealEnglishWordBeforeIsNotTouched()
    {
        var t = new Typist(Lang.En).Type("a ghbdsn ");
        Assert.Equal("a привіт ", t.ToString());
    }

    [Fact]
    public void CorrectEnglishTextIsNotChanged()
    {
        var t = new Typist(Lang.En).Type("I am a hero and it is ok ");
        Assert.Equal("I am a hero and it is ok ", t.ToString());
        Assert.Empty(t.Replaces);
    }

    [Fact]
    public void WordsBeforeEnterAreNeverTakenBack()
    {
        var t = new Typist(Lang.En).Type("z").Enter().Type("ghbdsn ");
        Assert.Equal("z\nпривіт ", t.ToString());
    }

    [Fact]
    public void ClickBreaksTheChain()
    {
        var t = new Typist(Lang.En).Type("z ").Click().Type("ghbdsn ");
        Assert.Equal("z привіт ", t.ToString());
    }

    [Fact]
    public void LongPauseBreaksTheChain()
    {
        var t = new Typist(Lang.En).Type("z ").Wait(Detector.FollowPauseMs + 1000).Type("ghbdsn ");
        Assert.Equal("z привіт ", t.ToString());
    }

    [Fact]
    public void BackspaceUndoRestoresTheWholeGroup()
    {
        var t = new Typist(Lang.En).Type("f z ghbdsn ").Backspace();
        Assert.Equal("f z ghbdsn ", t.ToString());
        Assert.Equal(Lang.En, t.Ctx.CurrentLanguage);
        Assert.Equal(3, t.Replaces.Last().Words);
    }

    [Fact]
    public void UndoneWordsAreNotTakenAgain()
    {
        var t = new Typist(Lang.En).Type("f z ghbdsn ").Backspace().Type("ntcn ");
        Assert.Equal("f z ghbdsn тест ", t.ToString());
    }

    [Fact]
    public void SettingOffKeepsPrecedingWords()
    {
        var t = new Typist(Lang.En);
        t.Options.FixPrecedingWords = false;
        t.Type("f z ghbdsn ");
        Assert.Equal("f z привіт ", t.ToString());
    }

    [Fact]
    public void NothingHappensWhereAutoIsSuppressed()
    {
        var t = new Typist(Lang.En);
        t.Ctx.IsAutoSuppressed = true;
        t.Type("f z ghbdsn ");
        Assert.Equal("f z ghbdsn ", t.ToString());
    }

    // --- Крок 3: модель триграм для слів поза словником ---

    private static Detector NewDetector(bool russian = false) =>
        new(new Converter(FakeLayouts.All), new EngineOptions { RussianEnabled = russian }, TestData.Models);

    [Theory]
    [InlineData("тренінговими")]
    [InlineData("дебрифінгу")]
    [InlineData("Ковальчуком")]
    [InlineData("провенансу")]
    public void UkrainianFormsOutsideDictionaryAreFixed(string word)
    {
        Assert.Null(TestData.Models[Lang.Uk].GetRank(word.ToLowerInvariant()));
        var keys = FakeLayouts.KeysFrom(FakeLayouts.Ukrainian, word);
        Assert.Equal(Lang.Uk, NewDetector().Decide(keys, Lang.En));
    }

    [Theory]
    [InlineData("debriefings")]
    [InlineData("gamification")]
    public void EnglishFormsOutsideDictionaryAreFixed(string word)
    {
        var keys = FakeLayouts.KeysFromEn(word);
        Assert.Equal(Lang.En, NewDetector().Decide(keys, Lang.Uk));
    }

    [Theory]
    [InlineData("Heijne")]
    [InlineData("Schmutz")]
    [InlineData("Inzlicht")]
    [InlineData("Schweitzer")]
    [InlineData("Kahneman")]
    public void ForeignSurnamesInLatinAreNotTouched(string word)
    {
        Assert.Null(NewDetector().Decide(FakeLayouts.KeysFromEn(word), Lang.En));
        Assert.Null(NewDetector(russian: true).Decide(FakeLayouts.KeysFromEn(word), Lang.En));
    }

    [Theory]
    [InlineData("ghbdsn", Lang.Uk)]
    [InlineData("ntcn", Lang.Uk)]
    [InlineData("руддщ", Lang.En)]
    public void DictionaryWordsStillWin(string typed, Lang expected)
    {
        var source = expected == Lang.Uk ? Lang.En : Lang.Uk;
        var keys = source == Lang.En ? FakeLayouts.KeysFromEn(typed) : FakeLayouts.KeysFrom(FakeLayouts.Ukrainian, typed);
        Assert.Equal(expected, NewDetector().Decide(keys, source, out var rule));
        Assert.Equal(Detector.Rule.Dictionary, rule);
    }

    [Fact]
    public void ScoreSeparatesLanguages()
    {
        var uk = TestData.Models[Lang.Uk];
        var en = TestData.Models[Lang.En];
        Assert.True(uk.Score("тренінговими") > en.Score("nhtysyujdbvb") + 1);
        Assert.True(en.Score("gamification") > uk.Score("пфьшашсфешщт") + 1);
    }

    // --- Крок 5: знаки на літерних клавішах ---

    [Theory]
    [InlineData("hello,")]
    [InlineData("hello:")]
    [InlineData("world.")]
    [InlineData("\"hello\"")]
    [InlineData("hello\":")]
    [InlineData("<hello>")]
    public void EnglishWordWithMarksTypedInUkrainianIsFixed(string word)
    {
        var keys = FakeLayouts.KeysFromEn(word);
        Assert.Equal(Lang.En, NewDetector().Decide(keys, Lang.Uk));
    }

    [Fact]
    public void MarkIsTypedAsMarkAfterFix()
    {
        var t = new Typist(Lang.Uk).Type("hello: ");
        Assert.Equal("hello: ", t.ToString());
    }

    [Theory]
    [InlineData("люблю")]
    [InlineData("хліб")]
    [InlineData("гараж")]
    [InlineData("дуб")]
    [InlineData("Київ")]
    [InlineData("ЖЖ")]
    [InlineData("сЖ")]
    public void UkrainianWordsEndingWithMarkLettersStay(string word)
    {
        var keys = FakeLayouts.KeysFrom(FakeLayouts.Ukrainian, word);
        Assert.Null(NewDetector().Decide(keys, Lang.Uk));
        Assert.Null(NewDetector(russian: true).Decide(keys, Lang.Uk));
    }

    [Fact]
    public void MixedCaseWordsStayUntouched()
    {
        Assert.Null(NewDetector().Decide(FakeLayouts.KeysFromEn("iPhone"), Lang.En));
        // «пРИВІТ» — не знак на краю, а регістр: цим займається виправлення CapsLock.
        Assert.Null(NewDetector().Decide(FakeLayouts.KeysFrom(FakeLayouts.Ukrainian, "руддЩ"), Lang.Uk));
    }

    // --- Крок 6: українська проти російської ---

    [Theory]
    [InlineData("тексті")]
    [InlineData("місті")]
    [InlineData("році")]
    [InlineData("реальній")]
    [InlineData("командній")]
    public void UkrainianFormsStayWithRussianEnabled(string word)
    {
        var keys = FakeLayouts.KeysFrom(FakeLayouts.Ukrainian, word);
        Assert.Null(NewDetector(russian: true).Decide(keys, Lang.Uk));
    }

    [Fact]
    public void ContextChoosesBetweenUkrainianAndRussian()
    {
        // «pfrjys» — і «законі», і «законы» є у словниках.
        var keys = FakeLayouts.KeysFromEn("pfrjys");
        var d = NewDetector(russian: true);
        Assert.Equal(Lang.Ru, d.Decide(keys, Lang.En, out _, Lang.Ru));
        Assert.Equal(Lang.Uk, d.Decide(keys, Lang.En, out _, Lang.Uk));
        // Без контексту (Ж1) — імовірніше прочитання: «законы» (ранг ~4800) частіше за «законі» (~35000).
        Assert.Equal(Lang.Ru, d.Decide(keys, Lang.En, out _));
    }

    [Fact]
    public void WithoutContextTheLikelierCyrillicReadingWins()
    {
        // «привіт» — лише українське прочитання справжнє слово («привыт» — ні).
        var d = NewDetector(russian: true);
        Assert.Equal(Lang.Uk, d.Decide(FakeLayouts.KeysFromEn("ghbdsn"), Lang.En, out _));
    }

    [Fact]
    public void EngineRemembersCyrillicContext()
    {
        var t = new Typist(Lang.En, russian: true).TypeAs(Lang.Ru, "который ");
        Assert.Equal("который ", t.ToString());
        Assert.Equal(Lang.Ru, t.Engine.CyrillicContext);
        t.Ctx.CurrentLanguage = Lang.En; // користувач перемкнув розкладку сам
        t.Type("pfrjys ");
        Assert.Equal("который законы ", t.ToString());
    }

    [Fact]
    public void CyrillicContextFadesAfterLongPause()
    {
        var t = new Typist(Lang.En, russian: true).TypeAs(Lang.Ru, "который ").Wait(SwitchEngine.CyrillicContextMs + 1000);
        Assert.Null(t.Engine.CyrillicContext);
    }

    [Fact]
    public void PhraseHotkeyAfterGroupStillWorks()
    {
        // Група з трьох слів — окремі слова фрази: ручне перетворення фрази повертає всі.
        var t = new Typist(Lang.En).Type("f z ghbdsn ");
        var rc = Assert.IsType<ReplaceCommand>(Assert.Single(t.Engine.ConvertPhrase()));
        Assert.Equal("а я привіт ".Length, rc.Backspaces);
        Assert.Equal("f z ghbdsn ", rc.Text);
    }

    // --- v1.5.0: Ж2 скорочення, Ж16 форми слова, Ж1 вибір UK/RU, Ж13 рядок разом ---

    [Theory]
    [InlineData("hjpl/", "розд.")]
    [InlineData("wbn/^", "цит.:")]
    [InlineData("c/", "с.")]
    [InlineData("[d", "хв")]
    [InlineData("uhy", "грн")]
    public void AbbreviationsAreFixed(string enKeys, string expected)
    {
        var keys = FakeLayouts.KeysFromEn(enKeys);
        Assert.Equal(Lang.Uk, NewDetector().Decide(keys, Lang.En));
        Assert.Equal(expected, new Converter(FakeLayouts.All).Render(keys, Lang.Uk));
    }

    [Fact]
    public void AbbreviationOfTypedLanguageStays()
    {
        // «тис.», набране в українській, — не «тыс.».
        var keys = FakeLayouts.KeysFrom(FakeLayouts.For(Lang.Uk), "тис.");
        Assert.Null(NewDetector(russian: true).Decide(keys, Lang.Uk));
    }

    [Fact]
    public void AbbreviationNeedsItsDot()
    {
        // «розд» без крапки — не скорочення й не слово.
        Assert.Null(NewDetector().Decide(FakeLayouts.KeysFromEn("hjpl"), Lang.En));
    }

    [Theory]
    [InlineData("рушії")]
    [InlineData("шару")]
    public void RareFormsOfKnownWordsStay(string word)
    {
        var keys = FakeLayouts.KeysFrom(FakeLayouts.For(Lang.Uk), word);
        Assert.Null(NewDetector().Decide(keys, Lang.Uk));
    }

    [Fact]
    public void EnglishContractionFragmentsAreNotWords()
    {
        var en = TestData.Models[Lang.En];
        foreach (var w in new[] { "s", "t", "d", "m", "ll", "re", "ve" }) Assert.False(en.Contains(w), w);
        Assert.True(en.Contains("a"));
        Assert.True(en.Contains("i"));
    }

    [Fact]
    public void LetterIBeforeWordIsTakenAlong()
    {
        // «s» в англійському списку був уламком «it's»; тепер «і» йде разом із наступним словом.
        var t = new Typist(Lang.En).Type("s ghbdsn ");
        Assert.Equal("і привіт ", t.ToString());
    }

    [Fact]
    public void LineIsDecidedTogether()
    {
        // Поодинці ні «s», ні «tct» не виправляються; разом — «і есе».
        var t = new Typist(Lang.En).Type("s tct ");
        Assert.Equal("і есе ", t.ToString());
        Assert.Equal(2, t.Replaces.Single().Words);
    }

    [Fact]
    public void CorrectEnglishLineWithShortWordsStays()
    {
        var t = new Typist(Lang.En).Type("a b c d e ");
        Assert.Equal("a b c d e ", t.ToString());
    }

    [Fact]
    public void CorrectUkrainianLineStays()
    {
        var t = new Typist(Lang.Uk).TypeAs(Lang.Uk, "і в у з а розд. тис. грн хв ");
        Assert.Equal("і в у з а розд. тис. грн хв ", t.ToString());
        Assert.Empty(t.Replaces);
    }

    // ---- v1.6.0: абревіатури (Ж17) і клавіша «ё» (Ж12) ----

    [Theory]
    [InlineData("PDF", Lang.Uk, Lang.En)]
    [InlineData("KPI", Lang.Uk, Lang.En)]
    [InlineData("XIX", Lang.Uk, Lang.En)]
    public void ListedLatinAcronymsAreFixed(string enText, Lang typedIn, Lang expected)
    {
        Assert.Equal(expected, NewDetector().Decide(FakeLayouts.KeysFromEn(enText), typedIn));
    }

    [Theory]
    [InlineData("ЗСУ")]
    [InlineData("ШІ")]
    [InlineData("США")]
    public void ListedCyrillicAcronymsAreFixed(string ukText)
    {
        var keys = FakeLayouts.KeysFrom(FakeLayouts.Ukrainian, ukText);
        Assert.Equal(Lang.Uk, NewDetector().Decide(keys, Lang.En));
        Assert.Equal(Lang.Uk, NewDetector(russian: true).Decide(keys, Lang.En));
    }

    [Theory]
    [InlineData("КНТЕУ")]
    [InlineData("ТНТУ")]
    [InlineData("ГУАМ")]
    public void UnlistedUppercaseWordsStay(string ukText)
    {
        // Ні в набраній мові, ні в іншій не відомі: не чіпати, хоч би що давали словники.
        var keys = FakeLayouts.KeysFrom(FakeLayouts.Ukrainian, ukText);
        Assert.Null(NewDetector().Decide(keys, Lang.Uk));
        Assert.Null(NewDetector(russian: true).Decide(keys, Lang.Uk));
    }

    [Theory]
    [InlineData("КНТЕУ")]
    [InlineData("ДТЕК")]
    public void UppercaseWordFromMyWordsIsFixed(string ukText)
    {
        // Абревіатура компанії в «Моїх словах» (чи глосарії) — така сама, як зі вбудованого списку.
        var keys = FakeLayouts.KeysFrom(FakeLayouts.Ukrainian, ukText);
        var options = new EngineOptions();
        options.KnownWords.Add(ukText.ToLowerInvariant());
        var detector = new Detector(new Converter(FakeLayouts.All), options, TestData.Models);
        Assert.Equal(Lang.Uk, detector.Decide(keys, Lang.En));
        Assert.Null(detector.Decide(keys, Lang.Uk));
    }

    [Theory]
    [InlineData("IT")]
    [InlineData("HR")]
    [InlineData("AI")]
    public void AcronymOfTypedLanguageStays(string enText)
    {
        Assert.Null(NewDetector().Decide(FakeLayouts.KeysFromEn(enText), Lang.En));
    }

    [Fact]
    public void AcronymIsTakenAlongInALine()
    {
        var t = new Typist(Lang.En).Type("PCE ghbdsn ");
        Assert.Equal("ЗСУ привіт ", t.ToString());
    }

    [Fact]
    public void YoKeyIsNotAnApostrophe()
    {
        // У справжніх розкладках клавіша ` дає апостроф в українській і «ё» в російській: «to`» — це «ещё»,
        // а не українське «ещ'».
        var tables = WithGraveKey();
        var detector = new Detector(new Converter(tables), new EngineOptions { RussianEnabled = true }, TestData.Models);
        var keys = FakeLayouts.KeysFrom(tables[0], "to`");
        Assert.NotEqual(Lang.Uk, detector.Decide(keys, Lang.En));
    }

    // --- Ж4: окремий поріг рангу для слів з 3 літер ---

    [Theory]
    [InlineData("грі")]
    [InlineData("кіт")]
    public void ThreeLetterWordsOfMiddleRankAreFixed(string ukText)
    {
        var keys = FakeLayouts.KeysFrom(FakeLayouts.Ukrainian, ukText);
        Assert.Equal(Lang.Uk, NewDetector().Decide(keys, Lang.En, out var rule));
        Assert.Equal(Detector.Rule.Dictionary, rule);
        var old = NewDetector();
        old.ShortRankLimit3 = 0; // як до Ж4: спільний поріг 5000
        old.SingleGainThreshold = double.PositiveInfinity; // і без Ж14, що підхоплює їх як «одну оцінку»
        Assert.Null(old.Decide(keys, Lang.En));
    }

    // --- Ж9: одна одруківка ---

    [Theory]
    [InlineData("чолвоіки")]
    [InlineData("баткьів")]
    [InlineData("виршіив")]
    public void WordWithOneTypoIsFixed(string ukText)
    {
        // Переставлені літери: без Ж9 слово не знаходиться ні в словнику, ні за триграмами.
        var keys = FakeLayouts.KeysFrom(FakeLayouts.Ukrainian, ukText);
        Assert.Equal(Lang.Uk, NewDetector().Decide(keys, Lang.En));
        var old = NewDetector();
        old.TypoRankLimit = 0;
        Assert.Null(old.Decide(keys, Lang.En));
    }

    [Theory]
    [InlineData("keybaord")]
    [InlineData("recieve")]
    public void TypoInTypedLanguageIsNotConverted(string enText)
    {
        // Набране — англійське слово з одруківкою: не перетворювати на «щось» іншою мовою.
        Assert.Null(NewDetector().Decide(FakeLayouts.KeysFromEn(enText), Lang.En));
        Assert.Null(NewDetector(russian: true).Decide(FakeLayouts.KeysFromEn(enText), Lang.En));
    }

    // --- Ж15: мова вікна ---

    [Fact]
    public void WindowLanguageIsRememberedFromConfirmedWords()
    {
        var t = new Typist(Lang.En).Type("ghbdsn ");
        Assert.Equal(Lang.Uk, t.Engine.WindowLanguage(t.Ctx.ForegroundWindow));
        t.Ctx.ForegroundWindow = 8;
        Assert.Null(t.Engine.WindowLanguage(8));
    }

    [Fact]
    public void WindowLanguageHintIsOffByDefault()
    {
        // Стенд: однолітерні за мовою вікна змінюють у 10 разів більше правильних слів (змінні d, p, N в англійських
        // рядках після українських), тому підказка вимкнена.
        var t = new Typist(Lang.Uk).TypeAs(Lang.Uk, "привіт ").Enter();
        t.Ctx.CurrentLanguage = Lang.En;
        t.Type("s ");
        Assert.EndsWith("s ", t.ToString());
    }

    [Fact]
    public void WindowLanguageHintFixesSingleLetterWhenEnabled()
    {
        var t = new Typist(Lang.Uk);
        t.Detector.WindowHintBonus = 4;
        t.Options.UseWindowLanguage = true;
        t.TypeAs(Lang.Uk, "привіт ").Enter();
        t.Ctx.CurrentLanguage = Lang.En;
        t.Type("s ");
        Assert.EndsWith("і ", t.ToString());
    }

    // --- Ж11: підлаштування під користувача ---

    [Fact]
    public void FrequentUndosTightenOnlyThatRule()
    {
        var detector = NewDetector();
        var adaptation = new UserAdaptation(detector);
        double margin = detector.TrigramMargin, joint = detector.JointThreshold;
        for (int i = 0; i < 10; i++) adaptation.OnFixed(CorrectionKind.Trigrams);
        adaptation.OnUndone(CorrectionKind.Trigrams);
        adaptation.OnUndone(CorrectionKind.Trigrams);
        adaptation.Apply(detector);
        Assert.Equal(margin, detector.TrigramMargin); // два скасування — ще випадковість
        adaptation.OnUndone(CorrectionKind.Trigrams);
        adaptation.Apply(detector);
        Assert.Equal(margin + UserAdaptation.TrigramMarginStep, detector.TrigramMargin);
        Assert.Equal(joint, detector.JointThreshold);
    }

    [Fact]
    public void RareUndosChangeNothing()
    {
        var detector = NewDetector();
        var adaptation = new UserAdaptation(detector);
        double margin = detector.TrigramMargin;
        for (int i = 0; i < 100; i++) adaptation.OnFixed(CorrectionKind.Trigrams);
        for (int i = 0; i < 5; i++) adaptation.OnUndone(CorrectionKind.Trigrams);
        adaptation.Apply(detector);
        Assert.Equal(margin, detector.TrigramMargin);
        // Словникове правило не підлаштовується ніколи.
        for (int i = 0; i < 5; i++) adaptation.OnUndone(CorrectionKind.Dictionary);
        Assert.False(adaptation.IsTightened(CorrectionKind.Dictionary));
    }

    [Fact]
    public void BackspaceUndoIsCountedByRule()
    {
        var t = new Typist(Lang.En).Type("f z ghbdsn ");
        Assert.Equal(1, t.Engine.Adaptation.Fixed(CorrectionKind.Group));
        t.Backspace();
        Assert.Equal("f z ghbdsn ", t.ToString());
        Assert.Equal(1, t.Engine.Adaptation.Undone(CorrectionKind.Group));
    }

    private static ILayoutTable[] WithGraveKey()
    {
        var result = new List<ILayoutTable>();
        foreach (var (table, ch) in new[] { (FakeLayouts.English, '`'), (FakeLayouts.Ukrainian, '\''), (FakeLayouts.Russian, 'ё') })
        {
            var t = new DictionaryLayoutTable(table.Lang);
            foreach (var e in table.Entries) t.Set(e.Vk, e.Shift, e.Ch);
            t.Set(VirtualKeys.Oem3, false, ch);
            result.Add(t);
        }
        return result.ToArray();
    }

    // --- Ж7: словоформи орфографічних словників (фільтр Блума) ---

    [Theory]
    [InlineData(Lang.Uk, "порушимо")]
    [InlineData(Lang.Uk, "м'якого")]
    [InlineData(Lang.Ru, "буревестник")]
    [InlineData(Lang.En, "reformulate")]
    public void FormFilterKnowsFormsOutsideFrequencyList(Lang lang, string word)
    {
        var model = TestData.Models[lang];
        Assert.Null(model.GetRank(word));
        Assert.True(model.Forms!.Contains(word));
    }

    [Fact]
    public void FormFilterFalsePositivesStayNearOnePercent()
    {
        var rnd = new Random(7); // DevSkim: ignore DS148264 - відтворювані дані тесту, не криптографія
        const string letters = "абвгґдеєжзиіїйклмнопрстуфхцчшщьюя";
        int hits = 0, n = 20000;
        for (int i = 0; i < n; i++)
        {
            var chars = new char[rnd.Next(5, 10)];
            for (int j = 0; j < chars.Length; j++) chars[j] = letters[rnd.Next(letters.Length)];
            if (TestData.Models[Lang.Uk].Forms!.Contains(new string(chars))) hits++;
        }
        Assert.InRange(hits, 0, n * 2 / 100);
    }

    [Theory]
    [InlineData("озирнімся", Lang.Ru)]
    public void UkrainianFormChoosesUkrainian(string word, Lang without)
    {
        var keys = FakeLayouts.KeysFrom(FakeLayouts.Ukrainian, word);
        var off = NewDetector(russian: true);
        off.UseForms = false;
        Assert.Equal(without, off.Decide(keys, Lang.En));
        Assert.Equal(Lang.Uk, NewDetector(russian: true).Decide(keys, Lang.En));
    }

    [Theory]
    [InlineData("ретинопатии")]
    [InlineData("осатанела")]
    [InlineData("походному")]
    [InlineData("постылое")]
    [InlineData("малайский")]
    public void RussianFormChoosesRussian(string word)
    {
        var keys = FakeLayouts.KeysFrom(FakeLayouts.Russian, word);
        var off = NewDetector(russian: true);
        off.UseForms = false;
        Assert.Equal(Lang.Uk, off.Decide(keys, Lang.En));
        Assert.Equal(Lang.Ru, NewDetector(russian: true).Decide(keys, Lang.En));
    }

    [Fact]
    public void FormFilterYesOnGarbageIsIgnored()
    {
        // Фільтр Блума каже «так» і на ~1 % випадкових рядків. Набране не в тій розкладці («gthtdshtyj») не схоже
        // на англійську за триграмами, тож навіть хибне «так» не має блокувати виправлення.
        var keys = FakeLayouts.KeysFrom(FakeLayouts.Ukrainian, "перевірено");
        var d = NewDetector();
        d.FormLookup = (_, _) => true;
        Assert.Equal(Lang.Uk, d.Decide(keys, Lang.En));
        d.FormMinScore = double.NegativeInfinity;
        Assert.Null(d.Decide(keys, Lang.En));
    }
}
