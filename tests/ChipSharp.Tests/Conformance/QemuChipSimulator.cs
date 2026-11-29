using ChipSharp.Tests.Qemu;

namespace ChipSharp.Tests.Conformance;

/// <summary>
/// The ESP32-DevKitC (esp32-devkitc) and the ESP32-S3-DevKitC-1 (esp32s3-devkitc), the Xtensa milestone's boards, in
/// Espressif's QEMU (<see cref="XtensaQemu"/>): the simulator of their CPU, ROM, boot and UARTs that ChipSharp did not
/// write. The build's ELF runs as QEMU loads it, or its flash image as the ROM boots it (<see cref="XtensaQemu.OptionsFor"/>);
/// UART0 is serial port 0 and the console (QEMU models no USB Serial/JTAG on the S3: the stub it has reads 0), UART1 and
/// UART2 ports 1 and 2. QEMU models no GPIO (a pin's level reads 0, its changes are seen nowhere), nor ADC, PWM outputs,
/// or devices on the buses the suite puts there, so it runs the cases that see only the console, and says so of the rest:
/// those are chipsim's (its Xtensa core). The pins are the boards' free ones, for the cases chipsim runs. Its cases are
/// skipped, saying why, until the target and its runtime are in ChipSharp.
/// </summary>
internal sealed class QemuChipSimulator(QemuMachine machine) : ChipSimulator(machine.Target)
{
    /// <summary>The conformance cases that see only the console, which QEMU runs.</summary>
    private static readonly HashSet<string> ConsoleCases =
    [
        nameof(SerialConformanceTests.Console_writes_text_numbers_chars_bools_and_floats_as_dotnet_with_its_line_endings),
        nameof(SerialConformanceTests.Console_Read_waits_for_each_char_of_the_input),
    ];

    public QemuMachine Machine { get; } = machine;

    public override string? Missing => XtensaTargets.Missing(Target);

    public override string? MissingFor(string test, IReadOnlyList<string> needs) =>
        Missing ?? (ConsoleCases.Contains(test)
            ? null
            : $"QEMU models no GPIO, ADC, PWM or bus devices of the {Machine.Name}: this case runs in chipsim's Xtensa core.");

    // ESP32: UART0 on GPIO 1 and 3; 6-11 the module's flash; 0, 2, 5, 12 and 15 strapping; 34-39 inputs only (34: ADC1_CH6).
    // ESP32-S3: UART0 on 43 and 44; 19 and 20 USB; 26-37 the module's flash and PSRAM; 0, 3, 45 and 46 strapping; 1: ADC1_CH0
    public override ChipPins Pins => Machine == QemuMachine.Esp32s3
        ? new(Output: 4, Second: 5, Pass: 6, Fail: 7, Input: 15)
        {
            Uart0 = (43, 44),
            I2c0 = Has("i2c") ? (8, 9) : null,
            Spi0 = Has("spi") ? (12, 11, 13) : null,
            Adc = Has("adc") ? 1 : null,
            Pwm = Has("pwm") ? 2 : null,
        }
        : new(Output: 25, Second: 26, Pass: 27, Fail: 32, Input: 33)
        {
            Uart0 = (1, 3),
            I2c0 = Has("i2c") ? (21, 22) : null,
            Spi0 = Has("spi") ? (18, 23, 19) : null,
            Adc = Has("adc") ? 34 : null,
            Pwm = Has("pwm") ? 13 : null,
        };

    // QEMU's time is -icount's, 4 ns an instruction: what a delay takes is its loop's instructions, not a 240 MHz core's cycles
    public override ChipTolerances Tolerances { get; } = new(DelaySlackMilliseconds: 0.050, LatencyMilliseconds: 0.050,
        ClockMilliseconds: 0.050);

    public override async Task<ChipRun> RunAsync(string image, ChipStimulus stimulus)
    {
        if (stimulus.Inputs.Count > 0 || stimulus.Analog.Count > 0 || stimulus.Devices.Count > 0)
        {
            throw new NotSupportedException("QEMU models no GPIO, ADC or bus devices: only serial input reaches its chips.");
        }

        var run = await XtensaQemu.RunAsync(XtensaQemu.OptionsFor(Machine, image) with
        {
            Milliseconds = stimulus.Milliseconds,
            Sends = [.. stimulus.Sends.Select(send => new QemuSend(send.Port, send.Bytes, send.AtMilliseconds))],
        });
        return new ChipRun
        {
            Stop = run.Stop switch
            {
                QemuStop.Finished => ChipStop.Finished,
                QemuStop.TimeUp => ChipStop.TimeUp,
                _ => ChipStop.Failed,
            },
            Pins = [],
            Serial = Enumerable.Range(0, XtensaQemu.UartCount).ToDictionary(uart => uart, run.UartOf),
            BaudRates = new Dictionary<int, IReadOnlyList<int>>(),
            Bus = [],
            Pwm = [],
            Output = run.ToString(),
        };
    }
}
