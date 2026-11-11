using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace KeySwitcher.Infrastructure;

/// <summary>Знайдене оновлення: нова версія, шлях до її MSI і очікуваний SHA-256 (hex).</summary>
public sealed record UpdateInfo(Version Version, string MsiPath, string Sha256);

/// <summary>Розібраний version.txt. <see cref="Sha256"/> null — рядка з хешем немає.</summary>
public sealed record VersionFileInfo(Version Version, string MsiName, string? Sha256);

public enum UpdateCheckOutcome
{
    /// <summary>Тека не задана чи шлях неприйнятний.</summary>
    NotConfigured,
    UpToDate,
    Available,
    /// <summary>Нова версія є, але без хешу (чи без MSI) її не встановити.</summary>
    Refused,
    /// <summary>Тека недоступна чи файл не прочитано — варто спробувати пізніше.</summary>
    Failed
}

public sealed record UpdateCheckResult(UpdateCheckOutcome Outcome, UpdateInfo? Update, string Status);

/// <summary>Оновлення не можна встановлювати: хеш чи підпис не збігся, файл зник. Текст — для користувача.</summary>
public sealed class UpdateRefusedException : Exception
{
    public UpdateRefusedException(string message) : base(message) { }
}

/// <summary>
/// Перевірка оновлень із внутрішньої теки (Г6). Лише файлова система: локальна тека або UNC-шлях (звернення до
/// файлового сервера), жодних HTTP-запитів. У теці лежить <c>version.txt</c>:
/// <code>
/// 1.8.0                          перший рядок — версія
/// KeySwitcher-1.8.0.msi          необов'язково: ім'я MSI в тій самій теці (типово KeySwitcher-&lt;версія&gt;.msi)
/// sha256: 3f5a…(64 hex)          обов'язково для встановлення: SHA-256 цього MSI (рядок може стояти будь-де)
/// </code>
/// Порожні рядки й рядки з <c>#</c> пропускаються. Без рядка sha256 оновлення не пропонується (S-02).
/// MSI перед встановленням копіюється в %LocalAppData%\KeySwitcher\update, хеш звіряється з копією, а якщо сам
/// exe підписано, MSI має бути дійсно підписаний тим самим видавцем.
/// </summary>
public static class Updates
{
    public const string VersionFile = "version.txt";

    /// <summary>Як часто перевіряти, поки програма працює.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    /// <summary>S-10: після невдалої перевірки (тека недоступна) — повтор раніше, ніж через добу.</summary>
    public static readonly TimeSpan RetryInterval = TimeSpan.FromHours(1);

    public static Version CurrentVersion =>
        typeof(Updates).Assembly.GetName().Version ?? new Version(0, 0);

    /// <summary>Куди копіюється MSI перед перевіркою й встановленням.</summary>
    public static string WorkDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KeySwitcher", "update");

    /// <summary>Журнал msiexec останнього оновлення.</summary>
    public static string InstallLogPath => Path.Combine(WorkDirectory, "install.log");

    /// <summary>«1.7», «v1.7.0», «1.7.0-beta» → 1.7.0.0; щось інше — null.</summary>
    public static Version? ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var s = text.Trim().TrimStart('\uFEFF');
        if (s.StartsWith('v') || s.StartsWith('V')) s = s[1..];
        int end = 0;
        while (end < s.Length && (char.IsAsciiDigit(s[end]) || s[end] == '.')) end++;
        s = s[..end].Trim('.');
        if (s.Length == 0) return null;
        if (!s.Contains('.')) s += ".0";
        return Version.TryParse(s, out var v) ? Normalize(v) : null;
    }

    /// <summary>Відсутні частини версії вважаються нулями: 1.7 == 1.7.0.0.</summary>
    public static Version Normalize(Version v) =>
        new(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));

    public static bool IsNewer(Version candidate, Version current) => Normalize(candidate) > Normalize(current);

    /// <summary>Локальна тека чи мережевий шлях (\\сервер\тека). Адреси з протоколом (http://) не приймаються.</summary>
    public static bool IsAllowedFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return false;
        folder = folder.Trim();
        if (folder.Contains("://") || folder.IndexOfAny(new[] { '"', '%', '<', '>', '|', '*', '?' }) >= 0) return false;
        try
        {
            return Path.IsPathFullyQualified(folder);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static readonly Regex HashLine = new(@"^sha-?256\s*[:=]\s*(?<hex>\S*)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Hex64 = new("^[0-9a-fA-F]{64}$", RegexOptions.CultureInvariant);

    /// <summary>
    /// Рядки version.txt → версія, ім'я MSI і хеш. Порожні рядки й коментарі (#) пропускаються. Ім'я MSI з
    /// шляхом, переходом угору, не .msi чи з недопустимими символами, а також рядок sha256 не з 64 hex — null.
    /// </summary>
    public static VersionFileInfo? ParseVersionFile(IEnumerable<string> lines)
    {
        string? hash = null;
        var meaningful = new List<string>();
        foreach (var raw in lines)
        {
            var line = raw.Trim().TrimStart('\uFEFF').Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var m = HashLine.Match(line);
            if (m.Success)
            {
                var hex = m.Groups["hex"].Value;
                if (!Hex64.IsMatch(hex) || hash is not null) return null;
                hash = hex.ToLowerInvariant();
                continue;
            }
            if (meaningful.Count < 2) meaningful.Add(line);
        }
        if (meaningful.Count == 0 || ParseVersion(meaningful[0]) is not Version version) return null;
        var msi = meaningful.Count > 1 ? meaningful[1] : $"KeySwitcher-{version.ToString(3)}.msi";
        if (!IsPlainMsiName(msi)) return null;
        return new VersionFileInfo(version, msi, hash);
    }

    /// <summary>
    /// Лише ім'я файла в тій самій теці: без шляхів, переходів угору, символів, недопустимих в іменах,
    /// і символів, особливих для cmd (<c>% ^ &amp; !</c>), хоч cmd більше й не використовується (S-04).
    /// </summary>
    internal static bool IsPlainMsiName(string msi) =>
        Path.GetFileName(msi) == msi && !msi.Contains("..") && msi.EndsWith(".msi", StringComparison.OrdinalIgnoreCase)
        && msi.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && msi.IndexOfAny(new[] { '%', '^', '&', '!' }) < 0;

    /// <summary>
    /// Перевірити теку, повідомивши підсумок у <paramref name="report"/>. null — оновлення немає чи його не
    /// встановити. Мережева тека може відповідати повільно — викликати не з UI-потоку.
    /// </summary>
    public static UpdateInfo? Check(string? folder, Version current, Action<string>? report = null)
    {
        var result = CheckFolder(folder, current);
        report?.Invoke(result.Status);
        return result.Update;
    }

    /// <summary>Перевірити теку. Не з UI-потоку: мережева тека може відповідати повільно.</summary>
    public static UpdateCheckResult CheckFolder(string? folder, Version current)
    {
        if (!IsAllowedFolder(folder))
            return new(UpdateCheckOutcome.NotConfigured, null,
                string.IsNullOrWhiteSpace(folder) ? Loc.L("Теку з оновленнями не задано") : Loc.L("Шлях до теки має бути повним: C:\\… або \\\\сервер\\тека"));
        try
        {
            var versionPath = Path.Combine(folder!.Trim(), VersionFile);
            if (!File.Exists(versionPath))
                return new(UpdateCheckOutcome.Failed, null, Loc.L("У теці немає {0} або тека недоступна", VersionFile));
            if (ParseVersionFile(File.ReadAllLines(versionPath, Encoding.UTF8)) is not { } parsed)
            {
                Log.Error($"оновлення: {VersionFile} не розібрано");
                return new(UpdateCheckOutcome.Failed, null, Loc.L("Не вдалося прочитати версію з {0}", VersionFile));
            }
            if (!IsNewer(parsed.Version, current))
                return new(UpdateCheckOutcome.UpToDate, null, Loc.L("Встановлено найновішу версію ({0})", current.ToString(3)));
            var version = parsed.Version.ToString(3);
            if (parsed.Sha256 is null)
            {
                Log.Error($"оновлення {version}: у {VersionFile} немає рядка sha256, встановлення заборонено");
                return new(UpdateCheckOutcome.Refused, null,
                    Loc.L("Є версія {0}, але в {1} немає рядка sha256 з контрольною сумою MSI. Без неї оновлення не встановлюється; зверніться до адміністратора.", version, VersionFile));
            }
            var msi = Path.Combine(folder.Trim(), parsed.MsiName);
            if (!File.Exists(msi))
            {
                Log.Error($"оновлення {version}: немає файла {parsed.MsiName}");
                return new(UpdateCheckOutcome.Refused, null, Loc.L("Є версія {0}, але файла {1} у теці немає", version, parsed.MsiName));
            }
            return new(UpdateCheckOutcome.Available, new UpdateInfo(parsed.Version, msi, parsed.Sha256),
                Loc.L("Доступна версія {0}", version));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Log.Error("перевірка оновлень", ex);
            return new(UpdateCheckOutcome.Failed, null, Loc.L("Тека з оновленнями недоступна"));
        }
    }

    /// <summary>Exe лежить у Program Files (встановлений з MSI), а не переносна копія.</summary>
    public static bool IsInstalledCopy(string? exePath)
    {
        if (string.IsNullOrEmpty(exePath)) return false;
        foreach (var folder in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
        {
            var root = Environment.GetFolderPath(folder);
            if (root.Length > 0 && Path.GetFullPath(exePath).StartsWith(
                    Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static string Sha256Of(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    /// <summary>
    /// S-02: скопіювати MSI у <paramref name="workDir"/>, звірити SHA-256 копії й підпис. Повертає шлях до
    /// перевіреної копії — саме її й треба встановлювати (файл у теці оновлень могли б підмінити після перевірки).
    /// Не з UI-потоку.
    /// </summary>
    public static string PrepareInstall(UpdateInfo update, string workDir, string? ownExePath) =>
        PrepareInstall(update, workDir, ownExePath, Authenticode.Verify, Authenticode.SignerSubject);

    internal static string PrepareInstall(UpdateInfo update, string workDir, string? ownExePath,
        Func<string, bool> verify, Func<string, string?> subject)
    {
        if (!File.Exists(update.MsiPath))
            throw new UpdateRefusedException(Loc.L("файл оновлення зник з теки"));
        Directory.CreateDirectory(workDir);
        foreach (var old in Directory.EnumerateFiles(workDir, "*.msi"))
            try { File.Delete(old); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        var target = Path.Combine(workDir, $"KeySwitcher-{update.Version.ToString(3)}.msi");
        File.Copy(update.MsiPath, target, overwrite: true);
        try
        {
            var actual = Sha256Of(target);
            if (!string.Equals(actual, update.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                Log.Error($"оновлення {update.Version.ToString(3)}: SHA-256 не збігся (очікувано {update.Sha256}, є {actual})");
                throw new UpdateRefusedException(Loc.L("Контрольна сума MSI не збігається з {0}: файл пошкоджено або підмінено. Оновлення не встановлено.", VersionFile));
            }
            if (SignatureError(target, ownExePath, verify, subject) is { } error)
            {
                Log.Error($"оновлення {update.Version.ToString(3)}: підпис не прийнято");
                throw new UpdateRefusedException(error);
            }
            return target;
        }
        catch
        {
            try { File.Delete(target); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary>
    /// Якщо exe має дійсний підпис, MSI теж має бути дійсно підписаний тим самим видавцем (Subject сертифіката).
    /// Непідписаний exe (власна збірка) — перевірка лише за хешем. null — гаразд.
    /// </summary>
    internal static string? SignatureError(string msi, string? ownExePath, Func<string, bool> verify, Func<string, string?> subject)
    {
        if (string.IsNullOrEmpty(ownExePath) || !verify(ownExePath)) return null;
        if (!verify(msi))
            return Loc.L("MSI не підписано або підпис недійсний, а програму підписано. Оновлення не встановлено.");
        var mine = subject(ownExePath);
        var theirs = subject(msi);
        if (mine is null || !string.Equals(mine, theirs, StringComparison.Ordinal))
            return Loc.L("MSI підписано іншим видавцем ({0}), ніж програму. Оновлення не встановлено.", theirs ?? "?");
        return null;
    }

    /// <summary>
    /// Аргументи msiexec (S-04, S-05): без cmd, кожен окремим аргументом; /passive — хід видно, запитань немає;
    /// /norestart — Windows не перезавантажується сама; KS_RELAUNCH=1 — інсталятор запустить нову версію
    /// від імені користувача; журнал — у <paramref name="logPath"/>.
    /// </summary>
    public static IReadOnlyList<string> InstallArguments(string msiPath, string logPath) =>
        new[] { "/i", msiPath, "/passive", "/norestart", "KS_RELAUNCH=1", "/l*v", logPath };

    /// <summary>Запустити msiexec з перевіреною копією MSI. Програма закривається, коли встановлення почнеться.</summary>
    public static Process StartInstall(string verifiedMsiPath, string logPath)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"))
        {
            UseShellExecute = false,
            WorkingDirectory = Environment.SystemDirectory
        };
        foreach (var arg in InstallArguments(verifiedMsiPath, logPath)) psi.ArgumentList.Add(arg);
        var process = Process.Start(psi) ?? throw new InvalidOperationException(Loc.L("msiexec не запустився"));
        Log.Info($"оновлення: запущено msiexec для {Path.GetFileName(verifiedMsiPath)}");
        return process;
    }

    /// <summary>
    /// Windows Installer саме виконує встановлення (глобальний м'ютекс _MSIExecute). Так програма знає, що
    /// користувач погодився на запит UAC і пора закриватися, і що інше встановлення вже йде.
    /// </summary>
    public static bool IsInstallInProgress()
    {
        try
        {
            if (Mutex.TryOpenExisting(@"Global\_MSIExecute", out var mutex))
            {
                mutex.Dispose();
                return true;
            }
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return true; // м'ютекс є, але відкрити його не дозволено
        }
    }

    /// <summary>Текст для користувача за кодом msiexec; null — повідомляти нічого.</summary>
    public static string? DescribeExitCode(int code, string logPath) => code switch
    {
        0 => null,
        1602 or 1223 => Loc.L("Оновлення скасовано."),
        3010 or 1641 => Loc.L("Оновлення встановлено. Щоб завершити, перезавантажте комп'ютер."),
        1618 => Loc.L("Зараз виконується інше встановлення. Спробуйте оновитися пізніше."),
        _ => Loc.L("Оновлення не встановлено (код msiexec {0}). Подробиці — у {1}.", code, logPath)
    };
}
