using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;
using KeySwitcher.Core;
using KeySwitcher.Settings;

namespace KeySwitcher.Infrastructure;

/// <summary>Усе, з чого складається звіт для підтримки. Тексту слів тут немає за побудовою.</summary>
internal sealed record SupportReportInput(
    string Version,
    string ExePath,
    AppSettings Settings,
    IReadOnlyCollection<string> Locked,
    Stats Stats,
    IReadOnlyList<DecisionEntry> Recent,
    IReadOnlyList<string> Layouts,
    int GlossaryCount,
    int SnippetCount,
    IReadOnlyList<string> LogTail);

/// <summary>
/// Звіт для підтримки: текстовий файл, який користувач сам зберігає й передає адміністратору.
/// Програма нікуди його не надсилає. Ключі латиницею (звіт технічний і однаковий для обох мов інтерфейсу).
/// Списки слів («Мої слова», «Не виправляти») і сніпети подаються лише кількістю; будь-який новий список
/// у налаштуваннях теж потрапить сюди лише кількістю, доки його явно не дозволено в <see cref="ListsShownInFull"/>.
/// </summary>
internal static class SupportReport
{
    public const int LogTailLines = 200;

    /// <summary>Списки без набраного тексту: імена програм.</summary>
    private static readonly HashSet<string> ListsShownInFull = new(StringComparer.Ordinal)
    {
        nameof(AppSettings.ExcludedProcesses)
    };

    public static string Build(SupportReportInput input, DateTime now, string? userProfile = null)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine("KeySwitcher support report");
        sb.AppendLine("No typed text, word lists or snippets are included. Nothing is sent anywhere by the program.");
        sb.AppendLine();
        sb.AppendLine("[program]");
        sb.AppendLine($"version: {input.Version}");
        sb.AppendLine($"exe: {input.ExePath}");
        sb.AppendLine($"created: {now.ToString("yyyy-MM-dd HH:mm", inv)}");
        sb.AppendLine($"uptime_min: {(Environment.TickCount64 - Program.StartTick) / 60_000}");
        sb.AppendLine();
        sb.AppendLine("[system]");
        sb.AppendLine($"windows: {Environment.OSVersion.Version}");
        sb.AppendLine($"dotnet: {Environment.Version}");
        sb.AppendLine($"ui_culture: {CultureInfo.CurrentUICulture.Name}");
        sb.AppendLine($"remote_session: {SystemInformation.TerminalServerSession}");
        sb.AppendLine($"elevated: {Environment.IsPrivilegedProcess}");
        sb.AppendLine($"layouts: {string.Join(", ", input.Layouts)}");
        sb.AppendLine();
        sb.AppendLine("[settings]");
        foreach (var line in SettingsLines(input.Settings)) sb.AppendLine(line);
        sb.AppendLine($"glossary_words: {input.GlossaryCount}");
        sb.AppendLine($"snippets: {input.SnippetCount}");
        sb.AppendLine($"locked_by_policy: {(input.Locked.Count == 0 ? "-" : string.Join(", ", input.Locked.OrderBy(k => k, StringComparer.Ordinal)))}");
        sb.AppendLine();
        sb.AppendLine("[counters]");
        sb.AppendLine($"corrected_words: {input.Stats.CorrectedWords} since {input.Stats.Since.ToString("yyyy-MM-dd", inv)}");
        foreach (var key in Stats.RuleKeys)
        {
            var c = input.Stats.Rule(key);
            sb.AppendLine($"{key}: made {c.Made}, undone {c.Undone}");
        }
        sb.AppendLine();
        sb.AppendLine("[recent decisions, newest first]");
        if (input.Recent.Count == 0) sb.AppendLine("-");
        foreach (var e in input.Recent)
        {
            var d = e.Decision;
            sb.Append(e.Time.ToString("HH:mm:ss", inv)).Append(' ').Append(e.Process).Append(' ').Append(d.Reason);
            if (d.Source is { } s) sb.Append(' ').Append(s.Code());
            if (d.Target is { } t) sb.Append("->").Append(t.Code());
            if (d.Preceding > 0) sb.Append(" preceding=").Append(d.Preceding);
            if (d.Undid != DecisionReason.None) sb.Append(" undid=").Append(d.Undid);
            if (d.ByBackspace) sb.Append(" backspace");
            sb.AppendLine();
        }
        sb.AppendLine();
        sb.AppendLine($"[log, last {LogTailLines} lines]");
        if (input.LogTail.Count == 0) sb.AppendLine("-");
        foreach (var line in input.LogTail) sb.AppendLine(line);

        var text = sb.ToString();
        // Шлях до профілю містить ім'я користувача — у звіті воно не потрібне.
        userProfile ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (userProfile.Length > 3)
            text = text.Replace(userProfile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        return text;
    }

    /// <summary>Налаштування: прості значення як є, списки слів — лише кількість.</summary>
    internal static IEnumerable<string> SettingsLines(AppSettings settings)
    {
        foreach (var p in typeof(AppSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance)
                     .Where(p => p.CanRead && p.GetIndexParameters().Length == 0)
                     .OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            var value = p.GetValue(settings);
            string text = value switch
            {
                null => "-",
                string s => s.Length == 0 ? "-" : s,
                bool b => b ? "true" : "false",
                IDictionary dict => dict.Count == 0 ? "-" : string.Join(", ", Pairs(dict)),
                ICollection<string> list when ListsShownInFull.Contains(p.Name) =>
                    list.Count == 0 ? "-" : string.Join(", ", list),
                IEnumerable list => $"{list.Cast<object>().Count()} items",
                IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString() ?? "-"
            };
            yield return $"{p.Name}: {text}";
        }
    }

    private static IEnumerable<string> Pairs(IDictionary dict)
    {
        // Перелічувач саме IDictionary дає DictionaryEntry (узагальнений дав би KeyValuePair).
        var e = dict.GetEnumerator();
        while (e.MoveNext()) yield return $"{e.Key}={e.Value}";
    }

    /// <summary>Останні рядки журналу (обидва файли, якщо в поточному мало). Помилка читання — порожньо.</summary>
    public static IReadOnlyList<string> ReadLogTail(int lines = LogTailLines)
    {
        var result = new List<string>();
        foreach (var path in new[] { Path.Combine(Log.Directory, "log.1.txt"), Log.FilePath })
        {
            try
            {
                if (!File.Exists(path)) continue;
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                while (reader.ReadLine() is { } line) result.Add(line);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
        return result.Count <= lines ? result : result.GetRange(result.Count - lines, lines);
    }

    public static void Save(string path, string text) =>
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
}
