using System.Text;
using ChipSharp.Tests.Avr;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Components;

/// <summary>
/// Pack E2's parts in programs on the simulated Pico and Uno (chipsim with its models of them, which follow the datasheets'
/// commands and waits): one radio program that prints the same with an SX1276 (pack C) and an SX1262, on both boards (a
/// packet back, one from far, two damaged, one longer than the span, another sync word, after sleep); the SX1262's clock and
/// wiring faults (a TCXO at the wrong voltage, a TCXO value out of range, BUSY held high, nothing on the bus) and the
/// time each takes; pico-lora-sx1262's messages, word for word; and the large TFTs, the same picture in rotations 0 and 2
/// and in 1 and 3, on both chips and both boards, cut at the edges, with SWRESET when there is no reset pin and nothing
/// from one with no DC pin. (<see cref="PackE2PartsLogicTests"/> has their arithmetic on .NET.)
/// </summary>
public sealed class PackE2PartsProgramTests : IDisposable
{
    /// <summary>The same packets through either radio: TYPE, NEW and the SPI pins are put in per radio and board.</summary>
    private const string Radio = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                Spi.Open(0, sck: SCK, tx: MOSI, rx: MISO, frequency: 4_000_000, mode: 0);
                var radio = NEW;
                Console.WriteLine($"open {radio.Open(868_100_000)}");
                Span<byte> into = stackalloc byte[100];
                Span<byte> packet = stackalloc byte[200];
                var length = Echo(ref radio, "hello"u8, into);
                Console.WriteLine($"back {length} {(char)into[4]} at {radio.Rssi} dBm {radio.Snr} dB");
                length = Echo(ref radio, "far"u8, into);
                Console.WriteLine($"far {length} at {radio.Rssi} dBm {radio.Snr} dB");
                Console.WriteLine($"bad {Echo(ref radio, "bad"u8, into)} {radio.Damaged}");
                Console.WriteLine($"bare {Echo(ref radio, "bare"u8, into)} {radio.Damaged}");
                for (var i = 0; i < 200; i++)
                {
                    packet[i] = (byte)i;
                }

                Console.WriteLine($"long {Echo(ref radio, packet[..100], into[..64])} {into[63]}");
                Console.WriteLine($"longer {Echo(ref radio, packet, into)} {into[99]}");
                Console.WriteLine($"sync {radio.SyncWord(52)} {Echo(ref radio, "hello"u8, into)}");
                radio.SyncWord(18);
                radio.Sleep();
                Console.WriteLine($"asleep {Echo(ref radio, "hello"u8, into)}");
            }

            // sends the packet and waits a second for the other radio's answer: its length, -1 for none, -2 when not sent
            static int Echo(ref TYPE radio, ReadOnlySpan<byte> packet, Span<byte> into)
            {
                if (!radio.Send(packet))
                {
                    return -2;
                }

                radio.StartListening();
                var length = -1;
                for (var i = 0; i < 1000 && length < 0; i++)
                {
                    if (radio.Available)
                    {
                        length = radio.Receive(into);
                    }
                    else
                    {
                        Timing.DelayMilliseconds(1);
                    }
                }

                radio.StopListening();
                return length;
            }
        }
        """;

    /// <summary>GPIO 2 and 3 pick the TCXO the program says the module has: none, 1.6 V, 1.8 V, or a value out of range.</summary>
    private const string Clock = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        Pin.Input(PICK1, Pull.PULL);
        Pin.Input(PICK2, Pull.PULL);
        var which = (Pin.Read(PICK1) == PICKED ? 1 : 0) | (Pin.Read(PICK2) == PICKED ? 2 : 0);
        var tcxo = which switch { 0 => Sx1262Tcxo.None, 1 => Sx1262Tcxo.Millivolts1600, 2 => Sx1262Tcxo.Millivolts1800, _ => (Sx1262Tcxo)9 };
        Spi.Open(0, sck: SCK, tx: MOSI, rx: MISO, frequency: 4_000_000, mode: 0);
        var radio = new Sx1262(0, cs: CS, busy: BUSY, reset: RESET, tcxo: tcxo);
        var start = Environment.TickCount;
        var opened = radio.Open(868_100_000);
        Console.WriteLine($"open {opened} {radio.Error} {Environment.TickCount - start}");
        """;

    /// <summary>The same picture on an ST7796 and an ILI9488 (with no reset pin), and on an ILI9488 with no DC pin.</summary>
    private const string Screens = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                Pin.Input(PICK1, Pull.PULL);
                Pin.Input(PICK2, Pull.PULL);
                var rotation = (Pin.Read(PICK1) == PICKED ? 1 : 0) | (Pin.Read(PICK2) == PICKED ? 2 : 0);
                Spi.Open(0, sck: SCK, tx: MOSI, rx: MISO, frequency: 8_000_000, mode: 0);
                var st = new St7796(0, cs: CS1, dc: DC, reset: RESET, rotation: rotation);
                var ili = new Ili9488(0, cs: CS2, dc: DC, rotation: rotation);
                var none = new Ili9488(0, cs: CS3, dc: -1, rotation: rotation);
                st.Open();
                ili.Open();
                none.Open();
                st.Fill(Tft.Black);                                    // the panels' memory has noise in it from power-up
                ili.Fill(Tft.Black);
                st.Rect(st.Width - 40, 10, 80, 30, Tft.Red);          // past the right edge
                st.Rect(10, st.Height - 20, 30, 50, Tft.Blue);        // past the bottom
                st.Line(0, 0, 100, 60, Tft.Green);
                st.Write(20, 40, "Hi", Tft.White, Tft.Black, scale: 3);
                st.Write(20, 100, 1234, Tft.White, Tft.Black, scale: 2);
                st.Pixel(st.Width - 1, st.Height - 1, Tft.White);
                ili.Rect(ili.Width - 40, 10, 80, 30, Tft.Red);
                ili.Rect(10, ili.Height - 20, 30, 50, Tft.Blue);
                ili.Line(0, 0, 100, 60, Tft.Green);
                ili.Write(20, 40, "Hi", Tft.White, Tft.Black, scale: 3);
                ili.Write(20, 100, 1234, Tft.White, Tft.Black, scale: 2);
                ili.Pixel(ili.Width - 1, ili.Height - 1, Tft.White);
                none.Rect(0, 0, 50, 50, Tft.Red);
                Console.WriteLine($"drawn {st.Width}x{st.Height} {ili.Width}x{ili.Height} {none.Width}");
            }
        }
        """;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private static readonly string[] Echoes =
    [
        "open True",
        "back 5 o at -57 dBm 9 dB",
        "far 3 at -63 dBm -6 dB",
        "bad -1 1",                   // a wrong CRC: Damaged
        "bare -1 2",                  // no CRC at all: Damaged too
        "long 64 63",                 // 100 bytes into 64: cut to 64
        "longer 100 99",              // 200 bytes into 100
        "sync True -1",               // sync word 52: the other radio's is 18, it hears nothing
        "asleep 5",                   // after Sleep, Send wakes it
    ];

    [SimulatorFact]
    [RunsLong]
    public async Task On_the_Pico_one_program_prints_the_same_with_an_SX1276_and_an_SX1262()
    {
        var sx1276 = Lines(await Rp2040Simulator.RunAsync(BuildPico(RadioFor("Sx1276", "new Sx1276(0, cs: 17, reset: 20)"), "Sx1276"), 6000,
            "--spi", "0=sx1276@17=868100000"));
        Assert.Equal(Echoes, sx1276);

        var sx1262 = Lines(await Rp2040Simulator.RunAsync(BuildPico(RadioFor("Sx1262", "new Sx1262(0, cs: 17, busy: 21, reset: 20)"), "Sx1262"),
            6000, "--spi", "0=sx1262@17,21,20=868100000"));
        Assert.Equal(Echoes, sx1262);
    }

    [AvrSimulatorFact]
    [RunsLong]
    public async Task On_the_Uno_the_same_program_prints_the_same_with_both_radios()
    {
        var sx1276 = await AvrSimulator.RunAsync(BuildUno(RadioFor("Sx1276", "new Sx1276(0, cs: 10, reset: 8)", uno: true), "UnoSx1276"), 8000,
            "--spi", "0=sx1276@D10=868100000");
        Assert.Equal(Echoes, Usart(sx1276));

        var sx1262 = await AvrSimulator.RunAsync(BuildUno(RadioFor("Sx1262", "new Sx1262(0, cs: 10, busy: 9, reset: 8)", uno: true), "UnoSx1262"),
            8000, "--spi", "0=sx1262@D10,D9,D8=868100000");
        Assert.Equal(Echoes, Usart(sx1262));
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_SX1262_says_a_wrong_TCXO_a_value_out_of_range_BUSY_held_high_and_no_radio_each_in_its_time()
    {
        var uf2 = BuildPico(ClockFor(uno: false), "Clock");
        async Task<string[]> Open(string pick1, string pick2, params string[] options) =>
            Words(Assert.Single(Lines(await Rp2040Simulator.RunAsync(uf2, 1000,
                [.. options, "--input", $"2={pick1}", "--input", $"3={pick2}"]))));

        // a module whose TCXO wants 1.8 V from DIO3: none, or 1.6 V, and its crystal does not start; 1.8 V and it opens
        const string Module = "0=sx1262@17,21,20=868100000,tcxo1800";
        Assert.Equal(["open", "False", "Clock"], (await Open("low", "low", "--spi", Module))[..3]);
        Assert.Equal(["open", "False", "Clock"], (await Open("high", "low", "--spi", Module))[..3]);
        Assert.Equal(["open", "True", "None"], (await Open("low", "high", "--spi", Module))[..3]);
        Assert.Equal(["open", "False", "Argument", "0"], await Open("high", "high", "--spi", Module));

        // BUSY held high: no command goes; nothing on the bus: its sync word reads back 0
        var busy = await Open("low", "low", "--input", "21=high");
        Assert.Equal(["open", "False", "Busy"], busy[..3]);
        Assert.InRange(int.Parse(busy[3], System.Globalization.CultureInfo.InvariantCulture), 110, 125);
        var nothing = await Open("low", "low");
        Assert.Equal(["open", "False", "NoAnswer"], nothing[..3]);
        Assert.InRange(int.Parse(nothing[3], System.Globalization.CultureInfo.InvariantCulture), 11, 13);
    }

    [AvrSimulatorFact]
    [RunsLong]
    public async Task On_the_Uno_BUSY_held_high_says_so_in_its_time()
    {
        var hex = BuildUno(ClockFor(uno: true), "UnoClock");

        var busy = Words(Assert.Single(Usart(await AvrSimulator.RunAsync(hex, 1000, "--input", "D9=high"))));

        Assert.Equal(["open", "False", "Busy"], busy[..3]);
        Assert.InRange(int.Parse(busy[3], System.Globalization.CultureInfo.InvariantCulture), 200, 230);
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_SX1262_example_says_each_of_its_messages()
    {
        var source = File.ReadAllText(Path.Combine(Repository.Examples, "pico-lora-sx1262", "Program.cs"));
        Assert.Contains("var frequency = 0;", source, StringComparison.Ordinal);
        string Example(int frequency) =>
            "using System;\n" + source.Replace("var frequency = 0;", $"var frequency = {frequency};", StringComparison.Ordinal);
        string[] module = ["--spi", "1=sx1262@3,2,15,20=868100000,tcxo1700", "--input", "14=high", "--input", "14=low@200ms",
            "--input", "14=high@300ms"];

        // as it ships: no frequency, nothing sent
        var shipped = await Rp2040Simulator.RunAsync(BuildPico(Example(0), "Shipped"), 700, module);
        Assert.Equal(["Set the frequency in Program.cs to one you may use in your country (see README.md)"], Lines(shipped));
        Assert.DoesNotContain(" sent ", shipped.Output, StringComparison.Ordinal);

        // with 868.1 MHz, as its README runs it
        var uf2 = BuildPico(Example(868_100_000), "Set");
        Assert.Equal(["Listening: press the button to send", "Sent 1", "Packet 1, 11 bytes, -57 dBm, SNR 9 dB"],
            Lines(await Rp2040Simulator.RunAsync(uf2, 700, module)));
        Assert.Equal(["The radio's clock does not start: is the TCXO's voltage right?"],
            Lines(await Rp2040Simulator.RunAsync(uf2, 700, "--spi", "1=sx1262@3,2,15,20=868100000,tcxo1800")));
        Assert.Equal(["No radio answers"], Lines(await Rp2040Simulator.RunAsync(uf2, 700)));
        Assert.Equal(["This radio cannot use this frequency or power"],
            Lines(await Rp2040Simulator.RunAsync(BuildPico(Example(300_000_000), "Out"), 700, module)));
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_large_TFTs_show_the_same_picture_turned_half_round_on_both_chips_cut_at_the_edges()
    {
        var uf2 = BuildPico(ScreensFor(uno: false), "Screens");
        var pictures = new byte[4][];
        for (var rotation = 0; rotation < 4; rotation++)
        {
            var (st, ili, none) = (Picture(rotation, "st"), Picture(rotation, "ili"), Picture(rotation, "none"));
            var run = await Rp2040Simulator.RunAsync(uf2, 1500, "--input", $"2={((rotation & 1) != 0 ? "high" : "low")}",
                "--input", $"3={((rotation & 2) != 0 ? "high" : "low")}", "--spi", $"0=st7796@17,20,21={st}",
                "--spi", $"0=ili9488@13,20={ili}", "--spi", $"0=st7796@9,20={none}");

            Assert.Equal([(rotation & 1) == 0 ? "drawn 320x480 320x480 0" : "drawn 480x320 480x320 0"], Lines(run));
            Assert.DoesNotContain(": lost", run.Output, StringComparison.Ordinal);        // nothing too soon, nothing in a form not taken
            Assert.Contains($"SPI0 ST7796 set up: MADCTL {ChipSharp.Components.St7796.MemoryAccessFor(rotation):x2}, 16 bits a pixel, " +
                "not inverted", run.Output, StringComparison.Ordinal);
            Assert.Contains("SPI0 ILI9488 set up: MADCTL ", run.Output, StringComparison.Ordinal);
            Assert.Contains("18 bits a pixel", run.Output, StringComparison.Ordinal);

            // both chips the same picture; nothing on the one with no DC pin
            Assert.Null(PartPictures.Difference(PartPictures.Read(st, 1), PartPictures.Read(ili, 1)));
            var blank = PartPictures.Read(none, 1);
            Assert.All(blank.Cast<int>(), pixel => Assert.Equal(blank[0, 0], pixel));
            pictures[rotation] = File.ReadAllBytes(st);

            if (rotation == 0)
            {
                // cut at the right edge and the bottom, nothing come round to the other side; the corner pixel
                var shown = PartPictures.Read(st, 1);
                Assert.Equal((320, 480), (shown.GetLength(0), shown.GetLength(1)));
                Assert.True(Red(shown[319, 20]) && Red(shown[280, 20]) && !Red(shown[5, 20]), $"{shown[319, 20]:X6} {shown[5, 20]:X6}");
                Assert.True(Blue(shown[20, 479]) && !Blue(shown[20, 5]), $"{shown[20, 479]:X6} {shown[20, 5]:X6}");
                Assert.True(Bright(shown[319, 479]) && Bright(shown[0, 0]), $"{shown[319, 479]:X6} {shown[0, 0]:X6}");
            }
        }

        // the file is turned as the program turned it: half round is the same picture
        Assert.Equal(pictures[0], pictures[2]);
        Assert.Equal(pictures[1], pictures[3]);
        Assert.False(pictures[0].AsSpan().SequenceEqual(pictures[1]));
    }

    [AvrSimulatorFact]
    [RunsLong]
    public async Task On_the_Uno_the_large_TFTs_show_the_Picos_picture()
    {
        var picoFile = Picture(0, "pico");
        var pico = await Rp2040Simulator.RunAsync(BuildPico(ScreensFor(uno: false), "PicoScreens"), 1500, "--spi", $"0=st7796@17,20,21={picoFile}");
        Assert.Equal(["drawn 320x480 320x480 0"], Lines(pico));

        var (st, ili) = (Picture(0, "uno-st"), Picture(0, "uno-ili"));
        var uno = await AvrSimulator.RunAsync(BuildUno(ScreensFor(uno: true), "UnoScreens"), 8000,
            "--spi", $"0=st7796@D10,D8,D9={st}", "--spi", $"0=ili9488@D7,D8={ili}");
        Assert.Equal(["drawn 320x480 320x480 0"], Usart(uno));
        Assert.Null(PartPictures.Difference(PartPictures.Read(picoFile, 1), PartPictures.Read(st, 1)));
        Assert.Null(PartPictures.Difference(PartPictures.Read(picoFile, 1), PartPictures.Read(ili, 1)));
    }

    private static bool Red(int rgb) => rgb >> 16 > 200 && (rgb >> 8 & 0xFF) < 60 && (rgb & 0xFF) < 60;

    private static bool Blue(int rgb) => rgb >> 16 < 60 && (rgb >> 8 & 0xFF) < 60 && (rgb & 0xFF) > 200;

    private static bool Bright(int rgb) => rgb >> 16 > 120 || (rgb >> 8 & 0xFF) > 120 || (rgb & 0xFF) > 120;

    private string Picture(int rotation, string name) => Path.Combine(Directory.CreateDirectory(_scratch).FullName, $"{name}-{rotation}.png");

    private static string RadioFor(string type, string create, bool uno = false) => Radio.Replace("TYPE", type, StringComparison.Ordinal)
        .Replace("NEW", create, StringComparison.Ordinal).Replace("SCK", uno ? "13" : "18", StringComparison.Ordinal)
        .Replace("MOSI", uno ? "11" : "19", StringComparison.Ordinal).Replace("MISO", uno ? "12" : "16", StringComparison.Ordinal);

    private static string ClockFor(bool uno) => Pins(Clock, uno).Replace("CS", uno ? "10" : "17", StringComparison.Ordinal)
        .Replace("BUSY", uno ? "9" : "21", StringComparison.Ordinal).Replace("RESET", uno ? "8" : "20", StringComparison.Ordinal);

    private static string ScreensFor(bool uno) => Pins(Screens, uno).Replace("CS1", uno ? "10" : "17", StringComparison.Ordinal)
        .Replace("CS2", uno ? "7" : "13", StringComparison.Ordinal).Replace("CS3", uno ? "6" : "9", StringComparison.Ordinal)
        .Replace("DC", uno ? "8" : "20", StringComparison.Ordinal).Replace("RESET", uno ? "9" : "21", StringComparison.Ordinal);

    // the Uno has no pull-downs: its picks are pulled up, and low picks
    private static string Pins(string source, bool uno) => source.Replace("PICK1", "2", StringComparison.Ordinal)
        .Replace("PICK2", "3", StringComparison.Ordinal).Replace("PULL", uno ? "Up" : "Down", StringComparison.Ordinal)
        .Replace("PICKED", uno ? "false" : "true", StringComparison.Ordinal).Replace("SCK", uno ? "13" : "18", StringComparison.Ordinal)
        .Replace("MOSI", uno ? "11" : "19", StringComparison.Ordinal).Replace("MISO", uno ? "12" : "16", StringComparison.Ordinal);

    private static string[] Words(string line) => line.Split(' ');

    private static List<string> Lines(SimulatorRun run)
    {
        Assert.True(run.ExitCode == 0, run.ToString());
        return [.. Encoding.UTF8.GetString(run.Uart0).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r'))];
    }

    private static List<string> Usart(AvrSimulatorRun run)
    {
        Assert.True(run.ExitCode == 0, run.ToString());
        return [.. Encoding.UTF8.GetString(run.Usart0).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r'))];
    }

    private string BuildPico(string source, string name) =>
        PicoBuild.Build(source, name, Path.Combine(_scratch, name), PicoBuild.Pico, [PicoBuild.ComponentsAssembly]).Uf2;

    private string BuildUno(string source, string name) =>
        UnoProgram.BuildCSharp(Path.Combine(_scratch, name), name, source, PicoBuild.ComponentsAssembly).Hex;
}
