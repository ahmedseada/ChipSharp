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
// Ported to C# from avr8js (github.com/wokwi/avr8js) src/peripherals/watchdog.ts at commit
// bee6f0a94e0e27786f6bc21aee3c775849fb50fd (tag v0.21.1). Changed: written as C#; AVRWatchdog is AvrWatchdog and
// WatchdogConfig the record AvrWatchdogConfig; watchdogConfig is a static member of AvrWatchdog; checkWatchdog, an arrow
// function in avr8js, is the method CheckWatchdog with the delegate kept in a field; the cycle counts are longs, the
// timeout's cycles worked out in floating point and floored, as avr8js's Math.floor does.

namespace ChipSharp.Simulators.Avr;

/// <summary>The watchdog's vector and registers (avr8js's WatchdogConfig).</summary>
/// <param name="WatchdogInterrupt">The watchdog interrupt's vector.</param>
/// <param name="MCUSR">The MCUSR register (WDRF is set there on a watchdog reset).</param>
/// <param name="WDTCSR">The WDTCSR register.</param>
public sealed record AvrWatchdogConfig(int WatchdogInterrupt, int MCUSR, int WDTCSR);

/// <summary>The watchdog timer (avr8js's AVRWatchdog): its interrupt and reset modes, the WDCE sequence and WDR.</summary>
public sealed class AvrWatchdog
{
    /// <summary>The ATmega328P's watchdog (avr8js's watchdogConfig).</summary>
    public static readonly AvrWatchdogConfig WatchdogConfig = new(WatchdogInterrupt: 0x0c, MCUSR: 0x54, WDTCSR: 0x60);

    // Register bits:
    private const int MCUSR_WDRF = 0x8; //  Watchdog System Reset Flag

    private const int WDTCSR_WDIF = 0x80;
    private const int WDTCSR_WDIE = 0x40;
    private const int WDTCSR_WDP3 = 0x20;
    private const int WDTCSR_WDCE = 0x10; // Watchdog Change Enable
    private const int WDTCSR_WDE = 0x8;
    private const int WDTCSR_WDP2 = 0x4;
    private const int WDTCSR_WDP1 = 0x2;
    private const int WDTCSR_WDP0 = 0x1;
    private const int WDTCSR_WDP210 = WDTCSR_WDP2 | WDTCSR_WDP1 | WDTCSR_WDP0;

    private const int WDTCSR_PROTECT_MASK = WDTCSR_WDE | WDTCSR_WDP3 | WDTCSR_WDP210;

    private readonly AvrCpu _cpu;
    private readonly AvrWatchdogConfig _config;
    private readonly AvrClock _clock;
    private readonly Action _checkWatchdog;

    // Used to keep track on the last write to WDCE. Once written, the WDE/WDP* bits can be changed.
    private long _changeEnabledCycles;
    private long _watchdogTimeout;
    private bool _enabledValue;
    private bool _scheduled;

    // Interrupts
    private readonly AvrInterruptConfig Watchdog;

    /// <summary>The watchdog of <paramref name="cpu"/>, timed from <paramref name="clock"/>; WDR resets it.</summary>
    public AvrWatchdog(AvrCpu cpu, AvrWatchdogConfig config, AvrClock clock)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(clock);
        _cpu = cpu;
        _config = config;
        _clock = clock;
        _checkWatchdog = CheckWatchdog;
        Watchdog = new AvrInterruptConfig(Address: config.WatchdogInterrupt, FlagRegister: config.WDTCSR,
            FlagMask: WDTCSR_WDIF, EnableRegister: config.WDTCSR, EnableMask: WDTCSR_WDIE);

        var wdtcsr = config.WDTCSR;
        _cpu.OnWatchdogReset = () =>
        {
            ResetWatchdog();
        };
        cpu.WriteHooks[wdtcsr] = (value, oldValue, _, _) =>
        {
            if ((value & WDTCSR_WDCE) != 0 && (value & WDTCSR_WDE) != 0)
            {
                _changeEnabledCycles = _cpu.Cycles + 4;
                value = (byte)(value & ~WDTCSR_PROTECT_MASK);
            }
            else
            {
                if (_cpu.Cycles >= _changeEnabledCycles)
                {
                    value = (byte)((value & ~WDTCSR_PROTECT_MASK) | (oldValue & WDTCSR_PROTECT_MASK));
                }

                _enabledValue = (value & WDTCSR_WDE) != 0 || (value & WDTCSR_WDIE) != 0;
                _cpu.Data[wdtcsr] = value;
            }

            if (Enabled)
            {
                ResetWatchdog();
            }

            if (Enabled && !_scheduled)
            {
                _cpu.AddClockEvent(_checkWatchdog, _watchdogTimeout - _cpu.Cycles);
            }

            _cpu.ClearInterruptByFlag(Watchdog, value);
            return true;
        };
    }

    /// <summary>The watchdog's own clock, in hertz.</summary>
    public int ClockFrequency { get; } = 128000;

    /// <summary>Whether the watchdog runs (WDE or WDIE set).</summary>
    public bool Enabled => _enabledValue;

    /// <summary>The base clock frequency is 128KHz. Thus, a prescaler of 2048 gives 16ms timeout.</summary>
    public int Prescaler
    {
        get
        {
            var wdtcsr = _cpu.Data[_config.WDTCSR];
            var value = ((wdtcsr & WDTCSR_WDP3) >> 2) | (wdtcsr & WDTCSR_WDP210);
            return 2048 << value;
        }
    }

    /// <summary>Starts the watchdog's count again (WDR).</summary>
    public void ResetWatchdog()
    {
        var cycles = (long)Math.Floor(_clock.Frequency / ClockFrequency * Prescaler);
        _watchdogTimeout = _cpu.Cycles + cycles;
    }

    /// <summary>The watchdog's clock event: when its time is up, the interrupt, or the reset of the CPU.</summary>
    public void CheckWatchdog()
    {
        if (Enabled && _cpu.Cycles >= _watchdogTimeout)
        {
            // Watchdog timed out!
            var wdtcsr = _cpu.Data[_config.WDTCSR];
            if ((wdtcsr & WDTCSR_WDIE) != 0)
            {
                _cpu.SetInterruptFlag(Watchdog);
            }

            if ((wdtcsr & WDTCSR_WDE) != 0)
            {
                if ((wdtcsr & WDTCSR_WDIE) != 0)
                {
                    _cpu.Data[_config.WDTCSR] &= unchecked((byte)~WDTCSR_WDIE);
                }
                else
                {
                    _cpu.Reset();
                    _scheduled = false;
                    _cpu.Data[_config.MCUSR] |= MCUSR_WDRF;
                    return;
                }
            }

            ResetWatchdog();
        }

        if (Enabled)
        {
            _scheduled = true;
            _cpu.AddClockEvent(_checkWatchdog, _watchdogTimeout - _cpu.Cycles);
        }
        else
        {
            _scheduled = false;
        }
    }
}
