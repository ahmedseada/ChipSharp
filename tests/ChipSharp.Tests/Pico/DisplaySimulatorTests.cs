using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Components;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// ChipSharp.Components' displays on the simulated Pico (no heap), end to end on what the simulators already have (no
/// model of a display): the SSD1306 and the SH1106 against the BMP280 model at 0x3C and 0x3D, which takes every byte
/// written to it, so the I2C bus's log shows the drivers' byte streams, set-up, windows and glyphs, write by write; the
/// TM1637's two-wire frames decoded from the pins' log (DIO falling and rising while CLK is high, DIO's level at each
/// rise of CLK); the MAX7219 and the ST7789 TFT with the 74HC595 model's latch on their chip select, so that its outputs
/// show the last byte of each transfer (the MAX7219's nearest chip's data, the TFT's last parameter or pixel byte), and
/// the pins' log shows their chip select (and the TFT's DC, low for each command byte only) around each transfer. What
/// each should send is worked out by the drivers' own public logic (<see cref="Ssd1306.Init"/>,
/// <see cref="Ssd1306.Window"/>, <see cref="Font5x7"/>, <see cref="Frame"/>, <see cref="Tm1637.Commands"/>,
/// <see cref="Max7219.Frame"/>, <see cref="Tft.InitTable"/>), which the PC tests check against the datasheets.
/// </summary>
public sealed partial class DisplaySimulatorTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private TargetDescription NoHeap => new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
        ("pico-no-heap", """{ "inherits": "pico", "capabilities": { "heap": false } }"""))).Load("pico-no-heap");

    [SimulatorFact]
    public async Task Ssd1306_and_Sh1106_send_their_set_up_windows_and_glyphs_byte_for_byte_on_the_bus()
    {
        var program = Build("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            I2c.Open(1, sda: 26, scl: 27, frequency: 400_000);
            var oled = new Ssd1306(1);
            Console.WriteLine(oled.Open());
            oled.Write(0, 0, "Hi");
            oled.Write(19, 1, 42);
            oled.Write(20, 2, "cut");               // only 'c' fits the row
            oled.Write(0, 8, "gone");               // no row 8: nothing sent
            oled.Line(3, "ok");                     // 21 chars and the 2 columns after them

            var small = new Ssd1306(1, 0x3D, height: 32, sh1106: true);
            Span<byte> frame = stackalloc byte[512];
            Frame.Line(frame, 128, 0, 0, 127, 31, true);
            Frame.Text(frame, 128, 2, 2, "Hi");
            Console.WriteLine($"{small.Open()} {small.Show(frame)} {new Ssd1306(1, 0x3E).Open()}");
            """, "Ssd1306Bus");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 1000, "--i2c", "1:0x3C=bmp280", "--i2c", "1:0x3D=bmp280");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("True\r\nTrue True False\r\n", Encoding.UTF8.GetString(run.Uart0));

        // the SSD1306: the set-up in one write, the memory cleared in one window of 8 pages (32 writes of 32 zeros), on;
        // then each text's window from its column to the row's end, and a write of 6 bytes for each glyph
        Span<byte> setup = stackalloc byte[Ssd1306.InitLength];
        List<string> wide = [Write(setup[..Ssd1306.Init(64, setup)]), Window(0, 127, 0, 7, false), .. Zeros(32), "write 00 af"];
        wide.AddRange([Window(0, 127, 0, 0, false), Glyph('H'), Glyph('i')]);
        wide.AddRange([Window(114, 127, 1, 1, false), Glyph('4'), Glyph('2')]);
        wide.AddRange([Window(120, 127, 2, 2, false), Glyph('c')]);
        wide.AddRange([Window(0, 127, 3, 3, false), Glyph('o'), Glyph('k'), .. Enumerable.Repeat(Glyph(' '), 19), "write 40 00 00"]);
        Assert.Equal([.. wide.Select(line => "I2C1 0x3c " + line)], After(run, "I2C1 0x3c"));

        // the SH1106, 128x32: the set-up for 32 rows; each page on its own (B0 + page, column 2), cleared, on; then the
        // picture Frame drew, a page at a time
        var picture = new byte[512];
        Frame.Line(picture, 128, 0, 0, 127, 31, true);
        Frame.Text(picture, 128, 2, 2, "Hi");
        List<string> narrow = [Write(setup[..Ssd1306.Init(32, setup)])];
        for (var page = 0; page < 4; page++)
        {
            narrow.AddRange([Window(0, 127, page, 3, true), .. Zeros(4)]);
        }

        narrow.Add("write 00 af");
        for (var page = 0; page < 4; page++)
        {
            narrow.Add(Window(0, 127, page, 3, true));
            for (var chunk = 0; chunk < 4; chunk++)
            {
                narrow.Add("write 40 " + Hex(picture.AsSpan(128 * page + 32 * chunk, 32)));
            }
        }

        Assert.Equal([.. narrow.Select(line => "I2C1 0x3d " + line)], After(run, "I2C1 0x3d"));
        Assert.Equal(["I2C1 0x3e write: no answer"], After(run, "I2C1 0x3e"));
    }

    [SimulatorFact]
    public async Task Tm1637_sends_its_three_frames_least_significant_bit_first_on_two_open_drain_pins()
    {
        var program = Build("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            var display = new Tm1637(clk: 2, dio: 3);
            var number = display.Number(42);
            var time = display.Time(12, 34);
            var dim = display.Brightness(2);
            var minus = display.Number(-5);
            Console.WriteLine($"{number} {time} {dim} {minus}");
            """, "Tm1637Pins");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 1000);

        Assert.True(run.ExitCode == 0, run.ToString());

        // no chip answers in the simulator: every method says false, and the frames go out all the same
        Assert.Equal("False False False False\r\n", Encoding.UTF8.GetString(run.Uart0));
        var frames = Tm1637Frames(run.Pins.Select(p => (p.Pin.ToString(CultureInfo.InvariantCulture), p.State)), "2", "3");
        Assert.Equal(Tm1637Expected(), frames);

        // the lines are only ever pulled low or let go to the pull-up: never driven high
        Assert.DoesNotContain(run.Pins, p => p.Pin is 2 or 3 && p.State == "high");
    }

    [SimulatorFact]
    public async Task Max7219_raises_load_after_each_chains_words_and_its_nearest_chip_gets_the_last_word()
    {
        var program = Build("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 1_000_000, mode: 0);
            var matrix = new Max7219(bus: 0, cs: 17, count: 2);
            matrix.Open();
            matrix.Row(0, 0, 0x81);                 // device 0, the nearest: its word goes last
            matrix.Row(1, 0, 0xFF);                 // device 1, the far one: the last word is a no-op
            matrix.Text("Hi");                      // 'H' on device 1, 'i' on device 0
            matrix.Number(-42);
            matrix.Brightness(3);
            Console.WriteLine(matrix.Count);
            """, "Max7219Spi");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 1000, "--spi", "0=74hc595@17");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("2\r\n", Encoding.UTF8.GetString(run.Uart0));
        Assert.Equal(["SPI0 mode 0, 992063 Hz"], After(run, "SPI0 mode"));

        var latched = Max7219Latched(count: 2);
        Assert.Equal([.. ShiftRegisterLines(latched).Select(line => "SPI0 " + line)], After(run, "SPI0 74HC595"));

        // LOAD (CS) made an output, high; then low and high around each of the transfers
        Assert.Equal(Enumerable.Repeat<string[]>(["low", "high"], latched.Count).SelectMany(x => x),
            run.Pins.Where(p => p.Pin == 17).Select(p => p.State).SkipWhile(state => state != "high").Skip(1));
    }

    [SimulatorFact]
    public async Task Tft_holds_DC_low_for_each_command_byte_only_and_ends_each_transfer_with_its_last_byte()
    {
        var program = Build("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 10_000_000, mode: 0);
            var tft = new Tft(bus: 0, cs: 17, dc: 20, reset: 21, panel: TftPanel.St7789);
            tft.Open();
            tft.Rect(236, 316, 10, 10, 0x1234);     // cut to the 4x4 in the corner
            tft.Pixel(5, 6, 0xF81F);
            tft.Write(0, 0, "A", Tft.White, 0x00AA);
            tft.Rect(240, 0, 5, 5, Tft.Red);        // off the screen: nothing sent
            Console.WriteLine($"{tft.Width} {tft.Height}");
            """, "TftSpi");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 1000, "--spi", "0=74hc595@17");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("240 320\r\n", Encoding.UTF8.GetString(run.Uart0));
        Assert.Equal(["SPI0 mode 0, 8928571 Hz"], After(run, "SPI0 mode"));

        var (pins, latched) = TftExpected(TftPanel.St7789, rotation: 0, cs: "17", dc: "20", reset: "21",
            drawings: 3, lastBytes: [0x34, 0x1F, 0xAA]);
        Assert.Equal(pins, TftPins(run.Pins.Select(p => (p.Pin.ToString(CultureInfo.InvariantCulture), p.State)), "17", "20", "21"));
        Assert.Equal([.. ShiftRegisterLines(latched).Select(line => "SPI0 " + line)], After(run, "SPI0 74HC595"));

        // the reset: low for at least 1 ms, then 120 ms before the first command
        var reset = run.Pins.Where(p => p.Pin == 21).TakeLast(2).ToList();
        Assert.Equal(["low", "high"], reset.Select(p => p.State));
        Assert.True(reset[1].Milliseconds - reset[0].Milliseconds >= 1, run.Output);
        Assert.True(run.Pins.First(p => p.Pin == 17 && p.Milliseconds > reset[1].Milliseconds).Milliseconds - reset[1].Milliseconds >= 120,
            run.Output);
    }

    /// <summary>
    /// The frames of a TM1637's two wires in <paramref name="changes"/> (each pin's state in order): a frame from DIO
    /// falling while CLK is high to DIO rising while CLK is high, its bits DIO's level at each rise of CLK, nine to a byte
    /// (eight least significant first, then the ACK clock), and the stop's own clock after them. A line is high when
    /// let go (an input, its pull-up) and low only when pulled low. The ACK bits must be 1 (no chip answered) and the
    /// stop's clock a 0: the frames' bytes.
    /// </summary>
    internal static List<string> Tm1637Frames(IEnumerable<(string Pin, string State)> changes, string clk, string dio)
    {
        var frames = new List<string>();
        List<bool>? bits = null;
        bool clkHigh = false, dioHigh = false;
        foreach (var (pin, state) in changes)
        {
            var high = state is not ("low" or "input pull-down");
            if (pin == clk)
            {
                if (high && !clkHigh && bits is not null)
                {
                    bits.Add(dioHigh);
                }

                clkHigh = high;
            }
            else if (pin == dio)
            {
                if (clkHigh && dioHigh && !high)
                {
                    bits = [];
                }
                else if (clkHigh && !dioHigh && high && bits is not null)
                {
                    Assert.Equal(1, bits.Count % 9);
                    Assert.False(bits[^1]);
                    var bytes = new List<string>();
                    for (var at = 0; at + 9 <= bits.Count; at += 9)
                    {
                        Assert.True(bits[at + 8]);
                        bytes.Add(Enumerable.Range(0, 8).Sum(i => bits[at + i] ? 1 << i : 0).ToString("x2", CultureInfo.InvariantCulture));
                    }

                    frames.Add(string.Join(' ', bytes));
                    bits = null;
                }

                dioHigh = high;
            }
        }

        return frames;
    }

    /// <summary>
    /// What the TM1637 test's program sends, from <see cref="Tm1637.Commands"/>: Number(42), Time(12, 34), Brightness(2),
    /// Number(-5), each update its three frames.
    /// </summary>
    internal static List<string> Tm1637Expected()
    {
        var frames = new List<string>();
        var segments = new byte[4];
        var bytes = new byte[9];
        void Update(byte[] digits, int control)
        {
            var count = Tm1637.Commands(digits, control, bytes);
            frames.AddRange([Hex(bytes.AsSpan(0, 1)), Hex(bytes.AsSpan(1, count - 2)), Hex(bytes.AsSpan(count - 1, 1))]);
        }

        Tm1637.Digits(42, false, segments);
        Update(segments, Tm1637.Control(7, true));
        Tm1637.Digits(12, 34, true, segments);
        Update(segments, Tm1637.Control(7, true));
        frames.Add(Hex([Tm1637.Control(2, true)]));
        Tm1637.Digits(-5, false, segments);
        Update(segments, Tm1637.Control(2, true));
        return frames;
    }

    /// <summary>
    /// The bytes the 74HC595's latch takes from the MAX7219 test's program, a chain of <paramref name="count"/>: the
    /// last byte of each transfer, the data of the word for device 0 (<see cref="Max7219.Frame"/>; 0 for a no-op).
    /// </summary>
    internal static List<int> Max7219Latched(int count)
    {
        var words = new byte[2 * count];
        var latched = new List<int>();
        void Send(int device, int register, int data)
        {
            Max7219.Frame(device, register, data, count, words);
            latched.Add(words[^1]);
        }

        // Open: test off, scan 7, no decoding, brightness 7, the 8 digits blank, on
        Send(Max7219.Every, 0x0F, 0);
        Send(Max7219.Every, 0x0B, 7);
        Send(Max7219.Every, 0x09, 0);
        Send(Max7219.Every, 0x0A, 7);
        for (var digit = 0; digit < 8; digit++)
        {
            Send(Max7219.Every, 1 + digit, 0);
        }

        Send(Max7219.Every, 0x0C, 1);
        Send(0, 1, Max7219.Bits(0x81, Max7219Layout.Fc16));
        Send(1, 1, Max7219.Bits(0xFF, Max7219Layout.Fc16));

        // "Hi": a row of each char a transfer, 'i' in the last word
        for (var row = 0; row < 8; row++)
        {
            latched.Add(Max7219.Bits(Max7219.Dots("Hi"[count - 1], row), Max7219Layout.Fc16));
        }

        // -42 on the 8 digits, the rightmost at position 0
        var digits = new byte[8];
        Tm1637.Digits(-42, false, digits);
        for (var position = 0; position < 8; position++)
        {
            Send(0, 1 + position, Max7219.Segments(digits[7 - position]));
        }

        Send(Max7219.Every, 0x0A, 3);
        return latched;
    }

    /// <summary>
    /// What a TFT's pins should do from its <see cref="Tft.Open"/> on (the end of the reset pulse), and what the 74HC595
    /// on its chip select takes: each command of its <see cref="Tft.InitTable"/> and MADCTL with chip select low around
    /// it and DC low for its command byte (the last byte its parameter, or the command); then <paramref name="drawings"/>
    /// drawings, each a window (CASET, RASET, RAMWR: three command bytes) and its pixels, the last byte of each
    /// <paramref name="lastBytes"/>.
    /// </summary>
    internal static (List<string> Pins, List<int> Latched) TftExpected(TftPanel panel, int rotation, string cs, string dc,
        string reset, int drawings, int[] lastBytes)
    {
        var pins = new List<string> { $"{reset} high" };
        var latched = new List<int>();
        var table = Tft.InitTable(panel);
        for (var at = 0; at < table.Length;)
        {
            var count = table[at + 1] & 0x7F;
            pins.AddRange([$"{cs} low", $"{dc} low", $"{dc} high", $"{cs} high"]);
            latched.Add(count == 0 ? table[at] : table[at + 1 + count]);
            at += 2 + count + ((table[at + 1] & 0x80) != 0 ? 1 : 0);
        }

        pins.AddRange([$"{cs} low", $"{dc} low", $"{dc} high", $"{cs} high"]);
        latched.Add(Tft.MemoryAccessFor(panel, rotation));
        for (var drawing = 0; drawing < drawings; drawing++)
        {
            pins.Add($"{cs} low");
            for (var command = 0; command < 3; command++)
            {
                pins.AddRange([$"{dc} low", $"{dc} high"]);
            }

            pins.Add($"{cs} high");
            latched.Add(lastBytes[drawing]);
        }

        return (pins, latched);
    }

    /// <summary>The changes of a TFT's chip select, DC and reset after the last time its reset went low.</summary>
    internal static List<string> TftPins(IEnumerable<(string Pin, string State)> changes, string cs, string dc, string reset)
    {
        var pins = changes.Where(p => p.Pin == cs || p.Pin == dc || p.Pin == reset).Select(p => $"{p.Pin} {p.State}").ToList();
        return pins[(pins.LastIndexOf($"{reset} low") + 1)..];
    }

    /// <summary>
    /// The lines the 74HC595 model prints for <paramref name="latched"/>, the bytes it latches one after another from 0:
    /// each output that changes, Q0 to Q7.
    /// </summary>
    internal static List<string> ShiftRegisterLines(IEnumerable<int> latched)
    {
        var lines = new List<string>();
        var outputs = 0;
        foreach (var value in latched)
        {
            for (var bit = 0; bit < 8; bit++)
            {
                if (((outputs ^ value) & (1 << bit)) != 0)
                {
                    lines.Add($"74HC595 Q{bit} {(((value >> bit) & 1) != 0 ? "high" : "low")}");
                }
            }

            outputs = value;
        }

        return lines;
    }

    /// <summary>The bus log's text for a write of <paramref name="bytes"/>.</summary>
    internal static string Write(ReadOnlySpan<byte> bytes) => "write " + Hex(bytes);

    /// <summary>The write of an OLED window (<see cref="Ssd1306.Window"/>).</summary>
    internal static string Window(int x0, int x1, int page0, int page1, bool sh1106)
    {
        Span<byte> commands = stackalloc byte[7];
        return Write(commands[..Ssd1306.Window(x0, x1, page0, page1, sh1106, commands)]);
    }

    /// <summary>The data write of one glyph: 0x40, its 5 columns and a blank one.</summary>
    internal static string Glyph(char character) =>
        Write([0x40, .. Enumerable.Range(0, Font5x7.Advance).Select(column => Font5x7.Column(character, column))]);

    /// <summary><paramref name="writes"/> data writes of 32 zeros.</summary>
    internal static IEnumerable<string> Zeros(int writes) => Enumerable.Repeat(Write([0x40, .. new byte[32]]), writes);

    internal static string Hex(ReadOnlySpan<byte> bytes) =>
        string.Join(' ', bytes.ToArray().Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));

    /// <summary>The lines that start with <paramref name="prefix"/>, without their times.</summary>
    private static List<string> After(SimulatorRun run, string prefix) =>
    [
        .. run.Output.Split('\n').Select(line => TimedLine().Match(line.TrimEnd('\r'))).Where(m => m.Success)
            .Select(m => m.Groups[1].Value).Where(line => line.StartsWith(prefix, StringComparison.Ordinal)),
    ];

    [GeneratedRegex(@"^\[\s*[0-9.]+ ms\] (.+)$")]
    private static partial Regex TimedLine();

    private PicoProgram Build(string source, string name) =>
        PicoBuild.Build(source, name, _scratch, NoHeap, [PicoBuild.ComponentsAssembly]);
}
