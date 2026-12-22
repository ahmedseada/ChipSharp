using System.Diagnostics;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.EspIdf;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;
using ChipSharp.Tests.Xtensa;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// The runtime of an ESP-IDF build, "espidf-xtensa" (src/ChipSharp.Runtime.EspIdf: Wi-Fi wave 1's piece B, the handoff
/// of 2026-12-20, section 4 B), without building: its files (the portable ones esp-clang compiles, the glue ESP-IDF's GCC
/// builds, the header written for the target), its sdkconfig lines, every function of the hardware contract the
/// DevKitC-1's ESP-IDF target has defined in them (but the console's port, wave 2's), the glue's headers only those every
/// ESP-IDF component reaches, and chipsharp_catch.c's critical section around WINDOWSTART in an ESP-IDF build alone.
/// </summary>
public sealed partial class EspIdfRuntimeTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    private static TargetDescription DevKitC(bool heap = true)
    {
        var board = Shipped.Load("esp32s3-devkitc");
        return EspIdfBuild.On(heap ? board : board.WithoutHeap(), [EspIdfBuild.Wifi]);
    }

    [Fact]
    public void The_portable_files_are_the_probes_with_the_heaps_for_a_program_that_makes_objects()
    {
        var runtime = new EspIdfXtensaRuntime();
        string[] portable =
        [
            "chipsharp_hardware.h", "chipsharp_console.c", "chipsharp_exceptions.c", "chipsharp_float_math.c",
            "chipsharp_float_text.c", "chipsharp_math.c", "chipsharp_math_amd.c", "chipsharp_math_musl.c", "chipsharp_string.c",
            "espressif_failures.c",
        ];

        // and last espidf_program.c (Wi-Fi wave 2's E3): what the program's signs change, compiled with it
        Assert.Equal([.. portable, "chipsharp_heap.c", "chipsharp_string_heap.c", EspIdfXtensaRuntime.ProgramFileName],
            runtime.Startup(DevKitC()).Files.Select(file => file.FileName));
        Assert.Equal([.. portable, EspIdfXtensaRuntime.ProgramFileName],
            runtime.Startup(DevKitC(heap: false)).Files.Select(file => file.FileName));
        Assert.Empty(runtime.InterruptEntry(DevKitC()).Files);
        Assert.Empty(runtime.Atomics(DevKitC()).Files);
        Assert.Equal("espidf-xtensa", runtime.Name);
        Assert.Equal(runtime.Name, DevKitC().Runtime);
    }

    [Fact]
    public void The_glue_is_the_target_header_the_runtime_file_for_Wifi_the_Wifi_file_and_the_S3s_peripherals_files()
    {
        var runtime = new EspIdfXtensaRuntime();
        // the S3's serial ports, I2C and SPI (Wi-Fi wave 2 E1: EspIdfPeripheralsE1Tests), its pulse counters and bit streams
        // (E2b: EspIdfTimingE2bTests), and its PWM and ADC with their shared header (E2a: EspIdfAnalogE2aTests; the S3 has
        // no DAC), then Storage and ConsolePort (E3: espidf_storage.c, espidf_console_port.c), in every program of the board
        string[] peripherals =
        [
            "espidf_peripherals.h", "espidf_uart.c", "espidf_i2c.c", "espidf_spi.c", "espidf_pulse_counter.c",
            "espidf_bitstream.c", "espidf_analog.h", "espidf_pwm.c", "espidf_adc.c", "espidf_storage.c", "espidf_console_port.c",
        ];

        Assert.Equal(["espidf_xtensa_target.h", "espidf_xtensa.c", "espidf_wifi.c", .. peripherals],
            runtime.Glue(DevKitC(), [EspIdfBuild.Wifi]).Files.Select(file => file.FileName));
        Assert.Equal(["espidf_xtensa_target.h", "espidf_xtensa.c", .. peripherals],
            runtime.Glue(DevKitC(), []).Files.Select(file => file.FileName));
    }

    [Fact]
    public void The_target_header_has_the_blocks_task_and_heap_and_the_tables_event_entries()
    {
        var header = EspIdfXtensaRuntime.TargetHeader(DevKitC()).Content;

        // targets/chip/esp32s3.json: "core": 1, "priority": 5, "stack": "16K", "heap": "64K"; "interrupts": timer irq 2,
        // pin irq 3
        Assert.Contains("#define CHIPSHARP_TASK_CORE 1\n", header);
        Assert.Contains("#define CHIPSHARP_TASK_PRIORITY 5\n", header);
        Assert.Contains("#define CHIPSHARP_STACK_BYTES 16384\n", header);
        Assert.Contains("#define CHIPSHARP_HEAP_BYTES 65536\n", header);
        Assert.Contains("#define CHIPSHARP_TIMER_EVENT chipsharp_isr_irq2\n", header);
        Assert.Contains("#define CHIPSHARP_PIN_EVENT chipsharp_isr_irq3\n", header);
        // a program that makes no object has no heap block
        Assert.Contains("#define CHIPSHARP_HEAP_BYTES 0\n", EspIdfXtensaRuntime.TargetHeader(DevKitC(heap: false)).Content);
    }

    [Fact]
    public void A_block_without_the_tasks_numbers_or_a_table_with_another_clear_function_stops_the_build()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("esp32s3-core9", """{ "inherits": "esp32s3-devkitc", "espIdf": { "core": 9 } }"""),
            ("esp32s3-stack", """{ "inherits": "esp32s3-devkitc", "espIdf": { "stack": "1K" } }"""),
            ("esp32s3-clear", """{ "inherits": "esp32s3-devkitc", "interrupts": { "timer": { "irq": 2, "clear": "my_clear" } } }""")));

        TargetDescription On(string name) => EspIdfBuild.On(targets.Load(name), [EspIdfBuild.Wifi]);

        Assert.Equal("Target 'esp32s3-core9': 'espIdf.core' is \"9\"; it is a number from 0 to 1.",
            Assert.Throws<ChipSharpException>(() => EspIdfXtensaRuntime.TargetHeader(On("esp32s3-core9"))).Message);
        Assert.StartsWith("Target 'esp32s3-stack': 'espIdf.stack' is 1024 bytes;",
            Assert.Throws<ChipSharpException>(() => EspIdfXtensaRuntime.TargetHeader(On("esp32s3-stack"))).Message,
            StringComparison.Ordinal);
        Assert.Equal("Target 'esp32s3-clear': the timer event's clear function is \"my_clear\"; an ESP-IDF build's runtime " +
            "(espidf_xtensa.c) has chipsharp_clear_timer_event.",
            Assert.Throws<ChipSharpException>(() => EspIdfXtensaRuntime.TargetHeader(On("esp32s3-clear"))).Message);
    }

    [Fact]
    public void The_sdkconfig_lines_are_the_runtimes_then_Wifis_then_the_networks()
    {
        var runtime = new EspIdfXtensaRuntime();
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("esp32s3-openeth", """{ "inherits": "esp32s3-devkitc", "espIdf": { "network": "openeth" } }""")));

        var lines = runtime.Sdkconfig(DevKitC(), [EspIdfBuild.Wifi]).Where(line => !line.StartsWith('#')).ToList();
        var openeth = runtime.Sdkconfig(EspIdfBuild.On(targets.Load("esp32s3-openeth"), [EspIdfBuild.Wifi]), [EspIdfBuild.Wifi]);

        // the handoff, 4 B: FreeRTOS at 1 kHz, core 1's idle task and interrupts unwatched, floats in level-1 handlers,
        // stdout's "\n" as it is (names checked in ESP-IDF v6.1.1's Kconfig files)
        Assert.Equal(["CONFIG_FREERTOS_HZ=1000", "CONFIG_ESP_TASK_WDT_CHECK_IDLE_TASK_CPU1=n", "CONFIG_ESP_INT_WDT_CHECK_CPU1=n",
            "CONFIG_FREERTOS_FPU_IN_ISR=y", "CONFIG_LIBC_STDOUT_LINE_ENDING_LF=y"], lines.Take(5));
        Assert.Equal(lines.Count, lines.Distinct().Count());
        Assert.DoesNotContain("CONFIG_ETH_USE_OPENETH=y", lines);
        Assert.Contains("CONFIG_ETH_USE_OPENETH=y", openeth);
        Assert.Equal(lines.Take(5), runtime.Sdkconfig(DevKitC(), []).Where(line => !line.StartsWith('#')));
    }

    [Fact]
    public void The_glue_and_the_portable_files_define_every_function_of_the_ESP_IDF_targets_contract_once()
    {
        var target = DevKitC();
        var runtime = new EspIdfXtensaRuntime();
        var files = runtime.Glue(target, [EspIdfBuild.Wifi]).Files.Concat(runtime.Startup(target).Files)
            .Where(file => file.FileName.EndsWith(".c", StringComparison.Ordinal)).ToList();
        var contract = HardwareContract.For(target).ToList();
        var port = contract.Where(function => function.Section == "The console's port").Select(function => function.Name).ToList();
        string[] clear = ["chipsharp_clear_timer_event", "chipsharp_clear_pin_event", "chipsharp_clear_uart_event"];
        string[] more = ["chipsharp_heap_lock", "chipsharp_heap_unlock", EspIdfBuild.StartTaskSymbol];
        List<string> names =
        [
            .. contract.Select(function => function.Name), .. EspIdfBuild.GlueSymbols, .. clear, .. more,
        ];

        Assert.Equal(6, port.Count);
        Assert.Contains("ChipSharp_Runtime_WifiConnect", names);
        Assert.Contains("ChipSharp_Runtime_ConsoleRead", names);
        Assert.Contains("ChipSharp_Runtime_TimerEveryMicroseconds", names);
        Assert.Contains("chipsharp_halt", names);
        AssertDefinedOnce(files, names);
        // the console's port since Wi-Fi wave 2's E3, in espidf_console_port.c
        Assert.All(port, name => Assert.Equal(EspIdfXtensaRuntime.ConsolePortFileName,
            Assert.Single(files, file => Defines(file.Content, name)).FileName));
        // the event entries of the target's table are the program's, which the glue only calls
        Assert.All(EspIdfXtensaRuntime.ClearFunctions,
            pair => Assert.Equal(pair.Value, target.Setting($"interrupts.{pair.Key}.clear")));
    }

    [Theory]
    [InlineData("esp32s3-devkitc")]
    [InlineData("esp32s3-n16r8")]
    [InlineData("esp32-devkitc")]
    [InlineData("esp32-cam")]
    public void On_each_board_the_glue_and_the_portable_files_define_each_function_of_its_ESP_IDF_contract_once(string board)
    {
        // Wi-Fi wave 2's E2a (PWM, the ADC, the S3's temperature sensor, the ESP32's DAC) and E2b (the pulse counters,
        // the bit streams, the ESP32's serial ports with Uart.Close and DetectBaud, I2C and SPI) and E3 (Storage, the
        // console's port): every function the board's ESP-IDF target has, in exactly one file
        var target = EspIdfBuild.On(Shipped.Load(board), [EspIdfBuild.Wifi]);
        var runtime = new EspIdfXtensaRuntime();
        var files = runtime.Glue(target, [EspIdfBuild.Wifi]).Files.Concat(runtime.Startup(target).Files)
            .Where(file => file.FileName.EndsWith(".c", StringComparison.Ordinal) || file.FileName == "chipsharp_uart_control.h")
            .ToList();
        var contract = HardwareContract.For(target).ToList();
        var names = contract.Select(function => function.Name).ToList();

        Assert.Contains("ChipSharp_Runtime_PwmOutput", names);
        Assert.Contains("ChipSharp_Runtime_AdcRead", names);
        Assert.Contains("ChipSharp_Runtime_PulseCounterGate", names);
        Assert.Contains("ChipSharp_Runtime_BitstreamWrite", names);
        Assert.Equal(board.StartsWith("esp32-", StringComparison.Ordinal), names.Contains("ChipSharp_Runtime_DacWrite"));
        // the ADC's (its guard is "adc"): the ESP32's stops the program, which chipsharp check refuses ("adcTemperature")
        Assert.Contains("ChipSharp_Runtime_AdcTemperature", names);
        Assert.Contains("ChipSharp_Runtime_StorageWrite", names);
        Assert.Contains("ChipSharp_Runtime_ConsolePortRead", names);
        AssertDefinedOnce(files, names);
    }

    /// <summary>
    /// Each of <paramref name="names"/> defined in exactly one of <paramref name="files"/>, but chipsharp_failure_write:
    /// the glue's (espidf_xtensa.c) is weak, and espidf_program.c's, which writes nothing, takes its place in a program
    /// that owns the console's port (its chipsharp_console_port.h; Wi-Fi wave 2's E3).
    /// </summary>
    private static void AssertDefinedOnce(List<GeneratedFile> files, IEnumerable<string> names)
    {
        Assert.All(names.Distinct().Where(name => name != "chipsharp_failure_write"), name => Assert.True(
            files.Count(file => Defines(file.Content, name)) == 1,
            $"{name} is defined in {files.Count(file => Defines(file.Content, name))} of the files, not one"));
        Assert.Equal([EspIdfXtensaRuntime.ProgramFileName, EspIdfXtensaRuntime.GlueFileName],
            files.Where(file => Defines(file.Content, "chipsharp_failure_write")).Select(file => file.FileName).Order(StringComparer.Ordinal));
        var glue = files.Single(file => file.FileName == EspIdfXtensaRuntime.GlueFileName).Content;
        Assert.Contains("__attribute__((weak)) void chipsharp_failure_write(", glue, StringComparison.Ordinal);
        var program = files.Single(file => file.FileName == EspIdfXtensaRuntime.ProgramFileName).Content;
        Assert.True(program.IndexOf("#if __has_include(\"chipsharp_console_port.h\")", StringComparison.Ordinal)
            < program.IndexOf("void chipsharp_failure_write(", StringComparison.Ordinal));
    }

    [Fact]
    public void The_glue_includes_only_headers_every_ESP_IDF_component_reaches_and_esp_timers_when_there()
    {
        // ESP-IDF v6.1.1's tools/cmake/build.cmake (requires_common) and what those components publicly require: the glue
        // builds in a component that requires only the features' components (EspIdfFeature.Components). hal/rtc_io_ll.h
        // is esp_hal_gpio's, as hal/gpio_ll.h is (the ESP32's RTC pads take their pulls in RTCIO: Wi-Fi wave 2, D1);
        // esp_heap_caps.h, after esp_timer.h's, the heap component's, which every component reaches (Memory.SystemFree:
        // wave 2's gaps)
        string[] reachable =
        [
            "stdint.h", "stdio.h", "sdkconfig.h", "freertos/FreeRTOS.h", "freertos/task.h", "esp_intr_alloc.h", "xtensa/hal.h",
            "soc/soc.h", "soc/interrupts.h", "soc/gpio_reg.h", "soc/gpio_sig_map.h", "soc/io_mux_reg.h", "hal/gpio_ll.h",
            "hal/uart_ll.h", "hal/rtc_io_ll.h", "chipsharp_espidf.h", EspIdfXtensaRuntime.TargetHeaderFileName,
        ];
        var glue = EspIdfXtensaRuntime.Source(EspIdfXtensaRuntime.GlueFileName).Content.ReplaceLineEndings("\n");

        var included = IncludeLine().Matches(glue).Select(match => match.Groups[1].Value).ToList();

        Assert.Equal([.. reachable, "esp_timer.h", "esp_heap_caps.h"], included);
        Assert.Contains("#if __has_include(\"esp_timer.h\")\n#include \"esp_timer.h\"\n#else\n", glue);
    }

    [XtensaFact]
    public void Chipsharp_catch_writes_WINDOWSTART_with_PS_EXCM_set_in_an_ESP_IDF_build_and_as_before_in_any_other()
    {
        var idf = TryResume(["-DCHIPSHARP_ESP_IDF"], "idf");
        var freestanding = TryResume([], "freestanding");

        // ESP-IDF's own longjmp (components/esp_rom/patches/esp_rom_longjmp.S): PS kept, PS.EXCM set, WINDOWSTART, PS back
        Assert.Matches(@"(?s)rsr\s+a7, ps.*movi\s+a5, 16.*or\s+a5, a7, a5.*wsr\s+a5, ps.*wsr\s+a4, windowstart.*wsr\s+a7, ps", idf);
        Assert.DoesNotMatch(@"\bps\b", freestanding);
        Assert.Matches(@"(?s)rsr\s+a5, windowbase.*wsr\s+a4, windowstart", freestanding);
    }

    /// <summary>chipsharp_catch.c compiled by esp-clang for the ESP32-S3 with <paramref name="flags"/>: try_resume's disassembly.</summary>
    private string TryResume(string[] flags, string name)
    {
        var folder = Path.Combine(_scratch, name);
        Directory.CreateDirectory(folder);
        foreach (var file in CatchRuntime.Files)
        {
            File.WriteAllText(Path.Combine(folder, file.FileName), file.Content);
        }

        var start = new ProcessStartInfo(XtensaBuild.Clang)
        {
            WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
        };
        foreach (var argument in (string[])["--target=xtensa-esp-unknown-elf", "-mcpu=esp32s3", "-O2", "-ffreestanding",
                     "-ffunction-sections", .. flags, "-c", CatchRuntime.SourceFileName, "-o", "catch.o"])
        {
            start.ArgumentList.Add(argument);
        }

        using (var process = Process.Start(start)!)
        {
            var errors = process.StandardError.ReadToEndAsync();
            process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            Assert.True(process.ExitCode == 0, errors.Result);
        }

        var code = XtensaBuild.Tool("llvm-objdump", "-d", "--no-show-raw-insn", "--mcpu=esp32s3", Path.Combine(folder, "catch.o"));
        return XtensaBuild.Function(code, "chipsharp_try_resume");
    }

    /// <summary>
    /// True when <paramref name="c"/> defines <paramref name="name"/>: a C function's definition (its name and parameters
    /// at the start of a line, the body's brace after them), or an assembly label of a top-level asm block, or a .set.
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
