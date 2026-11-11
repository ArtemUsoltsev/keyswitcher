namespace KeySwitcher.Core;

/// <summary>Сніпети (Б4): розгортання скорочення на кінці слова і його скасування.</summary>
public sealed partial class SwitchEngine
{
    /// <summary>Щойно розгорнутий сніпет (для скасування Backspace чи Pause). Лише в пам'яті.</summary>
    private sealed record ExpandedSnippet(KeyStroke[] Keys, Lang Source, int Length, long At);

    private ExpandedSnippet? _lastSnippet;

    /// <summary>Сніпети користувача; хост замінює набір цілком (під замком).</summary>
    public Snippets Snippets { get; set; } = Snippets.Empty;

    /// <summary>
    /// Текстова клавіша (без Ctrl/Alt/Win): Backspace одразу після розгортання повертає скорочення;
    /// пробіл, Enter чи Tab після скорочення розгортають сніпет. Інакше null — звичайна обробка.
    /// Сніпет має пріоритет над виправленням розкладки.
    /// </summary>
    private EngineResult? OnSnippetKey(int vk, bool extended)
    {
        var last = _lastSnippet;
        _lastSnippet = null;
        if (vk == VirtualKeys.Back)
        {
            if (last is not null && _buffer.IsEmpty && Options.BackspaceUndo
                && _context.NowMs - last.At <= BackspaceUndoWindowMs)
                return Swallow(vk, UndoSnippet(last));
            return null;
        }
        if (vk is not (VirtualKeys.Space or VirtualKeys.Return or VirtualKeys.Tab)) return null;
        if (_buffer.IsEmpty || _buffer.Overflow || _buffer.Lang is not Lang source || !Snippets.IsActive
            || _context.IsAutoSuppressed) return null;

        var keys = _buffer.Snapshot();
        if (Snippets.Match(keys, source, _converter) is not { } snippet) return null;

        ResetWord();
        _pendingLearn = null;
        if (vk != VirtualKeys.Space)
        {
            // Enter чи Tab поглинуто: хост натисне їх після вставки. Скасувати вже не можна.
            return new EngineResult(true, new EngineCommand[]
            {
                new ReplaceCommand(keys.Length, snippet.Text, source, source, ReplaceKind.Snippet, vk, extended, Words: 0)
            });
        }
        var text = snippet.Text + " ";
        // H-12: Backspace рахується текстовими елементами (емодзі, складені знаки — один крок курсора).
        // Вставлене через буфер (довге, багаторядкове) не скасовується: автовідступи редактора
        // змінюють кількість кроків, і Backspace стер би текст перед сніпетом.
        _lastSnippet = Snippets.NeedsClipboard(snippet.Text)
            ? null
            : new ExpandedSnippet(keys, source, new System.Globalization.StringInfo(text).LengthInTextElements, _context.NowMs);
        return Swallow(VirtualKeys.Space,
            new ReplaceCommand(keys.Length, text, source, source, ReplaceKind.Snippet, Words: 0));
    }

    /// <summary>Повернути набране скорочення замість щойно вставленого тексту.</summary>
    private EngineCommand[] UndoSnippet(ExpandedSnippet last)
    {
        _lastSnippet = null;
        var typed = _converter.Render(last.Keys, last.Source);
        LastWord = new LastWordInfo(last.Keys, 1, last.Source, false, last.Source, Locked: true, At: _context.NowMs);
        return new EngineCommand[]
        {
            new ReplaceCommand(last.Length, typed + " ", last.Source, last.Source, ReplaceKind.Undo, Words: 0)
        };
    }

    /// <summary>Pause одразу після розгортання сніпета: повернути скорочення.</summary>
    private IReadOnlyList<EngineCommand>? TakeSnippetUndo()
    {
        if (_lastSnippet is not { } last || !_buffer.IsEmpty) return null;
        return UndoSnippet(last);
    }
}
