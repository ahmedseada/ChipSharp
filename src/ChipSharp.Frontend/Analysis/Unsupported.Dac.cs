namespace ChipSharp.Frontend.Analysis;

/// <summary>What a target does not have of analog outputs (see <see cref="SerialAnalogRules"/>), in C# words.</summary>
internal sealed partial record Unsupported
{
    /// <summary>
    /// A call of ChipSharp.Hardware.Dac on a target whose chip has no DAC (no <c>"dac"</c> count in its file): "the
    /// target 'pico' has none".
    /// </summary>
    public static Unsupported NoDac(string target) => Rule(
        $"ChipSharp.Hardware.Dac needs analog outputs (a DAC), and the target '{target}' has none",
        "Build the program for a chip that has one: the original ESP32 (-t esp32-devkitc: GPIO 25 and 26) or the " +
        "STM32H743 (-t weact-h743: PA4 and PA5). Elsewhere a PWM output through an RC filter makes a voltage too (Pwm), or " +
        "a DAC chip on a bus: an MCP4822 on SPI, which ChipSharp.Components' Mcp4822 drives, or an MCP4725 on I2C.");

    /// <summary>A constant Dac.Write value outside the DAC's steps (the target's "dac.value").</summary>
    public static Unsupported DacValue(string target, int value, int lowest, int highest) => Rule(
        $"a DAC value of {value} (Dac.Write's value) is not a step the target '{target}' makes",
        $"Its steps are {lowest} (0 V) to {highest}; Dac.Volts takes volts and gives the nearest step.");
}
