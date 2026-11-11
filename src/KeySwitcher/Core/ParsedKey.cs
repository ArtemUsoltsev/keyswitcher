namespace KeySwitcher.Core;

/// <summary>Результат Converter.Parse: або натискання, або «прохідний» символ.</summary>
public readonly record struct ParsedKey(KeyStroke? Key, char Literal)
{
    public static ParsedKey FromKey(KeyStroke key) => new(key, '\0');
    public static ParsedKey FromLiteral(char ch) => new(null, ch);
    public bool IsLiteral => Key is null;
}
