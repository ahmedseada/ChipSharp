using System.Globalization;
using System.Text.Json.Nodes;
using ChipSharp.Ir;

namespace ChipSharp.Abstractions;

/// <summary>
/// A part of ESP-IDF a program can reach, which makes its build an ESP-IDF app (<see cref="EspIdfBuild"/>): Wi-Fi
/// (<see cref="EspIdfBuild.Wifi"/>, wave 1), Bluetooth LE (<see cref="EspIdfBuild.Ble"/>, Bluetooth LE step 7: the BLE
/// study, 2026-12-20, section 3.1: "uses Wifi or Ble", its components and sdkconfig lines "without reshaping the
/// generator"), the network's sockets (<see cref="EspIdfBuild.Net"/>), the Wi-Fi access point
/// (<see cref="EspIdfBuild.AccessPoint"/>), ESP-NOW (<see cref="EspIdfBuild.EspNow"/>), Thread
/// (<see cref="EspIdfBuild.Thread"/>) and Zigbee (<see cref="EspIdfBuild.Zigbee"/>).
/// </summary>
/// <param name="Name">The feature's name in a target's <c>"espIdf.features"</c> and in messages: "wifi".</param>
/// <param name="FunctionPrefix">
/// What the TIR names of its runtime functions start with: "ChipSharp.Runtime.Wifi" (ChipSharp.Library's
/// ChipRuntime.WifiConnect is the TIR external ChipSharp.Runtime.WifiConnect: <see cref="HardwareFunction.ExternalName"/>).
/// </param>
/// <param name="HardwareClass">The C# class whose calls <c>chipsharp check</c> looks for: "ChipSharp.Hardware.Wifi".</param>
/// <param name="Components">
/// The ESP-IDF components it needs, the generated component's REQUIRES (the prototype's
/// components/chipsharp/CMakeLists.txt: esp_wifi, esp_netif, esp_event, nvs_flash).
/// </param>
public sealed record EspIdfFeature(string Name, string FunctionPrefix, string HardwareClass, IReadOnlyList<string> Components)
{
    /// <summary>
    /// The other C# classes whose calls reach the feature, besides <see cref="HardwareClass"/>: Bluetooth LE's
    /// "ChipSharp.Hardware.BleSerial" (its runtime functions start with the same <see cref="FunctionPrefix"/>); none for Wi-Fi.
    /// </summary>
    public IReadOnlyList<string> OtherClasses { get; init; } = [];

    /// <summary>Every C# class whose calls reach the feature: <see cref="HardwareClass"/>, then <see cref="OtherClasses"/>.</summary>
    public IReadOnlyList<string> HardwareClasses => [HardwareClass, .. OtherClasses];

    /// <summary>
    /// The capability the block's <c>"capabilities"</c> turn on for the feature, the guard of its functions in
    /// <see cref="HardwareContract"/>: <see cref="Name"/>, unless it says another ("wifiAccessPoint" of "accessPoint").
    /// </summary>
    public string Capability { get; init; } = Name;

    /// <summary>
    /// True for a feature that runs the Wi-Fi radio: Wifi, WifiAccessPoint and EspNow, whose programs then cannot read
    /// ADC2 and share the radio with Bluetooth LE. Not Net: it uses the network one of them made.
    /// </summary>
    public bool UsesWifiRadio { get; init; }
}

/// <summary>
/// The Ethernet port of an ESP32 board (<see cref="EspIdfBuild.EthernetOf"/>, the board file's <c>"espIdf.ethernet"</c>):
/// its PHY chip's name and MDIO address, the management pins, the RMII clock's direction and pin, and the pin the PHY
/// or its oscillator wants low then high (-1 for none), with how long (0 for ESP-IDF's generic defaults).
/// </summary>
public sealed record EspIdfEthernet(string Phy, int PhyAddress, int Mdc, int Mdio, bool ClockOut, int ClockPin,
    int ResetPin, int ResetLowMilliseconds, int AfterResetMilliseconds)
{
    /// <summary>
    /// Every pin the port takes: the EMAC's data lines (<see cref="EspIdfBuild.RmiiDataPins"/>), MDC, MDIO, the clock's,
    /// and the reset or enable pin when there is one.
    /// </summary>
    public IReadOnlyList<int> Pins =>
        [.. EspIdfBuild.RmiiDataPins, Mdc, Mdio, ClockPin, .. ResetPin >= 0 ? new[] { ResetPin } : []];
}

/// <summary>
/// Which programs are built as ESP-IDF apps: those that reach an <see cref="EspIdfFeature"/> (call Wifi; since Bluetooth LE
/// step 7 Ble or BleSerial too), on a target whose file has an <c>"espIdf"</c> block (the ESP32-S3's in wave 1, the
/// ESP32's since wave 2). The owner's decision of 2026-11-29 (the Wi-Fi study's note at its top): no board of its own;
/// <c>chipsharp build -t esp32s3-devkitc</c> builds on ESP-IDF when the program uses Wifi (or Ble), and the freestanding
/// build otherwise. Every other program is built exactly as before: the build switches after
/// the program is translated (src/ChipSharp.Build/ChipSharpBuilder.cs), and only for such a program.
/// <para>
/// The chip's block (targets/chip/esp32s3.json) says what the switch makes of the target (<see cref="On"/>): the runtime
/// (an <see cref="IEspIdfRuntime"/>), the CPU's clock under ESP-IDF, the capabilities such a build has, the heap, ESP-IDF's
/// target name and version, the flash offsets of its three files, the network (<see cref="Networks"/>):
/// <code>
/// "espIdf": { "target": "esp32s3", "version": "6.1.1", "runtime": "espidf-xtensa", "clockHz": 160000000,
///             "heap": "64K", "network": "wifi", "capabilities": { "wifi": true, "uart": 0, ... }, ... }
/// </code>
/// </para>
/// The parts: the toolchain <see cref="Toolchain"/> (src/ChipSharp.Toolchain.EspIdf: the program and the runtime's
/// portable files compiled by esp-clang, an ESP-IDF project generated around them, ESP-IDF's build), the image
/// <see cref="Image"/> (the app, the bootloader, the partition table), the runtime the block names (src/ChipSharp.Runtime.EspIdf:
/// the glue ESP-IDF's GCC builds, <see cref="IEspIdfRuntime.Glue"/>). The glue defines <see cref="GlueSymbols"/>, which
/// the generated project's <see cref="GlueHeaderFileName"/> declares.
/// </summary>
public static class EspIdfBuild
{
    /// <summary>The name of the toolchain that builds an ESP-IDF app (its <see cref="INamedComponent.Name"/>).</summary>
    public const string Toolchain = "esp-idf";

    /// <summary>The name of the image format of an ESP-IDF app: the app, the bootloader and the partition table.</summary>
    public const string Image = "esp-idf";

    /// <summary>
    /// Defined (<c>-D</c>) on every esp-clang compile of an ESP-IDF build, so that the runtime's portable files can tell
    /// (src/ChipSharp.Runtime.Shared/chipsharp_catch.c's critical section around WINDOWSTART: the handoff of 2026-12-20, section 1).
    /// </summary>
    public const string Define = "CHIPSHARP_ESP_IDF";

    /// <summary>The key of the chip file's block (<c>"espIdf"</c>).</summary>
    public const string Key = "espIdf";

    /// <summary>
    /// The header the generated project's component has in its include folder, which declares <see cref="GlueSymbols"/>
    /// and <see cref="StartTaskSymbol"/>: the glue's C includes it, so ESP-IDF's GCC checks each definition against it.
    /// </summary>
    public const string GlueHeaderFileName = "chipsharp_espidf.h";

    /// <summary>The glue's function the generated main.c's <c>app_main</c> calls: it starts the program's task and returns.</summary>
    public const string StartTaskSymbol = "chipsharp_start_task";

    /// <summary>
    /// Wi-Fi: ChipSharp.Hardware.Wifi (the hardware contract's "Wi-Fi" section), through ESP-IDF's station
    /// (esp_wifi, esp_netif with lwIP's DHCP, the default event loop, nvs_flash for the PHY's calibration data: the
    /// prototype's chipsharp_idf_wifi.c and its components/chipsharp/CMakeLists.txt).
    /// </summary>
    public static EspIdfFeature Wifi { get; } = new("wifi", "ChipSharp.Runtime.Wifi", "ChipSharp.Hardware.Wifi",
        ["esp_wifi", "esp_netif", "esp_event", "nvs_flash"]) { UsesWifiRadio = true };

    /// <summary>
    /// Bluetooth LE: ChipSharp.Hardware.Ble and BleSerial (the hardware contract's "Bluetooth LE" and "Bluetooth LE serial"
    /// sections), through ESP-IDF's NimBLE host (Bluetooth LE step 7): the bt component (the controller and NimBLE: ESP-IDF
    /// v6.1.1's components/bt/CMakeLists.txt) and nvs_flash, which the start initializes for the PHY's calibration data,
    /// as ESP-IDF's examples/bluetooth/nimble/bleprph/main/main.c does. Only on a target whose block says what its build
    /// drives (<c>"espIdf.ble"</c>: its roles, <see cref="BleRoles"/>); the copy for such a program has the capability "ble"
    /// (<see cref="On"/>).
    /// </summary>
    public static EspIdfFeature Ble { get; } = new("ble", "ChipSharp.Runtime.Ble", "ChipSharp.Hardware.Ble", ["bt", "nvs_flash"])
    {
        OtherClasses = ["ChipSharp.Hardware.BleSerial"],
    };

    /// <summary>
    /// The network's sockets: ChipSharp.Hardware.Net (the hardware contract's "Networking" section), through ESP-IDF's
    /// lwIP (src/ChipSharp.Runtime.Shared/chipsharp_net.c over src/ChipSharp.Runtime.EspIdf/espidf_net.c). A program that
    /// uses it has the Wi-Fi glue too, which starts the network (the networking handoff of 2026-12-22, section 4.2): Wifi's
    /// components, and lwip, whose lwip/sockets.h and lwip/dns.h the port includes (esp_netif requires it privately only:
    /// ESP-IDF v6.1.1's components/esp_netif/CMakeLists.txt line 42).
    /// </summary>
    public static EspIdfFeature Net { get; } = new("net", "ChipSharp.Runtime.Net", "ChipSharp.Hardware.Net",
        ["esp_wifi", "esp_netif", "esp_event", "nvs_flash", "lwip"]);

    /// <summary>
    /// The radio as a Wi-Fi access point: ChipSharp.Hardware.WifiAccessPoint (the hardware contract's "Wi-Fi access point"
    /// section), through ESP-IDF's SoftAP and its DHCP server (src/ChipSharp.Runtime.EspIdf/espidf_access_point.c), over
    /// the radio espidf_radio.c shares with the station and ESP-NOW: Wifi's components. Its functions are named
    /// AccessPoint..., not Wifi..., so that a program that uses Wifi alone does not reach it (the networking handoff of
    /// 2026-12-22, section 0, decision 10).
    /// </summary>
    public static EspIdfFeature AccessPoint { get; } = new("accessPoint", "ChipSharp.Runtime.AccessPoint",
        "ChipSharp.Hardware.WifiAccessPoint", ["esp_wifi", "esp_netif", "esp_event", "nvs_flash"])
    {
        Capability = "wifiAccessPoint",
        UsesWifiRadio = true,
    };

    /// <summary>
    /// ESP-NOW: ChipSharp.Hardware.EspNow (the hardware contract's "ESP-NOW" section), through ESP-IDF's (esp_wifi's
    /// esp_now.h: src/ChipSharp.Runtime.EspIdf/espidf_espnow.c), over the same shared radio: Wifi's components.
    /// </summary>
    public static EspIdfFeature EspNow { get; } = new("espnow", "ChipSharp.Runtime.EspNow", "ChipSharp.Hardware.EspNow",
        ["esp_wifi", "esp_netif", "esp_event", "nvs_flash"])
    {
        Capability = "espNow",
        UsesWifiRadio = true,
    };

    /// <summary>
    /// The board's own Ethernet port: ChipSharp.Hardware.Ethernet (the hardware contract's "Ethernet" section), through
    /// ESP-IDF's esp_eth (native Ethernet A): the ESP32's EMAC and the board's RMII PHY, driven by ESP-IDF's generic IEEE
    /// 802.3 PHY driver (esp_eth_phy_generic.c: the standard registers alone, which the LAN8720A has), on the board's pins
    /// (<see cref="EthernetOf"/>); on a test board of the network "openeth", QEMU's OpenCores MAC instead
    /// (src/ChipSharp.Runtime.EspIdf/espidf_ethernet.c). esp_netif with lwIP's DHCP client and the default event loop, as
    /// the Wi-Fi glue's openeth network has (ESP-IDF v6.1.1's examples/ethernet/basic). Only on a board whose block names
    /// its port (<c>"espIdf.ethernet"</c>); the copy for such a program has the capability "ethernet" (<see cref="On"/>).
    /// Last in <see cref="Features"/>, so that every program without it is built as before.
    /// </summary>
    public static EspIdfFeature Ethernet { get; } = new("ethernet", "ChipSharp.Runtime.Ethernet", "ChipSharp.Hardware.Ethernet",
        ["esp_eth", "esp_netif", "esp_event", "lwip"]);

    /// <summary>
    /// Thread: ChipSharp.Hardware.ThreadNetwork (the hardware contract's "Thread" section), through ESP-IDF's OpenThread on
    /// the chip's IEEE 802.15.4 radio (src/ChipSharp.Runtime.EspIdf/espidf_thread.c, which includes each of these components'
    /// headers: ESP-IDF v6.1.1's components/openthread, vfs for esp_vfs_eventfd.h, esp_coex for the radio shared with Wi-Fi).
    /// How much of OpenThread a program gets is <see cref="EspIdfThread"/>'s.
    /// </summary>
    public static EspIdfFeature Thread { get; } = new("thread", "ChipSharp.Runtime.Thread", "ChipSharp.Hardware.ThreadNetwork",
        ["openthread", "ieee802154", "esp_event", "nvs_flash", "vfs", "esp_coex"]);

    /// <summary>
    /// The component of Espressif's Zigbee stack in the generated project (its name in Espressif's component registry, and its
    /// id in setup/tools.json): not part of ESP-IDF, so the build writes the component that links it
    /// (src/ChipSharp.Toolchain.EspIdf/EspIdfProject.cs).
    /// </summary>
    public const string ZigbeeComponent = "esp-zigbee-lib";

    /// <summary>
    /// Zigbee: ChipSharp.Hardware.Zigbee (the hardware contract's "Zigbee" section), through Espressif's Zigbee stack
    /// (<see cref="ZigbeeComponent"/>) on the chip's IEEE 802.15.4 radio (src/ChipSharp.Runtime.EspIdf/espidf_zigbee.c, which
    /// includes each of these components' headers). Which of the stack's two sizes a program gets is
    /// <see cref="EspIdfZigbee"/>'s. Not in one program with <see cref="Thread"/>: both stacks want the radio's driver for
    /// themselves (chipsharp check refuses it: src/ChipSharp.Frontend/Analysis/ZigbeeRules.cs).
    /// </summary>
    public static EspIdfFeature Zigbee { get; } = new("zigbee", "ChipSharp.Runtime.Zigbee", "ChipSharp.Hardware.Zigbee",
        [ZigbeeComponent, "nvs_flash", "vfs", "esp_coex"]);

    /// <summary>
    /// Every feature, in the order the build lists them: <see cref="Wifi"/>, then <see cref="Ble"/>, <see cref="Net"/>,
    /// <see cref="AccessPoint"/>, <see cref="EspNow"/>, <see cref="Thread"/>, <see cref="Zigbee"/> and
    /// <see cref="Ethernet"/>.
    /// </summary>
    public static IReadOnlyList<EspIdfFeature> Features { get; } = [Wifi, Ble, Net, AccessPoint, EspNow, Thread, Zigbee,
        Ethernet];

    /// <summary>
    /// The pins the ESP32's EMAC takes for its RMII data lines, whichever the board: TX_EN 21, TXD0 19, TXD1 22, CRS_DV 27,
    /// RXD0 25, RXD1 26, its IO MUX functions alone (ESP-IDF v6.1.1's components/esp_hal_emac/esp32/emac_periph.c,
    /// emac_rmii_mii_iomux_*; ESP32 TRM, IO_MUX Pad List). The board's MDC, MDIO, clock and reset pins come on top
    /// (<see cref="EspIdfEthernet.Pins"/>).
    /// </summary>
    public static IReadOnlyList<int> RmiiDataPins { get; } = [19, 21, 22, 25, 26, 27];

    /// <summary>
    /// The networks a build's Wi-Fi glue can run on (<c>"espIdf.network"</c>; the generated component defines
    /// CHIPSHARP_NET_&lt;network&gt; as 1, as the prototype's CMakeLists.txt does): "wifi" (the chip's radio, a user's only
    /// one), "openeth" (QEMU's OpenCores Ethernet MAC, <c>-nic user,model=open_eth</c>: the IP and DHCP half without a
    /// board, a test board's), "none" (no network: Connect is false).
    /// </summary>
    public static IReadOnlyList<string> Networks { get; } = ["wifi", "openeth", "none"];

    /// <summary>
    /// The symbols the program's objects (esp-clang's: the program and the runtime's portable files) need from the
    /// ESP-IDF glue, which the freestanding runtime gave: the Wi-Fi study's nine (section 7) and, since try/catch,
    /// <c>chipsharp_spill_registers</c> (the handoff of 2026-12-20, section 1: the undefined symbols of a probe program's
    /// objects compiled by main 9288525). Each, where it is called from:
    /// <list type="bullet">
    /// <item><c>__chipsharp_stack_limit</c>: an address, the lowest the stack pointer may reach; every function that can
    /// recurse compares it (ChipSharp.Backend.Llvm's LlvmStackChecks.LimitSymbol).</item>
    /// <item><c>chipsharp_stack_overflow</c>: what such a function calls below the limit (LlvmStackChecks.OverflowSymbol).</item>
    /// <item><c>chipsharp_console_write</c>: Console.Write's bytes (chipsharp_console.c).</item>
    /// <item><c>chipsharp_failure_write</c>, <c>chipsharp_halt_failure</c>: a failure's message and the stop after it
    /// (espressif_failures.c).</item>
    /// <item><c>chipsharp_heap_memory</c>, <c>chipsharp_heap_check_thread</c>, <c>chipsharp_scan_stack</c>: the heap's
    /// memory, the check that only the program's task uses it, the stack scan (chipsharp_heap.c's lines 215-217).</item>
    /// <item><c>ChipSharp_Runtime_StackOverflow</c>: the stack overflow's message (defined by espressif_failures.c itself,
    /// called by the glue's <c>chipsharp_stack_overflow</c>).</item>
    /// <item><c>chipsharp_spill_registers</c>: the register windows onto the stack before a try block's state is kept
    /// (chipsharp_catch.c's call4; a program that catches exceptions only).</item>
    /// </list>
    /// </summary>
    public static IReadOnlyList<string> GlueSymbols { get; } =
    [
        "__chipsharp_stack_limit", "chipsharp_stack_overflow", "chipsharp_console_write", "chipsharp_failure_write",
        "chipsharp_halt_failure", "chipsharp_heap_memory", "chipsharp_heap_check_thread", "chipsharp_scan_stack",
        "ChipSharp_Runtime_StackOverflow", "chipsharp_spill_registers",
    ];

    /// <summary>The features whose runtime functions <paramref name="module"/> calls, in <see cref="Features"/>' order.</summary>
    public static IReadOnlyList<EspIdfFeature> UsedBy(TirModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return
        [
            .. Features.Where(feature => module.Functions.Any(function => function.Kind == TirFunctionKind.External
                && function.Name.StartsWith(feature.FunctionPrefix, StringComparison.Ordinal))),
        ];
    }

    /// <summary>True when <paramref name="target"/> can build an ESP-IDF app: its file has an <c>"espIdf"</c> block.</summary>
    public static bool Available(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Settings[Key] is JsonObject;
    }

    /// <summary>True when <paramref name="target"/> is an ESP-IDF build's (<see cref="On"/>): its toolchain is <see cref="Toolchain"/>.</summary>
    public static bool IsOn(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return string.Equals(target.Toolchain, Toolchain, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The features an ESP-IDF build's target (<see cref="On"/>) was made for; none for any other target.</summary>
    public static IReadOnlyList<EspIdfFeature> FeaturesOf(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.Settings[Key]?["features"] is not JsonArray names)
        {
            return [];
        }

        var named = names.Select(name => name is JsonValue value && value.TryGetValue(out string? text) ? text : null).ToList();
        return [.. Features.Where(feature => named.Contains(feature.Name, StringComparer.OrdinalIgnoreCase))];
    }

    /// <summary>
    /// The roles of Bluetooth LE that <paramref name="target"/>'s ESP-IDF build drives (<c>"espIdf.ble.roles"</c>, the
    /// names <see cref="SoftDeviceBuild.RoleMembers"/> has: "beacon", "peripheral", "serial"); none when its block names
    /// none (the build has no Bluetooth LE: a program that uses Ble is refused as before).
    /// </summary>
    /// <exception cref="ChipSharpException">They are not a list of those roles.</exception>
    public static IReadOnlyList<string> BleRoles(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.Settings[Key]?[Ble.Name] is not JsonObject ble || ble["roles"] is null)
        {
            return [];
        }

        if (ble["roles"] is not JsonArray roles || roles.Any(role => role is not JsonValue value
                || !value.TryGetValue(out string? name) || !SoftDeviceBuild.RoleMembers.ContainsKey(name)))
        {
            throw new ChipSharpException($"Target '{target.Name}': '{Key}.{Ble.Name}.roles' must list what the ESP-IDF " +
                $"build drives on the radio, of {string.Join(", ", SoftDeviceBuild.RoleMembers.Keys.Select(role => $"\"{role}\""))}.");
        }

        return [.. roles.Select(role => role!.GetValue<string>())];
    }

    /// <summary>
    /// The Ethernet port of <paramref name="target"/>'s board (<c>"espIdf.ethernet"</c>: native Ethernet A), what its
    /// ESP-IDF build drives; null when its block names none (a program that uses Ethernet is refused there):
    /// <code>
    /// "ethernet": { "phy": "LAN8720A", "phyAddress": 1, "mdc": 23, "mdio": 18,
    ///               "clock": { "mode": "in", "pin": 0 }, "enable": 16 }
    /// "ethernet": { "phy": "LAN8720A", "phyAddress": 0, "mdc": 23, "mdio": 18,
    ///               "clock": { "mode": "out", "pin": 17 }, "reset": { "pin": 12, "lowMs": 300, "afterMs": 50 } }
    /// </code>
    /// The PHY chip's name (for messages and docs; ESP-IDF's generic driver runs any IEEE 802.3 PHY), its MDIO address
    /// (0 to 31), the management pins, the 50 MHz RMII clock: into GPIO 0 from the board's oscillator ("in"), or out of
    /// the ESP32 on GPIO 0, 16 or 17 ("out": esp_eth_mac_esp.h's EMAC_CLK_EXT_IN and EMAC_CLK_OUT, emac_periph.c's
    /// emac_rmii_iomux_clki and _clko), and at most one of "enable" (a pin the board's oscillator or PHY wants high, which
    /// ESP-IDF's driver takes as the PHY's reset pin: low 10 ms, then high and 500 ms, its generic defaults) and "reset"
    /// (the PHY's reset pin, with how long it is held low and waited after, from the board's manual).
    /// </summary>
    /// <exception cref="ChipSharpException">The block's "ethernet" is not of that shape.</exception>
    public static EspIdfEthernet? EthernetOf(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.Settings[Key]?[Ethernet.Name] is not { } node)
        {
            return null;
        }

        string Where(string key) => $"Target '{target.Name}': '{Key}.{Ethernet.Name}{(key.Length > 0 ? "." + key : "")}'";
        int Number(JsonNode? parent, string key, string path, int lowest, int highest) =>
            parent?[key] is JsonValue value && value.TryGetValue(out int number) && number >= lowest && number <= highest
                ? number
                : throw new ChipSharpException($"{Where(path)} must be a whole number from {lowest} to {highest}.");

        if (node is not JsonObject ethernet || ethernet["phy"] is not JsonValue phyValue
            || !phyValue.TryGetValue(out string? phy) || phy.Length == 0)
        {
            throw new ChipSharpException($"{Where("")} must name the board's PHY chip (\"phy\") and its pins.");
        }

        // the management pins drive (MDC) or both (MDIO): GPIO 0-33, the ESP32's pins that can drive (34-39 are inputs)
        var address = Number(ethernet, "phyAddress", "phyAddress", 0, 31);
        var mdc = Number(ethernet, "mdc", "mdc", 0, 33);
        var mdio = Number(ethernet, "mdio", "mdio", 0, 33);
        var clock = ethernet["clock"] as JsonObject;
        var mode = clock?["mode"] is JsonValue modeValue && modeValue.TryGetValue(out string? text) ? text : null;
        var clockPin = Number(clock, "pin", "clock.pin", 0, 33);
        var clockOut = mode switch
        {
            "in" when clockPin == 0 => false,
            "out" when clockPin is 0 or 16 or 17 => true,
            _ => throw new ChipSharpException($"{Where("clock")} must be {{ \"mode\": \"in\", \"pin\": 0 }} (the " +
                "board's oscillator into GPIO 0) or { \"mode\": \"out\", \"pin\": 0, 16 or 17 } (the ESP32's clock out)."),
        };

        if (ethernet["enable"] is not null && ethernet["reset"] is not null)
        {
            throw new ChipSharpException($"{Where("")} has an \"enable\" pin or a \"reset\" pin, not both.");
        }

        var (resetPin, lowMs, afterMs) = ethernet["enable"] is not null
            ? (Number(ethernet, "enable", "enable", 0, 33), 0, 0)
            : ethernet["reset"] is JsonObject reset
                ? (Number(reset, "pin", "reset.pin", 0, 33), Number(reset, "lowMs", "reset.lowMs", 1, 1000),
                    Number(reset, "afterMs", "reset.afterMs", 0, 1000))
                : ethernet["reset"] is null
                    ? (-1, 0, 0)
                    : throw new ChipSharpException($"{Where("reset")} must be {{ \"pin\": ..., \"lowMs\": ..., \"afterMs\": ... }}.");
        var result = new EspIdfEthernet(phy, address, mdc, mdio, clockOut, clockPin, resetPin, lowMs, afterMs);
        var pins = result.Pins;
        if (pins.Distinct().Count() != pins.Count)
        {
            throw new ChipSharpException($"{Where("")} gives one pin two jobs: the EMAC takes GPIO " +
                $"{string.Join(", ", RmiiDataPins)} for its data lines, and MDC, MDIO, the clock and the enable or reset pin " +
                "are one pin each.");
        }

        return result;
    }

    /// <summary>The network of <paramref name="target"/>'s ESP-IDF build (<c>"espIdf.network"</c>): "wifi" unless it says another.</summary>
    /// <exception cref="ChipSharpException">It names none of <see cref="Networks"/>.</exception>
    public static string Network(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return NetworkIn(target.Name, target.Settings[Key] as JsonObject);
    }

    private static string NetworkIn(string targetName, JsonObject? block)
    {
        var network = block?["network"] is JsonValue value ? value.ToString() : "wifi";
        return Networks.FirstOrDefault(name => string.Equals(name, network, StringComparison.OrdinalIgnoreCase))
            ?? throw new ChipSharpException($"Target '{targetName}': '{Key}.network' is \"{network}\"; it is one of " +
                $"{string.Join(", ", Networks)}.");
    }

    /// <summary>
    /// What <paramref name="target"/> is for a program that reaches <paramref name="features"/>: a copy built as an ESP-IDF
    /// app, from its <c>"espIdf"</c> block (as <see cref="CodeInFlashRuntime.On"/> makes its copy). Its toolchain
    /// <see cref="Toolchain"/>, its runtime the block's <c>"runtime"</c>, its image <see cref="Image"/>, its flasher the same
    /// (esptool writes the three files); its capabilities the target's with the block's <c>"capabilities"</c> laid over them
    /// (Wi-Fi on; what an ESP-IDF build has no runtime for yet off; then a feature the program does not reach off, and
/// Bluetooth LE on for a program that reaches it where the block names its roles, <see cref="BleRoles"/>), and a heap of the block's <c>"heap"</c> for a target
    /// with one (a program that makes no object stays without); its <c>"clockHz"</c> the block's (ESP-IDF runs the CPU on
    /// the PLL); its stack (<see cref="TargetDescription.StackSize"/>) the block's <c>"stack"</c>, its task's; no <c>"link.heap"</c> (the glue gives the heap one region of static memory: ESP-IDF owns the RAM and the
    /// PSRAM), but on a board whose block names a PSRAM (<c>"psram"</c>: Wi-Fi wave 2, piece E3) its first region alone, the
    /// PSRAM's window, where the glue's heap is then a block ESP-IDF gives; and no <c>"link.flash"</c> (ESP-IDF's app runs
    /// its code from the flash: a build that does not fit is no reason to build again); the features in <c>"espIdf.features"</c> (<see cref="FeaturesOf"/>). Its name stays, so
    /// the outputs stay in the board's folder. The target itself when it is so already.
    /// </summary>
    /// <exception cref="ChipSharpException">The target has no <c>"espIdf"</c> block, or the block lacks what the copy needs.</exception>
    public static TargetDescription On(TargetDescription target, IReadOnlyList<EspIdfFeature> features)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(features);
        if (IsOn(target))
        {
            return target;
        }

        if (target.Settings[Key] is not JsonObject)
        {
            throw new ChipSharpException($"Target '{target.Name}' cannot build an ESP-IDF app: it has no '{Key}' block.");
        }

        if (features.Count == 0)
        {
            throw new ArgumentException("An ESP-IDF build is for a program that reaches at least one feature.", nameof(features));
        }

        var settings = target.Settings.DeepClone().AsObject();
        var block = settings[Key]!.AsObject();
        string Text(string key) => block[key] is JsonValue value && value.TryGetValue(out string? text) && text.Length > 0
            ? text
            : throw new ChipSharpException($"Target '{target.Name}': '{Key}.{key}' is missing: {Needed(key)}.");

        var runtime = Text("runtime");
        settings["toolchain"] = Toolchain;
        settings["runtime"] = runtime;
        settings["image"] = Image;
        if (block["clockHz"] is JsonValue clock)
        {
            settings["clockHz"] = clock.DeepClone();
        }

        if (settings["link"] is JsonObject link)
        {
            // a board whose block names a PSRAM (Wi-Fi wave 2, piece E3: the S3 N16R8's, the ESP32-CAM's) keeps the first
            // region of its "link.heap", the PSRAM's window, alone: the heap is a block of the PSRAM there too (the runtime
            // takes it from ESP-IDF's heap), and not in the internal RAM, whose room the build's checks hold the heap to
            var psram = block["psram"] is null ? null : link["heap"] switch
            {
                JsonValue one => one.DeepClone(),
                JsonArray { Count: > 0 } list => list[0]?.DeepClone(),
                _ => null,
            };
            link.Remove("heap");
            link.Remove("flash");
            if (psram is not null)
            {
                link["heap"] = psram;
            }
        }

        if (settings["capabilities"] is not JsonObject capabilities)
        {
            capabilities = [];
            settings["capabilities"] = capabilities;
        }

        var values = new Dictionary<string, string>(target.Capabilities, StringComparer.OrdinalIgnoreCase);
        if (block["capabilities"] is JsonObject over)
        {
            foreach (var (name, value) in over)
            {
                if (value is not JsonValue single)
                {
                    throw new ChipSharpException($"Target '{target.Name}': '{Key}.capabilities.{name}' must be a single value.");
                }

                capabilities[name] = single.DeepClone();
                values[name] = single.ToString();
            }
        }

        // a feature the program does not reach is off in the copy (a program that uses Ble alone has no Wi-Fi), and Bluetooth
        // LE on for one that reaches it, where the block names what its build drives ("ble": Bluetooth LE step 7)
        foreach (var other in Features.Where(feature => !features.Contains(feature)
                     && values.TryGetValue(feature.Capability, out var on) && string.Equals(on, "true", StringComparison.OrdinalIgnoreCase)))
        {
            capabilities[other.Capability] = false;
            values[other.Capability] = "false";
        }

        if (features.Contains(Ble) && BleRoles(target).Count > 0)
        {
            capabilities[Ble.Capability] = true;
            values[Ble.Capability] = "true";
        }

        // the board's own Ethernet port for a program that reaches it, where the block names it (native Ethernet A); on a
        // test board of QEMU's OpenCores MAC, Wifi's network is that MAC too, which the two cannot share
        if (features.Contains(Ethernet) && EthernetOf(target) is not null)
        {
            if (features.Contains(Wifi) && string.Equals(NetworkIn(target.Name, block), "openeth", StringComparison.OrdinalIgnoreCase))
            {
                throw new ChipSharpException($"Target '{target.Name}': Wifi and Ethernet in one program cannot share QEMU's one " +
                    "OpenCores MAC (\"espIdf.network\": \"openeth\", a test board's): build such a program for the board itself.");
            }

            capabilities[Ethernet.Capability] = true;
            values[Ethernet.Capability] = "true";
        }

        ulong? heap = null;
        if (target.HasHeap)
        {
            // a program that uses Wi-Fi's radio and Bluetooth LE together has the block's "ble.heapWithWifi" where it gives one and
            // the heap is static DRAM (the ESP32's: its controller keeps 54.8 KB of the static DRAM, and 64 KB beside Wi-Fi's
            // and NimBLE's data overflowed dram0_0_seg by 8,040 bytes; a board whose heap is in its PSRAM, the ESP32-CAM's,
            // keeps its own), else the block's "heap" as every other program
            var (key, size) = features.Any(feature => feature.UsesWifiRadio) && features.Contains(Ble) && block["psram"] is null
                && block[Ble.Name]?["heapWithWifi"] is JsonValue withWifi && withWifi.TryGetValue(out string? smaller)
                && smaller.Length > 0
                    ? ($"{Ble.Name}.heapWithWifi", smaller)
                    : ("heap", Text("heap"));
            heap = Size(target, key, size);
            capabilities["heap"] = size;
            values["heap"] = size;
        }

        block["features"] = new JsonArray([.. features.Select(feature => (JsonNode)JsonValue.Create(feature.Name))]);
        NetworkIn(target.Name, block);
        return new TargetDescription
        {
            Name = target.Name,
            InheritanceChain = target.InheritanceChain,
            Backend = target.Backend,
            Toolchain = Toolchain,
            Runtime = runtime,
            Triple = target.Triple,
            Cpu = target.Cpu,
            PointerSize = target.PointerSize,
            Endian = target.Endian,
            Image = Image,
            Flasher = target.Flasher,
            Memory = target.Memory,
            Pins = target.Pins,
            Capabilities = values,
            HeapSize = heap,
            StackSize = target.Setting($"{Key}.stack") is { } stack ? Size(target, "stack", stack) : null,
            Settings = settings,
            MissingValues = target.MissingValues,
        };
    }

    /// <summary>What a value of the block is, for the message that says it is missing.</summary>
    private static string Needed(string key) => key switch
    {
        "runtime" => "the runtime an ESP-IDF build has, e.g. \"espidf-xtensa\"",
        "heap" => "the managed heap's size in an ESP-IDF build, e.g. \"64K\"",
        _ => "see src/ChipSharp.Abstractions/EspIdfBuild.cs",
    };

    /// <summary>"64K", "1M", "0x10000" or "65536" as bytes (K and M binary, as the target files write sizes).</summary>
    private static ulong Size(TargetDescription target, string key, string text)
    {
        var t = text.Trim();
        try
        {
            if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                return ulong.Parse(t.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            }

            var multiplier = char.ToUpperInvariant(t[^1]) switch { 'K' => 1UL << 10, 'M' => 1UL << 20, _ => 1UL };
            var digits = multiplier == 1 ? t : t[..^1];
            var size = checked(ulong.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture) * multiplier);
            return size > 0 ? size : throw new FormatException();
        }
        catch (Exception e) when (e is FormatException or OverflowException or IndexOutOfRangeException)
        {
            throw new ChipSharpException($"Target '{target.Name}': '{Key}.{key}' is \"{text}\"; it is a size, e.g. \"64K\".", e);
        }
    }
}

/// <summary>
/// The runtime of an ESP-IDF build (<see cref="EspIdfBuild"/>; the block's <c>"runtime"</c>): beside what every runtime
/// gives (<see cref="IArchRuntime.Startup"/>: the files esp-clang compiles with the program, the portable ones: strings,
/// the heap and its collector, the console's text, the failures' messages), the glue ESP-IDF's GCC builds in the
/// generated project's component, and the sdkconfig lines it needs. The toolchain <see cref="EspIdfBuild.Toolchain"/>
/// calls both.
/// </summary>
public interface IEspIdfRuntime : IArchRuntime
{
    /// <summary>
    /// The glue's files for <paramref name="target"/> (an <see cref="EspIdfBuild.On"/> copy) and the features the program
    /// reaches: C files (.c) the component builds, headers (.h) its include folder has. They define
    /// <see cref="EspIdfBuild.GlueSymbols"/>, <see cref="EspIdfBuild.StartTaskSymbol"/> and the features' functions of the
    /// hardware contract, and the rest of what <see cref="HardwareContract.For"/>(target) has.
    /// </summary>
    RuntimeSources Glue(TargetDescription target, IReadOnlyList<EspIdfFeature> features);

    /// <summary>
    /// The sdkconfig lines (<c>CONFIG_...=...</c>, and <c>#</c> comments) the glue needs for <paramref name="target"/> and
    /// <paramref name="features"/>, its network's among them (<see cref="EspIdfBuild.Network"/>): the generated
    /// sdkconfig.defaults has them after the toolchain's own.
    /// </summary>
    IReadOnlyList<string> Sdkconfig(TargetDescription target, IReadOnlyList<EspIdfFeature> features);

    /// <summary>
    /// The ESP-IDF components the glue needs for <paramref name="target"/> beside the features' own
    /// (<see cref="EspIdfFeature.Components"/>) and what every component requires (ESP-IDF's requires_common), e.g. the HAL
    /// components whose LL headers its peripherals' files include: the generated component's REQUIRES has them after the
    /// features'. Best the same for every program of a target (from the target, not from what the program calls), so that
    /// programs with and without a peripheral share one configured ESP-IDF build and a switch between them only links again.
    /// </summary>
    IReadOnlyList<string> Components(TargetDescription target, IReadOnlyList<EspIdfFeature> features);
}
