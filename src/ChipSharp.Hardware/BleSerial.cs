namespace ChipSharp.Hardware;

/// <summary>
/// The Nordic UART Service over Bluetooth LE, as a byte stream with <see cref="ConsolePort"/>'s members: a phone app
/// that talks to it (Serial Bluetooth Terminal on Android, nRF Toolbox's UART, nRF Connect) connects, and the bytes it
/// sends are the program's to read, the bytes the program writes go to it.
/// <code>
/// BleSerial.Open("ChipSharp");
/// Span&lt;byte&gt; bytes = stackalloc byte[64];
/// while (true)
/// {
///     var count = BleSerial.Read(bytes);   // what the phone sent, at once
///     BleSerial.Write(bytes[..count]);     // back as it came
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The service is Nordic's (its UUID 6E400001-B5A3-F393-E0A9-E50E24DCCA9E): the phone writes the bytes it sends to
/// its RX characteristic (6E400002-..., with a response or without), and the chip sends its bytes as notifications of
/// its TX characteristic (6E400003-...), 20 bytes at most each. It is part of <see cref="Ble"/>'s GATT table:
/// <see cref="Open"/> adds the service and starts as <see cref="Ble.Start"/> does, with any characteristics the program
/// added before with <see cref="Ble.Characteristic(string, string, BleAccess, int)"/> in the table too. So a program
/// calls Open or Ble.Start, not both; <see cref="Ble.IsConnected"/> and <see cref="Ble.Stop"/> work as for Ble.
/// </para>
/// <para>
/// It is not the console: <c>Console.Write</c>'s text and the runtime's failure messages stay on the console's port.
/// Bytes that arrive wait in a buffer until the program reads them; bytes that come while it is full are lost, as on a
/// UART, so read them in time.
/// </para>
/// <para>
/// <b>Where it runs</b>: on the PC, <c>-t host</c>, on the stand-in with a scripted phone; on the nRF52840 SuperMini
/// (<c>-t nrf52840-supermini</c>, and <c>nrf52840-supermini-usb</c>), through Nordic's SoftDevice S140 6.1.1 that its
/// bootloader keeps (examples/nrf52840-ble-serial). <c>chipsharp check</c> refuses it on every other chip, saying so
/// for the chips whose radio ChipSharp does not drive yet (docs/hardware/ble.md). Native code only.
/// </para>
/// <para>
/// These methods run in a program built with ChipSharp. On .NET itself they throw
/// <see cref="PlatformNotSupportedException"/>.
/// </para>
/// </remarks>
public static class BleSerial
{
    /// <summary>
    /// Adds the Nordic UART Service to the GATT table and starts, as <see cref="Ble.Start"/> does: advertises
    /// <paramref name="name"/>, connectable, and again on its own after each disconnect. Again changes nothing. The
    /// other methods do nothing (Read finds nothing, Write drops its bytes) until it is called.
    /// </summary>
    /// <remarks>
    /// The name has 1 to 26 bytes of UTF-8, as <see cref="Ble.Start"/>'s (check refuses a constant one outside that;
    /// any other, or null, stops the program with an <see cref="ArgumentException"/>'s message). After
    /// <see cref="Ble.Start"/> or <see cref="Ble.Advertise(string)"/> it stops the program with an
    /// <see cref="InvalidOperationException"/>'s message. It brings the radio up and waits for it, so an interrupt
    /// handler never calls it.
    /// </remarks>
    public static void Open(string name) => throw ChipOnly.Method("BleSerial.Open");

    /// <summary>
    /// Sends <paramref name="bytes"/> as they are, in notifications of at most 20 bytes, waiting while the radio's queue
    /// is full. With no phone connected, or one that has not subscribed to TX (its app has not opened the port), they are
    /// dropped, as the USB console's are without a PC. It may wait, so an interrupt handler never calls it.
    /// </summary>
    public static void Write(ReadOnlySpan<byte> bytes) => throw ChipOnly.Method("BleSerial.Write");

    /// <summary>Sends one byte, as <see cref="Write"/> does.</summary>
    public static void WriteByte(byte value) => throw ChipOnly.Method("BleSerial.WriteByte");

    /// <summary>
    /// Moves the bytes that have arrived into <paramref name="buffer"/>, as many as it holds, and returns how many it
    /// moved: 0 when none has arrived. It does not wait.
    /// </summary>
    public static int Read(Span<byte> buffer) => throw ChipOnly.Method("BleSerial.Read");

    /// <summary>The next byte that has arrived (0 to 255), or -1 when none has. It does not wait.</summary>
    public static int ReadByte() => throw ChipOnly.Method("BleSerial.ReadByte");

    /// <summary>How many bytes have arrived and wait to be read.</summary>
    public static int Available() => throw ChipOnly.Method("BleSerial.Available");

    /// <summary>
    /// Waits until every byte written has been handed to the phone's link (the radio's queue is empty). Without a phone
    /// it returns at once. It waits, so an interrupt handler never calls it.
    /// </summary>
    public static void Flush() => throw ChipOnly.Method("BleSerial.Flush");

    /// <summary>
    /// True while a phone is connected and subscribed to TX: its app has the port open, so what the program writes
    /// reaches it.
    /// </summary>
    public static bool Connected() => throw ChipOnly.Method("BleSerial.Connected");
}
