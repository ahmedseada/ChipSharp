using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Runtime.Esp32s3;
using ChipSharp.Runtime.Stm32f411;
using ChipSharp.Runtime.Stm32h743;
using ChipSharp.Targets;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// SdBus (S1) in the whole-program pass and the build: the STM32H743 board, the Black Pill with the USB console, the
/// ESP32-S3 boards and (since the ESP32's SD bus) the ESP32 boards let a program use it, on the pins of their tables; the
/// Black Pill on USART1 refuses it with the reason (its data line 2 is the console's TX), every other with the general words; a program that uses Wifi on the S3 has no SD bus; a handler cannot use it; and only a program
/// that uses it gets the chip's SD host file.
/// </summary>
public sealed class SdBusCheckTests
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private static string Program(string pins, string more = "") => $$"""
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static readonly byte[] Block = new byte[512];
            static volatile int got;

            static void Main()
            {
                SdBus.Open({{pins}});
                got = SdBus.Clock(400_000);
                SdBus.Width(4);
                if (SdBus.Command(8, 0x1AA, SdResponse.Short) == SdBusResult.Done)
                {
                    got = (int)SdBus.Response(0);
                }

                got = (int)SdBus.Read(17, 0, Block);
                SdBus.Close();
                {{more}}
            }
        }
        """;

    private static AnalysisResult Check(string source, string target) =>
        WholeProgramPass.Check(InterruptCheckTests.Load(source), Targets.Load(target));

    private static string Line(AnalysisResult analysis, string text) =>
        Assert.Single(analysis.Groups, group => group.Line.Contains(text, StringComparison.Ordinal)).Line;

    [Theory]
    [InlineData("weact-h743", "44, 50, 40, 41, 42, 43")]
    [InlineData("weact-h743-usb", "44, 50, 40, 41, 42, 43")]
    [InlineData("blackpill-f411-usb", "31, 6, 23, 8, 9, 21")]
    [InlineData("esp32s3-devkitc", "14, 15, 2, 4, 12, 13")]
    [InlineData("esp32s3-n16r8", "14, 15, 2, 4, 12, 13")]
    [InlineData("esp32-devkitc", "14, 15, 2, 4, 12, 13")]   // since the ESP32's SD bus: the host's second slot, its own pins
    [InlineData("esp32-cam", "14, 15, 2, 4, 12, 13")]
    public void The_boards_with_an_SD_host_let_a_program_use_it_on_their_pins(string target, string pins)
    {
        var analysis = Check(Program(pins), target);

        Assert.True(analysis.IsSupported, analysis.Summary);
        Assert.True(Targets.Load(target).HasCapability("sdBus"));
    }

    [Theory]
    [InlineData("blackpill-f411", "The chip has one, but its data line 2 can only be PA9, this board's console (USART1's TX): " +
        "build the program for blackpill-f411-usb, the same board with its console on the USB port. An SdCard on the SPI bus " +
        "works on both.")]
    public void A_board_whose_chip_has_one_it_cannot_use_says_why(string target, string why)
    {
        var analysis = Check(Program("14, 15, 2, 4, 12, 13"), target);

        var line = Line(analysis, "needs a chip with an SD host controller");
        Assert.StartsWith("ChipSharp.Hardware.SdBus (SdCardSdio's bus) needs a chip with an SD host controller on a board that " +
            $"leaves its pins free, and the target '{target}' has none (no \"sdBus\": true in its file): 7 places in " +
            "Program.Main", line);
        Assert.EndsWith(why, line);
    }

    [Theory]
    [InlineData("pico")]
    [InlineData("uno")]
    [InlineData("bluepill")]
    [InlineData("host")]
    public void Any_other_target_refuses_it_naming_the_SD_card_on_SPI(string target)
    {
        var analysis = Check(Program("14, 15, 2, 4, 12, 13"), target);

        Assert.EndsWith("Build the program for a board that has one (docs/hardware/sd-bus.md lists them), or use the same card on " +
            "an SPI bus, on any board: ChipSharp.Components' SdCard, with Fat and ExFat over it as they are.",
            Line(analysis, "needs a chip with an SD host controller"));
    }

    [Fact]
    public void A_pin_that_is_not_the_lines_is_refused()
    {
        var analysis = Check(Program("45, 50, 40, 41, 42, 43"), "weact-h743");

        Assert.False(analysis.IsSupported);
        Assert.Contains("weact-h743", Line(analysis, "the SD bus's clock"));
    }

    [Fact]
    public void A_program_that_uses_Wifi_on_the_ESP32_S3_has_no_SD_bus()
    {
        var analysis = Check(Program("14, 15, 2, 4, 12, 13", "Wifi.Connect(\"home\", \"secret\", 10000);"), "esp32s3-devkitc");

        Assert.StartsWith("ChipSharp.Hardware.SdBus is not in a program that uses Wifi on 'esp32s3-devkitc' yet: such a program " +
            "is built with ESP-IDF, and ChipSharp's runtime there has no SD bus yet", Line(analysis, "is not in a program that uses Wifi"));
    }

    [Fact]
    public void A_handler_cannot_use_the_SD_bus()
    {
        const string InHandler = """
            using ChipSharp.Hardware;

            class Program
            {
                static volatile int got;

                static void Main()
                {
                    SdBus.Open(44, 50, 40, 41, 42, 43);
                    Timing.EveryMilliseconds(10);
                }

                [Interrupt(Event.Timer)]
                static void Tick() => got = (int)SdBus.Command(13, 0, SdResponse.Short);
            }
            """;

        var line = Assert.Single(Check(InHandler, "weact-h743").Groups).Line;

        Assert.StartsWith("an interrupt handler cannot use the SD bus (SdBus's members, an SdCardSdio)", line);
        Assert.EndsWith("They wait for the card, up to 600 ms for a block it writes, and the handler may have come in the middle " +
            "of a block: set a static volatile field in the handler and use the card in Main.", line);
    }

    [Fact]
    public void Only_a_program_that_uses_it_gets_the_chips_SD_host_file()
    {
        var h743 = Targets.Load("weact-h743");
        var uses = IlToTir.Lower(WholeProgramPass.Analyze(InterruptCheckTests.Load(Program("44, 50, 40, 41, 42, 43")), h743));
        var plain = IlToTir.Lower(WholeProgramPass.Analyze(InterruptCheckTests.Load("System.Console.WriteLine(1);"), h743));

        Assert.True(SdBusRuntime.UsedBy(uses));
        Assert.False(SdBusRuntime.UsedBy(plain));
        Assert.Empty(SdBusRuntime.Files(new Stm32h743Runtime(), plain, h743));
        Assert.NotEmpty(SdBusRuntime.Files(new Stm32h743Runtime(), uses, h743));
        Assert.Equal([Stm32f411Runtime.SdBusFileName],
            SdBusRuntime.Files(new Stm32f411Runtime(), uses, Targets.Load("blackpill-f411-usb")).Select(file => file.FileName));
        Assert.Empty(SdBusRuntime.Files(new Stm32f411Runtime(), uses, Targets.Load("blackpill-f411")));
        // the ESP32-S3's and the ESP32's: the Espressif layer's two headers they share, then the chip's own
        Assert.Equal(["espressif_sdmmc.h", "espressif_sdmmc_bus.h", Esp32s3Runtime.SdBusFileName],
            SdBusRuntime.Files(new Esp32s3Runtime(), uses, Targets.Load("esp32s3-devkitc")).Select(file => file.FileName));
    }
}
