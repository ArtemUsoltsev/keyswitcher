using KeySwitcher.Core;
using KeySwitcher.Native;
using KeySwitcher.UI;

namespace KeySwitcher.Tests;

/// <summary>
/// Лічильник GDI-об'єктів спільний для всього процесу: паралельні тести з вікнами зсувають його, тож ці тести
/// йдуть окремо від решти.
/// </summary>
[CollectionDefinition(nameof(GdiCounting), DisableParallelization = true)]
public sealed class GdiCounting { }

[Collection(nameof(GdiCounting))]
public class TrayIconRendererTests
{
    private static uint GdiObjects() => Win32.GetGuiResources(Win32.GetCurrentProcess(), Win32.GR_GDIOBJECTS);

    [Fact]
    public void ThousandIconSwapsDoNotLeakGdiObjects()
    {
        using var icon = new NotifyIcon();
        using var renderer = new TrayIconRenderer();
        var langs = new Lang?[] { Lang.En, Lang.Uk, Lang.Ru, null };
        // Прогрів: шрифти й кисті GDI+ кешуються при першому використанні.
        for (int i = 0; i < 20; i++) renderer.Apply(icon, langs[i % 4], i % 2 == 0);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        uint before = GdiObjects();
        for (int i = 0; i < 1000; i++) renderer.Apply(icon, langs[i % 4], i % 3 != 0);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        uint after = GdiObjects();
        Assert.True(after <= before + 10, $"GDI-об'єктів було {before}, стало {after}");
    }

    [Theory]
    [InlineData(16)]
    [InlineData(32)]
    public void CreatesIconOfRequestedSize(int size)
    {
        using var icon = TrayIconRenderer.Create(Lang.Uk, true, size);
        Assert.Equal(size, icon.Width);
        Win32.DestroyIcon(icon.Handle);
    }
}
