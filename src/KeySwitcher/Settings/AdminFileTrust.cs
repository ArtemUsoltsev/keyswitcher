using System.Security.AccessControl;
using System.Security.Principal;

namespace KeySwitcher.Settings;

/// <summary>
/// S-01: файли адміністратора в <c>%ProgramData%\KeySwitcher</c> (policy.json, glossary.txt) беруться лише тоді,
/// коли ні файл, ні тека не дають звичайним користувачам їх змінити: власник — Адміністратори, SYSTEM чи
/// TrustedInstaller, а дозволи на запис, видалення, зміну прав чи власника є лише в них. Інакше звичайний
/// користувач міг би створити теку сам і задати політику всім іншим (зокрема теку оновлень).
/// Тексти причин — лише для журналу.
/// </summary>
public static class AdminFileTrust
{
    private static readonly SecurityIdentifier System = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier TrustedInstaller =
        new("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464");
    private static readonly SecurityIdentifier CreatorOwner = new(WellKnownSidType.CreatorOwnerSid, null);
    private static readonly SecurityIdentifier OwnerRights = new("S-1-3-4");

    /// <summary>
    /// Права, що дозволяють змінити вміст чи підмінити файл: запис і дописування (у теці — створення файлів
    /// і тек), видалення, видалення вкладених, зміна прав і власника, загальні «запис» і «усе».
    /// </summary>
    internal const int WriteMask =
        0x0002      // FILE_WRITE_DATA / FILE_ADD_FILE
        | 0x0004    // FILE_APPEND_DATA / FILE_ADD_SUBDIRECTORY
        | 0x0040    // FILE_DELETE_CHILD
        | 0x10000   // DELETE
        | 0x40000   // WRITE_DAC
        | 0x80000   // WRITE_OWNER
        | 0x10000000 // GENERIC_ALL
        | 0x40000000; // GENERIC_WRITE

    /// <summary>Шлях у %ProgramData% — перевірка потрібна.</summary>
    public static bool AppliesTo(string path)
    {
        try
        {
            var root = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            if (string.IsNullOrEmpty(root)) return false;
            var full = Path.GetFullPath(path);
            return full.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return true;
        }
    }

    /// <summary>null — файлу можна довіряти; інакше причина (для журналу).</summary>
    public static string? Check(string path)
    {
        try
        {
            var file = new FileInfo(path);
            var dir = file.Directory ?? throw new IOException("немає теки"); // журнал
            if (file.Attributes.HasFlag(FileAttributes.ReparsePoint)) return "файл — посилання (reparse point)"; // журнал
            if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) return "тека — посилання (reparse point)"; // журнал
            const AccessControlSections sections = AccessControlSections.Owner | AccessControlSections.Access;
            var fileSddl = file.GetAccessControl(sections).GetSecurityDescriptorSddlForm(sections);
            if (Evaluate(fileSddl) is { } fileReason) return "файл: " + fileReason; // журнал
            var dirSddl = dir.GetAccessControl(sections).GetSecurityDescriptorSddlForm(sections);
            if (Evaluate(dirSddl) is { } dirReason) return "тека: " + dirReason; // журнал
            return null;
        }
        catch (Exception ex)
        {
            // Не вдалося перевірити — не довіряти.
            return "права не прочитано: " + ex.Message; // журнал
        }
    }

    /// <summary>Перевірити опис безпеки у формі SDDL (власник і DACL). null — гаразд.</summary>
    internal static string? Evaluate(string sddl)
    {
        RawSecurityDescriptor sd;
        try
        {
            sd = new RawSecurityDescriptor(sddl);
        }
        catch (ArgumentException)
        {
            return "опис прав не розібрано"; // журнал
        }
        if (sd.Owner is not { } owner || !IsTrustedOwner(owner))
            return $"власник {Describe(sd.Owner)} — не Адміністратори, SYSTEM чи TrustedInstaller"; // журнал
        if (sd.DiscretionaryAcl is null)
            return "немає списку доступу: змінити може будь-хто"; // журнал
        foreach (var ace in sd.DiscretionaryAcl)
        {
            if (ace is not QualifiedAce { AceQualifier: AceQualifier.AccessAllowed } allow) continue;
            // Лише для вкладених об'єктів — на сам файл чи теку не діє.
            if ((allow.AceFlags & AceFlags.InheritOnly) != 0) continue;
            if (IsTrustedTrustee(allow.SecurityIdentifier)) continue;
            if ((allow.AccessMask & WriteMask) != 0)
                return $"{Describe(allow.SecurityIdentifier)} може змінювати (0x{allow.AccessMask:X})"; // журнал
        }
        return null;
    }

    private static bool IsTrustedOwner(SecurityIdentifier sid) =>
        sid == System || sid == Administrators || sid == TrustedInstaller;

    private static bool IsTrustedTrustee(SecurityIdentifier sid) =>
        IsTrustedOwner(sid) || sid == CreatorOwner || sid == OwnerRights;

    private static string Describe(SecurityIdentifier? sid)
    {
        if (sid is null) return "(немає)"; // журнал
        try
        {
            return sid.Translate(typeof(NTAccount)).Value + " (" + sid.Value + ")";
        }
        catch (Exception ex) when (ex is IdentityNotMappedException or SystemException)
        {
            return sid.Value;
        }
    }
}
