using System.ComponentModel;
using System.Runtime.InteropServices;
using KeySwitcher.Infrastructure;
using KeySwitcher.Native;

namespace KeySwitcher.Input;

/// <summary>
/// WH_KEYBOARD_LL. Встановлюється в окремому потоці з циклом повідомлень (<see cref="HookThread"/>),
/// щоб затримки UI-потоку не гальмували клавіатуру. Обробник повертає true, щоб поглинути клавішу.
/// </summary>
internal sealed class KeyboardHook : IDisposable
{
    /// <param name="replayed">Клавіша, яку ми затримали й повторили: програма її отримає, поглинути не можна.</param>
    public delegate bool KeyHandler(int vk, bool extended, bool down, bool replayed);

    // Делегат тримаємо в полі, інакше його збере GC.
    private readonly Win32.LowLevelProc _proc;
    private readonly KeyHandler _handler;
    private nint _hook;

    public KeyboardHook(KeyHandler handler)
    {
        _handler = handler;
        _proc = Callback;
    }

    public bool Installed => _hook != 0;

    /// <summary>Коли колбек викликався востаннє (Environment.TickCount64) — для сторожа хука.</summary>
    public long LastCallbackTick => Interlocked.Read(ref _lastCallback);
    private long _lastCallback = Environment.TickCount64;

    public void Install()
    {
        if (_hook != 0) return;
        _hook = Win32.SetWindowsHookEx(Win32.WH_KEYBOARD_LL, _proc, Win32.GetModuleHandle(null), 0);
        if (_hook == 0) throw new Win32Exception(Marshal.GetLastWin32Error(), "SetWindowsHookEx(WH_KEYBOARD_LL)");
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
                var data = Marshal.PtrToStructure<Win32.KBDLLHOOKSTRUCT>(lParam);
                if (data.dwExtraInfo != Win32.InjectionMarker)
                {
                    int msg = (int)wParam;
                    bool down = msg is Win32.WM_KEYDOWN or Win32.WM_SYSKEYDOWN;
                    bool up = msg is Win32.WM_KEYUP or Win32.WM_SYSKEYUP;
                    bool extended = (data.flags & Win32.LLKHF_EXTENDED) != 0;
                    bool replayed = data.dwExtraInfo == Win32.ReplayMarker;
                    // H-03: повторену клавішу теж можна поглинути — ядро бачить її вперше
                    // (або хост знову затримує її до наступної заміни).
                    if ((down || up) && _handler((int)data.vkCode, extended, down, replayed))
                        return 1;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("помилка в клавіатурному хуку", ex);
        }
        return Win32.CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    public void Dispose() => Uninstall();
}
