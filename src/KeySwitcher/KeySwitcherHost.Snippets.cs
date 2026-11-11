using KeySwitcher.Core;
using KeySwitcher.Infrastructure;
using KeySwitcher.Input;
using KeySwitcher.Native;
using KeySwitcher.Settings;

namespace KeySwitcher;

/// <summary>Сніпети (Б4): завантаження snippets.json і вставка тексту.</summary>
internal sealed partial class KeySwitcherHost
{
    /// <summary>Сніпети, що діють зараз.</summary>
    public SnippetSettings SnippetSettings { get; private set; } = new();

    private void LoadSnippets()
    {
        ApplySnippets(new SnippetStore().Load());
        SnippetStore.Saved += s => _ui.Post(_ => ApplySnippets(s), null);
    }

    public void ApplySnippets(SnippetSettings settings)
    {
        settings.Sanitize();
        SnippetSettings = settings;
        var set = settings.ToSnippets();
        lock (_sync) Engine.Snippets = set;
    }

    /// <summary>
    /// Розгорнути сніпет: короткий однорядковий текст друкується, довгий чи багаторядковий — вставляється
    /// через буфер обміну, попередній вміст якого потім повертається.
    /// </summary>
    private void ExecuteSnippet(ReplaceCommand r, ReplaceTicket? ticket = null)
    {
        if (!Snippets.NeedsClipboard(r.Text))
        {
            try
            {
                InputSender.SendReplace(r.Backspaces + (HasEditSelection() ? 1 : 0), r.Text);
            }
            finally
            {
                ReleaseHeldKeys(ticket);
            }
            Log.Info($"сніпет: {r.Text.TrimEnd().Length} символів, {ForegroundProcessName()}");
            return;
        }
        _ = PasteSnippetAsync(r, ticket);
    }

    private async Task PasteSnippetAsync(ReplaceCommand r, ReplaceTicket? ticket)
    {
        DataObject? saved = null;
        uint seq = 0;
        bool pasted = false;
        // H-06: попереднє перетворення чи сніпет ще не відновили буфер — дочекатися, інакше «оригіналом»
        // стане наш тимчасовий текст.
        await _clipboardGate.WaitAsync();
        try
        {
            var snapshot = await ClipboardRetry(() => SnapshotClipboard());
            // H-07: буфер не вдалося зберегти повністю — не ризикувати вмістом користувача, надрукувати.
            if (!snapshot.Complete) throw new System.Runtime.InteropServices.ExternalException("буфер обміну зберегти не вдалося"); // журнал
            saved = snapshot.Data;
            var text = Snippets.ToWindowsText(r.Text);
            await ClipboardRetry<object?>(() => { Clipboard.SetDataObject(PrivateText(text), true); return null; });
            seq = Win32.GetClipboardSequenceNumber();
            InputSender.SendReplace(r.Backspaces + (HasEditSelection() ? 1 : 0), string.Empty);
            InputSender.SendCtrlChord(VirtualKeys.V);
            pasted = true;
            Log.Info($"сніпет через буфер обміну: {r.Text.TrimEnd().Length} символів, {ForegroundProcessName()}");
        }
        catch (Exception ex)
        {
            Log.Error("вставка сніпета", ex);
            // Буфер обміну зайнятий: надрукувати текст, щоб не втратити ні скорочення, ні пробіл.
            if (!pasted) InputSender.SendReplace(r.Backspaces, Snippets.ToWindowsText(r.Text).Replace("\r\n", "\r"));
        }
        finally
        {
            // Enter чи Tab, поглинуті перед сніпетом, і клавіші, натиснуті під час вставки, — уже після неї.
            ReleaseHeldKeys(ticket);
        }
        try
        {
            if (!pasted) return;
            // Повільні програми (RDP, Electron) читають буфер із затримкою: не відновлювати його надто рано.
            await Task.Delay(500);
            if (Win32.GetClipboardSequenceNumber() == seq) await RestoreClipboard(saved);
        }
        catch (Exception ex)
        {
            Log.Error("відновлення буфера обміну після сніпета", ex);
        }
        finally
        {
            _clipboardGate.Release();
        }
    }
}
