namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// What a target, or a constant the program gives, does not allow of Bluetooth LE (see <see cref="BleRules"/>), in C#
/// words: the heading says what is wrong and why, the hint what to do.
/// </summary>
internal sealed partial record Unsupported
{
    /// <summary>Where ChipSharp's Bluetooth LE runs, and what docs/hardware/ble.md says is coming.</summary>
    private const string BlePlan = "ChipSharp's Bluetooth LE runs on the PC, a stand-in with a scripted phone (-t host), " +
        "and on the nRF52840 SuperMini through Nordic's SoftDevice S140 in its flash (-t nrf52840-supermini); the ESP32 " +
        "family through ESP-IDF comes next (docs/hardware/ble.md).";

    /// <summary>
    /// A call of ChipSharp.Hardware.Ble or BleSerial (<paramref name="type"/>, its full name) on a target with no
    /// Bluetooth radio: "the target 'uno' has no Bluetooth radio".
    /// </summary>
    public static Unsupported NoBle(string type, string target) => Rule(
        $"{type} needs Bluetooth LE, and the target '{target}' has no Bluetooth radio",
        BlePlan);

    /// <summary>
    /// A call of ChipSharp.Hardware.Ble or BleSerial in a build for the interpreter (<c>host-vm</c>, or
    /// <c>--engine interpreter</c>), which keeps the hardware functions it had: Bluetooth LE is the native code's only.
    /// </summary>
    public static Unsupported BleInterpreted(string type, string target) => Rule(
        $"{type} is the native code's only, and this build of the target '{target}' is for the interpreter",
        "Build the program to native code (--engine native): the interpreter keeps the hardware functions it had, and " +
        "Bluetooth LE came after them.");

    /// <summary>
    /// A call of ChipSharp.Hardware.Ble or BleSerial on a target whose radio ChipSharp does not drive yet (the target
    /// file's <c>"ble": { "radio": ... }</c>, with <c>"ble": false</c> among its capabilities): the nRF52840's, the
    /// ESP32s', the Pico W's.
    /// </summary>
    public static Unsupported BleRadioNotSupported(string type, string target, string radio) => Rule(
        $"{type} needs Bluetooth LE, and the target '{target}' has a radio ({radio}), but ChipSharp does not drive it yet",
        BlePlan);

    /// <summary>
    /// A member of Ble or BleSerial on a target whose radio ChipSharp drives as a beacon only (its file's
    /// <c>"ble.roles"</c> <c>["beacon"]</c>: Ble.Advertise and Ble.Stop). One line for all the others, of both classes.
    /// The nRF52840 SuperMini runs the peripheral too (<see cref="BleSerialNotYet"/>).
    /// </summary>
    public static Unsupported BleBeaconsSoFar(string target) => Rule(
        $"ChipSharp runs Bluetooth LE beacons on the target '{target}' so far (Ble.Advertise and Ble.Stop), not yet a " +
        "peripheral (Ble.Characteristic, Start, Write, Read, IsConnected and IsSubscribed) or BleSerial",
        "The nRF52840's peripheral comes in the next step, then BleSerial (docs/hardware/ble.md); meanwhile a beacon's " +
        "Ble.Advertise(name, manufacturerData) carries a few bytes to every phone in reach.");

    /// <summary>
    /// A member of BleSerial on a target whose radio ChipSharp drives as a beacon and a GATT peripheral (its file's
    /// <c>"ble.roles"</c> <c>["beacon", "peripheral"]</c>: every member of Ble), not yet as the Nordic UART Service: the
    /// nRF52840 SuperMini since Bluetooth LE step 4. One line for all of them.
    /// </summary>
    public static Unsupported BleSerialNotYet(string target) => Rule(
        $"ChipSharp runs Bluetooth LE beacons and the GATT peripheral on the target '{target}' so far (every member of " +
        "Ble), not yet BleSerial",
        "BleSerial, the Nordic UART Service, comes in a later step (docs/hardware/ble.md); meanwhile a characteristic of " +
        "your own with BleAccess.Write | BleAccess.Notify carries bytes both ways, up to 20 at a time (Ble.Read and " +
        "Ble.Write).");

    /// <summary>What the lines of a target without the SoftDevice ChipSharp's port needs end with.</summary>
    private static string SoftDeviceHint(string needed) =>
        $"ChipSharp drives the nRF52840's radio through {needed}, which Adafruit's UF2 bootloader keeps at 0x1000-0x26000 " +
        "on the nRF52840 SuperMini (-t nrf52840-supermini), below the program at 0x26000. A board's file says which " +
        $"SoftDevice it has, \"ble\": {{ \"softDevice\": \"{needed}\" }}, as its bootloader's INFO_UF2.TXT does " +
        $"(\"SoftDevice: {needed}\"; docs/hardware/ble.md).";

    /// <summary>
    /// A call of ChipSharp.Hardware.Ble or BleSerial (<paramref name="type"/>) on a target whose file names no SoftDevice
    /// (<paramref name="present"/> null: a bare nRF52840 written through SWD, a board whose SoftDevice a chip erase
    /// removed), or another one than the port's <paramref name="needed"/> (S140 7.3.0, which ends at 0x27000).
    /// </summary>
    public static Unsupported BleWithoutSoftDevice(string type, string target, string needed, string? present) => Rule(
        $"{type} needs Nordic's SoftDevice {needed} in the nRF52840's flash, and the target '{target}' " +
        (present is null ? "does not have one" : $"has {present}"),
        SoftDeviceHint(needed));

    /// <summary>
    /// A call of ChipSharp.Hardware.Ble or BleSerial on a board whose console is the chip's USB port: its POWER interrupt
    /// (IRQ 0) is the SoftDevice's, and the USB console beside it comes in a later step; <paramref name="uartBoard"/> is
    /// the same board with its console on UARTE0.
    /// </summary>
    public static Unsupported BleBesideUsbConsole(string type, string target, string uartBoard) => Rule(
        $"{type} needs Bluetooth LE, and the target '{target}' has its console on the chip's USB port, which ChipSharp " +
        "does not run beside the SoftDevice yet",
        $"Build for -t {uartBoard}, the same board with its console on UARTE0 (P0.06 TX, P0.08 RX, through a USB-UART " +
        "adapter), where Bluetooth LE runs; the USB console beside the SoftDevice comes in a later step " +
        "(docs/hardware/ble.md).");

    /// <summary>
    /// Storage.Write, Storage.Erase or Adc.Temperature in a program that uses Bluetooth LE on the nRF52840: the SoftDevice
    /// keeps the NVMC and TEMP for itself (S140 SoftDevice Specification, "Hardware peripherals": restricted, through its
    /// sd_flash_write, sd_flash_page_erase and sd_temp_get alone).
    /// </summary>
    public static Unsupported SoftDeviceKeepsFlashAndTemperature(string target) => Rule(
        "the SoftDevice keeps the nRF52840's flash controller (NVMC) and temperature sensor (TEMP) for itself in a program " +
        "that uses Bluetooth LE, so Storage.Write, Storage.Erase and Adc.Temperature cannot use them on the target " +
        $"'{target}'",
        "Through the SoftDevice's own calls they come in a later step (docs/hardware/ble.md); Storage.Read and the analog " +
        "inputs (Adc.Read, Adc.Volts) work beside Ble, and a program without Ble has all of them.");

    /// <summary>A constant UUID of Ble.Characteristic in neither of its forms.</summary>
    public static Unsupported BadBleUuid(string text) => Rule(
        $"\"{text}\" is not a Bluetooth LE UUID",
        "Write a UUID as 4 hex digits for one the Bluetooth SIG assigns (\"180F\", the Battery Service), or as 32 in " +
        "the form 8-4-4-4-12 for your own (\"6E400001-B5A3-F393-E0A9-E50E24DCCA9E\"; a new one from Guid.NewGuid() or " +
        "uuidgen).");

    /// <summary>A constant name of Ble.Advertise, Ble.Start or BleSerial.Open with no bytes, or more than an advertisement holds.</summary>
    public static Unsupported BadBleName(string name, int bytes) => Rule(
        bytes == 0
            ? "a Bluetooth LE name cannot be empty"
            : $"the Bluetooth LE name \"{name}\" has {bytes} bytes of UTF-8, and an advertisement has room for 26",
        "A name has 1 to 26 bytes of UTF-8: an advertisement holds 31, less 3 for its flags and 2 for the name's own " +
        "header. A phone shows it in its scan; keep it short.");

    /// <summary>A constant maxLength of Ble.Characteristic outside 1 to 20.</summary>
    public static Unsupported BadBleMaxLength(int maxLength) => Rule(
        $"a characteristic's maxLength is 1 to 20 bytes, not {maxLength}",
        "A value goes in one packet of the default MTU, 23 bytes, less the 3 of its header (a larger MTU comes later): " +
        "split a longer value over several characteristics, or send it as bytes through BleSerial.");

    /// <summary>A call of a member of Ble or BleSerial that waits for the radio's stack, in what an interrupt handler runs.</summary>
    public static readonly Unsupported BleInHandler = Rule(
        "an interrupt handler cannot wait for the Bluetooth LE radio (Ble.Advertise, Ble.Start, Ble.Stop, Ble.Write, " +
        "BleSerial.Open, BleSerial.Write, BleSerial.WriteByte, BleSerial.Flush)",
        "They wait for the radio's stack, which cannot answer while a handler runs: set a static volatile field in the " +
        "handler and call them in Main. Ble.Read, IsConnected and IsSubscribed, and BleSerial's Read, ReadByte, " +
        "Available and Connected do not wait, and a handler may call them.");
}
