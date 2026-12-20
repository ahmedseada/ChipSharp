namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// What a target, or a constant the program gives, does not allow of Bluetooth LE (see <see cref="BleRules"/>), in C#
/// words: the heading says what is wrong and why, the hint what to do.
/// </summary>
internal sealed partial record Unsupported
{
    /// <summary>Where docs/hardware/ble.md says what is coming.</summary>
    private const string BlePlan = "ChipSharp's Bluetooth LE runs on the PC today, a stand-in with a scripted phone " +
        "(-t host); the nRF52840 through Nordic's SoftDevice S140 already on the SuperMini comes next, then the ESP32 " +
        "family through ESP-IDF (docs/hardware/ble.md).";

    /// <summary>
    /// A call of ChipSharp.Hardware.Ble or BleSerial (<paramref name="type"/>, its full name) on a target with no
    /// Bluetooth radio: "the target 'uno' has no Bluetooth radio".
    /// </summary>
    public static Unsupported NoBle(string type, string target) => Rule(
        $"{type} needs Bluetooth LE, and the target '{target}' has no Bluetooth radio",
        $"No chip runs it yet. {BlePlan}");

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
