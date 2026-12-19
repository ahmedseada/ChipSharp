using System.Text.RegularExpressions;
using ChipSharp.Frontend;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Runtime.Atmega328p;
using ChipSharp.Runtime.Atmega32u4;
using ChipSharp.Runtime.Attiny85;
using ChipSharp.Runtime.Avr;
using ChipSharp.Targets;
using ChipSharp.Tests.Analysis;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;
using static ChipSharp.Runtime.Avr.AvrRuntime;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The AVRs' bit streams (ChipSharp.Hardware.Bitstream, ChipSharp.Components' Ws2812Pin): a loop counted in the clock's
/// cycles (the AVR runtime's avr_bitstream.c and .S), on the PC: the loops' shapes at each board's clock, every time
/// inside the datasheet's table of the part each shape is for (the WS2812B-V5's and the SK6812's, the earlier
/// WS2812B's: Ws2812.cs cites them); ST for every port where it makes the same shapes as OUT, OUT for each port where
/// not; a loop for every clock from 8 to 20 MHz (the chips' "bitstream.clockHz") and none below 7; what each board's
/// runtime writes in its header; chipsharp check's refusal of a board at another clock and of a pin no loop drives.
/// The bits themselves, decoded from the simulated pin, are AvrBitstreamSimulatorTests'.
/// </summary>
public sealed class AvrBitstreamTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>
    /// The tables, [lowest, highest] in ns of a 0's high and low and a 1's high and low: the WS2812B-V5's ("Data Transfer
    /// Time"), the SK6812's (0.3, 0.9, 0.6, 0.6 us, each ± 0.15 us) and the earlier WS2812B's (0.4, 0.85, 0.8, 0.45 us,
    /// each ± 150 ns), as tools/rp2040-sim/devices/ws2812-pin.mjs holds them.
    /// </summary>
    private static readonly (string Name, double[][] Times)[] V5Tables =
    [
        ("WS2812B-V5", [[220, 380], [580, 1000], [580, 1000], [580, 1000]]),
        ("SK6812", [[150, 450], [750, 1050], [450, 750], [450, 750]]),
    ];

    private static readonly (string Name, double[][] Times)[] ClassicTables =
    [
        ("WS2812B before V5", [[250, 550], [700, 1000], [650, 950], [300, 600]]),
    ];

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>
    /// Each clock's loops: at 16 MHz ST (two cycles a write) makes what OUT would, so one loop serves every port; at 8 MHz
    /// a bit is 10 cycles, too few for ST's, so OUT, a loop for each port; a chip with one port (the ATtiny85) has OUT
    /// alone. Each shape's four times are inside each table of the parts it is for.
    /// </summary>
    [Theory]
    [InlineData(16_000_000, false, StoreSt, 5, 10, 20, 6, 13, 20)]
    [InlineData(16_000_000, true, StoreOut, 5, 10, 20, 6, 13, 20)]
    [InlineData(8_000_000, false, StoreOut, 2, 5, 10, 3, 6, 10)]
    [InlineData(8_000_000, true, StoreOut, 2, 5, 10, 3, 6, 10)]
    [InlineData(16_500_000, true, StoreOut, 5, 10, 20, 7, 13, 21)]
    public void Each_clocks_loops_have_every_time_inside_the_datasheets_tables(long clock, bool onePort, int store,
        int v5Zero, int v5One, int v5Bit, int classicZero, int classicOne, int classicBit)
    {
        var loops = BitstreamLoopsFor(clock, onePort);

        Assert.NotNull(loops);
        Assert.Equal(store, loops.Store);
        Assert.Equal([new BitstreamShape(v5Zero, v5One, v5Bit), new BitstreamShape(classicZero, classicOne, classicBit)],
            loops.Shapes);
        foreach (var (shape, tables) in new[] { (loops.Shapes[0], V5Tables), (loops.Shapes[1], ClassicTables) })
        {
            var (zh, zl, oh, ol) = shape.Nanoseconds(clock);
            double[] times = [zh, zl, oh, ol];
            foreach (var (name, table) in tables)
            {
                for (var i = 0; i < 4; i++)
                {
                    Assert.True(times[i] >= table[i][0] && times[i] <= table[i][1],
                        $"{clock} Hz: {shape}'s time {i} is {times[i]:0} ns, outside the {name}'s {table[i][0]} to {table[i][1]}");
                }
            }
        }
    }

    /// <summary>
    /// Every clock from 8 to 20 MHz (a quarter MHz apart, and the Digispark's 16.5) has both loops, each time within 150
    /// ns of Ws2812Pin's, on a chip of one port and of several: the range the chips' files give chipsharp check (the
    /// ATmega32U4's to its 16 MHz). Below some 7 MHz a bit of 9 cycles is too long and a shorter one too short: none.
    /// </summary>
    [Fact]
    public void Every_clock_of_the_chips_bitstream_range_has_both_loops_and_a_slower_one_none()
    {
        var clocks = Enumerable.Range(0, 49).Select(step => 8_000_000L + step * 250_000L).Append(16_500_000L);
        foreach (var clock in clocks)
        {
            foreach (var onePort in new[] { true, false })
            {
                var loops = BitstreamLoopsFor(clock, onePort);
                Assert.True(loops is not null, $"{clock} Hz has no loops");
                for (var i = 0; i < BitstreamTimings.Count; i++)
                {
                    var (_, zeroHigh, oneHigh, period) = BitstreamTimings[i];
                    Assert.InRange(loops.Shapes[i].Error(clock, zeroHigh, oneHigh, period), 0, BitstreamToleranceNanoseconds);
                }
            }
        }

        foreach (var clock in new[] { 1_000_000L, 2_000_000L, 4_000_000L, 6_000_000L })
        {
            Assert.Null(BitstreamLoopsFor(clock, onePort: true));
        }

        Assert.Equal([8_000_000L, 20_000_000L], ClockRange("atmega328p"));
        Assert.Equal([8_000_000L, 20_000_000L], ClockRange("attiny85"));
        Assert.Equal([8_000_000L, 16_000_000L], ClockRange("atmega32u4"));
    }

    /// <summary>
    /// What each board's runtime writes for its bit streams: the header (the chip, the board and its pins as the messages
    /// name them, the clock, the pin numbers, the store, the ports, the shapes in cycles and nanoseconds), the C file and
    /// the loops, which define the two functions of the hardware contract and the loops the C calls.
    /// </summary>
    [Theory]
    [InlineData("uno", "ATmega328P", "the Arduino Uno", "pins 0 to 19 (D0 to A5)", "16 MHz", 20, 2, "0x23 0x26 0x29",
        "5, 10, 20", "313 625 1250", "6, 13, 20", "375 813 1250")]
    [InlineData("nano", "ATmega328P", "the Arduino Nano", "pins 0 to 19 (D0 to A5)", "16 MHz", 20, 2, "0x23 0x26 0x29",
        "5, 10, 20", "313 625 1250", "6, 13, 20", "375 813 1250")]
    [InlineData("atmega328p-bare", "ATmega328P", "the ATmega328P at 8 MHz", "pins 0 to 19 (D0 to A5)", "8 MHz", 20, 1,
        "0x23 0x26 0x29", "2, 5, 10", "250 625 1250", "3, 6, 10", "375 750 1250")]
    [InlineData("promicro", "ATmega32U4", "the Pro Micro",
        "pins 0 to 10 (D0 to D10), 14 to 21 (D14 to A3) and 30 (TX LED)", "16 MHz", 31, 2, "0x23 0x26 0x29 0x2c 0x2f",
        "5, 10, 20", "313 625 1250", "6, 13, 20", "375 813 1250")]
    [InlineData("attiny85", "ATtiny85", "the ATtiny85", "pins 0 to 4 (PB0 to PB4)", "8 MHz", 5, 1, "0x36", "2, 5, 10",
        "250 625 1250", "3, 6, 10", "375 750 1250")]
    [InlineData("digispark", "ATtiny85", "the Digispark", "pins 0 to 4 (P0 to P4)", "16.5 MHz", 5, 1, "0x36", "5, 10, 20",
        "303 606 1212", "7, 13, 21", "424 788 1273")]
    public void Each_boards_runtime_writes_its_header_and_ships_the_C_and_the_loops(string board, string chip,
        string boardName, string pins, string clock, int pinCount, int store, string ports, string v5, string v5Ns,
        string classic, string classicNs)
    {
        var target = Shipped.Load(board);
        var files = (target.Runtime switch
        {
            "atmega328p" => new Atmega328pRuntime().Startup(target),
            "atmega32u4" => new Atmega32u4Runtime().Startup(target),
            _ => new Attiny85Runtime().Startup(target),
        }).Files;

        var header = Assert.Single(files, f => f.FileName == BitstreamChipFileName).Content;
        string? Define(string name) => Regex.Match(header, $@"^#define {name} (.+)$", RegexOptions.Multiline) is
            { Success: true } match ? match.Groups[1].Value : null;
        Assert.Equal($"\"{chip}\"", Define("AVR_BITSTREAM_CHIP"));
        Assert.Equal($"\"{boardName}\"", Define("AVR_BITSTREAM_BOARD"));
        Assert.Equal($"\"{pins}\"", Define("AVR_BITSTREAM_PINS"));
        Assert.Equal($"\"{clock}\"", Define("AVR_BITSTREAM_CLOCK"));
        Assert.Equal(pinCount.ToString(System.Globalization.CultureInfo.InvariantCulture), Define("AVR_BITSTREAM_PIN_COUNT"));
        Assert.Equal(store.ToString(System.Globalization.CultureInfo.InvariantCulture), Define("AVR_BITSTREAM_STORE"));
        var portList = ports.Split(' ');
        Assert.Equal(portList.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), Define("AVR_BITSTREAM_PORTS"));
        Assert.Equal(portList, portList.Select((_, i) => Define($"AVR_BITSTREAM_PORT{i}")));
        Assert.Equal(board is "attiny85" or "digispark" ? "chipsharp_pin_mask" : null, Define("AVR_BITSTREAM_PIN_MASK"));
        Assert.Equal(v5, Define("AVR_BITSTREAM_V5"));
        Assert.Equal(v5Ns, string.Join(' ', Define("AVR_BITSTREAM_V5_ZERO_NS"), Define("AVR_BITSTREAM_V5_ONE_NS"),
            Define("AVR_BITSTREAM_V5_BIT_NS")));
        Assert.Equal(classic, Define("AVR_BITSTREAM_CLASSIC"));
        Assert.Equal(classicNs, string.Join(' ', Define("AVR_BITSTREAM_CLASSIC_ZERO_NS"), Define("AVR_BITSTREAM_CLASSIC_ONE_NS"),
            Define("AVR_BITSTREAM_CLASSIC_BIT_NS")));
        var v5Text = v5Ns.Split(' ');
        var classicText = classicNs.Split(' ');
        Assert.Equal($"\"{v5Text[0]}, {v5Text[1]} and {v5Text[2]} ns or {classicText[0]}, {classicText[1]} and " +
            $"{classicText[2]} ns\"", Define("AVR_BITSTREAM_TIMES"));
        Assert.Null(Define("AVR_BITSTREAM_NONE"));

        var c = Assert.Single(files, f => f.FileName == BitstreamFileName).Content;
        Assert.Matches(@"\nvoid ChipSharp_Runtime_BitstreamOpen\(i32 pin, i32 zero_high, i32 one_high, i32 period, i32 reset\)", c);
        Assert.Matches(@"\nvoid ChipSharp_Runtime_BitstreamWrite\(i32 pin, const u8 \*data, i32 count\)", c);
        Assert.Contains("#include \"avr_bitstream_chip.h\"", c, StringComparison.Ordinal);
        var loops = Assert.Single(files, f => f.FileName == BitstreamLoopsFileName).Content;
        Assert.Contains("#include \"avr_bitstream_chip.h\"", loops, StringComparison.Ordinal);
        Assert.Contains("    LOOP avr_bitstream_v5_0, 0, 2, AVR_BITSTREAM_V5", loops, StringComparison.Ordinal);
        Assert.Contains("    LOOP avr_bitstream_classic_4, IO_OF(AVR_BITSTREAM_PORT4), 1, AVR_BITSTREAM_CLASSIC", loops,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The C keeps the C#'s tolerance and the loops' registers: 150 ns, and the loops change only the registers a call
    /// may (r18-r27, r30, r31; r0 and r1 not at all).
    /// </summary>
    [Fact]
    public void The_C_takes_the_same_tolerance_and_the_loops_change_only_what_a_call_may()
    {
        var c = Source(BitstreamFileName).Content;
        Assert.Contains($"#define TOLERANCE_NS {BitstreamToleranceNanoseconds}\n", c.ReplaceLineEndings("\n"), StringComparison.Ordinal);

        var loops = Source(BitstreamLoopsFileName).Content.ReplaceLineEndings("\n");
        var code = string.Join('\n', loops.Split('\n').Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)
            && !line.TrimStart().StartsWith('#')).Select(line => line.Split("//")[0]));
        var registers = Regex.Matches(code, @"\br(\d+)\b").Select(m => int.Parse(m.Groups[1].Value,
            System.Globalization.CultureInfo.InvariantCulture)).ToHashSet();
        Assert.Subset(new HashSet<int>([18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 30, 31]), registers);
    }

    /// <summary>
    /// At a clock no loop is made for, the header says so (and Bitstream.Open stops the program); chipsharp check refuses
    /// Bitstream first on a board whose "clockHz" is outside its chip's "bitstream.clockHz" (an ATtiny85 at 1 MHz),
    /// saying why, and takes it at the clocks inside.
    /// </summary>
    [Fact]
    public void A_board_at_a_clock_below_8_MHz_has_no_loop_and_check_refuses_it_there()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("tiny-1mhz", """{ "inherits": "attiny85", "clockHz": 1000000, "consoleTx": { "pin": 3, "baud": 9600 } }"""),
            ("tiny-20mhz", """{ "inherits": "attiny85", "clockHz": 20000000 }""")));
        var slow = targets.Load("tiny-1mhz");

        var header = BitstreamHeader(slow, "ATtiny85", 1_000_000, Attiny85Runtime.BitstreamPorts, Attiny85Runtime.PinCount,
            "chipsharp_pin_mask");
        Assert.Contains("\n#define AVR_BITSTREAM_NONE 1\n", header, StringComparison.Ordinal);
        Assert.Contains("\n#define AVR_BITSTREAM_CLOCK \"1 MHz\"\n", header, StringComparison.Ordinal);
        Assert.DoesNotContain("AVR_BITSTREAM_V5", header, StringComparison.Ordinal);

        var program = InterruptCheckTests.Load("""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    Span<byte> grb = stackalloc byte[3];
                    Bitstream.Open(1, 300, 625, 1250, 300_000);
                    Bitstream.Write(1, grb);
                }
            }
            """);
        var check = WholeProgramPass.Check(program, slow);
        Assert.False(check.IsSupported);
        Assert.Equal(2, check.Problems.Count);
        Assert.All(check.Problems, problem => Assert.Contains(
            "ChipSharp.Hardware.Bitstream on the target 'tiny-1mhz' is a loop counted in the chip's clock cycles, made for " +
            "8 MHz to 20 MHz, and the target runs at 1 MHz (its \"clockHz\")", problem.Line, StringComparison.Ordinal));
        Assert.Contains(check.Groups, group => group.Line.Contains("Run the chip at 8 MHz to 20 MHz", StringComparison.Ordinal));

        foreach (var board in new[] { "attiny85", "digispark", "uno", "atmega328p-bare", "promicro" })
        {
            var inside = WholeProgramPass.Check(program, Shipped.Load(board));
            Assert.True(inside.Problems.Count == 0, $"{board}: {string.Join("\n", inside.Problems)}");
        }

        Assert.Empty(WholeProgramPass.Check(program, targets.Load("tiny-20mhz")).Problems);
    }

    /// <summary>
    /// chipsharp check holds a constant pin of Bitstream.Open or Write to the board's "pinFunctions.bitstream": the Nano's
    /// A6 and A7 (analog inputs only, in no port) and the Pro Micro's pins off its headers are refused, its plain pins
    /// taken.
    /// </summary>
    [Fact]
    public void Check_refuses_a_pin_no_loop_drives()
    {
        var program = InterruptCheckTests.Load("""
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    Bitstream.Open(20, 300, 625, 1250, 300_000);
                    Bitstream.Open(13, 300, 625, 1250, 300_000);
                }
            }
            """);

        var nano = WholeProgramPass.Check(program, Shipped.Load("nano"));
        var line = Assert.Single(nano.Problems).Line;
        Assert.Contains("pin 20 (A6) cannot be a bit stream on the target 'nano'", line, StringComparison.Ordinal);

        // 20 is A2 there; 13 (PC7) is on none of its headers
        var promicro = WholeProgramPass.Check(program, Shipped.Load("promicro"));
        Assert.Contains("pin 13 (D13) cannot be a bit stream on the target 'promicro'", Assert.Single(promicro.Problems).Line,
            StringComparison.Ordinal);
    }

    /// <summary>The chip's "bitstream.clockHz": the clocks its bit streams are made for, lowest and highest.</summary>
    private static long[] ClockRange(string chip) =>
        [.. Shipped.Load(chip).Settings["bitstream"]!["clockHz"]!.AsArray().Select(value => value!.GetValue<long>())];
}
