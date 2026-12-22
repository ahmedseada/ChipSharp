namespace ChipSharp.Frontend.Analysis;

/// <summary>What a target says about ChipSharp.Hardware.Can (see <see cref="CanRules"/>), in C# words.</summary>
internal sealed partial record Unsupported
{
    /// <summary>
    /// A call of ChipSharp.Hardware.Can on a target whose chip has no CAN controller of its own (no <c>"can"</c> buses in
    /// its file): "the target 'pico' has none".
    /// </summary>
    public static Unsupported NoCan(string target) => Rule(
        $"ChipSharp.Hardware.Can needs a CAN controller of the chip's own, and the target '{target}' has none",
        $"'{target}' has no CAN controller; an MCP2515 module on SPI gives one. These chips have one of their own: the " +
        "ESP32, ESP32-S3, ESP32-C3, ESP32-C5 and ESP32-C6 (their TWAI), the Blue Pill's STM32F103 (bxCAN) and the " +
        "STM32H743 (FDCAN).");

    /// <summary>
    /// A call of ChipSharp.Hardware.Can on a target whose console is the chip's USB port, on a chip whose CAN controller
    /// cannot work beside the USB peripheral (its file's <c>"can.usbConsole"</c>, <paramref name="why"/>: the STM32F103's).
    /// </summary>
    public static Unsupported CanWithUsbConsole(string target, string why) => Rule(
        $"ChipSharp.Hardware.Can is not on the target '{target}', whose console is the chip's USB port: {why}",
        "Build the program for the same board with its console on its serial port (the Blue Pill's 'bluepill': USART1, " +
        "PA9 and PA10, through a USB-UART adapter), where the CAN controller is the program's.");

    /// <summary>A constant argument of a call of Can that the target does not take.</summary>
    /// <param name="what">What is wrong, e.g. "GPIO 6 is not a TX pin of CAN bus 0 (Can.Open's tx) on target 'x'".</param>
    /// <param name="hint">What the target takes, e.g. "Its TX pins are GPIO 0, 1 and 2."</param>
    public static Unsupported CanArgument(string what, string hint) => Rule(what, hint);
}
