using System.Diagnostics;
using KeySwitcher.Core;
using KeySwitcher.Infrastructure;
using KeySwitcher.Input;
using KeySwitcher.Layouts;
using KeySwitcher.Native;
using KeySwitcher.Settings;

namespace KeySwitcher.SelfTest;

/// <summary>
/// Наскрізна самоперевірка (розділ 12.2): власне вікно з TextBox, справжній хук,
/// натискання через SendInput без маркера з фонового потоку.
/// </summary>
internal static class SelfTestRunner
{
    public static string ReportPath => Path.Combine(Path.GetTempPath(), "KeySwitcher-selftest.txt");

    public static void WriteReport(IEnumerable<string> lines)
    {
        var all = lines.ToList();
        foreach (var l in all)
        {
            try { Console.WriteLine(l); } catch { }
        }
        try { File.WriteAllLines(ReportPath, all); } catch { }
    }

    public static int Run()
    {
        // Самоперевірка не пише в журнал користувача.
        Log.Disabled = true;
        using var form = new SelfTestForm();
        Application.Run(form);
        WriteReport(form.Report);
        return form.ExitCode;
    }

    private sealed class AbortException : Exception
    {
        public AbortException(string message) : base(message)
        {
        }
    }

    private sealed class SelfTestForm : Form
    {
        private readonly TextBox _box;
        private readonly TextBox _auto;
        private TextBox _target;
        private KeySwitcherHost? _host;
        public List<string> Report { get; } = new();
        public int ExitCode { get; private set; } = 1;

        public SelfTestForm()
        {
            Text = "KeySwitcher: самоперевірка";
            TopMost = true;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(520, 220);
            ShowInTaskbar = true;
            _box = new TextBox
            {
                Multiline = true,
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 14f),
                AcceptsReturn = true
            };
            Controls.Add(_box);
            // Поле з автодоповненням: підказка дописується виділеним «хвостом» одразу за набраним.
            _auto = new TextBox
            {
                Dock = DockStyle.Top,
                Font = new Font("Segoe UI", 14f),
                AutoCompleteMode = AutoCompleteMode.Append,
                AutoCompleteSource = AutoCompleteSource.CustomSource
            };
            _auto.AutoCompleteCustomSource.AddRange(new[] { "ghbdtn 123", "hello world" });
            Controls.Add(_auto);
            _target = _box;
            Shown += (_, _) => Begin();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _host?.Dispose();
            base.Dispose(disposing);
        }

        private void Begin()
        {
            try
            {
                // Налаштування за замовчуванням лише в пам'яті: файл не читаємо й не змінюємо.
                _host = new KeySwitcherHost(new AppSettings()) { InMemoryOnly = true };
                _host.Start();
            }
            catch (Exception ex)
            {
                Report.Add("FAIL | запуск | " + ex.Message);
                Close();
                return;
            }
            var thread = new Thread(Worker) { IsBackground = true, Name = "SelfTest" };
            thread.Start();
        }

        private T Ui<T>(Func<T> f) => (T)Invoke(f)!;
        private void Ui(Action a) => Invoke(a);

        private void Worker()
        {
            int failed = 0;
            try
            {
                _host!.ModelsLoaded.Wait(TimeSpan.FromSeconds(30));
                var layouts = _host.Layouts;
                if (!layouts.Has(Lang.En) || !layouts.Has(Lang.Uk))
                    throw new AbortException("немає розкладки EN або UK");

                TakeFocus();

                failed += Scenario("ghbdsn (пробіл) в EN", Lang.En, () => TypeKeys("ghbdsn "), "привіт ", Lang.Uk);
                failed += Scenario("руддщ (пробіл) в UK", Lang.Uk, () => TypeKeys("hello "), "hello ", Lang.En);
                failed += Scenario("hello (пробіл) в EN", Lang.En, () => TypeKeys("hello "), "hello ", Lang.En);
                failed += Scenario("ghbdsn (пробіл) + Pause", Lang.En, () =>
                {
                    TypeKeys("ghbdsn ");
                    Thread.Sleep(400);
                    Key(VirtualKeys.Pause);
                }, "ghbdsn ", Lang.En);
                failed += Scenario("ntcn + Pause", Lang.En, () =>
                {
                    TypeKeys("ntcn");
                    Key(VirtualKeys.Pause);
                }, "тест", Lang.Uk);
                failed += Scenario("ntcn + подвійний Shift", Lang.En, () =>
                {
                    TypeKeys("ntcn");
                    Key(VirtualKeys.LShift);
                    Thread.Sleep(30);
                    Key(VirtualKeys.LShift);
                }, "тест", Lang.Uk);
                // Попередні короткі слова виправляються разом із наступним словом (v1.4.0).
                failed += Scenario("f z ntrcn (пробіл) в EN", Lang.En, () => TypeKeys("f z ntrcn "), "а я текст ", Lang.Uk);
                failed += SelectionScenario();
                _target = _auto;
                failed += Scenario("автодоповнення: ghbdtn (пробіл) в EN", Lang.En, () => TypeKeys("ghbdtn "), "привет ", Lang.Uk);
                failed += Scenario("автодоповнення: ntcn + Pause", Lang.En, () =>
                {
                    TypeKeys("ntcn");
                    Key(VirtualKeys.Pause);
                }, "тест", Lang.Uk);
                failed += Scenario("автодоповнення: hello (пробіл) в EN", Lang.En, () => TypeKeys("hello "), "hello world", Lang.En);
                _target = _box;
            }
            catch (Exception ex)
            {
                failed++;
                Report.Add("FAIL | самоперевірку перервано | " + ex.Message);
            }
            finally
            {
                ExitCode = failed == 0 ? 0 : 1;
                Report.Add(failed == 0 ? "РЕЗУЛЬТАТ: усі сценарії PASS" : $"РЕЗУЛЬТАТ: провалів {failed}");
                try { BeginInvoke(Close); } catch { }
            }
        }

        private void TakeFocus()
        {
            Ui(() =>
            {
                var fg = Win32.GetForegroundWindow();
                uint fgThread = Win32.GetWindowThreadProcessId(fg, out _);
                uint me = Win32.GetCurrentThreadId();
                bool attached = fgThread != me && Win32.AttachThreadInput(fgThread, me, true);
                Win32.ShowWindow(Handle, Win32.SW_RESTORE);
                Win32.BringWindowToTop(Handle);
                Win32.SetForegroundWindow(Handle);
                if (attached) Win32.AttachThreadInput(fgThread, me, false);
                Activate();
                _box.Focus();
            });
            Thread.Sleep(200);
        }

        private void EnsureForeground()
        {
            if (!Ui(() => Win32.GetForegroundWindow() == Handle))
                throw new AbortException("активне не вікно самоперевірки; друк зупинено");
        }

        private void Prepare(Lang lang)
        {
            EnsureForeground();
            Ui(() =>
            {
                _target.Clear();
                _target.Focus();
                Win32.ActivateKeyboardLayout(_host!.Layouts.Layouts[lang], 0);
                _host.ResetWord();
            });
            Thread.Sleep(100);
        }

        private void Key(int vk, bool extended = false)
        {
            EnsureForeground();
            InputSender.SendRawKey(vk, false, extended);
            Thread.Sleep(15);
            InputSender.SendRawKey(vk, true, extended);
            Thread.Sleep(15);
        }

        private void TypeKeys(string enKeys)
        {
            foreach (var ch in enKeys)
            {
                int vk = ch == ' ' ? VirtualKeys.Space : char.ToUpperInvariant(ch);
                Key(vk);
            }
        }

        private (string Text, Lang? Lang) Read() => Ui(() =>
            (_target.Text, LayoutService.LangOf(Win32.GetKeyboardLayout(0))));

        private int Scenario(string name, Lang start, Action input, string expectedText, Lang expectedLang)
        {
            Prepare(start);
            input();
            Thread.Sleep(500);
            var (text, lang) = Read();
            bool ok = text == expectedText && lang == expectedLang;
            Report.Add($"{(ok ? "PASS" : "FAIL")} | {name} | очікувано: '{expectedText}', {expectedLang.Badge()} | отримано: '{text}', {lang?.Badge() ?? "?"}");
            return ok ? 0 : 1;
        }

        private int SelectionScenario()
        {
            const string name = "виділене 'руддщ' + Shift+Pause";
            string? before = Ui(() => Clipboard.ContainsText() ? Clipboard.GetText() : null);
            Prepare(Lang.Uk);
            Ui(() =>
            {
                _box.Text = "руддщ";
                _box.SelectAll();
            });
            EnsureForeground();
            InputSender.SendRawKey(VirtualKeys.LShift, false);
            try
            {
                Thread.Sleep(15);
                Key(VirtualKeys.Pause);
            }
            finally
            {
                InputSender.SendRawKey(VirtualKeys.LShift, true);
            }

            var sw = Stopwatch.StartNew();
            (string Text, Lang? Lang) result;
            do
            {
                Thread.Sleep(100);
                result = Read();
            } while (result.Text != "hello" && sw.ElapsedMilliseconds < 2000);
            Thread.Sleep(800); // відновлення буфера обміну через 300 мс + запас
            result = Read();
            string? after = Ui(() => Clipboard.ContainsText() ? Clipboard.GetText() : null);
            bool clipOk = string.IsNullOrEmpty(before) ? string.IsNullOrEmpty(after) : before == after;
            bool ok = result.Text == "hello" && result.Lang == Lang.En && clipOk;
            Report.Add($"{(ok ? "PASS" : "FAIL")} | {name} | очікувано: 'hello', EN, буфер обміну відновлено | " +
                       $"отримано: '{result.Text}', {result.Lang?.Badge() ?? "?"}, буфер обміну {(clipOk ? "відновлено" : "НЕ відновлено")}");
            return ok ? 0 : 1;
        }
    }
}
