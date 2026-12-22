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
// Ported to C# from avr8js (github.com/wokwi/avr8js) src/cpu/cpu.ts and src/cpu/interrupt.ts at commit
// bee6f0a94e0e27786f6bc21aee3c775849fb50fd (tag v0.21.1). Changed: written as C#; the memory hooks are arrays of
// delegates the size of the data space, not sparse arrays of functions; the program memory's bytes are read through
// ProgByte, not a second view of its buffer; the GPIO ports are kept as IAvrGpioPort, so that the CPU does not depend on
// the GPIO peripheral; the cycle counter is a long; an interrupt's pushes outside the data space are dropped, as avr8js's
// typed array drops them; a clock event is found by its callback's reference, as avr8js compares functions. The clock events, the interrupts and the order of everything in
// Tick are avr8js's, so that a program runs cycle for cycle as it does in tools/avr-sim. One block is ChipSharp's own,
// not avr8js's, and marked so: IVSEL's vector base (VectorBase, added to the vector in Interrupt), which AvrBoot.cs sets
// while MCUCR's IVSEL moves the vectors to the boot section; it stays 0 unless chipsim's --boot is given.

namespace ChipSharp.Simulators.Avr;

/// <summary>A write hook: true when it has handled the write (the data byte is then not written).</summary>
public delegate bool AvrWriteHook(byte value, byte oldValue, int address, byte mask);

/// <summary>A read hook: the byte a read of <paramref name="address"/> gives.</summary>
public delegate byte AvrReadHook(int address);

/// <summary>An interrupt: its vector's word address, its enable bit and its flag bit (avr8js's AVRInterruptConfig).</summary>
public sealed record AvrInterruptConfig(int Address, int EnableRegister, int EnableMask, int FlagRegister, int FlagMask,
    bool Constant = false, bool InverseFlag = false)
{
    /// <summary>
    /// Whether the interrupt stays pending after it is taken. A GPIO port changes it with an external interrupt's sense
    /// mode, in place, as avr8js mutates its config object (gpio.ts, toggleInterrupt): the pending table holds this same
    /// object, so Tick reads the value it has when the interrupt fires.
    /// </summary>
    public bool Constant { get; set; } = Constant;
}

/// <summary>
/// An AVR CPU's state, as avr8js's CPU holds it: the data space (the 32 registers, the I/O registers and the SRAM),
/// the program memory in words, the program counter, the cycle counter, the memory hooks the peripherals hang on the
/// I/O registers, the pending interrupts (by vector) and the clock events (a list in time order, each a callback at a
/// cycle). <see cref="AvrInstruction.Execute"/> runs one instruction; <see cref="Tick"/> then runs the next clock event
/// that is due and takes the first pending interrupt when the global interrupt flag is on.
/// </summary>
public sealed class AvrCpu
{
    private const int RegisterSpace = 0x100;
    private const int MaxInterrupts = 128; // enough for the ATmega2560
    private const int SpAddress = 93;
    private const int SregAddress = 95;

    private readonly AvrInterruptConfig?[] _pendingInterrupts = new AvrInterruptConfig?[MaxInterrupts];
    private readonly Stack<ClockEvent> _clockEventPool = new(); // helps avoid garbage collection
    private ClockEvent? _nextClockEvent;

    /// <summary>A CPU with <paramref name="progMem"/> (the program memory, in words) and <paramref name="sramBytes"/> of SRAM.</summary>
    public AvrCpu(ushort[] progMem, int sramBytes = 8192)
    {
        ArgumentNullException.ThrowIfNull(progMem);
        ProgMem = progMem;
        Data = new byte[sramBytes + RegisterSpace];
        ReadHooks = new AvrReadHook?[Data.Length];
        WriteHooks = new AvrWriteHook?[Data.Length];
        Pc22Bits = progMem.Length * 2 > 0x20000;
        Reset();
    }

    /// <summary>The data space: R0-R31, the I/O registers from 0x20, the SRAM after them.</summary>
    public byte[] Data { get; }

    /// <summary>The program memory, a word each.</summary>
    public ushort[] ProgMem { get; }

    /// <summary>The read hooks, by data address (used from 32 up).</summary>
    public AvrReadHook?[] ReadHooks { get; }

    /// <summary>The write hooks, by data address.</summary>
    public AvrWriteHook?[] WriteHooks { get; }

    /// <summary>Whether the program counter takes 22 bits (more than 128 KB of program memory), else 16.</summary>
    public bool Pc22Bits { get; }

    /// <summary>The GPIO ports the CPU knows (avr8js's gpioPorts).</summary>
    public HashSet<IAvrGpioPort> GpioPorts { get; } = [];

    /// <summary>The GPIO ports by their PORT register's address (avr8js's gpioByPort).</summary>
    public Dictionary<int, IAvrGpioPort> GpioByPort { get; } = [];

    /// <summary>Called by the WDR instruction; the watchdog peripheral attaches to it.</summary>
    public Action OnWatchdogReset { get; set; } = () => { };

    /// <summary>The program counter, in words.</summary>
    public int Pc { get; set; }

    /// <summary>The clock cycles run.</summary>
    public long Cycles { get; set; }

    /// <summary>The lowest pending interrupt's vector, or -1.</summary>
    public int NextInterrupt { get; private set; } = -1;

    /// <summary>The highest vector queued so far.</summary>
    public int MaxInterrupt { get; private set; }

    /// <summary>The stack pointer (SPH:SPL, data 0x5D-0x5E).</summary>
    public int SP
    {
        get => Data[SpAddress] | (Data[SpAddress + 1] << 8);
        set
        {
            Data[SpAddress] = (byte)value;
            Data[SpAddress + 1] = (byte)(value >> 8);
        }
    }

    /// <summary>The status register (data 0x5F).</summary>
    public byte SREG => Data[SregAddress];

    /// <summary>Whether the global interrupt flag (SREG's I) is set.</summary>
    public bool InterruptsEnabled => (SREG & 0x80) != 0;

    /// <summary>Byte <paramref name="address"/> of the program memory (little-endian words), as LPM reads it.</summary>
    public byte ProgByte(int address) => (byte)(ProgMem[address >> 1] >> ((address & 1) << 3));

    /// <summary>The program memory's size in bytes.</summary>
    public int ProgBytesLength => ProgMem.Length * 2;

    /// <summary>The stack at the end of the data space, the PC at 0, no interrupt pending, no clock event.</summary>
    public void Reset()
    {
        SP = Data.Length - 1;
        Pc = 0;
        Array.Fill(_pendingInterrupts, null);
        NextInterrupt = -1;
        _nextClockEvent = null;
    }

    /// <summary>Reads <paramref name="address"/>: its read hook's answer (from 32 up), else the data byte.</summary>
    public byte ReadData(int address) => address >= 32 && ReadHooks[address] is { } hook ? hook(address) : Data[address];

    /// <summary>Writes <paramref name="value"/> to <paramref name="address"/>, through its write hook when it has one.</summary>
    public void WriteData(int address, byte value, byte mask = 0xFF)
    {
        if (WriteHooks[address] is { } hook && hook(value, Data[address], address, mask))
        {
            return;
        }

        Data[address] = value;
    }

    /// <summary>Sets the interrupt's flag (or clears it, when inverse) and queues it when it is enabled.</summary>
    public void SetInterruptFlag(AvrInterruptConfig interrupt)
    {
        if (interrupt.InverseFlag)
        {
            Data[interrupt.FlagRegister] &= (byte)~interrupt.FlagMask;
        }
        else
        {
            Data[interrupt.FlagRegister] |= (byte)interrupt.FlagMask;
        }

        if ((Data[interrupt.EnableRegister] & interrupt.EnableMask) != 0)
        {
            QueueInterrupt(interrupt);
        }
    }

    /// <summary>Queues or drops the interrupt as its enable register's new value <paramref name="registerValue"/> says.</summary>
    public void UpdateInterruptEnable(AvrInterruptConfig interrupt, byte registerValue)
    {
        if ((registerValue & interrupt.EnableMask) != 0)
        {
            var bitSet = (Data[interrupt.FlagRegister] & interrupt.FlagMask) != 0;
            if (interrupt.InverseFlag ? !bitSet : bitSet)
            {
                QueueInterrupt(interrupt);
            }
        }
        else
        {
            ClearInterrupt(interrupt, clearFlag: false);
        }
    }

    /// <summary>Puts the interrupt among the pending ones.</summary>
    public void QueueInterrupt(AvrInterruptConfig interrupt)
    {
        var address = interrupt.Address;
        _pendingInterrupts[address] = interrupt;
        if (NextInterrupt == -1 || NextInterrupt > address)
        {
            NextInterrupt = address;
        }

        if (address > MaxInterrupt)
        {
            MaxInterrupt = address;
        }
    }

    /// <summary>Takes the interrupt off the pending ones, and clears its flag when <paramref name="clearFlag"/>.</summary>
    public void ClearInterrupt(AvrInterruptConfig interrupt, bool clearFlag = true)
    {
        if (clearFlag)
        {
            Data[interrupt.FlagRegister] &= (byte)~interrupt.FlagMask;
        }

        var address = interrupt.Address;
        if (_pendingInterrupts[address] is null)
        {
            return;
        }

        _pendingInterrupts[address] = null;
        if (NextInterrupt == address)
        {
            NextInterrupt = -1;
            for (var i = address + 1; i <= MaxInterrupt; i++)
            {
                if (_pendingInterrupts[i] is not null)
                {
                    NextInterrupt = i;
                    break;
                }
            }
        }
    }

    /// <summary>A write of <paramref name="registerValue"/> to the flag register: a 1 in the flag's bit clears it.</summary>
    public void ClearInterruptByFlag(AvrInterruptConfig interrupt, byte registerValue)
    {
        if ((registerValue & interrupt.FlagMask) != 0)
        {
            Data[interrupt.FlagRegister] &= (byte)~interrupt.FlagMask;
            ClearInterrupt(interrupt);
        }
    }

    /// <summary>Runs <paramref name="callback"/> <paramref name="cycles"/> cycles from now (at least 1); returns it.</summary>
    public Action AddClockEvent(Action callback, long cycles)
    {
        ArgumentNullException.ThrowIfNull(callback);
        var at = Cycles + Math.Max(1, cycles);
        var entry = _clockEventPool.Count > 0 ? _clockEventPool.Pop() : new ClockEvent();
        entry.Cycles = at;
        entry.Callback = callback;
        var clockEvent = _nextClockEvent;
        ClockEvent? lastItem = null;
        while (clockEvent is not null && clockEvent.Cycles < at)
        {
            lastItem = clockEvent;
            clockEvent = clockEvent.Next;
        }

        if (lastItem is not null)
        {
            lastItem.Next = entry;
        }
        else
        {
            _nextClockEvent = entry;
        }

        entry.Next = clockEvent;
        return callback;
    }

    /// <summary>Moves <paramref name="callback"/>'s event to <paramref name="cycles"/> from now, when it has one.</summary>
    public bool UpdateClockEvent(Action callback, long cycles)
    {
        if (ClearClockEvent(callback))
        {
            AddClockEvent(callback, cycles);
            return true;
        }

        return false;
    }

    /// <summary>Drops <paramref name="callback"/>'s first event; false when it had none.</summary>
    public bool ClearClockEvent(Action callback)
    {
        var clockEvent = _nextClockEvent;
        ClockEvent? lastItem = null;
        while (clockEvent is not null)
        {
            if (ReferenceEquals(clockEvent.Callback, callback))
            {
                if (lastItem is not null)
                {
                    lastItem.Next = clockEvent.Next;
                }
                else
                {
                    _nextClockEvent = clockEvent.Next;
                }

                if (_clockEventPool.Count < 10)
                {
                    _clockEventPool.Push(clockEvent);
                }

                return true;
            }

            lastItem = clockEvent;
            clockEvent = clockEvent.Next;
        }

        return false;
    }

    /// <summary>The cycle of the next clock event, or null (for a chip that sleeps until then).</summary>
    public long? NextClockEventCycles => _nextClockEvent?.Cycles;

    /// <summary>After each instruction: the next clock event, when due; then the first pending interrupt, when enabled.</summary>
    public void Tick()
    {
        var nextClockEvent = _nextClockEvent;
        if (nextClockEvent is not null && nextClockEvent.Cycles <= Cycles)
        {
            nextClockEvent.Callback();
            _nextClockEvent = nextClockEvent.Next;
            if (_clockEventPool.Count < 10)
            {
                _clockEventPool.Push(nextClockEvent);
            }
        }

        var nextInterrupt = NextInterrupt;
        if (InterruptsEnabled && nextInterrupt >= 0)
        {
            var interrupt = _pendingInterrupts[nextInterrupt]!;
            Interrupt(interrupt.Address);
            if (!interrupt.Constant)
            {
                ClearInterrupt(interrupt);
            }
        }
    }

    /// <summary>
    /// Enters the interrupt at <paramref name="address"/> (avr8js's avrInterrupt): the PC pushed (two bytes, or three on a
    /// 22-bit PC), the global interrupt flag cleared, 2 cycles, the PC at the vector.
    /// </summary>
    public void Interrupt(int address)
    {
        var sp = SP;
        Push(sp, (byte)Pc);
        Push(sp - 1, (byte)(Pc >> 8));
        if (Pc22Bits)
        {
            Push(sp - 2, (byte)(Pc >> 16));
        }

        SP = sp - (Pc22Bits ? 3 : 2);
        Data[SregAddress] &= 0x7F;
        Cycles += 2;

        // ChipSharp's own, not avr8js's: the vector in the table IVSEL chose (avr8js has the table at 0 only)
        Pc = VectorBase + address;
        // end of ChipSharp's own
    }

    // ChipSharp's own, not avr8js's: IVSEL's vector base
    /// <summary>
    /// Where the interrupt vector table starts, in words: 0, or the boot section's first word while MCUCR's IVSEL is set
    /// (the datasheets' "Moving Interrupts Between Application and Boot Space"). Set by AvrBoot.cs (chipsim's --boot).
    /// </summary>
    public int VectorBase { get; set; }
    // end of ChipSharp's own

    // a write outside the data space is dropped, as a JavaScript typed array drops it (a stack run off its end)
    private void Push(int address, byte value)
    {
        if ((uint)address < (uint)Data.Length)
        {
            Data[address] = value;
        }
    }

    private sealed class ClockEvent
    {
        public long Cycles;
        public Action Callback = () => { };
        public ClockEvent? Next;
    }
}
