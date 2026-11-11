using System.Text;
using System.Text.Json;
using KeySwitcher.Core;
using KeySwitcher.Infrastructure;

namespace KeySwitcher.Settings;

/// <summary>Лічильник виправлених слів: лише число й дата початку, без жодного тексту.</summary>
public sealed class Stats
{
    public long CorrectedWords { get; set; }
    public DateTime Since { get; set; } = DateTime.Today;

    /// <summary>Приблизна економія: виправити слово вручну (стерти, перемкнути мову, набрати знову) ≈ 4 с.</summary>
    public const double SecondsPerWord = 4;

    public TimeSpan Saved => TimeSpan.FromSeconds(CorrectedWords * SecondsPerWord);

    /// <summary>
    /// Ж18: скільки автовиправлень зроблено й скасовано за кожним правилом (ключ — <see cref="RuleKeys"/>).
    /// Одиниця — автовиправлення, а не слово: «попередні слова» рахуються окремо, коли їх було хоч одне.
    /// </summary>
    public Dictionary<string, RuleCount> Rules { get; set; } = new();

    /// <summary>З якого дня рахується статистика за правилами (кнопка «Скинути» її обнуляє).</summary>
    public DateTime RulesSince { get; set; } = DateTime.Today;

    public const string Preceding = "Preceding";

    /// <summary>Правила в порядку показу.</summary>
    public static readonly string[] RuleKeys =
    {
        nameof(DecisionReason.Dictionary), nameof(DecisionReason.Trigrams), nameof(DecisionReason.Known),
        Preceding, nameof(DecisionReason.Joint), nameof(DecisionReason.Acronym), nameof(DecisionReason.Abbreviation),
        nameof(DecisionReason.CapsLock)
    };

    public RuleCount Rule(string key) => Rules.TryGetValue(key, out var c) ? c : new RuleCount();

    /// <summary>Врахувати автовиправлення чи скасування. Решту рішень пропускає; true — щось змінилося.</summary>
    public bool Record(EngineDecision decision)
    {
        bool undone = decision.Reason == DecisionReason.Undone;
        var reason = undone ? decision.Undid : decision.Reason;
        if (!reason.IsCorrection()) return false;
        Bump(reason.ToString(), undone);
        // Рядок разом (Joint) — і є виправлення кількох слів; окремо «попередніми» його не рахуємо.
        if (decision.Preceding > 0 && reason != DecisionReason.Joint) Bump(Preceding, undone);
        return true;
    }

    private void Bump(string key, bool undone)
    {
        if (!Rules.TryGetValue(key, out var c)) Rules[key] = c = new RuleCount();
        if (undone) c.Undone++;
        else c.Made++;
    }

    public void ResetRules()
    {
        Rules = new Dictionary<string, RuleCount>();
        RulesSince = DateTime.Today;
    }
}

/// <summary>Лічильник одного правила: зроблено й скасовано.</summary>
public sealed class RuleCount
{
    public long Made { get; set; }
    public long Undone { get; set; }

    /// <summary>Частка скасувань (0–1); null — виправлень ще не було.</summary>
    public double? UndoRate => Made > 0 ? Math.Min(1.0, (double)Undone / Made) : null;
}

/// <summary>stats.json окремо від налаштувань: його часто оновлює програма, а не вікно налаштувань.</summary>
public sealed class StatsStore
{
    public StatsStore(string? directory = null)
    {
        Directory = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KeySwitcher");
    }

    public string Directory { get; }
    public string FilePath => Path.Combine(Directory, "stats.json");

    public Stats Load()
    {
        var status = StoreFile.TryRead(FilePath, out var json, out var error);
        if (status == StoreFile.Status.Missing) return new Stats();
        if (status == StoreFile.Status.Unreadable)
        {
            // S-03: не затирати справжній лічильник нулями — запис вимкнено до наступного запуску.
            Log.Error("stats.json недоступний; запис вимкнено", error);
            return new Stats();
        }
        try
        {
            var stats = JsonSerializer.Deserialize<Stats>(json) ?? new Stats();
            if (stats.CorrectedWords < 0) stats.CorrectedWords = 0;
            stats.Rules ??= new Dictionary<string, RuleCount>();
            foreach (var key in stats.Rules.Where(r => r.Value is null || r.Value.Made < 0 || r.Value.Undone < 0)
                         .Select(r => r.Key).ToList())
                stats.Rules.Remove(key);
            return stats;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            Log.Error("stats.json пошкоджено", ex);
            return new Stats();
        }
    }

    /// <summary>Записати зараз. Файл не прочитано під час запуску (S-03) — не пише нічого.</summary>
    public void Save(Stats stats)
    {
        if (!StoreFile.CanWrite(FilePath)) return;
        try
        {
            AtomicFile.Write(FilePath, JsonSerializer.Serialize(stats));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("не вдалося зберегти stats.json", ex);
        }
    }

    /// <summary>S-06: серіалізує в потоці виклику, а пише у фоновому (викликає таймер UI-потоку).</summary>
    public void SaveInBackground(Stats stats)
    {
        if (!StoreFile.CanWrite(FilePath)) return;
        AtomicFile.WriteInBackground(FilePath, JsonSerializer.Serialize(stats),
            ex => Log.Error("не вдалося зберегти stats.json", ex));
    }
}
