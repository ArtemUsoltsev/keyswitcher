namespace KeySwitcher.Core;

/// <summary>
/// Словник (частотний ранг), бачені біграми й модель триграм однієї мови (розділ 7.3).
/// Слова зберігаються компактно: один масив символів і хеш-таблиця індексів, без окремого об'єкта на слово
/// (100 000 слів — ~3 МБ замість ~8 МБ). Пошук і оцінка слова не виділяють пам'яті.
/// </summary>
public sealed class LanguageModel
{
    public Lang Lang { get; }

    private readonly WordTable _words;
    private readonly HashSet<int> _seenBigrams;
    private readonly TrigramModel _trigrams;

    // Сміття в частотних списках: «слова» до 2 символів за межами 300 найчастіших, що погано схожі на свою
    // мову («lt», «lf», «фп», «иб»). Через них «де», набране в англійській розкладці, лишалося «lt».
    // Пороги підібрано стендом точності (v1.4.0).
    public const int JunkMaxLength = 2;
    public const int JunkMinRank = 300;
    public const double JunkFloor = -3.0;

    // Уламки англійських скорочень з апострофом (it's, don't, I'm, I'd, you're, I'll, I've): у частотному списку
    // вони серед найчастіших «слів», хоча окремо не пишуться. Повні форми шукаються без апострофа (GetRank).
    // Через них «s» не ставало «і», а «t» — «е».
    private static readonly string[] EnglishFragments = { "s", "t", "d", "m", "ll", "re", "ve" };

    /// <summary>Скільки слів прибрано як сміття.</summary>
    public int JunkRemoved { get; private set; }

    /// <summary>Скільки слів у словнику.</summary>
    public int Count => _words.Count;

    /// <summary>Ж7: словоформи орфографічного словника (null — немає).</summary>
    public FormFilter? Forms { get; set; }

    /// <summary>Скільки різних біграм трапилося (з маркерами ^ і $).</summary>
    public int BigramCount => _seenBigrams.Count;

    private LanguageModel(Lang lang, WordTable words)
    {
        Lang = lang;
        _words = words;
        _seenBigrams = new HashSet<int>();
        for (int i = 0; i < words.Entries; i++)
            if (words.RankAt(i) > 0) AddBigrams(words.WordAt(i));
        _trigrams = new TrigramModel(lang, words);
    }

    /// <summary>
    /// Наскільки слово схоже на слово цієї мови: середній логарифм імовірності на символ за моделлю триграм
    /// літер (зважених частотою слова). Ближче до нуля — схожіше. Працює й для слів поза словником.
    /// </summary>
    public double Score(string normalized) => _trigrams.Score(normalized);

    public static LanguageModel FromWords(Lang lang, IEnumerable<string> words, bool removeJunk = true)
    {
        var builder = new WordTable.Builder();
        foreach (var raw in words) builder.Add(raw.AsSpan());
        return Finish(lang, builder.Build(), removeJunk);
    }

    /// <summary>
    /// Ж5: словник з частотами (рядок «слово кількість», за спаданням). Ранг слова — «ранг за Ципфом»:
    /// у скільки разів воно рідше за найчастіше (не менше за 1), а не позиція в списку.
    /// </summary>
    public static LanguageModel FromCounts(Lang lang, IEnumerable<string> lines, bool removeJunk = true)
    {
        var builder = new WordTable.Builder();
        double top = 0;
        foreach (var line in lines)
        {
            var span = line.AsSpan().Trim();
            int sp = span.LastIndexOf(' ');
            if (sp <= 0 || !long.TryParse(span[(sp + 1)..], out long count) || count <= 0) continue;
            if (top == 0) top = count;
            builder.Add(span[..sp], (int)Math.Clamp(Math.Round(top / count), 1, int.MaxValue));
        }
        return Finish(lang, builder.Build(), removeJunk);
    }

    /// <summary>Словник з потоку (по слову в рядку): текст читається цілим, рядки — без окремих об'єктів.</summary>
    public static LanguageModel FromStream(Lang lang, Stream stream, bool removeJunk = true)
    {
        string text;
        using (var reader = new StreamReader(stream, System.Text.Encoding.UTF8)) text = reader.ReadToEnd();
        var builder = new WordTable.Builder(text.Length);
        var rest = text.AsSpan();
        while (rest.Length > 0)
        {
            int nl = rest.IndexOf('\n');
            var line = nl < 0 ? rest : rest[..nl];
            builder.Add(line);
            rest = nl < 0 ? ReadOnlySpan<char>.Empty : rest[(nl + 1)..];
        }
        return Finish(lang, builder.Build(), removeJunk);
    }

    private static LanguageModel Finish(Lang lang, WordTable table, bool removeJunk)
    {
        var model = new LanguageModel(lang, table);
        if (removeJunk)
        {
            int removed = 0;
            for (int i = 0; i < table.Entries; i++)
            {
                int r = table.RankAt(i);
                if (lang == Lang.En && r > 0 && table.WordAt(i).Length <= 2 && Array.IndexOf(EnglishFragments, table.WordAt(i).ToString()) >= 0)
                {
                    table.Remove(i);
                    removed++;
                    continue;
                }
                if (r <= JunkMinRank) continue;
                var w = table.WordAt(i);
                if (w.Length <= JunkMaxLength && model._trigrams.Score(w) < JunkFloor)
                {
                    table.Remove(i);
                    removed++;
                }
            }
            model.JunkRemoved = removed;
        }
        return model;
    }

    public bool Contains(string normalized) => GetRank(normalized) is not null;

    // Ж6: у списку з субтитрів одна мова містить слова іншої («является» в українському). Слово прибирається, якщо
    // в іншій мові воно значно частіше й схожіше на неї за триграмами. Пороги підібрано стендом точності.
    public const int ForeignMinRank = 300;
    public const int DefaultForeignFactor = 20;
    public const double DefaultForeignMargin = 0.3;

    /// <summary>Скільки слів прибрано як слова іншої мови (Ж6).</summary>
    public int ForeignRemoved { get; private set; }

    /// <summary>
    /// Ж6: прибрати зі словника слова мови other: ранг тут гірший за ForeignMinRank і в factor разів гірший, ніж в
    /// other, а оцінка триграм в other вища щонайменше на margin. Викликається, коли завантажено обидві моделі.
    /// </summary>
    public int RemoveForeign(LanguageModel other, int factor = DefaultForeignFactor, double margin = DefaultForeignMargin)
    {
        int removed = 0;
        for (int i = 0; i < _words.Entries; i++)
        {
            int r = _words.RankAt(i);
            if (r <= ForeignMinRank) continue;
            var w = _words.WordAt(i);
            int ro = other._words.Find(w);
            if (ro <= 0 || (long)ro * factor > r) continue;
            if (other._trigrams.Score(w) - _trigrams.Score(w) < margin) continue;
            _words.Remove(i);
            removed++;
        }
        ForeignRemoved += removed;
        return removed;
    }

    /// <summary>
    /// Ранг слова — позиція в частотному списку, з 1. Частотні списки розбивали слова по апострофу, тож
    /// «п'ять» і «don't» там без нього («пять», «dont»): якщо точного збігу немає, шукаємо форму без апострофів.
    /// В українській апостроф стоїть лише перед я, ю, є, ї: «К'лер» (російське «Кёлер», клавіша «ё») — не «Клер».
    /// </summary>
    public int? GetRank(string normalized)
    {
        int r = _words.Find(normalized);
        if (r > 0) return r;
        if (normalized.IndexOf('\'') > 0 && (Lang != Lang.Uk || !StrictUkApostrophe || IsUkApostropheValid(normalized)))
        {
            r = _words.Find(normalized.Replace("'", ""));
            if (r > 0) return r;
        }
        if (Lang == Lang.En && UseTechWords && TechWords.Contains(normalized)) return TechWordRank;
        return null;
    }

    /// <summary>
    /// Технічні слова, яких немає в частотному словнику з субтитрів (https, json, github): набрані правильно — не
    /// міняються («https» → «реезі»), набрані в кирилиці — виправляються. Список — із загальних знань, не з корпусу
    /// стенда; слова, кириличне прочитання яких — часте слово (csv — «сім», jwt — «оце»), сюди не входять.
    /// </summary>
    public static readonly HashSet<string> TechWords = new(StringComparer.Ordinal)
    {
        "https", "http", "www", "exe", "dll", "json", "yaml", "html", "css", "tsx", "jsx", "sql", "xml", "pdf", "png",
        "jpg", "svg", "gif", "txt", "msi", "bat", "cmd", "npm", "npx", "pip", "git", "github", "gitlab", "repo",
        "async", "await", "const", "enum", "void", "null", "utf", "ascii", "regex", "localhost", "api", "sdk", "cli", // DevSkim: ignore DS162092 - слово у списку технічних термінів, не адреса
        "ssh", "url", "uri", "dns", "tcp", "udp", "vpn", "cpu", "gpu", "ram", "ssd", "usb", "wifi", "oauth", "ffmpeg",
        "cpython", "jquery", "xpath", "echarts", "powershell", "vscode", "devops", "backend", "frontend", "fullstack",
        "webhook", "middleware", "dotnet", "nuget", "winforms", "wpf", "xaml", "kubernetes", "docker", "nginx", "linux",
        "ubuntu", "debian", "macos", "ios", "android", "figma", "notion", "jira", "slack", "outlook", "excel",
        "powerpoint", "onedrive", "sharepoint", "copilot", "chatgpt", "openai", "anthropic", "claude", "gemini",
        "midjourney", "telegram", "viber", "whatsapp", "youtube", "tiktok", "instagram", "linkedin", "facebook",
        "stdin", "stdout", "stderr", "sudo", "chmod", "grep", "curl", "wget", "kotlin", "golang", "typescript",
        "javascript", "python", "numpy", "pandas", "pytorch", "tensorflow", "jupyter", "postgres", "postgresql",
        "mysql", "sqlite", "mongodb", "redis", "graphql", "webpack", "vite", "nodejs", "reactjs", "svelte", "nextjs",
        "tailwind", "bootstrap",
    };

    /// <summary>Ранг технічного слова поза частотним списком: як у рідкого, але справжнього слова.</summary>
    public const int TechWordRank = 20000;

    /// <summary>Вимикач для стенда (порівняння «до/після»); у програмі завжди ввімкнено.</summary>
    public static bool UseTechWords { get; set; } = true;

    /// <summary>Українська форма без апострофа шукається лише тоді, коли кожен апостроф стоїть перед я, ю, є, ї. Вимикач для стенда.</summary>
    public static bool StrictUkApostrophe { get; set; } = true;

    /// <summary>Кожен апостроф усередині слова — після літери й перед я, ю, є, ї (правопис: «п'ять», «з'їзд», «бар'єр»).</summary>
    public static bool IsUkApostropheValid(string word)
    {
        for (int i = 0; i < word.Length; i++)
        {
            if (word[i] != '\'') continue;
            if (i == 0 || i == word.Length - 1 || !char.IsLetter(word[i - 1])) return false;
            if (char.ToLowerInvariant(word[i + 1]) is not ('я' or 'ю' or 'є' or 'ї')) return false;
        }
        return true;
    }

    /// <summary>
    /// Ж9: найкращий (найменший) ранг слова словника на відстані 1 від word — пропуск, заміна чи вставка літери,
    /// перестановка двох сусідніх; лише ранги до maxRank. 0 — такого немає. Без виділення пам'яті.
    /// </summary>
    public int NeighborRank(string word, int maxRank)
    {
        if (word.Length == 0 || word.Length > 40) return 0;
        var alphabet = TextNormalizer.Alphabet(Lang);
        Span<char> buf = stackalloc char[word.Length + 1];
        int best = 0;
        void Take(int r)
        {
            if (r > 0 && r <= maxRank && (best == 0 || r < best)) best = r;
        }
        var w = word.AsSpan();
        // Пропуск (у набраному зайва літера).
        for (int i = 0; i < w.Length; i++)
        {
            w[..i].CopyTo(buf);
            w[(i + 1)..].CopyTo(buf[i..]);
            Take(_words.Find(buf[..(w.Length - 1)]));
        }
        // Перестановка сусідніх.
        for (int i = 0; i + 1 < w.Length; i++)
        {
            if (w[i] == w[i + 1]) continue;
            w.CopyTo(buf);
            (buf[i], buf[i + 1]) = (buf[i + 1], buf[i]);
            Take(_words.Find(buf[..w.Length]));
        }
        // Заміна.
        for (int i = 0; i < w.Length; i++)
        {
            w.CopyTo(buf);
            foreach (char ch in alphabet)
            {
                if (ch == w[i]) continue;
                buf[i] = ch;
                Take(_words.Find(buf[..w.Length]));
            }
        }
        // Вставка (у набраному бракує літери).
        for (int i = 0; i <= w.Length; i++)
        {
            w[..i].CopyTo(buf);
            w[i..].CopyTo(buf[(i + 1)..]);
            foreach (char ch in alphabet)
            {
                buf[i] = ch;
                Take(_words.Find(buf[..(w.Length + 1)]));
            }
        }
        return best;
    }

    private const char Start = '^', End = '$';

    private static int Key(char a, char b) => (a << 16) | b;

    private void AddBigrams(ReadOnlySpan<char> word)
    {
        if (word.Length == 0) return;
        _seenBigrams.Add(Key(Start, word[0]));
        for (int i = 0; i + 1 < word.Length; i++) _seenBigrams.Add(Key(word[i], word[i + 1]));
        _seenBigrams.Add(Key(word[^1], End));
    }

    /// <summary>Біграма «неможлива», якщо не трапилася жодного разу. Біграми з апострофом чи дефісом — ніколи.</summary>
    public bool IsImpossible(string bigram) => bigram.Length == 2 && IsImpossible(bigram[0], bigram[1]);

    private bool IsImpossible(char a, char b)
    {
        if (a is '\'' or '-' || b is '\'' or '-') return false;
        return !_seenBigrams.Contains(Key(a, b));
    }

    /// <summary>Скільки біграм слова (з маркерами ^ і $) не трапилося жодного разу.</summary>
    public int CountImpossible(string normalized)
    {
        if (normalized.Length == 0) return 0;
        int n = IsImpossible(Start, normalized[0]) ? 1 : 0;
        for (int i = 0; i + 1 < normalized.Length; i++)
            if (IsImpossible(normalized[i], normalized[i + 1])) n++;
        if (IsImpossible(normalized[^1], End)) n++;
        return n;
    }

    /// <summary>
    /// Слова одним масивом символів; хеш-таблиця з відкритою адресацією зберігає номери записів.
    /// Повтори в списку пропускаються (ранг — позиція першої появи, як раніше).
    /// </summary>
    private sealed class WordTable
    {
        private readonly char[] _chars;
        private readonly int[] _start;  // Entries + 1
        private readonly int[] _rank;   // 0 — повтор або прибрано
        private readonly int[] _slots;  // номер запису + 1; 0 — порожньо
        private readonly int _mask;

        public int Entries { get; }
        public int Count { get; private set; }

        private WordTable(char[] chars, int[] start, int[] rank, int entries)
        {
            _chars = chars;
            _start = start;
            _rank = rank;
            Entries = entries;
            int size = 1;
            while (size < entries * 2) size <<= 1;
            _slots = new int[Math.Max(size, 2)];
            _mask = _slots.Length - 1;
            for (int i = 0; i < entries; i++)
            {
                int slot = (int)Hash(WordAt(i)) & _mask;
                bool duplicate = false;
                while (_slots[slot] != 0)
                {
                    if (WordAt(_slots[slot] - 1).SequenceEqual(WordAt(i))) { duplicate = true; break; }
                    slot = (slot + 1) & _mask;
                }
                if (duplicate) { _rank[i] = 0; continue; }
                _slots[slot] = i + 1;
                Count++;
            }
        }

        public ReadOnlySpan<char> WordAt(int i) => _chars.AsSpan(_start[i], _start[i + 1] - _start[i]);

        public int RankAt(int i) => _rank[i];

        public void Remove(int i)
        {
            if (_rank[i] == 0) return;
            _rank[i] = 0; // запис лишається в таблиці (ланцюжки пошуку не рвуться), але не знаходиться
            Count--;
        }

        /// <summary>Ранг слова; 0 — немає.</summary>
        public int Find(ReadOnlySpan<char> word)
        {
            int slot = (int)Hash(word) & _mask;
            while (_slots[slot] != 0)
            {
                int i = _slots[slot] - 1;
                if (WordAt(i).SequenceEqual(word)) return _rank[i];
                slot = (slot + 1) & _mask;
            }
            return 0;
        }

        private static uint Hash(ReadOnlySpan<char> s)
        {
            uint h = 2166136261;
            foreach (char ch in s)
            {
                h ^= ch;
                h *= 16777619;
            }
            return h ^ (h >> 15);
        }

        public sealed class Builder
        {
            private char[] _chars;
            private int[] _start = new int[1024];
            private int[] _rank = new int[1024];
            private int _len, _entries, _position;

            public Builder(int capacity = 1 << 16) => _chars = new char[Math.Max(capacity, 16)];

            public void Add(ReadOnlySpan<char> raw, int rank = 0)
            {
                var word = raw.Trim();
                if (word.Length == 0) return;
                _position++;
                if (_len + word.Length > _chars.Length) Array.Resize(ref _chars, Math.Max(_chars.Length * 2, _len + word.Length));
                if (_entries + 2 > _start.Length)
                {
                    Array.Resize(ref _start, _start.Length * 2);
                    Array.Resize(ref _rank, _rank.Length * 2);
                }
                _start[_entries] = _len;
                _rank[_entries] = rank > 0 ? rank : _position;
                word.CopyTo(_chars.AsSpan(_len));
                _len += word.Length;
                _entries++;
                _start[_entries] = _len;
            }

            public WordTable Build() => new(_chars[.._len], _start[..(_entries + 1)], _rank[.._entries], _entries);
        }
    }

    /// <summary>
    /// Модель триграм літер мови з маркерами початку й кінця слова. Вага слова — 1/√ранг (частотні списки
    /// дають лише порядок). Імовірність — інтерполяція триграми, біграми й рівномірного розподілу, тож
    /// невідомі поєднання не дають нуля. Таблиці — плоскі масиви: оцінка слова без виділення пам'яті.
    /// </summary>
    private sealed class TrigramModel
    {
        private const double L3 = 0.7, L2 = 0.25, L1 = 0.05;
        private readonly string _alphabet;
        private readonly int _n;
        private readonly float[] _tri, _bi, _bi2, _uni;

        public TrigramModel(Lang lang, WordTable words)
        {
            _alphabet = TextNormalizer.Alphabet(lang);
            _n = _alphabet.Length + 2; // 0 — межа слова, останній — апостроф, дефіс, інше
            _tri = new float[_n * _n * _n];
            _bi = new float[_n * _n];
            _bi2 = new float[_n * _n];
            _uni = new float[_n];
            for (int e = 0; e < words.Entries; e++)
            {
                int r = words.RankAt(e);
                if (r <= 0) continue;
                var word = words.WordAt(e);
                float w = (float)(1.0 / Math.Sqrt(r));
                int a = 0, b = 0;
                for (int i = 0; i <= word.Length; i++)
                {
                    int c = i < word.Length ? Index(word[i]) : 0;
                    _tri[(a * _n + b) * _n + c] += w;
                    _bi[a * _n + b] += w;
                    _bi2[b * _n + c] += w;
                    _uni[b] += w;
                    a = b;
                    b = c;
                }
            }
        }

        private int Index(char ch)
        {
            int i = _alphabet.IndexOf(ch);
            return i >= 0 ? i + 1 : _n - 1;
        }

        public double Score(ReadOnlySpan<char> word)
        {
            if (word.Length == 0) return double.NegativeInfinity;
            double sum = 0;
            int a = 0, b = 0;
            for (int i = 0; i <= word.Length; i++)
            {
                int c = i < word.Length ? Index(word[i]) : 0;
                double ctx = _bi[a * _n + b];
                double p3 = ctx > 0 ? _tri[(a * _n + b) * _n + c] / ctx : 0;
                double u = _uni[b];
                double p2 = u > 0 ? _bi2[b * _n + c] / u : 0;
                sum += Math.Log(L3 * p3 + L2 * p2 + L1 / _n);
                a = b;
                b = c;
            }
            return sum / (word.Length + 1);
        }
    }
}
