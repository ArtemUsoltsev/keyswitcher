namespace KeySwitcher.Core;

/// <summary>Стан модифікаторів, який ведемо самі за подіями хука (розділ 4.2).</summary>
public sealed class ModifierState
{
    private bool _lShift, _rShift, _lCtrl, _rCtrl, _lAlt, _rAlt, _lWin, _rWin, _capsDown;

    public bool Shift => _lShift || _rShift;
    public bool Ctrl => _lCtrl || _rCtrl;
    public bool Alt => _lAlt || _rAlt;
    public bool Win => _lWin || _rWin;
    public bool Caps { get; private set; }

    public bool AnyModifier => Shift || Ctrl || Alt || Win;

    public void SetCaps(bool on) => Caps = on;

    public void OnKeyDown(int vk) => Update(vk, true);

    public void OnKeyUp(int vk) => Update(vk, false);

    /// <summary>Чи вже натиснута клавіша-модифікатор (для розпізнавання автоповтору).</summary>
    public bool IsDown(int vk) => vk switch
    {
        VirtualKeys.Shift or VirtualKeys.LShift => _lShift,
        VirtualKeys.RShift => _rShift,
        VirtualKeys.Control or VirtualKeys.LControl => _lCtrl,
        VirtualKeys.RControl => _rCtrl,
        VirtualKeys.Menu or VirtualKeys.LMenu => _lAlt,
        VirtualKeys.RMenu => _rAlt,
        VirtualKeys.LWin => _lWin,
        VirtualKeys.RWin => _rWin,
        VirtualKeys.Capital => _capsDown,
        _ => false
    };

    /// <summary>Відпускає модифікатори, для яких <paramref name="isDown"/> повертає false.</summary>
    public void Resync(Func<int, bool> isDown)
    {
        if (_lShift && !isDown(VirtualKeys.LShift)) _lShift = false;
        if (_rShift && !isDown(VirtualKeys.RShift)) _rShift = false;
        if (_lCtrl && !isDown(VirtualKeys.LControl)) _lCtrl = false;
        if (_rCtrl && !isDown(VirtualKeys.RControl)) _rCtrl = false;
        if (_lAlt && !isDown(VirtualKeys.LMenu)) _lAlt = false;
        if (_rAlt && !isDown(VirtualKeys.RMenu)) _rAlt = false;
        if (_lWin && !isDown(VirtualKeys.LWin)) _lWin = false;
        if (_rWin && !isDown(VirtualKeys.RWin)) _rWin = false;
        if (_capsDown && !isDown(VirtualKeys.Capital)) _capsDown = false;
    }

    public void Reset()
    {
        _lShift = _rShift = _lCtrl = _rCtrl = _lAlt = _rAlt = _lWin = _rWin = _capsDown = false;
    }

    private void Update(int vk, bool down)
    {
        switch (vk)
        {
            case VirtualKeys.Shift:
            case VirtualKeys.LShift: _lShift = down; break;
            case VirtualKeys.RShift: _rShift = down; break;
            case VirtualKeys.Control:
            case VirtualKeys.LControl: _lCtrl = down; break;
            case VirtualKeys.RControl: _rCtrl = down; break;
            case VirtualKeys.Menu:
            case VirtualKeys.LMenu: _lAlt = down; break;
            case VirtualKeys.RMenu: _rAlt = down; break;
            case VirtualKeys.LWin: _lWin = down; break;
            case VirtualKeys.RWin: _rWin = down; break;
            case VirtualKeys.Capital:
                if (down && !_capsDown) Caps = !Caps; // автоповтор не перемикає
                _capsDown = down;
                break;
        }
    }
}
