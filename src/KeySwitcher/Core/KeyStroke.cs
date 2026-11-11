namespace KeySwitcher.Core;

/// <summary>Одне натискання клавіші в слові.</summary>
public readonly record struct KeyStroke(int Vk, bool Shift, bool Caps);
