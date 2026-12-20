namespace ChipSharp.Hardware;

/// <summary>
/// Wi-Fi: the target joins a network as a station and gets an IPv4 address from it (from its DHCP server). Connect and
/// address only: nothing sends or receives data over it yet.
/// <code>
/// if (Wifi.Connect("MyNetwork", "password"))
/// {
///     Console.WriteLine(Wifi.Address);        // 192.168.1.42
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// Where it runs: the PC (<c>-t host</c>, whose file says <c>"wifi": true</c>), and the ESP32-S3 boards, whose chip
/// file's <c>"espIdf"</c> block builds a program that uses Wifi as an ESP-IDF app (ESP-IDF's Wi-Fi driver, lwIP's DHCP
/// client: src/ChipSharp.Runtime.EspIdf/espidf_wifi.c); every other program on those boards is built as before. Such a
/// program has the pins, delays, the clock, the timer and pin events, the console both ways and the heap, but not yet
/// Uart, I2c, Spi, Pwm, Adc, Dac, PulseCounter, Bitstream, Storage, ExternalFlash or ConsolePort, which
/// <c>chipsharp check</c> refuses in it. The ESP32, the ESP32-C3, C5 and C6 and the Pico W have a radio that ChipSharp
/// does not drive yet, and check says so there; every other chip has none (docs/hardware/wifi.md).
/// </para>
/// <para>
/// On an ESP32-S3, <see cref="Connect"/> joins as a station (WPA2 or WPA3 with a password, an open network with
/// <c>""</c>; 2.4 GHz), tries again while it waits when a join fails, and stops trying when its time runs out; the
/// first Connect starts the radio, inside its time. The name and password stay in RAM.
/// </para>
/// <para>
/// On the PC, Wifi is the PC's own network connection: <see cref="Connect"/> joins nothing, and ignores the network's
/// name and password (it checks them as a chip would, then only waits for the PC's connection); <see cref="Address"/> is
/// the PC's primary IPv4 address; <see cref="Disconnect"/> leaves the PC's network as it is. So a program that uses Wifi
/// runs and is tested on the PC.
/// </para>
/// <para>
/// A Wi-Fi modem on a serial port (an ESP-AT module: <c>ChipSharp.Components.EspAt</c>) has the same
/// members, its <see cref="Address"/> an <see cref="IpAddress"/> too, so that a program moves between the chip's own
/// radio and a modem by a using alias (<c>using Wifi = ...;</c>), the rest of it as it is. For code written once for
/// any Wi-Fi part, <c>ChipSharp.Components.IWifi</c> has these four members as instance members: the chip's own radio
/// is <c>WifiRadio</c>, a modem <c>EspAtCore</c>.
/// </para>
/// <para>
/// These methods run in a program built with ChipSharp. On .NET itself they throw
/// <see cref="PlatformNotSupportedException"/>.
/// </para>
/// </remarks>
public static class Wifi
{
    /// <summary>
    /// Joins the network named <paramref name="network"/> with <paramref name="password"/> (<c>""</c> for an open
    /// network) and waits until it has an address, at most <paramref name="timeoutMilliseconds"/> (30 seconds unless the
    /// call says). True once it has one: <see cref="IsConnected"/>, and <see cref="Address"/> is it. False when the time
    /// ran out first (no network of that name in reach, a wrong password, no address given), and then it is not
    /// connected: it does not go on trying. It does not throw for that; a program that wants to try again calls it again.
    /// A Connect while connected leaves that network first.
    /// </summary>
    /// <remarks>
    /// A network's name has 0 to 32 bytes and a password 0 to 64, in UTF-8 (WPA2's passphrase is 8 to 63 characters, or
    /// its key in 64 hex digits): a longer one, or null, stops the program with an
    /// <see cref="ArgumentException"/>'s message, and so does a timeout of 0 or less. On the PC it joins nothing: true
    /// as soon as the PC has a working network connection (a network adapter that is up, with an IPv4 address and a
    /// default gateway), checked every quarter of a second until the timeout; the name and password are only checked.
    /// It waits, so an interrupt handler never calls it.
    /// </remarks>
    public static bool Connect(string network, string password, int timeoutMilliseconds = 30_000) =>
        throw ChipOnly.Method("Wifi.Connect");

    /// <summary>
    /// True from a <see cref="Connect"/> that returned true until <see cref="Disconnect"/>, or until the connection is
    /// lost; a connection lost is not joined again on its own (call <see cref="Connect"/>). On the PC: while the PC still
    /// has its network connection, read again each time.
    /// </summary>
    public static bool IsConnected => throw ChipOnly.Method("Wifi.IsConnected");

    /// <summary>
    /// The address the network gave, e.g. 192.168.1.42 (<c>Console.WriteLine(Wifi.Address)</c> prints it so, with no
    /// heap); <see cref="IpAddress.None"/>, 0.0.0.0, while not <see cref="IsConnected"/>. On the PC: the PC's primary
    /// IPv4 address, that of its adapter with a default gateway and the lowest metric (the one Windows routes through),
    /// read again each time.
    /// </summary>
    public static IpAddress Address => throw ChipOnly.Method("Wifi.Address");

    /// <summary>
    /// Leaves the network: not <see cref="IsConnected"/> and no <see cref="Address"/> until the next
    /// <see cref="Connect"/>; nothing when not connected. On the PC the program forgets its connection, and the PC's
    /// own network stays as it is. It waits, so an interrupt handler never calls it.
    /// </summary>
    public static void Disconnect() => throw ChipOnly.Method("Wifi.Disconnect");
}
