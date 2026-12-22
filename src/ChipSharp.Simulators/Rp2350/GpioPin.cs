// Ported to C# from c1570/rp2350js src/gpio-pin.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954 (the commit
// tools/rp2350-sim/setup.mjs pins), changed: C# names and types (ctrl, padValue and the interrupt masks uints, the same
// 32 bits as the numbers the IO and PADS blocks write; functionSelect an int); the listeners a List, called by index as
// JavaScript's for-of walks an array (a listener added during the calls is called too); applyOverride's console.error
// (for an override type two bits cannot hold) is left out; Wired added: two-chips.mjs sets gpio.wired on the JavaScript
// object. No save-state code (transferState). Nothing else.
//
// The MIT License (MIT)
//
// Copyright (c) 2021-2025 Uri Shaked
// Copyright (c) 2023-2026 github.com/c1570
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in
// all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
// THE SOFTWARE.

using System.Globalization;

namespace ChipSharp.Simulators.Rp2350;

/// <summary>What a pin does, as its listeners are told: driven low or high, or an input with its pad's pull.</summary>
public enum GPIOPinState
{
    Low,
    High,
    Input,
    InputPullUp,
    InputPullDown,
}

/// <summary>A pin's listener: its new state and the one before.</summary>
public delegate void GPIOPinListener(GPIOPinState state, GPIOPinState oldState);

/// <summary>
/// rp2350js's GPIOPin: a pin of IO_BANK0 or IO_QSPI with its CTRL register (function select and overrides), its pad,
/// its interrupt state, and the level the outside drives it to (<see cref="SetInputValue"/>). What drives it as an
/// output is the chip's to say (<see cref="IRPChip.GpioRawOutputValue"/>).
/// </summary>
public sealed class GPIOPin
{
    public const int FUNCTION_PWM = 4;
    public const int FUNCTION_SIO = 5;
    public const int FUNCTION_PIO0 = 6;
    public const int FUNCTION_PIO1 = 7;
    public const int FUNCTION_PIO2 = 8;

    private const uint IRQ_EDGE_HIGH = 1 << 3;
    private const uint IRQ_EDGE_LOW = 1 << 2;
    private const uint IRQ_LEVEL_HIGH = 1 << 1;
    private const uint IRQ_LEVEL_LOW = 1 << 0;

    private readonly List<GPIOPinListener> _listeners = [];
    private bool _rawInputValue;

    // kept from rp2350js: the last value starts as Input, not the pin's first value (InputPullDown, from the pad's
    // reset value), so the first checkForUpdates of a pin calls its listeners with (InputPullDown, Input): an event the
    // silicon does not have
    private GPIOPinState _lastValue = GPIOPinState.Input;

    public GPIOPin(IRPChip rpchip, int index, string? name = null)
    {
        Rpchip = rpchip;
        Index = index;
        Name = name ?? index.ToString(CultureInfo.InvariantCulture);
    }

    public IRPChip Rpchip { get; }

    public int Index { get; }

    public string Name { get; }

    public uint Ctrl { get; set; } = 0x1f;

    public uint PadValue { get; set; } = 0b0110110;

    public uint IrqEnableMask { get; set; }

    public uint IrqForceMask { get; set; }

    public uint IrqStatus { get; set; }

    /// <summary>
    /// Whether another chip drives the pin: rp2040-sim's two-chips.mjs sets gpio.wired on the JavaScript object, and
    /// its listeners leave such a pin alone. Not rp2350js's: the harness sets it.
    /// </summary>
    public bool Wired { get; set; }

    public bool RawInterrupt => ((IrqStatus & IrqEnableMask) | IrqForceMask) != 0;

    public bool IsSlewFast => (PadValue & 1) != 0;

    public bool SchmittEnabled => (PadValue & 2) != 0;

    public bool PulldownEnabled => (PadValue & 4) != 0;

    public bool PullupEnabled => (PadValue & 8) != 0;

    public uint DriveStrength => (PadValue >> 4) & 0x3;

    public bool InputEnable => (PadValue & 0x40) != 0;

    public bool OutputDisable => (PadValue & 0x80) != 0;

    public int FunctionSelect => (int)(Ctrl & 0x1f);

    public uint OutputOverride => (Ctrl >> 8) & 0x3;

    public uint OutputEnableOverride => (Ctrl >> 12) & 0x3;

    public uint InputOverride => (Ctrl >> 16) & 0x3;

    public uint IrqOverride => (Ctrl >> 28) & 0x3;

    public bool InputValue => ApplyOverride(_rawInputValue && InputEnable, InputOverride);

    public bool IrqValue => ApplyOverride(RawInterrupt, IrqOverride);

    public bool OutputEnable => ApplyOverride(Rpchip.GpioRawOutputEnable(Index), OutputEnableOverride);

    public bool OutputValue => ApplyOverride(Rpchip.GpioRawOutputValue(Index), OutputOverride);

    /// <summary>The STATUS register value for the pin, as outlined in section 2.19.6 of the datasheet.</summary>
    public uint Status
    {
        get
        {
            var irqToProc = IrqValue ? 1u << 26 : 0;
            var irqFromPad = RawInterrupt ? 1u << 24 : 0;
            var inToPeri = InputValue ? 1u << 19 : 0;
            var inFromPad = _rawInputValue ? 1u << 17 : 0;
            var oeToPad = OutputEnable ? 1u << 13 : 0;
            var oeFromPeri = Rpchip.GpioRawOutputEnable(Index) ? 1u << 12 : 0;
            var outToPad = OutputValue ? 1u << 9 : 0;
            var outFromPeri = Rpchip.GpioRawOutputValue(Index) ? 1u << 8 : 0;
            return irqToProc | irqFromPad | inToPeri | inFromPad | oeToPad | oeFromPeri | outToPad | outFromPeri;
        }
    }

    public GPIOPinState Value
    {
        get
        {
            if (OutputEnable)
            {
                return OutputValue ? GPIOPinState.High : GPIOPinState.Low;
            }

            // TODO: check what happens when we enable both pullup/pulldown
            // kept from rp2350js: with both pulls on, the pin reads InputPullDown; the silicon's pad is then a bus
            // keeper (rp2040js has InputBusKeeper for it: RP2040 datasheet 2.19.4.1, the same pad)
            if (PulldownEnabled)
            {
                return GPIOPinState.InputPullDown;
            }

            if (PullupEnabled)
            {
                return GPIOPinState.InputPullUp;
            }

            return GPIOPinState.Input;
        }
    }

    /// <summary>The level the outside drives the pin to.</summary>
    public void SetInputValue(bool value)
    {
        _rawInputValue = value;
        var prevIrqValue = IrqValue;
        if (value && InputEnable)
        {
            IrqStatus |= IRQ_EDGE_HIGH | IRQ_LEVEL_HIGH;
            IrqStatus &= ~IRQ_LEVEL_LOW;
        }
        else
        {
            IrqStatus |= IRQ_EDGE_LOW | IRQ_LEVEL_LOW;
            IrqStatus &= ~IRQ_LEVEL_HIGH;
        }

        if (IrqValue != prevIrqValue)
        {
            Rpchip.UpdateIOInterrupt();
        }

        Rpchip.GpioInputValueHasBeenSet(Index);
    }

    /// <summary>Calls the listeners with the pin's value, when it is not the one they were last told.</summary>
    public void CheckForUpdates()
    {
        var lastValue = _lastValue;
        var value = Value;
        if (value != lastValue)
        {
            _lastValue = value;
            for (var i = 0; i < _listeners.Count; i++)
            {
                _listeners[i](value, lastValue);
            }
        }
    }

    public void RefreshInput()
    {
        SetInputValue(_rawInputValue);
    }

    public void UpdateIRQValue(uint value)
    {
        if ((value & IRQ_EDGE_LOW) != 0 && (IrqStatus & IRQ_EDGE_LOW) != 0)
        {
            IrqStatus &= ~IRQ_EDGE_LOW;
            Rpchip.UpdateIOInterrupt();
        }

        if ((value & IRQ_EDGE_HIGH) != 0 && (IrqStatus & IRQ_EDGE_HIGH) != 0)
        {
            IrqStatus &= ~IRQ_EDGE_HIGH;
            Rpchip.UpdateIOInterrupt();
        }
    }

    /// <summary>Adds a listener (a listener added twice is called twice). Returns nothing, as rp2350js's.</summary>
    public void AddListener(GPIOPinListener callback)
    {
        _listeners.Add(callback);
    }

    private static bool ApplyOverride(bool value, uint overrideType)
    {
        switch (overrideType)
        {
            case 0:
                return value;
            case 1:
                return !value;
            case 2:
                return false;
            case 3:
                return true;
        }

        // rp2350js: console.error('applyOverride received invalid override type', overrideType); not reached, as the
        // override types are two bits
        return value;
    }
}
