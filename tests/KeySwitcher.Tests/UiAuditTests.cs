using System.Diagnostics;
using KeySwitcher.Core;
using KeySwitcher.Settings;
using KeySwitcher.UI;
using KeySwitcher.UI.Fluent;

namespace KeySwitcher.Tests;

/// <summary>Аудит інтерфейсу 2026-11-11: U-01, U-02, U-04, U-06, U-09, U-10, U-11, S-11, префікс сніпета.</summary>
public class UiAuditTests
{
    private static void Sta(Action body)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw new Xunit.Sdk.XunitException(error.ToString());
    }

    private static Control Find(Control root, string name) =>
        root.Controls.Find(name, searchAllChildren: true).FirstOrDefault()
        ?? throw new InvalidOperationException("немає елемента " + name);

    private static string Words(int count, string prefix = "слово") =>
        string.Join("\n", Enumerable.Range(0, count).Select(i => prefix + i));

    // ---- U-01: список слів ----

    [Fact]
    public void WordListModelAddsTenThousandWordsWithoutDuplicates()
    {
        var model = new WordListModel(Array.Empty<string>(), w => w.Trim());
        var sw = Stopwatch.StartNew();
        Assert.Equal(10_000, model.Add(Words(10_000)));
        sw.Stop();
        Assert.Equal(10_000, model.Count);
        Assert.True(sw.ElapsedMilliseconds < 2000, $"додавання 10 000 слів тривало {sw.ElapsedMilliseconds} мс");

        // Повтори без урахування регістру й порожні частини не додаються.
        Assert.Equal(0, model.Add("СЛОВО5, слово17;\t\n  \r\n"));
        Assert.Equal(1, model.Add("слово5\nНове"));
        Assert.Equal(10_001, model.Count);
        Assert.Equal("Нове", model[10_000]);
    }

    [Fact]
    public void WordListModelRemoveAndSetItemsKeepDuplicateCheckInSync()
    {
        var model = new WordListModel(new[] { "a", "b", "A", "c" }, w => w);
        Assert.Equal(new[] { "a", "b", "c" }, model.Items);
        Assert.True(model.RemoveAt(0));
        Assert.False(model.RemoveAt(5));
        Assert.Equal(1, model.Add("A"));
        Assert.Equal(new[] { "b", "c", "A" }, model.Items);

        Assert.False(model.SetItems(new[] { "b", "c", "A" }));
        Assert.True(model.SetItems(new[] { "x", "X", "y" }));
        Assert.Equal(new[] { "x", "y" }, model.Items);
        Assert.Equal(0, model.Add("x"));
    }

    [Fact]
    public void ListCardUsesOneControlForTenThousandWords()
    {
        Sta(() =>
        {
            using var form = new Form();
            var card = new ListCard("слово", Enumerable.Range(0, 10_000).Select(i => "w" + i), w => w.Trim());
            form.Controls.Add(card);
            card.Width = 500;
            int controls = card.Controls.Count;
            Assert.True(controls <= 4, $"елементів у картці: {controls}");

            int changed = 0;
            card.Changed += () => changed++;
            card.AddItem(Words(5_000, "n"));
            Assert.Equal(15_000, card.Items.Count);
            Assert.Equal(1, changed);
            Assert.Equal(controls, card.Controls.Count);

            card.AddItem("w1\nw2");
            Assert.Equal(1, changed);

            card.RemoveAt(0);
            Assert.Equal(2, changed);
            Assert.Equal("w1", card.Items[0]);
            Assert.Equal(controls, card.Controls.Count);

            // Висота картки обмежена: список прокручується всередині.
            Assert.Equal(WordListView.MaxVisibleRows * card.View.RowHeight, card.View.PreferredHeight);

            card.ReadOnly = true;
            card.RemoveAt(0);
            Assert.Equal(2, changed);
        });
    }

    [Fact]
    public void WordListViewKeyboardSelectionStaysInRange()
    {
        Sta(() =>
        {
            var model = new WordListModel(new[] { "a", "b", "c" }, w => w);
            using var view = new WordListView(model);
            view.SetBounds(0, 0, 300, view.PreferredHeight);
            view.SelectedIndex = 10;
            Assert.Equal(2, view.SelectedIndex);
            model.RemoveAt(2);
            view.ItemsChanged();
            Assert.Equal(1, view.SelectedIndex);
            Assert.Equal(AccessibleRole.List, view.AccessibilityObject.Role);
            Assert.Equal(2, view.AccessibilityObject.GetChildCount());
            Assert.Equal("b", view.AccessibilityObject.GetChild(1)!.Name);
        });
    }

    // ---- U-02: гарячі клавіші ----

    [Fact]
    public void DuplicateHotkeyIsRejectedButOtherChangesAreKept()
    {
        var previous = new AppSettings();
        var proposed = previous.Clone();
        proposed.HotkeyConvertSelection = previous.HotkeyConvertWord;
        proposed.MinWordLength = 4;

        var result = HotkeyGuard.Resolve(previous, proposed);
        Assert.NotNull(result.Error);
        Assert.Equal(new[] { nameof(AppSettings.HotkeyConvertSelection) }, result.Rejected);
        Assert.Equal(previous.HotkeyConvertSelection, result.Settings.HotkeyConvertSelection);
        Assert.Equal(4, result.Settings.MinWordLength);
        Assert.Null(result.Settings.ValidateHotkeys());
    }

    [Fact]
    public void ReservedHotkeyAndCtrlConflictAreRejected()
    {
        var previous = new AppSettings();
        var reserved = previous.Clone();
        reserved.HotkeyChangeCase = "Ctrl+C";
        var r1 = HotkeyGuard.Resolve(previous, reserved);
        Assert.Equal(new[] { nameof(AppSettings.HotkeyChangeCase) }, r1.Rejected);
        Assert.Equal(previous.HotkeyChangeCase, r1.Settings.HotkeyChangeCase);

        var withRightCtrl = previous.Clone();
        withRightCtrl.HotkeyConvertClipboard = "Right Ctrl";
        Assert.Null(HotkeyGuard.Resolve(previous, withRightCtrl).Error);
        var conflict = withRightCtrl.Clone();
        conflict.CtrlSwitchesLayout = true;
        var r2 = HotkeyGuard.Resolve(withRightCtrl, conflict);
        Assert.Equal(new[] { nameof(AppSettings.CtrlSwitchesLayout) }, r2.Rejected);
        Assert.False(r2.Settings.CtrlSwitchesLayout);
    }

    [Fact]
    public void InvalidPreviousHotkeysDoNotBlockOtherSettings()
    {
        // Наприклад, задано policy.json: дві дії на одній клавіші.
        var previous = new AppSettings { HotkeyConvertSelection = "Pause" };
        var proposed = previous.Clone();
        proposed.FixCapsLock = false;
        var result = HotkeyGuard.Resolve(previous, proposed);
        Assert.NotNull(result.Error);
        Assert.False(result.Settings.FixCapsLock);
        Assert.Equal("Pause", result.Settings.HotkeyConvertSelection);
    }

    [Fact]
    public void SettingsFormRevertsInvalidHotkeyAndKeepsSaving()
    {
        Sta(() =>
        {
            AppSettings? saved = null;
            using var form = new SettingsForm(new AppSettings(), russianInstalled: true, page: SettingsForm.PageHotkeys);
            form.Saved += s => saved = s;
            var box = (HotkeyBox)Find(form, "HotkeyConvertSelection");
            var before = box.Value;

            box.Record(Hotkey.Parse("Pause"));
            Assert.Equal(before, box.Value);
            Assert.NotEmpty(form.HotkeyErrorText);
            Assert.Null(saved);

            ((ToggleSwitch)Find(form, "DoubleShiftConvert")).Checked = false;
            Assert.NotNull(saved);
            Assert.False(saved!.DoubleShiftConvert);
            Assert.Equal(new AppSettings().HotkeyConvertSelection, saved.HotkeyConvertSelection);

            box.Record(Hotkey.Parse("Ctrl+Shift+Q"));
            Assert.Empty(form.HotkeyErrorText);
            Assert.Equal("Ctrl+Shift+Q", saved.HotkeyConvertSelection);
        });
    }

    // ---- U-10: вимкнені елементи ----

    [Fact]
    public void CollectIgnoresDisabledControls()
    {
        Sta(() =>
        {
            var settings = new AppSettings { RussianEnabled = true, FixBeforeEnter = false, FixSingleWordBeforeEnter = true };
            using var form = new SettingsForm(settings, russianInstalled: false, page: SettingsForm.PageLanguages);
            Assert.False(Find(form, "RussianEnabled").Enabled);
            Assert.True(form.Collect().RussianEnabled);

            form.Navigate(SettingsForm.PageGeneral);
            Assert.False(Find(form, "FixSingleWordBeforeEnter").Enabled);
            var collected = form.Collect();
            Assert.True(collected.FixSingleWordBeforeEnter);
            Assert.True(collected.RussianEnabled);
        });
    }

    // ---- S-11: зміни від хоста ----

    [Fact]
    public void HostChangesReachOpenSettingsWindow()
    {
        Sta(() =>
        {
            AppSettings? saved = null;
            using var form = new SettingsForm(new AppSettings(), russianInstalled: true, page: SettingsForm.PageExclusions);
            form.Saved += s => saved = s;
            var excluded = (ListCard)Find(form, "ExcludedWords");
            excluded.InputText = "набираю";

            var host = new AppSettings { AutoSwitch = false };
            host.ExcludedWords.Add("скасоване");
            host.LearnedWords.Add("вивчене");
            form.ApplyHostSettings(host);

            Assert.Null(saved);
            Assert.Contains("скасоване", excluded.Items);
            Assert.Contains("вивчене", ((ListCard)Find(form, "LearnedWords")).Items);
            Assert.Equal("набираю", excluded.InputText);

            // Наступна зміна у вікні не затирає зробленого хостом.
            excluded.AddItem("нове");
            Assert.NotNull(saved);
            Assert.Contains("скасоване", saved!.ExcludedWords);
            Assert.Contains("нове", saved.ExcludedWords);
            Assert.Contains("вивчене", saved.LearnedWords);
            Assert.False(saved.AutoSwitch);
        });
    }

    // ---- U-04: перебудова вікна ----

    [Fact]
    public void RebuildDisposesOldControlsAndKeepsSnippetDraft()
    {
        Sta(() =>
        {
            using var form = new SettingsForm(new AppSettings(), russianInstalled: true, page: SettingsForm.PageSnippets);
            var oldNav = Find(form, "Nav_general");
            var text = Find(form, "SnippetText").Controls.OfType<TextBox>().Single();
            text.Text = "незбережений текст";
            Assert.True(form.HasUnsavedSnippet);

            form.RebuildPreservingState();
            Assert.True(oldNav.IsDisposed);
            Assert.True(text.IsDisposed);
            var newText = Find(form, "SnippetText").Controls.OfType<TextBox>().Single();
            Assert.Equal("незбережений текст", newText.Text);

            // Перехід на іншу сторінку й назад теж не губить набраного.
            form.Navigate(SettingsForm.PageGeneral);
            Assert.True(form.HasUnsavedSnippet);
            form.Navigate(SettingsForm.PageSnippets);
            Assert.Equal("незбережений текст", Find(form, "SnippetText").Controls.OfType<TextBox>().Single().Text);
        });
    }

    // ---- U-06, U-09: клавіатура й екранний диктор ----

    [Fact]
    public void StaticElementsAreNotTabStops()
    {
        Sta(() =>
        {
            Assert.False(new Paragraph("текст").TabStop);
            Assert.False(new SectionHeader("заголовок").TabStop);
            Assert.True(new FluentButton("кнопка").TabStop);
            Assert.True(new ToggleSwitch().TabStop);
            Assert.True(new Segmented("a", "b").TabStop);
        });
    }

    [Fact]
    public void ToggleAndSegmentedExposeStateToScreenReaders()
    {
        Sta(() =>
        {
            using var toggle = new ToggleSwitch();
            Assert.Equal(AccessibleRole.CheckButton, toggle.AccessibilityObject.Role);
            Assert.False(toggle.AccessibilityObject.State.HasFlag(AccessibleStates.Checked));
            toggle.AccessibilityObject.DoDefaultAction();
            Assert.True(toggle.Checked);
            Assert.True(toggle.AccessibilityObject.State.HasFlag(AccessibleStates.Checked));
            Assert.False(string.IsNullOrEmpty(toggle.AccessibilityObject.Value));

            using var segmented = new Segmented("один", "два", "три");
            Assert.Equal(3, segmented.AccessibilityObject.GetChildCount());
            Assert.Equal("один", segmented.AccessibilityObject.Value);
            segmented.AccessibilityObject.GetChild(2)!.DoDefaultAction();
            Assert.Equal(2, segmented.SelectedIndex);
            Assert.True(segmented.AccessibilityObject.GetChild(2)!.State.HasFlag(AccessibleStates.Checked));
            Assert.False(segmented.AccessibilityObject.GetChild(0)!.State.HasFlag(AccessibleStates.Checked));
            Assert.Equal(AccessibleRole.RadioButton, segmented.AccessibilityObject.GetChild(0)!.Role);
        });
    }

    // ---- U-11: курсор з урахуванням DPI ----

    [Fact]
    public void CaretOfDpiUnawareWindowIsScaledToMonitor()
    {
        var origin = new Point(1000, 500);
        var caret = new Rectangle(100, 20, 1, 16);
        Assert.Equal(new Rectangle(1100, 520, 1, 16), NativeUi.CaretToScreen(caret, origin, 144, 144));
        Assert.Equal(new Rectangle(1150, 530, 2, 24), NativeUi.CaretToScreen(caret, origin, 96, 144));
        Assert.Equal(new Rectangle(1100, 520, 1, 16), NativeUi.CaretToScreen(caret, origin, 0, 0));
    }

    // ---- Префікс сніпета ----

    [Theory]
    [InlineData(";", true)]
    [InlineData("!", true)]
    [InlineData("q", true)]
    [InlineData(";;", true)]
    [InlineData("ж", true)]
    [InlineData("=", false)]
    [InlineData("+", false)]
    [InlineData(";=", false)]
    public void SnippetPrefixMustReachWordBuffer(string prefix, bool ok)
    {
        Assert.Equal(ok, Snippets.IsPrefixTypable(prefix, FakeLayouts.All));
        Assert.Equal(ok, SnippetsPage.PrefixError(prefix, FakeLayouts.All) is null);
    }

    [Fact]
    public void SnippetPrefixWithSpacesOrEmptyIsRejected()
    {
        Assert.NotNull(SnippetsPage.PrefixError("  ", FakeLayouts.All));
        Assert.NotNull(SnippetsPage.PrefixError("; ;", FakeLayouts.All));
        Assert.Null(SnippetsPage.PrefixError(";", Array.Empty<ILayoutTable>()));
    }
}
