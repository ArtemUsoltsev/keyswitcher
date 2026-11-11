using System.ComponentModel;
using System.Runtime.InteropServices;
using KeySwitcher.Infrastructure;
using KeySwitcher.Native;

namespace KeySwitcher.Input;

/// <summary>WH_MOUSE_LL: скидання буфера слова на клік; коліщатко скасовує «окремий Right Ctrl».</summary>
internal sealed class MouseHook : IDisposable
{
    private readonly Win32.LowLevelProc _proc;
    private readonly Action _onClick;
    private readonly Action _onWheel;
    private nint _hook;
    private long _lastCallback = Environment.TickCount64;

    public MouseHook(Action onClick, Action onWheel)
    {
        _onClick = onClick;
        _onWheel = onWheel;
        _proc = Callback;
    }

    /// <summary>Коли колбек викликався востаннє (Environment.TickCount64) — для сторожа хука.</summary>
    public long LastCallbackTick => Interlocked.Read(ref _lastCallback);

    public void Install()
    {
        if (_hook != 0) return;
        _hook = Win32.SetWindowsHookEx(Win32.WH_MOUSE_LL, _proc, Win32.GetModuleHandle(null), 0);
        if (_hook == 0) throw new Win32Exception(Marshal.GetLastWin32Error(), "SetWindowsHookEx(WH_MOUSE_LL)");
    }

    public void Uninstall()
    {
        if (_hook == 0) return;
        Win32.UnhookWindowsHookEx(_hook);
        _hook = 0;
    }

    private nint Callback(int nCode, nint wParam, nint lParam)
    {
        try
        {
            Interlocked.Exchange(ref _lastCallback, Environment.TickCount64);
            if (nCode >= 0)
            {
                int msg = (int)wParam;
                bool click = msg is Win32.WM_LBUTTONDOWN or Win32.WM_RBUTTONDOWN or Win32.WM_MBUTTONDOWN or Win32.WM_XBUTTONDOWN;
                bool wheel = msg is Win32.WM_MOUSEWHEEL or Win32.WM_MOUSEHWHEEL;
                if (click || wheel)
                {
                    var data = Marshal.PtrToStructure<Win32.MSLLHOOKSTRUCT>(lParam);
                    if (data.dwExtraInfo != Win32.InjectionMarker)
                    {
                        if (click) _onClick();
                        else _onWheel();
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("помилка в хуку миші", ex);
        }
        return Win32.CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    public void Dispose() => Uninstall();
}
