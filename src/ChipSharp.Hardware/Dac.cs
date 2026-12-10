namespace ChipSharp.Hardware;

/// <summary>
/// The chip's analog outputs (DAC, digital-to-analog converter): a pin held at a voltage the program sets, in the DAC's
/// steps or in volts, with no work for the program once it is set. Make a pin a DAC <see cref="Output"/> first, at 0 V;
/// then set its voltage with <see cref="Write"/> (a step) or <see cref="Volts"/>; <see cref="Stop"/> lets go of it:
/// <code>
/// Dac.Output(25);          // GPIO 25 on the ESP32: 0 V
/// Dac.Volts(25, 1.2);      // the step nearest 1.2 V
/// Dac.Write(25, 255);      // the highest step: the reference, 3.3 V
/// Dac.Stop(25);            // 0 V, then an input again
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// Few chips have a DAC: the target's file says how many outputs (<c>"dac": 2</c>) and on which pins
/// (<c>"pinFunctions"</c>'s <c>"dac"</c>), and <c>chipsharp check</c> refuses Dac on a chip without one and a pin,
/// given as a constant, that is not a DAC output. The original ESP32 has two, 8 bits each: GPIO 25 (DAC1) and GPIO 26
/// (DAC2), 0 to 255, the output VDD3P3_RTC (the board's 3.3 V) times the step over 255. The STM32H743 has two, 12 bits
/// each: PA4 (DAC1_OUT1) and PA5 (DAC1_OUT2), 0 to 4095, the output VREF+ (3.3 V on the WeAct board) times the step
/// over 4096, through the chip's output buffer.
/// </para>
/// <para>
/// A new value takes the output from the old voltage straight to the new one: the DAC is not switched off or set to 0
/// on the way. A pin that is not a DAC output, a value outside the DAC's steps, and a pin used before
/// <see cref="Output"/> stop the program with a message saying so. The methods do not use interrupts, so an interrupt
/// handler can call them. A program that stops (it ends, or fails) leaves each output at its last voltage: stop the
/// outputs first where that matters.
/// </para>
/// <para>
/// These methods run on a chip, in a program built with ChipSharp. On .NET itself they throw
/// <see cref="PlatformNotSupportedException"/>.
/// </para>
/// </remarks>
public static class Dac
{
    /// <summary>
    /// Makes <paramref name="pin"/> a DAC output at 0 V (the lowest step): the step is set to 0 before the DAC is
    /// switched on, so the pin never shows another voltage on the way. On a pin that is a DAC output already the output
    /// goes back to 0 V.
    /// </summary>
    public static void Output(int pin) => throw ChipOnly.Method("Dac.Output");

    /// <summary>
    /// Sets the DAC output <paramref name="pin"/> to step <paramref name="value"/>, from 0 (0 V) to the DAC's highest:
    /// 255 on the ESP32, 4095 on the STM32H743. A value outside stops the program, as a duty cycle outside 0 to 1 does
    /// in <see cref="Pwm.Duty"/>.
    /// </summary>
    public static void Write(int pin, int value) => throw ChipOnly.Method("Dac.Write");

    /// <summary>
    /// Sets the DAC output <paramref name="pin"/> to the step nearest <paramref name="volts"/> (a half step rounds up),
    /// against the DAC's reference (3.3 V on the ESP32 and the WeAct STM32H743 board): volts * 255 / 3.3 on the ESP32,
    /// volts * 4096 / 3.3 on the STM32H743. Below 0 V it gives 0, and above the highest step's voltage the highest
    /// step; a volts that is not a number (NaN) stops the program.
    /// </summary>
    public static void Volts(int pin, double volts) => throw ChipOnly.Method("Dac.Volts");

    /// <summary>
    /// Stops the DAC output <paramref name="pin"/>: the DAC takes it to 0 V and holds it there for 10 microseconds,
    /// then is switched off, and the pin is an input, as after start-up: not driven, no pull (on the ESP32 as
    /// <see cref="Pin.Input(int)"/> leaves it; on the STM32H743 analog, as the chip's reset leaves it, its digital
    /// input off). A pull-down on the board keeps it at 0 V from then on. A DAC pin that is not an output is made an
    /// input all the same.
    /// </summary>
    public static void Stop(int pin) => throw ChipOnly.Method("Dac.Stop");
}
