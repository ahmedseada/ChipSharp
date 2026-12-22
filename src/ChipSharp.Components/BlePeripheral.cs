using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Bluetooth LE peripheral as code over it reaches it: <see cref="Ble"/>'s members, so that the same code runs over
/// the chip's own radio (<see cref="BleRadio"/>) or, later, over a module on a serial port. Code that takes it as a type
/// argument (<c>where TRadio : struct, IBlePeripheral</c>) is compiled for the struct it gets, which ChipSharp calls
/// directly, with no heap and no boxing; a test on .NET gives the same code a fake instead.
/// <code>
/// static void Serve&lt;TRadio&gt;(TRadio radio) where TRadio : struct, IBlePeripheral
/// {
///     var led = radio.Characteristic("6E7C0001-2B5E-4C1A-9C33-5E1D0B7A0001", "6E7C0002-2B5E-4C1A-9C33-5E1D0B7A0001",
///         BleAccess.Write, maxLength: 1);
///     radio.Start("ChipSharp LED");
///     ...
/// }
///
/// Serve(new BleRadio());   // the chip's own radio
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// Each member does what <see cref="Ble"/>'s member of the same name does; see there. A part that cannot do all of it
/// says so where it can: a module that only has its own fixed service (most cheap ones) offers no
/// <see cref="Characteristic(string, string, BleAccess, int)"/> of the program's.
/// </para>
/// <para>
/// To come, behind this interface: ESP-AT's Bluetooth LE commands (an ESP32 with Espressif's AT firmware on a serial
/// port, as <see cref="EspAt"/> is for Wi-Fi). The serial modules (HM-10 and JDY-08 over Bluetooth LE, HC-05 and HC-06
/// over classic Bluetooth) carry bytes and a name only, so they come as <see cref="ISerialPort"/>s instead, as
/// <see cref="BleSerialPort"/> is for the chip's own radio.
/// </para>
/// </remarks>
public interface IBlePeripheral
{
    /// <summary>Advertises <paramref name="name"/> as a beacon (<see cref="Ble.Advertise(string)"/>).</summary>
    void Advertise(string name);

    /// <summary>
    /// Advertises <paramref name="name"/> and <paramref name="manufacturerData"/> as a beacon
    /// (<see cref="Ble.Advertise(string, ReadOnlySpan{byte})"/>).
    /// </summary>
    void Advertise(string name, params ReadOnlySpan<byte> manufacturerData);

    /// <summary>
    /// Advertises <paramref name="name"/>, <paramref name="company"/>'s identifier and <paramref name="data"/> as a beacon
    /// (<see cref="Ble.Advertise(string, BleCompany, ReadOnlySpan{byte})"/>).
    /// </summary>
    void Advertise(string name, BleCompany company, params ReadOnlySpan<byte> data);

    /// <summary>
    /// Adds a characteristic before <see cref="Start"/>; its number
    /// (<see cref="Ble.Characteristic(string, string, BleAccess, int)"/>).
    /// </summary>
    int Characteristic(string service, string uuid, BleAccess access, int maxLength = 20);

    /// <summary>
    /// Adds a characteristic the Bluetooth SIG defines, in a service it defines, before <see cref="Start"/>; its number
    /// (<see cref="Ble.Characteristic(BleService, BleCharacteristic, BleAccess, int)"/>).
    /// </summary>
    int Characteristic(BleService service, BleCharacteristic uuid, BleAccess access, int maxLength = 20);

    /// <summary>
    /// Adds a characteristic the Bluetooth SIG defines, in a service of your own, before <see cref="Start"/>; its number
    /// (<see cref="Ble.Characteristic(string, BleCharacteristic, BleAccess, int)"/>).
    /// </summary>
    int Characteristic(string service, BleCharacteristic uuid, BleAccess access, int maxLength = 20);

    /// <summary>Builds the table and advertises <paramref name="name"/>, connectable (<see cref="Ble.Start"/>).</summary>
    void Start(string name);

    /// <summary>Stops advertising, drops the phone, turns the radio off (<see cref="Ble.Stop"/>).</summary>
    void Stop();

    /// <summary>True while a phone is connected (<see cref="Ble.IsConnected"/>).</summary>
    bool IsConnected { get; }

    /// <summary>Sets a characteristic's value, notified to a phone that subscribed (<see cref="Ble.Write"/>).</summary>
    void Write(int characteristic, params ReadOnlySpan<byte> value);

    /// <summary>The oldest value the phone wrote to a characteristic, into the buffer; its length, 0 for none (<see cref="Ble.Read"/>).</summary>
    int Read(int characteristic, Span<byte> buffer);

    /// <summary>True while the phone has a characteristic's notifications on (<see cref="Ble.IsSubscribed"/>).</summary>
    bool IsSubscribed(int characteristic);
}

/// <summary>
/// The chip's own Bluetooth LE radio as an <see cref="IBlePeripheral"/>: each member is <see cref="Ble"/>'s.
/// <c>new BleRadio()</c> wherever code takes a <c>TRadio : struct, IBlePeripheral</c>.
/// </summary>
/// <remarks>
/// A readonly struct with no fields. Where <see cref="Ble"/> runs, it runs: on the PC's stand-in (<c>-t host</c>) so
/// far, and <c>chipsharp check</c> refuses it on each chip, as it refuses <see cref="Ble"/> (docs/hardware/ble.md). On
/// .NET itself its members reach ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </remarks>
public readonly struct BleRadio : IBlePeripheral
{
    /// <inheritdoc/>
    public void Advertise(string name) => Ble.Advertise(name);

    /// <inheritdoc/>
    public void Advertise(string name, params ReadOnlySpan<byte> manufacturerData) => Ble.Advertise(name, manufacturerData);

    /// <inheritdoc/>
    public void Advertise(string name, BleCompany company, params ReadOnlySpan<byte> data) => Ble.Advertise(name, company, data);

    /// <inheritdoc/>
    public int Characteristic(string service, string uuid, BleAccess access, int maxLength = 20) =>
        Ble.Characteristic(service, uuid, access, maxLength);

    /// <inheritdoc/>
    public int Characteristic(BleService service, BleCharacteristic uuid, BleAccess access, int maxLength = 20) =>
        Ble.Characteristic(service, uuid, access, maxLength);

    /// <inheritdoc/>
    public int Characteristic(string service, BleCharacteristic uuid, BleAccess access, int maxLength = 20) =>
        Ble.Characteristic(service, uuid, access, maxLength);

    /// <inheritdoc/>
    public void Start(string name) => Ble.Start(name);

    /// <inheritdoc/>
    public void Stop() => Ble.Stop();

    /// <inheritdoc/>
    public bool IsConnected => Ble.IsConnected;

    /// <inheritdoc/>
    public void Write(int characteristic, params ReadOnlySpan<byte> value) => Ble.Write(characteristic, value);

    /// <inheritdoc/>
    public int Read(int characteristic, Span<byte> buffer) => Ble.Read(characteristic, buffer);

    /// <inheritdoc/>
    public bool IsSubscribed(int characteristic) => Ble.IsSubscribed(characteristic);
}
