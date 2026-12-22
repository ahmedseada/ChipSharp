// Ported to C# from wokwi/rp2040js src/gpio-pin.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: C# names and types; the module's FUNCTION_* constants are
// GPIOPin's; ctrl, padValue and the IRQ masks are uint (only bitwise operators read them); the listeners are a Rp2.JsSet
// (JavaScript's Set: insertion order, and its iteration's rules for a listener added or deleted during the calls), and
// addListener returns the delete as a Func<bool>; applyOverride's console.error for an override type other than 0 to 3
// is left out, as its callers give it two bits; the PWM's and the PIOs' parts (their outputs and output enables, the
// PWM's gpioOnInput, the PIO state machines' pin waits) are placeholders until pwm.ts and pio.ts are ported, each marked
// with the line to put back. A hook for rp2040-sim's harness: Wired (two-chips.mjs sets gpio.wired on the JavaScript
// object, for a pin another chip drives).
//
// The MIT License (MIT)
//
// Copyright (c) 2021 Uri Shaked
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
using ChipSharp.Simulators.Rp2;

namespace ChipSharp.Simulators.Rp2040;

/// <summary>What a pin does, as its listeners are told: driven low or high, or an input with its pad's pull.</summary>
public enum GPIOPinState
{
    Low,
    High,
    Input,
    InputPullUp,
    InputPullDown,
    InputBusKeeper,
}

/// <summary>A pin's listener: its new state and the one before.</summary>
public delegate void GPIOPinListener(GPIOPinState state, GPIOPinState oldState);

/// <summary>
/// rp2040js's GPIOPin: a pin of IO_BANK0 or IO_QSPI with its CTRL register (function select and overrides), its pad,
/// its interrupt state, and the level the outside drives it to (<see cref="SetInputValue"/>).
/// </summary>
public sealed class GPIOPin
{
    public const int FUNCTION_PWM = 4;
    public const int FUNCTION_SIO = 5;
    public const int FUNCTION_PIO0 = 6;
    public const int FUNCTION_PIO1 = 7;

    private const uint IRQ_EDGE_HIGH = 1 << 3;
    private const uint IRQ_EDGE_LOW = 1 << 2;
    private const uint IRQ_LEVEL_HIGH = 1 << 1;
    private const uint IRQ_LEVEL_LOW = 1 << 0;

    private readonly JsSet<GPIOPinListener> _listeners = new();
    private bool _rawInputValue;

    // kept from rp2040js: its field initializer reads this.value before ctrl and padValue are set (both undefined, which
    // the getters read as 0), so the last value starts as Input, not the InputPullDown the pin's first value is; the
    // first checkForUpdates of every pin calls its listeners with (InputPullDown, Input)
    private GPIOPinState _lastValue = GPIOPinState.Input;

    public GPIOPin(RP2040 rp2040, int index, string? name = null)
    {
        Rp2040 = rp2040;
        Index = index;
        Name = name ?? index.ToString(CultureInfo.InvariantCulture);
    }

    public RP2040 Rp2040 { get; }

    public int Index { get; }

    public string Name { get; }

    public uint Ctrl { get; set; } = 0x1f;

    public uint PadValue { get; set; } = 0b0110110;

    public uint IrqEnableMask { get; set; }

    public uint IrqForceMask { get; set; }

    public uint IrqStatus { get; set; }

    /// <summary>
    /// Whether another chip drives the pin: rp2040-sim's two-chips.mjs sets gpio.wired on the JavaScript object, and its
    /// listeners leave such a pin alone. Not rp2040js's: the harness sets it.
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

    public bool RawOutputEnable
    {
        get
        {
            var index = Index;
            var rp2040 = Rp2040;
            var bitmask = 1u << index;
            switch (FunctionSelect)
            {
                case FUNCTION_PWM:
                    // placeholder until pwm.ts is ported: return (rp2040.Pwm.GpioDirection & bitmask) != 0;
                    return false;

                case FUNCTION_SIO:
                    return (rp2040.Sio.GpioOutputEnable & bitmask) != 0;

                case FUNCTION_PIO0:
                    // placeholder until pio.ts is ported: return (rp2040.Pio[0].PinDirections & bitmask) != 0;
                    return false;

                case FUNCTION_PIO1:
                    // placeholder until pio.ts is ported: return (rp2040.Pio[1].PinDirections & bitmask) != 0;
                    return false;

                default:
                    return false;
            }
        }
    }

    public bool RawOutputValue
    {
        get
        {
            var index = Index;
            var rp2040 = Rp2040;
            var bitmask = 1u << index;
            switch (FunctionSelect)
            {
                case FUNCTION_PWM:
                    // placeholder until pwm.ts is ported: return (rp2040.Pwm.GpioValue & bitmask) != 0;
                    return false;

                case FUNCTION_SIO:
                    return (rp2040.Sio.GpioValue & bitmask) != 0;

                case FUNCTION_PIO0:
                    // placeholder until pio.ts is ported: return (rp2040.Pio[0].PinValues & bitmask) != 0;
                    return false;

                case FUNCTION_PIO1:
                    // placeholder until pio.ts is ported: return (rp2040.Pio[1].PinValues & bitmask) != 0;
                    return false;

                default:
                    return false;
            }
        }
    }

    public bool InputValue => ApplyOverride(_rawInputValue && InputEnable, InputOverride);

    public bool IrqValue => ApplyOverride(RawInterrupt, IrqOverride);

    public bool OutputEnable => ApplyOverride(RawOutputEnable, OutputEnableOverride);

    public bool OutputValue => ApplyOverride(RawOutputValue, OutputOverride);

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
            var oeFromPeri = RawOutputEnable ? 1u << 12 : 0;
            var outToPad = OutputValue ? 1u << 9 : 0;
            var outFromPeri = RawOutputValue ? 1u << 8 : 0;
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
            // ANSWER: It is valid, see: 2.19.4.1. Bus Keeper Mode, datasheet p240
            if (PulldownEnabled && PullupEnabled)
            {
                // Pull high when high, pull low when low:
                return GPIOPinState.InputBusKeeper;
            }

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

    /// <summary>The level the outside drives the pin to (rp2040js reads only outside levels on its inputs).</summary>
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
            Rp2040.UpdateIOInterrupt();
        }

        if (FunctionSelect == FUNCTION_PWM)
        {
            // placeholder until pwm.ts is ported: Rp2040.Pwm.GpioOnInput(Index);
        }

        // placeholder until pio.ts is ported:
        // foreach (var pio in Rp2040.Pio)
        // {
        //     foreach (var machine in pio.Machines)
        //     {
        //         if (machine.Enabled && machine.Waiting && machine.WaitType == WaitType.Pin && machine.WaitIndex == Index)
        //         {
        //             machine.CheckWait();
        //         }
        //     }
        // }
    }

    /// <summary>Calls the listeners with the pin's value, when it is not the one they were last told.</summary>
    public void CheckForUpdates()
    {
        var lastValue = _lastValue;
        var value = Value;
        if (value != lastValue)
        {
            _lastValue = value;
            foreach (var listener in _listeners)
            {
                listener(value, lastValue);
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
            Rp2040.UpdateIOInterrupt();
        }

        if ((value & IRQ_EDGE_HIGH) != 0 && (IrqStatus & IRQ_EDGE_HIGH) != 0)
        {
            IrqStatus &= ~IRQ_EDGE_HIGH;
            Rp2040.UpdateIOInterrupt();
        }
    }

    /// <summary>Adds a listener (once); returns the function that takes it off again, true if it was on.</summary>
    public Func<bool> AddListener(GPIOPinListener callback)
    {
        _listeners.Add(callback);
        return () => _listeners.Delete(callback);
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

        // rp2040js: console.error('applyOverride received invalid override type', overrideType); not reached, as the
        // override types are two bits
        return value;
    }
}
