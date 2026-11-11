using System.Runtime.InteropServices;
using KeySwitcher.UI.Fluent;

namespace KeySwitcher.UI;

/// <summary>
/// Плашка поверх усіх вікон (мова біля курсора, підказка): не забирає фокус і пропускає клацання крізь себе.
/// Для верхнього вікна WS_EX_TRANSPARENT діє лише разом із WS_EX_LAYERED, а шарувате вікно без
/// SetLayeredWindowAttributes не малюється зовсім — тому альфа 255 задається одразу після створення.
/// </summary>
internal abstract class ClickThroughWindow : Form
{
    private const int WS_EX_TOPMOST = 0x8, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80,
        WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000;
    private const int WM_NCHITTEST = 0x0084, WM_MOUSEACTIVATE = 0x0021;
    private const int HTTRANSPARENT = -1, MA_NOACTIVATE = 3;

    protected ClickThroughWindow()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        SetStyle(ControlStyles.Selectable, false);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TOPMOST | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_LAYERED;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        NativeUi.SetLayeredWindowAttributes(Handle, 0, 255, NativeUi.LWA_ALPHA);
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WM_NCHITTEST:
                m.Result = HTTRANSPARENT;
                return;
            case WM_MOUSEACTIVATE:
                m.Result = MA_NOACTIVATE;
                return;
        }
        base.WndProc(ref m);
    }

    /// <summary>Заокруглена форма вікна; попередня область звільняється.</summary>
    protected void SetRoundRegion(int width, int height, float radius)
    {
        var old = Region;
        using (var path = Draw.Round(new RectangleF(0, 0, width, height), radius))
            Region = new Region(path);
        old?.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        var region = disposing ? Region : null;
        base.Dispose(disposing);
        region?.Dispose();
    }
}

/// <summary>Виклики Win32 для інтерфейсу (окремо від Native.Win32, який належить хосту).</summary>
internal static class NativeUi
{
    public const uint LWA_ALPHA = 0x2;
    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const int MDT_EFFECTIVE_DPI = 0;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetLayeredWindowAttributes(nint hwnd, uint crKey, byte bAlpha, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint hwnd, uint flags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(nint hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    /// <summary>Масштаб, з яким вікно саме себе бачить (96 — програма без підтримки DPI).</summary>
    public static int WindowDpi(nint hwnd)
    {
        try { return (int)GetDpiForWindow(hwnd); }
        catch (EntryPointNotFoundException) { return 0; }
    }

    /// <summary>Справжній масштаб монітора, на якому вікно.</summary>
    public static int MonitorDpi(nint hwnd)
    {
        try { return MonitorDpiOf(MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST)); }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException) { return 0; }
    }

    private static int MonitorDpiOf(nint monitor) =>
        monitor != 0 && GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, out var x, out _) == 0 ? (int)x : 0;

    /// <summary>
    /// Прямокутник курсора з координат клієнтської області вікна в екранні фізичні пікселі.
    /// Програма без підтримки DPI (чи з системною) повідомляє курсор у своїх логічних пікселях, а Windows
    /// розтягує її вікно до масштабу монітора: координати множаться на monitorDpi / windowDpi.
    /// </summary>
    public static Rectangle CaretToScreen(Rectangle client, Point physicalOrigin, int windowDpi, int monitorDpi)
    {
        if (windowDpi <= 0 || monitorDpi <= 0 || windowDpi == monitorDpi)
            return new Rectangle(physicalOrigin.X + client.X, physicalOrigin.Y + client.Y, Math.Max(1, client.Width), client.Height);
        double k = monitorDpi / (double)windowDpi;
        int left = physicalOrigin.X + (int)Math.Round(client.X * k);
        int top = physicalOrigin.Y + (int)Math.Round(client.Y * k);
        int right = physicalOrigin.X + (int)Math.Round(client.Right * k);
        int bottom = physicalOrigin.Y + (int)Math.Round(client.Bottom * k);
        return new Rectangle(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));
    }
}
