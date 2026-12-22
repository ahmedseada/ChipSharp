using System.Text;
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
/// UART1 and UART2, I2C and SPI in a program that uses Wifi, so built with ESP-IDF (Wi-Fi wave 2, piece E's first step,
/// E1: the handoff of 2026-12-20, section 10, "E. Peripherals in an ESP-IDF build"; the owner's order, E1 first, S3 first):
/// what the freestanding build has (ChipSharp.Hardware's Uart, I2c, Spi and the uart event: Esp32s3PeripheralTests,
/// Esp32PeripheralQemuTests) the ESP-IDF build has too, with the same pins, the same mistakes refused by chipsharp check
/// in the same words, and on the chip the same failures in the same words; ESP-IDF's driver components for the three
/// in the build of a program that uses them, and only then; the uart event's interrupt on the program's core (core 1,
/// allocated from its task: esp_intr_alloc allocates on the calling core); the sizes within the wave's budgets.
/// <para>
/// What Espressif's QEMU (esp_develop_9.2.2_20261109, the release ChipSharp uses: tests/ChipSharp.Tests/Qemu/QemuTools.cs)
/// can show, from its memory tree ("info mtree -f") and QOM tree of both machines, and its sources: the esp32s3 machine
/// has UART0, UART1 and UART2 (esp_soc.uart at 0x60000000, 0x60010000, 0x6002E000), the flash controller's SPI1
/// (ssi.esp32s3.spi at 0x60002000), the GPIO block (writes seen, no levels) and the interrupt matrix, and open_eth with
/// -nic; it has no I2C controller, no GP-SPI2 or GP-SPI3, no LEDC (their addresses are esp32s3.iomem, which reads 0 and drops
/// writes: QemuModelTests). The esp32 machine has UART0-2, I2C0 and I2C1 (esp32.i2c, a TMP105 on I2C0 at 0x48), SPI0-3
/// (ssi.esp32.spi), the LEDC and open_eth; RMT and PCNT are unimplemented devices. Espressif's hw/i2c/esp32_i2c.c raises
/// its interrupt (INT_RAW and INT_ENA: TRANS_COMPLETE at STOP, END_DETECT at END, ACK_ERR on a NACK), so ESP-IDF's
/// interrupt-driven I2C driver can run on the esp32 machine; hw/ssi/esp32_spi.c finishes a transaction inside the CMD
/// write, never raises an interrupt, has no DMA, and its SLAVE register always reads TRANS_DONE set, so on the esp32 machine
/// an SPI transfer ends only when polled (ESP-IDF's spi_ll_usr_is_done reads SLAVE.trans_done there:
/// esp_hal_gpspi/esp32/include/hal/spi_ll.h line 221) through the W0-W15 buffer, 64 bytes at a time. On the esp32s3 machine
/// ESP-IDF's poll reads DMA_INT_RAW's TRANS_DONE (esp_hal_gpspi/esp32s3/include/hal/spi_ll.h line 302) of a GP-SPI that is
/// not there, which reads 0: no SPI transfer is tried there, only Spi.Open's pins.
/// </para>
/// <para>
/// So: runs in QEMU esp32s3: UART1 and UART2 both ways and the uart event, their pins through the GPIO matrix and their
/// interrupt sources in core 1's matrix (QEMU's trace of register writes); UART0 shared with the console; the failures'
/// words; I2C's and SPI's pins through the matrix, and an I2C transfer that ends false, never hangs, with no controller.
/// Runs in QEMU esp32 (with D1): I2C with QEMU's TMP105, SPI2 and SPI3 transfers, UART1 and UART2 with the uart event on
/// the APP CPU. Build and link only: ESP-IDF's drivers linked, the budgets. Real board only (the owner's wave-3
/// checklist): every bus's real timing and speeds (the UARTs' baud, I2C's SCL, SPI's SCK and modes on a scope or a device),
/// a real I2C device and a real SPI device on the S3, an I2C device that holds the clock, SPI at 20 and 40 MHz, UART1 and
/// UART2 at 2,500,000 baud, Uart.DetectBaud on the ESP32, the three while Wi-Fi is joined and moving data (the radio's
/// interrupts on core 0, the program's on core 1).
/// </para>
/// <para>
/// Written before E1 by its test shell, every test skipped; E1 runs the ESP32-S3's (the QEMU and build tests as
/// [EspIdfFact] and [EspIdfTheory], skipped where ESP-IDF or QEMU is missing; the checks without tools plain). The classic
/// ESP32's stayed skipped until D1 (the ESP32's ESP-IDF build) and Wi-Fi wave 2's E2b (the ESP32's Uart, I2c and Spi in
/// that build) were there; they run now, as [EspIdfFact] and a plain [Theory] (wave 1's test agent, 2026-12-22).
/// </para>
/// <para>
/// When E1 lands, these existing assertions change (E1's implementer edits them; this shell does not):
/// tests/ChipSharp.Tests/EspIdf/EspIdfCheckTests.cs, the Kinds rows "UART1" (line 151), "I2C" (152) and "SPI" (153) of
/// In_a_Wifi_program_what_the_ESP_IDF_build_has_no_runtime_for_yet_is_refused_once_saying_so go (the three are taken
/// now); Several_kinds_in_one_Wifi_program_are_one_line_each (lines 186-201) uses I2c, Spi and Pwm and counts 3 lines:
/// it takes kinds still off (Pwm, Adc, PulseCounter), or counts 1; the class's summary (lines 15-17) lists them as
/// refused. tests/ChipSharp.Tests/EspIdf/EspIdfBuildTests.cs line 94, Assert.Equal("0", idf.Capabilities["uart"]), becomes
/// "3", and lines 102-109's sections gain "Serial ports", "The I2C buses" and "The SPI buses" (after "The console's port",
/// in the contract's order). C's guard test (EspIdfCheckTests' Every_guard_an_ESP_IDF_build_turns_off_is_one_the_check_refuses)
/// stays green as it is.
/// </para>
/// <para>
/// Ambiguities settled here: UART0 through Uart is the console's port in a Wifi program as on the freestanding S3 (the
/// block's "uart" is the chip's 3), rather than refused. The shell expected ESP-IDF's driver components (esp_driver_uart,
/// esp_driver_i2c, esp_driver_spi); E1 keeps the freestanding register code, on ESP-IDF's LL headers, its clocks under
/// ESP-IDF's lock and its interrupts from esp_intr_alloc on the program's core (src/ChipSharp.Runtime.EspIdf/
/// espidf_peripherals.h: the drivers' transfers wait for FreeRTOS's semaphores, which a program's [Interrupt] handler
/// and code with Interrupts.Off may not do, and the UART driver has no hook for the uart event), so the one test that
/// named the drivers' functions now says that none of them is linked; the rest hold either way.
/// </para>
/// </summary>
public sealed class EspIdfPeripheralsE1Tests : IDisposable
{
    /// <summary>The words of an ESP-IDF build's refusal of a kind it has no runtime for (EspIdfCheckTests).</summary>
    private const string NotInWifiProgram = " is not in a program that uses Wifi on ";

    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    public static TheoryData<string> S3Boards => new() { "esp32s3-devkitc", "esp32s3-n16r8" };

    // ---- chipsharp check, the ESP-IDF target ---------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(S3Boards))]
    public void In_a_Wifi_program_on_an_S3_board_the_check_takes_Uart_I2c_Spi_and_the_uart_event(string board)
    {
        // every member of the three a freestanding S3 program may call (the S3 has no "uartControl": Close and DetectBaud
        // are refused there with or without Wifi, below), on pins the DevKitC-1 and the N16R8 both leave a program
        var analysis = WholeProgramPass.Check(Load("""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static volatile int arrived;

                static void Main()
                {
                    Uart.Open(1, tx: 17, rx: 18, baud: 115_200);
                    Uart.Open(2, tx: 4, rx: 5, baud: 9600);
                    Uart.Write(1, "one\n"u8);
                    Uart.WriteByte(2, 65);
                    Span<byte> bytes = stackalloc byte[4];
                    Console.WriteLine(Uart.Read(1, bytes) + " " + Uart.ReadByte(2) + " " + Uart.Available(1));
                    Uart.Watch(2);
                    Uart.Unwatch(2);

                    I2c.Open(0, sda: 8, scl: 9, frequency: 400_000);
                    I2c.Open(1, sda: 1, scl: 2, frequency: 100_000);
                    Span<byte> register = stackalloc byte[1];
                    Span<byte> value = stackalloc byte[2];
                    Span<byte> found = stackalloc byte[8];
                    Console.WriteLine(I2c.Write(0, 0x3C, register) + " " + I2c.Read(0, 0x3C, value) + " " +
                        I2c.WriteRead(1, 0x68, register, value) + " " + I2c.Probe(0, 0x27) + " " + I2c.Scan(1, found));

                    Spi.Open(0, sck: 12, tx: 11, rx: 13, frequency: 20_000_000, mode: 0);
                    Spi.Open(1, sck: 39, tx: 40, rx: 41, frequency: 1_000_000, mode: 3);
                    Spi.Write(0, value);
                    Spi.Read(1, value);
                    Spi.Transfer(0, register, register);

                    if (Wifi.Connect("MyNetwork", "password", 10_000))
                    {
                        Console.WriteLine(Wifi.Address);
                    }

                    Wifi.Disconnect();
                }

                [Interrupt(Event.Uart)]
                static void Arrived() => arrived += Uart.Available(2);
            }
            """), Shipped.Load(board));

        Assert.True(analysis.IsSupported, analysis.Summary);
        Assert.DoesNotContain(analysis.Groups, group => group.Line.Contains(NotInWifiProgram, StringComparison.Ordinal));
    }

    /// <summary>
    /// Statements of the three on the DevKitC-1, and whether the freestanding check refuses them (the pins, buses, clocks
    /// and speeds of Esp32s3PeripheralTests' Check_refuses_the_pins_buses_clocks_and_speeds_the_DevKitC_1_does_not_have, and
    /// the S3's missing Uart.Close and DetectBaud: UartControlCheckTests).
    /// </summary>
    public static TheoryData<string, bool> Statements => new()
    {
        { "Uart.Open(1, tx: 17, rx: 18, baud: 100); Uart.Open(2, tx: 45, rx: 46, baud: 2_500_000);", false },
        { "Uart.Open(0, tx: 43, rx: 44, baud: 115_200);", false },
        { "I2c.Open(0, sda: 8, scl: 9, frequency: 400_000); I2c.Open(1, sda: 1, scl: 2, frequency: 1_000_000);", false },
        { "Spi.Open(0, sck: 12, tx: 11, rx: 13, frequency: 20_000_000, mode: 0); Spi.Open(1, sck: 39, tx: 40, rx: -1, frequency: 39_063, mode: 3);", false },
        { "I2c.Open(0, sda: 19, scl: 9, frequency: 100_000);", true },               // the USB port's D-
        { "I2c.Open(2, sda: 8, scl: 9, frequency: 100_000);", true },                // no I2C2
        { "Spi.Open(0, sck: 12, tx: 11, rx: 13, frequency: 40_000_000, mode: 0);", true },
        { "Spi.Open(2, sck: 12, tx: 11, rx: 13, frequency: 1_000_000, mode: 0);", true },
        { "Uart.Open(1, tx: 30, rx: 18, baud: 9600);", true },                        // the module's flash
        { "Uart.Open(0, tx: 17, rx: 18, baud: 9600);", true },                        // UART0 is GPIO 43 and 44
        { "Uart.Open(3, tx: 17, rx: 18, baud: 9600);", true },
        { "Uart.Open(2, tx: 17, rx: 18, baud: 5_000_000);", true },
        { "Uart.Open(1, tx: 17, rx: 18, baud: 9600); Uart.Close(1);", true },
        { "Uart.Open(1, tx: 17, rx: 18, baud: 9600); Console.WriteLine(Uart.DetectBaud(1, 1_000_000));", true },
    };

    [Theory]
    [MemberData(nameof(Statements))]
    public void A_Wifi_programs_problems_with_ports_buses_pins_clocks_and_speeds_are_the_freestanding_programs_word_for_word(
        string statements, bool refused)
    {
        // the same rules hold the constants of a Wifi program (its ESP-IDF build has the three now): what the freestanding
        // check says of a statement, the Wifi program's check says, line for line, and nothing more
        var target = Shipped.Load("esp32s3-devkitc");

        var wifi = Problems(Program(statements + " Wifi.Connect(\"MyNetwork\", \"password\");"), target);
        var freestanding = Problems(Program(statements), target);

        Assert.Equal(freestanding, wifi);
        Assert.Equal(refused, freestanding.Count > 0);
        Assert.DoesNotContain(wifi, line => line.Contains(NotInWifiProgram, StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(S3Boards))]
    public void The_ESP_IDF_target_of_each_S3_board_has_its_UARTs_I2C_and_SPI_and_still_refuses_what_it_turns_off(string board)
    {
        var target = Shipped.Load(board);

        var variant = EspIdfBuild.On(target, [EspIdfBuild.Wifi]);

        // the block's capabilities: the chip's three UARTs (UART0 the console's too), I2C, SPI; the uart event's line
        Assert.Equal(target.Capabilities["uart"], variant.Capabilities["uart"]);
        Assert.True(variant.HasCapability("i2c"));
        Assert.True(variant.HasCapability("spi"));
        Assert.True(HardwareContract.Has(variant, "interrupts.uart"));
        Assert.False(HardwareContract.Has(variant, "uartControl"));          // the S3's freestanding build has none either

        // what the runtime must define now (B's EspIdfRuntimeTests: every function of HardwareContract.For(variant))
        var sections = HardwareContract.For(variant).Select(function => function.Section).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("Serial ports", sections);
        Assert.Contains("The I2C buses", sections);
        Assert.Contains("The SPI buses", sections);
        Assert.DoesNotContain("Serial port control", sections);

        // C's guard test with E1's three on: what the block still turns off, the check refuses (EspIdfRules)
        var off = HardwareContract.Functions
            .Where(function => function.Guard is { } guard && !guard.StartsWith("interrupts.", StringComparison.Ordinal)
                && HardwareContract.Has(target, guard) && !HardwareContract.Has(variant, guard))
            .Select(function => function.Guard!).Distinct().Order(StringComparer.Ordinal).ToList();
        Assert.All(off, guard => Assert.Contains(guard, EspIdfRules.Capabilities));
        Assert.DoesNotContain("uart", off);
        Assert.DoesNotContain("i2c", off);
        Assert.DoesNotContain("spi", off);
    }

    [Theory]
    [MemberData(nameof(S3Boards))]
    public void Every_Wifi_program_of_an_S3_board_has_the_three_files_and_their_HAL_components_whatever_it_calls(string board)
    {
        // E1's REQUIRES decision: the glue's files and the generated component's REQUIRES come from the target, not from
        // what the program calls, so programs with and without a peripheral share one configured ESP-IDF build (the
        // toolchain's key) and a switch between them only links again; ESP-IDF's link drops what nothing calls
        var variant = EspIdfBuild.On(Shipped.Load(board), [EspIdfBuild.Wifi]);
        var runtime = new EspIdfXtensaRuntime();

        var glue = runtime.Glue(variant, [EspIdfBuild.Wifi]).Files.Select(file => file.FileName).ToList();

        // E1's three, then E2b's pulse counters and bit streams, then E2a's analog header with PWM and the ADC (the S3 has
        // no DAC), then E3's Storage and ConsolePort (and the N16R8's heap in its PSRAM), and their components (E2a's
        // esp_hal_ledc and esp_hal_ana_conv, E2b's esp_hal_pcnt and esp_hal_rmt, E3's esp_partition and esp_hal_usb)
        string[] psram = board == "esp32s3-n16r8" ? ["espidf_psram.c"] : [];
        Assert.Equal(["espidf_peripherals.h", "espidf_uart.c", "espidf_i2c.c", "espidf_spi.c", "espidf_pulse_counter.c",
            "espidf_bitstream.c", "espidf_analog.h", "espidf_pwm.c", "espidf_adc.c", "espidf_storage.c", "espidf_console_port.c",
            .. psram], glue.Skip(3));
        Assert.Equal(["esp_hal_i2c", "esp_hal_gpspi", "esp_hal_ledc", "esp_hal_ana_conv", "esp_hal_pcnt", "esp_hal_rmt",
                "esp_partition", "esp_hal_usb"],
            runtime.Components(variant, [EspIdfBuild.Wifi]));
        Assert.Equal(["esp_wifi", "esp_netif", "esp_event", "nvs_flash", "esp_hal_i2c", "esp_hal_gpspi", "esp_hal_ledc",
                "esp_hal_ana_conv", "esp_hal_pcnt", "esp_hal_rmt", "esp_partition", "esp_hal_usb", "esp_eth"],
            ChipSharp.Toolchain.EspIdf.EspIdfProject.Requires([EspIdfBuild.Wifi], "openeth", runtime.Components(variant, [EspIdfBuild.Wifi])));
        // the uart event's entry (esp32s3.json: "interrupts.uart" irq 5, cleared by espidf_uart.c's chipsharp_clear_uart_event)
        Assert.Contains("#define CHIPSHARP_UART_EVENT chipsharp_isr_irq5\n", EspIdfXtensaRuntime.TargetHeader(variant).Content,
            StringComparison.Ordinal);
    }

    /// <summary>A program of the three on each ESP32 board, on pins its table leaves (the DevKitC's; the ESP32-CAM's few).</summary>
    public static TheoryData<string, string> Esp32Statements => new()
    {
        {
            "esp32-devkitc",
            "Uart.Open(1, tx: 27, rx: 26, baud: 115_200); Uart.Open(2, tx: 25, rx: 4, baud: 9600); Uart.WriteByte(1, 65); " +
            "Uart.Close(1); Console.WriteLine(Uart.DetectBaud(2, 1_000_000)); " +
            "I2c.Open(0, sda: 21, scl: 22, frequency: 100_000); Console.WriteLine(I2c.Probe(0, 0x48)); " +
            "Spi.Open(1, sck: 18, tx: 23, rx: 19, frequency: 40_000_000, mode: 0); Spi.Write(1, new byte[] { 1 });"
        },
        {
            "esp32-cam",
            "Uart.Open(1, tx: 14, rx: 15, baud: 115_200); Uart.WriteByte(1, 65); Uart.Close(1); " +
            "I2c.Open(0, sda: 12, scl: 13, frequency: 100_000); Console.WriteLine(I2c.Probe(0, 0x48)); " +
            "Spi.Open(1, sck: 2, tx: 4, rx: -1, frequency: 1_000_000, mode: 0); Spi.Write(1, new byte[] { 1 });"
        },
    };

    [Theory]
    [MemberData(nameof(Esp32Statements))]
    public void In_a_Wifi_program_on_an_ESP32_board_the_check_takes_Uart_with_Close_and_DetectBaud_I2c_and_Spi(string board,
        string statements)
    {
        // the ESP32's freestanding build has Uart.Close and Uart.DetectBaud ("uartControl": esp32.json), so its ESP-IDF
        // build has them too (the brief: "close if the freestanding API has it")
        var target = Shipped.Load(board);

        var wifi = WholeProgramPass.Check(Load(Program(statements + " Wifi.Connect(\"MyNetwork\", \"password\");")), target);
        var variant = EspIdfBuild.On(target, [EspIdfBuild.Wifi]);

        Assert.True(wifi.IsSupported, wifi.Summary);
        Assert.True(HardwareContract.Has(variant, "uartControl"));
        Assert.Contains("Serial port control", HardwareContract.For(variant).Select(function => function.Section));
    }

    // ---- the build ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// A program for each of the three, and one that uses none (Esp32s3PeripheralTests' Uses, each reaching Wifi): the
    /// contract's Open function each defines (the glue has the three files in every program of the board; ESP-IDF's link
    /// drops what nothing calls), and the public functions of ESP-IDF's driver components none links (esp_driver_uart's
    /// uart_driver_install, esp_driver_i2c's i2c_new_master_bus, esp_driver_spi's spi_bus_initialize: see the class).
    /// </summary>
    public static TheoryData<string, string> Uses => new()
    {
        { "None", "Pin.Output(4);\nPin.Toggle(4);\nTiming.DelayMilliseconds(1);" },
        { "Uart", "Uart.Open(1, 17, 18, 9600);\nUart.WriteByte(1, 65);" },
        { "I2c", "I2c.Open(0, 8, 9, 100_000);\nI2c.Probe(0, 0x27);" },
        { "Spi", "Spi.Open(1, 39, 40, 41, 1_000_000, 0);\nSpan<byte> b = stackalloc byte[1];\nSpi.Write(1, b);" },
    };

    [EspIdfTheory]
    [MemberData(nameof(Uses))]
    public void A_Wifi_program_links_the_contracts_functions_of_the_peripherals_it_uses_and_no_other_and_no_ESP_IDF_driver(
        string part, string statements)
    {
        var build = EspIdfTestBuild.Build("using System;\nusing ChipSharp.Hardware;\n\n_ = Wifi.IsConnected;\n" + statements,
            Path.Combine(_scratch, "Uses" + part), network: "none", name: "Uses" + part);
        var symbols = ElfFile.Read(EspIdfTestBuild.Elf(build)).Symbols.Keys.ToHashSet(StringComparer.Ordinal);

        Assert.IsType<ChipSharp.Toolchain.EspIdf.EspIdfSizes>(build.Memory.EspIdf);
        Assert.Equal(part == "Uart", symbols.Contains("ChipSharp_Runtime_UartOpen"));
        Assert.Equal(part == "I2c", symbols.Contains("ChipSharp_Runtime_I2cOpen"));
        Assert.Equal(part == "Spi", symbols.Contains("ChipSharp_Runtime_SpiOpen"));
        // the register code on ESP-IDF's LL, not ESP-IDF's drivers (see the class): none of their functions is linked
        Assert.DoesNotContain("i2c_new_master_bus", symbols);
        Assert.DoesNotContain("spi_bus_initialize", symbols);
        Assert.DoesNotContain("uart_driver_install", symbols);
    }

    [EspIdfFact]
    public void A_Wifi_program_on_the_radio_with_the_three_stays_within_850_KB_and_64_KB_more_than_without_them()
    {
        // the wave's budget for a Wi-Fi program at ESP-IDF's defaults (the handoff, 9: at most 850 KB; 797,680 B measured
        // without peripherals), and the three drivers' share (an estimate of this shell's: ESP-IDF's UART, I2C master and
        // SPI master drivers with their GPIO and interrupt code; the measured value goes in the message)
        const string Radio = "using System;\nusing ChipSharp.Hardware;\n\nif (Wifi.Connect(\"MyNetwork\", \"password\"))\n{\n" +
            "    Console.WriteLine(Wifi.Address);\n}\n\nWifi.Disconnect();\n";
        var without = EspIdfTestBuild.Build(Radio, Path.Combine(_scratch, "Radio"), network: "wifi", name: "Radio");
        var with = EspIdfTestBuild.Build(Radio + """
            Uart.Open(1, tx: 17, rx: 18, baud: 115_200);
            Uart.WriteByte(1, 65);
            I2c.Open(0, sda: 8, scl: 9, frequency: 100_000);
            Console.WriteLine(I2c.Probe(0, 0x3C));
            Spi.Open(1, sck: 39, tx: 40, rx: 41, frequency: 1_000_000, mode: 0);
            Spi.Write(1, new byte[] { 1, 2, 3 });
            """, Path.Combine(_scratch, "RadioThree"), network: "wifi", name: "RadioThree");

        var size = new FileInfo(with.OutputPath).Length;
        var more = size - new FileInfo(without.OutputPath).Length;
        Assert.True(size <= 850 * 1024, $"the app image is {size:N0} bytes, over 850 KB");
        Assert.True(more <= 64 * 1024, $"the three take {more:N0} bytes more, over 64 KB");
    }

    // ---- in QEMU, the esp32s3 machine --------------------------------------------------------------------------------

    [EspIdfFact]
    public async Task Uart1_and_Uart2_send_and_receive_on_QEMUs_serial_ports_through_the_programs_pins_with_the_uart_event_on_its_core()
    {
        // Esp32s3PeripheralTests' program (chipsim's, there) in a Wifi program: UART1 on GPIO 17 and 18, UART2 on 39 and 40,
        // both ways on QEMU's -serial 1 and 2 (EspQemu's sockets), the bytes that waited run the uart event at Watch
        var folder = Path.Combine(_scratch, "qemu");
        var build = EspIdfTestBuild.Build("""
            using System;
            using ChipSharp.Hardware;

            _ = Wifi.IsConnected;
            Uart.Open(1, tx: 17, rx: 18, baud: 115_200);
            Uart.Open(2, tx: 39, rx: 40, baud: 9600);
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
            """, Path.Combine(_scratch, "Uarts"), network: "none", name: "Uarts");

        var run = await EspQemu.RunAsync(EspIdfTestBuild.Options(build, nic: false, milliseconds: 10_000) with
        {
            Sends = [new QemuSend(1, "abc"u8.ToArray(), 1500), new QemuSend(2, "xyz"u8.ToArray(), 1500)],
            Folder = folder,
            Trace = ["memory_region_ops_write"],
        });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("ready\r\ndone\r\n", Printed(run, "ready"));
        Assert.Equal("one\nbcd", Encoding.ASCII.GetString(run.UartOf(1)));
        Assert.Equal("two\nwxy", Encoding.ASCII.GetString(run.UartOf(2)));

        // the same pins as the freestanding build, through the GPIO matrix (ESP-IDF v6.1.1's soc/esp32s3 gpio_sig_map.h:
        // U1TXD_OUT_IDX and U1RXD_IN_IDX 15, U2TXD_OUT_IDX and U2RXD_IN_IDX 18; GPIO_FUNCn_OUT_SEL_CFG at 0x60004554 + 4n,
        // OUT_SEL bits 0-8; GPIO_FUNCm_IN_SEL_CFG at 0x60004154 + 4m, IN_SEL bits 0-5 and SEL, bit 7: esp32s3_registers.h)
        var writes = Writes(folder);
        Assert.Contains(writes, w => w.Address == OutSel(17) && (w.Value & 0x1FF) == 15);
        Assert.Contains(writes, w => w.Address == InSel(15) && (w.Value & 0x3F) == 18 && (w.Value & 0x80) != 0);
        Assert.Contains(writes, w => w.Address == OutSel(39) && (w.Value & 0x1FF) == 18);
        Assert.Contains(writes, w => w.Address == InSel(18) && (w.Value & 0x3F) == 40 && (w.Value & 0x80) != 0);

        // their interrupts on the program's core: UART1's and UART2's sources (ETS_UART1_INTR_SOURCE 28, UART2 29:
        // soc/esp32s3 interrupts.h) routed to a CPU interrupt in core 1's matrix (INTERRUPT_CORE1_UART1_INTR_MAP_REG
        // 0x600C2870, UART2 0x600C2874), never in core 0's (0x600C2070, 0x600C2074), which keep ETS_INVALID_INUM, 6
        Assert.Contains(writes, w => w.Address == 0x600C2870 && w.Value is not 6 and < 32);
        Assert.Contains(writes, w => w.Address == 0x600C2874 && w.Value is not 6 and < 32);
        Assert.All(writes.Where(w => w.Address is 0x600C2070 or 0x600C2074), w => Assert.Equal(6u, w.Value));
    }

    [EspIdfFact]
    public async Task Uart_port_0_is_the_consoles_UART0_too_as_on_the_freestanding_S3()
    {
        // the freestanding S3 shares UART0 between Uart and the console (Esp32s3PeripheralTests'
        // Uart_port_0_is_the_consoles_UART0_too_at_the_programs_speed_...): its bytes go out among the console's lines
        var build = EspIdfTestBuild.Build("""
            using System;
            using ChipSharp.Hardware;

            _ = Wifi.IsConnected;
            Uart.Open(0, tx: 43, rx: 44, baud: 115_200);
            Console.WriteLine("hi");
            Uart.Write(0, "ok"u8);
            Console.WriteLine("!");
            Console.WriteLine(Uart.Available(0));
            """, Path.Combine(_scratch, "Uart0"), network: "none", name: "Uart0");

        var run = await EspQemu.RunAsync(EspIdfTestBuild.Options(build, nic: false, milliseconds: 10_000));

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("hi\r\nok!\r\n0\r\n", Printed(run, "hi"));
    }

    /// <summary>
    /// The mistakes the runtime finds (the values come from the program's run, so the check sees no constant), each by the
    /// letter UART0 sends: a port, bus, pin, speed, clock, mode or address the S3 does not have, a port or bus not open,
    /// a transfer's lengths that differ (esp32s3_serial.c, espressif_i2c.c, espressif_spi.c: each message's words).
    /// </summary>
    public static TheoryData<char> Mistakes => new() { 'a', 'b', 'c', 'd', 'e', 'f', 'g', 'h', 'i', 'j', 'k', 'l', 'm', 'n', 'o', 'p' };

    [EspIdfTheory]
    [MemberData(nameof(Mistakes))]
    public async Task A_mistake_with_a_port_bus_pin_clock_or_address_stops_the_program_with_the_freestanding_builds_words(char mistake)
    {
        // one ESP-IDF build and one freestanding build of the same program for the whole theory (MistakeBuilds), each run
        // once a case with the case's letter on UART0; the freestanding S3 in QEMU says each message (its checks come
        // before any register QEMU lacks), and the ESP-IDF build says the same, then stops at its failure stop
        var (idf, freestanding) = MistakeBuilds.Value;
        var send = new QemuSend(0, [(byte)mistake], 1500);

        var idfRun = await EspQemu.RunAsync(EspIdfTestBuild.Options(idf, nic: false, milliseconds: 10_000) with { Sends = [send] });
        var freestandingRun = await EspQemu.RunAsync(EspQemu.OptionsFor(QemuMachine.Esp32s3, freestanding) with
        {
            Sends = [send with { AtMilliseconds = 200 }],
            Milliseconds = 5_000,
        });

        Assert.True(freestandingRun.Stop == QemuStop.Failed, freestandingRun.ToString());
        Assert.True(idfRun.Stop == QemuStop.Failed, idfRun.ToString());
        var expected = freestandingRun.Text[freestandingRun.Text.IndexOf("case ", StringComparison.Ordinal)..];
        Assert.StartsWith($"case {mistake}\r\nUnhandled exception. System.", expected, StringComparison.Ordinal);
        Assert.Equal(expected, Printed(idfRun, "case "));
        if (mistake == 'd')
        {
            Assert.Equal("case d\r\nUnhandled exception. System.InvalidOperationException: UART2 is not open: call " +
                "Uart.Open(2, tx, rx, baud) first.\r\n", expected);
        }
    }

    /// <summary>The program of <see cref="A_mistake_with_a_port_bus_pin_clock_or_address_stops_the_program_with_the_freestanding_builds_words"/>, with or without its Wifi line.</summary>
    private static string MistakeProgram(bool wifi) => $$"""
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static int zero;

            // a value of the run's: the check sees no constant
            static int V(int value) => value + zero;

            static void Main()
            {
                {{(wifi ? "_ = Wifi.IsConnected;" : "")}}
                Console.WriteLine("case?");
                var c = Console.Read();
                Console.WriteLine("case " + (char)c);
                Span<byte> three = stackalloc byte[3];
                Span<byte> two = stackalloc byte[2];
                switch (c)
                {
                    case 'a': Uart.Open(V(3), 17, 18, 9600); break;
                    case 'b': Uart.Open(1, V(17), V(17), 9600); break;
                    case 'c': Uart.Open(1, 17, 18, V(5_000_000)); break;
                    case 'd': Uart.WriteByte(V(2), 65); break;
                    case 'e': Uart.Open(0, V(17), 44, 9600); break;
                    case 'f': I2c.Open(V(2), 8, 9, 100_000); break;
                    case 'g': I2c.Open(0, V(8), V(8), 100_000); break;
                    case 'h': I2c.Open(0, 8, 9, V(5_000_000)); break;
                    case 'i': I2c.Probe(V(1), 0x3C); break;
                    case 'j': I2c.Open(0, 8, 9, 100_000); I2c.Probe(0, V(200)); break;
                    case 'k': Spi.Open(V(2), 12, 11, 13, 1_000_000, 0); break;
                    case 'l': Spi.Open(0, 12, 11, 13, 1_000_000, V(4)); break;
                    case 'm': Spi.Open(0, 12, 11, 13, V(40_000_000), 0); break;
                    case 'n': Spi.Write(V(1), three); break;
                    case 'o': Spi.Open(0, 12, 11, 13, 1_000_000, 0); Spi.Transfer(0, three, two); break;
                    case 'p': I2c.Open(0, V(22), 9, 100_000); break;
                }

                Console.WriteLine("not here");
            }
        }
        """;

    /// <summary>The mistakes' two builds, once for the tests' process: the ESP-IDF build (network none) and the freestanding ELF.</summary>
    private static readonly Lazy<(BuildResult Idf, string FreestandingElf)> MistakeBuilds = new(() =>
    {
        var folder = Path.Combine(Path.GetTempPath(), "chipsharp-tests", "e1-mistakes-" + Guid.NewGuid().ToString("N"));
        var idf = EspIdfTestBuild.Build(MistakeProgram(wifi: true), Path.Combine(folder, "idf"), network: "none", name: "Mistakes");
        var free = Path.Combine(folder, "freestanding");
        Directory.CreateDirectory(free);
        var dll = Path.Combine(free, "Mistakes.dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([MistakeProgram(wifi: false)], [PicoBuild.HardwareAssembly], "Mistakes"));
        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "esp32s3-devkitc",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(free, "out"),
            KeepIntermediates = true,
        });
        return (idf, Path.ChangeExtension(result.OutputPath, ".elf"));
    });

    [EspIdfFact]
    public async Task I2c_takes_its_pins_through_the_GPIO_matrix_and_a_transfer_with_QEMUs_missing_controller_is_false_and_never_hangs()
    {
        // QEMU's esp32s3 machine has no I2C controller (its registers read 0): a transfer says false within the bus's time,
        // as the contract has it ("a transfer never waits for ever"), and the program goes on; the pins are seen routed:
        // I2C0's SCL and SDA (I2CEXT0_SCL 89, I2CEXT0_SDA 90; I2C1's 91 and 92: esp32s3_chip.h ESP_I2C_SIGNAL_SCL/SDA,
        // gpio_sig_map.h) out on the pins and in from them, as the freestanding build's espressif_i2c.c connects both
        var folder = Path.Combine(_scratch, "qemu");
        var build = EspIdfTestBuild.Build("""
            using System;
            using System.Diagnostics;
            using ChipSharp.Hardware;

            _ = Wifi.IsConnected;
            Console.WriteLine("start");
            I2c.Open(0, sda: 8, scl: 9, frequency: 100_000);
            I2c.Open(1, sda: 1, scl: 2, frequency: 400_000);
            Span<byte> data = stackalloc byte[2];
            var t = Stopwatch.GetTimestamp();
            var probed = I2c.Probe(0, 0x3C);
            var wrote = I2c.Write(1, 0x68, data);
            var took = (long)Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            Console.WriteLine(probed + " " + wrote);
            Console.WriteLine(took < 1000);
            Console.WriteLine("done");
            """, Path.Combine(_scratch, "I2cPins"), network: "none", name: "I2cPins");

        var run = await EspQemu.RunAsync(EspIdfTestBuild.Options(build, nic: false, milliseconds: 10_000) with
        {
            Folder = folder,
            Trace = ["memory_region_ops_write"],
        });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("start\r\nFalse False\r\nTrue\r\ndone\r\n", Printed(run, "start"));
        var writes = Writes(folder);
        Assert.Contains(writes, w => w.Address == OutSel(8) && (w.Value & 0x1FF) == 90);
        Assert.Contains(writes, w => w.Address == OutSel(9) && (w.Value & 0x1FF) == 89);
        Assert.Contains(writes, w => w.Address == InSel(90) && (w.Value & 0x3F) == 8 && (w.Value & 0x80) != 0);
        Assert.Contains(writes, w => w.Address == InSel(89) && (w.Value & 0x3F) == 9 && (w.Value & 0x80) != 0);
        Assert.Contains(writes, w => w.Address == OutSel(1) && (w.Value & 0x1FF) == 92);
        Assert.Contains(writes, w => w.Address == OutSel(2) && (w.Value & 0x1FF) == 91);
        Assert.Contains(writes, w => w.Address == InSel(92) && (w.Value & 0x3F) == 1 && (w.Value & 0x80) != 0);
        Assert.Contains(writes, w => w.Address == InSel(91) && (w.Value & 0x3F) == 2 && (w.Value & 0x80) != 0);
    }

    [EspIdfFact]
    public async Task Spi_takes_its_pins_through_the_GPIO_matrix_as_the_freestanding_build_does()
    {
        // no transfer here: QEMU's esp32s3 machine has no GP-SPI2 or GP-SPI3 (see the class). The pins are none of FSPI's
        // own IO MUX pins (12, 11, 13: ESP-IDF routes those around the matrix), so both builds route them through it:
        // FSPICLK_OUT 101, FSPID_OUT 103, FSPIQ_IN 102; SPI3_CLK_OUT 66, SPI3_D_OUT 68, SPI3_Q_IN 67 (gpio_sig_map.h,
        // esp32s3_chip.h ESP_SPI_SIGNAL_SCK/MOSI/MISO)
        var folder = Path.Combine(_scratch, "qemu");
        var build = EspIdfTestBuild.Build("""
            using System;
            using ChipSharp.Hardware;

            _ = Wifi.IsConnected;
            Console.WriteLine("start");
            Spi.Open(0, sck: 4, tx: 5, rx: 6, frequency: 1_000_000, mode: 0);
            Spi.Open(1, sck: 39, tx: 40, rx: 41, frequency: 20_000_000, mode: 3);
            Console.WriteLine("opened");
            """, Path.Combine(_scratch, "SpiPins"), network: "none", name: "SpiPins");

        var run = await EspQemu.RunAsync(EspIdfTestBuild.Options(build, nic: false, milliseconds: 10_000) with
        {
            Folder = folder,
            Trace = ["memory_region_ops_write"],
        });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("start\r\nopened\r\n", Printed(run, "start"));
        var writes = Writes(folder);
        Assert.Contains(writes, w => w.Address == OutSel(4) && (w.Value & 0x1FF) == 101);
        Assert.Contains(writes, w => w.Address == OutSel(5) && (w.Value & 0x1FF) == 103);
        Assert.Contains(writes, w => w.Address == InSel(102) && (w.Value & 0x3F) == 6 && (w.Value & 0x80) != 0);
        Assert.Contains(writes, w => w.Address == OutSel(39) && (w.Value & 0x1FF) == 66);
        Assert.Contains(writes, w => w.Address == OutSel(40) && (w.Value & 0x1FF) == 68);
        Assert.Contains(writes, w => w.Address == InSel(67) && (w.Value & 0x3F) == 41 && (w.Value & 0x80) != 0);
    }

    // ---- in QEMU, the esp32 machine (with D1) -------------------------------------------------------------------------

    [EspIdfFact]
    public async Task I2c_writes_and_reads_QEMUs_TMP105_with_a_repeated_start_in_a_Wifi_program_on_the_ESP32()
    {
        // Esp32PeripheralQemuTests' TMP105 program (QEMU's hw/xtensa/esp32.c puts one at 0x48 on I2C0) in a Wifi program:
        // the configuration written and read back (pointer, a repeated start, the read), a NACK at 0x49 and 0x4a, I2C1 a
        // bus of its own without the sensor; the same text as the freestanding build's
        var folder = Path.Combine(_scratch, "qemu");
        var build = EspIdfEsp32.Build("""
            using System;
            using ChipSharp.Hardware;

            _ = Wifi.IsConnected;
            Console.WriteLine("start");
            I2c.Open(0, sda: 21, scl: 22, frequency: 100_000);
            I2c.Open(1, sda: 16, scl: 17, frequency: 400_000);
            Span<byte> pointer = stackalloc byte[1];
            Span<byte> value = stackalloc byte[1];
            Span<byte> temperature = stackalloc byte[2];
            Span<byte> config = stackalloc byte[2];
            pointer[0] = 1; // the configuration register
            config[0] = 1;
            config[1] = 0x60; // 12 bits
            Console.WriteLine(I2c.Write(0, 0x48, config));
            Console.WriteLine(I2c.WriteRead(0, 0x48, pointer, value) ? value[0] : -1);
            pointer[0] = 0; // the temperature
            Console.WriteLine(I2c.WriteRead(0, 0x48, pointer, temperature));
            Console.WriteLine(I2c.Probe(0, 0x48));
            Console.WriteLine(I2c.Probe(0, 0x49));
            Console.WriteLine(I2c.Write(0, 0x4a, config));
            Console.WriteLine(I2c.Probe(1, 0x48) ? "on I2C1 too" : "I2C1 empty");
            """, Path.Combine(_scratch, "Tmp105"), EspIdfEsp32.DevKitC, "none", "Tmp105");

        var run = await EspQemu.RunAsync(EspIdfEsp32.Options(build, nic: false, milliseconds: 10_000) with
        {
            Folder = folder,
            Trace = ["tmp105_write", "i2c_send"],
        });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("start\r\nTrue\r\n96\r\nTrue\r\nTrue\r\nFalse\r\nFalse\r\nI2C1 empty\r\n", Printed(run, "start"));
        Assert.Contains("send(addr:0x48) data:0x60", File.ReadAllText(Path.Combine(folder, "qemu.log")), StringComparison.Ordinal);
    }

    [EspIdfFact]
    public async Task Spi_transactions_end_on_QEMUs_SPI2_and_SPI3_and_move_64_bytes_at_a_time_in_a_Wifi_program_on_the_ESP32()
    {
        // Esp32PeripheralQemuTests' SPI program in a Wifi program: nothing on either bus, so a transfer reads zeros; QEMU's
        // SPI has no DMA and ends a transaction only when polled (see the class), so the 100 bytes go through the W0-W15
        // buffer in transactions of 64 and 36 bytes: SPI2's MOSI_DLEN (0x3FF64028) written 511 and 287, its CMD
        // (0x3FF64000) with USR (bit 18)
        var folder = Path.Combine(_scratch, "qemu");
        var build = EspIdfEsp32.Build("""
            using System;
            using ChipSharp.Hardware;

            _ = Wifi.IsConnected;
            Console.WriteLine("start");
            Span<byte> sent = stackalloc byte[100];
            Span<byte> got = stackalloc byte[100];
            for (var i = 0; i < sent.Length; i++)
            {
                // QEMU's SPI gives back what the bus answers only for a byte whose value is below the transaction's length
                // (esp32_spi_txrx_buffer compares the byte, not its index): 64, then 36 here
                sent[i] = (byte)(i % 30 + 1);
                got[i] = 0xff;
            }

            Spi.Open(1, sck: 18, tx: 23, rx: 19, frequency: 40_000_000, mode: 0);
            Spi.Transfer(1, sent, got);
            var zeros = true;
            for (var i = 0; i < got.Length; i++)
            {
                zeros &= got[i] == 0;
            }

            Console.WriteLine(zeros);
            Spi.Open(0, sck: 26, tx: 27, rx: 33, frequency: 1_000_000, mode: 3);
            Spi.Write(0, sent);
            Console.WriteLine("written");
            """, Path.Combine(_scratch, "Spi"), EspIdfEsp32.DevKitC, "none", "Spi");

        var run = await EspQemu.RunAsync(EspIdfEsp32.Options(build, nic: false, milliseconds: 10_000) with
        {
            Folder = folder,
            Trace = ["memory_region_ops_write"],
        });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("start\r\nTrue\r\nwritten\r\n", Printed(run, "start"));
        var writes = Writes(folder);
        Assert.Contains(writes, w => w.Address == 0x3FF64028 && w.Value == 511);
        Assert.Contains(writes, w => w.Address == 0x3FF64028 && w.Value == 287);
        Assert.Contains(writes, w => w.Address == 0x3FF64000 && (w.Value & (1u << 18)) != 0);
    }

    [EspIdfFact]
    public async Task Uart1_and_Uart2_send_and_receive_on_the_ESP32_through_the_programs_pins_with_the_uart_event_on_the_APP_CPU()
    {
        // Esp32PeripheralQemuTests' program in a Wifi program: UART1 on GPIO 27 and 26, UART2 on 25 and 4; the pins through
        // the matrix (soc/esp32 gpio_sig_map.h: U1TXD and U1RXD 17, U2TXD and U2RXD 198; GPIO_FUNCn_OUT_SEL_CFG at
        // 0x3FF44530 + 4n, GPIO_FUNCm_IN_SEL_CFG at 0x3FF44130 + 4m: esp32_registers.h); the sources (ETS_UART1_INTR_SOURCE
        // 35, UART2 36) in the APP CPU's matrix (DPORT_APP_UART1_INTR_MAP_REG 0x3FF002A4, UART2 0x3FF002A8), never the PRO
        // CPU's (0x3FF00190, 0x3FF00194), which keep 6
        var folder = Path.Combine(_scratch, "qemu");
        var build = EspIdfEsp32.Build("""
            using System;
            using ChipSharp.Hardware;

            _ = Wifi.IsConnected;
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
            """, Path.Combine(_scratch, "Uarts"), EspIdfEsp32.DevKitC, "none", "Uarts");

        var run = await EspQemu.RunAsync(EspIdfEsp32.Options(build, nic: false, milliseconds: 10_000) with
        {
            Sends = [new QemuSend(1, "abc"u8.ToArray(), 1500), new QemuSend(2, "xyz"u8.ToArray(), 1500)],
            Folder = folder,
            Trace = ["memory_region_ops_write"],
        });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("ready\r\ndone\r\n", Printed(run, "ready"));
        Assert.Equal("one\nbcd", Encoding.ASCII.GetString(run.UartOf(1)));
        Assert.Equal("two\nwxy", Encoding.ASCII.GetString(run.UartOf(2)));
        var writes = Writes(folder);
        Assert.Contains(writes, w => w.Address == 0x3FF44530 + 4 * 27 && (w.Value & 0x1FF) == 17);
        Assert.Contains(writes, w => w.Address == 0x3FF44130 + 4 * 17 && (w.Value & 0x3F) == 26 && (w.Value & 0x80) != 0);
        Assert.Contains(writes, w => w.Address == 0x3FF44530 + 4 * 25 && (w.Value & 0x1FF) == 198);
        Assert.Contains(writes, w => w.Address == 0x3FF44130 + 4 * 198 && (w.Value & 0x3F) == 4 && (w.Value & 0x80) != 0);
        Assert.Contains(writes, w => w.Address == 0x3FF002A4 && w.Value is not 6 and < 32);
        Assert.Contains(writes, w => w.Address == 0x3FF002A8 && w.Value is not 6 and < 32);
        Assert.All(writes.Where(w => w.Address is 0x3FF00190 or 0x3FF00194), w => Assert.Equal(6u, w.Value));
    }

    // ---- helpers -----------------------------------------------------------------------------------------------------

    /// <summary>The S3's GPIO_FUNCn_OUT_SEL_CFG: which signal drives GPIO <paramref name="pin"/>.</summary>
    private static uint OutSel(int pin) => 0x60004554u + 4u * (uint)pin;

    /// <summary>The S3's GPIO_FUNCm_IN_SEL_CFG: which pin the input signal <paramref name="signal"/> reads.</summary>
    private static uint InSel(int signal) => 0x60004154u + 4u * (uint)signal;

    /// <summary><paramref name="statements"/> as a program's Main, with ChipSharp.Hardware.</summary>
    private static string Program(string statements) => $$"""
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                {{statements}}
            }
        }
        """;

    /// <summary>The program in <paramref name="source"/>, with ChipSharp.Hardware, loaded for the whole-program pass.</summary>
    private static IlAssembly Load(string source) =>
        IlAssembly.Load(CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly], "EspIdfE1Check"), "EspIdfE1Check.dll");

    /// <summary>What chipsharp check says of <paramref name="source"/> on <paramref name="target"/>: its lines.</summary>
    private static List<string> Problems(string source, TargetDescription target) =>
        [.. WholeProgramPass.Check(Load(source), target).Groups.Select(group => group.Line)];

    /// <summary>
    /// What the program printed: UART0's bytes from the first <paramref name="first"/> on, without ESP-IDF's own log lines
    /// (esp_log's "L (time) tag: text").
    /// </summary>
    private static string Printed(QemuRun run, string first)
    {
        var all = Encoding.UTF8.GetString(run.Boot.Concat(run.Uart0).ToArray());
        var start = all.IndexOf(first, StringComparison.Ordinal);
        Assert.True(start >= 0, $"'{first}' is not on UART0:\n{run}");
        return IdfLogLine.Replace(all[start..], "");
    }

    private static readonly Regex IdfLogLine = new(@"^(\x1b\[[0-9;]*m)?[EWIDV] \(\d+\) [^\n]*\n", RegexOptions.Multiline);

    /// <summary>The 32-bit writes of QEMU's trace (memory_region_ops_write) in the folder's qemu.log.</summary>
    private static List<(uint Address, uint Value)> Writes(string folder) =>
    [
        .. File.ReadLines(Path.Combine(folder, "qemu.log")).Select(line => WriteLine.Match(line)).Where(m => m.Success)
            .Select(m => (Convert.ToUInt32(m.Groups[1].Value, 16), Convert.ToUInt32(m.Groups[2].Value, 16))),
    ];

    private static readonly Regex WriteLine = new(@"^memory_region_ops_write .* addr 0x([0-9a-f]+) value 0x([0-9a-f]+) size 4\b");
}
