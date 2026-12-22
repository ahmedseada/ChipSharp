namespace ChipSharp.Hardware;

/// <summary>
/// Bluetooth LE on the chip's own radio: a beacon that phones in reach see in a scan, or a GATT peripheral that one
/// phone at a time connects to and reads, writes and subscribes to. The program asks for what came (it polls, as
/// <c>Uart.Read</c> does); nothing comes as an event, and nothing allocates.
/// <code>
/// // a beacon: nRF Connect's scan lists "ChipSharp"; nothing connects
/// Ble.Advertise("ChipSharp");
///
/// // a peripheral: the phone switches the LED (pin 15), and gets the button's state (pin 22) as a notification
/// const string Service = "6E7C0001-2B5E-4C1A-9C33-5E1D0B7A0001";
/// var led = Ble.Characteristic(Service, "6E7C0002-2B5E-4C1A-9C33-5E1D0B7A0001", BleAccess.Write, maxLength: 1);
/// var button = Ble.Characteristic(Service, "6E7C0003-2B5E-4C1A-9C33-5E1D0B7A0001", BleAccess.Read | BleAccess.Notify, 1);
/// Ble.Start("ChipSharp LED");                  // advertises; again on its own after each disconnect
/// Span&lt;byte&gt; value = stackalloc byte[1];
/// var was = false;
/// while (true)
/// {
///     if (Ble.Read(led, value) == 1)           // the next value the phone wrote; 0 when none waits
///     {
///         Pin.Write(15, value[0] != 0);
///     }
///
///     var pressed = !Pin.Read(22);
///     if (pressed != was)
///     {
///         was = pressed;
///         value[0] = (byte)(pressed ? 1 : 0);
///         Ble.Write(button, value);            // what the phone reads; a notification when it subscribed
///     }
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// <b>Where it runs.</b> <c>-t host</c> runs it on a stand-in, the PC having no radio
/// of its own: a phone that a script plays, and a trace of what the radio and the phone did (docs/hardware/ble.md).
/// <c>-t nrf52840-supermini</c> runs it on the chip's own radio, through Nordic's SoftDevice S140 6.1.1 that the
/// board's bootloader keeps in its flash (a program that uses Ble is linked for it): the beacon and the GATT peripheral,
/// every member here. The ESP32 family (the ESP32-S3 and the ESP32 since Bluetooth LE step 7, the ESP32-C3, C6 and C5
/// since step 8) runs it too, through ESP-IDF's NimBLE: a program that uses Ble is built with ESP-IDF, as one that uses
/// Wifi is (docs/targets/esp-idf.md). The Pico W's CYW43439 has a Bluetooth LE radio that ChipSharp does not drive yet,
/// and <c>chipsharp check</c> says so. Every other chip has no radio, and check refuses Ble there.
/// </para>
/// <para>
/// The chip is the peripheral: it advertises, and one phone at a time connects. While one is connected the chip does
/// not advertise; when it goes, the chip advertises again on its own. A characteristic's value is what the phone reads:
/// the last one the program wrote (<see cref="Write"/>), or the phone itself. What the phone writes also waits in a
/// short queue until the program reads it (<see cref="Read"/>). A phone that subscribes gets each value the program
/// writes as a notification.
/// </para>
/// <para>
/// Not in it: the central role (scanning for other devices and connecting to them); pairing, bonding and encryption
/// (every characteristic is open to any phone in reach); more than one phone at a time; values of more than 20 bytes
/// (a larger MTU); extended or periodic advertising and the Coded PHY; iBeacon and Eddystone (the manufacturer data of
/// <see cref="Advertise(string, ReadOnlySpan{byte})"/> carries a beacon's own bytes); the radio's power and sleep; the
/// radio's events as interrupts. Native code only: a program built for the interpreter cannot use it.
/// </para>
/// <para>
/// These methods run in a program built with ChipSharp. On .NET itself they throw
/// <see cref="PlatformNotSupportedException"/>.
/// </para>
/// </remarks>
public static class Ble
{
    /// <summary>
    /// Advertises <paramref name="name"/> as a beacon, every 100 milliseconds: phones in reach see it in a scan, and
    /// none can connect. Again sends the new name instead.
    /// </summary>
    /// <remarks>
    /// A name has 1 to 26 bytes of UTF-8: an advertisement holds 31, less 3 for its flags and 2 for the name's own
    /// header. <c>chipsharp check</c> refuses a constant name outside that; any other, or null, stops the program with an
    /// <see cref="ArgumentException"/>'s message. A program is a beacon or a peripheral: after <see cref="Start"/> it
    /// stops the program with an <see cref="InvalidOperationException"/>'s message. The first call brings the radio up and
    /// waits for it, so an interrupt handler never calls it.
    /// </remarks>
    public static void Advertise(string name) => throw ChipOnly.Method("Ble.Advertise");

    /// <summary>
    /// Advertises <paramref name="name"/> and <paramref name="manufacturerData"/> as a beacon, as
    /// <see cref="Advertise(string)"/> does: the data goes out as manufacturer-specific data, its first two bytes the
    /// company's identifier, the low byte first (65535, BleCompany.Testing, which the Bluetooth SIG keeps for tests),
    /// then your own bytes (a sensor's reading, say). Again sends the new name and data instead.
    /// </summary>
    /// <remarks>
    /// The name has 1 to 26 bytes of UTF-8 and the data at least 2 (the identifier); together at most 24, as the data's
    /// header takes 2 more of the 31. Outside that, or a null name, the program stops with an
    /// <see cref="ArgumentException"/>'s message (check refuses a constant name of more than 26 bytes).
    /// </remarks>
    public static void Advertise(string name, params ReadOnlySpan<byte> manufacturerData) => throw ChipOnly.Method("Ble.Advertise");

    /// <summary>
    /// Advertises <paramref name="name"/> as a beacon, as <see cref="Advertise(string)"/> does, with manufacturer data
    /// made of <paramref name="company"/>'s identifier (the two bytes, the low one first, put in for you) and then
    /// <paramref name="data"/>, your own bytes (a sensor's reading, a count; none is fine). Again sends the new name and
    /// data instead.
    /// <code>
    /// byte count = 0;
    /// Ble.Advertise("ChipSharp", BleCompany.Testing, count);   // nRF Connect shows the manufacturer data as FF FF 00
    /// </code>
    /// </summary>
    /// <remarks>
    /// <see cref="BleCompany.Testing"/> until your company has an identifier of its own (the Bluetooth SIG assigns them).
    /// The name has 1 to 26 bytes of UTF-8, and the name and data together at most 22 (24, less the identifier's 2).
    /// Outside that, or a null name, the program stops with an <see cref="ArgumentException"/>'s message (check refuses a
    /// constant name of more than 26 bytes).
    /// </remarks>
    public static void Advertise(string name, BleCompany company, params ReadOnlySpan<byte> data) =>
        throw ChipOnly.Method("Ble.Advertise");

    /// <summary>
    /// Adds a characteristic to the GATT table, in the service <paramref name="service"/> (made the first time a
    /// characteristic names it), before <see cref="Start"/>. Returns its number, which <see cref="Write"/>,
    /// <see cref="Read"/> and <see cref="IsSubscribed"/> take: 0 for the first, then 1, 2 and so on, as Uart's ports are
    /// numbers.
    /// </summary>
    /// <param name="service">
    /// The service's UUID as text: 4 hex digits for one the Bluetooth SIG assigns (<c>"180F"</c>, the Battery Service), or
    /// 32 in the form 8-4-4-4-12 for your own (<c>"6E400001-B5A3-F393-E0A9-E50E24DCCA9E"</c>); any case.
    /// </param>
    /// <param name="uuid">The characteristic's UUID, written the same way.</param>
    /// <param name="access">What the phone may do with it: read it, write it, be notified of each new value (combined with |).</param>
    /// <param name="maxLength">
    /// The most bytes its value has, 1 to 20: one packet of the default MTU (23 bytes) less the 3 of its header.
    /// </param>
    /// <remarks>
    /// <c>chipsharp check</c> refuses a constant UUID in neither form and a constant maxLength outside 1 to 20; any other
    /// such value, a null, or an access with none of Read, Write and Notify stops the program with an
    /// <see cref="ArgumentException"/>'s message. After <see cref="Start"/>, or past what the radio's table holds, the
    /// program stops with an <see cref="InvalidOperationException"/>'s message. It does not wait.
    /// </remarks>
    public static int Characteristic(string service, string uuid, BleAccess access, int maxLength = 20) =>
        throw ChipOnly.Method("Ble.Characteristic");

    /// <summary>
    /// Adds the characteristic <paramref name="uuid"/>, one the Bluetooth SIG defines, in the service
    /// <paramref name="service"/>, one it defines too, as <see cref="Characteristic(string, string, BleAccess, int)"/>
    /// does with their UUIDs as text: a phone's app shows both by name.
    /// <code>
    /// var battery = Ble.Characteristic(BleService.Battery, BleCharacteristic.BatteryLevel, BleAccess.Read | BleAccess.Notify, 1);
    /// </code>
    /// </summary>
    /// <remarks>
    /// The rest is as <see cref="Characteristic(string, string, BleAccess, int)"/>'s: a maxLength of 1 to 20, an access with
    /// one of Read, Write and Notify, before <see cref="Start"/>.
    /// </remarks>
    public static int Characteristic(BleService service, BleCharacteristic uuid, BleAccess access, int maxLength = 20) =>
        throw ChipOnly.Method("Ble.Characteristic");

    /// <summary>
    /// Adds the characteristic <paramref name="uuid"/>, one the Bluetooth SIG defines (a temperature, a battery level), in
    /// a service of your own, its UUID as text (32 hex digits in the form 8-4-4-4-12), as
    /// <see cref="Characteristic(string, string, BleAccess, int)"/> does.
    /// </summary>
    /// <remarks>
    /// The rest is as <see cref="Characteristic(string, string, BleAccess, int)"/>'s: check refuses a constant service UUID
    /// in neither form, and a constant maxLength outside 1 to 20.
    /// </remarks>
    public static int Characteristic(string service, BleCharacteristic uuid, BleAccess access, int maxLength = 20) =>
        throw ChipOnly.Method("Ble.Characteristic");

    /// <summary>
    /// Builds the GATT table of the characteristics added so far and advertises <paramref name="name"/>, connectable,
    /// every 100 milliseconds: a phone sees it, connects and finds its services. One phone at a time: while one is
    /// connected the chip does not advertise, and when it goes the chip advertises again on its own. Again changes
    /// nothing.
    /// </summary>
    /// <remarks>
    /// The name as <see cref="Advertise(string)"/>'s: 1 to 26 bytes of UTF-8 (check refuses a constant one outside that).
    /// After <see cref="Advertise(string)"/>, or after <see cref="BleSerial.Open"/> (which starts the radio itself: a
    /// program calls one of them), it stops the program with an <see cref="InvalidOperationException"/>'s message. After
    /// <see cref="Stop"/> it starts the radio again, with the same table. It brings the radio up and waits for it, so an
    /// interrupt handler never calls it.
    /// </remarks>
    public static void Start(string name) => throw ChipOnly.Method("Ble.Start");

    /// <summary>
    /// Stops advertising, drops the phone if one is connected, and turns the radio off. <see cref="Start"/> (or
    /// <see cref="Advertise(string)"/>) brings it up again, with the same table. Nothing when the radio is off. It waits for
    /// the radio, so an interrupt handler never calls it.
    /// </summary>
    public static void Stop() => throw ChipOnly.Method("Ble.Stop");

    /// <summary>True while a phone is connected (after <see cref="Start"/>); false before, and after it goes.</summary>
    public static bool IsConnected => throw ChipOnly.Method("Ble.IsConnected");

    /// <summary>
    /// Sets the value of characteristic <paramref name="characteristic"/>, which a phone reads from now on, and sends it
    /// as a notification when the phone subscribed (<see cref="IsSubscribed"/>). It waits only while the radio's queue of
    /// notifications is full, as <c>ConsolePort.Write</c> waits for room; with no phone, or one that did not subscribe,
    /// it only sets the value.
    /// </summary>
    /// <remarks>
    /// A value of more than the characteristic's maxLength bytes stops the program with an
    /// <see cref="ArgumentException"/>'s message; a number that is not one of the program's characteristics, with an
    /// <see cref="ArgumentOutOfRangeException"/>'s. Before <see cref="Start"/> it sets the first value a phone reads. It may
    /// wait, so an interrupt handler never calls it.
    /// </remarks>
    public static void Write(int characteristic, params ReadOnlySpan<byte> value) => throw ChipOnly.Method("Ble.Write");

    /// <summary>
    /// Moves the oldest value the phone wrote to characteristic <paramref name="characteristic"/>, of those not read yet,
    /// into <paramref name="buffer"/> and returns how many bytes it put there: 0 when none waits. It does not wait.
    /// </summary>
    /// <remarks>
    /// A few writes wait for each characteristic (4); when its queue is full, the oldest goes to make room for the
    /// newest. A buffer shorter than the value gets as many of its bytes as it holds, and Read returns that many, as
    /// <c>Stream.Read</c> returns the bytes it put in a span; the rest of that value is lost, so give it the
    /// characteristic's maxLength. A buffer of no bytes takes nothing (the value still waits) and gets 0. A write of no
    /// bytes is not queued. A number that is not one of the program's characteristics stops the program with an
    /// <see cref="ArgumentOutOfRangeException"/>'s message.
    /// </remarks>
    public static int Read(int characteristic, Span<byte> buffer) => throw ChipOnly.Method("Ble.Read");

    /// <summary>
    /// True while the connected phone has notifications of characteristic <paramref name="characteristic"/> on (it
    /// subscribed); false with no phone, and always for a characteristic without <see cref="BleAccess.Notify"/>. A
    /// number that is not one of the program's characteristics stops the program with an
    /// <see cref="ArgumentOutOfRangeException"/>'s message, as <see cref="Read"/> and <see cref="Write"/> do.
    /// </summary>
    public static bool IsSubscribed(int characteristic) => throw ChipOnly.Method("Ble.IsSubscribed");
}

/// <summary>
/// What a phone may do with a characteristic (<see cref="Ble.Characteristic(string, string, BleAccess, int)"/>); combine
/// them with |.
/// </summary>
[Flags]
public enum BleAccess
{
    /// <summary>The phone reads the value: the last one the program wrote, or the phone itself.</summary>
    Read = 1,

    /// <summary>
    /// The phone writes values (with a response or without), which wait for <see cref="Ble.Read"/>; each also becomes the
    /// value the phone reads.
    /// </summary>
    Write = 2,

    /// <summary>The phone may subscribe, and then gets each value the program writes as a notification.</summary>
    Notify = 4,
}
