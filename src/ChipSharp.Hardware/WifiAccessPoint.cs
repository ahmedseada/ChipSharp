namespace ChipSharp.Hardware;

/// <summary>
/// The target's Wi-Fi radio as an access point: a network of its own that phones and laptops join, the chip at
/// 192.168.4.1 giving them addresses after it. <see cref="Net"/> works over it as over a network the station joined, so
/// a page the program serves is open to a phone that joined the board's network.
/// <code>
/// if (WifiAccessPoint.Start("ChipSharp", "password123"))
/// {
///     Console.WriteLine(WifiAccessPoint.Address);   // 192.168.4.1
///     var listener = Net.Listen(80);               // a phone that joined opens http://192.168.4.1/
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// <b>Where it runs: the PC so far</b> (<c>-t host</c>, <c>host-c</c> and <c>host-vm</c>, built on Windows), as a
/// stand-in: it checks the arguments and makes no network, so nobody joins it, and the program's servers are on the PC
/// itself, at 127.0.0.1. <c>chipsharp check</c> refuses WifiAccessPoint on every other target and says why. Coming: the
/// ESP32-S3 and ESP32 boards through ESP-IDF, the access point beside the station of <see cref="Wifi"/>
/// (docs/hardware/wifi-access-point.md). For code written once for any Wi-Fi part,
/// <c>ChipSharp.Components.IWifiAccessPoint</c> has these members as instance members.
/// </para>
/// <para>
/// <b>With the password <c>""</c> the network is open to everyone in reach</b>: anyone may join it and reach every server
/// the program runs, and what goes over it is not encrypted. Give it a password unless that is meant.
/// </para>
/// <para>
/// With the station joined too, the radio has one channel: the access point's follows the station's network. Not in
/// it: a hidden network, a list of the stations' addresses, and the radio's events as interrupts. Native code only: a
/// program built for the interpreter cannot use it.
/// </para>
/// <para>
/// These methods run in a program built with ChipSharp. On .NET itself they throw
/// <see cref="PlatformNotSupportedException"/>.
/// </para>
/// </remarks>
public static class WifiAccessPoint
{
    /// <summary>
    /// Starts the access point <paramref name="network"/> on <paramref name="channel"/> (1 unless the call says), with
    /// <paramref name="password"/> (<c>""</c> for an open network), for at most <paramref name="maxStations"/> stations at
    /// a time (4 unless the call says): true once it is up, at <see cref="Address"/>. Again starts it with the new
    /// settings.
    /// </summary>
    /// <remarks>
    /// A network's name has 1 to 32 bytes of UTF-8; a password is <c>""</c> or 8 to 63 characters (WPA2's passphrase,
    /// ASCII; WPA3 too where the chip's build has it); a channel is 1 to 13; stations are 1 to 15. Anything else, or null,
    /// stops the program with an <see cref="ArgumentException"/>'s message. It waits for the radio, so an interrupt
    /// handler never calls it.
    /// </remarks>
    public static bool Start(string network, string password, int channel = 1, int maxStations = 4) =>
        throw ChipOnly.Method("WifiAccessPoint.Start");

    /// <summary>
    /// Stops the access point: the stations that joined it are dropped; the station of <see cref="Wifi"/> stays as it
    /// is. Nothing when it is not started. It waits for the radio, so an interrupt handler never calls it.
    /// </summary>
    public static void Stop() => throw ChipOnly.Method("WifiAccessPoint.Stop");

    /// <summary>
    /// True from a <see cref="Start"/> that returned true until <see cref="Stop"/>. It does not wait, and an interrupt
    /// handler may read it, as <see cref="Address"/> and <see cref="Stations"/>.
    /// </summary>
    public static bool IsStarted => throw ChipOnly.Method("WifiAccessPoint.IsStarted");

    /// <summary>
    /// The access point's own address while <see cref="IsStarted"/>: 192.168.4.1 on an ESP32 (ESP-IDF's), 127.0.0.1 on
    /// the PC's stand-in; <see cref="IpAddress.None"/> when it is not started.
    /// </summary>
    public static IpAddress Address => throw ChipOnly.Method("WifiAccessPoint.Address");

    /// <summary>How many stations (phones, laptops) have joined it now; 0 when it is not started.</summary>
    public static int Stations => throw ChipOnly.Method("WifiAccessPoint.Stations");
}
