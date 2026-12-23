using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Runtime.EspIdf;
using ChipSharp.Setup;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.EspIdf;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// The ESP-IDF build of the RISC-V chips, the ESP32-C3, C6 and C5 (Wi-Fi wave 2's piece D2), without building: the target
/// their chip files' "espIdf" blocks make of a board (the runtime "espidf-riscv", the C5 at 160 MHz, ESP-IDF's GCC for
/// RISC-V, the offsets, what the blocks turn off), the runtime's files (the Xtensa runtime's portable and feature files,
/// its own glue, the peripherals' files with their RISC-V branches), its header written for the target, its sdkconfig lines,
/// its components, every function of each board's ESP-IDF contract defined once, the GCC setup installs for it, and the
/// sizes read from the RISC-V chips' layouts of esp_idf_size. The builds and the QEMU runs are EspIdfRiscvQemuTests'.
/// </summary>
public sealed partial class EspIdfRiscvRuntimeTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>The boards of the three chips, each with its ESP-IDF target's chip, clock and bootloader offset.</summary>
    public static TheoryData<string, string, string, string> Boards => new()
    {
        { "esp32c3-supermini", "esp32c3", "160000000", "0x0" },
        { "esp32c6-supermini", "esp32c6", "160000000", "0x0" },
        // the C5 at 160 MHz, not its freestanding build's 240: at 240 ESP-IDF's SPI flash driver warns at every start and
        // slows the CPU around encrypted writes (SPI_FLASH_FREQ_LIMIT_C5_240MHZ); the ROM reads the bootloader at 0x2000
        { "esp32c5-devkitc", "esp32c5", "160000000", "0x2000" },
        { "esp32c5-mini", "esp32c5", "160000000", "0x2000" },
    };

    private static TargetDescription On(string board, bool heap = true)
    {
        var target = Shipped.Load(board);
        return EspIdfBuild.On(heap ? target : target.WithoutHeap(), [EspIdfBuild.Wifi]);
    }

    [Theory]
    [MemberData(nameof(Boards))]
    public void A_RISC_V_boards_ESP_IDF_target_has_the_blocks_runtime_compiler_clock_offsets_and_capabilities(string board,
        string chip, string clock, string bootloader)
    {
        var target = Shipped.Load(board);

        var idf = On(board);

        Assert.True(EspIdfBuild.IsOn(idf));
        Assert.Equal((board, "llvm", "esp-idf", "espidf-riscv", "esp-idf", "esp-rom"),
            (idf.Name, idf.Backend, idf.Toolchain, idf.Runtime, idf.Image, idf.Flasher));
        Assert.Equal(clock, idf.Setting("clockHz"));
        Assert.Equal((chip, "6.1.1", "riscv32-esp-elf", bootloader, "0x8000", "0x10000"), (idf.Setting("espIdf.target"),
            idf.Setting("espIdf.version"), idf.Setting("espIdf.compiler"), idf.Setting("espIdf.bootloader"),
            idf.Setting("espIdf.partitionTable"), idf.Setting("espIdf.app")));
        Assert.Equal(64UL * 1024, idf.HeapSize);
        Assert.Empty(idf.HeapRegions);
        Assert.Equal("wifi", EspIdfBuild.Network(idf));
        Assert.True(idf.HasCapability("wifi"));
        // Net, in a program that reaches it (a feature the program does not reach is off in the copy)
        Assert.False(idf.HasCapability("net"));
        Assert.True(EspIdfBuild.On(target, [EspIdfBuild.Wifi, EspIdfBuild.Net]).HasCapability("net"));
        // what the block turns off: Uart's line control and the TWAI controller; the rest is the freestanding build's
        Assert.False(idf.HasCapability("uartLine"));
        Assert.Equal("0", idf.Capabilities["can"]);
        Assert.False(idf.HasCapability("ble"));
        foreach (var capability in (string[])["uart", "i2c", "spi", "pwm", "adc", "bitstream", "storage", "console", "consoleInput"])
        {
            Assert.True(HardwareContract.Has(idf, capability), capability);
        }

        // the C6 alone has the PCNT of the three
        Assert.Equal(chip == "esp32c6", HardwareContract.Has(target, "pulseCounter"));
        Assert.Equal(chip == "esp32c6", HardwareContract.Has(idf, "pulseCounter"));
        Assert.Equal("riscv32-esp-elf", EspIdfTools.CompilerToolOf(idf));

        // the board itself is as it was: the freestanding build's, without Wi-Fi
        Assert.Equal(("clang", chip), (target.Toolchain, target.Runtime));
        Assert.False(target.HasCapability("wifi"));
    }

    [Fact]
    public void The_registry_has_the_RISC_V_runtime_and_the_Xtensa_chips_keep_theirs()
    {
        var idf = On("esp32c3-supermini");
        var registry = DefaultComponents.CreateRegistry(new BuildContext(new BuildOptions(), idf, "Test", _scratch));

        Assert.IsType<EspIdfRiscvRuntime>(registry.Get<IArchRuntime>(idf.Runtime!));
        Assert.Equal("esp-idf", registry.Get<IToolchain>(idf.Toolchain!).Name);
        Assert.Equal("espidf-xtensa", On("esp32s3-devkitc").Runtime);
        Assert.Equal("xtensa-esp-elf", EspIdfTools.CompilerToolOf(On("esp32s3-devkitc")));
        Assert.Equal("xtensa-esp-elf", EspIdfTools.CompilerToolOf(On("esp32-devkitc")));
    }

    [Fact]
    public void A_block_that_names_another_compiler_stops_the_build()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("esp32c3-gcc", """{ "inherits": "esp32c3-supermini", "espIdf": { "compiler": "riscv64-unknown-elf" } }""")));

        var error = Assert.Throws<ChipSharpException>(() => EspIdfTools.CompilerToolOf(EspIdfBuild.On(targets.Load("esp32c3-gcc"),
            [EspIdfBuild.Wifi])));

        Assert.Equal("Target 'esp32c3-gcc': 'espIdf.compiler' is \"riscv64-unknown-elf\"; it is xtensa-esp-elf (the Xtensa " +
            "chips', the default) or riscv32-esp-elf (the RISC-V chips'), ESP-IDF's GCC for the chip.", error.Message);
    }

    [Fact]
    public void The_portable_files_are_the_Xtensa_runtimes_with_the_heaps_for_a_program_that_makes_objects()
    {
        var runtime = new EspIdfRiscvRuntime();
        var xtensa = new EspIdfXtensaRuntime();

        Assert.Equal("espidf-riscv", runtime.Name);
        Assert.Equal(xtensa.Startup(On("esp32s3-devkitc")).Files.Select(file => file.FileName),
            runtime.Startup(On("esp32c3-supermini")).Files.Select(file => file.FileName));
        Assert.Equal(xtensa.Startup(On("esp32s3-devkitc", heap: false)).Files.Select(file => file.FileName),
            runtime.Startup(On("esp32c6-supermini", heap: false)).Files.Select(file => file.FileName));
        Assert.DoesNotContain(runtime.Startup(On("esp32c5-devkitc", heap: false)).Files, file => file.FileName.Contains("heap"));
        Assert.Empty(runtime.InterruptEntry(On("esp32c3-supermini")).Files);
        Assert.Empty(runtime.Atomics(On("esp32c3-supermini")).Files);
    }

    [Theory]
    [InlineData("esp32c3-supermini", false)]
    [InlineData("esp32c6-supermini", true)]
    [InlineData("esp32c5-devkitc", false)]
    public void The_glue_is_the_target_header_the_RISC_V_glue_the_features_files_and_the_chips_peripherals(string board,
        bool pulseCounters)
    {
        var runtime = new EspIdfRiscvRuntime();
        var target = On(board);
        string[] peripherals =
        [
            "espidf_peripherals.h", "espidf_uart.c", "espidf_i2c.c", "espidf_spi.c",
            .. pulseCounters ? new[] { "espidf_pulse_counter.c" } : [],
            "espidf_bitstream.c", "espidf_analog.h", "espidf_pwm.c", "espidf_adc.c", "espidf_storage.c", "espidf_console_port.c",
        ];

        Assert.Equal(["espidf_riscv_target.h", "espidf_riscv.c", "espidf_wifi.c", .. peripherals],
            runtime.Glue(target, [EspIdfBuild.Wifi]).Files.Select(file => file.FileName));
        Assert.Equal(["espidf_riscv_target.h", "espidf_riscv.c", "espidf_wifi.c", "chipsharp_net.c", "espidf_net.c", .. peripherals],
            runtime.Glue(target, [EspIdfBuild.Net]).Files.Select(file => file.FileName));
        Assert.Equal(["espidf_riscv_target.h", "espidf_riscv.c", .. peripherals],
            runtime.Glue(target, []).Files.Select(file => file.FileName));
        // the feature and peripheral files are the Xtensa runtime's, the same bytes
        Assert.All(runtime.Glue(target, [EspIdfBuild.Net]).Files.Skip(2), file =>
            Assert.Equal(EspIdfXtensaRuntime.Source(file.FileName).Content, file.Content));
    }

    [Fact]
    public void The_target_header_has_the_blocks_task_and_heap_and_the_tables_event_entries()
    {
        var header = EspIdfRiscvRuntime.TargetHeader(On("esp32c3-supermini")).Content;

        // targets/chip/esp32c3.json: "core": 0, "priority": 5, "stack": "16K", "heap": "64K"; its "interrupts" table
        Assert.Contains("#define CHIPSHARP_TASK_CORE 0\n", header);
        Assert.Contains("#define CHIPSHARP_TASK_PRIORITY 5\n", header);
        Assert.Contains("#define CHIPSHARP_STACK_BYTES 16384\n", header);
        Assert.Contains("#define CHIPSHARP_HEAP_BYTES 65536\n", header);
        Assert.Matches(@"#define CHIPSHARP_TIMER_EVENT chipsharp_isr_irq\d+\n", header);
        Assert.Matches(@"#define CHIPSHARP_PIN_EVENT chipsharp_isr_irq\d+\n", header);
        Assert.Matches(@"#define CHIPSHARP_UART_EVENT chipsharp_isr_irq\d+\n", header);
        Assert.Contains("#define CHIPSHARP_HEAP_BYTES 0\n",
            EspIdfRiscvRuntime.TargetHeader(On("esp32c3-supermini", heap: false)).Content);
    }

    [Fact]
    public void A_block_with_core_1_or_a_small_stack_or_a_table_with_another_clear_function_stops_the_build()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("esp32c3-core1", """{ "inherits": "esp32c3-supermini", "espIdf": { "core": 1 } }"""),
            ("esp32c3-stack", """{ "inherits": "esp32c3-supermini", "espIdf": { "stack": "1K" } }"""),
            ("esp32c3-clear", """{ "inherits": "esp32c3-supermini", "interrupts": { "pin": { "irq": 9, "clear": "my_clear" } } }""")));

        TargetDescription Load(string name) => EspIdfBuild.On(targets.Load(name), [EspIdfBuild.Wifi]);

        // one core: the program's task shares it with Wi-Fi
        Assert.Equal("Target 'esp32c3-core1': 'espIdf.core' is \"1\"; it is a number from 0 to 0.",
            Assert.Throws<ChipSharpException>(() => EspIdfRiscvRuntime.TargetHeader(Load("esp32c3-core1"))).Message);
        Assert.StartsWith("Target 'esp32c3-stack': 'espIdf.stack' is 1024 bytes;",
            Assert.Throws<ChipSharpException>(() => EspIdfRiscvRuntime.TargetHeader(Load("esp32c3-stack"))).Message,
            StringComparison.Ordinal);
        Assert.Equal("Target 'esp32c3-clear': the pin event's clear function is \"my_clear\"; an ESP-IDF build's runtime " +
            "(espidf_riscv.c) has chipsharp_clear_pin_event.",
            Assert.Throws<ChipSharpException>(() => EspIdfRiscvRuntime.TargetHeader(Load("esp32c3-clear"))).Message);
    }

    [Fact]
    public void The_sdkconfig_lines_are_the_runtimes_then_Wifis_then_Nets_then_the_networks()
    {
        var runtime = new EspIdfRiscvRuntime();
        var xtensa = new EspIdfXtensaRuntime();
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("esp32c3-openeth", """{ "inherits": "esp32c3-supermini", "espIdf": { "network": "openeth" } }""")));
        var target = On("esp32c3-supermini");

        var lines = runtime.Sdkconfig(target, [EspIdfBuild.Wifi]).Where(line => !line.StartsWith('#')).ToList();
        var openeth = runtime.Sdkconfig(EspIdfBuild.On(targets.Load("esp32c3-openeth"), [EspIdfBuild.Wifi]), [EspIdfBuild.Wifi]);

        // FreeRTOS at 1 kHz, the one core's idle task unwatched (the program's task may keep it busy), no interrupt
        // watchdog (Interrupts.Off may hold the interrupts off longer than its 300 ms), stdout's "\n" as it is (names checked
        // in ESP-IDF v6.1.1's Kconfig files)
        string[] own = ["CONFIG_FREERTOS_HZ=1000", "CONFIG_ESP_TASK_WDT_CHECK_IDLE_TASK_CPU0=n", "CONFIG_ESP_INT_WDT=n",
            "CONFIG_LIBC_STDOUT_LINE_ENDING_LF=y"];
        Assert.Equal(own, lines.Take(4));
        Assert.Equal(own, runtime.Sdkconfig(target, []).Where(line => !line.StartsWith('#')));
        // then the Xtensa runtime's Wi-Fi lines, Net's, the network's, as they are
        var xtensaOwn = xtensa.Sdkconfig(On("esp32s3-devkitc"), []).Count;
        Assert.Equal(xtensa.Sdkconfig(On("esp32s3-devkitc"), [EspIdfBuild.Net]).Skip(xtensaOwn),
            runtime.Sdkconfig(target, [EspIdfBuild.Net]).Skip(runtime.Sdkconfig(target, []).Count));
        Assert.DoesNotContain("CONFIG_ETH_USE_OPENETH=y", lines);
        Assert.Contains("CONFIG_ETH_USE_OPENETH=y", openeth);
    }

    [Theory]
    [InlineData("esp32c3-supermini")]
    [InlineData("esp32c6-supermini")]
    [InlineData("esp32c5-devkitc")]
    public void The_components_are_the_glues_own_then_the_Xtensa_runtimes_for_the_peripherals(string board)
    {
        var target = On(board);

        var components = new EspIdfRiscvRuntime().Components(target, [EspIdfBuild.Wifi]);

        Assert.Equal(["esp_timer", "esp_hal_systimer", "esp_hal_usb"], components.Take(3));
        Assert.Equal(components.Count, components.Distinct().Count());
        Assert.Contains("esp_partition", components);       // Storage's area
        Assert.Equal(new EspIdfXtensaRuntime().Components(target, [EspIdfBuild.Wifi]).Union(["esp_timer", "esp_hal_systimer",
            "esp_hal_usb"]).Order(StringComparer.Ordinal), components.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("esp32c3-supermini")]
    [InlineData("esp32c6-supermini")]
    [InlineData("esp32c5-devkitc")]
    [InlineData("esp32c5-mini")]
    public void On_each_board_the_glue_and_the_portable_files_define_each_function_of_its_ESP_IDF_contract_once(string board)
    {
        var target = On(board);
        var runtime = new EspIdfRiscvRuntime();
        var both = EspIdfBuild.On(Shipped.Load(board), [EspIdfBuild.Wifi, EspIdfBuild.Net]);
        var files = runtime.Glue(both, [EspIdfBuild.Wifi, EspIdfBuild.Net]).Files.Concat(runtime.Startup(both).Files)
            .Where(file => file.FileName.EndsWith(".c", StringComparison.Ordinal)).ToList();
        var contract = HardwareContract.For(both).ToList();
        string[] clear = ["chipsharp_clear_timer_event", "chipsharp_clear_pin_event", "chipsharp_clear_uart_event"];
        string[] more = ["chipsharp_heap_lock", "chipsharp_heap_unlock", EspIdfBuild.StartTaskSymbol];
        List<string> names = [.. contract.Select(function => function.Name), .. EspIdfBuild.GlueSymbols, .. clear, .. more];

        Assert.Contains("ChipSharp_Runtime_WifiConnect", names);
        Assert.Contains("ChipSharp_Runtime_NetConnect", names);
        Assert.Contains("ChipSharp_Runtime_ConsoleRead", names);
        Assert.Contains("ChipSharp_Runtime_TimerEveryMicroseconds", names);
        Assert.Contains("ChipSharp_Runtime_UartOpen", names);
        Assert.Contains("ChipSharp_Runtime_I2cOpen", names);
        Assert.Contains("ChipSharp_Runtime_SpiOpen", names);
        Assert.Contains("ChipSharp_Runtime_PwmOutput", names);
        Assert.Contains("ChipSharp_Runtime_AdcRead", names);
        Assert.Contains("ChipSharp_Runtime_AdcTemperature", names);
        Assert.Contains("ChipSharp_Runtime_BitstreamWrite", names);
        Assert.Contains("ChipSharp_Runtime_StorageWrite", names);
        Assert.Contains("ChipSharp_Runtime_ConsolePortRead", names);
        Assert.Equal(board == "esp32c6-supermini", names.Contains("ChipSharp_Runtime_PulseCounterGate"));
        Assert.DoesNotContain("ChipSharp_Runtime_CanOpen", names);
        Assert.DoesNotContain("ChipSharp_Runtime_UartSendBreak", names);
        Assert.Contains("chipsharp_halt", names);
        Assert.All(names.Distinct().Where(name => name != "chipsharp_failure_write"), name => Assert.True(
            files.Count(file => Defines(file.Content, name)) == 1,
            $"{name} is defined in {files.Count(file => Defines(file.Content, name))} of the files, not one"));
        // the glue's is weak; espidf_program.c's takes its place in a program that owns the console's port
        Assert.Equal([EspIdfXtensaRuntime.ProgramFileName, EspIdfRiscvRuntime.GlueFileName],
            files.Where(file => Defines(file.Content, "chipsharp_failure_write")).Select(file => file.FileName)
                .Order(StringComparer.Ordinal));
        Assert.Contains("__attribute__((weak)) void chipsharp_failure_write(",
            files.Single(file => file.FileName == EspIdfRiscvRuntime.GlueFileName).Content, StringComparison.Ordinal);
        Assert.All(EspIdfRiscvRuntime.ClearFunctions,
            pair => Assert.Equal(pair.Value, target.Setting($"interrupts.{pair.Key}.clear")));
    }

    [Fact]
    public void The_glue_includes_only_headers_of_the_components_every_component_reaches_and_its_own()
    {
        // ESP-IDF v6.1.1's requires_common (tools/cmake/build.cmake) and what they publicly require, then the glue's own
        // components (EspIdfRiscvRuntime.Components): esp_timer.h, hal/usb_serial_jtag_ll.h (esp_hal_usb), hal/systimer_ll.h
        // (esp_hal_systimer); riscv/encoding.h's MSTATUS_MIE comes with freertos/FreeRTOS.h on these chips
        string[] included =
        [
            "stdint.h", "stdio.h", "sdkconfig.h", "freertos/FreeRTOS.h", "freertos/task.h", "esp_intr_alloc.h", "esp_timer.h",
            "esp_heap_caps.h", "esp_private/systimer.h", "soc/soc.h", "soc/soc_caps.h", "soc/interrupts.h", "soc/gpio_sig_map.h",
            "soc/io_mux_reg.h", "hal/gpio_ll.h", "hal/uart_ll.h", "hal/usb_serial_jtag_ll.h", "hal/systimer_ll.h",
            "chipsharp_espidf.h", EspIdfRiscvRuntime.TargetHeaderFileName,
        ];
        var glue = EspIdfRiscvRuntime.Source(EspIdfRiscvRuntime.GlueFileName).Content.ReplaceLineEndings("\n");

        Assert.Equal(included, IncludeLine().Matches(glue).Select(match => match.Groups[1].Value));
        // the timer event on SYSTIMER's alarm 1 (alarm 0 is esp_timer's; alarm 2 FreeRTOS's tick on a second core, which
        // these chips have not), never esp_timer's own dispatch, whose IRAM-safe handler runs with the flash's cache off
        Assert.Contains("#define TIMER_ALARM SYSTIMER_ALARM_OS_TICK_CORE1\n", glue);
        Assert.DoesNotContain("ESP_TIMER_ISR", glue);
        // no line directives: the RISC-V code reads as it is
        Assert.DoesNotContain("#line", glue);
    }

    [Fact]
    public void Setup_installs_the_RISC_V_GCC_for_the_three_chips_with_the_rest_of_the_Wifi_list()
    {
        Assert.Contains(EspIdfTools.RiscvCompilerTool, EspIdfTools.SetupTools);
        foreach (var board in (string[])["esp32c3-supermini", "esp32c6-supermini", "esp32c5-devkitc", "esp32c5-mini"])
        {
            var target = Shipped.Load(board);
            string[] zigbee = board == "esp32c6-supermini" ? [EspIdfTools.ZigbeeTool] : [];     // the one with Zigbee's radio
            Assert.Equal(["esp-idf", "riscv32-esp-elf", "cmake", "ninja", "esp-idf-python", "esptool", .. zigbee],
                target.Settings["tools"]?["wifi"]?.AsArray().Select(tool => (string?)tool));
        }

        // ESP-IDF v6.1.1's tools/tools.json's recommended riscv32-esp-elf, for Windows and Linux
        foreach (var platform in (string[])["windows-x64", "linux-x64"])
        {
            var gcc = ToolManifest.Load(Path.Combine(Repository.Root, "setup", "tools.json"), platform)[EspIdfTools.RiscvCompilerTool];
            Assert.Equal("15.2.0_20251204", gcc.Version);
            Assert.NotNull(gcc.Download);
            Assert.Matches("^[0-9a-f]{64}$", gcc.Download!.Sha256);
        }
    }

    /// <summary>esp_idf_size's layouts (json2) of the D2 probes, by chip, trimmed.</summary>
    private static readonly Dictionary<string, string> Layouts = new()
    {
        ["esp32c3"] = """
            [{ "name": "Flash Code", "used": 211522, "total": 0, "parts": { ".text": { "size": 211522 } } },
             { "name": "DRAM", "used": 137094, "total": 321296, "parts": { ".bss": { "size": 89248 } } },
             { "name": "Flash Data", "used": 62216, "total": 0, "parts": { ".rodata": { "size": 61700 } } },
             { "name": "RTC SLOW", "used": 60, "total": 8192, "parts": {} }]
            """,
        ["esp32c6"] = """
            [{ "name": "Flash Code", "used": 288390, "total": 0,
               "parts": { ".text": { "size": 224558 }, ".rodata": { "size": 63312 }, ".appdesc": { "size": 256 } } },
             { "name": "DIRAM", "used": 134194, "total": 452112, "parts": { ".bss": { "size": 89352 } } },
             { "name": "LP SRAM", "used": 24, "total": 16384, "parts": {} }]
            """,
        ["esp32c5"] = """
            [{ "name": "Flash", "used": 283174, "total": 0,
               "parts": { ".text": { "size": 218550 }, ".rodata": { "size": 64088 }, ".init_array": { "size": 264 } } },
             { "name": "HP SRAM", "used": 140996, "total": 320928, "parts": { ".bss": { "size": 89480 } } },
             { "name": "LP SRAM", "used": 24, "total": 16384, "parts": {} }]
            """,
    };

    [Theory]
    [InlineData("esp32c3", 211522UL, 62216UL, 137094UL, 321296UL)]
    [InlineData("esp32c6", 224558UL, 63832UL, 134194UL, 452112UL)]
    [InlineData("esp32c5", 218550UL, 64624UL, 140996UL, 320928UL)]
    public void The_sizes_read_the_RISC_V_chips_layouts_of_esp_idf_size(string chip, ulong code,
        ulong constants, ulong ram, ulong ramTotal)
    {
        // esp_idf_size's layouts (json2) of the D2 probes: the C3's code and constants each through their own bus, the C6's
        // and the C5's through one window ("Flash Code", "Flash"), its .text the code and the rest the constants; the C5's
        // internal RAM is "HP SRAM"
        Directory.CreateDirectory(_scratch);
        var elf = Path.Combine(_scratch, "app.elf");
        File.WriteAllText(Path.Combine(_scratch, "app" + EspIdfSizes.FileSuffix), $$"""{ "layout": {{Layouts[chip]}} }""");
        File.WriteAllBytes(Path.Combine(_scratch, "app" + EspIdfToolchain.AppSuffix), new byte[1000]);
        var board = chip switch { "esp32c3" => "esp32c3-supermini", "esp32c6" => "esp32c6-supermini", _ => "esp32c5-devkitc" };

        var sizes = EspIdfSizes.Read(elf, On(board));

        Assert.Equal((1000UL, code, constants, ram, ramTotal), (sizes.App, sizes.FlashCode, sizes.FlashData, sizes.Ram, sizes.RamTotal));
    }

    /// <summary>
    /// True when <paramref name="c"/> defines <paramref name="name"/>: a C function's definition, an assembly label of a
    /// top-level asm block, or a .set (EspIdfRuntimeTests' test).
    /// </summary>
    private static bool Defines(string c, string name)
    {
        var text = c.ReplaceLineEndings("\n");
        var escaped = Regex.Escape(name);
        return Regex.IsMatch(text, $@"(?m)^[A-Za-z_][^;\n=]*\b{escaped}\s*\([^;{{]*\)\s*\{{")
            || Regex.IsMatch(text, $@"(?m)^\s*""{escaped}:\\n""")
            || Regex.IsMatch(text, $@"\.set {escaped},");
    }

    [GeneratedRegex(@"(?m)^#include [""<]([^"">]+)["">]")]
    private static partial Regex IncludeLine();
}
