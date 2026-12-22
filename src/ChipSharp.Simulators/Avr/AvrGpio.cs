// The MIT License (MIT)
//
// Copyright (c) 2019-2025 Uri Shaked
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
//
// Ported to C# from avr8js (github.com/wokwi/avr8js) src/peripherals/gpio.ts at commit
// bee6f0a94e0e27786f6bc21aee3c775849fb50fd (tag v0.21.1). Changed: written as C#; the names carry an Avr prefix
// (AVRIOPort is AvrIoPort, PinState is AvrPinState, GPIOListener is AvrGpioListener); the configs are records and
// avr8js's exported configs (INT0, PCINT0, portBConfig, ...) are static members of AvrIoPort; PinOverrideMode and
// ExternalClockListener live in AvrGpioContract.cs (AvrPinOverrideMode, Action<bool>); the port's state is kept in ints,
// as JavaScript keeps it in numbers; the external clock listeners are an array of 8; an index past the end of a port's
// external interrupts reads as none, as JavaScript reads undefined. One block is ChipSharp's own, marked so in
// UpdatePinRegister: a guard against avr8js's endless recursion there.

namespace ChipSharp.Simulators.Avr;

/// <summary>An external interrupt (INTn): where its bits are (avr8js's AVRExternalInterrupt).</summary>
/// <param name="EICR">EICRA or EICRB, whichever holds this interrupt's ISCn0/ISCn1 bits.</param>
/// <param name="EIMSK">The mask register.</param>
/// <param name="EIFR">The flag register.</param>
/// <param name="IscOffset">The offset of the ISCn0/ISCn1 bits in the EICR register.</param>
/// <param name="Index">The bit in EIMSK and EIFR (0 to 7).</param>
/// <param name="Interrupt">The interrupt's vector.</param>
public sealed record AvrExternalInterrupt(int EICR, int EIMSK, int EIFR, int IscOffset, int Index, int Interrupt);

/// <summary>A port's pin change interrupt (avr8js's AVRPinChangeInterrupt).</summary>
/// <param name="PCIE">The bit in PCICR and PCIFR.</param>
/// <param name="PCICR">The control register.</param>
/// <param name="PCIFR">The flag register.</param>
/// <param name="PCMSK">The mask register.</param>
/// <param name="PinChangeInterrupt">The interrupt's vector.</param>
/// <param name="Mask">The pins of the port that take part.</param>
/// <param name="Offset">The bit of PCMSK that pin 0 has.</param>
public sealed record AvrPinChangeInterrupt(int PCIE, int PCICR, int PCIFR, int PCMSK, int PinChangeInterrupt, int Mask,
    int Offset);

/// <summary>A port's registers and interrupts (avr8js's AVRPortConfig).</summary>
/// <param name="PIN">The PIN register.</param>
/// <param name="DDR">The DDR register.</param>
/// <param name="PORT">The PORT register.</param>
/// <param name="PinChange">The port's pin change interrupt, or null.</param>
/// <param name="ExternalInterrupts">The port's external interrupts, by pin; null where a pin has none.</param>
public sealed record AvrPortConfig(int PIN, int DDR, int PORT, AvrPinChangeInterrupt? PinChange,
    IReadOnlyList<AvrExternalInterrupt?> ExternalInterrupts);

/// <summary>A listener of a port's output: its new value and its old one (avr8js's GPIOListener).</summary>
public delegate void AvrGpioListener(byte value, byte oldValue);

/// <summary>The state of a pin (avr8js's PinState).</summary>
public enum AvrPinState
{
    Low,
    High,
    Input,
    InputPullUp,
}

/// <summary>
/// A GPIO port (avr8js's AVRIOPort): its DDR, PORT and PIN registers, the inputs set from outside, the pins a timer
/// takes over, its pin change interrupt and its external interrupts.
/// </summary>
public sealed class AvrIoPort : IAvrGpioPort
{
    /// <summary>INT0 on the ATmega328P (avr8js's INT0).</summary>
    public static readonly AvrExternalInterrupt INT0 = new(EICR: 0x69, EIMSK: 0x3d, EIFR: 0x3c, IscOffset: 0, Index: 0,
        Interrupt: 2);

    /// <summary>INT1 on the ATmega328P (avr8js's INT1).</summary>
    public static readonly AvrExternalInterrupt INT1 = new(EICR: 0x69, EIMSK: 0x3d, EIFR: 0x3c, IscOffset: 2, Index: 1,
        Interrupt: 4);

    /// <summary>Pin change interrupt 0 on the ATmega328P (avr8js's PCINT0).</summary>
    public static readonly AvrPinChangeInterrupt PCINT0 = new(PCIE: 0, PCICR: 0x68, PCIFR: 0x3b, PCMSK: 0x6b,
        PinChangeInterrupt: 6, Mask: 0xff, Offset: 0);

    /// <summary>Pin change interrupt 1 on the ATmega328P (avr8js's PCINT1).</summary>
    public static readonly AvrPinChangeInterrupt PCINT1 = new(PCIE: 1, PCICR: 0x68, PCIFR: 0x3b, PCMSK: 0x6c,
        PinChangeInterrupt: 8, Mask: 0xff, Offset: 0);

    /// <summary>Pin change interrupt 2 on the ATmega328P (avr8js's PCINT2).</summary>
    public static readonly AvrPinChangeInterrupt PCINT2 = new(PCIE: 2, PCICR: 0x68, PCIFR: 0x3b, PCMSK: 0x6d,
        PinChangeInterrupt: 10, Mask: 0xff, Offset: 0);

    /// <summary>Port A (avr8js's portAConfig).</summary>
    public static readonly AvrPortConfig PortAConfig = new(PIN: 0x20, DDR: 0x21, PORT: 0x22, PinChange: null,
        ExternalInterrupts: []);

    /// <summary>Port B (avr8js's portBConfig).</summary>
    public static readonly AvrPortConfig PortBConfig = new(PIN: 0x23, DDR: 0x24, PORT: 0x25, PinChange: PCINT0,
        ExternalInterrupts: []);

    /// <summary>Port C (avr8js's portCConfig).</summary>
    public static readonly AvrPortConfig PortCConfig = new(PIN: 0x26, DDR: 0x27, PORT: 0x28, PinChange: PCINT1,
        ExternalInterrupts: []);

    /// <summary>Port D (avr8js's portDConfig).</summary>
    public static readonly AvrPortConfig PortDConfig = new(PIN: 0x29, DDR: 0x2a, PORT: 0x2b, PinChange: PCINT2,
        ExternalInterrupts: [null, null, INT0, INT1]);

    /// <summary>Port E (avr8js's portEConfig).</summary>
    public static readonly AvrPortConfig PortEConfig = new(PIN: 0x2c, DDR: 0x2d, PORT: 0x2e, PinChange: null,
        ExternalInterrupts: []);

    /// <summary>Port F (avr8js's portFConfig).</summary>
    public static readonly AvrPortConfig PortFConfig = new(PIN: 0x2f, DDR: 0x30, PORT: 0x31, PinChange: null,
        ExternalInterrupts: []);

    /// <summary>Port G (avr8js's portGConfig).</summary>
    public static readonly AvrPortConfig PortGConfig = new(PIN: 0x32, DDR: 0x33, PORT: 0x34, PinChange: null,
        ExternalInterrupts: []);

    /// <summary>Port H (avr8js's portHConfig).</summary>
    public static readonly AvrPortConfig PortHConfig = new(PIN: 0x100, DDR: 0x101, PORT: 0x102, PinChange: null,
        ExternalInterrupts: []);

    /// <summary>Port J (avr8js's portJConfig).</summary>
    public static readonly AvrPortConfig PortJConfig = new(PIN: 0x103, DDR: 0x104, PORT: 0x105, PinChange: null,
        ExternalInterrupts: []);

    /// <summary>Port K (avr8js's portKConfig).</summary>
    public static readonly AvrPortConfig PortKConfig = new(PIN: 0x106, DDR: 0x107, PORT: 0x108, PinChange: null,
        ExternalInterrupts: []);

    /// <summary>Port L (avr8js's portLConfig).</summary>
    public static readonly AvrPortConfig PortLConfig = new(PIN: 0x109, DDR: 0x10a, PORT: 0x10b, PinChange: null,
        ExternalInterrupts: []);

    private readonly AvrCpu _cpu;
    private readonly AvrInterruptConfig?[] _externalInts;
    private List<AvrGpioListener> _listeners = [];
    private int _pinValue;
    private int _overrideMask = 0xff;
    private int _overrideValue;
    private int _lastValue;
    private int _lastDdr;
    private int _lastPin;

    /// <summary>A port on <paramref name="cpu"/>, with <paramref name="portConfig"/>'s registers and interrupts.</summary>
    public AvrIoPort(AvrCpu cpu, AvrPortConfig portConfig)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(portConfig);
        _cpu = cpu;
        PortConfig = portConfig;
        cpu.GpioPorts.Add(this);
        cpu.GpioByPort[portConfig.PORT] = this;

        cpu.WriteHooks[portConfig.DDR] = (value, _, _, _) =>
        {
            var portValue = cpu.Data[portConfig.PORT];
            cpu.Data[portConfig.DDR] = value;
            WriteGpio(portValue, value);
            UpdatePinRegister(value);
            return true;
        };
        cpu.WriteHooks[portConfig.PORT] = (value, _, _, _) =>
        {
            var ddrMask = cpu.Data[portConfig.DDR];
            cpu.Data[portConfig.PORT] = value;
            WriteGpio(value, ddrMask);
            UpdatePinRegister(ddrMask);
            return true;
        };
        cpu.WriteHooks[portConfig.PIN] = (value, _, _, mask) =>
        {
            // Writing to 1 PIN toggles PORT bits
            var oldPortValue = cpu.Data[portConfig.PORT];
            var ddrMask = cpu.Data[portConfig.DDR];
            var portValue = (byte)(oldPortValue ^ (value & mask));
            cpu.Data[portConfig.PORT] = portValue;
            WriteGpio(portValue, ddrMask);
            UpdatePinRegister(ddrMask);
            return true;
        };

        // External interrupts
        var externalInterrupts = portConfig.ExternalInterrupts;
        _externalInts = new AvrInterruptConfig?[externalInterrupts.Count];
        for (var i = 0; i < externalInterrupts.Count; i++)
        {
            var externalConfig = externalInterrupts[i];
            _externalInts[i] = externalConfig is null
                ? null
                : new AvrInterruptConfig(
                    Address: externalConfig.Interrupt,
                    EnableRegister: externalConfig.EIMSK,
                    EnableMask: 1 << externalConfig.Index,
                    FlagRegister: externalConfig.EIFR,
                    FlagMask: 1 << externalConfig.Index);
        }

        // Each EICR register once, in the order of first appearance (a JavaScript Set)
        var eicrSeen = new List<int>();
        foreach (var item in externalInterrupts)
        {
            var eicrx = item?.EICR ?? 0;
            if (!eicrSeen.Contains(eicrx))
            {
                eicrSeen.Add(eicrx);
                AttachInterruptHook(eicrx);
            }
        }

        AttachInterruptHook(externalInterrupts.FirstOrDefault(item => item is not null && item.EIMSK != 0)?.EIMSK ?? 0,
            RegisterType.Mask);
        AttachInterruptHook(externalInterrupts.FirstOrDefault(item => item is not null && item.EIFR != 0)?.EIFR ?? 0,
            RegisterType.Flag);

        // Pin change interrupts
        var pinChange = portConfig.PinChange;
        PCINT = pinChange is null
            ? null
            : new AvrInterruptConfig(
                Address: pinChange.PinChangeInterrupt,
                EnableRegister: pinChange.PCICR,
                EnableMask: 1 << pinChange.PCIE,
                FlagRegister: pinChange.PCIFR,
                FlagMask: 1 << pinChange.PCIE);
        if (pinChange is not null)
        {
            var pcifr = pinChange.PCIFR;
            var pcmsk = pinChange.PCMSK;
            cpu.WriteHooks[pcifr] = (value, _, _, _) =>
            {
                foreach (var gpio in _cpu.GpioPorts)
                {
                    if (gpio.PCINT is { } pcint)
                    {
                        cpu.ClearInterruptByFlag(pcint, value);
                    }
                }

                return true;
            };
            cpu.WriteHooks[pcmsk] = (value, _, _, _) =>
            {
                cpu.Data[pcmsk] = value;
                foreach (var gpio in _cpu.GpioPorts)
                {
                    if (gpio.PCINT is { } pcint)
                    {
                        cpu.UpdateInterruptEnable(pcint, value);
                    }
                }

                return true;
            };
        }
    }

    private enum RegisterType
    {
        Flag,
        Mask,
        Other,
    }

    private enum InterruptMode
    {
        LowLevel,
        Change,
        FallingEdge,
        RisingEdge,
    }

    /// <summary>The port's registers and interrupts.</summary>
    public AvrPortConfig PortConfig { get; }

    /// <inheritdoc/>
    public Action<bool>?[] ExternalClockListeners { get; } = new Action<bool>?[8];

    /// <inheritdoc/>
    public IReadOnlyList<AvrInterruptConfig?> ExternalInts => _externalInts;

    /// <inheritdoc/>
    public AvrInterruptConfig? PCINT { get; }

    /// <summary>The pins (a bit each) that only pull low when they output a 1 (avr8js's openCollector).</summary>
    public byte OpenCollector { get; set; }

    /// <summary>Calls <paramref name="listener"/> whenever the port's output or direction changes.</summary>
    public void AddListener(AvrGpioListener listener) => _listeners.Add(listener);

    /// <summary>Stops calling <paramref name="listener"/> (a new list, as avr8js filters its array).</summary>
    public void RemoveListener(AvrGpioListener listener) => _listeners = _listeners.Where(l => l != listener).ToList();

    /// <summary>
    /// The state of pin <paramref name="index"/> (0 to 7): Low or High when it is an output, Input when it is an input,
    /// InputPullUp when it is an input with its pull-up on.
    /// </summary>
    public AvrPinState PinState(int index)
    {
        var ddr = _cpu.Data[PortConfig.DDR];
        var port = _cpu.Data[PortConfig.PORT];
        var bitMask = 1 << index;
        var openState = (port & bitMask) != 0 ? AvrPinState.InputPullUp : AvrPinState.Input;
        var highValue = (OpenCollector & bitMask) != 0 ? openState : AvrPinState.High;
        if ((ddr & bitMask) != 0)
        {
            return (_lastValue & bitMask) != 0 ? highValue : AvrPinState.Low;
        }
        else
        {
            return openState;
        }
    }

    /// <summary>Sets the input value of pin <paramref name="index"/>: what a read of the PIN register gives.</summary>
    public void SetPin(int index, bool value)
    {
        var bitMask = 1 << index;
        _pinValue &= ~bitMask;
        if (value)
        {
            _pinValue |= bitMask;
        }

        UpdatePinRegister(_cpu.Data[PortConfig.DDR]);
    }

    /// <summary>Used by the timers' output compare units to take pins over; not for other callers.</summary>
    public void TimerOverridePin(int pin, AvrPinOverrideMode mode)
    {
        var cpu = _cpu;
        var portConfig = PortConfig;
        var pinMask = 1 << pin;
        if (mode == AvrPinOverrideMode.None)
        {
            _overrideMask |= pinMask;
            _overrideValue &= ~pinMask;
        }
        else
        {
            _overrideMask &= ~pinMask;
            switch (mode)
            {
                case AvrPinOverrideMode.Enable:
                    _overrideValue &= ~pinMask;
                    _overrideValue |= cpu.Data[portConfig.PORT] & pinMask;
                    break;
                case AvrPinOverrideMode.Set:
                    _overrideValue |= pinMask;
                    break;
                case AvrPinOverrideMode.Clear:
                    _overrideValue &= ~pinMask;
                    break;
                case AvrPinOverrideMode.Toggle:
                    _overrideValue ^= pinMask;
                    break;
            }
        }

        var ddrMask = cpu.Data[portConfig.DDR];
        WriteGpio(cpu.Data[portConfig.PORT], ddrMask);
        UpdatePinRegister(ddrMask);
    }

    private void UpdatePinRegister(int ddr)
    {
        var newPin = (_pinValue & ~ddr) | (_lastValue & ddr);
        _cpu.Data[PortConfig.PIN] = (byte)newPin;
        if (_lastPin != newPin)
        {
            // ---- ChipSharp's own, not avr8js's: a guard against endless recursion ----
            // A timer clocked from a pin (T0, T1) whose count updates its compare output on the same port (fast PWM with
            // TOP 0: at every count) runs this again from inside the loop below, before _lastPin is set: the clock pin is
            // seen changing again, the timer counts again, updates its output again, without end (avr8js, and
            // tools/avr-sim, die with a RangeError, the call stack exceeded). Past a depth no real program reaches, the
            // run stops with a ProgramFault instead of .NET's stack overflow.
            if (++_updateDepth > MaxUpdateDepth)
            {
                _updateDepth = 0;
                throw new ProgramFault("the pins' update ran into itself without end: a timer clocked from a pin (T0, T1) " +
                    "updates its compare output on that port at each count, which runs the update again before it has " +
                    "ended, and counts again (avr8js, and tools/avr-sim, stop there with a RangeError)");
            }

            try
            {
                // ---- end of ChipSharp's own (the loop below is avr8js's) ----
                for (var index = 0; index < 8; index++)
                {
                    // _lastPin is read again each time: a listener may change it on the way, as in avr8js
                    if ((newPin & (1 << index)) != (_lastPin & (1 << index)))
                    {
                        var value = (newPin & (1 << index)) != 0;
                        ToggleInterrupt(index, value);
                        ExternalClockListeners[index]?.Invoke(value);
                    }
                }
            }
            finally
            {
                // ChipSharp's own: the guard's depth, back out
                _updateDepth = Math.Max(0, _updateDepth - 1);
            }

            _lastPin = newPin;
        }
    }

    // ChipSharp's own (the guard above): how deep UpdatePinRegister runs inside itself, on this thread, and the most
    // it may.
    [ThreadStatic]
    private static int _updateDepth;
    private const int MaxUpdateDepth = 200;

    private void ToggleInterrupt(int pin, bool risingEdge)
    {
        var cpu = _cpu;
        var externalInterrupts = PortConfig.ExternalInterrupts;
        var pinChange = PortConfig.PinChange;
        var externalConfig = pin < externalInterrupts.Count ? externalInterrupts[pin] : null;
        var external = pin < _externalInts.Length ? _externalInts[pin] : null;
        if (external is not null && externalConfig is not null)
        {
            var eimsk = externalConfig.EIMSK;
            var index = externalConfig.Index;
            if ((cpu.Data[eimsk] & (1 << index)) != 0)
            {
                var configuration = (InterruptMode)((cpu.Data[externalConfig.EICR] >> externalConfig.IscOffset) & 0x3);
                var generateInterrupt = false;
                external.Constant = false;
                switch (configuration)
                {
                    case InterruptMode.LowLevel:
                        generateInterrupt = !risingEdge;
                        external.Constant = true;
                        break;
                    case InterruptMode.Change:
                        generateInterrupt = true;
                        break;
                    case InterruptMode.FallingEdge:
                        generateInterrupt = !risingEdge;
                        break;
                    case InterruptMode.RisingEdge:
                        generateInterrupt = risingEdge;
                        break;
                }

                if (generateInterrupt)
                {
                    cpu.SetInterruptFlag(external);
                }
                else if (external.Constant)
                {
                    cpu.ClearInterrupt(external, true);
                }
            }
        }

        if (pinChange is not null && PCINT is not null && (pinChange.Mask & (1 << pin)) != 0)
        {
            if ((cpu.Data[pinChange.PCMSK] & (1 << (pin + pinChange.Offset))) != 0)
            {
                cpu.SetInterruptFlag(PCINT);
            }
        }
    }

    private void AttachInterruptHook(int register, RegisterType registerType = RegisterType.Other)
    {
        if (register == 0)
        {
            return;
        }

        var cpu = _cpu;
        cpu.WriteHooks[register] = (value, _, _, _) =>
        {
            if (registerType != RegisterType.Flag)
            {
                cpu.Data[register] = value;
            }

            foreach (var gpio in cpu.GpioPorts)
            {
                foreach (var external in gpio.ExternalInts)
                {
                    if (external is not null && registerType == RegisterType.Mask)
                    {
                        cpu.UpdateInterruptEnable(external, value);
                    }

                    if (external is not null && !external.Constant && registerType == RegisterType.Flag)
                    {
                        cpu.ClearInterruptByFlag(external, value);
                    }
                }

                gpio.CheckExternalInterrupts();
            }

            return true;
        };
    }

    /// <inheritdoc/>
    public void CheckExternalInterrupts()
    {
        var cpu = _cpu;
        var externalInterrupts = PortConfig.ExternalInterrupts;
        for (var pin = 0; pin < 8; pin++)
        {
            var external = pin < externalInterrupts.Count ? externalInterrupts[pin] : null;
            if (external is null)
            {
                continue;
            }

            var pinValue = (_lastPin & (1 << pin)) != 0;
            if ((cpu.Data[external.EIMSK] & (1 << external.Index)) == 0 || pinValue)
            {
                continue;
            }

            var configuration = (InterruptMode)((cpu.Data[external.EICR] >> external.IscOffset) & 0x3);
            if (configuration == InterruptMode.LowLevel)
            {
                cpu.QueueInterrupt(new AvrInterruptConfig(
                    Address: external.Interrupt,
                    EnableRegister: external.EIMSK,
                    EnableMask: 1 << external.Index,
                    FlagRegister: external.EIFR,
                    FlagMask: 1 << external.Index,
                    Constant: true));
            }
        }
    }

    private void WriteGpio(int value, int ddr)
    {
        var newValue = (((value & _overrideMask) | _overrideValue) & ddr) | (value & ~ddr);
        var prevValue = _lastValue;
        if (newValue != prevValue || ddr != _lastDdr)
        {
            _lastValue = newValue;
            _lastDdr = ddr;

            // The list as it is now: one removed on the way is still called (avr8js filters into a new array), one
            // added on the way is called too (avr8js pushes onto the array it walks)
            var listeners = _listeners;
            for (var i = 0; i < listeners.Count; i++)
            {
                listeners[i]((byte)newValue, (byte)prevValue);
            }
        }
    }
}
