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
// bee6f0a94e0e27786f6bc21aee3c775849fb50fd (tag v0.21.1): PinOverrideMode and ExternalClockListener, and as an interface
// the members of AVRIOPort that the CPU, the other ports and the timers reach through the CPU (gpioPorts, gpioByPort).
// Changed: written as C#; the interface is new, so that the CPU (AvrCpu.cs) does not depend on the GPIO peripheral.

namespace ChipSharp.Simulators.Avr;

/// <summary>How a timer's output compare unit drives a pin (avr8js's PinOverrideMode).</summary>
public enum AvrPinOverrideMode
{
    None,
    Enable,
    Set,
    Clear,
    Toggle,
}

/// <summary>A GPIO port, as the CPU, the other ports and the timers reach it (avr8js's AVRIOPort).</summary>
public interface IAvrGpioPort
{
    /// <summary>The port's pin change interrupt, or null (the ports of a PCICR bit share it).</summary>
    AvrInterruptConfig? PCINT { get; }

    /// <summary>The port's external interrupts (INTn), by pin; null where a pin has none.</summary>
    IReadOnlyList<AvrInterruptConfig?> ExternalInts { get; }

    /// <summary>The listeners a timer clocked from a pin (T0, T1) hangs on its pin, by pin.</summary>
    Action<bool>?[] ExternalClockListeners { get; }

    /// <summary>A timer's output compare unit takes <paramref name="pin"/> over, or lets it go.</summary>
    void TimerOverridePin(int pin, AvrPinOverrideMode mode);

    /// <summary>Checks the port's external interrupts against its pins (after a write of EICRA, EIMSK or EIFR).</summary>
    void CheckExternalInterrupts();
}
