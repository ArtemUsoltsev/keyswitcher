using System.Diagnostics;
using System.IO;
using System.Reflection;

namespace KeySwitcher.Infrastructure;

/// <summary>
/// Повна інструкція: HTML, вбудований у exe (<c>Resources/guide/uk.html</c>, <c>en.html</c>). Відкривається в браузері
/// з копії в <c>%LocalAppData%\KeySwitcher</c> — тека користувача, запис у неї не потребує прав адміністратора.
/// </summary>
internal static class UserGuide
{
    public static string ResourceName(bool english) => english ? "KeySwitcher.guide.en.html" : "KeySwitcher.guide.uk.html";

    /// <summary>Записує інструкцію мовою інтерфейсу й відкриває її. false — не вдалося.</summary>
    public static bool Open()
    {
        try
        {
            var path = Extract(Loc.IsEnglish);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("інструкція", ex); // журнал
            return false;
        }
    }

    /// <summary>Копія інструкції на диску; переписується щоразу, щоб після оновлення програми не лишалась стара.</summary>
    public static string Extract(bool english)
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KeySwitcher");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, english ? "KeySwitcher-guide.html" : "KeySwitcher-instrukcia.html");
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName(english))
                           ?? throw new FileNotFoundException(ResourceName(english));
        var tmp = path + ".tmp";
        using (var file = File.Create(tmp)) stream.CopyTo(file);
        File.Move(tmp, path, overwrite: true);
        return path;
    }
}
