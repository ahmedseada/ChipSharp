using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// Uart's serial line control (the UART extensions: Open with a frame format, WaitSent, Sending, SendBreak, BreakReceived,
/// DriverEnable; the contract's "Serial line control", guard "uartLine") in the whole-program pass and the build: every
/// chip with serial ports has it; a format the chip's UART does not send, 9 data bits and values outside the enums are
/// refused, as DriverEnable where the UART has no transmit-complete interrupt (the ESP8266) and each member in a program
/// that uses Wifi; and a program gets chipsharp_uart_line.h, with its two lines for what it calls, only when it uses one.
/// </summary>
public sealed class UartLineCheckTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Support.Scratch.Delete(_scratch);
    }

    /// <summary>Every member of the line control once, on port 0 with its pins <paramref name="tx"/> and <paramref name="rx"/>.</summary>
    private static string Every(int tx, int rx, int driverEnable) => $$"""
        using ChipSharp.Hardware;

        class Program
        {
            static volatile bool busy;

            static void Main()
            {
                Uart.Open(0, {{tx}}, {{rx}}, 9600, UartParity.Even, 8, UartStopBits.One);
                Uart.DriverEnable(0, {{driverEnable}});
                Uart.WriteByte(0, 1);
                busy = Uart.Sending(0);
                Uart.WaitSent(0);
                Uart.SendBreak(0, 176, 12);
                busy = Uart.BreakReceived(0);
            }
        }
        """;

    private static string Format(string port, string parity, int dataBits, string stopBits) => $$"""
        using ChipSharp.Hardware;

        Uart.Open({{port}}, (UartParity){{parity}}, {{dataBits}}, (UartStopBits){{stopBits}});
        """;

    private static AnalysisResult Check(string source, TargetDescription target) =>
        WholeProgramPass.Check(InterruptCheckTests.Load(source), target);

    private static string Line(AnalysisResult analysis, string text) =>
        Assert.Single(analysis.Groups, group => group.Line.Contains(text, StringComparison.Ordinal)).Line;

    [Theory]
    [InlineData("pico", 0, 1, 2)]
    [InlineData("rp2350-zero", 0, 1, 2)]
    [InlineData("uno", 1, 0, 2)]
    [InlineData("promicro", 1, 0, 4)]
    [InlineData("bluepill", 9, 10, 8)]
    [InlineData("weact-h743", 9, 10, 12)]
    [InlineData("ch32v003-evt", 29, 30, 28)]
    [InlineData("stm8s103-board", 29, 30, 28)]
    [InlineData("esp32-devkitc", 1, 3, 4)]
    [InlineData("esp32c3-supermini", 21, 20, 4)]
    public void Every_member_passes_on_a_chip_with_the_line_control(string target, int tx, int rx, int driverEnable)
    {
        var description = Targets.Load(target);
        Assert.True(description.HasCapability("uartLine"));

        var analysis = Check(Every(tx, rx, driverEnable), description);

        Assert.True(analysis.IsSupported, analysis.Summary);
    }

    [Fact]
    public void A_target_without_it_refuses_each_member_by_name()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("no-line", """{ "inherits": "pico", "capabilities": { "uartLine": false } }""")));

        var analysis = Check(Every(0, 1, 2), targets.Load("no-line"));

        string[] members = ["Open with a frame format", "DriverEnable", "Sending", "WaitSent", "SendBreak", "BreakReceived"];
        Assert.Equal(members.Order(StringComparer.Ordinal),
            analysis.Groups.Select(group => group.Line["Uart.".Length..group.Line.IndexOf(" is not in", StringComparison.Ordinal)])
                .Order(StringComparer.Ordinal));
        var line = Line(analysis, "Uart.WaitSent");
        Assert.StartsWith("Uart.WaitSent is not in the runtime of the target 'no-line' yet (no \"uartLine\": true in its file): " +
            "1 place in Program.Main", line);
        Assert.EndsWith("A target whose runtime has Uart's frame formats, breaks, WaitSent, Sending and the driver-enable pin " +
            "says \"uartLine\": true (docs/hardware/uart.md lists the chips); on this one, open the port at 8N1.", line);
        // the old Open, 8N1, passes
        Assert.True(Check("ChipSharp.Hardware.Uart.Open(0, 0, 1, 9600);", targets.Load("no-line")).IsSupported);
    }

    [Theory]
    [InlineData("bluepill", "0, 9, 10, 9600", "0", 7, "1", "7 data bits, no parity and 1 stop bit (7N1)",
        "It sends 7E1, 7E2, 7O1, 7O2, 8N1, 8N2, 8E1, 8E2, 8O1 and 8O2 (data bits, parity N, E or O, stop bits).")]
    [InlineData("nrf52840-supermini", "0, 6, 8, 9600", "1", 8, "1", "8 data bits, odd parity and 1 stop bit (8O1)",
        "It sends 8N1, 8N2, 8E1 and 8E2 (data bits, parity N, E or O, stop bits).")]
    [InlineData("nrf52840-supermini", "0, 6, 8, 9600", "2", 7, "2", "7 data bits, even parity and 2 stop bits (7E2)",
        "It sends 8N1, 8N2, 8E1 and 8E2 (data bits, parity N, E or O, stop bits).")]
    [InlineData("ch32v003-evt", "0, 29, 30, 9600", "0", 7, "2", "7 data bits, no parity and 2 stop bits (7N2)",
        "It sends 7E1, 7E2, 7O1, 7O2, 8N1, 8N2, 8E1, 8E2, 8O1 and 8O2 (data bits, parity N, E or O, stop bits).")]
    public void A_format_the_chips_UART_does_not_send_is_refused_with_those_it_does(string target, string port, string parity,
        int dataBits, string stopBits, string format, string hint)
    {
        var analysis = Check(Format(port, parity, dataBits, stopBits), Targets.Load(target));

        var line = Line(analysis, "a frame format of");
        Assert.StartsWith($"a frame format of {format} (Uart.Open's parity, dataBits and stopBits) is not one the target " +
            $"'{target}' sends: 1 place in the top-level statements", line);
        Assert.EndsWith(hint, line);
    }

    [Fact]
    public void Nine_data_bits_and_values_outside_the_enums_are_refused_everywhere()
    {
        var pico = Targets.Load("pico");

        var nine = Line(Check(Format("0, 0, 1, 9600", "0", 9, "1"), pico), "data bits");
        Assert.StartsWith("9 data bits (Uart.Open's dataBits) is not a size ChipSharp's serial ports send", nine);
        Assert.EndsWith("They send 7 or 8 data bits a character. 9 is left out: the RP2040's, the RP2350's, the ESP32s' and " +
            "the nRF52840's UARTs have no 9-bit frames.", nine);
        Assert.StartsWith("5 data bits (Uart.Open's dataBits)", Line(Check(Format("0, 0, 1, 9600", "0", 5, "1"), pico), "data bits"));

        var parity = Line(Check(Format("0, 0, 1, 9600", "3", 8, "1"), pico), "is not a value");
        Assert.StartsWith("3 is not a value of Uart.Open's parity", parity);
        Assert.EndsWith("It is one of UartParity.None, UartParity.Odd and UartParity.Even.", parity);
        var stop = Line(Check(Format("0, 0, 1, 9600", "0", 8, "0"), pico), "is not a value");
        Assert.StartsWith("0 is not a value of Uart.Open's stopBits", stop);
        Assert.EndsWith("It is one of UartStopBits.One and UartStopBits.Two.", stop);

        // every format the Pico's PL011 sends passes
        foreach (var format in (string[])["7N1", "7N2", "7E1", "7E2", "7O1", "7O2", "8N1", "8N2", "8E1", "8E2", "8O1", "8O2"])
        {
            var letter = format[1] switch { 'N' => "0", 'O' => "1", _ => "2" };
            Assert.True(Check(Format("0, 0, 1, 9600", letter, format[0] - '0', format[2].ToString()), pico).IsSupported, format);
        }
    }

    [Fact]
    public void DriverEnable_needs_a_transmit_complete_interrupt_which_the_ESP8266_has_not()
    {
        var d1 = Targets.Load("d1-mini");
        Assert.Equal("false", d1.Capabilities["uartDriverEnable"]);

        var analysis = Check("ChipSharp.Hardware.Uart.Open(0, 1, 3, 9600);\nChipSharp.Hardware.Uart.DriverEnable(0, 5);", d1);

        var line = Line(analysis, "DriverEnable");
        Assert.StartsWith("Uart.DriverEnable needs a transmit-complete interrupt, and the target 'd1-mini' has none " +
            "(\"uartDriverEnable\": false): 1 place in the top-level statements", line);
        Assert.EndsWith("Switch the driver-enable pin in C#: Pin.Write(pin, true) before Uart.Write, then Uart.WaitSent(port) " +
            "and Pin.Write(pin, false).", line);
        // the rest of the line control is the ESP8266's
        Assert.True(Check("ChipSharp.Hardware.Uart.Open(0, 1, 3, 9600, ChipSharp.Hardware.UartParity.Even, 8, " +
            "ChipSharp.Hardware.UartStopBits.One);\nChipSharp.Hardware.Uart.WaitSent(0);", d1).IsSupported);
    }

    [Theory]
    [InlineData("WaitSent", "Uart.WaitSent(1);")]
    [InlineData("SendBreak", "Uart.SendBreak(1, 176, 12);")]
    [InlineData("DriverEnable", "Uart.DriverEnable(1, 4);")]
    [InlineData("BreakReceived", "on = Uart.BreakReceived(1);")]
    public void A_program_that_uses_Wifi_on_the_ESP32_S3_has_no_line_control_yet(string member, string call)
    {
        var source = $$"""
            using ChipSharp.Hardware;

            class Program
            {
                static volatile bool on;

                static void Main()
                {
                    Wifi.Connect("home", "secret", 10000);
                    Uart.Open(1, 17, 18, 9600);
                    {{call}}
                }
            }
            """;

        var analysis = Check(source, Targets.Load("esp32s3-devkitc"));

        Assert.StartsWith($"ChipSharp.Hardware.Uart.{member} is not in a program that uses Wifi on 'esp32s3-devkitc' yet: such " +
            $"a program is built with ESP-IDF, and ChipSharp's runtime there has no Uart.{member} yet",
            Line(analysis, $"Uart.{member} is not in a program"));
    }

    [Fact]
    public void PA12_is_the_USB_ports_on_the_H743_board_with_the_USB_console()
    {
        // weact-h743: USART1's own DE pin, which the UART switches itself; weact-h743-usb: the USB port's D+
        Assert.True(Check(Every(9, 10, 12), Targets.Load("weact-h743")).IsSupported);

        var analysis = Check(Every(9, 10, 12), Targets.Load("weact-h743-usb"));

        Assert.False(analysis.IsSupported);
        Assert.Contains(analysis.Groups, group => group.Line.Contains("PA12", StringComparison.Ordinal));
    }

    [Fact]
    public void Only_a_program_that_uses_it_gets_the_header_with_a_line_for_breaks_and_one_for_the_driver_enable_pin()
    {
        var pico = Targets.Load("pico");
        ChipSharp.Ir.TirModule Module(string source) => IlToTir.Lower(WholeProgramPass.Analyze(InterruptCheckTests.Load(source), pico));

        var plain = Module("ChipSharp.Hardware.Uart.Open(0, 0, 1, 9600);\nChipSharp.Hardware.Uart.WriteByte(0, 1);");
        var waits = Module("ChipSharp.Hardware.Uart.Open(0, 0, 1, 9600);\nChipSharp.Hardware.Uart.WaitSent(0);");
        var every = Module(Every(0, 1, 2));

        Assert.False(UartLineRuntime.UsedBy(plain));
        Assert.True(UartLineRuntime.UsedBy(waits));
        var header = Assert.Single(UartLineRuntime.FilesFor(waits));
        Assert.Equal(UartLineRuntime.HeaderFileName, header.FileName);
        Assert.DoesNotContain("#define CHIPSHARP_UART_BREAKS 1", header.Content);
        Assert.DoesNotContain("#define CHIPSHARP_UART_DRIVER_ENABLE 1", header.Content);
        var all = Assert.Single(UartLineRuntime.FilesFor(every)).Content;
        Assert.Contains("#define CHIPSHARP_UART_BREAKS 1", all);
        Assert.Contains("#define CHIPSHARP_UART_DRIVER_ENABLE 1", all);
        Assert.Equal(all, Assert.Single(UartLineRuntime.Files).Content);
        Assert.DoesNotContain("/* the program's uses */", all);
    }
}
