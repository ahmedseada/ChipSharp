namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.Dac"/>: the runtime's functions (on the ESP32 and the STM32H743, in
/// the file of their analog inputs: esp32_adc.c, stm32h743_adc.c), which check the pins and values and work out the step
/// nearest a voltage by their chip's datasheet.
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.Dac))]
internal static class Dac
{
    public static void Output(int pin) => ChipRuntime.DacOutput(pin);

    public static void Write(int pin, int value) => ChipRuntime.DacWrite(pin, value);

    public static void Volts(int pin, double volts) => ChipRuntime.DacVolts(pin, volts);

    public static void Stop(int pin) => ChipRuntime.DacStop(pin);
}
