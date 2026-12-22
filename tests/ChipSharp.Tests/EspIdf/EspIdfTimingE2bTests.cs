using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.EspIdf;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// The pulse counters, the bit streams and Ws2812Pin in a program that uses Wifi on the ESP32-S3 and the ESP32, and the
/// ESP32's serial ports (with the uart event, Uart.Close and DetectBaud), I2C and SPI there (Wi-Fi wave 2, piece E2b:
/// src/ChipSharp.Runtime.EspIdf/espidf_pulse_counter.c, espidf_bitstream.c, and the ESP32's parts of espidf_uart.c,
/// espidf_i2c.c and espidf_spi.c): the freestanding build's pins, behaviour and messages, on ESP-IDF's LL headers. Four
/// differences are intended, and chipsharp check says them for a constant: ESP-IDF runs the ESP32's APB, which its I2C and
/// SPI controllers count, at 80 MHz where the freestanding build has 40, so the slowest I2C clock is 2442 Hz (not 1221)
/// and the slowest SPI clock 153 Hz (not 77).
/// <para>
/// What Espressif's QEMU shows (esp_develop_9.2.2_20261109): its esp32 machine models UART0-2, I2C0 and I2C1 (a TMP105 on
/// I2C0), SPI0-3 and the LEDC, and has the RMT and the PCNT as unimplemented devices that read 0; its esp32s3 machine has
/// an unimplemented RMT and no I2C, GP-SPI or PCNT (esp32s3.iomem: writes dropped, reads 0). So the runs show the
/// registers written, nothing counted, and every wait ending in its bounded time. Real board only (the owner's
/// checklist): the PCNT's top rate, Gate against a Padauk part, WS2812 strips and the RGB LEDs while Wi-Fi is joined, the
/// ESP32's UARTs from 39 baud to 5 Mbaud and DetectBaud on a real 'U', I2C and SPI on real devices, Close(0) giving UART0
/// back to the console, all of it while Wi-Fi moves data.
/// </para>
/// </summary>
public sealed partial class EspIdfTimingE2bTests : IDisposable
{
    /// <summary>The words of an ESP-IDF build's refusal of a kind it has no runtime for (EspIdfCheckTests).</summary>
    private const string NotInWifiProgram = " is not in a program that uses Wifi on ";

    private const string Connect = " Wifi.Connect(\"MyNetwork\", \"password\");";

    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    // ---- chipsharp check --------------------------------------------------------------------------------------------------

    [Fact]
    public void On_the_ESP32_an_I2C_or_SPI_clock_only_the_freestanding_build_makes_is_refused_in_a_Wifi_program_saying_why()
    {
        var target = Shipped.Load("esp32-devkitc");

        var i2c = WholeProgramPass.Check(Load("""
            using ChipSharp.Hardware;

            Wifi.Connect("MyNetwork", "password");
            I2c.Open(0, sda: 21, scl: 22, frequency: 2000);
            """), target);
        var spi = WholeProgramPass.Check(Load("""
            using ChipSharp.Hardware;

            Wifi.Connect("MyNetwork", "password");
            Spi.Open(1, sck: 18, tx: 23, rx: 19, frequency: 100, mode: 0);
            """), target);

        Assert.Equal("an I2C clock of 2000 Hz is not one 'esp32-devkitc' makes in a program that uses Wifi: such a program is " +
            "built with ESP-IDF, whose I2C clock is 2442 to 1000000 Hz: 1 place in the top-level statements (IL_*). ESP-IDF " +
            "runs the chip's APB, which the bus counts, at 80 MHz, twice the freestanding build's 40 MHz, so the slowest clocks " +
            "are twice as fast. Use 2442 Hz or more, or the program without Wifi, built as before.",
            Offsets(Assert.Single(i2c.Groups).Line));
        Assert.Equal("an SPI clock of 100 Hz is not one 'esp32-devkitc' makes in a program that uses Wifi: such a program is " +
            "built with ESP-IDF, whose SPI clock is 153 to 40000000 Hz: 1 place in the top-level statements (IL_*). ESP-IDF " +
            "runs the chip's APB, which the bus counts, at 80 MHz, twice the freestanding build's 40 MHz, so the slowest clocks " +
            "are twice as fast. Use 153 Hz or more, or the program without Wifi, built as before.",
            Offsets(Assert.Single(spi.Groups).Line));
    }

    [Theory]
    [InlineData("esp32-devkitc", "I2c.Open(0, sda: 21, scl: 22, frequency: 2000); Spi.Open(1, sck: 18, tx: 23, rx: 19, frequency: 100, mode: 0);", false)]
    [InlineData("esp32-devkitc", "I2c.Open(0, sda: 21, scl: 22, frequency: 1000);", true)]
    [InlineData("esp32s3-devkitc", "I2c.Open(0, sda: 8, scl: 9, frequency: 2000); Spi.Open(1, sck: 39, tx: 40, rx: 41, frequency: 100, mode: 0);", null)]
    public void A_clock_outside_the_targets_own_range_or_on_the_S3_or_without_Wifi_is_the_freestanding_builds_to_say(string board,
        string statements, bool? freestandingRefuses)
    {
        var target = Shipped.Load(board);

        var wifi = Lines(Program(statements + Connect), target);
        var freestanding = Lines(Program(statements), target);

        Assert.DoesNotContain(freestanding, line => line.Contains("in a program that uses Wifi", StringComparison.Ordinal));
        switch (freestandingRefuses)
        {
            case true:
                // 1000 Hz is below the ESP32's own 1221: the target's line alone, with and without Wifi
                Assert.Equal(freestanding, wifi);
                Assert.EndsWith("It makes 1221 to 1000000 Hz.", Assert.Single(wifi), StringComparison.Ordinal);
                break;
            case false:
                // 2000 and 100 Hz pass without Wifi, and are the two ESP-IDF lines with it
                Assert.Empty(freestanding);
                Assert.Equal(2, wifi.Count);
                break;
            default:
                // the S3's APB is 80 MHz in both builds: no new problem with Wifi
                Assert.Equal(freestanding, wifi);
                break;
        }
    }

    /// <summary>What a Wifi program on each board may now call (E2b), with ChipSharp.Components' Ws2812Pin.</summary>
    public static TheoryData<string, string> NowPassing => new()
    {
        { "esp32s3-devkitc", "PulseCounter.Open(4); Console.WriteLine(PulseCounter.Measure(4, 1000) + \" \" + PulseCounter.Gate(4, 5, 3, 1000)); PulseCounter.Clear(4); PulseCounter.Close(4);" },
        { "esp32s3-devkitc", "Bitstream.Open(14, 400, 800, 1250, 50000); Bitstream.Write(14, new byte[] { 1, 2, 3 });" },
        { "esp32s3-n16r8", "var strip = new Ws2812Pin(38, new byte[3 * 8]); strip.Fill(10, 20, 30); strip.Show();" },
        { "esp32-devkitc", "Uart.Open(1, tx: 27, rx: 26, baud: 115_200); Uart.WriteByte(1, 65); Console.WriteLine(Uart.DetectBaud(1, 1000)); Uart.Close(1);" },
        { "esp32-devkitc", "I2c.Open(1, sda: 16, scl: 17, frequency: 400_000); Console.WriteLine(I2c.Probe(1, 72)); Spi.Open(0, sck: 14, tx: 13, rx: 12, frequency: 8_000_000, mode: 0); Spi.Write(0, new byte[] { 1 });" },
        { "esp32-devkitc", "PulseCounter.Open(34); Console.WriteLine(PulseCounter.Gate(34, 2, 10, 1000)); var strip = new Ws2812Pin(2, new byte[3 * 4]); strip.Show(); Bitstream.Open(14, 400, 800, 1250, 50000);" },
        { "esp32-cam", "Uart.Open(1, tx: 12, rx: 13, baud: 115_200); Console.WriteLine(Uart.DetectBaud(1, 1000)); I2c.Open(0, sda: 14, scl: 15, frequency: 100_000); PulseCounter.Open(0); var strip = new Ws2812Pin(4, new byte[3 * 8]); strip.Show();" },
    };

    [Theory]
    [MemberData(nameof(NowPassing))]
    public void A_Wifi_program_with_pulse_counters_bit_streams_Ws2812Pin_and_on_the_ESP32_its_buses_passes_the_check(string board,
        string statements)
    {
        var target = Shipped.Load(board);

        var wifi = WholeProgramPass.Check(Load(Program(statements + Connect), components: true), target);
        var freestanding = WholeProgramPass.Check(Load(Program(statements), components: true), target);

        Assert.True(wifi.IsSupported, wifi.Summary);
        Assert.True(freestanding.IsSupported, freestanding.Summary);
        Assert.DoesNotContain(wifi.Groups, group => group.Line.Contains(NotInWifiProgram, StringComparison.Ordinal));
    }

    // ---- the runtime, without building ----------------------------------------------------------------------------------

    [Fact]
    public void The_ESP32s_target_header_has_its_uart_events_entry_and_clears_it_itself_and_the_S3s_does_not()
    {
        var esp32 = EspIdfXtensaRuntime.TargetHeader(EspIdfBuild.On(Shipped.Load("esp32-devkitc"), [EspIdfBuild.Wifi])).Content;
        var s3 = EspIdfXtensaRuntime.TargetHeader(EspIdfBuild.On(Shipped.Load("esp32s3-devkitc"), [EspIdfBuild.Wifi])).Content;

        // esp32.json's "interrupts.uart": irq 18, no clear function (the freestanding runtime has nothing to clear), so
        // espidf_uart.c clears before it runs the entry; esp32s3.json's: irq 5, chipsharp_clear_uart_event
        Assert.Contains("#define CHIPSHARP_UART_EVENT chipsharp_isr_irq18\n", esp32, StringComparison.Ordinal);
        Assert.Contains("#define CHIPSHARP_UART_EVENT_NO_CLEAR 1\n", esp32, StringComparison.Ordinal);
        Assert.Contains("#define CHIPSHARP_UART_EVENT chipsharp_isr_irq5\n", s3, StringComparison.Ordinal);
        Assert.DoesNotContain("CHIPSHARP_UART_EVENT_NO_CLEAR", s3, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("esp32-devkitc")]
    [InlineData("esp32-cam")]
    public void The_ESP32s_ESP_IDF_target_has_its_serial_port_control_and_narrows_its_bus_clocks(string board)
    {
        var target = Shipped.Load(board);
        var variant = EspIdfBuild.On(target, [EspIdfBuild.Wifi]);

        Assert.True(HardwareContract.Has(variant, "uartControl"));
        Assert.True(HardwareContract.Has(variant, "pulseCounter"));
        Assert.True(HardwareContract.Has(variant, "bitstream"));
        Assert.Equal(target.Capabilities["uart"], variant.Capabilities["uart"]);
        Assert.Contains("Serial port control", HardwareContract.For(variant).Select(function => function.Section));
        Assert.Equal([2442, 1000000], Range(target.Settings["espIdf"]!["i2c"]));
        Assert.Equal([153, 40000000], Range(target.Settings["espIdf"]!["spi"]));
        Assert.Equal(1221, Range(target.Settings["i2c"])[0]);
        Assert.Equal(77, Range(target.Settings["spi"])[0]);
    }

    [Fact]
    public void The_S3s_ESP_IDF_target_has_its_pulse_counters_and_bit_streams_and_no_serial_port_control()
    {
        var variant = EspIdfBuild.On(Shipped.Load("esp32s3-devkitc"), [EspIdfBuild.Wifi]);

        Assert.True(HardwareContract.Has(variant, "pulseCounter"));
        Assert.True(HardwareContract.Has(variant, "bitstream"));
        Assert.False(HardwareContract.Has(variant, "uartControl"));
        Assert.Null(variant.Settings["espIdf"]!["i2c"]);
        Assert.Contains("esp_hal_pcnt", new EspIdfXtensaRuntime().Components(variant, [EspIdfBuild.Wifi]));
        Assert.Contains("esp_hal_rmt", new EspIdfXtensaRuntime().Components(variant, [EspIdfBuild.Wifi]));
    }

    // ---- the build --------------------------------------------------------------------------------------------------------

    /// <summary>The Wi-Fi app the parts are measured against.</summary>
    private const string Radio = "using System;\nusing ChipSharp.Components;\nusing ChipSharp.Hardware;\n\n" +
        "if (Wifi.Connect(\"MyNetwork\", \"password\"))\n{\n    Console.WriteLine(Wifi.Address);\n}\n\nWifi.Disconnect();\n";

    /// <summary>The five parts on each chip (the wave's S3All and Esp32All, with the S3's E1 three).</summary>
    public static TheoryData<string, string> AllFive => new()
    {
        {
            "S3",
            "Uart.Open(1, tx: 17, rx: 18, baud: 115_200);\nUart.WriteByte(1, 65);\nI2c.Open(0, sda: 8, scl: 9, frequency: 100_000);\n" +
            "Console.WriteLine(I2c.Probe(0, 60));\nSpi.Open(1, sck: 39, tx: 40, rx: 41, frequency: 1_000_000, mode: 0);\n" +
            "Spi.Write(1, new byte[] { 1, 2, 3 });\nPulseCounter.Open(4);\nConsole.WriteLine(PulseCounter.Measure(4, 1000));\n" +
            "Span<byte> colours = stackalloc byte[8 * Ws2812Pin.BytesPerLed];\nvar strip = new Ws2812Pin(pin: 38, colours);\n" +
            "strip.Fill(10, 20, 30);\nstrip.Show();\n"
        },
        {
            "Esp32",
            "Uart.Open(2, tx: 25, rx: 4, baud: 9600);\nConsole.WriteLine(Uart.DetectBaud(2, 100000));\nUart.Close(2);\n" +
            "I2c.Open(1, sda: 16, scl: 17, frequency: 400_000);\nConsole.WriteLine(I2c.Probe(1, 60));\n" +
            "Spi.Open(0, sck: 14, tx: 13, rx: 12, frequency: 8_000_000, mode: 0);\nSpi.Write(0, new byte[] { 1 });\n" +
            "PulseCounter.Open(34);\nConsole.WriteLine(PulseCounter.Gate(34, 2, 10, 1000));\n" +
            "Span<byte> colours = stackalloc byte[4 * Ws2812Pin.BytesPerLed];\nvar strip = new Ws2812Pin(pin: 2, colours);\n" +
            "strip.Show();\n"
        },
    };

    [EspIdfTheory]
    [MemberData(nameof(AllFive))]
    public void A_Wi_Fi_app_with_all_five_stays_within_its_budget_and_links_no_ESP_IDF_driver_of_them(string chip, string statements)
    {
        // measured: the S3's +15,312 B (793,408), the ESP32's +24,160 B (799,536); budgets 800 KB and 810 KB
        var s3 = chip == "S3";
        var without = Build(Radio, "Radio" + chip, s3);
        var with = Build(Radio + statements, "All" + chip, s3);

        var size = new FileInfo(with.OutputPath).Length;
        var more = size - new FileInfo(without.OutputPath).Length;
        Assert.True(size <= (s3 ? 800 : 810) * 1024, $"{chip}: the app image is {size:N0} bytes, over its budget");
        Assert.True(more <= 5 * 10 * 1024, $"{chip}: the five take {more:N0} bytes more, over 10 KB each");

        var symbols = ElfFile.Read(EspIdfTestBuild.Elf(with)).Symbols.Keys.ToHashSet(StringComparer.Ordinal);
        Assert.All((string[])["pcnt_new_unit", "rmt_new_tx_channel", "rmt_transmit", "uart_driver_install", "i2c_new_master_bus",
            "spi_bus_initialize"], driver => Assert.DoesNotContain(driver, symbols));
        Assert.Contains("ChipSharp_Runtime_PulseCounterOpen", symbols);
        Assert.Contains("ChipSharp_Runtime_BitstreamWrite", symbols);
    }

    // ---- in QEMU ------------------------------------------------------------------------------------------------------------

    [EspIdfFact]
    public async Task On_the_S3_counts_gates_and_streams_end_in_their_time_and_write_the_PCNTs_and_RMTs_registers()
    {
        var folder = Path.Combine(_scratch, "qemu");
        var build = EspIdfTestBuild.Build(Timing("PulseCounter.Open(12);", "12", 4), Path.Combine(_scratch, "TimingS3"),
            network: "none", name: "TimingS3", libraries: [PicoBuild.ComponentsAssembly]);

        var run = await EspQemu.RunAsync(EspIdfTestBuild.Options(build, nic: false, milliseconds: 15_000) with
        {
            Folder = folder,
            Trace = ["memory_region_ops_write"],
        });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        AssertTiming(Printed(run, "start"));

        // unit 0's CONF0 (0x60017000) counting rising edges, CONF2 (0x60017008) its high limit; the RMT's SYS_CONF
        // (0x600160C0) on, TX_LIM (0x600160A0) 24 items, channel 0's CONF0 (0x60016020), and a WS2812's 0 and 1 as RMT items
        // in its RAM (0x60016800): 0x26800C and 0x198019
        var writes = Writes(folder);
        Assert.Contains(writes, w => w.Address == 0x60017000 && w.Value == 0x41000);
        Assert.Contains(writes, w => w.Address == 0x60017008 && w.Value == 0x7FFF);
        Assert.Equal([0x7040000u, 0x80000003u], writes.Where(w => w.Address == 0x600160C0).Select(w => w.Value).Take(2));
        Assert.Contains(writes, w => w.Address == 0x600160A0 && w.Value == 24);
        Assert.Contains(writes, w => w.Address == 0x60016020 && w.Value == 0x10150);
        Assert.Contains(writes, w => w.Address >= 0x60016800 && w.Address < 0x60016C00 && w.Value == 0x26800C);
        Assert.Contains(writes, w => w.Address >= 0x60016800 && w.Address < 0x60016C00 && w.Value == 0x198019);
    }

    [EspIdfFact]
    public async Task On_the_ESP32_counts_gates_and_streams_end_in_their_time_and_write_the_RMTs_registers()
    {
        var folder = Path.Combine(_scratch, "qemu");
        var build = EspIdfEsp32.Build(Timing("PulseCounter.Open(34);", "34", 4), Path.Combine(_scratch, "TimingEsp32"),
            EspIdfEsp32.DevKitC, "none", "TimingEsp32", [PicoBuild.ComponentsAssembly]);

        var run = await EspQemu.RunAsync(EspIdfEsp32.Options(build, nic: false, milliseconds: 15_000) with
        {
            Folder = folder,
            Trace = ["memory_region_ops_write"],
        });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        AssertTiming(Printed(run, "start"));

        // the RMT's APB_CONF (0x3FF560F0) with its memory reachable, channel 0's CONF1 (0x3FF56024) and CONF0 (0x3FF56020)
        var writes = Writes(folder);
        Assert.Equal([(0x3FF560F0u, 3u), (0x3FF56024u, 0xA0000u), (0x3FF56020u, 0x1000002u)],
            writes.Where(w => w.Address is >= 0x3FF56000 and < 0x3FF56100).Take(3));
    }

    [EspIdfFact]
    public async Task On_the_ESP32_DetectBaud_gives_0_at_its_timeout_Close_lets_a_port_open_again_and_UART0_goes_back_to_the_console()
    {
        // UART1 and UART2 both ways with the uart event (EspIdfPeripheralsE1Tests' program), then: DetectBaud with nothing
        // arriving, Close(1) and UART1 again at 57600, UART2 at 50 baud (REF_TICK's clock), Uart.Open(0, 1, 3, ...) sharing
        // UART0 with the console, and Close(0) giving it back
        var build = EspIdfEsp32.Build("""
            using System;
            using ChipSharp.Hardware;

            Console.WriteLine("wifi " + Wifi.Connect("MyNetwork", "password", 1000));
            Uart.Open(1, tx: 27, rx: 26, baud: 115_200);
            Uart.Open(2, tx: 25, rx: 4, baud: 9600);
            Uart.Write(1, "one\n"u8);
            Uart.Write(2, "two\n"u8);
            Console.WriteLine("ready");
            while (Uart.Available(1) < 3 || Uart.Available(2) < 3)
            {
            }

            Span<byte> bytes = stackalloc byte[3];
            Uart.Read(1, bytes);
            for (var i = 0; i < 3; i++)
            {
                Uart.WriteByte(1, (byte)(bytes[i] + 1));
            }

            Uart.Watch(2);
            while (Echo.Count < 3)
            {
            }

            Console.WriteLine("echoed");
            Console.WriteLine("baud " + Uart.DetectBaud(1, 20000));
            Uart.Close(1);
            Uart.Open(1, tx: 27, rx: 26, baud: 57_600);
            Uart.Write(1, "again\n"u8);
            Uart.Open(2, tx: 25, rx: 4, baud: 50);
            Uart.Write(2, "slow\n"u8);
            Uart.Open(0, tx: 1, rx: 3, baud: 115_200);
            Uart.Write(0, "zero\n"u8);
            Console.WriteLine("shared");
            Uart.Close(0);
            Console.WriteLine("console again");
            Console.WriteLine("done");

            static class Echo
            {
                public static volatile int Count;

                [Interrupt(Event.Uart)]
                static void Arrived()
                {
                    var next = Uart.ReadByte(2);
                    while (next >= 0)
                    {
                        Uart.WriteByte(2, (byte)(next - 1));
                        Count++;
                        next = Uart.ReadByte(2);
                    }
                }
            }
            """, Path.Combine(_scratch, "Esp32Uarts"), EspIdfEsp32.DevKitC, "none", "Esp32Uarts");

        var run = await EspQemu.RunAsync(EspIdfEsp32.Options(build, nic: false, milliseconds: 15_000) with
        {
            Sends = [new QemuSend(1, "abc"u8.ToArray(), 2500), new QemuSend(2, "xyz"u8.ToArray(), 2500)],
        });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("wifi False\r\nready\r\nechoed\r\nbaud 0\r\nzero\nshared\r\nconsole again\r\ndone\r\n", Printed(run, "wifi"));
        Assert.Equal("one\nbcdagain\n", Encoding.ASCII.GetString(run.UartOf(1)));
        Assert.Equal("two\nwxyslow\n", Encoding.ASCII.GetString(run.UartOf(2)));
    }

    /// <summary>
    /// The mistakes the runtime finds in a pulse counter's, a bit stream's, a serial port's, an I2C bus's or an SPI bus's
    /// call, each by the letter UART0 sends (the values come from the run, so the check sees no constant), on each chip.
    /// </summary>
    public static TheoryData<string, char> Mistakes()
    {
        var data = new TheoryData<string, char>();
        foreach (var letter in "abcdefghijklm")
        {
            data.Add("S3", letter);
        }

        foreach (var letter in "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKL")
        {
            data.Add("Esp32", letter);
        }

        return data;
    }

    [EspIdfTheory]
    [MemberData(nameof(Mistakes))]
    public async Task A_mistake_stops_the_Wifi_program_with_the_freestanding_builds_words_but_for_the_ESP32s_four_bus_clocks(
        string chip, char mistake)
    {
        // one ESP-IDF build and one freestanding build of each chip's program for the whole theory, each run once a case
        var s3 = chip == "S3";
        var (idf, freestanding) = s3 ? S3Mistakes.Value : Esp32Mistakes.Value;
        // the letter well after the program asks for it (its Wifi.Connect's 100 ms included)
        var send = new QemuSend(0, [(byte)mistake], 3000);

        var idfRun = await EspQemu.RunAsync((s3 ? EspIdfTestBuild.Options(idf, nic: false, milliseconds: 10_000)
            : EspIdfEsp32.Options(idf, nic: false, milliseconds: 10_000)) with { Sends = [send] });
        var freestandingRun = await EspQemu.RunAsync(EspQemu.OptionsFor(s3 ? QemuMachine.Esp32s3 : QemuMachine.Esp32, freestanding) with
        {
            Sends = [send with { AtMilliseconds = 200 }],
            Milliseconds = 5_000,
        });

        var idfText = Printed(idfRun, "case ");
        var freeText = freestandingRun.Text[freestandingRun.Text.IndexOf("case ", StringComparison.Ordinal)..];
        switch ((s3, mistake))
        {
            case (false, 'x' or 'E'):
                // I2C at 2000 Hz, SPI at 100 Hz: the freestanding ESP32 makes them, its ESP-IDF build does not
                Assert.Equal($"case {mistake}\r\nno failure\r\n", freeText);
                Assert.True(idfRun.Stop == QemuStop.Failed, idfRun.ToString());
                Assert.Contains(mistake == 'x' ? "from 2442 to 1000000 Hz" : "from 153 to 40000000 Hz", idfText, StringComparison.Ordinal);
                break;
            case (false, 'L' or 'K'):
                // I2C at 1000 Hz, SPI at 50 MHz: refused by both, each saying its own slowest clock
                Assert.True(idfRun.Stop == QemuStop.Failed, idfRun.ToString());
                Assert.Equal(mistake == 'L'
                    ? freeText.Replace("from 1221 to", "from 2442 to", StringComparison.Ordinal)
                    : freeText.Replace("from 77 to", "from 153 to", StringComparison.Ordinal), idfText);
                Assert.NotEqual(freeText, idfText);
                break;
            default:
                Assert.True(freestandingRun.Stop == QemuStop.Failed, freestandingRun.ToString());
                Assert.True(idfRun.Stop == QemuStop.Failed, idfRun.ToString());
                Assert.StartsWith($"case {mistake}\r\nUnhandled exception. System.", freeText, StringComparison.Ordinal);
                Assert.Equal(freeText, idfText);
                break;
        }

        if ((s3, mistake) == (true, 'b'))
        {
            Assert.Equal("case b\r\nUnhandled exception. System.InvalidOperationException: GPIO 8 cannot count: the ESP32-S3's PCNT " +
                "counts 4 pins at once, and 4 others count already (PulseCounter.Close one first).\r\n", idfText);
        }
    }

    /// <summary>The S3's mistakes (the wave's MistakesS3), with or without its Wifi line.</summary>
    private static string S3MistakeProgram(bool wifi) => $$"""
        using System;
        using ChipSharp.Hardware;

        {{(wifi ? "Wifi.Connect(\"MyNetwork\", \"password\", 100);" : "")}}
        Console.WriteLine("which?");
        var c = Console.Read();
        var z = c >> 16; // 0, but not a constant for chipsharp check
        Console.WriteLine("case " + (char)c);
        Span<byte> two = stackalloc byte[2];
        switch (c)
        {
            case 'a': PulseCounter.Open(z + 22); break;
            case 'b': for (var i = 0; i < 5; i++) { PulseCounter.Open(z + 4 + i); } break;
            case 'c': PulseCounter.Read(z + 4); break;
            case 'd': PulseCounter.Open(4); PulseCounter.Measure(4, z); break;
            case 'e': PulseCounter.Open(4); PulseCounter.Gate(4, z + 22, 3, 100); break;
            case 'f': PulseCounter.Open(4); PulseCounter.Gate(4, z + 4, 3, 100); break;
            case 'g': PulseCounter.Open(4); PulseCounter.Gate(4, 5, 3, z); break;
            case 'h': for (var i = 0; i < 4; i++) { PulseCounter.Open(z + 4 + i); } PulseCounter.Gate(4, 9, 3, 100); break;
            case 'i': Bitstream.Open(z + 22, 400, 800, 1250, 50000); break;
            case 'j': Bitstream.Open(5, z + 800, 400, 1250, 50000); break;
            case 'k': Bitstream.Open(5, z + 200, z + 400, 1250, 50000); break;
            case 'l': for (var i = 0; i < 5; i++) { Bitstream.Open(z + 4 + i, 400, 800, 1250, 50000); } break;
            case 'm': Bitstream.Write(z + 5, two); break;
        }

        Console.WriteLine("no failure");
        """;

    /// <summary>The ESP32's mistakes (the wave's MistakesEsp32), with or without its Wifi line.</summary>
    private static string Esp32MistakeProgram(bool wifi) => $$"""
        using System;
        using ChipSharp.Hardware;

        {{(wifi ? "Wifi.Connect(\"MyNetwork\", \"password\", 100);" : "")}}
        Console.WriteLine("which?");
        var c = Console.Read();
        var z = c >> 16; // 0, but not a constant for chipsharp check
        Console.WriteLine("case " + (char)c);
        Span<byte> two = stackalloc byte[2];
        Span<byte> one = stackalloc byte[1];
        switch (c)
        {
            case 'a': PulseCounter.Open(z + 20); break;
            case 'b': for (var i = 0; i < 9; i++) { PulseCounter.Open(z + 12 + i + (i >= 8 ? 1 : 0)); } break;
            case 'c': PulseCounter.Read(z + 4); break;
            case 'd': PulseCounter.Open(4); PulseCounter.Measure(4, z); break;
            case 'e': PulseCounter.Open(4); PulseCounter.Gate(4, z + 34, 3, 100); break;
            case 'f': PulseCounter.Open(4); PulseCounter.Gate(4, z + 4, 3, 100); break;
            case 'g': PulseCounter.Open(4); PulseCounter.Gate(4, 5, z, 100); break;
            case 'h': for (var i = 0; i < 8; i++) { PulseCounter.Open(z + 12 + i); } PulseCounter.Gate(12, 5, 3, 100); break;
            case 'i': Bitstream.Open(z + 34, 400, 800, 1250, 50000); break;
            case 'j': Bitstream.Open(5, z, 800, 1250, 50000); break;
            case 'k': Bitstream.Open(5, z + 10, z + 20, 1250, 50000); break;
            case 'l': for (var i = 0; i < 9; i++) { Bitstream.Open(z + 12 + i + (i >= 8 ? 1 : 0), 400, 800, 1250, 50000); } break;
            case 'm': Bitstream.Write(z + 5, two); break;
            case 'n': Uart.Open(z + 3, 1, 3, 115200); break;
            case 'o': Uart.Open(0, z + 2, 3, 115200); break;
            case 'p': Uart.Open(0, 1, z + 4, 115200); break;
            case 'q': Uart.Open(1, z + 34, 26, 115200); break;
            case 'r': Uart.Open(1, 27, z + 27, 115200); break;
            case 's': Uart.Open(1, 27, 26, z + 38); break;
            case 't': Uart.WriteByte(z + 2, 65); break;
            case 'u': I2c.Open(z + 2, 21, 22, 100000); break;
            case 'v': I2c.Open(0, 21, z + 34, 100000); break;
            case 'w': I2c.Open(0, z + 21, z + 21, 100000); break;
            case 'x': I2c.Open(0, 21, 22, z + 2000); break;
            case 'y': I2c.Open(0, 21, 22, 100000); I2c.Write(0, z + 128, one); break;
            case 'z': I2c.Write(z + 1, 72, one); break;
            case 'A': Spi.Open(z + 2, 18, 23, 19, 1000000, 0); break;
            case 'B': Spi.Open(1, z + 34, 23, 19, 1000000, 0); break;
            case 'C': Spi.Open(1, 18, z + 18, 19, 1000000, 0); break;
            case 'D': Spi.Open(1, 18, 23, z + 20, 1000000, 0); break;
            case 'E': Spi.Open(1, 18, 23, 19, z + 100, 0); break;
            case 'F': Spi.Open(1, 18, 23, 19, 1000000, z + 4); break;
            case 'G': Spi.Open(1, 18, 23, 19, 1000000, 0); Spi.Transfer(1, two, one); break;
            case 'H': Spi.Write(z, two); break;
            case 'I': Uart.Open(1, 27, 26, 115200); Uart.Close(z + 3); break;
            case 'J': Uart.DetectBaud(z + 2, 1000); break;
            case 'K': Spi.Open(1, 18, 23, 19, z + 50000000, 0); break;
            case 'L': I2c.Open(0, 21, 22, z + 1000); break;
        }

        Console.WriteLine("no failure");
        """;

    private static readonly Lazy<(BuildResult Idf, string FreestandingElf)> S3Mistakes =
        new(() => MistakeBuilds(S3MistakeProgram, "esp32s3-devkitc", s3: true));

    private static readonly Lazy<(BuildResult Idf, string FreestandingElf)> Esp32Mistakes =
        new(() => MistakeBuilds(Esp32MistakeProgram, "esp32-devkitc", s3: false));

    /// <summary>A program's two builds, once for the tests' process: the ESP-IDF build (network none) and the freestanding ELF.</summary>
    private static (BuildResult Idf, string FreestandingElf) MistakeBuilds(Func<bool, string> program, string board, bool s3)
    {
        var folder = Path.Combine(Path.GetTempPath(), "chipsharp-tests", "e2b-mistakes-" + Guid.NewGuid().ToString("N"));
        var idf = s3
            ? EspIdfTestBuild.Build(program(true), Path.Combine(folder, "idf"), network: "none", name: "Mistakes")
            : EspIdfEsp32.Build(program(true), Path.Combine(folder, "idf"), EspIdfEsp32.DevKitC, "none", "Mistakes");
        var free = Path.Combine(folder, "freestanding");
        Directory.CreateDirectory(free);
        var dll = Path.Combine(free, "Mistakes.dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([program(false)], [PicoBuild.HardwareAssembly], "Mistakes"));
        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = board,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(free, "out"),
            KeepIntermediates = true,
        });
        return (idf, Path.ChangeExtension(result.OutputPath, ".elf"));
    }

    // ---- helpers -----------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The wave's timing program: two counters, a 20 ms Measure, a Gate of nothing, a 60-LED strip on GPIO 13, a bit stream
    /// on 14, and a Gate with interrupts off, each with the time it took.
    /// </summary>
    private static string Timing(string second, string secondPin, int counted) => $$"""
        using System;
        using System.Diagnostics;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        Console.WriteLine("start");
        Console.WriteLine("wifi " + Wifi.Connect("MyNetwork", "password", 1000));
        PulseCounter.Open({{counted}});
        {{second}}
        Console.WriteLine("read " + PulseCounter.Read({{counted}}) + " " + PulseCounter.Read({{secondPin}}));
        var watch = Stopwatch.StartNew();
        var edges = PulseCounter.Measure({{counted}}, 20000);
        Console.WriteLine("measure " + edges + " in " + watch.ElapsedMilliseconds + " ms");
        watch.Restart();
        var gate = PulseCounter.Gate({{counted}}, 5, 3, 5000);
        Console.WriteLine("gate " + gate + " in " + watch.ElapsedMilliseconds + " ms");
        PulseCounter.Clear({{counted}});
        PulseCounter.Close({{secondPin}});
        Span<byte> colours = stackalloc byte[60 * Ws2812Pin.BytesPerLed];
        var strip = new Ws2812Pin(pin: 13, colours);
        strip.Fill(10, 20, 30);
        watch.Restart();
        strip.Show();
        Console.WriteLine("shown in " + watch.ElapsedMilliseconds + " ms");
        Bitstream.Open(14, 400, 800, 1250, 50000);
        Span<byte> one = stackalloc byte[3];
        one[0] = 1; one[1] = 2; one[2] = 3;
        Bitstream.Write(14, one);
        Console.WriteLine("written");
        var interrupts = Interrupts.Off();
        watch.Restart();
        var inside = PulseCounter.Gate({{counted}}, 15, 1, 2000);
        Interrupts.Restore(interrupts);
        Console.WriteLine("gate off " + inside + " in " + watch.ElapsedMilliseconds + " ms");
        Console.WriteLine("done");
        """;

    /// <summary>
    /// What <see cref="Timing"/> printed in QEMU, where nothing counts: 0 edges after Measure's 20 ms, Gate false after its
    /// 5 ms (2 ms with interrupts off), the strip and the stream sent: each wait bounded.
    /// </summary>
    private static void AssertTiming(string printed)
    {
        var lines = printed.Split("\r\n");
        Assert.Equal(["start", "wifi False", "read 0 0"], lines.Take(3));
        Assert.Matches(@"^measure 0 in (19|20|21|22) ms$", lines[3]);
        Assert.Matches(@"^gate False in [4-9] ms$", lines[4]);
        Assert.Matches(@"^shown in \d{1,2} ms$", lines[5]);
        Assert.Equal("written", lines[6]);
        Assert.Matches(@"^gate off False in [1-6] ms$", lines[7]);
        Assert.Equal("done", lines[8]);
    }

    /// <summary>A Wifi program's build for the S3's or the ESP32's test board on the radio's network.</summary>
    private BuildResult Build(string source, string name, bool s3) => s3
        ? EspIdfTestBuild.Build(source, Path.Combine(_scratch, name), network: "wifi", name: name, libraries: [PicoBuild.ComponentsAssembly])
        : EspIdfEsp32.Build(source, Path.Combine(_scratch, name), EspIdfEsp32.DevKitC, "wifi", name, [PicoBuild.ComponentsAssembly]);

    /// <summary>A bus setting's "frequency": [lowest, highest].</summary>
    private static int[] Range(JsonNode? setting) => [.. setting!["frequency"]!.AsArray().Select(item => item!.GetValue<int>())];

    /// <summary><paramref name="statements"/> as a program's Main, with ChipSharp.Hardware and ChipSharp.Components.</summary>
    private static string Program(string statements) => $$"""
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                {{statements}}
            }
        }
        """;

    /// <summary>The program in <paramref name="source"/>, loaded for the whole-program pass.</summary>
    private static IlAssembly Load(string source, bool components = false) => components
        ? IlAssembly.Load(CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "EspIdfE2b"),
            "EspIdfE2b.dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)])
        : IlAssembly.Load(CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "EspIdfE2b"),
            "EspIdfE2b.dll");

    /// <summary>What chipsharp check says of <paramref name="source"/> on <paramref name="target"/>: its lines.</summary>
    private static List<string> Lines(string source, TargetDescription target) =>
        [.. WholeProgramPass.Check(Load(source), target).Groups.Select(group => group.Line)];

    /// <summary><paramref name="text"/> with each IL offset written IL_*.</summary>
    private static string Offsets(string text) => IlOffset().Replace(text, "IL_*");

    [GeneratedRegex("IL_[0-9a-f]{4}")]
    private static partial Regex IlOffset();

    /// <summary>What the program printed on UART0 from <paramref name="first"/> on, without ESP-IDF's own log lines.</summary>
    private static string Printed(QemuRun run, string first)
    {
        var all = Encoding.UTF8.GetString(run.Boot.Concat(run.Uart0).ToArray());
        var start = all.IndexOf(first, StringComparison.Ordinal);
        Assert.True(start >= 0, $"'{first}' is not on UART0:\n{run}");
        return IdfLogLine().Replace(all[start..], "");
    }

    [GeneratedRegex(@"^(\x1b\[[0-9;]*m)?[EWIDV] \(\d+\) [^\n]*\n", RegexOptions.Multiline)]
    private static partial Regex IdfLogLine();

    /// <summary>The 32-bit writes of QEMU's trace (memory_region_ops_write) in the folder's qemu.log, in order.</summary>
    private static List<(uint Address, uint Value)> Writes(string folder) =>
    [
        .. File.ReadLines(Path.Combine(folder, "qemu.log")).Select(line => WriteLine().Match(line)).Where(m => m.Success)
            .Select(m => (Convert.ToUInt32(m.Groups[1].Value, 16), Convert.ToUInt32(m.Groups[2].Value, 16))),
    ];

    [GeneratedRegex(@"^memory_region_ops_write .* addr 0x([0-9a-f]+) value 0x([0-9a-f]+) size 4\b")]
    private static partial Regex WriteLine();
}
