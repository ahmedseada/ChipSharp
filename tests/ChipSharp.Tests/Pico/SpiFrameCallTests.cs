using System.Globalization;
using System.Text;
using ChipSharp.Hardware;
using ChipSharp.Tests.Avr;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// Spi.WriteFrames and Spi.TransferFrames, frames of 1 to 16 bits in one call: the library's Unpack gives back what Pack
/// packed, on .NET; on the simulated Pico and Uno both calls store in a serial RAM on the bus the bytes the frames' bits
/// make one after another, for counts on both sides of the 16 a call packs at a time, the spare bits last or first, and
/// TransferFrames reads them back as the frames, in place, the bits above a frame's size 0 and the spare bits dropped. Their
/// mistakes stop with their words before anything is sent, a bus that is not open says so even with no frames, constant
/// zeros bind as C# binds them, and an interrupt handler may call both.
/// </summary>
public sealed class SpiFrameCallTests : IDisposable
{
    private const string Size = "System.ArgumentOutOfRangeException: An SPI frame has 1 to 16 bits. (Parameter 'bits')";

    /// <summary>The counts of frames the runs send: none, one, both sides of 16 and of 32, and more than three sixteens.</summary>
    private static readonly int[] Counts = [0, 1, 15, 16, 17, 31, 32, 33, 50];

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    // --- Unpack

    [Fact]
    public void Unpack_on_NET_gives_back_the_frames_Pack_packed_for_every_size_and_count_with_the_spare_bits_last_or_first()
    {
        var random = new Random(23);
        for (var bits = 1; bits <= 16; bits++)
        {
            var mask = (1 << bits) - 1;
            for (var count = 0; count <= 16; count++)
            {
                var frames = Enumerable.Range(0, count).Select(_ => (ushort)random.Next(65_536)).ToArray();
                foreach (var spare in new[] { global::ChipSharp.Library.SpareBits.Last, global::ChipSharp.Library.SpareBits.First })
                {
                    // one byte more than they take: Unpack reads the byte after the frames' last
                    var bytes = new byte[2 * count + 1];
                    var length = global::ChipSharp.Library.SpiFrames.Pack(bits, frames, bytes, spare);
                    Assert.Equal((count * bits + 7) / 8, length);

                    var back = Enumerable.Repeat((ushort)65_535, count).ToArray();
                    global::ChipSharp.Library.SpiFrames.Unpack(bits, bytes, back, spare);

                    Assert.Equal(frames.Select(frame => (ushort)(frame & mask)), back);
                }
            }
        }
    }

    // --- both calls on a bus

    /// <summary>
    /// For every size and each count of <see cref="Counts"/>, four ways (WriteFrames with the spare bits last, as params, and
    /// first; TransferFrames with them last and first) into a 23LC1024 filled with 238 beforehand: a line for each size with a
    /// hash of the bytes it kept, a byte past the frames' with them, and a hash of the frames TransferFrames reads back from
    /// it, in place, from a span of 65535s.
    /// </summary>
    private static string Calls(string open, int cs) => $$"""
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            const int Cs = {{cs}};
            static readonly int[] Counts = { {{string.Join(", ", Counts)}} };

            static void Main()
            {
                {{open}}
                Pin.Output(Cs);
                Pin.Write(Cs, true);
                Span<ushort> frames = stackalloc ushort[50];
                Span<ushort> got = stackalloc ushort[50];
                Span<byte> kept = stackalloc byte[101];
                var seed = 5u;
                for (var bits = 1; bits <= 16; bits++)
                {
                    var bytesHash = 17;
                    var framesHash = 19;
                    foreach (var count in Counts)
                    {
                        for (var way = 0; way < 4; way++)
                        {
                            for (var i = 0; i < count; i++)
                            {
                                seed = seed * 1103515245u + 12345u;
                                frames[i] = (ushort)(seed >> 12);
                            }

                            var spare = (way & 1) == 0 ? SpareBits.Last : SpareBits.First;
                            var length = (count * bits + 7) / 8 + 1;
                            kept.Fill(238);
                            Begin(2);                                            // WRITE
                            Spi.Write(0, kept[..length]);
                            Pin.Write(Cs, true);

                            Begin(2);
                            if (way == 0)
                            {
                                Spi.WriteFrames(0, bits, frames[..count]);
                            }
                            else if (way == 1)
                            {
                                Spi.WriteFrames(0, bits, frames[..count], SpareBits.First);
                            }
                            else
                            {
                                Spi.TransferFrames(0, bits, frames[..count], got[..count], spare);
                            }

                            Pin.Write(Cs, true);

                            Begin(3);                                            // READ
                            Spi.Read(0, kept[..length]);
                            Pin.Write(Cs, true);
                            foreach (var b in kept[..length])
                            {
                                bytesHash = bytesHash * 31 + b;
                            }

                            got.Fill(65535);
                            Begin(3);
                            Spi.TransferFrames(0, bits, got[..count], got[..count], spare);
                            Pin.Write(Cs, true);
                            foreach (var frame in got[..count])
                            {
                                framesHash = framesHash * 37 + frame;
                            }
                        }
                    }

                    Console.WriteLine($"{bits} {bytesHash} {framesHash}");
                }

                Console.WriteLine("end");
            }

            static void Begin(byte command)
            {
                Pin.Write(Cs, false);
                Spi.Write(0, command, 0, 0, 0);
            }
        }
        """;

    /// <summary>The lines <see cref="Calls"/> prints, as the frames' bits one after another give them (see <see cref="Bits"/>).</summary>
    private static List<string> Expected()
    {
        var lines = new List<string>();
        var seed = 5u;
        for (var bits = 1; bits <= 16; bits++)
        {
            var (bytesHash, framesHash) = (17, 19);
            foreach (var count in Counts)
            {
                for (var way = 0; way < 4; way++)
                {
                    var frames = new ushort[count];
                    for (var i = 0; i < count; i++)
                    {
                        seed = seed * 1103515245u + 12345u;
                        frames[i] = (ushort)(seed >> 12);
                    }

                    var spare = (way & 1) == 0 ? SpareBits.Last : SpareBits.First;
                    foreach (var b in Bits(bits, frames, spare).Append((byte)238))
                    {
                        bytesHash = unchecked(bytesHash * 31 + b);
                    }

                    foreach (var frame in frames)
                    {
                        framesHash = unchecked(framesHash * 37 + (frame & ((1 << bits) - 1)));
                    }
                }
            }

            lines.Add(string.Create(CultureInfo.InvariantCulture, $"{bits} {bytesHash} {framesHash}"));
        }

        lines.Add("end");
        return lines;
    }

    [SimulatorFact]
    public async Task On_the_Pico_both_calls_store_the_frames_bits_one_after_another_and_TransferFrames_reads_them_back()
    {
        var program = await ChipBuilds.CliBuildAsync(Calls("Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 10_000_000, mode: 0);", 17),
            "Calls", "pico", _scratch);

        var run = await Rp2040Simulator.RunAsync(program, 3_000, "--spi", "0=23lc1024@17");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(Expected(), Lines(run.Uart0));
    }

    [SimulatorFact]
    [RunsLong]
    public async Task On_the_Uno_both_calls_store_the_frames_bits_one_after_another_and_TransferFrames_reads_them_back()
    {
        var program = await ChipBuilds.CliBuildAsync(Calls("Spi.Open(0, sck: 13, tx: 11, rx: 12, frequency: 8_000_000, mode: 0);", 10),
            "UnoCalls", "uno", _scratch, ".hex");

        var run = await AvrSimulator.RunAsync(program, 20_000, "--spi", "0=23lc1024@D10");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(Expected(), Lines(run.Usart0));
    }

    // --- mistakes

    [SimulatorFact]
    public async Task Two_lengths_and_a_size_of_0_or_17_known_only_at_run_time_stop_with_their_words_and_send_nothing()
    {
        var program = PicoBuild.Build("""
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
                    for (var which = 0; which < 9; which++)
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
                }

                static void Do(int which)
                {
                    Span<ushort> three = stackalloc ushort[3];
                    Span<ushort> two = stackalloc ushort[2];
                    three.Fill(65535);
                    switch (which)
                    {
                        case 0: Spi.WriteFrames(0, s_bits, 1, 2); break;
                        case 1: Spi.WriteFrames(0, s_bits - 17, 1, 2); break;
                        case 2: Spi.WriteFrames(0, s_bits, [1], SpareBits.First); break;
                        case 3: Spi.TransferFrames(0, s_bits, three, three); break;
                        case 4: Spi.TransferFrames(0, s_bits - 17, three, three, SpareBits.First); break;
                        case 5: Spi.TransferFrames(0, 8, three, two); break;
                        case 6: Spi.TransferFrames(0, 8, two, three); break;
                        case 7: Spi.WriteFrames(0, s_bits); break;                              // no frames: the size still counts
                        default: Spi.TransferFrames(0, s_bits - 17, default, default); break;
                    }
                }
            }
            """, "FrameMistakes", _scratch);

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 200, "--spi", "0=23lc1024@17");

        Assert.True(run.ExitCode == 0, run.ToString());
        const string Lengths = "System.ArgumentException: Spi.TransferFrames receives a frame for each frame it sends: write and read " +
            "must be as long as each other. (Parameter 'read')";
        Assert.Equal(
        [
            "0: " + Size, "Actual value was 17.", "1: " + Size, "Actual value was 0.", "2: " + Size, "Actual value was 17.",
            "3: " + Size, "Actual value was 17.", "4: " + Size, "Actual value was 0.", "5: " + Lengths, "6: " + Lengths,
            "7: " + Size, "Actual value was 17.", "8: " + Size, "Actual value was 0.",
            "kept 1 2 3 4",
        ], Lines(run.Uart0));
    }

    [SimulatorTheory]
    [InlineData("Spi.WriteFrames(1, 9);")]
    [InlineData("Spi.WriteFrames(1, 12, default, SpareBits.First);")]
    [InlineData("Spi.TransferFrames(1, 9, default, default);")]
    public async Task No_frames_on_a_bus_that_is_not_open_stop_with_that_buses_message(string call)
    {
        var program = PicoBuild.Build($"""
            using System;
            using ChipSharp.Hardware;

            Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 1_000_000, mode: 0);
            Console.WriteLine("open");
            {call}
            Console.WriteLine("sent");
            """, "NotOpen", _scratch);

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 200);

        Assert.Equal(3, run.ExitCode);
        Assert.Contains("the program hit a breakpoint", run.Stopped);
        Assert.Equal("open\r\nUnhandled exception. System.InvalidOperationException: SPI1 is not open: call Spi.Open(1, sck, tx, " +
            "rx, frequency, mode) first.\r\n", Encoding.UTF8.GetString(run.Uart0));
    }

    // --- binding, and a handler

    [SimulatorFact]
    public async Task Constant_zeros_bind_as_CSharp_binds_them_frames_after_the_size_and_a_spare_after_a_span()
    {
        var program = PicoBuild.Build("""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 1_000_000, mode: 0);
                    Pin.Output(17);
                    Pin.Write(17, true);
                    Span<byte> kept = stackalloc byte[4];
                    for (var which = 0; which < 4; which++)
                    {
                        Pin.Write(17, false);
                        Spi.Write(0, 2, 0, 0, 0, 238, 238, 238, 238);
                        Pin.Write(17, true);
                        Pin.Write(17, false);
                        Spi.Write(0, 2, 0, 0, 0);
                        switch (which)
                        {
                            case 0: Spi.WriteFrames(0, 12, 0, 0); break;             // two frames of 0
                            case 1: Spi.WriteFrames(0, 12, [7], 0); break;           // one frame of 7, spare bits 0: Last
                            case 2: Spi.WriteFrames(0, 4, 0); break;                 // one frame of 4 bits
                            default: Spi.WriteFrames(0, 12, [7], (SpareBits)1); break;
                        }

                        Pin.Write(17, true);
                        Pin.Write(17, false);
                        Spi.Write(0, 3, 0, 0, 0);
                        Spi.Read(0, kept);
                        Pin.Write(17, true);
                        Console.WriteLine($"{which}: {kept[0]} {kept[1]} {kept[2]} {kept[3]}");
                    }
                }
            }
            """, "Zeros", _scratch);

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 200, "--spi", "0=23lc1024@17");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["0: 0 0 0 238", "1: 0 112 238 238", "2: 0 238 238 238", "3: 0 7 238 238"], Lines(run.Uart0));
    }

    [SimulatorFact]
    public async Task An_interrupt_handler_may_call_both()
    {
        var program = PicoBuild.Build("""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static volatile int s_state;
                static volatile int s_first, s_second, s_third;

                static void Main()
                {
                    Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 1_000_000, mode: 0);
                    Pin.Output(17);
                    Pin.Write(17, true);
                    Timing.EveryMilliseconds(2);
                    s_state = 1;
                    while (s_state != 2)
                    {
                    }

                    Console.WriteLine($"{s_first} {s_second} {s_third}");
                }

                [Interrupt(Event.Timer)]
                static void Tick()
                {
                    if (s_state != 1)
                    {
                        return;
                    }

                    Pin.Write(17, false);
                    Spi.Write(0, 2, 0, 0, 0);
                    Spi.WriteFrames(0, 12, 1001, 2002, 3003);
                    Pin.Write(17, true);
                    Span<ushort> got = stackalloc ushort[3];
                    Pin.Write(17, false);
                    Spi.Write(0, 3, 0, 0, 0);
                    Spi.TransferFrames(0, 12, got, got);
                    Pin.Write(17, true);
                    s_first = got[0];
                    s_second = got[1];
                    s_third = got[2];
                    s_state = 2;
                }
            }
            """, "Handler", _scratch);

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 200, "--spi", "0=23lc1024@17");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["1001 2002 3003"], Lines(run.Uart0));
    }

    /// <summary>The bits of the frames as text, filled up to whole bytes at their end or their beginning.</summary>
    private static byte[] Bits(int bits, ushort[] frames, SpareBits spare)
    {
        var text = string.Concat(frames.Select(frame => Convert.ToString(frame & ((1 << bits) - 1), 2).PadLeft(bits, '0')));
        var whole = (text.Length + 7) / 8 * 8;
        text = spare == SpareBits.First ? text.PadLeft(whole, '0') : text.PadRight(whole, '0');
        return [.. Enumerable.Range(0, whole / 8).Select(i => Convert.ToByte(text.Substring(8 * i, 8), 2))];
    }

    private static List<string> Lines(byte[] console) =>
        [.. Encoding.ASCII.GetString(console).Split("\r\n", StringSplitOptions.RemoveEmptyEntries).SelectMany(line => line.Split('\n'))];
}
