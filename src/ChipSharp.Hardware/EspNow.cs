namespace ChipSharp.Hardware;

/// <summary>
/// ESP-NOW: short messages, up to 250 bytes, straight from one ESP32 to another by MAC address, with no network to join
/// and no router. A message to a peer is acknowledged by its radio (<see cref="Send"/> says whether it was); one to
/// <see cref="MacAddress.Broadcast"/> reaches every ESP32 in reach on the channel, unacknowledged. The program asks for
/// what came (it polls, as <c>Uart.Read</c> does); nothing comes as an event, and nothing allocates.
/// <code>
/// EspNow.Start();                                // the radio up for ESP-NOW, on the station's channel (1 when not joined)
/// Console.WriteLine(EspNow.Address);             // this chip's MAC, to give the other board
///
/// MacAddress.TryParse("24:0a:c4:12:34:56", out var peer);
/// EspNow.Send(peer, "hello"u8);                  // true once the peer's radio acknowledged it
///
/// Span&lt;byte&gt; message = stackalloc byte[250];
/// var count = EspNow.Receive(message, out var from);   // the oldest message that came; 0 when none waits
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// <b>Where it runs</b>: the ESP32-S3 and ESP32 boards (<c>-t esp32s3-devkitc</c>, <c>esp32s3-n16r8</c>,
/// <c>esp32-devkitc</c>, <c>esp32-cam</c>), where a program that uses EspNow is built with ESP-IDF; not yet tried on a real
/// board. The PC (<c>-t host</c>, <c>host-c</c> and <c>host-vm</c>, built on Windows) has a stand-in: nothing is on the
/// air, a script plays the peers (the environment variable <c>CHIPSHARP_ESPNOW_SCRIPT</c>) and a trace says what the
/// program sent (<c>CHIPSHARP_ESPNOW_TRACE</c>). <c>chipsharp check</c> refuses EspNow on every other target and says why.
/// ESP-NOW is Espressif's own protocol, for its own chips' radios; an ESP-AT modem does not offer it
/// (docs/hardware/esp-now.md).
/// </para>
/// <para>
/// <b>Messages are neither encrypted nor authenticated.</b> Anyone in reach can read them, send some, and send them with
/// another device's address, so the sender's address proves nothing: do not let a message control anything that can do
/// harm (a door, a heater, a motor), and check a message's length and contents before using them.
/// </para>
/// <para>
/// While the station is joined (<see cref="Wifi.Connect"/>), ESP-NOW uses its channel, and else the access point's while
/// that is started (<see cref="WifiAccessPoint"/>): the radio has one at a time, and both boards must be on the same. Messages that come wait in a short queue (8 messages) until the program reads them;
/// one that comes while it is full is dropped. From one <see cref="Start"/> to <see cref="Stop"/> a program sends to at
/// most 20 different addresses, the broadcast address among them (ESP-IDF's most). Not in it: encryption, ESP-NOW version
/// 2's longer messages (1470 bytes, only between version-2 devices), and the radio's events as interrupts.
/// Native code only: a program built for the interpreter cannot use it.
/// </para>
/// <para>
/// These methods run in a program built with ChipSharp. On .NET itself they throw
/// <see cref="PlatformNotSupportedException"/>.
/// </para>
/// </remarks>
public static class EspNow
{
    /// <summary>
    /// Brings the radio up for ESP-NOW on <paramref name="channel"/> (1 to 13; 0, unless the call says: the station's
    /// channel while joined, else 1): true once it is. Again changes the channel; the messages waiting stay.
    /// </summary>
    /// <remarks>
    /// A channel outside 0 to 13 stops the program with an <see cref="ArgumentOutOfRangeException"/>'s message. On the ESP32s
    /// use 1 to 11: 12 and 13 are outside ESP-IDF's default country, and Start is false. While the station is joined or the
    /// access point is started the radio stays on theirs, whatever is asked. It waits for the radio, so an interrupt
    /// handler never calls it.
    /// </remarks>
    public static bool Start(int channel = 0) => throw ChipOnly.Method("EspNow.Start");

    /// <summary>
    /// Stops ESP-NOW: nothing more is sent or received, and the messages waiting are dropped, the addresses sent to
    /// forgotten; the station stays as it is. Nothing when it is not started. It waits for the radio, so an interrupt
    /// handler never calls it.
    /// </summary>
    public static void Stop() => throw ChipOnly.Method("EspNow.Stop");

    /// <summary>
    /// Sends <paramref name="data"/> to <paramref name="peer"/> and waits at most <paramref name="timeoutMilliseconds"/>
    /// (100, unless the call says) for its radio's acknowledgement: true once it came. To
    /// <see cref="MacAddress.Broadcast"/> it is true when sent (nobody acknowledges a broadcast).
    /// </summary>
    /// <remarks>
    /// A message has 1 to 250 bytes and a timeout is above 0, or the program stops with an
    /// <see cref="ArgumentException"/>'s message; before <see cref="Start"/> it stops with an
    /// <see cref="InvalidOperationException"/>'s. False when no acknowledgement came, and for the 21st address since
    /// <see cref="Start"/>, which is not sent to; it may come before the timeout, when the radio itself gives up. While
    /// the message before still waits for its answer, a call first waits for that, within its own timeout, and is false
    /// without sending when it does not come. Acknowledged means that the peer's radio took the message, not that its
    /// program read it. It waits, so an interrupt handler never calls it.
    /// </remarks>
    public static bool Send(MacAddress peer, ReadOnlySpan<byte> data, int timeoutMilliseconds = 100) =>
        throw ChipOnly.Method("EspNow.Send");

    /// <summary>
    /// The oldest message that came, into <paramref name="buffer"/> (cut to its length, the rest of it dropped), and gone
    /// from the queue: how many bytes, with its sender in <paramref name="from"/>. 0 when none waits (or into an empty
    /// buffer, which drops the message), and then <paramref name="from"/> is 00:00:00:00:00:00. It does not wait, and an
    /// interrupt handler may call it, beside Main too: each message goes to one of them, with its own sender.
    /// </summary>
    public static int Receive(Span<byte> buffer, out MacAddress from) => throw ChipOnly.Method("EspNow.Receive");

    /// <summary>
    /// How many messages wait to be received, at most 8. It does not wait, and an interrupt handler may read it.
    /// </summary>
    public static int Available => throw ChipOnly.Method("EspNow.Available");

    /// <summary>
    /// This chip's own MAC address, the station's, which a peer sends to (the PC's stand-in's is 02:00:00:00:00:01). It
    /// needs no <see cref="Start"/>, does not wait, and an interrupt handler may read it.
    /// </summary>
    public static MacAddress Address => throw ChipOnly.Method("EspNow.Address");
}
