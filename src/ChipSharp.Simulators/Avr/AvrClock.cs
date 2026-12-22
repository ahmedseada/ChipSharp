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
// Ported to C# from avr8js (github.com/wokwi/avr8js) src/peripherals/clock.ts at commit
// bee6f0a94e0e27786f6bc21aee3c775849fb50fd (tag v0.21.1). Changed: written as C#; AVRClock is AvrClock and
// AVRClockConfig the record AvrClockConfig; clockConfig is a static member of AvrClock; the cycle counts are longs,
// while the base frequency (a fraction kept, as run.mjs's --clock keeps it), the frequency, the cycles' offset
// (cyclesDelta) and the times are doubles, as JavaScript's numbers are.

namespace ChipSharp.Simulators.Avr;

/// <summary>Where the clock prescaler register is (avr8js's AVRClockConfig).</summary>
/// <param name="CLKPR">The CLKPR register.</param>
public sealed record AvrClockConfig(int CLKPR);

/// <summary>The system clock prescaler (avr8js's AVRClock): CLKPR, with its timed change sequence.</summary>
public sealed class AvrClock
{
    /// <summary>The ATmega328P's CLKPR (avr8js's clockConfig).</summary>
    public static readonly AvrClockConfig ClockConfig = new(CLKPR: 0x61);

    private const int CLKPCE = 128;

    private static readonly int[] Prescalers =
    [
        1, 2, 4, 8, 16, 32, 64, 128, 256,

        // The following values are "reserved" according to the datasheet, so we measured
        // with a scope to figure them out (on ATmega328p)
        2, 4, 8, 16, 32, 64, 128,
    ];

    private readonly AvrCpu _cpu;
    private readonly double _baseFreqHz;
    private readonly AvrClockConfig _config;
    private long _clockEnabledCycles;
    private int _prescalerValue = 1;

    /// <summary>The clock of <paramref name="cpu"/>, at <paramref name="baseFreqHz"/> before the prescaler.</summary>
    public AvrClock(AvrCpu cpu, double baseFreqHz, AvrClockConfig? config = null)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        _cpu = cpu;
        _baseFreqHz = baseFreqHz;
        _config = config ?? ClockConfig;
        _cpu.WriteHooks[_config.CLKPR] = (clkpr, _, _, _) =>
        {
            if ((_clockEnabledCycles == 0 || _clockEnabledCycles < cpu.Cycles) && clkpr == CLKPCE)
            {
                _clockEnabledCycles = _cpu.Cycles + 4;
            }
            else if (_clockEnabledCycles != 0 && _clockEnabledCycles >= cpu.Cycles)
            {
                _clockEnabledCycles = 0;
                var index = clkpr & 0xf;
                var oldPrescaler = _prescalerValue;
                _prescalerValue = Prescalers[index];
                _cpu.Data[_config.CLKPR] = (byte)index;
                if (oldPrescaler != _prescalerValue)
                {
                    CyclesDelta = (cpu.Cycles + CyclesDelta) * ((double)oldPrescaler / _prescalerValue) - cpu.Cycles;
                }
            }

            return true;
        };
    }

    /// <summary>What to add to the CPU's cycles to count them at the current clock (it changes with the prescaler).</summary>
    public double CyclesDelta { get; set; }

    /// <summary>The clock's frequency after the prescaler, in hertz.</summary>
    public double Frequency => _baseFreqHz / _prescalerValue;

    /// <summary>The prescaler's divider.</summary>
    public int Prescaler => _prescalerValue;

    /// <summary>The time run, in nanoseconds.</summary>
    public double TimeNanos => (_cpu.Cycles + CyclesDelta) / Frequency * 1e9;

    /// <summary>The time run, in microseconds.</summary>
    public double TimeMicros => (_cpu.Cycles + CyclesDelta) / Frequency * 1e6;

    /// <summary>The time run, in milliseconds.</summary>
    public double TimeMillis => (_cpu.Cycles + CyclesDelta) / Frequency * 1e3;
}
