using KeySwitcher.Core;
using KeySwitcher.Settings;
using KeySwitcher.UI;

namespace KeySwitcher.Tests;

/// <summary>Е11 (причини рішень, «Чому не спрацювало») і Ж18 (статистика скасувань за правилами).</summary>
public class DiagnosticsTests
{
    private sealed class Ctx : IEngineContext
    {
        public long NowMs { get; set; } = 1000;
        public nint ForegroundWindow { get; set; } = 42;
        public Lang? CurrentLanguage { get; set; } = Lang.En;
        public bool IsAutoSuppressed => Suppression != DecisionReason.None;
        public DecisionReason Suppression { get; set; }
        public DecisionReason SuppressionReason => Suppression;
    }

    /// <summary>Контекст, що знає лише IsAutoSuppressed (як старі фейки): причина — загальна.</summary>
    private sealed class PlainCtx : IEngineContext
    {
        public long NowMs { get; set; } = 1000;
        public nint ForegroundWindow => 42;
        public Lang? CurrentLanguage => Lang.En;
        public bool IsAutoSuppressed => true;
    }

    private readonly Ctx _ctx = new();
    private readonly EngineOptions _options = new();
    private readonly Converter _conv = new(FakeLayouts.All);
    private readonly Detector _detector;
    private readonly SwitchEngine _engine;
    private readonly List<EngineDecision> _decisions = new();

    public DiagnosticsTests()
    {
        _detector = new Detector(_conv, _options, TestData.Models);
        _engine = new SwitchEngine(_conv, _detector, _options, _ctx) { Decided = _decisions.Add };
    }

    private void Tap(int vk)
    {
        var down = _engine.OnKeyDown(vk);
        foreach (var c in down.Commands)
            if (c is ReplaceCommand rc) _ctx.CurrentLanguage = rc.SwitchTo;
        _engine.OnKeyUp(vk);
        _ctx.NowMs += 150;
    }

    private void Type(string enKeys)
    {
        foreach (char ch in enKeys)
        {
            if (ch == ' ') { Tap(VirtualKeys.Space); continue; }
            var k = FakeLayouts.KeysFromEn(ch.ToString())[0];
            if (k.Shift) _engine.OnKeyDown(VirtualKeys.LShift);
            Tap(k.Vk);
            if (k.Shift) _engine.OnKeyUp(VirtualKeys.LShift);
        }
    }

    private DecisionReason Reason(string enKeys, Lang source = Lang.En)
    {
        _detector.Decide(FakeLayouts.KeysFromEn(enKeys), source, out _, out var reason);
        return reason;
    }

    private DecisionReason ReasonAs(Lang lang, string text)
    {
        _detector.Decide(FakeLayouts.KeysFrom(FakeLayouts.For(lang), text), lang, out _, out var reason);
        return reason;
    }

    // ---- Причини в Detector ----

    [Theory]
    [InlineData("ghbdsn", DecisionReason.Dictionary)]
    [InlineData("hello", DecisionReason.InDictionary)]
    [InlineData("gh5dsn", DecisionReason.Digits)]
    [InlineData("gHbdsn", DecisionReason.MixedCase)]
    [InlineData("a@b", DecisionReason.Symbols)]
    [InlineData("z", DecisionReason.ShortWord)]
    [InlineData("qxzqxz", DecisionReason.NotAWord)]
    [InlineData("hjpl/", DecisionReason.Abbreviation)]
    [InlineData("uhy", DecisionReason.Abbreviation)]
    public void DetectorExplainsDecision(string enKeys, DecisionReason expected)
    {
        Assert.Equal(expected, Reason(enKeys));
    }

    [Fact]
    public void AcronymReasons()
    {
        // «ЗВА» в українській розкладці — це PDF; «ФІВ» не абревіатура ні в якій мові;
        // «ЙЦУ» неможлива в кирилиці (початкове Й, А4) — тому англійська за формою.
        Assert.Equal(DecisionReason.Acronym, ReasonAs(Lang.Uk, "ЗВА"));
        Assert.Equal(DecisionReason.UnlistedAcronym, ReasonAs(Lang.Uk, "ФІВ"));
        Assert.Equal(DecisionReason.Acronym, ReasonAs(Lang.Uk, "ЙЦУ"));
    }

    [Fact]
    public void ExcludedAndKnownWordsHaveTheirReasons()
    {
        _options.ExcludedWords.Add("ghbdsn");
        Assert.Equal(DecisionReason.ExcludedWord, Reason("ghbdsn"));
        _options.ExcludedWords.Clear();
        _options.KnownWords.Add("ghbdsn");
        Assert.Equal(DecisionReason.KnownWord, Reason("ghbdsn"));
        _options.KnownWords.Clear();
        // Перетворене — слово з глосарію: виправлення «за моїми словами».
        _options.KnownWords.Add(_conv.Render(FakeLayouts.KeysFromEn("ltntr"), Lang.Uk));
        _detector.Decide(FakeLayouts.KeysFromEn("ltntr"), Lang.En, out var rule, out var reason);
        Assert.Equal(Detector.Rule.Known, rule);
        Assert.Equal(DecisionReason.Known, reason);
    }

    [Fact]
    public void WithoutModelsDetectorIsNotReady()
    {
        var bare = new Detector(_conv, _options);
        Assert.Null(bare.Decide(FakeLayouts.KeysFromEn("ghbdsn"), Lang.En, out _, out var reason));
        Assert.Equal(DecisionReason.NotReady, reason);
    }

    [Fact]
    public void ReasonOverloadGivesSameDecision()
    {
        // Причина не міняє рішення: обидві перевантаження дають ту саму мову й правило.
        foreach (var w in new[] { "ghbdsn", "hello", "z", "hjpl/", "gHbdsn", "ntcn", "qxzqxz", "lzrez" })
        {
            var keys = FakeLayouts.KeysFromEn(w);
            var a = _detector.Decide(keys, Lang.En, out var ruleA);
            var b = _detector.Decide(keys, Lang.En, out var ruleB, out var reason);
            Assert.Equal(a, b);
            Assert.Equal(ruleA, ruleB);
            Assert.Equal(b is not null, reason.IsCorrection());
        }
    }

    // ---- Причини в SwitchEngine ----

    [Fact]
    public void EngineReportsCorrectionWithRule()
    {
        Type("ghbdsn ");
        var d = Assert.Single(_decisions);
        Assert.Equal(DecisionReason.Dictionary, d.Reason);
        Assert.Equal(Lang.En, d.Source);
        Assert.Equal(Lang.Uk, d.Target);
        Assert.Equal(0, d.Preceding);
        Assert.Equal(DecisionReason.Dictionary, _engine.LastWord!.Reason);
    }

    [Fact]
    public void EngineReportsWordThatStays()
    {
        Type("hello ");
        Assert.Equal(DecisionReason.InDictionary, Assert.Single(_decisions).Reason);
    }

    [Fact]
    public void PrecedingWordsAreCounted()
    {
        Type("f z ghbdsn ");
        var last = _decisions[^1];
        Assert.Equal(DecisionReason.Dictionary, last.Reason);
        Assert.Equal(2, last.Preceding);
    }

    [Theory]
    [InlineData(DecisionReason.PasswordField)]
    [InlineData(DecisionReason.ExcludedProgram)]
    [InlineData(DecisionReason.Fullscreen)]
    public void SuppressionReasonComesFromContext(DecisionReason reason)
    {
        _ctx.Suppression = reason;
        Type("ghbdsn ");
        Assert.Equal(reason, Assert.Single(_decisions).Reason);
    }

    [Fact]
    public void OldContextGivesGeneralSuppression()
    {
        var list = new List<EngineDecision>();
        var engine = new SwitchEngine(_conv, _detector, _options, new PlainCtx()) { Decided = list.Add };
        foreach (var k in FakeLayouts.KeysFromEn("ghbdsn")) { engine.OnKeyDown(k.Vk); engine.OnKeyUp(k.Vk); }
        engine.OnKeyDown(VirtualKeys.Space);
        Assert.Equal(DecisionReason.Suppressed, Assert.Single(list).Reason);
    }

    [Fact]
    public void ManualModeIsReported()
    {
        _options.AutoSwitch = false;
        Type("ghbdsn ");
        Assert.Equal(DecisionReason.ManualMode, Assert.Single(_decisions).Reason);
    }

    [Fact]
    public void PauseIsReportedOncePerWord()
    {
        _options.Paused = true;
        Type("ghbdsn  ");
        Tap(VirtualKeys.Return);
        Assert.Equal(DecisionReason.Paused, Assert.Single(_decisions).Reason);
        Assert.Null(_decisions[0].Source);
    }

    [Fact]
    public void SingleWordBeforeEnterIsReported()
    {
        Type("ghbdsn");
        Tap(VirtualKeys.Return);
        Assert.Equal(DecisionReason.SingleWordBeforeEnter, Assert.Single(_decisions).Reason);
    }

    [Fact]
    public void EnterOffIsReported()
    {
        _options.FixBeforeEnter = false;
        Type("ghbdsn");
        Tap(VirtualKeys.Return);
        Assert.Equal(DecisionReason.EnterOff, Assert.Single(_decisions).Reason);
    }

    [Fact]
    public void BackspaceUndoIsReportedWithOriginalRule()
    {
        Type("ghbdsn ");
        Tap(VirtualKeys.Back);
        var undo = _decisions[^1];
        Assert.Equal(DecisionReason.Undone, undo.Reason);
        Assert.Equal(DecisionReason.Dictionary, undo.Undid);
        Assert.True(undo.ByBackspace);
    }

    [Fact]
    public void HotkeyUndoIsReported()
    {
        Type("f z ghbdsn ");
        Tap(VirtualKeys.Pause);
        var undo = _decisions[^1];
        Assert.Equal(DecisionReason.Undone, undo.Reason);
        Assert.Equal(DecisionReason.Dictionary, undo.Undid);
        Assert.Equal(2, undo.Preceding);
        Assert.False(undo.ByBackspace);
    }

    [Fact]
    public void CapsLockFixIsReported()
    {
        _engine.Modifiers.SetCaps(true);
        // пРИВІТ: CapsLock увімкнено, перша літера з Shift.
        var keys = FakeLayouts.KeysFromEn("ghbdsn");
        for (int i = 0; i < keys.Length; i++)
        {
            if (i == 0) _engine.OnKeyDown(VirtualKeys.LShift);
            Tap(keys[i].Vk);
            if (i == 0) _engine.OnKeyUp(VirtualKeys.LShift);
        }
        Tap(VirtualKeys.Space);
        Assert.Equal(DecisionReason.CapsLock, Assert.Single(_decisions).Reason);
        Tap(VirtualKeys.Back);
        Assert.Equal(DecisionReason.CapsLock, _decisions[^1].Undid);
    }

    [Fact]
    public void ReportsDoNotChangeCommands()
    {
        // Той самий набір без обробника дає ті самі команди.
        var plainOptions = new EngineOptions();
        var plainCtx = new Ctx();
        var plain = new SwitchEngine(_conv, new Detector(_conv, plainOptions, TestData.Models), plainOptions, plainCtx);
        foreach (var w in new[] { "f z ghbdsn ", "hello ", "gHbdsn ", "hjpl/ " })
        foreach (char ch in w)
        {
            var k = ch == ' ' ? new KeyStroke(VirtualKeys.Space, false, false) : FakeLayouts.KeysFromEn(ch.ToString())[0];
            var a = _engine.OnKeyDown(k.Vk);
            var b = plain.OnKeyDown(k.Vk);
            Assert.Equal(a.Swallow, b.Swallow);
            Assert.Equal(a.Commands, b.Commands);
            _engine.OnKeyUp(k.Vk);
            plain.OnKeyUp(k.Vk);
            _ctx.NowMs += 150;
            plainCtx.NowMs += 150;
        }
        Assert.NotEmpty(_decisions);
    }

    // ---- Ж18: лічильники ----

    [Fact]
    public void StatsCountCorrectionsAndUndos()
    {
        var stats = new Stats();
        Assert.True(stats.Record(new EngineDecision(DecisionReason.Dictionary, Lang.En, Lang.Uk, 2)));
        Assert.True(stats.Record(new EngineDecision(DecisionReason.Dictionary, Lang.En, Lang.Uk)));
        Assert.True(stats.Record(new EngineDecision(DecisionReason.Undone, Lang.En, Lang.Uk, 2, DecisionReason.Dictionary)));
        Assert.False(stats.Record(new EngineDecision(DecisionReason.InDictionary, Lang.En)));
        Assert.False(stats.Record(new EngineDecision(DecisionReason.Paused)));

        Assert.Equal(2, stats.Rule("Dictionary").Made);
        Assert.Equal(1, stats.Rule("Dictionary").Undone);
        Assert.Equal(0.5, stats.Rule("Dictionary").UndoRate);
        Assert.Equal(1, stats.Rule(Stats.Preceding).Made);
        Assert.Equal(1, stats.Rule(Stats.Preceding).Undone);
        Assert.Null(stats.Rule("Trigrams").UndoRate);
    }

    [Fact]
    public void JointIsNotCountedAsPreceding()
    {
        var stats = new Stats();
        stats.Record(new EngineDecision(DecisionReason.Joint, Lang.En, Lang.Uk, 1));
        Assert.Equal(1, stats.Rule("Joint").Made);
        Assert.Equal(0, stats.Rule(Stats.Preceding).Made);
    }

    [Fact]
    public void EveryCorrectionReasonHasStatsRow()
    {
        foreach (var reason in Enum.GetValues<DecisionReason>().Where(r => r.IsCorrection()))
            Assert.Contains(reason.ToString(), Stats.RuleKeys);
    }

    [Fact]
    public void EngineDecisionsFeedStats()
    {
        var stats = new Stats();
        _engine.Decided = d => stats.Record(d);
        Type("ghbdsn ");
        Tap(VirtualKeys.Back);
        Type("hello ");
        Assert.Equal(1, stats.Rule("Dictionary").Made);
        Assert.Equal(1, stats.Rule("Dictionary").Undone);
    }

    [Fact]
    public void RuleStatsSurviveSaveAndReset()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ks-diag-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new StatsStore(dir);
            var stats = new Stats { CorrectedWords = 7 };
            stats.Record(new EngineDecision(DecisionReason.Trigrams, Lang.En, Lang.Uk));
            stats.Record(new EngineDecision(DecisionReason.Undone, Lang.En, Lang.Uk, 0, DecisionReason.Trigrams));
            store.Save(stats);

            var loaded = store.Load();
            Assert.Equal(7, loaded.CorrectedWords);
            Assert.Equal(1, loaded.Rule("Trigrams").Made);
            Assert.Equal(1, loaded.Rule("Trigrams").Undone);
            // У файлі лише числа й назви правил.
            var json = File.ReadAllText(store.FilePath);
            Assert.DoesNotContain("ghbdsn", json);

            loaded.ResetRules();
            Assert.Empty(loaded.Rules);
            Assert.Equal(7, loaded.CorrectedWords);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void OldStatsFileLoadsWithoutRules()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ks-diag-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var store = new StatsStore(dir);
            File.WriteAllText(store.FilePath, "{\"CorrectedWords\":5,\"Since\":\"2026-11-01T00:00:00\"}");
            var loaded = store.Load();
            Assert.Equal(5, loaded.CorrectedWords);
            Assert.NotNull(loaded.Rules);
            Assert.Equal(0, loaded.Rule("Dictionary").Made);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    // ---- Е11: журнал і тексти ----

    [Fact]
    public void DecisionLogKeepsLastTwentyNewestFirst()
    {
        var log = new DecisionLog();
        for (int i = 0; i < 25; i++)
            log.Add(new DecisionEntry(new DateTime(2026, 11, 10, 12, 0, i), "app.exe", new EngineDecision(DecisionReason.ShortWord)));
        var list = log.Snapshot();
        Assert.Equal(DecisionLog.DefaultCapacity, list.Count);
        Assert.Equal(24, list[0].Time.Second);
        Assert.Equal(5, list[^1].Time.Second);
    }

    [Fact]
    public void EveryReasonHasText()
    {
        foreach (var reason in Enum.GetValues<DecisionReason>().Where(r => r != DecisionReason.None))
            Assert.NotEqual("—", DiagnosticsPage.Describe(reason));
        foreach (var key in Stats.RuleKeys)
            Assert.NotEqual(key, DiagnosticsPage.RuleName(key));
    }

    [Fact]
    public void RowsHaveNoWordText()
    {
        Type("ghbdsn ");
        _ctx.CurrentLanguage = Lang.En;
        Type("hello ");
        var rows = DiagnosticsPage.RecentRows(_decisions
            .Select(d => new DecisionEntry(DateTime.Now, "notepad.exe", d)).ToList());
        Assert.Equal(2, rows.Count);
        foreach (var cell in rows.SelectMany(r => r.Cells))
        {
            Assert.DoesNotContain("ghbdsn", cell);
            Assert.DoesNotContain("привіт", cell);
            Assert.DoesNotContain("hello", cell);
        }
        Assert.Equal("Виправлено EN → UA", rows[0].Cells[2]);
        Assert.Equal("за словником", rows[0].Cells[3]);
        Assert.Equal("слово є в словнику", rows[1].Cells[3]);
    }
}
