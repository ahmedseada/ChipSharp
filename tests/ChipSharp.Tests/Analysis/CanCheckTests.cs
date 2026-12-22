using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Runtime.Stm32f103;
using ChipSharp.Targets;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// Native CAN in the whole-program pass and the build: the chips with a controller of their own (the ESP32 family's TWAI,
/// the Blue Pill's bxCAN, the H743's FDCAN) let a program use every member; every other refuses Can naming an MCP2515
/// module and those chips; bluepill-usb says the bxCAN shares its SRAM with the USB console; each constant is checked
/// against the target's "can" block (the bus, the bitrates it makes exactly, the pins and their pairs, the filters, the
/// ids and the mode); a program that uses Wifi has none; and only a program that uses Can gets its files.
/// </summary>
public sealed class CanCheckTests
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private static string Every(string open) => $$"""
        using ChipSharp.Hardware;

        class Program
        {
            static volatile int got;

            static void Main()
            {
                Can.Open({{open}}, CanMode.Loopback);
                Can.Filter(0, 0, 512, 0x7F8);
                Can.FilterExtended(0, 1, 77777, CanFrame.MaxExtendedId);
                Can.AcceptAll(0);
                Can.Send(0, 100, 1, 2, 3);
                Can.SendExtended(0, 77777, 4);
                if (Can.Available(0) > 0 && Can.Receive(0, out var frame))
                {
                    got = frame.Id + frame.Length;
                }

                got = (int)Can.State(0) + Can.TransmitErrors(0) + Can.ReceiveErrors(0) + Can.Lost(0);
                Can.Recover(0);
                Can.Close(0);
            }
        }
        """;

    private static string Calls(string calls) => $$"""
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                {{calls}}
            }
        }
        """;

    private static AnalysisResult Check(string source, string target) =>
        WholeProgramPass.Check(InterruptCheckTests.Load(source), Targets.Load(target));

    private static string Line(AnalysisResult analysis, string text) =>
        Assert.Single(analysis.Groups, group => group.Line.Contains(text, StringComparison.Ordinal)).Line;

    [Theory]
    [InlineData("bluepill", "0, 12, 11, 500000")]
    [InlineData("weact-h743", "0, 25, 24, 500000")]
    [InlineData("weact-h743", "1, 22, 21, 125000")]
    [InlineData("esp32-devkitc", "0, 4, 5, 500000")]
    [InlineData("esp32s3-devkitc", "0, 4, 5, 1000000")]
    [InlineData("esp32c3-supermini", "0, 4, 5, 250000")]
    [InlineData("esp32c5-devkitc", "1, 4, 5, 500000")]
    [InlineData("esp32c6-supermini", "0, 4, 5, 800000")]
    public void The_chips_with_a_controller_of_their_own_let_a_program_use_every_member(string target, string open)
    {
        var analysis = Check(Every(open), target);

        Assert.True(analysis.IsSupported, analysis.Summary);
    }

    [Theory]
    [InlineData("pico")]
    [InlineData("uno")]
    [InlineData("rp2350-zero")]
    [InlineData("nrf52840-supermini")]
    [InlineData("blackpill-f411")]
    [InlineData("host")]
    public void A_target_without_one_names_an_MCP2515_module_and_the_chips_that_have_one(string target)
    {
        var analysis = Check(Every("0, 4, 5, 500000"), target);

        var line = Line(analysis, "Can needs a CAN controller");
        Assert.StartsWith($"ChipSharp.Hardware.Can needs a CAN controller of the chip's own, and the target '{target}' has none: ",
            line);
        Assert.Contains(" places in Program.Main", line);
        Assert.EndsWith($"'{target}' has no CAN controller; an MCP2515 module on SPI gives one. These chips have one of their own: " +
            "the ESP32, ESP32-S3, ESP32-C3, ESP32-C5 and ESP32-C6 (their TWAI), the Blue Pill's STM32F103 (bxCAN) and the " +
            "STM32H743 (FDCAN).", line);
    }

    [Fact]
    public void Bluepill_usb_has_none_as_its_bxCAN_shares_the_USB_consoles_SRAM()
    {
        var analysis = Check(Every("0, 12, 11, 500000"), "bluepill-usb");

        var line = Line(analysis, "is not on the target 'bluepill-usb'");
        Assert.StartsWith("ChipSharp.Hardware.Can is not on the target 'bluepill-usb', whose console is the chip's USB port: the " +
            "STM32F103's bxCAN and its USB share their 512 bytes of SRAM and cannot run together (RM0008 Rev 21, 24.1)", line);
        Assert.EndsWith("Build the program for the same board with its console on its serial port (the Blue Pill's 'bluepill': " +
            "USART1, PA9 and PA10, through a USB-UART adapter), where the CAN controller is the program's.", line);
    }

    [Theory]
    [InlineData("esp32-devkitc", 10000)]
    [InlineData("weact-h743", 800000)]
    [InlineData("bluepill", 33333)]
    public void A_bitrate_the_chip_does_not_make_exactly_is_refused(string target, int bitrate)
    {
        var analysis = Check(Calls($"Can.Open(0, {(target == "bluepill" ? "12, 11" : target == "weact-h743" ? "25, 24" : "4, 5")}, " +
            $"{bitrate});"), target);

        var line = Line(analysis, "a CAN bitrate of");
        Assert.StartsWith($"a CAN bitrate of {bitrate} bits per second (Can.Open's bitrate) is not one target '{target}' makes", line);
        Assert.EndsWith(": the standard bitrates its clock makes exactly.", line);
    }

    [Fact]
    public void The_bus_the_filter_the_ids_and_the_mode_must_exist()
    {
        Assert.StartsWith("CAN bus 1 (Can.Open's bus) does not exist on target 'esp32c3-supermini'",
            Line(Check(Calls("Can.Open(1, 4, 5, 500000);"), "esp32c3-supermini"), "CAN bus 1"));
        Assert.EndsWith("It has one CAN bus, bus 0.",
            Line(Check(Calls("Can.Open(1, 4, 5, 500000);"), "esp32c3-supermini"), "CAN bus 1"));

        var filter = Line(Check(Calls("Can.Filter(0, 8, 1, 2047);"), "bluepill"), "CAN filter 8");
        Assert.StartsWith("CAN filter 8 (Can.Filter's filter) does not exist", filter);
        Assert.EndsWith("A bus has filters 0 to 7 (Can.FilterCount).", filter);

        var id = Line(Check(Calls("Can.Send(0, 2048, 1);"), "bluepill"), "CAN id 2048");
        Assert.StartsWith("CAN id 2048 (", id);
        Assert.Contains("is not a standard frame's", id);
        Assert.EndsWith("A standard id has 11 bits: 0 to 2047 (CanFrame.MaxStandardId); Can.SendExtended and Can.FilterExtended " +
            "take a 29-bit id.", id);
        Assert.EndsWith("An extended id has 29 bits: 0 to 536870911 (CanFrame.MaxExtendedId).",
            Line(Check(Calls("Can.SendExtended(0, 536870912, 1);"), "bluepill"), "CAN id 536870912"));

        var mode = Line(Check(Calls("Can.Open(0, 12, 11, 500000, (CanMode)3);"), "bluepill"), "CAN mode 3");
        Assert.StartsWith("CAN mode 3 (Can.Open's mode) does not exist", mode);
        Assert.EndsWith("The mode is CanMode.Normal, CanMode.Loopback or CanMode.ListenOnly.", mode);
    }

    [Fact]
    public void The_pins_must_be_the_buses_and_the_Blue_Pills_go_in_pairs()
    {
        var tx = Line(Check(Calls("Can.Open(0, 9, 11, 500000);"), "bluepill"), "is not a TX pin");
        Assert.Contains("is not a TX pin of CAN bus 0 (Can.Open's tx) on target 'bluepill'", tx);

        var pair = Line(Check(Calls("Can.Open(0, 12, 24, 500000);"), "bluepill"), "are not a pair");
        Assert.Contains("are not a pair of CAN bus 0's pins (Can.Open's tx and rx) on target 'bluepill'", pair);
        Assert.EndsWith("(AFIO's remap moves both).", pair);
        Assert.True(Check(Calls("Can.Open(0, 25, 24, 500000);"), "bluepill").IsSupported);
    }

    [Fact]
    public void A_program_that_uses_Wifi_has_no_CAN_yet()
    {
        var analysis = Check(Calls("Wifi.Connect(\"home\", \"secret\", 10000);\n        Can.Open(0, 4, 5, 500000);"),
            "esp32s3-devkitc");

        Assert.StartsWith("ChipSharp.Hardware.Can is not in a program that uses Wifi on 'esp32s3-devkitc' yet: such a program is " +
            "built with ESP-IDF, and ChipSharp's runtime there has no driver of the TWAI controller (Can) yet",
            Line(analysis, "is not in a program that uses Wifi"));
    }

    [Fact]
    public void Only_a_program_that_uses_Can_gets_the_shared_header_and_the_chips_file()
    {
        var bluepill = Targets.Load("bluepill");
        var uses = IlToTir.Lower(WholeProgramPass.Analyze(InterruptCheckTests.Load(Every("0, 12, 11, 500000")), bluepill));
        var plain = IlToTir.Lower(WholeProgramPass.Analyze(InterruptCheckTests.Load("System.Console.WriteLine(1);"), bluepill));

        Assert.True(CanRuntime.UsedBy(uses));
        Assert.False(CanRuntime.UsedBy(plain));
        Assert.Empty(CanRuntime.Files(new Stm32f103Runtime(), plain, bluepill));
        Assert.Equal([CanRuntime.HeaderFileName, Stm32f103Runtime.CanFileName],
            CanRuntime.Files(new Stm32f103Runtime(), uses, bluepill).Select(file => file.FileName));
        Assert.Equal(["1", "2", "2"], ((string[])["esp32c3-supermini", "esp32c5-devkitc", "weact-h743"])
            .Select(name => Targets.Load(name).Capabilities["can"]));
    }
}
