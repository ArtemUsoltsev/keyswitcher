using KeySwitcher.Core;
using KeySwitcher.Infrastructure;
using KeySwitcher.Native;

namespace KeySwitcher.Layouts;

/// <summary>Перелік розкладок, поточна розкладка активного вікна, перемикання (5.1, 6.7).</summary>
internal sealed class LayoutService
{
    private readonly Dictionary<Lang, nint> _layouts = new();

    public LayoutService() => Refresh();

    public IReadOnlyDictionary<Lang, nint> Layouts => _layouts;

    public bool Has(Lang lang) => _layouts.ContainsKey(lang);

    private nint[] _list = Array.Empty<nint>();

    public void Refresh()
    {
        var previous = new Dictionary<Lang, nint>(_layouts);
        _layouts.Clear();
        _list = CurrentList();
        foreach (var hkl in _list)
        {
            if (LangOf(hkl) is Lang lang)
                _layouts.TryAdd(lang, hkl); // кілька розкладок мови: спершу перша знайдена
        }
        // Якщо раніше вже бачили активною іншу розкладку тієї ж мови і вона лишилася — зберегти її.
        foreach (var (lang, hkl) in previous)
            if (_layouts.ContainsKey(lang) && _list.Contains(hkl)) _layouts[lang] = hkl;
    }

    private static nint[] CurrentList()
    {
        int n = Win32.GetKeyboardLayoutList(0, null);
        var list = new nint[Math.Max(n, 1)];
        n = Win32.GetKeyboardLayoutList(list.Length, list);
        return list.Take(Math.Max(n, 0)).ToArray();
    }

    /// <summary>Чи змінився перелік розкладок у Windows (додали або видалили мову).</summary>
    public bool ListChanged() => !CurrentList().SequenceEqual(_list);

    /// <summary>
    /// Активна розкладка <paramref name="hkl"/> — інша розкладка вже відомої мови (наприклад, друга українська)?
    /// Тоді запам'ятати її і повернути мову, таблицю якої треба перебудувати.
    /// </summary>
    public Lang? Observe(nint hkl)
    {
        if (LangOf(hkl) is not Lang lang || !_layouts.TryGetValue(lang, out var known) || known == hkl) return null;
        if (!_list.Contains(hkl)) return null;
        _layouts[lang] = hkl;
        return lang;
    }

    public ILayoutTable BuildTable(Lang lang) => WindowsLayoutTable.Build(lang, _layouts[lang]);

    public static Lang? LangOf(nint hkl)
    {
        int langId = (int)((long)hkl & 0xFFFF);
        int device = (int)(((long)hkl >> 16) & 0xFFFF);
        // Розкладка іншої мови, додана під цю (US під українською: 0x04090422) — не таблиця цієї мови.
        // Варіанти розкладок (0xFxxx: «Українська розширена») приймаються за мовою.
        if (device != 0 && (device & 0xF000) == 0 && (device & 0x3FF) != (langId & 0x3FF)) return null;
        return LangExtensions.FromLangId(langId);
    }

    public static nint ForegroundLayout()
    {
        var hwnd = Win32.GetForegroundWindow();
        uint tid = Win32.GetWindowThreadProcessId(hwnd, out _);
        return Win32.GetKeyboardLayout(tid);
    }

    public static Lang? CurrentLanguage() => LangOf(ForegroundLayout());

    public IEnumerable<ILayoutTable> BuildTables() =>
        _layouts.Select(kv => (ILayoutTable)WindowsLayoutTable.Build(kv.Key, kv.Value)).ToList();

    /// <summary>Перемкнути розкладку активного вікна; через 150 мс перевірити й повторити через фокус-вікно.</summary>
    public void SwitchForeground(Lang lang)
    {
        if (!_layouts.TryGetValue(lang, out var hkl)) return;
        var hwnd = Win32.GetForegroundWindow();
        if (hwnd == 0) return;
        Win32.PostMessage(hwnd, Win32.WM_INPUTLANGCHANGEREQUEST, 0, hkl);

        var timer = new System.Windows.Forms.Timer { Interval = 150 };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            timer.Dispose();
            try
            {
                uint tid = Win32.GetWindowThreadProcessId(hwnd, out _);
                if (LangOf(Win32.GetKeyboardLayout(tid)) == lang) return;
                var info = new Win32.GUITHREADINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Win32.GUITHREADINFO>() };
                if (Win32.GetGUIThreadInfo(tid, ref info) && info.hwndFocus != 0)
                    Win32.PostMessage(info.hwndFocus, Win32.WM_INPUTLANGCHANGEREQUEST, 0, hkl);
            }
            catch (Exception ex)
            {
                Log.Error("перевірка перемикання розкладки", ex);
            }
        };
        timer.Start();
    }
}
