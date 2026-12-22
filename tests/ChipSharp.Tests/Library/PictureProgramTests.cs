using System.Text;
using ChipSharp.Build;
using ChipSharp.Tests.Avr;
using ChipSharp.Tests.Host;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Sdcc;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Library;

/// <summary>
/// The names sweep's Picture.Row in programs built as chipsharp build builds them (wave 2): a probe of rows as literals
/// (folded while the program builds), a row at run time and a null one prints what .NET prints on the PC through each
/// code generator, on the Pico in rp2040js and on the Uno in avr8js; a program of Picture.Row literals is the image of
/// the same program with the numbers written by hand, with no string of them in it (the Uno, the Pico, the PC, the
/// STM8S103 through SDCC), a static table of rows too; and the interpreter (host-vm) prints the folded numbers. The
/// .NET side and the fold itself are PictureTests'.
/// </summary>
public sealed class PictureProgramTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>The sweep's probe: rows as literals, at run time and null, a table, params bytes of rows, the checksums.</summary>
    private const string Probe = """
        using System;
        using ChipSharp.Components;

        Console.WriteLine(Picture.Row(".##..##."));     // 102
        Console.WriteLine(Picture.Row("..#.."));        // 4
        Console.WriteLine(Picture.Row("X..X"));         // 9
        Console.WriteLine(Picture.Row("1001"));         // 9
        Console.WriteLine(Picture.Row(" ## "));         // 6
        Console.WriteLine(Picture.Row("##########"));   // 255: the first two drop off
        Console.WriteLine(Picture.Row("#........"));    // 0: the first drops off
        Console.WriteLine(Picture.Row(""));             // 0
        Console.WriteLine(Picture.Row(Probe.Pick()));   // 170 at run time ("#.#.#.#.")
        Console.WriteLine(Picture.Row(Probe.None()));   // 0 at run time (null)

        ReadOnlySpan<byte> heart =
        [
            Picture.Row("........"),
            Picture.Row(".##..##."),
            Picture.Row("########"),
            Picture.Row("########"),
            Picture.Row(".######."),
            Picture.Row("..####.."),
            Picture.Row("...##..."),
            Picture.Row("........"),
        ];
        var sum = 0;
        foreach (var row in heart) sum += row;
        Console.WriteLine(sum);                         // 822
        Console.WriteLine(Probe.Sum(Picture.Row("#......#"), Picture.Row(".#....#."), (byte)Probe.Count));   // 198
        Console.WriteLine(Crc8.Sensirion(190, 239));    // 146
        Console.WriteLine(Crc8.Maxim(1, 2, 3));         // 216

        static class Probe
        {
            public static int Count = 3;
            public static string Pick() => Count > 2 ? "#.#.#.#." : ".#.#.#.#";
            public static string None() => Count > 100 ? "x" : null!;
            public static int Sum(params ReadOnlySpan<byte> values)
            {
                var s = 0;
                foreach (var v in values) s += v;
                return s;
            }
        }
        """;

    /// <summary>What <see cref="Probe"/> prints, on .NET and everywhere.</summary>
    private const string Printed = "102\r\n4\r\n9\r\n9\r\n6\r\n255\r\n0\r\n0\r\n170\r\n0\r\n822\r\n198\r\n146\r\n216\r\n";

    /// <summary>Two rows as literals, and the same program with their numbers.</summary>
    private const string Literals = """
        using System;
        using ChipSharp.Components;

        Console.WriteLine(Picture.Row(".##..##."));
        Console.WriteLine(Picture.Row("..#.."));
        """;

    private const string Numbers = """
        using System;
        using ChipSharp.Components;

        Console.WriteLine((byte)102);
        Console.WriteLine((byte)4);
        """;

    /// <summary>A static table of a picture's rows as literals, and the same table of numbers.</summary>
    private const string Table = """
        using System;
        using ChipSharp.Components;

        var sum = 0;
        foreach (var row in Pictures.Heart) sum += row;
        Console.WriteLine(sum);
        Console.WriteLine(Pictures.Heart[1]);

        static class Pictures
        {
            public static readonly byte[] Heart =
            {
                Picture.Row("........"),
                Picture.Row(".##..##."),
                Picture.Row("########"),
                Picture.Row("########"),
                Picture.Row(".######."),
                Picture.Row("..####.."),
                Picture.Row("...##..."),
                Picture.Row("........"),
            };
        }
        """;

    private const string TableOfNumbers = """
        using System;
        using ChipSharp.Components;

        var sum = 0;
        foreach (var row in Pictures.Heart) sum += row;
        Console.WriteLine(sum);
        Console.WriteLine(Pictures.Heart[1]);

        static class Pictures
        {
            public static readonly byte[] Heart = { 0, 102, 255, 255, 126, 60, 24, 0 };
        }
        """;

    [HostTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task The_probe_prints_on_the_PC_what_it_prints_on_dotnet(string target)
    {
        var folder = Path.Combine(_scratch, target);
        var dotnet = await NamesPrograms.RunOnDotnetAsync(Probe, "Pictures", Path.Combine(folder, "dotnet"));

        var run = await HostRun.RunAsync(Build(Probe, "Pictures", target, folder), [], folder);

        Assert.Equal(Printed, dotnet.Text);
        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(Printed, run.Text);
    }

    /// <summary>The interpreter (host-vm) runs the folded rows: they are numbers before its bytecode is made.</summary>
    [HostFact]
    public async Task The_interpreter_prints_the_rows_the_build_folded()
    {
        var folder = Path.Combine(_scratch, "host-vm");

        var run = await HostRun.RunAsync(Build(Literals, "Literals", "host-vm", folder), [], folder);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("102\r\n4\r\n", run.Text);
    }

    [SimulatorFact]
    public async Task The_probe_prints_on_the_Pico_what_it_prints_on_dotnet()
    {
        var run = await Rp2040Simulator.RunAsync(Build(Probe, "Pictures", "pico", Path.Combine(_scratch, "pico")), 1000);

        Assert.Equal(Printed, Encoding.UTF8.GetString(run.Uart0));
    }

    [AvrSimulatorFact]
    public async Task The_probe_prints_on_the_Uno_what_it_prints_on_dotnet()
    {
        var run = await AvrSimulator.RunAsync(Build(Probe, "Pictures", "uno", Path.Combine(_scratch, "uno")), 1000);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(Printed, Encoding.ASCII.GetString(run.Usart0));
    }

    /// <summary>
    /// The bytes themselves (params) on the Pico: Uart.Write given its bytes one by one sends them as the span form does,
    /// on UART0 with the console, and the checksums give their bytes.
    /// </summary>
    [SimulatorFact]
    public async Task On_the_Pico_the_bytes_given_one_by_one_go_out_as_a_span_does()
    {
        const string Params = """
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Uart.Open(0, tx: 0, rx: 1, baud: 115200);
            byte h = 72;
            Uart.Write(0, h, 105, 33, 13, 10);              // "Hi!" and a line end, the bytes themselves
            Uart.Write(0, "ok\r\n"u8);                       // a span, as before
            Console.WriteLine(Crc8.Sensirion(190, 239));
            Console.WriteLine(Crc8.Maxim(1, 2, 3));
            Console.WriteLine(Rc522.Bcc(1, 2, 4));
            Console.WriteLine(SdCard.Crc7(64, 0, 0, 0, 0));
            """;

        var run = await Rp2040Simulator.RunAsync(Build(Params, "Params", "pico", Path.Combine(_scratch, "params")), 1000);

        Assert.Equal("Hi!\r\nok\r\n146\r\n216\r\n7\r\n74\r\n", Encoding.UTF8.GetString(run.Uart0));
    }

    /// <summary>
    /// Picture.Row of literals is the numbers written by hand: the same image, byte for byte, and the rows' text is in
    /// neither; a static table of rows is the table of numbers, constant data as before.
    /// </summary>
    [PicoTheory]
    [InlineData("host")]
    [InlineData("pico")]
    [InlineData("uno")]
    public void Rows_as_literals_build_the_image_of_the_numbers_written_by_hand(string target) => SameImages(target);

    [SdccFact]
    public void Rows_as_literals_build_the_image_of_the_numbers_written_by_hand_on_the_STM8S103() => SameImages("stm8s103-board");

    private void SameImages(string target)
    {
        // one folder for both (a build names its folders in what it writes), one after the other
        var literals = Image(Build(Literals, "Rows", target, Path.Combine(_scratch, target, "rows")));
        var numbers = Image(Build(Numbers, "Rows", target, Path.Combine(_scratch, target, "rows")));
        Assert.Equal(numbers, literals);
        foreach (var text in (string[])[".##..##.", "..#.."])
        {
            Assert.True(literals.AsSpan().IndexOf(Encoding.ASCII.GetBytes(text)) < 0, $"\"{text}\" is in the image");
            Assert.True(literals.AsSpan().IndexOf(Encoding.Unicode.GetBytes(text)) < 0, $"\"{text}\" is in the image (UTF-16)");
        }

        if (target is "pico" or "uno")
        {
            var rows = Image(Build(Table, "Table", target, Path.Combine(_scratch, target, "table")));
            Assert.Equal(Image(Build(TableOfNumbers, "Table", target, Path.Combine(_scratch, target, "table"))), rows);
        }

        // a row at run time is read char by char: its text is in the image
        var runtime = Image(Build(Probe, "Pictures", target, Path.Combine(_scratch, target, "probe")));
        Assert.True(runtime.AsSpan().IndexOf(Encoding.ASCII.GetBytes("#.#.#.#.")) >= 0
            || runtime.AsSpan().IndexOf(Encoding.Unicode.GetBytes("#.#.#.#.")) >= 0, "the run-time row's text is not in the image");
    }

    /// <summary>
    /// The bytes of a build's output: an Intel HEX file's (the Uno's, the STM8S103's) its data records' bytes one after
    /// another, any other file's as they are.
    /// </summary>
    private static byte[] Image(string path)
    {
        if (!path.EndsWith(".hex", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".ihx", StringComparison.OrdinalIgnoreCase))
        {
            return File.ReadAllBytes(path);
        }

        var bytes = new List<byte>();
        foreach (var line in File.ReadAllLines(path).Where(line => line.StartsWith(':')))
        {
            var record = Convert.FromHexString(line.AsSpan(1).Trim());
            if (record[3] == 0)
            {
                bytes.AddRange(record.AsSpan(4, record[0]).ToArray());
            }
        }

        return [.. bytes];
    }

    /// <summary><paramref name="source"/> built for <paramref name="target"/> as chipsharp build builds it: its output's path.</summary>
    private static string Build(string source, string name, string target, string folder)
    {
        var dll = NamesPrograms.Write(source, name, folder);
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = target,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"),
        }).OutputPath;
    }
}
