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
/// <b>Not on a target yet: this is the API and its check.</b> <c>chipsharp check</c> refuses EspNow on every target and
/// says why. Coming: a stand-in on the PC (<c>-t host</c>) whose peer a script plays, then the ESP32-S3 and ESP32 boards
/// through ESP-IDF's ESP-NOW. ESP-NOW is Espressif's own protocol: only the ESP32 family's radios speak it, and an
/// ESP-AT modem does not (docs/hardware/esp-now.md).
/// </para>
/// <para>
/// While the station is joined (<see cref="Wifi.Connect"/>), ESP-NOW uses its channel: the radio has one at a time, and
/// both boards must be on the same. Messages that come wait in a short queue (8 messages) until the program reads them;
/// one that comes while it is full is dropped. Not in it: encryption (every message is open to any ESP32 in reach),
/// ESP-NOW version 2's longer messages (1470 bytes, only between version-2 devices), and the radio's events as interrupts.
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
    /// channel while joined, else 1): true once it is. Again changes the channel.
    /// </summary>
    /// <remarks>
    /// A channel outside 0 to 13 stops the program with an <see cref="ArgumentOutOfRangeException"/>'s message. It waits
    /// for the radio, so an interrupt handler never calls it.
    /// </remarks>
    public static bool Start(int channel = 0) => throw ChipOnly.Method("EspNow.Start");

    /// <summary>
    /// Stops ESP-NOW: nothing more is sent or received, and the messages waiting are dropped; the station stays as it is.
    /// Nothing when it is not started. It waits for the radio, so an interrupt handler never calls it.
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
    /// <see cref="InvalidOperationException"/>'s. It waits, so an interrupt handler never calls it.
    /// </remarks>
    public static bool Send(MacAddress peer, ReadOnlySpan<byte> data, int timeoutMilliseconds = 100) =>
        throw ChipOnly.Method("EspNow.Send");

    /// <summary>
    /// The oldest message that came, into <paramref name="buffer"/> (cut to its length, the rest of it dropped), and gone
    /// from the queue: how many bytes, with its sender in <paramref name="from"/>. 0 when none waits, and then
    /// <paramref name="from"/> is 00:00:00:00:00:00. It does not wait.
    /// </summary>
    public static int Receive(Span<byte> buffer, out MacAddress from) => throw ChipOnly.Method("EspNow.Receive");

    /// <summary>How many messages wait to be received. It does not wait.</summary>
    public static int Available => throw ChipOnly.Method("EspNow.Available");

    /// <summary>This chip's own MAC address, the station's, which a peer sends to.</summary>
    public static MacAddress Address => throw ChipOnly.Method("EspNow.Address");
}
