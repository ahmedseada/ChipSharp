using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Runtime.Stm32h743;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Renode;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Ethernet;

/// <summary>
/// Native Ethernet B: the STM32H743 boards with an Ethernet port, the NUCLEO-H743ZI2 (its chip the STM32H743ZI) and the
/// WeAct MiniSTM32H743 with a LAN8720 module. What the board files say and what the runtime writes of them (the board's
/// header for a board that differs from the WeAct's: its HSE, its console, its package's ports; the Ethernet port's pins
/// and DMA memory), that the WeAct boards' builds have no board header (so their images are as before), and the Nucleo's
/// console on USART3 at 400 MHz from its 8 MHz bypass clock in Renode's STM32H743.
/// </summary>
public sealed class Stm32h743EthernetTests(ITestOutputHelper output) : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>The Ethernet port's pins on each board, port * 16 + bit (UM2407 Table 13; the LAN8720 module's wiring).</summary>
    public static TheoryData<string, int[]> Boards() => new()
    {
        { "nucleo-h743zi2", [1, 2, 7, 33, 36, 37, 107, 109, 29] },
        { "weact-h743-lan8720", [1, 2, 7, 33, 36, 37, 27, 28, 29] },
    };

    [Theory]
    [MemberData(nameof(Boards))]
    public void An_Ethernet_board_names_its_port_and_leaves_none_of_its_pins_to_a_program(string board, int[] port)
    {
        var target = Shipped.Load(board);

        Assert.True(target.HasCapability("ethernet"));
        Assert.True(target.HasCapability("net"));
        Assert.Equal("832K", target.Capabilities["heap"]);
        Assert.Equal(new MemoryRegion(0x30040000, 32 * 1024), target.Memory["sram3"]);
        foreach (var function in (string[])["pin", "pinEvent", "adc", "pwm"])
        {
            var pins = ((JsonArray)target.Settings["pinFunctions"]![function]!).Select(pin => (int)pin!).ToList();
            Assert.True(!pins.Intersect(port).Any(), $"{board}'s {function} has an Ethernet pin");
        }

        var header = Stm32h743Runtime.EthernetBoardHeader(target).Content;
        Assert.Contains($"#define STM32H743_ETH_TX_EN {port[6]}\n#define STM32H743_ETH_TXD0 {port[7]}\n#define STM32H743_ETH_TXD1 {port[8]}\n",
            header, StringComparison.Ordinal);
        Assert.Contains("#define STM32H743_ETH_PHY_ADDRESS -1\n#define STM32H743_ETH_RAM 0x30040000u\n", header, StringComparison.Ordinal);
    }

    [Fact]
    public void The_Nucleos_header_says_its_8_MHz_clock_from_outside_its_console_on_USART3_and_its_ports_F_and_G()
    {
        var header = Stm32h743Runtime.BoardHeader(Shipped.Load("nucleo-h743zi2"));

        Assert.NotNull(header);
        Assert.Equal("stm32h743_board.h", header.FileName);
        // 8 MHz / 2 = 4 MHz into PLL1, * 200 = the 800 MHz VCO the crystal's 25 MHz / 5 * 160 gives on the WeAct
        Assert.EndsWith("#define STM32H743_PIN_LAST 111\n#define STM32H743_GPIO_FG 1\n#define STM32H743_BOARD_PLL_M 2u\n" +
            "#define STM32H743_BOARD_PLL_N 200u\n#define STM32H743_HSE_BYPASS 1\n#define STM32H743_UART0_USART3 1\n", header.Content);
        Assert.Equal([56], ((JsonArray)Shipped.Load("nucleo-h743zi2").Settings["pinFunctions"]!["uart0.tx"]!).Select(p => (int)p!));
    }

    [Theory]
    [InlineData("weact-h743")]
    [InlineData("weact-h743-usb")]
    [InlineData("weact-h743-lan8720")]
    [InlineData("stm32h743vi")]
    public void A_WeAct_board_has_no_board_header_so_its_build_is_as_before(string board)
    {
        Assert.Null(Stm32h743Runtime.BoardHeader(Shipped.Load(board)));
        Assert.DoesNotContain(new Stm32h743Runtime().Startup(Shipped.Load(board)).Files,
            file => file.FileName == Stm32h743Runtime.BoardHeaderFileName);
    }

    [Fact]
    public void A_board_header_refuses_what_the_runtime_cannot_do()
    {
        var folder = TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("hse-9", """{ "inherits": "nucleo-h743zi2", "hse": { "hz": 9000000, "bypass": true } }"""),
            ("usart2", """{ "inherits": "nucleo-h743zi2", "uart0": { "usart": 2 } }"""));
        var loader = new TargetLoader(folder);

        Assert.Equal("Target 'hse-9': an HSE of 9000000 Hz cannot bring PLL1's VCO to 800 MHz from 4 to 8 MHz in.",
            Assert.Throws<ChipSharpException>(() => Stm32h743Runtime.BoardHeader(loader.Load("hse-9"))).Message);
        Assert.Equal("Target 'usart2': 'uart0.usart' is 2; serial port 0 is USART1 or USART3.",
            Assert.Throws<ChipSharpException>(() => Stm32h743Runtime.BoardHeader(loader.Load("usart2"))).Message);
    }

    /// <summary>
    /// The NUCLEO-H743ZI2 on Renode's STM32H743 as the WeAct's machine is (RenodeMachine.H743), but for the board's HSE (the
    /// ST-LINK's 8 MHz, which the RCC's model takes as a bypass clock the same) and its console, USART3 at 0x40004800 clocked
    /// by its kernel clock, rcc_pclk1's 100 MHz (USART234578SEL's reset value).
    /// </summary>
    internal static RenodeMachine Nucleo { get; } = RenodeMachine.H743 with
    {
        Target = "nucleo-h743zi2",
        Overlay = RenodeMachine.H743.Overlay.Replace("hseFrequency: 25000000", "hseFrequency: 8000000", StringComparison.Ordinal)
            + "\n\nusart3:\n    frequency: 100000000\n",
        Uarts = [new(0, "usart3", 0x4000480C, 100_000_000)],
    };

    [RenodeFact]
    public async Task The_Nucleo_writes_its_console_on_USART3_and_keeps_time_at_400_MHz_from_its_bypass_clock()
    {
        var folder = Path.Combine(_scratch, "console");
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, "Console.dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile(["""
            using System;
            using System.Diagnostics;
            using ChipSharp.Hardware;

            Console.WriteLine("hello from the Nucleo");
            var start = Stopwatch.GetTimestamp();
            Timing.DelayMilliseconds(250);
            var took = (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            Console.WriteLine(took >= 249 && took <= 252 ? "the delay took 250 ms" : "the delay took " + took + " ms");
            Pin.Output(16);
            Pin.Write(16, true);
            Console.WriteLine("LD1 on");
            """], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Console"));
        var build = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "nucleo-h743zi2",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"),
        });

        var run = await RenodeRun.RunAsync(new RenodeOptions(Nucleo, build.OutputPath, 2000), Path.Combine(folder, "renode"));
        output.WriteLine(run.ToString());

        Assert.Equal("hello from the Nucleo\r\nthe delay took 250 ms\r\nLD1 on\r\n", run.Text());
        Assert.Contains(run.Events, e => e.Kind == "baud" && e.Number == 0 && e.Value == "115207");
    }
}
