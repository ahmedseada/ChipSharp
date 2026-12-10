namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.PulseCounter"/>: the runtime's functions (on the ESP32,
/// esp32_pulse_counter.c, on its PCNT), which check the pins and numbers themselves.
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.PulseCounter))]
internal static class PulseCounter
{
    public static void Open(int pin) => ChipRuntime.PulseCounterOpen(pin);

    public static uint Read(int pin) => ChipRuntime.PulseCounterRead(pin);

    public static void Clear(int pin) => ChipRuntime.PulseCounterClear(pin);

    public static int Measure(int pin, int microseconds) => ChipRuntime.PulseCounterMeasure(pin, microseconds);

    public static bool Gate(int pin, int output, int periods, int timeoutMicroseconds) =>
        ChipRuntime.PulseCounterGate(pin, output, periods, timeoutMicroseconds);

    public static void Close(int pin) => ChipRuntime.PulseCounterClose(pin);
}
