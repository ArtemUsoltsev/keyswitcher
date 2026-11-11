using System.Text;
using KeySwitcher.Core;
using KeySwitcher.Settings;

namespace KeySwitcher.Tests;

/// <summary>Сніпети (Б4): набір клавішами через SwitchEngine з виконанням замін, як у AccuracyStepsTests.</summary>
public class SnippetTests : IDisposable
{
    private const string Address = "м. Київ, вул. Хрещатик, 1";
    private const string Signature = "З повагою,\nКейсі";

    private sealed class Ctx : IEngineContext
    {
        public long NowMs { get; set; } = 1000;
        public nint ForegroundWindow { get; set; } = 7;
        public Lang? CurrentLanguage { get; set; } = Lang.En;
        public bool IsAutoSuppressed { get; set; }
    }

    /// <summary>Друкує натискання, виконує заміни над текстом і перемикає розкладку, як хост.</summary>
    private sealed class Typist
    {
        public readonly Ctx Ctx = new();
        public readonly EngineOptions Options = new();
        public readonly SwitchEngine Engine;
        public readonly StringBuilder Text = new();
        public readonly List<ReplaceCommand> Replaces = new();
        private readonly Converter _conv = new(FakeLayouts.All);

        public Typist(Lang start, Snippets? snippets = null)
        {
            Ctx.CurrentLanguage = start;
            Engine = new SwitchEngine(_conv, new Detector(_conv, Options, TestData.Models), Options, Ctx)
            {
                Snippets = snippets ?? Default()
            };
        }

        public void Apply(IReadOnlyList<EngineCommand> commands)
        {
            foreach (var c in commands)
                if (c is ReplaceCommand rc)
                {
                    Replaces.Add(rc);
                    Text.Length = Math.Max(0, Text.Length - rc.Backspaces);
                    Text.Append(rc.Text);
                    if (rc.ReplayVk == VirtualKeys.Return) Text.Append('\n'); // хост натискає Enter після вставки
                    Ctx.CurrentLanguage = rc.SwitchTo;
                }
        }

        private void Press(KeyStroke k, char? literal)
        {
            if (k.Shift) Engine.OnKeyDown(VirtualKeys.LShift);
            var down = Engine.OnKeyDown(k.Vk);
            if (!down.Swallow)
            {
                if (literal is char ch) Text.Append(ch);
                else if (k.Vk == VirtualKeys.Back) Text.Length = Math.Max(0, Text.Length - 1);
                else Text.Append(_conv.Render(new[] { k }, Ctx.CurrentLanguage!.Value));
            }
            Apply(down.Commands);
            Apply(Engine.OnKeyUp(k.Vk).Commands);
            if (k.Shift) Engine.OnKeyUp(VirtualKeys.LShift);
            Ctx.NowMs += 150;
        }

        /// <summary>Натиснути клавіші, які в англійській розкладці дали б enKeys.</summary>
        public Typist Type(string enKeys) => TypeAs(Lang.En, enKeys);

        /// <summary>Набрати текст клавішами, що дали б його в розкладці lang (незалежно від поточної).</summary>
        public Typist TypeAs(Lang lang, string text)
        {
            foreach (char ch in text)
            {
                if (ch == ' ') Press(new KeyStroke(VirtualKeys.Space, false, false), ' ');
                else Press(FakeLayouts.KeysFrom(FakeLayouts.For(lang), ch.ToString())[0], null);
            }
            return this;
        }

        public Typist Enter() { Press(new KeyStroke(VirtualKeys.Return, false, false), '\n'); return this; }
        public Typist Tab() { Press(new KeyStroke(VirtualKeys.Tab, false, false), '\t'); return this; }
        public Typist Backspace() { Press(new KeyStroke(VirtualKeys.Back, false, false), null); return this; }
        public Typist Pause() { Press(new KeyStroke(VirtualKeys.Pause, false, false), null); return this; }

        public override string ToString() => Text.ToString();
    }

    private static Snippets Default() => new(true, ";", new[]
    {
        new Snippet("адр", Address),
        new Snippet("sig", Signature),
        new Snippet("привіт", "Добрий день!")
    });

    // --- Розгортання ---

    [Fact]
    public void AbbreviationTypedInItsLayoutExpands()
    {
        var t = new Typist(Lang.Uk).TypeAs(Lang.Uk, ";адр ");
        Assert.Equal(Address + " ", t.ToString());
        var r = t.Replaces.Single();
        Assert.Equal(ReplaceKind.Snippet, r.Kind);
        Assert.Equal(0, r.Words); // не рахується як виправлення
        Assert.Equal(Lang.Uk, r.SwitchTo);
    }

    [Fact]
    public void AbbreviationTypedInOtherLayoutExpands()
    {
        // «;адр», набране в англійській: «;flh».
        var t = new Typist(Lang.En).Type(";flh ");
        Assert.Equal(Address + " ", t.ToString());
        Assert.Equal(Lang.En, t.Ctx.CurrentLanguage); // розкладку сніпет не перемикає
    }

    [Fact]
    public void LatinAbbreviationTypedInCyrillicLayoutExpands()
    {
        // «;sig», набране в українській: префікс «;» — Shift+4, далі «ішп».
        var t = new Typist(Lang.Uk).TypeAs(Lang.Uk, ";ішп ");
        Assert.Equal(Signature + " ", t.ToString());
    }

    [Fact]
    public void AbbreviationIsCaseInsensitive()
    {
        var t = new Typist(Lang.Uk).TypeAs(Lang.Uk, ";Адр ");
        Assert.Equal(Address + " ", t.ToString());
    }

    [Fact]
    public void MultilineSnippetBeforeEnterReplaysEnter()
    {
        var t = new Typist(Lang.En).Type("ok ;sig").Enter();
        Assert.Equal("ok " + Signature + "\n", t.ToString());
        var r = t.Replaces.Single();
        Assert.Equal(VirtualKeys.Return, r.ReplayVk);
        Assert.Equal(4, r.Backspaces);
        Assert.True(Snippets.NeedsClipboard(r.Text));
    }

    [Fact]
    public void SnippetExpandsBeforeTab()
    {
        var t = new Typist(Lang.En).Type(";flh").Tab();
        Assert.Equal(VirtualKeys.Tab, t.Replaces.Single().ReplayVk);
        Assert.Equal(Address, t.Replaces.Single().Text);
    }

    [Fact]
    public void SingleSnippetBeforeEnterExpandsEvenWithoutFixSingleWord()
    {
        // Захист єдиного слова перед Enter стосується виправлення розкладки, а не сніпетів із префіксом.
        var t = new Typist(Lang.En).Type(";flh").Enter();
        Assert.Equal(Address + "\n", t.ToString());
    }

    [Fact]
    public void SnippetWinsOverLayoutCorrection()
    {
        // «;ghbdsn» без сніпета став би «;привіт»; зі сніпетом «привіт» — його текст.
        var t = new Typist(Lang.En).Type(";ghbdsn ");
        Assert.Equal("Добрий день! ", t.ToString());
        Assert.Equal(ReplaceKind.Snippet, t.Replaces.Single().Kind);
    }

    [Fact]
    public void WordWithoutPrefixIsNotExpanded()
    {
        var t = new Typist(Lang.En).Type("sig ");
        Assert.Equal("sig ", t.ToString());
        Assert.DoesNotContain(t.Replaces, r => r.Kind == ReplaceKind.Snippet);
    }

    [Fact]
    public void PrefixMustBeTypedAsPrefixInItsLayout()
    {
        // Ті самі клавіші, що «;flh», в українській дають «жадр» — звичайне слово, не сніпет.
        var t = new Typist(Lang.Uk).Type(";flh ");
        Assert.DoesNotContain(t.Replaces, r => r.Kind == ReplaceKind.Snippet);
    }

    [Fact]
    public void UnknownAbbreviationIsNotExpanded()
    {
        var t = new Typist(Lang.Uk).TypeAs(Lang.Uk, ";тел ");
        Assert.DoesNotContain(t.Replaces, r => r.Kind == ReplaceKind.Snippet);
    }

    [Fact]
    public void AbbreviationInsideWordIsNotExpanded()
    {
        var t = new Typist(Lang.Uk).TypeAs(Lang.Uk, "х;адр ");
        Assert.DoesNotContain(t.Replaces, r => r.Kind == ReplaceKind.Snippet);
    }

    // --- Скасування ---

    [Fact]
    public void BackspaceRightAfterRestoresAbbreviation()
    {
        var t = new Typist(Lang.En).Type(";flh ").Backspace();
        Assert.Equal(";flh ", t.ToString());
        Assert.Equal(ReplaceKind.Undo, t.Replaces[^1].Kind);
        Assert.Equal(0, t.Replaces[^1].Words);
    }

    [Fact]
    public void MultilineSnippetIsNotUndoneByBackspace()
    {
        // H-12: вставлене через буфер не скасовується — автовідступи змінюють кількість кроків курсора.
        var t = new Typist(Lang.Uk).TypeAs(Lang.Uk, "так ;ішп ");
        var expanded = t.ToString();
        t.Backspace();
        Assert.Equal(expanded[..^1], t.ToString());
    }

    [Fact]
    public void PauseRightAfterRestoresAbbreviation()
    {
        var t = new Typist(Lang.En).Type(";flh ").Pause();
        Assert.Equal(";flh ", t.ToString());
    }

    [Fact]
    public void UndoneAbbreviationIsNotExpandedAgainByNextSpace()
    {
        var t = new Typist(Lang.En).Type(";flh ").Backspace().Type("ok ");
        Assert.Equal(";flh ok ", t.ToString());
    }

    [Fact]
    public void BackspaceAfterFurtherTypingDeletesNormally()
    {
        var t = new Typist(Lang.En).Type(";flh ").Type("a").Backspace();
        Assert.Equal(Address + " ", t.ToString());
    }

    [Fact]
    public void BackspaceLateDoesNotUndo()
    {
        var t = new Typist(Lang.En).Type(";flh ");
        t.Ctx.NowMs += SwitchEngine.BackspaceUndoWindowMs + 1000;
        t.Backspace();
        Assert.Equal(Address, t.ToString());
    }

    // --- Де не діє ---

    [Fact]
    public void PasswordFieldIsNeverExpanded()
    {
        var t = new Typist(Lang.En);
        t.Ctx.IsAutoSuppressed = true; // поле пароля або виключена програма
        t.Type(";flh ").Type(";flh").Enter();
        Assert.Equal(";flh ;flh\n", t.ToString());
        Assert.Empty(t.Replaces);
    }

    [Fact]
    public void PausedProgramDoesNotExpand()
    {
        var t = new Typist(Lang.En);
        t.Options.Paused = true;
        t.Type(";flh ");
        Assert.Equal(";flh ", t.ToString());
    }

    [Fact]
    public void DisabledSnippetsDoNotExpand()
    {
        var t = new Typist(Lang.En, new Snippets(false, ";", new[] { new Snippet("адр", Address) }));
        t.Type(";flh ");
        Assert.DoesNotContain(t.Replaces, r => r.Kind == ReplaceKind.Snippet);
    }

    [Fact]
    public void SnippetsWorkInManualMode()
    {
        var t = new Typist(Lang.En);
        t.Options.AutoSwitch = false;
        t.Type(";flh ");
        Assert.Equal(Address + " ", t.ToString());
    }

    [Fact]
    public void CustomPrefixWorks()
    {
        var t = new Typist(Lang.En, new Snippets(true, "//", new[] { new Snippet("адр", Address) }));
        t.Type("//flh ");
        Assert.Equal(Address + " ", t.ToString());
    }

    // --- Набір і зберігання ---

    [Fact]
    public void SnippetSetNormalizesInput()
    {
        var s = new Snippets(true, "  ", new[]
        {
            new Snippet(" а д р ", "рядок 1\r\nрядок 2"),
            new Snippet("АДР", "повтор"),
            new Snippet("", "без скорочення"),
            new Snippet("порожній", "")
        });
        Assert.Equal(";", s.Prefix);
        var only = Assert.Single(s.Items);
        Assert.Equal("адр", only.Abbreviation);
        Assert.Equal("рядок 1\nрядок 2", only.Text);
        Assert.Equal("рядок 1\r\nрядок 2", Snippets.ToWindowsText(only.Text));
        Assert.False(Snippets.NeedsClipboard("коротко"));
        Assert.True(Snippets.NeedsClipboard(new string('а', Snippets.MaxTypedLength + 1)));
    }

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "KeySwitcherTests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Fact]
    public void StoreDefaultsToEnabledAndEmpty()
    {
        var s = new SnippetStore(_dir).Load();
        Assert.True(s.Enabled);
        Assert.Equal(";", s.Prefix);
        Assert.Empty(s.Items);
        Assert.False(s.ToSnippets().IsActive);
    }

    [Fact]
    public void StoreRoundTripKeepsMultilineText()
    {
        var store = new SnippetStore(_dir);
        var s = new SnippetSettings { Prefix = "!" };
        s.Items.Add(new SnippetEntry { Abbreviation = "sig", Text = "З повагою,\r\nКейсі" });
        store.Save(s);
        Assert.True(File.Exists(Path.Combine(_dir, "snippets.json")));
        Assert.False(File.Exists(Path.Combine(_dir, "snippets.json.tmp")));
        var loaded = store.Load();
        Assert.Equal("!", loaded.Prefix);
        Assert.Equal("З повагою,\nКейсі", loaded.Items.Single().Text);
    }

    [Fact]
    public void BrokenStoreFileGivesEmptySet()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "snippets.json"), "{ не json");
        var store = new SnippetStore(_dir);
        Assert.Empty(store.Load().Items);
        Assert.True(File.Exists(store.BrokenPath));
    }
}
