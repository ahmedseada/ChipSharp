using System.Globalization;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.ArmV6M;

namespace ChipSharp.Runtime.EspIdf;

/// <summary>
/// The runtime "espidf-riscv": an ESP-IDF build's (<see cref="EspIdfBuild"/>) on the RISC-V chips, the ESP32-C3, C6 and C5
/// (Wi-Fi wave 2's piece D2), what the freestanding esp32c3, esp32c6 and esp32c5 runtimes give a program, on ESP-IDF, which
/// owns the chip. <see cref="EspIdfXtensaRuntime"/> is the same for the ESP32-S3 and the ESP32; this one shares its portable
/// files and its feature files and has its own glue for a core of one CPU, which the program shares with Wi-Fi:
/// <list type="bullet">
/// <item><see cref="Startup"/>: the files clang compiles with the program, the Xtensa runtime's (the hardware contract's
/// header, the console's text, C#'s throw, fmod and the Math methods, floats as text, strings, the heap and its collector
/// for a target with a heap, the failures' messages, <see cref="EspIdfXtensaRuntime.ProgramFileName"/>). LLVM's calls for
/// what RV32 has no instruction for (64-bit division, software floats, the copies) are ESP-IDF's libgcc's and C library's
/// in the link.</item>
/// <item><see cref="Glue"/>, built by ESP-IDF's GCC in the generated component: <see cref="TargetHeaderFileName"/>, written
/// for the target (<see cref="TargetHeader"/>), and <see cref="GlueFileName"/> (the program's task, the stack checks, the
/// heap, the console on UART0 and the USB Serial/JTAG port, time on esp_timer, the timer event on SYSTIMER's alarm 1, the
/// pin event, pins, registers, Interrupts.Off on mstatus.MIE, the stops); for a program that uses Wi-Fi or Net,
/// <see cref="EspIdfXtensaRuntime.WifiFileName"/>, and for one that uses Net, <see cref="EspIdfXtensaRuntime.NetCoreFileName"/>
/// over <see cref="EspIdfXtensaRuntime.NetFileName"/> (the Xtensa chips' files as they are: neither has anything of the
/// architecture but espidf_net.c's test of the interrupts, which reads mstatus here); and, on a target whose ESP-IDF
/// build has them, the peripherals' files of the Xtensa runtime with these chips' branches (CONFIG_IDF_TARGET_ARCH_RISCV
/// in each): the serial port with the uart event (<see cref="EspIdfXtensaRuntime.UartFileName"/>), I2C, SPI, the pulse
/// counters and the bit streams with the header they share (<see cref="EspIdfXtensaRuntime.PeripheralsHeaderFileName"/>),
/// PWM and the ADC with the temperature sensor with theirs (<see cref="EspIdfXtensaRuntime.AnalogHeaderFileName"/>),
/// Storage (<see cref="EspIdfXtensaRuntime.StorageFileName"/>) and ConsolePort
/// (<see cref="EspIdfXtensaRuntime.ConsolePortFileName"/>), in every program of the target whether it calls them or not
/// (ESP-IDF's link drops what nothing calls), so that the generated component stays the same.</item>
/// <item><see cref="Sdkconfig"/>: the runtime's lines (<see cref="RuntimeSdkconfigFileName"/>: FreeRTOS at 1 kHz, the idle
/// task unwatched, no interrupt watchdog, stdout's "\n" as it is), then Wi-Fi's, Net's and the network "openeth"'s, the
/// Xtensa runtime's files.</item>
/// <item><see cref="Components"/>: the components whose headers the glue includes beside those every component requires
/// (esp_timer, esp_hal_systimer, esp_hal_usb), and the peripherals' HAL components and esp_partition where the target
/// has them, as the Xtensa runtime's (<see cref="EspIdfXtensaRuntime.Components"/>).</item>
/// </list>
/// A program that uses Thread (the ESP32-C6's) has <see cref="EspIdfThreadRuntime"/>'s files and lines as well.
/// What the chip files' blocks turn off is not in it (Can, and Uart's line control, as on the Xtensa chips), and chipsharp
/// check refuses it in a program built with ESP-IDF (src/ChipSharp.Frontend/Analysis/EspIdfRules.cs). Bluetooth LE
/// (step 8) is the Xtensa chips' too: for a program that uses Ble or BleSerial, the core every radio shares
/// (<see cref="EspIdfXtensaRuntime.BleFileName"/>) among <see cref="Startup"/>'s files, its radio layer on NimBLE
/// (<see cref="EspIdfXtensaRuntime.BleGlueFileName"/>, which stops a program that would wait for NimBLE with its one core's
/// interrupts off) in <see cref="Glue"/>, and sdkconfig.ble's lines with the coexistence's in <see cref="Sdkconfig"/>.
/// </summary>
public sealed class EspIdfRiscvRuntime : IEspIdfRuntime
{
    /// <summary>The glue's C file: the program's task and the contract's chip half.</summary>
    public const string GlueFileName = "espidf_riscv.c";

    /// <summary>The glue's header written for the target (<see cref="TargetHeader"/>), which <see cref="GlueFileName"/> includes.</summary>
    public const string TargetHeaderFileName = "espidf_riscv_target.h";

    /// <summary>The sdkconfig lines every ESP-IDF build of this runtime has.</summary>
    public const string RuntimeSdkconfigFileName = "sdkconfig.runtime.riscv";

    /// <summary>
    /// The clear functions of the events the glue defines, by event (the chips' "interrupts" tables name one for each): the
    /// timer's and the pin's (<see cref="GlueFileName"/>), the uart's (<see cref="EspIdfXtensaRuntime.UartFileName"/>).
    /// </summary>
    public static IReadOnlyDictionary<string, string> ClearFunctions { get; } = EspIdfXtensaRuntime.ClearFunctions;

    /// <summary>The portable files every program has (the Xtensa runtime's).</summary>
    private static readonly string[] Portable =
    [
        "chipsharp_console.c", "chipsharp_exceptions.c", "chipsharp_float_math.c", "chipsharp_float_text.c",
        "chipsharp_math.c", "chipsharp_math_amd.c", "chipsharp_math_musl.c", "chipsharp_string.c", "espressif_failures.c",
    ];

    /// <summary>The heap's portable files, for a target with a heap.</summary>
    private static readonly string[] Heap = ["chipsharp_heap.c", "chipsharp_string_heap.c"];

    public string Name => "espidf-riscv";

    public RuntimeSources Startup(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources(
        [
            Source(HardwareContract.HeaderFileName), .. Portable.Select(Source), .. target.HasHeap ? Heap.Select(Source) : [],
            // what the glue cannot see: an object with nothing in it for a program without a sign (ConsolePort's)
            Source(EspIdfXtensaRuntime.ProgramFileName),
            // Bluetooth LE's core, for a program that uses Ble (Bluetooth LE step 8: the copy's capability "ble"), after
            // the rest, so that every other program's objects stay as they were
            .. target.HasCapability("ble") ? new[] { Source(EspIdfXtensaRuntime.BleFileName) } : [],
        ]);
    }

    /// <summary>None: ESP-IDF's interrupt entry and the glue's handlers.</summary>
    public RuntimeSources InterruptEntry(TargetDescription target) => new([]);

    /// <summary>None.</summary>
    public RuntimeSources Atomics(TargetDescription target) => new([]);

    public RuntimeSources Glue(TargetDescription target, IReadOnlyList<EspIdfFeature> features)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(features);
        // the peripherals, on a target whose ESP-IDF build has them, in every program of it (the Xtensa runtime's choice)
        string[] peripherals =
        [
            .. HardwareContract.Has(target, "uart") ? new[] { EspIdfXtensaRuntime.UartFileName } : [],
            .. HardwareContract.Has(target, "i2c") ? new[] { EspIdfXtensaRuntime.I2cFileName } : [],
            .. HardwareContract.Has(target, "spi") ? new[] { EspIdfXtensaRuntime.SpiFileName } : [],
            .. HardwareContract.Has(target, "pulseCounter") ? new[] { EspIdfXtensaRuntime.PulseCounterFileName } : [],
            .. HardwareContract.Has(target, "bitstream") ? new[] { EspIdfXtensaRuntime.BitstreamFileName } : [],
        ];
        string[] analog =
        [
            .. HardwareContract.Has(target, "pwm") ? new[] { EspIdfXtensaRuntime.PwmFileName } : [],
            .. HardwareContract.Has(target, "adc") ? new[] { EspIdfXtensaRuntime.AdcFileName } : [],
        ];
        // Storage, and ConsolePort on the serial port's port 0 and the USB Serial/JTAG port
        string[] more =
        [
            .. HardwareContract.Has(target, "storage") ? new[] { EspIdfXtensaRuntime.StorageFileName } : [],
            .. HardwareContract.Has(target, "console") && HardwareContract.Has(target, "uart")
                ? new[] { EspIdfXtensaRuntime.ConsolePortFileName } : [],
        ];
        return new RuntimeSources(
        [
            TargetHeader(target), Source(GlueFileName),
            .. features.Contains(EspIdfBuild.Wifi) || features.Contains(EspIdfBuild.Net)
                ? new[] { Source(EspIdfXtensaRuntime.WifiFileName) } : [],
            // the network's sockets: in a program that uses Net only, so that every other program is built as before
            .. features.Contains(EspIdfBuild.Net)
                ? new[] { Source(EspIdfXtensaRuntime.NetCoreFileName), Source(EspIdfXtensaRuntime.NetFileName) } : [],
            // Bluetooth LE's radio layer on NimBLE, for a program that uses Ble (Bluetooth LE step 8)
            .. features.Contains(EspIdfBuild.Ble) ? new[] { Source(EspIdfXtensaRuntime.BleGlueFileName) } : [],
            .. peripherals.Length > 0 ? new[] { Source(EspIdfXtensaRuntime.PeripheralsHeaderFileName) } : [],
            .. peripherals.Select(Source),
            .. analog.Length > 0 ? new[] { Source(EspIdfXtensaRuntime.AnalogHeaderFileName) } : [],
            .. analog.Select(Source),
            .. more.Select(Source),
            // Thread, in a program that uses it only
            .. EspIdfThreadRuntime.Glue(target, features),
            // Zigbee, in a program that uses it only
            .. EspIdfZigbeeRuntime.Glue(features),
        ]);
    }

    /// <summary>
    /// The components whose headers the glue includes, beside those every component requires (ESP-IDF v6.1.1's
    /// tools/cmake/build.cmake, requires_common): esp_timer (esp_timer.h: esp_timer's CMakeLists.txt, INCLUDE_DIRS
    /// "include"), esp_hal_systimer (hal/systimer_ll.h, the timer event's alarm) and esp_hal_usb (hal/usb_serial_jtag_ll.h,
    /// the console's second port), in every program of the target; and the Xtensa runtime's for the peripherals and
    /// Storage the target has (the LL headers' HAL components, esp_partition: <see cref="EspIdfXtensaRuntime.Components"/>),
    /// but its esp_hal_usb for the S3's ConsolePort, which is here already. The same for every program of a target, so
    /// programs with and without a part share one configured ESP-IDF build. hal/gpio_ll.h and hal/uart_ll.h come with
    /// esp_hw_support, which every component requires, and esp_private/systimer.h is its own.
    /// </summary>
    public IReadOnlyList<string> Components(TargetDescription target, IReadOnlyList<EspIdfFeature> features)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(features);
        string[] own = ["esp_timer", "esp_hal_systimer", "esp_hal_usb"];
        return [.. own, .. new EspIdfXtensaRuntime().Components(target, features).Where(component => !own.Contains(component))];
    }

    public IReadOnlyList<string> Sdkconfig(TargetDescription target, IReadOnlyList<EspIdfFeature> features)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(features);
        return
        [
            .. Lines(RuntimeSdkconfigFileName),
            .. features.Contains(EspIdfBuild.Wifi) || features.Contains(EspIdfBuild.Net) ? Lines(EspIdfXtensaRuntime.WifiSdkconfigFileName) : [],
            // lwIP's options of a program that uses Net, and of no other (its own configured build)
            .. features.Contains(EspIdfBuild.Net) ? Lines(EspIdfXtensaRuntime.NetSdkconfigFileName) : [],
            // OpenThread's, of a program that uses Thread (its own configured build)
            .. EspIdfThreadRuntime.Sdkconfig(target, features).SelectMany(Lines),
            // the radio's and mbedTLS's for Zigbee, of a program that uses it (its own configured build)
            .. EspIdfZigbeeRuntime.Sdkconfig(features).SelectMany(Lines),
            .. EspIdfBuild.Network(target) == "openeth" ? Lines(EspIdfXtensaRuntime.OpenethFileName) : [],
            // Bluetooth LE (step 8): NimBLE, the chip's own lines where it has some, and the coexistence with Wi-Fi when
            // the program has both
            .. features.Contains(EspIdfBuild.Ble) ? BleLines(target, features) : [],
        ];
    }

    /// <summary>
    /// The Bluetooth LE sdkconfig lines, as the Xtensa runtime's: <see cref="EspIdfXtensaRuntime.BleSdkconfigFileName"/>'s,
    /// the chip's (<see cref="EspIdfXtensaRuntime.ChipBleSdkconfigFileName"/>; none of the three needs one: their
    /// controllers take NimBLE's connection count, ESP-IDF v6.1.1's components/bt/controller/esp32c6/Kconfig.in
    /// BT_LE_MAX_CONNECTIONS "depends on !BT_NIMBLE_ENABLED", and the C3's is the S3's), then
    /// <see cref="EspIdfXtensaRuntime.BleWifiSdkconfigFileName"/>'s for a program that uses Wi-Fi's radio too, else
    /// <see cref="EspIdfXtensaRuntime.BleAloneSdkconfigFileName"/>'s.
    /// </summary>
    private static IReadOnlyList<string> BleLines(TargetDescription target, IReadOnlyList<EspIdfFeature> features)
    {
        var chip = EspIdfXtensaRuntime.ChipBleSdkconfigFileName(target);
        return
        [
            .. Lines(EspIdfXtensaRuntime.BleSdkconfigFileName),
            .. EmbeddedText.Exists(typeof(EspIdfRiscvRuntime), chip) ? Lines(chip) : [],
            // with Thread or Zigbee the radio has another user, and its lines say how it is shared (EspIdfThreadRuntime,
            // EspIdfZigbeeRuntime)
            .. features.Contains(EspIdfBuild.Thread) || features.Contains(EspIdfBuild.Zigbee) ? [] : Lines(features.Any(feature => feature.UsesWifiRadio)
                ? EspIdfXtensaRuntime.BleWifiSdkconfigFileName : EspIdfXtensaRuntime.BleAloneSdkconfigFileName),
        ];
    }

    /// <summary>
    /// <see cref="TargetHeaderFileName"/> for <paramref name="target"/> (an <see cref="EspIdfBuild.On"/> copy): from its
    /// "espIdf" block, the program's task's core (<c>"core"</c>, 0: these chips have one), priority (<c>"priority"</c>) and
    /// stack (<c>"stack"</c>, bytes); the heap's bytes (the target's heap, 0 for a program that makes no object); and the
    /// entries of the timer, pin and uart events' handlers (chipsharp_isr_irq&lt;n&gt; with n the "interrupts" table's "irq";
    /// a name nothing defines for an event the table does not have, and for the uart event where the ESP-IDF build has no
    /// serial port), which espidf_riscv.c and espidf_uart.c include.
    /// </summary>
    /// <exception cref="ChipSharpException">The block lacks a value, or the table names a clear function the glue does not define.</exception>
    public static GeneratedFile TargetHeader(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var core = Number(target, "espIdf.core", 0, 0);
        var priority = Number(target, "espIdf.priority", 1, 24);
        var stack = Bytes(target, "espIdf.stack");
        if (stack < 4096 || stack % 16 != 0)
        {
            throw new ChipSharpException($"Target '{target.Name}': 'espIdf.stack' is {stack} bytes; the program's task's stack " +
                "is at least 4K and a multiple of 16 bytes, e.g. \"16K\".");
        }

        var text = new StringBuilder()
            .Append("// The espidf-riscv runtime's numbers for ").Append(target.Name)
            .Append(" (written by src/ChipSharp.Runtime.EspIdf/EspIdfRiscvRuntime.cs from its \"espIdf\" block, its heap\n")
            .Append("// and its \"interrupts\" table): espidf_riscv.c and espidf_uart.c include it.\n")
            .Append("#ifndef ESPIDF_RISCV_TARGET_H\n#define ESPIDF_RISCV_TARGET_H\n\n")
            .Append("#define CHIPSHARP_TASK_CORE ").Append(Invariant(core)).Append('\n')
            .Append("#define CHIPSHARP_TASK_PRIORITY ").Append(Invariant(priority)).Append('\n')
            .Append("#define CHIPSHARP_STACK_BYTES ").Append(Invariant(stack)).Append('\n')
            .Append("#define CHIPSHARP_HEAP_BYTES ").Append(Invariant(target.HeapSize ?? 0)).Append('\n')
            .Append("#define CHIPSHARP_TIMER_EVENT ").Append(EventEntry(target, "timer")).Append('\n')
            .Append("#define CHIPSHARP_PIN_EVENT ").Append(EventEntry(target, "pin")).Append('\n')
            // the uart event's, where the ESP-IDF build has the serial port (espidf_uart.c, which alone names it)
            .Append("#define CHIPSHARP_UART_EVENT ")
            .Append(HardwareContract.Has(target, "uart") ? EventEntry(target, "uart") : "chipsharp_no_uart_event").Append('\n')
            .Append("\n#endif\n");
        return new GeneratedFile(TargetHeaderFileName, text.ToString());
    }

    /// <summary>The entry the code generator writes for the handler of <paramref name="name"/>, or one nothing defines.</summary>
    private static string EventEntry(TargetDescription target, string name)
    {
        var irq = target.Setting($"interrupts.{name}.irq");
        if (irq is null)
        {
            return $"chipsharp_no_{name}_event";
        }

        var clear = target.Setting($"interrupts.{name}.clear");
        if (clear != ClearFunctions[name])
        {
            throw new ChipSharpException($"Target '{target.Name}': the {name} event's clear function is \"{clear}\"; an " +
                $"ESP-IDF build's runtime (espidf_riscv.c) has {ClearFunctions[name]}.");
        }

        return int.TryParse(irq, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? "chipsharp_isr_irq" + Invariant(number)
            : throw new ChipSharpException($"Target '{target.Name}': 'interrupts.{name}.irq' is \"{irq}\"; it is a number.");
    }

    private static int Number(TargetDescription target, string key, int least, int most)
    {
        var text = target.Setting(key) ?? throw new ChipSharpException($"Target '{target.Name}': '{key}' is missing, which " +
            "an ESP-IDF build's runtime needs (targets/chip/esp32c3.json's block has it).");
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= least && value <= most
            ? value
            : throw new ChipSharpException($"Target '{target.Name}': '{key}' is \"{text}\"; it is a number from {least} to {most}.");
    }

    private static ulong Bytes(TargetDescription target, string key)
    {
        var text = target.Setting(key) ?? throw new ChipSharpException($"Target '{target.Name}': '{key}' is missing, which " +
            "an ESP-IDF build's runtime needs (targets/chip/esp32c3.json's block has it).");
        var t = text.Trim();
        var multiplier = t.Length > 0 ? char.ToUpperInvariant(t[^1]) switch { 'K' => 1UL << 10, 'M' => 1UL << 20, _ => 1UL } : 1UL;
        var digits = multiplier == 1 ? t : t[..^1];
        return ulong.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0
            ? value * multiplier
            : throw new ChipSharpException($"Target '{target.Name}': '{key}' is \"{text}\"; it is a size, e.g. \"16K\".");
    }

    private static string Invariant(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Invariant(ulong value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>The lines of one of this assembly's sdkconfig files, without the empty ones.</summary>
    private static IReadOnlyList<string> Lines(string fileName) =>
        [.. EmbeddedText.Read(typeof(EspIdfRiscvRuntime), fileName).ReplaceLineEndings("\n").Split('\n')
            .Where(line => line.Trim().Length > 0)];

    /// <summary>One of this assembly's files by name, e.g. <see cref="GlueFileName"/>.</summary>
    public static GeneratedFile Source(string fileName) => new(fileName, EmbeddedText.Read(typeof(EspIdfRiscvRuntime), fileName));
}
