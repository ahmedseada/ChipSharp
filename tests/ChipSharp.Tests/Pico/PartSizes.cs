using ChipSharp.Build;
using ChipSharp.Image.Uf2;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// The boards the parts' size tests build for (<see cref="SensorLibraryTests"/>, <see cref="BusPartSizeTests"/>,
/// <see cref="DisplaySizeTests"/>), and the pins each uses: its I2C bus and pins, its SPI bus and pins, a chip select,
/// two more output pins (a TFT's DC and reset), three plain pins (a part on pins) and a pin for the program's result.
/// Each set is free on its board, none a strapping pin where the board has a choice: the builds check them, as
/// chipsharp check does.
/// </summary>
internal sealed record PartBoard(string Target, int I2cBus, int Sda, int Scl, int SpiBus, int Sck, int Tx, int Rx,
    int Cs, int Dc, int Reset, int Pin1, int Pin2, int Pin3, int Led)
{
    public static readonly PartBoard Pico = new("pico", 1, 26, 27, 0, 18, 19, 16, 17, 20, 21, 2, 3, 4, 25);
    public static readonly PartBoard Uno = new("uno", 0, 18, 19, 0, 13, 11, 12, 10, 9, 8, 2, 3, 4, 7);
    public static readonly PartBoard Ch32v003 = new("ch32v003-evt", 0, 17, 18, 0, 21, 22, 23, 20, 19, 16, 26, 27, 28, 24);
    public static readonly PartBoard Esp32c5 = new("esp32c5-devkitc", 0, 4, 5, 0, 6, 8, 9, 10, 4, 5, 0, 23, 24, 1);
    public static readonly PartBoard Esp32 = new("esp32-devkitc", 0, 21, 22, 1, 18, 23, 19, 5, 16, 17, 26, 27, 32, 25);
    public static readonly PartBoard Esp32s3 = new("esp32s3-devkitc", 0, 8, 9, 0, 12, 11, 13, 10, 14, 15, 5, 6, 7, 4);
    public static readonly PartBoard Stm8 = new("stm8s103-board", 0, 13, 12, 0, 21, 22, 23, 20, 3, 2, 26, 27, 28, 19);

    /// <summary>
    /// A program that opens the board's I2C and SPI buses as <paramref name="i2c"/> and <paramref name="spi"/> say, runs
    /// <paramref name="body"/> (which says <c>ok</c>) and shows ok on the result's pin. The body names the pins by the
    /// constants B (the I2C bus), S (the SPI bus), CS, DC, RST, P1, P2 and P3.
    /// </summary>
    public string Program(string body, bool i2c, bool spi) => $$"""
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        const int B = {{I2cBus}};
        const int S = {{SpiBus}};
        const int CS = {{Cs}};
        const int DC = {{Dc}};
        const int RST = {{Reset}};
        const int P1 = {{Pin1}};
        const int P2 = {{Pin2}};
        const int P3 = {{Pin3}};
        {{(i2c ? $"I2c.Open(B, sda: {Sda}, scl: {Scl}, frequency: 100_000);" : "")}}
        {{(spi ? $"Spi.Open(S, sck: {Sck}, tx: {Tx}, rx: {Rx}, frequency: 1_000_000, mode: 0);" : "")}}
        {{body}}
        Pin.Output({{Led}});
        Pin.Write({{Led}}, ok);
        """;
}

/// <summary>A part's program: its name, the baseline it is measured over, and what it does (it says <c>ok</c>).</summary>
internal sealed record PartProgram(string Name, string Base, string Body);

/// <summary>A program as built: what it takes of the chip, and its symbols (none on the STM8S103, built through C).</summary>
internal sealed record BuiltPart(MemoryReport Memory, IReadOnlyCollection<string> Symbols);

/// <summary>
/// Builds the parts' programs and their baselines (the same calls of ChipSharp.Hardware the part makes, with no part)
/// for a board, as chipsharp build -t does, and holds what each part adds to what it was measured to add, a little
/// above (10%, in steps of 16 bytes): its flash (IRAM on the ESP32 and the ESP32-S3, SRAM on the ESP32-C5) and its RAM.
/// A part's struct lives on the stack, so its RAM is none on the Pico and the CH32V003; on the Uno a program with text
/// has System.String's type information in RAM (46 bytes); on the ESP32 the part's constant data (a CRC's table, the
/// font) is in DRAM; the ESP32-C5's and the ESP32-S3's reports count the SRAM code and data share, so there the RAM
/// grows by the part's code too. Each part's figures go to the test's output.
/// </summary>
internal static class PartSizes
{
    /// <summary>
    /// Builds each of <paramref name="bases"/> and <paramref name="parts"/> for <paramref name="board"/>, a few at a
    /// time, and checks each part against its budget from <paramref name="budget"/> (bytes of flash and of RAM over its
    /// base).
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, BuiltPart>> MeasureAsync(ITestOutputHelper output, string scratch,
        PartBoard board, IReadOnlyDictionary<string, (string Body, bool I2c, bool Spi)> bases, IReadOnlyList<PartProgram> parts,
        Func<string, (int Flash, int Ram)> budget)
    {
        var programs = bases.Select(pair => (Name: pair.Key, Source: board.Program(pair.Value.Body, pair.Value.I2c, pair.Value.Spi)))
            .Concat(parts.Select(part => (Name: part.Name, Source: board.Program(part.Body, bases[part.Base].I2c, bases[part.Base].Spi))))
            .ToList();
        var built = await Concurrently.SelectAsync(programs, program => Task.Run(() =>
            Build(scratch, board.Target, program.Name, program.Source)));
        var results = programs.Select(program => program.Name).Zip(built).ToDictionary(pair => pair.First, pair => pair.Second);

        foreach (var part in parts)
        {
            Check(output, board.Target, part.Name, results[part.Name], results[part.Base], part.Base, budget(part.Name));
        }

        return results;
    }

    /// <summary>
    /// Holds <paramref name="program"/> to <paramref name="budget"/>, bytes of flash and of RAM over
    /// <paramref name="baseline"/>, and writes both to the output.
    /// </summary>
    public static void Check(ITestOutputHelper output, string target, string part, BuiltPart program, BuiltPart baseline,
        string baseName, (int Flash, int Ram) budget)
    {
        var flash = (long)program.Memory.Code!.Used - (long)baseline.Memory.Code!.Used;
        var ram = (long)program.Memory.Data!.Used - (long)baseline.Memory.Data!.Used;
        output.WriteLine($"{target} {part}: {flash} bytes of {program.Memory.Code.Region}, {ram} of " +
            $"{program.Memory.Data.Region} over the baseline of {baseName} ({program.Memory}; baseline {baseline.Memory})");
        Assert.InRange(flash, 1, budget.Flash);
        Assert.InRange(ram, 0, budget.Ram);
    }

    /// <summary>
    /// Builds <paramref name="source"/> (with ChipSharp.Components) for <paramref name="target"/> as chipsharp build
    /// does: its memory, and the symbols of its ELF file (none for a chip built through C).
    /// </summary>
    public static BuiltPart Build(string scratch, string target, string name, string source)
    {
        var folder = Path.Combine(scratch, target, name.Replace(' ', '-').Replace(',', '-').Replace('+', '-'));
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, "Part.dll");
        var components = PicoBuild.ComponentsAssembly;
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, components], "Part"));
        File.Copy(components, Path.Combine(folder, Path.GetFileName(components)), overwrite: true);

        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = target,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"),
            KeepIntermediates = true,
            UseCache = false,
        });
        var elf = result.IntermediatePaths.FirstOrDefault(path => path.EndsWith(".elf", StringComparison.Ordinal));
        return new BuiltPart(result.Memory, elf is null ? [] : ElfFile.Read(elf).Symbols.Keys.ToHashSet());
    }
}
