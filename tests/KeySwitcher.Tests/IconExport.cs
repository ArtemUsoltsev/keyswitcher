using KeySwitcher.UI;

namespace KeySwitcher.Tests;

/// <summary>
/// Генератор значка exe з AppLogo. Звичайно нічого не робить; щоб оновити Resources/app.ico:
/// KS_ICO_OUT=src/KeySwitcher/Resources/app.ico dotnet test --filter IconExport
/// </summary>
public class IconExport
{
    [Fact]
    public void WriteAppIco()
    {
        var path = Environment.GetEnvironmentVariable("KS_ICO_OUT");
        if (string.IsNullOrEmpty(path)) return;
        using var f = File.Create(Path.GetFullPath(path));
        AppLogo.WriteIco(f);
    }
}
