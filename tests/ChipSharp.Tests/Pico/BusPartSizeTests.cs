using ChipSharp.Tests.Avr;
using ChipSharp.Tests.Sdcc;
using ChipSharp.Tests.Support;
using ChipSharp.Tests.Xtensa;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// Three of ChipSharp.Components' bus parts built for each chip they fit, as chipsharp build builds them: the 74HC165
/// over SPI and on three pins, the MCP3008 and the PCA9685, each in a program that uses what it reads, held to what it
/// was measured to add over the same calls of <see cref="ChipSharp.Hardware.Spi"/>, <see cref="ChipSharp.Hardware.Pin"/>,
/// <see cref="ChipSharp.Hardware.I2c"/> and <see cref="ChipSharp.Hardware.Timing"/> with no part, a little above, flash
/// and RAM (<see cref="PartSizes"/>): on the Pico, the Uno, the CH32V003, the ESP32-C5, the ESP32, the ESP32-S3 and the
/// STM8S103. The 74HC165 on pins is measured over the pins' calls alone: its Read takes either way, so a program on pins
/// links SPI's runtime too (and its few bytes of RAM). What each takes is in the test's output and in the README's
/// sections of the parts.
/// (<see cref="Components.BusPartsLogicTests"/> checks their logic on .NET, <see cref="BusPartsSimulatorTests"/> runs them
/// on the simulated Pico.)
/// </summary>
public sealed class BusPartSizeTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    // the bare programs: the calls each part makes, on the same pins
    private static readonly Dictionary<string, (string Body, bool I2c, bool Spi)> Bases = new()
    {
        ["SPI read, a wait"] = ("Pin.Output(CS); Pin.Write(CS, true); Span<byte> b = stackalloc byte[2]; Pin.Write(CS, false); " +
            "Timing.DelayMicroseconds(1); Spi.Read(S, b); var ok = b[0] == 1;", false, true),
        ["SPI transfer"] = ("Pin.Output(CS); Pin.Write(CS, true); Span<byte> b = stackalloc byte[3]; Pin.Write(CS, false); " +
            "Spi.Transfer(S, b, b); Pin.Write(CS, true); var ok = b[0] == 1;", false, true),
        ["pins, a wait"] = ("Pin.Output(P3); Pin.Write(P3, true); Pin.Input(P1); Pin.Output(P2); Timing.DelayMicroseconds(1); " +
            "Pin.Write(P2, true); var ok = Pin.Read(P1);", false, false),
        ["I2C write, a wait"] = ("Span<byte> b = stackalloc byte[5]; var ok = I2c.Write(B, 0x40, b); Timing.DelayMicroseconds(500);", true, false),
    };

    private static readonly PartProgram[] Parts =
    [
        new("Hc165", "SPI read, a wait", "var keys = new Hc165(S, load: CS); var ok = (keys.Read() ^ keys.ReadAll()) == 1;"),
        new("Hc165 on pins", "pins, a wait",
            "var keys = Hc165.Pins(data: P1, clock: P2, load: P3); var ok = (keys.Read() ^ keys.ReadAll()) == 1;"),
        new("Mcp3008", "SPI transfer",
            "var adc = new Mcp3008(S, cs: CS); var ok = (adc.Read(0) ^ adc.ReadDifferential(1) ^ adc.Millivolts(2, 3300)) > 0;"),
        new("Pca9685", "I2C write, a wait",
            "var servos = new Pca9685(B); var ok = servos.Open(50) && servos.Pulse(0, 1500) && servos.Duty(15, 1024) && servos.Off(1);"),
    ];

    // what each part adds over its base, flash and RAM in bytes, as measured, a little above (PartSizes)
    private static readonly string[] Targets =
        ["pico", "uno", "ch32v003-evt", "esp32c5-devkitc", "esp32-devkitc", "esp32s3-devkitc", "stm8s103-board"];

    private static readonly Dictionary<string, (int Flash, int Ram)[]> Budgets = new()
    {
        //                     pico   uno  ch32v003 esp32c5 esp32 esp32s3 stm8s103
        ["Hc165"] = [(320, 0), (768, 0), (384, 0), (352, 352), (448, 0), (448, 448), (1872, 0)],
        ["Hc165 on pins"] = [(2032, 28), (2256, 18), (1472, 20), (1872, 1888), (1360, 384), (2368, 2704), (5584, 18)],
        ["Mcp3008"] = [(176, 0), (496, 0), (176, 0), (160, 160), (224, 0), (224, 240), (1312, 0)],
        ["Pca9685"] = [(208, 0), (640, 0), (208, 0), (224, 224), (416, 0), (416, 432), (2752, 0)],
    };

    [PicoFact]
    public Task On_the_Pico_each_part_takes_at_most_what_it_was_measured_to() => Measure(PartBoard.Pico);

    [AvrFact]
    public Task On_the_Uno_each_part_takes_at_most_what_it_was_measured_to() => Measure(PartBoard.Uno);

    [PicoFact]
    public Task On_the_CH32V003_each_part_takes_at_most_what_it_was_measured_to() => Measure(PartBoard.Ch32v003);

    [PicoFact]
    public Task On_the_ESP32_C5_each_part_takes_at_most_what_it_was_measured_to() => Measure(PartBoard.Esp32c5);

    [XtensaFact]
    public Task On_the_ESP32_each_part_takes_at_most_what_it_was_measured_to() => Measure(PartBoard.Esp32);

    [XtensaFact]
    public Task On_the_ESP32_S3_each_part_takes_at_most_what_it_was_measured_to() => Measure(PartBoard.Esp32s3);

    [SdccFact]
    public Task On_the_STM8S103_each_part_takes_at_most_what_it_was_measured_to() => Measure(PartBoard.Stm8);

    private Task Measure(PartBoard board)
    {
        var column = Array.IndexOf(Targets, board.Target);
        return PartSizes.MeasureAsync(output, _scratch, board, Bases, Parts, part => Budgets[part][column]);
    }
}
