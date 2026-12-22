using System.Globalization;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.ArmV6M;

namespace ChipSharp.Runtime.EspIdf;

/// <summary>
/// The runtime "espidf-xtensa": an ESP-IDF build's (<see cref="EspIdfBuild"/>) on the Xtensa chips with register windows
/// (the ESP32-S3 in Wi-Fi wave 1, the ESP32 in wave 2): what the freestanding esp32s3 runtime gives a program, on
/// ESP-IDF, which owns the chip (the handoff of 2026-12-20, section 4 B; the Wi-Fi study, section 2).
/// <list type="bullet">
/// <item><see cref="Startup"/>: <see cref="ProgramFileName"/> (what the program's signs change: piece E3) and the portable
/// files esp-clang compiles with the program (the Wi-Fi prototype's probe's
/// objects): the hardware contract's header, the console's text, C#'s throw, fmod and the Math methods, floats as text,
/// strings, the heap and its collector (for a target with a heap), the failures' messages (the Espressif layer's
/// espressif_failures.c, which also has the stack overflow's, the heap's, chipsharp_hardware_failure and
/// chipsharp_fatal).</item>
/// <item><see cref="Glue"/>, built by ESP-IDF's GCC in the generated component: <see cref="TargetHeaderFileName"/>, written
/// for the target (the program's task's core, priority and stack, the heap, the events' entries: <see cref="TargetHeader"/>);
/// <see cref="GlueFileName"/> (the program's task, the stack checks' limit and overflow, the heap's memory and stack
/// scan, the console both ways on UART0, delays and the clock on esp_timer, the timer event on core 1's CCOMPARE0, the
/// pin event, pins, registers, Interrupts.Off, the stops: <see cref="EspIdfBuild.GlueSymbols"/> and the rest of
/// <see cref="HardwareContract.For"/>(target) but the features' sections and the peripherals'); for a program that uses
/// Wi-Fi or Net, <see cref="WifiFileName"/> (the contract's Wi-Fi section on esp_wifi, QEMU's OpenCores MAC or no
/// network); for a program that uses Net, <see cref="NetCoreFileName"/> over <see cref="NetFileName"/> (lwIP); for one
/// that uses WifiAccessPoint or EspNow, <see cref="AccessPointFileName"/> or <see cref="EspNowFileName"/> over
/// <see cref="RadioFileName"/>, which starts and stops the radio for them and the station; and,
/// on a target whose ESP-IDF build has them (the ESP32-S3's since Wi-Fi wave 2's piece E1, the ESP32's since E2b), the
/// serial ports with the uart event (<see cref="UartFileName"/>; on the ESP32 with Uart.Close and DetectBaud, which need
/// <see cref="UartControlRuntime.HeaderFileName"/>), I2C (<see cref="I2cFileName"/>) and SPI (<see cref="SpiFileName"/>),
/// the pulse counters (<see cref="PulseCounterFileName"/>) and the bit streams (<see cref="BitstreamFileName"/>: E2b) with
/// the header they share (<see cref="PeripheralsHeaderFileName"/>), and PWM (<see cref="PwmFileName"/>), the ADC with the
/// S3's temperature sensor (<see cref="AdcFileName"/>) and the ESP32's DAC (<see cref="DacFileName"/>) with theirs
/// (<see cref="AnalogHeaderFileName"/>: piece E2a), Storage (<see cref="StorageFileName"/>), ConsolePort
/// (<see cref="ConsolePortFileName"/>) and, on a board whose block names a PSRAM, the heap in it (<see cref="PsramFileName"/>:
/// piece E3), in every program of the target whether it calls them or not (ESP-IDF's
/// link drops what nothing calls: -Wl,--gc-sections, ESP-IDF v6.1.1's CMakeLists.txt line 291, with -ffunction-sections
/// and -fdata-sections, tools/cmake/build.cmake line 178), so that the generated component stays the same.</item>
/// <item><see cref="Sdkconfig"/>: the runtime's lines (<see cref="RuntimeSdkconfigFileName"/>: FreeRTOS at 1 kHz, the
/// watchdogs off core 1, floats in handlers, stdout's "\n" as it is), the chip's own (<see cref="ChipSdkconfigFileName"/>:
/// the ESP32's FreeRTOS tick on core timer 1), a PSRAM's (<see cref="PsramSdkconfigFileName"/>: piece E3), then Wi-Fi's
/// (<see cref="WifiSdkconfigFileName"/>)
/// for a program that uses it, Net, WifiAccessPoint or EspNow, Net's (<see cref="NetSdkconfigFileName"/>) for a program
/// that uses Net, the access point's (<see cref="AccessPointSdkconfigFileName"/>) for one that uses WifiAccessPoint, the
/// network "openeth"'s (<see cref="OpenethFileName"/>); then Bluetooth LE's for a program that uses Ble
/// (<see cref="BleSdkconfigFileName"/>, the chip's, and the coexistence with Wi-Fi: step 7).</item>
/// <item>Bluetooth LE (step 7), for a program that uses Ble or BleSerial alone: the core every radio shares
/// (<see cref="BleFileName"/>) among <see cref="Startup"/>'s files and its radio layer on NimBLE (<see cref="BleGlueFileName"/>)
/// in <see cref="Glue"/>; every other program's files are as they were.</item>
/// <item><see cref="Components"/>: the HAL components of the peripherals' LL headers (esp_hal_i2c's hal/i2c_ll.h,
/// esp_hal_gpspi's hal/spi_ll.h, esp_hal_pcnt's hal/pcnt_ll.h, esp_hal_rmt's hal/rmt_ll.h; hal/uart_ll.h and hal/gpio_ll.h
/// come with esp_hw_support, which every component requires), on a target whose ESP-IDF build has I2C, SPI, the pulse
/// counters and the bit streams, for every program of it; esp_hal_ledc (hal/ledc_ll.h) and esp_hal_ana_conv
/// (hal/adc_ll.h, hal/dac_ll.h, hal/temperature_sensor_ll.h) where it has PWM, the ADC or the DAC; esp_partition where it
/// has Storage, and on the S3 esp_hal_usb (hal/usb_serial_jtag_ll.h, ConsolePort's second port: piece E3).</item>
/// </list>
/// The program's own handlers of the target's events are its objects' (chipsharp_isr_irq&lt;n&gt;, with n the target's
/// "interrupts" table's "irq"); the glue calls them from the interrupts it allocates on the program's core.
/// </summary>
public sealed class EspIdfXtensaRuntime : IEspIdfRuntime
{
    /// <summary>The glue's C file: the program's task and the contract's chip half.</summary>
    public const string GlueFileName = "espidf_xtensa.c";

    /// <summary>The glue's header written for the target (<see cref="TargetHeader"/>), which <see cref="GlueFileName"/> includes.</summary>
    public const string TargetHeaderFileName = "espidf_xtensa_target.h";

    /// <summary>The Wi-Fi contract's C file.</summary>
    public const string WifiFileName = "espidf_wifi.c";

    /// <summary>
    /// The network's sockets (the feature Net): the core every IP stack shares (src/ChipSharp.Runtime.Shared), over
    /// <see cref="NetFileName"/>, lwIP's port; with <see cref="WifiFileName"/>, which starts the network.
    /// </summary>
    public const string NetCoreFileName = "chipsharp_net.c";

    /// <summary>lwIP under <see cref="NetCoreFileName"/>: the sockets, the DNS client, the network "openeth"'s DNS server.</summary>
    public const string NetFileName = "espidf_net.c";

    /// <summary>The sdkconfig lines of a program that uses Net: lwIP's receive accounting, which Net.Available reads.</summary>
    public const string NetSdkconfigFileName = "sdkconfig.net";

    /// <summary>
    /// The radio's one owner in a program that uses WifiAccessPoint or EspNow (the features AccessPoint and EspNow): the
    /// Wi-Fi driver's start, its mode and its stop, for the station, the access point and ESP-NOW in any order; with its
    /// header, <see cref="RadioHeaderFileName"/>. No other program has it (<see cref="StationSource"/>).
    /// </summary>
    public const string RadioFileName = "espidf_radio.c";

    /// <summary>The header of <see cref="RadioFileName"/>, which the files over it include.</summary>
    public const string RadioHeaderFileName = "espidf_radio.h";

    /// <summary>The Wi-Fi access point (WifiAccessPoint, the feature AccessPoint): ESP-IDF's SoftAP and DHCP server.</summary>
    public const string AccessPointFileName = "espidf_access_point.c";

    /// <summary>ESP-NOW (EspNow, the feature EspNow): ESP-IDF's, with the queue of messages that came.</summary>
    public const string EspNowFileName = "espidf_espnow.c";

    /// <summary>The sdkconfig lines of a program that uses WifiAccessPoint: as many stations as its Start takes, 15.</summary>
    public const string AccessPointSdkconfigFileName = "sdkconfig.accesspoint";

    /// <summary>The header the peripherals' files share (the GPIO matrix, the time limits, the hooks of <see cref="GlueFileName"/>).</summary>
    public const string PeripheralsHeaderFileName = "espidf_peripherals.h";

    /// <summary>The serial ports (Uart) and the uart event: the "uart" capability's functions.</summary>
    public const string UartFileName = "espidf_uart.c";

    /// <summary>The I2C buses: the "i2c" capability's functions.</summary>
    public const string I2cFileName = "espidf_i2c.c";

    /// <summary>The SPI buses: the "spi" capability's functions.</summary>
    public const string SpiFileName = "espidf_spi.c";

    /// <summary>
    /// The header the analog parts' files share (<see cref="PwmFileName"/>, <see cref="AdcFileName"/>,
    /// <see cref="DacFileName"/>: ESP-IDF's locks they take, the failure stop's pointer, the pads).
    /// </summary>
    public const string AnalogHeaderFileName = "espidf_analog.h";

    /// <summary>The PWM outputs on the LEDC: the "pwm" capability's functions (Wi-Fi wave 2, piece E2a).</summary>
    public const string PwmFileName = "espidf_pwm.c";

    /// <summary>The analog inputs on ADC1 and the S3's temperature sensor: the "adc" capability's functions.</summary>
    public const string AdcFileName = "espidf_adc.c";

    /// <summary>The ESP32's DAC outputs: the "dac" capability's functions.</summary>
    public const string DacFileName = "espidf_dac.c";
    /// <summary>The pulse counters (the PCNT): the "pulseCounter" capability's functions (Wi-Fi wave 2, piece E2b).</summary>
    public const string PulseCounterFileName = "espidf_pulse_counter.c";

    /// <summary>The bit streams (the RMT), which Ws2812Pin uses: the "bitstream" capability's functions (piece E2b).</summary>
    public const string BitstreamFileName = "espidf_bitstream.c";

    /// <summary>Storage on the partition table's "storage" partition: the "storage" capability's functions (Wi-Fi wave 2, piece E3).</summary>
    public const string StorageFileName = "espidf_storage.c";

    /// <summary>ConsolePort, the console's port as raw bytes: "The console's port" (guard "console"), piece E3.</summary>
    public const string ConsolePortFileName = "espidf_console_port.c";

    /// <summary>The managed heap in the board's PSRAM, for a target whose "espIdf" block names one (piece E3).</summary>
    public const string PsramFileName = "espidf_psram.c";

    /// <summary>
    /// Bluetooth LE's radio layer on ESP-IDF's NimBLE host, under the core every radio shares (<see cref="BleFileName"/>),
    /// for a program that uses Ble or BleSerial (the feature <see cref="EspIdfBuild.Ble"/>: Bluetooth LE step 7).
    /// </summary>
    public const string BleGlueFileName = "espidf_ble.c";

    /// <summary>
    /// Bluetooth LE's core shared with the other radios (src/ChipSharp.Runtime.Shared): esp-clang compiles it with the
    /// program, for a target with the capability "ble" (the copy <see cref="EspIdfBuild.On"/> makes for a program that uses
    /// Ble), as the nRF52840's and the PC's runtimes do.
    /// </summary>
    public const string BleFileName = "chipsharp_ble.c";

    /// <summary>
    /// The board's own Ethernet port on esp_eth (the ESP32's EMAC and the board's PHY, or QEMU's MAC on a test board), for a
    /// program that uses ChipSharp.Hardware.Ethernet (the feature <see cref="EspIdfBuild.Ethernet"/>: native Ethernet A),
    /// after the board's pins as defines (<see cref="EthernetSource"/>).
    /// </summary>
    public const string EthernetFileName = "espidf_ethernet.c";

    /// <summary>The sdkconfig lines of a program that uses Ethernet (native Ethernet A).</summary>
    public const string EthernetSdkconfigFileName = "sdkconfig.ethernet";

    /// <summary>The sdkconfig lines of a program that uses Bluetooth LE (NimBLE on): Bluetooth LE step 7.</summary>
    public const string BleSdkconfigFileName = "sdkconfig.ble";

    /// <summary>The sdkconfig line of a program that uses Bluetooth LE without Wi-Fi (no coexistence).</summary>
    public const string BleAloneSdkconfigFileName = "sdkconfig.ble.alone";

    /// <summary>The sdkconfig line of a program that uses Bluetooth LE and Wi-Fi (ESP-IDF's software coexistence).</summary>
    public const string BleWifiSdkconfigFileName = "sdkconfig.ble.wifi";

    /// <summary>
    /// The Bluetooth LE sdkconfig lines of one chip alone, after <see cref="BleSdkconfigFileName"/>'s: "sdkconfig.ble." and
    /// the chip file's <c>"espIdf.target"</c>, when the runtime has such a file (the ESP32's: its controller in BLE mode
    /// alone, one connection); none for the S3.
    /// </summary>
    public static string ChipBleSdkconfigFileName(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return BleSdkconfigFileName + "." + (target.Setting("espIdf.target") ?? "");
    }

    /// <summary>
    /// The part esp-clang compiles with the program, in its folder, so that it sees the signs the code generators add for
    /// a part the program uses (chipsharp_console_port.h: ChipSharp.Abstractions' ConsolePortRuntime), which the glue, the
    /// same for every program of a board, cannot (piece E3).
    /// </summary>
    public const string ProgramFileName = "espidf_program.c";

    /// <summary>
    /// The sdkconfig lines of a target whose "espIdf" block names a PSRAM (<c>"psram"</c>: "octal" or "quad"): ESP-IDF's
    /// PSRAM, for the managed heap (piece E3).
    /// </summary>
    public const string PsramSdkconfigFileName = "sdkconfig.psram";

    /// <summary>The sdkconfig lines of a block whose PSRAM is "octal", after <see cref="PsramSdkconfigFileName"/>'s.</summary>
    public const string OctalPsramSdkconfigFileName = "sdkconfig.psram.octal";

    /// <summary>The PSRAMs the block's <c>"psram"</c> may name: "octal" (eight lines), "quad" (four, ESP-IDF's default).</summary>
    public static IReadOnlyList<string> PsramModes { get; } = ["octal", "quad"];

    /// <summary>
    /// The PSRAM sdkconfig lines of one chip alone, after <see cref="PsramSdkconfigFileName"/>'s: "sdkconfig.psram." and the
    /// chip file's <c>"espIdf.target"</c>, when the runtime has such a file (the S3's: the program run from the PSRAM, so
    /// that the cache stays on while the flash is written); none for the ESP32.
    /// </summary>
    public static string ChipPsramSdkconfigFileName(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return PsramSdkconfigFileName + "." + (target.Setting("espIdf.target") ?? "");
    }

    /// <summary>
    /// The PSRAM <paramref name="target"/>'s "espIdf" block names (<c>"psram"</c>: one of <see cref="PsramModes"/>), or null
    /// when it names none: the managed heap is then a static block of internal RAM.
    /// </summary>
    /// <exception cref="ChipSharpException">It names another.</exception>
    public static string? Psram(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var mode = target.Setting("espIdf.psram");
        return mode is null || PsramModes.Contains(mode, StringComparer.Ordinal)
            ? mode
            : throw new ChipSharpException($"Target '{target.Name}': 'espIdf.psram' is \"{mode}\"; it is one of " +
                $"{string.Join(", ", PsramModes)}, the board's PSRAM, or absent for a board without one.");
    }

    /// <summary>The sdkconfig lines every ESP-IDF build of this runtime has.</summary>
    public const string RuntimeSdkconfigFileName = "sdkconfig.runtime";

    /// <summary>The sdkconfig lines of a program that uses Wi-Fi (on any network).</summary>
    public const string WifiSdkconfigFileName = "sdkconfig.wifi";

    /// <summary>The sdkconfig lines of the network "openeth".</summary>
    public const string OpenethFileName = "sdkconfig.openeth";

    /// <summary>
    /// The sdkconfig lines of one chip alone, after <see cref="RuntimeSdkconfigFileName"/>'s: "sdkconfig." and the chip
    /// file's <c>"espIdf.target"</c>, when the runtime has such a file (the ESP32's, sdkconfig.esp32: FreeRTOS's tick on
    /// core timer 1, so that core 1's timer 0 is the timer event's as on the S3); none for the S3.
    /// </summary>
    public static string ChipSdkconfigFileName(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return "sdkconfig." + (target.Setting("espIdf.target") ?? "");
    }

    /// <summary>
    /// The clear functions of the events the glue defines, by event (the target's "interrupts" table names one for each
    /// event it has: esp32s3.json's), each run before its handler: the timer's and the pin's (<see cref="GlueFileName"/>),
    /// the uart's (<see cref="UartFileName"/>).
    /// </summary>
    public static IReadOnlyDictionary<string, string> ClearFunctions { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["timer"] = "chipsharp_clear_timer_event",
        ["pin"] = "chipsharp_clear_pin_event",
        ["uart"] = "chipsharp_clear_uart_event",
    };

    /// <summary>The portable files every program has (the probe's objects but the heap's).</summary>
    private static readonly string[] Portable =
    [
        "chipsharp_console.c", "chipsharp_exceptions.c", "chipsharp_float_math.c", "chipsharp_float_text.c",
        "chipsharp_math.c", "chipsharp_math_amd.c", "chipsharp_math_musl.c", "chipsharp_string.c", "espressif_failures.c",
    ];

    /// <summary>The heap's portable files, for a target with a heap.</summary>
    private static readonly string[] Heap = ["chipsharp_heap.c", "chipsharp_string_heap.c"];

    public string Name => "espidf-xtensa";

    public RuntimeSources Startup(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources(
        [
            Source(HardwareContract.HeaderFileName), .. Portable.Select(Source), .. target.HasHeap ? Heap.Select(Source) : [],
            // what the glue cannot see (Wi-Fi wave 2, piece E3): an object with nothing in it for a program without a sign
            Source(ProgramFileName),
            // Bluetooth LE's core, for a program that uses Ble (Bluetooth LE step 7: the copy's capability "ble"), after
            // the rest, so that every other program's objects stay as they were
            .. target.HasCapability("ble") ? new[] { Source(BleFileName) } : [],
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
        string[] peripherals =
        [
            .. HardwareContract.Has(target, "uart") ? new[] { UartFileName } : [],
            .. HardwareContract.Has(target, "i2c") ? new[] { I2cFileName } : [],
            .. HardwareContract.Has(target, "spi") ? new[] { SpiFileName } : [],
            .. HardwareContract.Has(target, "pulseCounter") ? new[] { PulseCounterFileName } : [],
            .. HardwareContract.Has(target, "bitstream") ? new[] { BitstreamFileName } : [],
        ];
        // PWM, the ADC and the DAC (Wi-Fi wave 2, piece E2a), on a target whose ESP-IDF build has them, likewise
        string[] analog =
        [
            .. HardwareContract.Has(target, "pwm") ? new[] { PwmFileName } : [],
            .. HardwareContract.Has(target, "adc") ? new[] { AdcFileName } : [],
            .. HardwareContract.Has(target, "dac") ? new[] { DacFileName } : [],
        ];
        // Storage, ConsolePort (on the serial ports' port 0) and the heap in the PSRAM (Wi-Fi wave 2, piece E3), likewise
        string[] more =
        [
            .. HardwareContract.Has(target, "storage") ? new[] { StorageFileName } : [],
            .. HardwareContract.Has(target, "console") && HardwareContract.Has(target, "uart") ? new[] { ConsolePortFileName } : [],
            .. Psram(target) is not null ? new[] { PsramFileName } : [],
        ];
        return new RuntimeSources(
        [
            TargetHeader(target), Source(GlueFileName),
            .. UsesStation(features) ? new[] { StationSource(features) } : [],
            // the network's sockets: in a program that uses Net only, so that every other program is built as before
            .. features.Contains(EspIdfBuild.Net) ? new[] { Source(NetCoreFileName), Source(NetFileName) } : [],
            // the access point and ESP-NOW over the radio they share with the station: in a program that uses one only, too
            .. SharesRadio(features) ? new[] { Source(RadioHeaderFileName), Source(RadioFileName) } : [],
            .. features.Contains(EspIdfBuild.AccessPoint) ? new[] { Source(AccessPointFileName) } : [],
            .. features.Contains(EspIdfBuild.EspNow) ? new[] { Source(EspNowFileName) } : [],
            // Bluetooth LE's radio layer on NimBLE, for a program that uses Ble (Bluetooth LE step 7)
            .. features.Contains(EspIdfBuild.Ble) ? new[] { Source(BleGlueFileName) } : [],
            // the board's Ethernet port, for a program that uses Ethernet (native Ethernet A)
            .. features.Contains(EspIdfBuild.Ethernet) ? new[] { EthernetSource(target) } : [],
            .. peripherals.Length > 0 ? new[] { Source(PeripheralsHeaderFileName) } : [],
            // Uart.Close and DetectBaud's shared part (src/ChipSharp.Runtime.Shared/chipsharp_uart_control.h), where the
            // ESP-IDF build has them (the ESP32's: E2b), in every program of the target, as the files above
            .. HardwareContract.Has(target, "uart") && HardwareContract.Has(target, "uartControl") ? UartControlRuntime.Files : [],
            .. peripherals.Select(Source),
            .. analog.Length > 0 ? new[] { Source(AnalogHeaderFileName) } : [],
            .. analog.Select(Source),
            .. more.Select(Source),
        ]);
    }

    /// <summary>
    /// True when the program has the Wi-Fi station's file: it uses Wifi, or Net without Ethernet (Net's network is then
    /// the station's, which starts it: the networking handoff, section 4.2). A program that uses Net and Ethernet has the
    /// port's network alone, and no Wi-Fi.
    /// </summary>
    private static bool UsesStation(IReadOnlyList<EspIdfFeature> features) =>
        features.Contains(EspIdfBuild.Wifi) || (features.Contains(EspIdfBuild.Net) && !features.Contains(EspIdfBuild.Ethernet));

    /// <summary>
    /// <see cref="EthernetFileName"/> after the board's Ethernet port as defines (<see cref="EspIdfBuild.EthernetOf"/>):
    /// CHIPSHARP_ETH_PHY_ADDRESS, _MDC, _MDIO, _CLOCK_OUT (1 for the ESP32's clock out, 0 for the board's oscillator in),
    /// _CLOCK_PIN, _RESET_PIN (-1 for none), _RESET_LOW_MS and _AFTER_RESET_MS (0 for ESP-IDF's defaults), then
    /// <c>#line 1</c>, so that the file's own lines keep their numbers. A test board of QEMU's MAC has them too, unused.
    /// </summary>
    /// <exception cref="ChipSharpException">The target's board names no Ethernet port.</exception>
    internal static GeneratedFile EthernetSource(TargetDescription target)
    {
        var ethernet = EspIdfBuild.EthernetOf(target)
            ?? throw new ChipSharpException($"Target '{target.Name}' names no Ethernet port ('espIdf.ethernet').");
        var file = Source(EthernetFileName);
        (string Name, int Value)[] values =
        [
            ("PHY_ADDRESS", ethernet.PhyAddress), ("MDC", ethernet.Mdc), ("MDIO", ethernet.Mdio),
            ("CLOCK_OUT", ethernet.ClockOut ? 1 : 0), ("CLOCK_PIN", ethernet.ClockPin), ("RESET_PIN", ethernet.ResetPin),
            ("RESET_LOW_MS", ethernet.ResetLowMilliseconds), ("AFTER_RESET_MS", ethernet.AfterResetMilliseconds),
        ];
        var defines = string.Join("", values.Select(define =>
            FormattableString.Invariant($"#define CHIPSHARP_ETH_{define.Name} {define.Value}\n")));
        return file with { Content = $"{defines}#line 1\n{file.Content}" };
    }

    /// <summary>
    /// True when the program's radio has more users than the station: it uses WifiAccessPoint or EspNow, so
    /// <see cref="RadioFileName"/> alone starts and stops the driver.
    /// </summary>
    private static bool SharesRadio(IReadOnlyList<EspIdfFeature> features) =>
        features.Contains(EspIdfBuild.AccessPoint) || features.Contains(EspIdfBuild.EspNow);

    /// <summary>
    /// The station's file, <see cref="WifiFileName"/>, as it is; in a program whose radio is shared
    /// (<see cref="SharesRadio"/>), after two lines that make the three calls of its start that would take the driver for
    /// the station alone <see cref="RadioFileName"/>'s (<see cref="RadioHeaderFileName"/> says which). Not a condition in
    /// the file itself: its lines' numbers are in the ELF's debug information, whose SHA-256 ESP-IDF writes into the app,
    /// so any line more would change every Wi-Fi program's image.
    /// </summary>
    private static GeneratedFile StationSource(IReadOnlyList<EspIdfFeature> features)
    {
        var station = Source(WifiFileName);
        return SharesRadio(features)
            ? station with
            {
                Content = $"#define CHIPSHARP_RADIO_SHARED 1\n#include \"{RadioHeaderFileName}\"\n#line 1\n{station.Content}",
            }
            : station;
    }

    /// <summary>
    /// The HAL components whose LL headers the peripherals' files include, for a target whose ESP-IDF build has them: the
    /// same for every program of the target (the glue has the files whether a program calls them or not), so programs with
    /// and without a peripheral share one configured ESP-IDF build (EspIdfToolchain.Key) and a switch between them only
    /// links again. ESP-IDF v6.1.1: esp_hal_i2c's CMakeLists.txt (INCLUDE_DIRS "esp32s3/include", REQUIRES soc hal),
    /// esp_hal_gpspi's (the same, and esp_hal_dma), esp_hal_pcnt's and esp_hal_rmt's (INCLUDE_DIRS "include" and the
    /// chip's, REQUIRES soc hal: the pulse counters' and bit streams', E2b); hal/uart_ll.h and hal/gpio_ll.h are esp_hal_uart's and esp_hal_gpio's,
    /// which esp_hw_support requires publicly (its CMakeLists.txt line 15), and esp_hw_support every component
    /// (tools/cmake/build.cmake, requires_common); esp_private/periph_ctrl.h and esp_intr_alloc.h are esp_hw_support's.
    /// </summary>
    public IReadOnlyList<string> Components(TargetDescription target, IReadOnlyList<EspIdfFeature> features)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(features);
        return
        [
            .. HardwareContract.Has(target, "i2c") ? new[] { "esp_hal_i2c" } : [],
            .. HardwareContract.Has(target, "spi") ? new[] { "esp_hal_gpspi" } : [],
            // E2a: hal/ledc_ll.h is esp_hal_ledc's (its CMakeLists.txt: INCLUDE_DIRS "<chip>/include", REQUIRES soc hal);
            // hal/adc_ll.h, hal/dac_ll.h, hal/temperature_sensor_ll.h and temperature_sensor_periph.h are
            // esp_hal_ana_conv's, which esp_hw_support already builds (its CMakeLists.txt line 24, PRIV_REQUIRES)
            .. HardwareContract.Has(target, "pwm") ? new[] { "esp_hal_ledc" } : [],
            .. HardwareContract.Has(target, "adc") || HardwareContract.Has(target, "dac") ? new[] { "esp_hal_ana_conv" } : [],
            .. HardwareContract.Has(target, "pulseCounter") ? new[] { "esp_hal_pcnt" } : [],
            .. HardwareContract.Has(target, "bitstream") ? new[] { "esp_hal_rmt" } : [],
            // E3: esp_partition.h is esp_partition's (its CMakeLists.txt: INCLUDE_DIRS "include", REQUIRES esp_blockdev);
            // hal/usb_serial_jtag_ll.h, the S3's ConsolePort's second port, esp_hal_usb's (INCLUDE_DIRS "<chip>/include",
            // REQUIRES soc hal); soc/uart_pins.h, esp_log.h and esp_heap_caps.h come with every component (soc, log, heap)
            .. HardwareContract.Has(target, "storage") ? new[] { "esp_partition" } : [],
            .. HardwareContract.Has(target, "console") && HardwareContract.Has(target, "uart") && UsbSerialJtag(target)
                ? new[] { "esp_hal_usb" } : [],
        ];
    }

    /// <summary>
    /// True when the target's chip has the USB Serial/JTAG controller its ConsolePort writes and reads beside UART0, as the
    /// freestanding build's (the ESP32-S3: ESP-IDF's soc_caps.h SOC_USB_SERIAL_JTAG_SUPPORTED; the ESP32 has none).
    /// </summary>
    private static bool UsbSerialJtag(TargetDescription target) =>
        string.Equals(target.Setting("espIdf.target"), "esp32s3", StringComparison.Ordinal);

    public IReadOnlyList<string> Sdkconfig(TargetDescription target, IReadOnlyList<EspIdfFeature> features)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(features);
        var chip = ChipSdkconfigFileName(target);
        return
        [
            .. Lines(RuntimeSdkconfigFileName),
            .. EmbeddedText.Exists(typeof(EspIdfXtensaRuntime), chip) ? Lines(chip) : [],
            // a board with a PSRAM (Wi-Fi wave 2, piece E3): every program of it, so that they share one ESP-IDF build
            .. Psram(target) is { } psram ? PsramLines(target, psram) : [],
            .. UsesStation(features) || SharesRadio(features) ? Lines(WifiSdkconfigFileName) : [],
            // lwIP's options of a program that uses Net, and of no other (its own configured build)
            .. features.Contains(EspIdfBuild.Net) ? Lines(NetSdkconfigFileName) : [],
            // as many stations as WifiAccessPoint.Start takes, in a program that uses it, and in no other
            .. features.Contains(EspIdfBuild.AccessPoint) ? Lines(AccessPointSdkconfigFileName) : [],
            .. EspIdfBuild.Network(target) == "openeth" ? Lines(OpenethFileName) : [],
            // Bluetooth LE (step 7): NimBLE, the chip's own lines, and the coexistence with Wi-Fi when the program has both
            .. features.Contains(EspIdfBuild.Ble) ? BleLines(target, features) : [],
            // the board's Ethernet port (native Ethernet A), last
            .. features.Contains(EspIdfBuild.Ethernet) ? Lines(EthernetSdkconfigFileName) : [],
        ];
    }

    /// <summary>
    /// The Bluetooth LE sdkconfig lines: <see cref="BleSdkconfigFileName"/>'s, the chip's
    /// (<see cref="ChipBleSdkconfigFileName"/>), then <see cref="BleWifiSdkconfigFileName"/>'s for a program that uses
    /// Wi-Fi's radio too (<see cref="EspIdfFeature.UsesWifiRadio"/>), else <see cref="BleAloneSdkconfigFileName"/>'s.
    /// </summary>
    private static IReadOnlyList<string> BleLines(TargetDescription target, IReadOnlyList<EspIdfFeature> features)
    {
        var chip = ChipBleSdkconfigFileName(target);
        return
        [
            .. Lines(BleSdkconfigFileName),
            .. EmbeddedText.Exists(typeof(EspIdfXtensaRuntime), chip) ? Lines(chip) : [],
            .. Lines(features.Any(feature => feature.UsesWifiRadio) ? BleWifiSdkconfigFileName : BleAloneSdkconfigFileName),
        ];
    }

    /// <summary>The PSRAM's sdkconfig lines: <see cref="PsramSdkconfigFileName"/>'s, the mode's and the chip's.</summary>
    private static IReadOnlyList<string> PsramLines(TargetDescription target, string psram)
    {
        var chip = ChipPsramSdkconfigFileName(target);
        return
        [
            .. Lines(PsramSdkconfigFileName),
            .. psram == "octal" ? Lines(OctalPsramSdkconfigFileName) : [],
            .. EmbeddedText.Exists(typeof(EspIdfXtensaRuntime), chip) ? Lines(chip) : [],
        ];
    }

    /// <summary>
    /// <see cref="TargetHeaderFileName"/> for <paramref name="target"/> (an <see cref="EspIdfBuild.On"/> copy): from its
    /// "espIdf" block, the program's task's core (<c>"core"</c>), priority (<c>"priority"</c>) and stack
    /// (<c>"stack"</c>, bytes); the heap's bytes (the target's heap, 0 for a program that makes no object); and the
    /// entries of the timer, pin and uart events' handlers (chipsharp_isr_irq&lt;n&gt; with n the "interrupts" table's
    /// "irq"; a name nothing defines for an event the table does not have, and for the uart event where the ESP-IDF build
    /// has no serial ports).
    /// </summary>
    /// <exception cref="ChipSharpException">The block lacks a value, or the table names a clear function the glue does not define.</exception>
    public static GeneratedFile TargetHeader(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var core = Number(target, "espIdf.core", 0, 1);
        var priority = Number(target, "espIdf.priority", 1, 24);
        var stack = Bytes(target, "espIdf.stack");
        if (stack < 4096 || stack % 16 != 0)
        {
            throw new ChipSharpException($"Target '{target.Name}': 'espIdf.stack' is {stack} bytes; the program's task's stack " +
                "is at least 4K and a multiple of 16 bytes, e.g. \"16K\".");
        }

        var text = new StringBuilder()
            .Append("// The espidf-xtensa runtime's numbers for ").Append(target.Name)
            .Append(" (written by src/ChipSharp.Runtime.EspIdf/EspIdfXtensaRuntime.cs from its \"espIdf\" block, its heap\n")
            .Append("// and its \"interrupts\" table): espidf_xtensa.c includes it.\n")
            .Append("#ifndef ESPIDF_XTENSA_TARGET_H\n#define ESPIDF_XTENSA_TARGET_H\n\n")
            .Append("#define CHIPSHARP_TASK_CORE ").Append(Invariant(core)).Append('\n')
            .Append("#define CHIPSHARP_TASK_PRIORITY ").Append(Invariant(priority)).Append('\n')
            .Append("#define CHIPSHARP_STACK_BYTES ").Append(Invariant(stack)).Append('\n')
            .Append("#define CHIPSHARP_HEAP_BYTES ").Append(Invariant(target.HeapSize ?? 0)).Append('\n')
            // the heap a block of the board's PSRAM, up to CHIPSHARP_HEAP_BYTES (espidf_psram.c: Wi-Fi wave 2, piece E3)
            .Append(Psram(target) is not null && (target.HeapSize ?? 0) > 0 ? "#define CHIPSHARP_HEAP_PSRAM 1\n" : "")
            .Append("#define CHIPSHARP_TIMER_EVENT ").Append(EventEntry(target, "timer")).Append('\n')
            .Append("#define CHIPSHARP_PIN_EVENT ").Append(EventEntry(target, "pin")).Append('\n')
            // the uart event's, where the ESP-IDF build has the serial ports (UartFileName, which alone names it)
            .Append("#define CHIPSHARP_UART_EVENT ")
            .Append(HardwareContract.Has(target, "uart") ? EventEntry(target, "uart") : "chipsharp_no_uart_event").Append('\n')
            // a uart event whose entry runs no clear function (the ESP32's table names none: its freestanding runtime has
            // nothing to clear), so UartFileName clears before it runs the entry (Wi-Fi wave 2, piece E2b)
            .Append(HardwareContract.Has(target, "uart") && UartEventClearsItself(target)
                ? "#define CHIPSHARP_UART_EVENT_NO_CLEAR 1\n" : "")
            .Append("\n#endif\n");
        return new GeneratedFile(TargetHeaderFileName, text.ToString());
    }

    /// <summary>
    /// True when the target's uart event has an entry but its table names no clear function (the ESP32's: esp32.json's
    /// <c>"uart": { "irq": 18 }</c>): the entry the code generator writes runs the program's method alone, and
    /// <see cref="UartFileName"/>'s interrupts clear first (CHIPSHARP_UART_EVENT_NO_CLEAR).
    /// </summary>
    private static bool UartEventClearsItself(TargetDescription target) =>
        target.Setting("interrupts.uart.irq") is not null && target.Setting("interrupts.uart.clear") is null;

    /// <summary>The entry the code generator writes for the handler of <paramref name="name"/>, or one nothing defines.</summary>
    private static string EventEntry(TargetDescription target, string name)
    {
        var irq = target.Setting($"interrupts.{name}.irq");
        if (irq is null)
        {
            return $"chipsharp_no_{name}_event";
        }

        var clear = target.Setting($"interrupts.{name}.clear");
        if (clear != ClearFunctions[name] && !(name == "uart" && UartEventClearsItself(target)))
        {
            throw new ChipSharpException($"Target '{target.Name}': the {name} event's clear function is \"{clear}\"; an " +
                $"ESP-IDF build's runtime (espidf_xtensa.c) has {ClearFunctions[name]}.");
        }

        return int.TryParse(irq, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? "chipsharp_isr_irq" + Invariant(number)
            : throw new ChipSharpException($"Target '{target.Name}': 'interrupts.{name}.irq' is \"{irq}\"; it is a number.");
    }

    private static int Number(TargetDescription target, string key, int least, int most)
    {
        var text = target.Setting(key) ?? throw new ChipSharpException($"Target '{target.Name}': '{key}' is missing, which " +
            "an ESP-IDF build's runtime needs (targets/chip/esp32s3.json's block has it).");
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= least && value <= most
            ? value
            : throw new ChipSharpException($"Target '{target.Name}': '{key}' is \"{text}\"; it is a number from {least} to {most}.");
    }

    private static ulong Bytes(TargetDescription target, string key)
    {
        var text = target.Setting(key) ?? throw new ChipSharpException($"Target '{target.Name}': '{key}' is missing, which " +
            "an ESP-IDF build's runtime needs (targets/chip/esp32s3.json's block has it).");
        var t = text.Trim();
        var multiplier = t.Length > 0 ? char.ToUpperInvariant(t[^1]) switch { 'K' => 1UL << 10, 'M' => 1UL << 20, _ => 1UL } : 1UL;
        var digits = multiplier == 1 ? t : t[..^1];
        return ulong.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0
            ? value * multiplier
            : throw new ChipSharpException($"Target '{target.Name}': '{key}' is \"{text}\"; it is a size, e.g. \"16K\".");
    }

    private static string Invariant(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Invariant(ulong value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>The lines of one of this runtime's sdkconfig files, without the empty ones.</summary>
    private static IReadOnlyList<string> Lines(string fileName) =>
        [.. EmbeddedText.Read(typeof(EspIdfXtensaRuntime), fileName).ReplaceLineEndings("\n").Split('\n')
            .Where(line => line.Trim().Length > 0)];

    /// <summary>One of this runtime's files by name, e.g. <see cref="GlueFileName"/>.</summary>
    public static GeneratedFile Source(string fileName) => new(fileName, EmbeddedText.Read(typeof(EspIdfXtensaRuntime), fileName));
}
