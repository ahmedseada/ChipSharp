using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Ir;
using ChipSharp.Targets;
using ChipSharp.Tests.Analysis;
using ChipSharp.Tests.Memory;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Contract;

/// <summary>
/// The values that a chip fixes and its target's file says (TargetConstants): Storage.EraseSize and Storage.WriteSize, and
/// Stopwatch.Frequency. Native code has the number where the program asks for it, and the runtimes' own functions, which the
/// interpreter's programs call and the storage's C works by, must give the same on every board: a file changed on one side
/// alone would have a program check its offsets against one size and erase by another.
/// </summary>
public sealed class TargetConstantTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    private static readonly string[] Functions = ["ClockFrequency", "StorageEraseSize", "StorageWriteSize"];

    /// <summary>The boards (all but the PC's, whose clock Windows and Linux give).</summary>
    public static TheoryData<string> Boards => new(Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "targets", "board"), "*.json")
        .Select(file => Path.GetFileNameWithoutExtension(file)).Where(name => Targets.Load(name).Triple?.Contains("x86_64", StringComparison.Ordinal) != true)
        .Order(StringComparer.Ordinal));

    [Theory]
    [MemberData(nameof(Boards))]
    public void The_runtimes_functions_give_what_the_boards_file_says(string board)
    {
        var target = Targets.Load(board);
        var runtime = DefaultComponents.CreateRegistry(new BuildContext(new BuildOptions(), target, "Test", Path.GetTempPath()))
            .Get<IArchRuntime>(target.Runtime!);
        var files = runtime.Startup(target).Files.Concat(runtime is IStorageRuntime storage && target.HasCapability("storage")
            ? storage.Storage(target).Files : []).Select(file => file.Content.ReplaceLineEndings("\n")).ToList();

        var constants = TargetConstants.Of(target);

        Assert.Equal(1_000_000, constants["ChipSharp.Runtime.ClockFrequency"]);
        foreach (var function in Functions)
        {
            // (a chip without storage has no "storage" in its file, or none of its own to write)
            if (function == "ClockFrequency" || target.HasCapability("storage"))
            {
                Assert.Equal((function, Returned(files, function)), (function, constants["ChipSharp.Runtime." + function]));
            }
        }
    }

    /// <summary>An ESP-IDF build's runtimes (a program that uses Wi-Fi), whose C is their own.</summary>
    [Theory]
    [InlineData("esp32-devkitc", "espidf_xtensa.c")]
    [InlineData("esp32s3-devkitc", "espidf_xtensa.c")]
    [InlineData("esp32c3-supermini", "espidf_riscv.c")]
    [InlineData("esp32c5-devkitc", "espidf_riscv.c")]
    [InlineData("esp32c6-supermini", "espidf_riscv.c")]
    public void The_ESP_IDF_runtimes_functions_give_what_the_boards_file_says(string board, string clock)
    {
        var folder = Path.Combine(Path.GetDirectoryName(Repository.Examples)!, "src", "ChipSharp.Runtime.EspIdf");
        var files = new[] { clock, "espidf_storage.c" }.Select(name => File.ReadAllText(Path.Combine(folder, name)).ReplaceLineEndings("\n")).ToList();
        var constants = TargetConstants.Of(Targets.Load(board));

        Assert.All(Functions, function => Assert.Equal(Returned(files, function), constants["ChipSharp.Runtime." + function]));
    }

    private const string Program = """
        using System;
        using System.Diagnostics;
        using ChipSharp.Hardware;

        Console.WriteLine(Stopwatch.GetTimestamp() / Stopwatch.Frequency);
        Console.WriteLine(Storage.EraseSize + Storage.WriteSize);
        Console.WriteLine(Storage.Erase(0, Storage.EraseSize));
        """;

    [Theory]
    [InlineData("pico", 4096, 1)]
    [InlineData("weact-h743", 131_072, 32)]
    [InlineData("ch32v003-evt", 64, 2)]
    [InlineData("stm8s103-board", 1, 1)]
    public void Native_code_has_the_numbers_in_place_of_the_calls(string board, int erase, int write)
    {
        var module = Lower(Program, Targets.Load(board), null);

        Assert.DoesNotContain(module.Functions, function => Functions.Any(name => function.Name == "ChipSharp.Runtime." + name));
        // Stopwatch.Frequency is a number where it is read, so its field is not in the program
        Assert.DoesNotContain(module.Globals, global => global.Name.Contains("Frequency", StringComparison.Ordinal));
        var text = TirPrinter.Print(module);
        Assert.Contains("1000000", text, StringComparison.Ordinal);
        Assert.Contains($"const i32 {erase.ToString(CultureInfo.InvariantCulture)}", text, StringComparison.Ordinal);
        Assert.Contains($"const i32 {write.ToString(CultureInfo.InvariantCulture)}", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// The storage and the clock on simulated chips with the numbers written in: an erase and a write that keep to the units
    /// are done, one byte off is refused where the unit is more than a byte, and the clock's ticks are microseconds.
    /// </summary>
    [SimulatorTheory]
    [InlineData("pico", 4096, 1)]
    [InlineData("uno", 1, 1)]
    [InlineData("esp32c3", 4096, 1)]
    [InlineData("ch32v003", 64, 2)]
    public async Task A_program_on_the_chip_stores_and_measures_by_the_numbers(string chip, int erase, int write)
    {
        var image = await ChipRuns.BuildAsync("""
            using System;
            using System.Diagnostics;
            using ChipSharp.Hardware;

            Console.WriteLine(Storage.EraseSize);
            Console.WriteLine(Storage.WriteSize);
            Console.WriteLine(Storage.Erase(0, Storage.EraseSize));
            Span<byte> bytes = stackalloc byte[4];
            bytes[0] = 7;
            bytes[3] = 9;
            Console.WriteLine(Storage.Write(0, bytes));
            bytes[0] = 0;
            Storage.Read(0, bytes);
            Console.WriteLine(bytes[0] + bytes[3]);
            var start = Stopwatch.GetTimestamp();
            Timing.DelayMilliseconds(3);
            Console.WriteLine((Stopwatch.GetTimestamp() - start) / (Stopwatch.Frequency / 1000));
            Storage.Erase(1, Storage.EraseSize);
            Console.WriteLine("erased from 1");
            """, "Units", chip, _scratch);

        // (the ESP32-C3 finds its storage area from the flash image's header)
        var run = await ChipRuns.RunAsync(chip, chip == "esp32c3" ? Path.ChangeExtension(image, ".bin") : image, 1_000);

        var lines = run.Console.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal([$"{erase}", $"{write}", "True", "True", "16", "3"], lines.Take(6));
        if (erase == 1)
        {
            Assert.Equal(["erased from 1"], lines.Skip(6));
        }
        else
        {
            Assert.Contains("the offset must be a multiple of Storage.EraseSize", lines[6], StringComparison.Ordinal);
            Assert.DoesNotContain("erased from 1", run.Console, StringComparison.Ordinal);
        }
    }

    /// <summary>The interpreter's programs call the runtime (its functions are the frozen ABI's), and the PC's ask Windows.</summary>
    [Theory]
    [InlineData("pico", "interpreter")]
    [InlineData("uno", "interpreter")]
    [InlineData("host", null)]
    public void The_interpreters_programs_and_the_PCs_call_the_runtime_for_the_clocks_frequency(string board, string? engine)
    {
        var module = Lower("""
            using System;
            using System.Diagnostics;

            Console.WriteLine(Stopwatch.GetTimestamp() / Stopwatch.Frequency);
            """, Targets.Load(board), engine);

        Assert.Contains(module.Functions, function => function.Name == "ChipSharp.Runtime.ClockFrequency");
    }

    /// <summary>A size that is not written as plain digits is left to the runtime, which knows its own.</summary>
    [Theory]
    [InlineData("\"4K\"", false)]
    [InlineData("0", false)]
    [InlineData("8192", true)]
    public void A_size_that_is_no_plain_number_is_not_a_constant(string written, bool isConstant)
    {
        var pico = Targets.Load("pico");
        pico.Settings["storage"]!["erase"] = System.Text.Json.Nodes.JsonNode.Parse(written);

        Assert.Equal(isConstant, TargetConstants.Of(pico).ContainsKey("ChipSharp.Runtime.StorageEraseSize"));
        Assert.Equal(1, TargetConstants.Of(pico)["ChipSharp.Runtime.StorageWriteSize"]);
    }

    private static TirModule Lower(string source, TargetDescription target, string? engine)
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(source), target, engine);
        Assert.True(analysis.IsSupported, string.Join("\n", analysis.Groups.Select(group => group.Line)));
        return IlToTir.Lower(analysis.ToProgram());
    }

    /// <summary>
    /// The number <paramref name="function"/> returns in the runtime's C: <c>return 1;</c>, or a name that a #define gives a
    /// number; or in the Padauk runtime's assembly the eight bytes it puts in the arguments, the low one first.
    /// </summary>
    private static long Returned(IReadOnlyList<string> files, string function)
    {
        foreach (var file in files)
        {
            if (Regex.Match(file, $@"ChipSharp_Runtime_{function}\(void\)( \w+)?\n\{{(?<body>.*?)\n\}}", RegexOptions.Singleline) is { Success: true } c)
            {
                var value = Regex.Match(c.Groups["body"].Value, @"return (\(\w+\))?(?<value>\w+);").Groups["value"].Value;
                Assert.True(value != "", $"{function}: {c.Value}");
                return Number(char.IsAsciiDigit(value[0]) ? value : Regex.Match(file, $@"#define {value} (?<value>\w+)").Groups["value"].Value);
            }

            if (Regex.Match(file, $@"^_ChipSharp_Runtime_{function}::\n(?<body>.*?)\n    goto ", RegexOptions.Singleline | RegexOptions.Multiline)
                is { Success: true } assembly)
            {
                var bytes = Regex.Matches(assembly.Groups["body"].Value, "mov a, #(?<value>\\w+)").Select(byteOf => Number(byteOf.Groups["value"].Value));
                return bytes.Select((value, index) => value << (8 * index)).Sum();
            }
        }

        throw new InvalidOperationException($"no {function} in the runtime's files");
    }

    private static long Number(string text)
    {
        var digits = text.TrimEnd('u', 'U', 'l', 'L');
        return digits.StartsWith("0x", StringComparison.Ordinal)
            ? long.Parse(digits.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture)
            : long.Parse(digits, CultureInfo.InvariantCulture);
    }
}
