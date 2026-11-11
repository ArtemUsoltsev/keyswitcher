using System.Runtime.ExceptionServices;
using KeySwitcher.Infrastructure;
using KeySwitcher.Native;

namespace KeySwitcher.Input;

/// <summary>
/// Окремий потік із власним циклом повідомлень для LL-хуків клавіатури й миші.
/// UI-потік може бути зайнятий (вікна, диск, буфер обміну) — набір від цього не гальмує,
/// і Windows не зніме хук через LowLevelHooksTimeout.
/// </summary>
internal sealed class HookThread : IDisposable
{
    private const int WmReinstall = Win32.WM_APP + 1;

    private readonly KeyboardHook _keyboard;
    private readonly MouseHook _mouse;
    private Thread? _thread;
    private uint _threadId;

    public HookThread(KeyboardHook.KeyHandler onKey, Action onClick, Action onWheel)
    {
        _keyboard = new KeyboardHook(onKey);
        _mouse = new MouseHook(onClick, onWheel);
    }

    public bool Running => _thread is { IsAlive: true };

    /// <summary>Остання подія будь-якого з хуків (Environment.TickCount64).</summary>
    public long LastCallbackTick => Math.Max(_keyboard.LastCallbackTick, _mouse.LastCallbackTick);

    public void Start()
    {
        if (Running) return;
        using var ready = new ManualResetEventSlim();
        ExceptionDispatchInfo? error = null;
        _thread = new Thread(() =>
        {
            try
            {
                _threadId = Win32.GetCurrentThreadId();
                Win32.PeekMessage(out _, 0, 0, 0, Win32.PM_NOREMOVE); // створює чергу повідомлень потоку
                _keyboard.Install();
                _mouse.Install();
            }
            catch (Exception ex)
            {
                error = ExceptionDispatchInfo.Capture(ex);
                _keyboard.Uninstall();
                ready.Set();
                return;
            }
            ready.Set();
            try
            {
                while (Win32.GetMessage(out var msg, 0, 0, 0) > 0)
                {
                    if (msg.hwnd == 0 && msg.message == WmReinstall)
                    {
                        // H-11: збій перевстановлення не має завершувати потік — сторож спробує ще.
                        try
                        {
                            _keyboard.Uninstall();
                            _mouse.Uninstall();
                            _keyboard.Install();
                            _mouse.Install();
                            Log.Info("хуки перевстановлено");
                        }
                        catch (Exception ex)
                        {
                            Log.Error("перевстановлення хуків", ex);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("потік хуків", ex);
            }
            finally
            {
                _keyboard.Uninstall();
                _mouse.Uninstall();
            }
        })
        {
            IsBackground = true,
            Name = "KeySwitcher hooks",
            Priority = ThreadPriority.AboveNormal
        };
        _thread.Start();
        ready.Wait();
        if (error is not null)
        {
            _thread = null;
            error.Throw();
        }
    }

    /// <summary>Зняти й знову встановити хуки (сторож помітив, що Windows їх зняла).</summary>
    public void Reinstall()
    {
        if (Running) Win32.PostThreadMessage(_threadId, WmReinstall, 0, 0);
    }

    public void Stop()
    {
        var thread = _thread;
        if (thread is null) return;
        _thread = null;
        Win32.PostThreadMessage(_threadId, Win32.WM_QUIT, 0, 0);
        thread.Join(2000);
    }

    public void Dispose() => Stop();
}
