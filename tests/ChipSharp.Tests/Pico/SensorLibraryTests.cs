using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Image.Uf2;
using ChipSharp.Tests.Avr;
using ChipSharp.Tests.Sdcc;
using ChipSharp.Tests.Stm8;
using ChipSharp.Tests.Support;
using ChipSharp.Tests.Xtensa;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// ChipSharp.Components' I2C sensors built for each chip they fit, as chipsharp build builds them (so chipsharp check
/// passes on each, with the bus's pins as constants): for each part a program that opens it, reads once and uses every
/// integer it gives, held to the batch's budget of what the driver adds over the bare I2C program (the same
/// <see cref="ChipSharp.Hardware.I2c"/> and <see cref="ChipSharp.Hardware.Timing"/> calls the part makes, with no part):
/// on the Pico, the ESP32-C5, the ESP32 and the ESP32-S3 1.5 KB each and the BME280 2.5 KB; on the Uno 2.5 KB and 4 KB;
/// on the CH32V003 2.5 KB; the BH1750 on the STM8S103 1 KB. None of them adds RAM (the structs live on the stack), and a
/// program that reads only the integers links no floating point (no __adddf3, __divdf3), which one that reads the
/// BME280's doubles does. What each takes is in the test's output. (<see cref="Components.SensorLogicTests"/> checks
/// their logic on .NET, <see cref="SensorSimulatorTests"/> and its kin run them against the simulators' models.)
/// </summary>
public sealed class SensorLibraryTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>A part's program: the base it is measured over, the part made, and the integers used.</summary>
    private sealed record Part(string Name, string Base, string Make, string Use);

    // the bare programs: the I2c and Timing calls a part makes (WriteRead and a wait; WriteRead; Read and a wait)
    private static readonly Dictionary<string, string> Bases = new()
    {
        ["registers, waits"] = "Span<byte> b = stackalloc byte[2]; var ok = I2c.Write(B, 0x10, b) && I2c.WriteRead(B, 0x10, b.Slice(0, 1), b); Timing.DelayMilliseconds(b[0]);",
        ["registers"] = "Span<byte> b = stackalloc byte[2]; var ok = I2c.Write(B, 0x10, b) && I2c.WriteRead(B, 0x10, b.Slice(0, 1), b);",
        ["commands, waits"] = "Span<byte> b = stackalloc byte[2]; var ok = I2c.Write(B, 0x10, b) && I2c.Read(B, 0x10, b); Timing.DelayMilliseconds(b[0]);",
    };

    private static readonly Part[] Parts =
    [
        new("Bme280", "registers, waits", "var s = new Bme280(B);",
            "var ok = s.Open() && s.Read() && (s.CelsiusHundredths ^ s.Pascals ^ s.HumidityHundredths) > 0;"),
        new("Mpu6050", "registers", "var s = new Mpu6050(B);",
            "var ok = s.Open() && s.Read() && (s.MilliG(s.AccelX) ^ s.MilliG(s.AccelY) ^ s.MilliG(s.AccelZ) ^ s.CelsiusHundredths ^ " +
            "s.MilliDegreesPerSecond(s.GyroX) ^ s.MilliDegreesPerSecond(s.GyroY) ^ s.MilliDegreesPerSecond(s.GyroZ)) > 0;"),
        new("Aht20", "commands, waits", "var s = new Aht20(B);", "var ok = s.Open() && s.Read() && (s.CelsiusHundredths ^ s.HumidityHundredths) > 0;"),
        new("Sht31", "commands, waits", "var s = new Sht31(B);", "var ok = s.Open() && s.Read() && (s.CelsiusHundredths ^ s.HumidityHundredths) > 0;"),
        new("Bh1750", "commands, waits", "var s = new Bh1750(B);", "var ok = s.Open() && s.Read() && s.Lux > 0;"),
        new("Ina219", "registers", "var s = new Ina219(B);",
            "var ok = s.Open() && s.Read() && (s.BusMillivolts ^ s.ShuntMicrovolts ^ s.Milliamps ^ s.Milliwatts) > 0;"),
        new("Ads1115", "registers, waits", "var s = new Ads1115(B);", "var ok = s.Open() && s.Millivolts(0) > 0;"),
    ];

    // the BME280's doubles: the floating point a program of the integers has none of
    private static readonly Part Doubles = new("Bme280 doubles", "registers, waits", "var s = new Bme280(B);",
        "var ok = s.Open() && s.Read() && s.Celsius + s.Hectopascals + s.Humidity > 0;");

    [PicoFact]
    public Task On_the_Pico_each_part_adds_at_most_1_5_KB_and_the_BME280_2_5_KB() =>
        Measure("pico", bus: 1, sda: 26, scl: 27, led: 25, each: 1536, bme280: 2560);

    [AvrFact]
    public Task On_the_Uno_each_part_adds_at_most_2_5_KB_and_the_BME280_4_KB() =>
        Measure("uno", bus: 0, sda: 18, scl: 19, led: 13, each: 2560, bme280: 4096);

    [PicoFact]
    public Task On_the_CH32V003_each_part_adds_at_most_2_5_KB() =>
        Measure("ch32v003-evt", bus: 0, sda: 17, scl: 18, led: 24, each: 2560, bme280: 2560);

    [PicoFact]
    public Task On_the_ESP32_C5_each_part_adds_at_most_1_5_KB_and_the_BME280_2_5_KB() =>
        Measure("esp32c5-devkitc", bus: 0, sda: 4, scl: 5, led: 6, each: 1536, bme280: 2560);

    [XtensaFact]
    public Task On_the_ESP32_each_part_adds_at_most_1_5_KB_and_the_BME280_2_5_KB() =>
        Measure("esp32-devkitc", bus: 0, sda: 21, scl: 22, led: 25, each: 1536, bme280: 2560);

    [XtensaFact]
    public Task On_the_ESP32_S3_each_part_adds_at_most_1_5_KB_and_the_BME280_2_5_KB() =>
        Measure("esp32s3-devkitc", bus: 0, sda: 8, scl: 9, led: 10, each: 1536, bme280: 2560);

    [SdccFact]
    public void On_the_STM8S103_the_BH1750_adds_at_most_1_KB_of_its_8()
    {
        var bare = Stm8sProgram.Build(_scratch, "Stm8Bare", Source(Bases["commands, waits"], 0, 13, 12, 19),
            PicoBuild.ComponentsAssembly);
        var part = Parts.Single(p => p.Name == "Bh1750");
        var light = Stm8sProgram.Build(_scratch, "Stm8Bh1750", Source(part.Make + "\n" + part.Use, 0, 13, 12, 19),
            PicoBuild.ComponentsAssembly);

        var added = (long)light.Memory.Code!.Used - (long)bare.Memory.Code!.Used;
        output.WriteLine($"stm8s103-board Bh1750: {light.Memory.Code!.Used} bytes ({light.Memory}); {added} over the bare program ({bare.Memory})");
        Assert.InRange(added, 1, 1024);
        Assert.Equal(bare.Memory.Data!.Used, light.Memory.Data!.Used);
    }

    /// <summary>Builds every part's program and the bare ones for <paramref name="target"/>, and holds them to the budget.</summary>
    private async Task Measure(string target, int bus, int sda, int scl, int led, int each, int bme280)
    {
        var programs = Bases.Select(pair => (Name: pair.Key, Body: pair.Value))
            .Concat(Parts.Append(Doubles).Select(part => (part.Name, Body: part.Make + "\n" + part.Use)))
            .ToList();
        var built = await Concurrently.SelectAsync(programs, program => Task.Run(() =>
            Build(target, program.Name, Source(program.Body, bus, sda, scl, led))));
        var results = programs.Select(program => program.Name).Zip(built).ToDictionary(pair => pair.First, pair => pair.Second);

        foreach (var part in Parts)
        {
            var (memory, symbols) = results[part.Name];
            var (bareMemory, _) = results[part.Base];
            var added = (long)memory.Code!.Used - (long)bareMemory.Code!.Used;
            output.WriteLine($"{target} {part.Name}: {memory.Code!.Used} bytes ({memory}); {added} over the bare program of {part.Base}");
            Assert.InRange(added, 1, part.Name == "Bme280" ? bme280 : each);
            if (!target.StartsWith("esp32", StringComparison.Ordinal))
            {
                Assert.Equal(bareMemory.Data!.Used, memory.Data!.Used);
            }

            Assert.DoesNotContain("__adddf3", symbols);
            Assert.DoesNotContain("__divdf3", symbols);
        }

        var (doubles, doubleSymbols) = results[Doubles.Name];
        output.WriteLine($"{target} {Doubles.Name}: {doubles.Code!.Used} bytes ({doubles})");
        Assert.Contains("__adddf3", doubleSymbols);
        Assert.Contains("__divdf3", doubleSymbols);
    }

    /// <summary>A program that sets up the bus, runs <paramref name="body"/> (which says <c>ok</c>) and shows ok on the LED.</summary>
    private static string Source(string body, int bus, int sda, int scl, int led) => $$"""
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        const int B = {{bus}};
        I2c.Open(B, sda: {{sda}}, scl: {{scl}}, frequency: 100_000);
        {{body}}
        Pin.Output({{led}});
        Pin.Write({{led}}, ok);
        """;

    /// <summary>Builds <paramref name="source"/> for <paramref name="target"/> as chipsharp build does: its memory and its symbols.</summary>
    private (MemoryReport Memory, IReadOnlyCollection<string> Symbols) Build(string target, string name, string source)
    {
        var folder = Path.Combine(_scratch, target, name.Replace(' ', '-').Replace(',', '-'));
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, "Sensor.dll");
        var components = PicoBuild.ComponentsAssembly;
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, components], "Sensor"));
        File.Copy(components, Path.Combine(folder, Path.GetFileName(components)), overwrite: true);

        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = target,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"),
            KeepIntermediates = true,
            UseCache = false,
        });
        var elf = Assert.Single(result.IntermediatePaths, path => path.EndsWith(".elf", StringComparison.Ordinal));
        return (result.Memory, ElfFile.Read(elf).Symbols.Keys.ToHashSet());
    }
}
