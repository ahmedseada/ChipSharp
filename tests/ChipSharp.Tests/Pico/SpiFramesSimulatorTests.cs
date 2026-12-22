using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Hardware;
using ChipSharp.Tests.Avr;
using ChipSharp.Tests.Host;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// SPI frames of 1 to 16 bits (SpiFrames) and the TFTs on three wires over them (Tft3Wire). Pack puts each size's frames in
/// bytes as bits written one after another would be, with the spare bits last or first and in the frames' own memory too, on
/// .NET and in a program (the PC's native code and the interpreter). On the simulated Pico and Uno a SpiFrames with a small
/// buffer sends the same bytes, which a memory chip on the bus keeps, and its mistakes stop with their words before anything
/// is sent. And a Tft3Wire draws the same picture as a Tft on the models of the three chips, each frame that is not whole at
/// the end of a select dropped.
/// </summary>
public sealed partial class SpiFramesSimulatorTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    // --- Pack

    [Fact]
    public void Pack_on_NET_gives_the_bits_one_after_another_in_every_size_with_the_spare_ones_last_or_first()
    {
        var random = new Random(9);
        for (var bits = 1; bits <= 16; bits++)
        {
            for (var count = 0; count < 40; count++)
            {
                var frames = Enumerable.Range(0, count).Select(_ => (ushort)random.Next(65_536)).ToArray();
                foreach (var spare in new[] { SpareBits.Last, SpareBits.First })
                {
                    var expected = Bits(bits, frames, spare);
                    var bytes = new byte[expected.Length + 2];
                    bytes.AsSpan().Fill(0xEE);

                    Assert.Equal(expected.Length, SpiFrames.Pack(bits, frames, bytes, spare));

                    Assert.Equal([.. expected, 0xEE, 0xEE], bytes);

                    // in the frames' own memory
                    var own = frames.ToArray();
                    var memory = System.Runtime.InteropServices.MemoryMarshal.AsBytes(own.AsSpan());
                    Assert.Equal(expected.Length, SpiFrames.Pack(bits, own, memory, spare));
                    Assert.Equal(expected, memory[..expected.Length].ToArray());
                }
            }
        }
    }

    [HostTheory]
    [InlineData("host")]
    [InlineData("host-vm")]
    public async Task Pack_in_a_program_gives_what_it_gives_on_NET(string target)
    {
        var program = await ChipBuilds.CliBuildAsync("""
            using System;
            using ChipSharp.Hardware;

            Span<ushort> frames = stackalloc ushort[20];
            Span<byte> bytes = stackalloc byte[40];
            var seed = 7u;
            for (var bits = 1; bits <= 16; bits++)
            {
                for (var count = 0; count <= 20; count += 3)
                {
                    for (var i = 0; i < count; i++)
                    {
                        seed = seed * 1103515245u + 12345u;
                        frames[i] = (ushort)(seed >> 12);
                    }

                    Print(bytes[..SpiFrames.Pack(bits, frames[..count], bytes)]);
                    Print(bytes[..SpiFrames.Pack(bits, frames[..count], bytes, SpareBits.First)]);
                }
            }

            static void Print(Span<byte> bytes)
            {
                var sum = 17;
                foreach (var b in bytes)
                {
                    sum = sum * 31 + b;
                }

                Console.WriteLine(sum);
            }
            """, "Pack" + target.Replace("-", ""), target, _scratch, ".exe");
        var expected = new List<string>();
        var seed = 7u;
        for (var bits = 1; bits <= 16; bits++)
        {
            for (var count = 0; count <= 20; count += 3)
            {
                var frames = new ushort[count];
                for (var i = 0; i < count; i++)
                {
                    seed = seed * 1103515245u + 12345u;
                    frames[i] = (ushort)(seed >> 12);
                }

                foreach (var spare in new[] { SpareBits.Last, SpareBits.First })
                {
                    expected.Add(Bits(bits, frames, spare).Aggregate(17, (sum, b) => sum * 31 + b).ToString(CultureInfo.InvariantCulture));
                }
            }
        }

        var run = await HostRun.RunAsync(program, [], _scratch);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(expected, run.Text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>The bits of the frames as text, filled up to whole bytes at their end or their beginning.</summary>
    private static byte[] Bits(int bits, ushort[] frames, SpareBits spare)
    {
        var text = string.Concat(frames.Select(frame => Convert.ToString(frame & ((1 << bits) - 1), 2).PadLeft(bits, '0')));
        var whole = (text.Length + 7) / 8 * 8;
        text = spare == SpareBits.First ? text.PadLeft(whole, '0') : text.PadRight(whole, '0');
        return [.. Enumerable.Range(0, whole / 8).Select(i => Convert.ToByte(text.Substring(8 * i, 8), 2))];
    }

    // --- on a bus

    /// <summary>
    /// Every size in buffers of 3 to 11 bytes, some frames alone and the rest together, into a serial RAM on the bus: what it
    /// kept is Pack's bytes, and the byte behind them as it was.
    /// </summary>
    private static string Stream(string open, int cs) => $$"""
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            const int Cs = {{cs}};

            static void Main()
            {
                {{open}}
                Pin.Output(Cs);
                Pin.Write(Cs, true);
                Span<ushort> frames = stackalloc ushort[14];
                Span<byte> bytes = stackalloc byte[29];
                Span<byte> kept = stackalloc byte[29];
                Span<byte> buffer = stackalloc byte[11];
                var seed = 99u;
                var (runs, different) = (0, 0);
                for (var bits = 1; bits <= 16; bits++)
                {
                    for (var size = 3; size <= 11; size += size < 5 ? 1 : 6)
                    {
                        for (var count = 0; count <= 14; count += 1 + count / 3)
                        {
                            for (var i = 0; i < count; i++)
                            {
                                seed = seed * 1103515245u + 12345u;
                                frames[i] = (ushort)(seed >> 12);
                            }

                            var first = (runs & 1) != 0;
                            bytes.Fill(238);
                            Begin(2);                                            // WRITE
                            Spi.Write(0, bytes);
                            Pin.Write(Cs, true);

                            Begin(2);
                            var sender = first ? new SpiFrames(0, bits, buffer[..size], SpareBits.First, count) : new SpiFrames(0, bits, buffer[..size]);
                            var alone = count / 2;
                            for (var i = 0; i < alone; i++)
                            {
                                sender.Write(frames[i]);
                            }

                            sender.Write(frames[alone..count]);
                            sender.End();
                            Pin.Write(Cs, true);

                            Begin(3);                                            // READ
                            Spi.Read(0, kept);
                            Pin.Write(Cs, true);
                            SpiFrames.Pack(bits, frames[..count], bytes, first ? SpareBits.First : SpareBits.Last);
                            runs++;
                            different += kept.SequenceEqual(bytes) ? 0 : 1;
                        }
                    }
                }

                Console.WriteLine($"{runs} runs, {different} different");
                while (true)
                {
                }
            }

            static void Begin(byte command)
            {
                Pin.Write(Cs, false);
                Spi.Write(0, command, 0, 0, 0);
            }
        }
        """;

    [SimulatorFact]
    public async Task A_SpiFrames_with_a_small_buffer_sends_what_Pack_gives_on_the_Pico()
    {
        var program = await ChipBuilds.CliBuildAsync(Stream("Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 10_000_000, mode: 0);", 17), "Stream",
            "pico", _scratch);

        var run = await Rp2040Simulator.RunAsync(program, 600, "--spi", "0=23lc1024@17");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("512 runs, 0 different", Encoding.ASCII.GetString(run.Uart0).Trim());
    }

    [SimulatorFact]
    public async Task A_SpiFrames_with_a_small_buffer_sends_what_Pack_gives_on_the_Uno()
    {
        var program = await ChipBuilds.CliBuildAsync(Stream("Spi.Open(0, sck: 13, tx: 11, rx: 12, frequency: 8_000_000, mode: 0);", 10), "UnoStream",
            "uno", _scratch, ".hex");

        var run = await AvrSimulator.RunAsync(program, 2_500, "--spi", "0=23lc1024@D10");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("512 runs, 0 different", Encoding.ASCII.GetString(run.Usart0).Trim());
    }

    [SimulatorFact]
    public async Task A_wrong_size_count_or_buffer_stops_with_its_words_and_one_frame_too_many_sends_nothing()
    {
        var program = await ChipBuilds.CliBuildAsync("""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static int s_bits = 17;

                static void Main()
                {
                    Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 1_000_000, mode: 0);
                    Pin.Output(17);
                    Pin.Write(17, true);
                    Span<byte> kept = stackalloc byte[4];
                    Pin.Write(17, false);
                    Spi.Write(0, 2, 0, 0, 0, 1, 2, 3, 4);
                    Pin.Write(17, true);
                    for (var which = 0; which < 8; which++)
                    {
                        Pin.Write(17, false);
                        Spi.Write(0, 2, 0, 0, 0);
                        try
                        {
                            Do(which);
                            Console.WriteLine($"{which}: done");
                        }
                        catch (Exception e)
                        {
                            Console.WriteLine($"{which}: {e.GetType()}: {e.Message}");
                        }

                        Pin.Write(17, true);
                    }

                    Pin.Write(17, false);
                    Spi.Write(0, 3, 0, 0, 0);
                    Spi.Read(0, kept);
                    Pin.Write(17, true);
                    Console.WriteLine($"kept {kept[0]} {kept[1]} {kept[2]} {kept[3]}");
                    while (true)
                    {
                    }
                }

                static void Do(int which)
                {
                    Span<byte> buffer = stackalloc byte[8];
                    switch (which)
                    {
                        case 0: new SpiFrames(0, s_bits, buffer).Write(1); break;
                        case 1: new SpiFrames(0, s_bits - 17, buffer).Write(1); break;
                        case 2: SpiFrames.Pack(s_bits, default, buffer); break;
                        case 3: new SpiFrames(0, 9, buffer[..2]).Write(1); break;
                        case 4: new SpiFrames(0, 9, buffer, SpareBits.First, s_bits - 18).Write(1); break;
                        case 5:                                                 // four at once where three were announced
                            var many = new SpiFrames(0, 12, buffer, SpareBits.First, 3);
                            many.Write(1, 2, 3, 4);
                            break;
                        case 6:                                                 // a third after two
                            var third = new SpiFrames(0, 12, buffer, SpareBits.First, 2);
                            third.Write(1);
                            third.Write(2);
                            third.Write(3);
                            break;
                        default:
                            var few = new SpiFrames(0, 12, buffer, SpareBits.First, 3);
                            few.Write(1);
                            few.Write(2);
                            few.End();
                            break;
                    }
                }
            }
            """, "Mistakes", "pico", _scratch);

        var run = await Rp2040Simulator.RunAsync(program, 200, "--spi", "0=23lc1024@17");

        Assert.True(run.ExitCode == 0, run.ToString());
        const string Size = "System.ArgumentOutOfRangeException: An SPI frame has 1 to 16 bits. (Parameter 'bits')";
        const string TooMany = "System.InvalidOperationException: More SPI frames were written than the number given: this Write sent none.";
        Assert.Equal(
        [
            "0: " + Size, "Actual value was 17.", "1: " + Size, "Actual value was 0.", "2: " + Size, "Actual value was 17.",
            "3: System.ArgumentException: SpiFrames needs a buffer of 3 bytes or more. (Parameter 'buffer')",
            "4: System.ArgumentOutOfRangeException: The number of SPI frames is 0 or more. (Parameter 'frames')", "Actual value was -1.",
            "5: " + TooMany, "6: " + TooMany,
            "7: System.InvalidOperationException: Fewer SPI frames were written than the number given: the last were not sent.",
            "kept 1 2 3 4",
        ], Encoding.ASCII.GetString(run.Uart0).Split("\r\n", StringSplitOptions.RemoveEmptyEntries).SelectMany(line => line.Split('\n')));
    }

    // --- a TFT on three wires

    /// <summary>One picture of every member: filled, rectangles and lines cut at the edges, pixels, text and numbers in three sizes.</summary>
    private static string Picture(string open, string make) => $$"""
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        {{open}}
        var tft = {{make}};
        tft.Open();
        tft.Fill(Color.Navy);
        tft.Rect(0, 0, 3, 3, Color.White);
        tft.Rect(tft.Width - 5, 0, 20, 7, Color.Red);
        tft.Rect(-3, tft.Height - 9, 16, 20, Color.Green);
        for (var n = 1; n <= 40; n++)
        {
            tft.Rect(4, 4 + n, n, 1, Color.Yellow);                              // 1 to 40 pixels: 1 to 7 spare bits
        }

        tft.Rect(1_000, 1_000, 5, 5, Color.Red);
        tft.Line(0, 60, tft.Width - 1, tft.Height - 1, Color.Orange);
        tft.Line(tft.Width + 10, 50, 40, 70, Color.Cyan);
        tft.Pixel(tft.Width - 1, tft.Height - 1, Color.White);
        tft.Pixel(-1, 0, Color.White);
        tft.Write(46, 8, "A9", Color.White, Color.Black, 1);
        tft.Write(46, 20, "A9", Color.White, Color.Black, 3);
        tft.Write(2, 48, -1234567, Color.Green, Color.Black);
        tft.Write(tft.Width - 20, 80, "cut", Color.Red, Color.White, 1);
        while (true)
        {
        }
        """;

    /// <summary>The panels: the name in the simulator, the panel, and the rotation (each once; the ST7735s' glasses begin at different places in their memory).</summary>
    [SimulatorTheory]
    [InlineData("ili9341", "Ili9341", 1)]
    [InlineData("st7789-square", "St7789Square", 2)]
    [InlineData("st7735-green", "St7735Green", 0)]
    [InlineData("st7735-mini-plugin", "St7735MiniPlugin", 3)]
    [RunsLong]
    public async Task A_Tft3Wire_draws_a_Tfts_picture_on_the_Pico(string model, string panel, int rotation)
    {
        const string Open = "Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 10_000_000, mode: 0);";
        var four = await BuildAsync(Picture(Open, $"new Tft(bus: 0, cs: 17, dc: 20, reset: 21, panel: TftPanel.{panel}, rotation: {rotation})"), "Four");
        var three = await BuildAsync(Picture(Open, $"new Tft3Wire(bus: 0, cs: 17, reset: 21, panel: TftPanel.{panel}, rotation: {rotation})"), "Three");
        var (fourPng, threePng) = (Path.Combine(_scratch, "four.png"), Path.Combine(_scratch, "three.png"));

        var withDc = await Rp2040Simulator.RunAsync(four, 1_300, "--spi", $"0={model}@17,20,21={fourPng}");
        var without = await Rp2040Simulator.RunAsync(three, 1_300, "--spi", $"0={model}-3wire@17,21={threePng}");

        Assert.True(withDc.ExitCode == 0, withDc.ToString());
        Assert.True(without.ExitCode == 0, without.ToString());
        var picture = File.ReadAllBytes(fourPng);
        Assert.True(picture.Length > 500, $"a picture of {picture.Length} bytes");
        Assert.Equal(picture, File.ReadAllBytes(threePng));
        var frames = Dropped().Match(without.Output);
        Assert.True(frames.Success, without.Output);
        Assert.InRange(int.Parse(frames.Groups[1].Value, CultureInfo.InvariantCulture), 10_000, 400_000);
        Assert.True(int.Parse(frames.Groups[2].Value, CultureInfo.InvariantCulture) > 40, frames.Value);   // the padding, 0 to 7 bits a select
        Assert.DoesNotContain("3-wire", withDc.Output);
    }

    [SimulatorFact]
    [RunsLong]
    public async Task A_Tft3Wire_draws_a_Tfts_picture_on_the_Uno_too()
    {
        const string Open = "Spi.Open(0, sck: 13, tx: 11, rx: -1, frequency: 8_000_000, mode: 0);";
        var four = await BuildAsync(Picture(Open, "new Tft(bus: 0, cs: 10, dc: 9, reset: 8, panel: TftPanel.St7735Green, rotation: 1)"), "UnoFour", "uno");
        var three = await BuildAsync(Picture(Open, "new Tft3Wire(bus: 0, cs: 10, reset: 8, panel: TftPanel.St7735Green, rotation: 1)"), "UnoThree", "uno");
        var (fourPng, threePng) = (Path.Combine(_scratch, "four.png"), Path.Combine(_scratch, "three.png"));

        var withDc = await AvrSimulator.RunAsync(four, 2_000, "--spi", $"0=st7735-green@D10,D9,D8={fourPng}");
        var without = await AvrSimulator.RunAsync(three, 2_000, "--spi", $"0=st7735-green-3wire@D10,D8={threePng}");

        Assert.True(withDc.ExitCode == 0, withDc.ToString());
        Assert.True(without.ExitCode == 0, without.ToString());
        Assert.Equal(File.ReadAllBytes(fourPng), File.ReadAllBytes(threePng));
    }

    [SimulatorFact]
    public async Task A_Tft3Wire_without_a_chip_select_does_nothing()
    {
        var program = await BuildAsync("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 10_000_000, mode: 0);
            var none = new Tft3Wire(bus: 0, cs: -1);
            none.Open();
            none.Fill(Color.Red);
            none.Write(0, 0, "x", Color.White, Color.Black, 1);
            Tft3Wire nothing = default;
            nothing.Open();
            nothing.Rect(0, 0, 5, 5, Color.Red);
            Console.WriteLine($"{none.Width} x {none.Height}, {nothing.Width} x {nothing.Height}");
            while (true)
            {
            }
            """, "None");

        var run = await Rp2040Simulator.RunAsync(program, 50, "--spi", "0=ili9341-3wire@17,21");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("240 x 320, 0 x 0", Encoding.ASCII.GetString(run.Uart0).Trim());
        Assert.Contains("ILI9341 3-wire: 0 frames, 0 bits of unfinished frames dropped", run.Output);
    }

    private async Task<string> BuildAsync(string source, string name, string target = "pico")
    {
        Directory.CreateDirectory(_scratch);
        var dll = Path.Combine(_scratch, name + ".dll");
        await File.WriteAllBytesAsync(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], name));
        File.Copy(PicoBuild.ComponentsAssembly, Path.Combine(_scratch, "ChipSharp.Components.dll"), overwrite: true);
        File.Copy(PicoBuild.HardwareAssembly, Path.Combine(_scratch, "ChipSharp.Hardware.dll"), overwrite: true);
        return await ChipBuilds.CliBuildDllAsync(dll, name, target, _scratch, target == "uno" ? ".hex" : ".uf2");
    }

    [GeneratedRegex(@"3-wire: (\d+) frames, (\d+) bits of unfinished frames dropped")]
    private static partial Regex Dropped();
}
