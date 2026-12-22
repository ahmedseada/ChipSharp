using ChipSharp.Tests.Avr;
using ChipSharp.Tests.Sdcc;
using ChipSharp.Tests.Support;
using ChipSharp.Tests.Xtensa;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// ChipSharp.Components' I2C sensors built for each chip they fit, as chipsharp build builds them (so chipsharp check
/// passes on each, with the bus's pins as constants): for each part a program that opens it, reads once and uses every
/// integer it gives, held to what it was measured to add over the bare I2C program (the same
/// <see cref="ChipSharp.Hardware.I2c"/> and <see cref="ChipSharp.Hardware.Timing"/> calls the part makes, with no part),
/// a little above, flash and RAM, on the Pico, the Uno, the CH32V003, the ESP32-C5, the ESP32 and the ESP32-S3, and the
/// BH1750 on the STM8S103 (<see cref="PartSizes"/>). None of them has RAM of its own (the structs live on the stack; on the
/// ESP32 the CRC's 16-byte table is in DRAM), and a program that reads only the integers links no floating point (no
/// __adddf3, __divdf3), which one that reads the BME280's doubles does.
/// What each takes is in the test's output and in docs/components/i2c-sensors.md.
/// (<see cref="Components.SensorLogicTests"/> checks their logic on .NET, <see cref="SensorSimulatorTests"/> and its
/// kin run them against the simulators' models.)
/// </summary>
public sealed class SensorLibraryTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    // the bare programs: the I2c and Timing calls a part makes (WriteRead and a wait; WriteRead; Read and a wait)
    private static readonly Dictionary<string, (string Body, bool I2c, bool Spi)> Bases = new()
    {
        ["registers, waits"] = ("Span<byte> b = stackalloc byte[2]; var ok = I2c.Write(B, 0x10, b) && I2c.WriteRead(B, 0x10, b.Slice(0, 1), b); Timing.DelayMilliseconds(b[0]);", true, false),
        ["registers"] = ("Span<byte> b = stackalloc byte[2]; var ok = I2c.Write(B, 0x10, b) && I2c.WriteRead(B, 0x10, b.Slice(0, 1), b);", true, false),
        ["commands, waits"] = ("Span<byte> b = stackalloc byte[2]; var ok = I2c.Write(B, 0x10, b) && I2c.Read(B, 0x10, b); Timing.DelayMilliseconds(b[0]);", true, false),
    };

    private static readonly PartProgram[] Parts =
    [
        new("Bme280", "registers, waits",
            "var s = new Bme280(B); var ok = s.Open() && s.Read() && (s.CelsiusHundredths ^ s.Pascals ^ s.HumidityHundredths) > 0;"),
        new("Mpu6050", "registers",
            "var s = new Mpu6050(B); var ok = s.Open() && s.Read() && (s.MilliG(s.AccelX) ^ s.MilliG(s.AccelY) ^ s.MilliG(s.AccelZ) ^ s.CelsiusHundredths ^ " +
            "s.MilliDegreesPerSecond(s.GyroX) ^ s.MilliDegreesPerSecond(s.GyroY) ^ s.MilliDegreesPerSecond(s.GyroZ)) > 0;"),
        new("Aht20", "commands, waits", "var s = new Aht20(B); var ok = s.Open() && s.Read() && (s.CelsiusHundredths ^ s.HumidityHundredths) > 0;"),
        new("Sht31", "commands, waits", "var s = new Sht31(B); var ok = s.Open() && s.Read() && (s.CelsiusHundredths ^ s.HumidityHundredths) > 0;"),
        new("Bh1750", "commands, waits", "var s = new Bh1750(B); var ok = s.Open() && s.Read() && s.Lux > 0;"),
        new("Ina219", "registers",
            "var s = new Ina219(B); var ok = s.Open() && s.Read() && (s.BusMillivolts ^ s.ShuntMicrovolts ^ s.Milliamps ^ s.Milliwatts) > 0;"),
        new("Ads1115", "registers, waits", "var s = new Ads1115(B); var ok = s.Open() && s.Millivolts(0) > 0;"),
    ];

    // the BME280's doubles: the floating point a program of the integers has none of
    private static readonly PartProgram Doubles = new("Bme280 doubles", "registers, waits",
        "var s = new Bme280(B); var ok = s.Open() && s.Read() && s.Celsius + s.Hectopascals + s.Humidity > 0;");

    // what each part adds over its base, flash and RAM in bytes, as measured, a little above (PartSizes)
    private static readonly string[] Targets = ["pico", "uno", "ch32v003-evt", "esp32c5-devkitc", "esp32-devkitc", "esp32s3-devkitc"];

    private static readonly Dictionary<string, (int Flash, int Ram)[]> Budgets = new()
    {
        //               pico   uno  ch32v003 esp32c5 esp32 esp32s3
        ["Bme280"] = [(1376, 0), (4144, 0), (1808, 0), (1600, 1600), (1872, 0), (1872, 1872)],
        ["Mpu6050"] = [(304, 0), (1360, 0), (544, 0), (416, 400), (400, 0), (400, 400)],
        ["Aht20"] = [(560, 0), (1312, 0), (688, 0), (656, 656), (736, 36), (736, 768)],
        ["Sht31"] = [(496, 0), (1184, 0), (592, 0), (560, 560), (640, 36), (640, 672)],
        ["Bh1750"] = [(56, 0), (144, 0), (64, 0), (68, 64), (64, 0), (64, 64)],
        // (the INA219's Open waits for its first conversion since 7b64ed53: the delay and the loop, 1 ms at a time)
        ["Ina219"] = [(512, 0), (1328, 0), (880, 0), (720, 720), (1280, 0), (1040, 1040)],
        ["Ads1115"] = [(416, 0), (544, 0), (432, 0), (432, 432), (512, 0), (512, 512)],
    };

    // the BH1750 on the STM8S103, through C and SDCC
    private static readonly (int Flash, int Ram) Bh1750OnStm8 = (560, 0);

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
    public void On_the_STM8S103_the_BH1750_takes_at_most_what_it_was_measured_to()
    {
        var board = PartBoard.Stm8;
        var part = Parts.Single(p => p.Name == "Bh1750");
        var bare = PartSizes.Build(_scratch, board.Target, part.Base, board.Program(Bases[part.Base].Body, i2c: true, spi: false));
        var light = PartSizes.Build(_scratch, board.Target, part.Name, board.Program(part.Body, i2c: true, spi: false));

        PartSizes.Check(output, board.Target, part.Name, light, bare, part.Base, Bh1750OnStm8);
    }

    /// <summary>Builds every part's program and the bare ones for the board, and holds them to their budgets.</summary>
    private async Task Measure(PartBoard board)
    {
        var column = Array.IndexOf(Targets, board.Target);
        var results = await PartSizes.MeasureAsync(output, _scratch, board, Bases, [.. Parts, Doubles],
            part => part == Doubles.Name ? (int.MaxValue, int.MaxValue) : Budgets[part][column]);

        foreach (var part in Parts)
        {
            Assert.DoesNotContain("__adddf3", results[part.Name].Symbols);
            Assert.DoesNotContain("__divdf3", results[part.Name].Symbols);
        }

        Assert.Contains("__adddf3", results[Doubles.Name].Symbols);
        Assert.Contains("__divdf3", results[Doubles.Name].Symbols);
    }
}
