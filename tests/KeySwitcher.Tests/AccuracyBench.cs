using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using KeySwitcher.Core;

namespace KeySwitcher.Tests;

/// <summary>
/// Стенд точності. Звичайно нічого не робить. Запуск:
/// KS_CORPUS_DIR="тека1;файл.md" [KS_CORPUS_OUT=звіт.txt] [KS_BENCH_GRID=1] [KS_DICT_ALT="тека;тека"]
/// [KS_BENCH_LAYOUTS=windows] dotnet test --filter AccuracyBench
/// З KS_BENCH_LAYOUTS=windows набір і виправлення йдуть на справжніх розкладках Windows (мають бути встановлені
/// англійська, українська й російська), інакше — на таблицях із тестів (FakeLayouts).
/// Корпус — будь-які .txt і .md (рекурсивно). Слово латиницею вважається англійським, кирилицею —
/// українським; у файлах, чиє ім'я починається з «ru», — російським.
///
/// Корпус ділиться за шляхом файла: ~70 % файлів — навчальна частина (на ній підбирають пороги, сітки
/// рахуються лише на ній), ~30 % — контрольна (на ній звітують). Два режими:
/// - по словах: кожне слово «набирається» у своїй розкладці (виправлення — хибне) і в чужій (має повернутися);
/// - послідовністю: рядок тексту однією мовою набирається клавішами через SwitchEngine, як людина: не в тій
///   розкладці від початку (після першого виправлення розкладка перемикається) і в правильній.
/// Звіт містить слова з корпусу, тому корпус має бути без особистих даних, а звіт у репозиторій не кладемо.
/// </summary>
public class AccuracyBench
{
    public sealed record Token(string Text, Lang Lang, KeyStroke[] Keys, int Count);

    public sealed class Corpus
    {
        public readonly List<Token> Train = new(), Test = new();
        /// <summary>Ж9: слова від 6 літер з однією синтетичною одруківкою (перестановка, пропуск, подвоєння).</summary>
        public readonly List<Token> TrainTypos = new(), TestTypos = new();
        public readonly List<Token[]> TrainRuns = new(), TestRuns = new();
        /// <summary>Номер файла кожного рядка (Ж15: мова попереднього рядка того самого файла — мова вікна).</summary>
        public readonly List<int> TrainRunFiles = new(), TestRunFiles = new();
        /// <summary>Слова з апострофом чи дефісом усередині (зв'язок, будь-який): лише по словах, у рядки не входять.</summary>
        public readonly List<Token> TrainInner = new(), TestInner = new();
        public long Skipped;
        public int Files, TrainFiles;
    }

    public sealed class Totals
    {
        public long Tokens, Unique, False, FalseUnique;
        public long WrongTokens, Fixed, Missed, OtherLang;
        public long MarkTried, MarkMissed;
        public readonly long[] BandTried = new long[3], BandMissed = new long[3];
        public readonly Dictionary<string, long> FalseWords = new();
        public readonly Dictionary<string, long> MissedWords = new();
        public readonly Dictionary<string, long> OtherWords = new();
    }

    public sealed class SeqTotals
    {
        public long Runs, RunsAllFixed, Words, WordsLeft, LongRuns;
        public readonly long[] SwitchWithin = new long[4];
        public readonly long[] BandWords = new long[3], BandLeft = new long[3];
        public long CorrectWords, CorrectChanged;
        public readonly Dictionary<string, long> ChangedWords = new();
        /// <summary>Рядки з одного слова (без сусідів) і решта — окремо: у них різна природа залишку.</summary>
        public long SingleRuns, SingleLeft, MultiWords, MultiLeft;
    }

    [Fact]
    public void Measure()
    {
        var dirs = Environment.GetEnvironmentVariable("KS_CORPUS_DIR");
        if (string.IsNullOrWhiteSpace(dirs)) return;
        var outPath = Environment.GetEnvironmentVariable("KS_CORPUS_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) outPath = Path.Combine(Path.GetTempPath(), "KeySwitcher-accuracy.txt");
        bool grid = Environment.GetEnvironmentVariable("KS_BENCH_GRID") == "1";
        // KS_BENCH_BASE=v16 — основні числа звіту з усім новим вимкненим (порівняння на іншому корпусі);
        // KS_BENCH_BASE=no7 — лише без словоформ Ж7.
        var baseName = Environment.GetEnvironmentVariable("KS_BENCH_BASE");
        Action<Detector>? baseTune = baseName switch
        {
            "v16" => AsV16,
            "no7" => d => d.UseForms = false,
            "v171" => AsV171,
            _ => null,
        };

        var corpus = LoadCorpus(dirs.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        var sb = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;
        sb.AppendLine("KeySwitcher: вимірювання точності розпізнавання");
        sb.AppendLine(UsesWindowsLayouts ? "Розкладки: справжні, Windows" : "Розкладки: таблиці з тестів (FakeLayouts)");
        if (baseTune is not null) sb.AppendLine($"Основні числа: KS_BENCH_BASE={baseName} (v16 — усе нове після v1.6 вимкнено, no7 — без Ж7)");
        var lists = new[] { Lang.En, Lang.Uk, Lang.Ru }.ToDictionary(l => l,
            l => File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "dict", l.Code() + ".txt")));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        foreach (var (lang, words) in lists) LanguageModel.FromWords(lang, words);
        long cold = sw.ElapsedMilliseconds;
        sw.Restart();
        foreach (var (lang, words) in lists) LanguageModel.FromWords(lang, words);
        sb.AppendLine(inv, $"Побудова моделей трьох мов (без читання файлів): перший раз {cold} мс, повторно {sw.ElapsedMilliseconds} мс");
        sb.AppendLine(inv, $"Файлів: {corpus.Files} (навчальних {corpus.TrainFiles}). Слів, які не вдалося набрати таблицею: {corpus.Skipped}");
        foreach (var (name, part, runs) in new[] { ("навчальна", corpus.Train, corpus.TrainRuns), ("контрольна", corpus.Test, corpus.TestRuns) })
        {
            sb.Append(inv, $"  {name}:");
            foreach (var lang in new[] { Lang.En, Lang.Uk, Lang.Ru })
                sb.Append(inv, $" {lang.Code()} {part.Where(t => t.Lang == lang).Sum(t => (long)t.Count)}");
            sb.AppendLine(inv, $"; рядків для набору {runs.Count}");
        }
        // Ж8: справжні англійські одруківки (KS_TYPOS — файл «помилкове->правильне», як у списку Вікіпедії).
        var realTypos = new List<Token>();
        if (Environment.GetEnvironmentVariable("KS_TYPOS") is { Length: > 0 } typoPath)
        {
            var en = TableFor(Lang.En).Entries.OrderBy(e => e.Shift).GroupBy(e => e.Ch).ToDictionary(g => g.Key, g => new KeyStroke(g.First().Vk, g.First().Shift, false));
            foreach (var line in File.ReadLines(typoPath))
            {
                int arrow = line.IndexOf("->", StringComparison.Ordinal);
                if (arrow <= 0) continue;
                var w = line[..arrow].Trim();
                if (w.Length < 3 || !w.All(ch => ch is >= 'a' and <= 'z')) continue;
                realTypos.Add(new Token(w, Lang.En, w.Select(ch => en[ch]).ToArray(), 1));
            }
            realTypos = realTypos.DistinctBy(t => t.Text).ToList();
        }
        sb.AppendLine(inv, $"Прибрано як сміття: {string.Join(", ", TestData.Models.Select(m => $"{m.Key.Code()} {m.Value.JunkRemoved}"))}");
        sb.AppendLine();

        foreach (bool russian in new[] { false, true })
        {
            sb.AppendLine(russian ? "=== Мови: EN + UK + RU ===" : "=== Мови: EN + UK ===");
            foreach (var (name, part, runs, files) in new[] { ("КОНТРОЛЬНА", corpus.Test, corpus.TestRuns, corpus.TestRunFiles), ("навчальна", corpus.Train, corpus.TrainRuns, corpus.TrainRunFiles) })
            {
                sb.AppendLine(inv, $"--- {name} частина ---");
                Describe(sb, Run(part, russian, baseTune));
                var typos = Run(part == corpus.Test ? corpus.TestTypos : corpus.TrainTypos, russian, baseTune);
                if (realTypos.Count > 0 && part == corpus.Test)
                {
                    var real = Run(realTypos, russian, null);
                    var v16 = Run(realTypos, russian, AsV16);
                    sb.AppendLine(inv, $"Справжні одруківки EN ({real.Tokens} слів): змінено набраних правильно {Pct(real.False, real.Tokens)}% (v1.6: {Pct(v16.False, v16.Tokens)}%), виправлено не в тій розкладці {Pct(real.Fixed, real.WrongTokens)}% (v1.6: {Pct(v16.Fixed, v16.WrongTokens)}%)");
                }
                sb.AppendLine(inv, $"Одруківки (синтетичні, слова від 6 літер): набрано правильно {typos.Tokens}, змінено {typos.False} ({Pct(typos.False, typos.Tokens)}%); не в тій розкладці {typos.WrongTokens}, виправлено {Pct(typos.Fixed, typos.WrongTokens)}%, не в ту мову {Pct(typos.OtherLang, typos.WrongTokens)}%");
                sb.AppendLine("  Хибно змінені одруківки: " + Top(typos.FalseWords));
                // Апостроф і дефіс усередині слова: раніше стенд їх пропускав зовсім.
                var inner = Run(part == corpus.Test ? corpus.TestInner : corpus.TrainInner, russian, baseTune);
                sb.AppendLine(inv, $"Слова з апострофом чи дефісом усередині: набрано правильно {inner.Tokens}, змінено {inner.False} ({Pct(inner.False, inner.Tokens)}%); не в тій розкладці {inner.WrongTokens}, виправлено {Pct(inner.Fixed, inner.WrongTokens)}%, пропущено {Pct(inner.Missed, inner.WrongTokens)}%");
                sb.AppendLine("  Пропуски серед них: " + Top(inner.MissedWords));
                DescribeSeq(sb, RunSeq(runs, russian, baseTune, null, files));
                sb.AppendLine();
            }
            if (grid)
            {
                sb.AppendLine("Варіанти (навчальна частина): хибних,% | пропусків,% | не в ту мову,% | посл.: лишилось,% | змінено правильних,% | одруківки: змінено,% виправлено,%");
                // Розбір невиправленого — лише на навчальній частині (KS_BENCH_DUMP=файл поза репозиторієм).
                var dumpPath = Environment.GetEnvironmentVariable("KS_BENCH_DUMP");
                if (!string.IsNullOrWhiteSpace(dumpPath))
                {
                    Dump = new StringBuilder();
                    // KS_BENCH_DUMP_VARIANT — назва варіанта сітки (початок), з яким робити розбір; інакше «як зараз».
                    var want = Environment.GetEnvironmentVariable("KS_BENCH_DUMP_VARIANT");
                    var v = Variants().FirstOrDefault(x => !string.IsNullOrEmpty(want) && x.Name.StartsWith(want, StringComparison.Ordinal));
                    RunSeq(corpus.TrainRuns, russian, v.Tune, v.Engine, corpus.TrainRunFiles);
                    File.WriteAllText(dumpPath + (russian ? ".ru.txt" : ".txt"), Dump.ToString(), new UTF8Encoding(true));
                    Dump = null;
                }
                foreach (var (name, tune, engine) in Variants())
                {
                    // Статичні вимикачі варіантів (K-04, K-03) — щоразу з початкового стану.
                    Detector.StripAfterBracket = true;
                    LanguageModel.UseTechWords = true;
                    LanguageModel.StrictUkApostrophe = true;
                    var t = Run(corpus.Train, russian, tune);
                    var s = RunSeq(corpus.TrainRuns, russian, tune, engine, corpus.TrainRunFiles);
                    var ty = Run(corpus.TrainTypos, russian, tune);
                    sb.AppendLine(inv, $"  {name,-44} {Pct(t.False, t.Tokens),6} {Pct(t.Missed, t.WrongTokens),7} {Pct(t.OtherLang, t.WrongTokens),6} | {Pct(s.WordsLeft, s.Words),7} {Pct(s.CorrectChanged, s.CorrectWords),6} | {Pct(ty.False, ty.Tokens),6} {Pct(ty.Fixed, ty.WrongTokens),6}");
                }
                sb.AppendLine();
            }
        }
        if (grid)
            foreach (int f in new[] { 5, 20 })
                sb.AppendLine(inv, $"Ж6 (×{f}, +0.3): з українського словника прибрано {Cleaned(f, 0.3, false)[Lang.Uk].ForeignRemoved} слів");
        File.WriteAllText(Path.GetFullPath(outPath), sb.ToString(), new UTF8Encoding(true));
    }

    /// <summary>Варіанти порогів для сітки. Змінювати під час підбору; рахуються лише на навчальній частині.</summary>
    private static IEnumerable<(string Name, Action<Detector>? Tune, Action<EngineOptions>? Engine)> Variants()
    {
        yield return ("як зараз", null, null);
        yield return ("без попередніх слів", null, o => o.FixPrecedingWords = false);
        yield return ("без скорочень", d => d.UseAbbreviations = false, null);
        yield return ("без форм слова", d => d.FormRankFactor = 0, null);
        // Сітки v1.5–v1.6 (UK/RU, Ж13, Ж17) — в історії git; тут лише пункти, які підбираються зараз.
        yield return ("Ж13: без групи", d => d.JointThreshold = double.PositiveInfinity, null);
        yield return ("усе нове вимкнено (як v1.6)", AsV16, null);
        yield return ("без правил аудиту А1–А6 (як v1.7.1)", AsV171, null);
        yield return ("без А1: дві великі й поза словником", d => d.TwoCapitalsNeedWord = false, null);
        yield return ("без А2: сміття на краях", d => d.RejectJunkEdges = false, null);
        yield return ("без А3: мішаний регістр", d => d.UseCamelCase = false, null);
        foreach (int cr in new[] { 10000, 100000 })
            yield return ($"А3: частини до {cr}", d => d.CamelPartRank = cr, null);
        yield return ("без А4: абревіатура за формою", d => d.UseAcronymShape = false, null);
        yield return ("без А5: знак в обох прочитаннях", d => d.SharedTrailingMarks = false, null);
        yield return ("без А6: апостроф у словоформах", d => d.ApostropheFreeFormScore = false, null);
        yield return ("без K-04: знаки після дужки", d => Detector.StripAfterBracket = false, null);
        yield return ("без K-03: технічні слова", d => LanguageModel.UseTechWords = false, null);
        yield return ("без апострофа лише перед я, ю, є, ї", d => LanguageModel.StrictUkApostrophe = false, null);
        yield return ("без K-10: слова зі знаків у групі", d => d.FollowPunctuationWords = false, null);
        yield return ("словник сеансу (з правильно набраних рядків)", d => d.UseSessionWords = true, null);
        yield return ("без Ж4", d => d.ShortRankLimit3 = 0, null);
        yield return ("без Ж9", d => d.TypoRankLimit = 0, null);
        yield return ("без Ж14", d => d.SingleGainThreshold = double.PositiveInfinity, null);
        yield return ("без Ж7", d => d.UseForms = false, null);
        foreach (int r in new[] { 20000, 50000 })
            yield return ($"Ж7: ранг словоформи {r}", d => d.FormLookupRank = r, null);
        yield return ("Ж7: без відсіву за триграмами", d => d.FormMinScore = double.NegativeInfinity, null);
        foreach (double s in new[] { -3.5, -2.75 })
            yield return ($"Ж7: словоформа лише з Score ≥ {s}", d => d.FormMinScore = s, null);
        foreach (int n in new[] { 1, 2, 3 })
            foreach (double b in new[] { 0.0, 4.0 })
                yield return ($"Ж15: мова вікна від {n} літер, фора {b}", d => { d.WindowHintBonus = b; d.WindowHintMinLetters = n; }, o => o.UseWindowLanguage = true);
        yield return ("Ж4: і для англійської цілі", d => d.ShortRankLimit3CyrillicOnly = false, null);
        foreach (double m in new[] { double.NegativeInfinity, 0.5, 1.0 })
            yield return ($"Ж9: запас триграм {m}", d => d.TypoMargin = m, null);
        foreach (double g in new[] { 6.0, 10.0 })
            yield return ($"Ж14: виграш поодинці {g}", d => d.SingleGainThreshold = g, null);
        // Ж7: точні словоформи замість фільтра Блума (KS_FORMS — тека з {en,uk,ru}.txt, словоформа на рядок):
        // скільки коштують хибні «так» фільтра.
        if (Environment.GetEnvironmentVariable("KS_FORMS") is { Length: > 0 } formsDir)
        {
            yield return ("Ж7: точні словоформи без фільтра", d => d.FormLookup = Forms(formsDir), null);
            foreach (int keep in new[] { 1000, 10000 })
                yield return ($"Ж7: частотний лише зі словоформ (з {keep})", d => d.SetModels(FilteredByForms(formsDir, keep)), null);
        }
        // Ж5: частоти замість рангу (KS_DICT_FREQ — тека з {en,uk,ru}.txt «слово кількість»).
        if (Environment.GetEnvironmentVariable("KS_DICT_FREQ") is { Length: > 0 } freq)
        {
            yield return ("Ж5: частоти", d => d.SetModels(FreqModels(freq)), null);
        }
        foreach (var alt in (Environment.GetEnvironmentVariable("KS_DICT_ALT") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            yield return ($"словник {Path.GetFileName(alt)}", d => d.SetModels(ModelsFrom(alt)), null);
    }

    private static readonly Dictionary<string, IReadOnlyDictionary<Lang, LanguageModel>> DirCache = new();

    /// <summary>Вимкнути все, що додано після v1.6 (для порівняння «до/після» на тому самому корпусі).</summary>
    internal static void AsV16(Detector d)
    {
        d.ShortRankLimit3 = 0;
        d.TypoRankLimit = 0;
        d.SingleGainThreshold = double.PositiveInfinity;
        d.WindowHintBonus = double.NegativeInfinity;
        d.UseForms = false;
        AsV171(d);
    }

    /// <summary>Вимкнути правила аудиту 2026-11-11 (А1–А6 і далі): як було у v1.7.1.</summary>
    internal static void AsV171(Detector d)
    {
        d.TwoCapitalsNeedWord = false;
        d.RejectJunkEdges = false;
        d.UseCamelCase = false;
        d.UseAcronymShape = false;
        d.SharedTrailingMarks = false;
        d.ApostropheFreeFormScore = false;
        d.FollowPunctuationWords = false;
        d.UseSessionWords = false;
        Detector.StripAfterBracket = false;
        LanguageModel.UseTechWords = false;
        LanguageModel.StrictUkApostrophe = false;
    }

    private static Func<Lang, string, bool>? FormsCache;

    /// <summary>Ж7: словоформи орфографічних словників (у пам'яті стенда).</summary>
    public static Func<Lang, string, bool> Forms(string dir)
    {
        if (FormsCache is not null) return FormsCache;
        var sets = new Dictionary<Lang, HashSet<string>>();
        foreach (var lang in new[] { Lang.En, Lang.Uk, Lang.Ru })
            sets[lang] = new HashSet<string>(File.ReadLines(Path.Combine(dir, lang.Code() + ".txt")), StringComparer.Ordinal);
        return FormsCache = (lang, w) => sets.TryGetValue(lang, out var s) && (s.Contains(w) || (w.Contains('\'') && s.Contains(w.Replace("'", ""))));
    }

    /// <summary>Ж7: частотні списки, з яких прибрано слова (з рангом гіршим за keep), відсутні в орфографічному словнику.</summary>
    public static IReadOnlyDictionary<Lang, LanguageModel> FilteredByForms(string dir, int keep)
    {
        var key = $"forms:{keep}";
        if (DirCache.TryGetValue(key, out var cached)) return cached;
        var forms = Forms(dir);
        var src = Path.Combine(AppContext.BaseDirectory, "dict");
        var result = new Dictionary<Lang, LanguageModel>();
        foreach (var lang in new[] { Lang.En, Lang.Uk, Lang.Ru })
            result[lang] = LanguageModel.FromWords(lang, File.ReadLines(Path.Combine(src, lang.Code() + ".txt"))
                .Select((w, i) => (w, i)).Where(p => p.i < keep || forms(lang, p.w.Trim())).Select(p => p.w));
        return DirCache[key] = result;
    }

    /// <summary>Ж5: моделі з частотних списків.</summary>
    public static IReadOnlyDictionary<Lang, LanguageModel> FreqModels(string dir)
    {
        var key = "freq:" + dir;
        if (DirCache.TryGetValue(key, out var cached)) return cached;
        var result = new Dictionary<Lang, LanguageModel>();
        foreach (var lang in new[] { Lang.En, Lang.Uk, Lang.Ru })
            result[lang] = LanguageModel.FromCounts(lang, File.ReadLines(Path.Combine(dir, lang.Code() + ".txt")));
        return DirCache[key] = result;
    }

    /// <summary>Ж6: свіжі моделі, з українського словника прибрано російські слова (і навпаки, якщо both).</summary>
    public static IReadOnlyDictionary<Lang, LanguageModel> Cleaned(int factor, double margin, bool both)
    {
        var key = $"clean:{factor}:{margin}:{both}";
        if (DirCache.TryGetValue(key, out var cached)) return cached;
        var dir = Path.Combine(AppContext.BaseDirectory, "dict");
        var result = new Dictionary<Lang, LanguageModel>();
        foreach (var lang in new[] { Lang.En, Lang.Uk, Lang.Ru })
            result[lang] = LanguageModel.FromWords(lang, File.ReadLines(Path.Combine(dir, lang.Code() + ".txt")));
        var uk = result[Lang.Uk];
        var ru = result[Lang.Ru];
        if (both)
        {
            // Обидва напрямки рахуються за початковими словниками: спершу знайти, потім прибирати.
            var ruCopy = LanguageModel.FromWords(Lang.Ru, File.ReadLines(Path.Combine(dir, "ru.txt")));
            uk.RemoveForeign(ruCopy, factor, margin);
            var ukCopy = LanguageModel.FromWords(Lang.Uk, File.ReadLines(Path.Combine(dir, "uk.txt")));
            ru.RemoveForeign(ukCopy, factor, margin);
        }
        else uk.RemoveForeign(ru, factor, margin);
        return DirCache[key] = result;
    }

    /// <summary>Моделі зі словників з іншої теки (порівняння розмірів словника); теку задає KS_DICT_ALT.</summary>
    public static IReadOnlyDictionary<Lang, LanguageModel> ModelsFrom(string dir)
    {
        if (DirCache.TryGetValue(dir, out var cached)) return cached;
        var result = new Dictionary<Lang, LanguageModel>();
        foreach (var lang in new[] { Lang.En, Lang.Uk, Lang.Ru })
            result[lang] = LanguageModel.FromWords(lang, File.ReadLines(Path.Combine(dir, lang.Code() + ".txt")));
        return DirCache[dir] = result;
    }

    public static string Pct(long part, long whole) =>
        whole == 0 ? "-" : (100.0 * part / whole).ToString("0.00", CultureInfo.InvariantCulture);

    private static void Describe(StringBuilder sb, Totals t)
    {
        var inv = CultureInfo.InvariantCulture;
        sb.AppendLine(inv, $"По словах. Набрано правильно: {t.Tokens} ({t.Unique} різних).");
        sb.AppendLine(inv, $"  Хибно виправлено: {t.False} ({Pct(t.False, t.Tokens)}%), різних слів {t.FalseUnique}");
        sb.AppendLine(inv, $"Набрано не в тій розкладці: {t.WrongTokens} спроб.");
        sb.AppendLine(inv, $"  Виправлено правильно: {t.Fixed} ({Pct(t.Fixed, t.WrongTokens)}%)");
        sb.AppendLine(inv, $"  Пропущено: {t.Missed} ({Pct(t.Missed, t.WrongTokens)}%)");
        sb.AppendLine(inv, $"  Виправлено не в ту мову: {t.OtherLang} ({Pct(t.OtherLang, t.WrongTokens)}%)");
        string[] bands = { "1 літера", "2–3 літери", "4 і більше" };
        for (int i = 0; i < bands.Length; i++)
            sb.AppendLine(inv, $"    {bands[i]}: спроб {t.BandTried[i]}, пропущено {Pct(t.BandMissed[i], t.BandTried[i])}%");
        sb.AppendLine(inv, $"    зі знаком на краю: спроб {t.MarkTried}, пропущено {Pct(t.MarkMissed, t.MarkTried)}%");
        sb.AppendLine("  Найчастіші хибні виправлення: " + Top(t.FalseWords));
        sb.AppendLine("  Найчастіші пропуски: " + Top(t.MissedWords));
        sb.AppendLine("  Найчастіші «не в ту мову»: " + Top(t.OtherWords));
    }

    private static void DescribeSeq(StringBuilder sb, SeqTotals s)
    {
        var inv = CultureInfo.InvariantCulture;
        sb.AppendLine(inv, $"Послідовністю. Рядків не в тій розкладці: {s.Runs}, слів {s.Words}.");
        sb.AppendLine(inv, $"  Лишилось невиправленими: {s.WordsLeft} слів ({Pct(s.WordsLeft, s.Words)}%); рядків виправлено повністю {Pct(s.RunsAllFixed, s.Runs)}%");
        string[] bands = { "1 літера", "2–3 літери", "4 і більше" };
        for (int i = 0; i < bands.Length; i++)
            sb.AppendLine(inv, $"    {bands[i]}: слів {s.BandWords[i]}, лишилось {Pct(s.BandLeft[i], s.BandWords[i])}%");
        sb.AppendLine(inv, $"    рядки з одного слова: {s.SingleRuns}, лишилось {Pct(s.SingleLeft, s.SingleRuns)}%; у рядках від 2 слів: слів {s.MultiWords}, лишилось {Pct(s.MultiLeft, s.MultiWords)}%");
        sb.AppendLine(inv, $"  Перше слово серії (рядки від 3 слів, {s.LongRuns}): розкладку перемкнуто на 1-му слові {Pct(s.SwitchWithin[1], s.LongRuns)}%, до 2-го {Pct(s.SwitchWithin[2], s.LongRuns)}%, до 3-го {Pct(s.SwitchWithin[3], s.LongRuns)}%");
        sb.AppendLine(inv, $"  Набрано правильно: {s.CorrectWords} слів, змінено {s.CorrectChanged} ({Pct(s.CorrectChanged, s.CorrectWords)}%): {Top(s.ChangedWords)}");
    }

    private static string Top(Dictionary<string, long> words) =>
        words.Count == 0
            ? "немає"
            : string.Join(", ", words.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal).Take(25)
                .Select(p => $"{p.Key} ×{p.Value}"));

    private static int Band(string text)
    {
        int letters = text.Count(char.IsLetter);
        return letters <= 1 ? 0 : letters <= 3 ? 1 : 2;
    }

    /// <summary>Розкладки стенда: справжні з Windows (KS_BENCH_LAYOUTS=windows) або таблиці з тестів.</summary>
    private static readonly Lazy<IReadOnlyList<ILayoutTable>> TablesLazy = new(() =>
    {
        if (!UsesWindowsLayouts) return FakeLayouts.All;
        var service = new KeySwitcher.Layouts.LayoutService();
        foreach (var lang in new[] { Lang.En, Lang.Uk, Lang.Ru })
            if (!service.Has(lang)) throw new InvalidOperationException($"KS_BENCH_LAYOUTS=windows: немає розкладки {lang.Code()}");
        return service.BuildTables().ToList();
    });

    private static bool UsesWindowsLayouts =>
        string.Equals(Environment.GetEnvironmentVariable("KS_BENCH_LAYOUTS"), "windows", StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<ILayoutTable> Tables => TablesLazy.Value;

    private static ILayoutTable TableFor(Lang lang) => Tables.First(t => t.Lang == lang);

    private static readonly Lazy<Converter> ConvLazy = new(() => new Converter(Tables));
    private static Converter Conv => ConvLazy.Value;

    public static Detector NewDetector(bool russian, Action<Detector>? tune, out EngineOptions options)
    {
        options = new EngineOptions { RussianEnabled = russian };
        var detector = new Detector(Conv, options, TestData.Models);
        // Словник сеансу вчився б на рядках, набраних не в тій розкладці й не виправлених (у житті людина їх
        // виправить сама), — тому типово вимкнено; варіант «словник сеансу» вмикає його.
        detector.UseSessionWords = false;
        tune?.Invoke(detector);
        return detector;
    }

    public static Totals Run(List<Token> tokens, bool russian, Action<Detector>? tune)
    {
        var detector = NewDetector(russian, tune, out _);
        var langs = russian ? new[] { Lang.En, Lang.Uk, Lang.Ru } : new[] { Lang.En, Lang.Uk };
        var totals = new Totals();
        foreach (var token in tokens)
        {
            if (!langs.Contains(token.Lang)) continue;
            totals.Tokens += token.Count;
            totals.Unique++;
            if (detector.Decide(token.Keys, token.Lang) is not null)
            {
                totals.False += token.Count;
                totals.FalseUnique++;
                totals.FalseWords[token.Text] = token.Count;
            }
            bool mark = !char.IsLetter(token.Text[0]) || !char.IsLetter(token.Text[^1]);
            foreach (var source in langs)
            {
                if (source == token.Lang) continue;
                // Українська й російська розкладки майже збігаються: помилку між ними людина не робить
                // розкладкою (вона просто пише іншою мовою), тому міряємо лише пари з англійською.
                if (source != Lang.En && token.Lang != Lang.En) continue;
                totals.WrongTokens += token.Count;
                int band = Band(token.Text);
                totals.BandTried[band] += token.Count;
                if (mark) totals.MarkTried += token.Count;
                var decided = detector.Decide(token.Keys, source);
                if (decided == token.Lang) totals.Fixed += token.Count;
                else if (decided is null)
                {
                    totals.Missed += token.Count;
                    totals.BandMissed[band] += token.Count;
                    if (mark) totals.MarkMissed += token.Count;
                    totals.MissedWords.TryGetValue(token.Text, out long n);
                    totals.MissedWords[token.Text] = n + token.Count;
                }
                else if (IsSameText(token, decided.Value)) totals.Fixed += token.Count;
                else
                {
                    totals.OtherLang += token.Count;
                    totals.OtherWords.TryGetValue(token.Text, out long n);
                    totals.OtherWords[token.Text] = n + token.Count;
                }
            }
        }
        return totals;
    }

    /// <summary>Слово однаково пишеться українською і російською — будь-яка з них правильна.</summary>
    private static bool IsSameText(Token token, Lang decided) =>
        token.Lang != Lang.En && decided != Lang.En
        && Converter.Render(token.Keys, TableFor(decided)) == token.Text;

    private sealed class SimContext : IEngineContext
    {
        public long NowMs { get; set; } = 1000;
        public nint ForegroundWindow => 1;
        public Lang? CurrentLanguage { get; set; }
        public bool IsAutoSuppressed => false;
    }

    /// <summary>
    /// Набрати слова клавішами через SwitchEngine, починаючи з розкладки start; заміни виконуються над текстом,
    /// як це робить хост. Повертає підсумковий текст і номер слова (з 1), на якому вперше спрацювало автовиправлення.
    /// </summary>
    public static string Simulate(Detector detector, EngineOptions options, IReadOnlyList<Token> words, Lang start,
        out int firstSwitch, Lang? windowLang = null)
    {
        var ctx = new SimContext { CurrentLanguage = start };
        var engine = new SwitchEngine(Conv, detector, options, ctx);
        if (windowLang is Lang wl) engine.NoteWindowLanguage(ctx.ForegroundWindow, wl);
        var text = new StringBuilder();
        int switchAt = 0;
        int word = 0;

        void Apply(EngineResult r)
        {
            foreach (var c in r.Commands)
                if (c is ReplaceCommand rc)
                {
                    text.Length = Math.Max(0, text.Length - rc.Backspaces);
                    text.Append(rc.Text);
                    ctx.CurrentLanguage = rc.SwitchTo;
                    if (rc.Kind == ReplaceKind.Auto && switchAt == 0) switchAt = word;
                }
        }

        void Press(KeyStroke k, char? literal)
        {
            if (k.Shift) engine.OnKeyDown(VirtualKeys.LShift);
            var down = engine.OnKeyDown(k.Vk);
            if (!down.Swallow)
                text.Append(literal ?? Conv.Render(new[] { k }, ctx.CurrentLanguage!.Value)[0]);
            Apply(down);
            Apply(engine.OnKeyUp(k.Vk));
            if (k.Shift) engine.OnKeyUp(VirtualKeys.LShift);
            ctx.NowMs += 150;
        }

        foreach (var w in words)
        {
            word++;
            foreach (var k in w.Keys) Press(k, null);
            Press(new KeyStroke(VirtualKeys.Space, false, false), ' ');
        }
        firstSwitch = switchAt;
        return text.ToString();
    }

    private static StringBuilder? Dump;

    public static SeqTotals RunSeq(List<Token[]> runs, bool russian, Action<Detector>? tune, Action<EngineOptions>? engineTune,
        List<int>? files = null)
    {
        var detector = NewDetector(russian, tune, out var options);
        engineTune?.Invoke(options);
        var totals = new SeqTotals();
        Lang? previous = null;
        for (int r = 0; r < runs.Count; r++)
        {
            var run = runs[r];
            var lang = run[0].Lang;
            // Ж15: мова вікна — мова попереднього рядка того самого файла (як у чаті, де щойно писали).
            Lang? windowLang = files is not null && r > 0 && files[r] == files[r - 1] ? previous : null;
            if (lang == Lang.Ru && !russian) { previous = null; continue; }
            previous = lang;
            var wrong = lang == Lang.En ? Lang.Uk : Lang.En;

            detector.SessionLearning = false;
            var typed = Simulate(detector, options, run, wrong, out int firstSwitch, windowLang).Split(' ');
            detector.SessionLearning = true;
            totals.Runs++;
            int left = 0;
            for (int i = 0; i < run.Length; i++)
            {
                int band = Band(run[i].Text);
                totals.Words++;
                totals.BandWords[band]++;
                bool ok = typed.Length == run.Length + 1 && Same(typed[i], run[i]);
                if (!ok) { left++; totals.BandLeft[band]++; }
            }
            totals.WordsLeft += left;
            if (run.Length == 1) { totals.SingleRuns++; totals.SingleLeft += left; }
            else { totals.MultiWords += run.Length; totals.MultiLeft += left; }
            if (left == 0) totals.RunsAllFixed++;
            else Dump?.AppendLine(string.Join(' ', run.Select(t => t.Text)) + "  =>  " + string.Join(' ', typed));
            if (run.Length >= 3)
            {
                totals.LongRuns++;
                for (int n = 1; n <= 3; n++)
                    if (firstSwitch >= 1 && firstSwitch <= n) totals.SwitchWithin[n]++;
            }

            var correct = Simulate(detector, options, run, lang, out _, windowLang).Split(' ');
            for (int i = 0; i < run.Length; i++)
            {
                totals.CorrectWords++;
                if (correct.Length != run.Length + 1 || correct[i] != run[i].Text)
                {
                    Dump?.AppendLine("ХИБНО: " + string.Join(' ', run.Select(t => t.Text)) + "  =>  " + string.Join(' ', correct));
                    totals.CorrectChanged++;
                    totals.ChangedWords.TryGetValue(run[i].Text, out long n);
                    totals.ChangedWords[run[i].Text] = n + 1;
                }
            }
        }
        return totals;
    }

    private static bool Same(string typed, Token token) => typed == token.Text;

    private static readonly Regex CodeSpan = new("`[^`]*`", RegexOptions.Compiled);
    private static readonly Regex Url = new(@"\S+://\S+|\S+@\S+\.\S+", RegexOptions.Compiled);
    private const string EdgeMarks = ".,!?;:\"()";
    private const int MaxRun = 40;

    /// <summary>Стабільний (між запусками) хеш шляху: FNV-1a.</summary>
    private static bool IsTrain(string path)
    {
        uint h = 2166136261;
        foreach (char ch in Path.GetFullPath(path).Replace('\\', '/').ToLowerInvariant())
        {
            h ^= ch;
            h *= 16777619;
        }
        return h % 10 < 7;
    }

    public static Corpus LoadCorpus(string[] dirs)
    {
        var maps = new Dictionary<Lang, Dictionary<char, KeyStroke>>();
        foreach (var table in Tables)
        {
            var map = new Dictionary<char, KeyStroke>();
            foreach (var e in table.Entries.OrderBy(e => e.Shift))
                map.TryAdd(e.Ch, new KeyStroke(e.Vk, e.Shift, false));
            maps[table.Lang] = map;
        }

        var corpus = new Corpus();
        var counts = new[] { new Dictionary<(string, Lang), int>(), new Dictionary<(string, Lang), int>() };
        var innerCounts = new[] { new Dictionary<(string, Lang), int>(), new Dictionary<(string, Lang), int>() };
        // KS_BENCH_KEEP_NUMBERS=1: число (рік, сума) не рве рядок — як у житті, де після «2026» пишуть далі.
        // Типово вимкнено, щоб числа збігались з попередніми звітами.
        bool keepNumbers = Environment.GetEnvironmentVariable("KS_BENCH_KEEP_NUMBERS") == "1";
        var tokenOf = new Dictionary<(string, Lang), Token>();
        Token Make(string word, Lang lang)
        {
            if (!tokenOf.TryGetValue((word, lang), out var t))
                tokenOf[(word, lang)] = t = new Token(word, lang, word.Select(ch => maps[lang][ch]).ToArray(), 0);
            return t;
        }

        foreach (var dir in dirs)
        {
            var paths = File.Exists(dir)
                ? new[] { dir }
                : Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories)
                    .Where(p => p.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
                    .ToArray();
            foreach (var path in paths)
            {
                corpus.Files++;
                bool train = IsTrain(path);
                if (train) corpus.TrainFiles++;
                var runs = train ? corpus.TrainRuns : corpus.TestRuns;
                var runFiles = train ? corpus.TrainRunFiles : corpus.TestRunFiles;
                int fileNo = corpus.Files;
                var count = counts[train ? 0 : 1];
                bool ruFile = Path.GetFileName(path).StartsWith("ru", StringComparison.OrdinalIgnoreCase);
                bool fence = false, front = false;
                int lineNo = 0;
                foreach (var raw in File.ReadLines(path))
                {
                    // Службова шапка Markdown (YAML між «---») — не текст, який хтось набирає.
                    if (++lineNo == 1 && raw.Trim() == "---") { front = true; continue; }
                    if (front) { if (raw.Trim() == "---") front = false; continue; }
                    if (raw.TrimStart().StartsWith("```", StringComparison.Ordinal)) { fence = !fence; continue; }
                    if (fence) continue;
                    var line = Url.Replace(CodeSpan.Replace(raw, " "), " ");
                    var run = new List<Token>();
                    void Flush()
                    {
                        if (run.Count > 0) { runs.Add(run.ToArray()); runFiles.Add(fileNo); }
                        run.Clear();
                    }
                    foreach (var piece in line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                    {
                        var word = piece.Trim('*', '_', '#', '|', '>', '<', '[', ']', '«', '»', '—', '–', '-', '…', '„', '“', '”', '’');
                        if (word.Length == 0) continue;
                        if (keepNumbers && word.All(ch => char.IsDigit(ch) || ".,:%".Contains(ch))) continue;
                        var lang = Classify(word, ruFile);
                        if (lang is null) { Flush(); continue; } // числа, розмітка, змішані письмена
                        if (InnerWord(word, lang.Value, maps[lang.Value]) is string innerWord)
                        {
                            var ic = innerCounts[train ? 0 : 1];
                            ic.TryGetValue((innerWord, lang.Value), out int k);
                            ic[(innerWord, lang.Value)] = k + 1;
                        }
                        bool ok = true;
                        int first = 0, last = word.Length - 1;
                        while (first <= last && !char.IsLetter(word[first])) first++;
                        while (last >= first && !char.IsLetter(word[last])) last--;
                        for (int i = 0; i < word.Length; i++)
                        {
                            char ch = word[i];
                            bool inner = i >= first && i <= last;
                            // Знак усередині (домен, «e.g.») — це не одне слово.
                            if (!(char.IsLetter(ch) || (!inner && EdgeMarks.Contains(ch))) || !maps[lang.Value].ContainsKey(ch)) { ok = false; break; }
                        }
                        if (!ok) { corpus.Skipped++; Flush(); continue; }
                        count.TryGetValue((word, lang.Value), out int n);
                        count[(word, lang.Value)] = n + 1;
                        if (run.Count > 0 && run[0].Lang != lang.Value) Flush();
                        run.Add(Make(word, lang.Value));
                        if (run.Count == MaxRun) Flush();
                    }
                    Flush();
                }
            }
        }

        corpus.TrainInner.AddRange(innerCounts[0].Select(p => Make(p.Key.Item1, p.Key.Item2) with { Count = p.Value }));
        corpus.TestInner.AddRange(innerCounts[1].Select(p => Make(p.Key.Item1, p.Key.Item2) with { Count = p.Value }));
        corpus.Train.AddRange(counts[0].Select(p => Make(p.Key.Item1, p.Key.Item2) with { Count = p.Value }));
        corpus.Test.AddRange(counts[1].Select(p => Make(p.Key.Item1, p.Key.Item2) with { Count = p.Value }));
        foreach (var (src, dst) in new[] { (corpus.Train, corpus.TrainTypos), (corpus.Test, corpus.TestTypos) })
            foreach (var t in src)
                if (Typo(t.Text) is string typo && Classify(typo, t.Lang == Lang.Ru) == t.Lang)
                    dst.Add(Make(typo, t.Lang) with { Count = t.Count });
        return corpus;
    }

    /// <summary>
    /// Слово з апострофом чи дефісом усередині (зв'язок, don't, будь-який), яке можна набрати таблицею;
    /// типографський апостроф зводиться до звичайного. null — не таке слово.
    /// </summary>
    private static string? InnerWord(string word, Lang lang, Dictionary<char, KeyStroke> map)
    {
        var w = word.Trim('.', ',', ';', ':', '!', '?', '(', ')', '"').Replace('’', '\'').Replace('ʼ', '\'');
        if (w.Length < 3 || !char.IsLetter(w[0]) || !char.IsLetter(w[^1])) return null;
        if (!w.Contains('\'') && !w.Contains('-')) return null;
        foreach (char ch in w)
            if (!(char.IsLetter(ch) || ch is '\'' or '-') || !map.ContainsKey(ch)) return null;
        return w;
    }

    /// <summary>
    /// Ж9: детермінована одна одруківка в слові від 6 літер (лише літери): перестановка двох сусідніх, пропуск або
    /// подвоєння літери всередині. null — слово не підходить.
    /// </summary>
    private static string? Typo(string word)
    {
        if (word.Length < 6 || !word.All(char.IsLetter)) return null;
        uint h = 2166136261;
        foreach (char ch in word) { h ^= ch; h *= 16777619; }
        int pos = 1 + (int)(h % (uint)(word.Length - 2)); // не перша й не остання
        string result = (h / 7 % 3) switch
        {
            0 => word[..pos] + word[pos + 1] + word[pos] + word[(pos + 2)..],
            1 => word.Remove(pos, 1),
            _ => word.Insert(pos, word[pos].ToString()),
        };
        return result == word ? null : result;
    }

    private static Lang? Classify(string word, bool ruFile)
    {
        bool latin = false, cyr = false, ruOnly = false, ukOnly = false;
        foreach (char ch in word)
        {
            if (!char.IsLetter(ch)) continue;
            if (ch is >= 'a' and <= 'z' or >= 'A' and <= 'Z') latin = true;
            else if (ch is >= 'Ѐ' and <= 'ӿ')
            {
                cyr = true;
                char low = char.ToLowerInvariant(ch);
                if ("ыэъё".Contains(low)) ruOnly = true;
                if ("іїєґ".Contains(low)) ukOnly = true;
            }
            else return null;
        }
        if (latin == cyr) return null;
        if (latin) return Lang.En;
        if (ruFile) return ukOnly ? null : Lang.Ru;
        return ruOnly ? null : Lang.Uk;
    }
}
