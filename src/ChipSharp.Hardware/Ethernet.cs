namespace ChipSharp.Hardware;

/// <summary>
/// Ethernet: the board's own Ethernet port, a cable to a router or a switch. The board gets an IPv4 address from the
/// network's DHCP server, or uses a fixed one, and data goes over it through <see cref="Net"/>, as over Wi-Fi.
/// <code>
/// if (Ethernet.Connect())
/// {
///     Console.WriteLine(Ethernet.Address);    // 192.168.1.42
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// Where it runs: the ESP32 boards with an Ethernet port, whose file names it (<c>"espIdf": { "ethernet": ... }</c>): the
/// WT32-ETH01 (<c>-t wt32-eth01</c>) and the Olimex ESP32-POE (<c>-t olimex-esp32-poe</c>). A program that uses Ethernet
/// is built as an ESP-IDF app there, as one that uses Wifi is: the ESP32's Ethernet MAC and the board's PHY chip (a
/// LAN8720A on both) through ESP-IDF's esp_eth, and lwIP's DHCP client
/// (src/ChipSharp.Runtime.EspIdf/espidf_ethernet.c). And the STM32H743 boards with one (<c>"ethernet": true</c>): the
/// NUCLEO-H743ZI2 (<c>-t nucleo-h743zi2</c>) and the WeAct MiniSTM32H743 with a LAN8720 module wired to it
/// (<c>-t weact-h743-lan8720</c>), the chip's MAC under lwIP, which works only inside the program's calls of Ethernet and
/// Net (call one of them, Ethernet.IsConnected for instance, every few hundred milliseconds at least while a connection
/// is open). The PHY's address and pins are the board file's, never the program's. On every other board <c>chipsharp check</c> refuses Ethernet and says where it runs; any board with an SPI
/// bus can have a W5500 module (<c>ChipSharp.Components.W5500</c>, docs/components/w5500.md), whose
/// <c>UseAddress</c> takes the fixed address's arguments in the same order.
/// </para>
/// <para>
/// How it differs from <see cref="Wifi"/>: a cable comes back by itself. After a <see cref="O:ChipSharp.Hardware.Ethernet.Connect"/> that returned
/// true, a pulled cable makes <see cref="IsConnected"/> false, and putting it back makes it true again on its own, once
/// the link is up and (with DHCP) the network has given the address again, without a new <see cref="O:ChipSharp.Hardware.Ethernet.Connect"/>.
/// <see cref="Disconnect"/> ends that.
/// </para>
/// <para>
/// With Wifi in the same program both may be connected at once; <see cref="Net"/> then goes over the interface ESP-IDF
/// prefers, Wi-Fi (esp_netif's route priority, ESP-IDF v6.1.1's esp_netif_defaults.h: the station 100, Ethernet 50),
/// and over Ethernet while Wi-Fi is not connected. On the Olimex ESP32-POE, whose ESP32 makes the Ethernet's clock,
/// <c>chipsharp check</c> refuses Ethernet beside Wifi or Bluetooth LE: Espressif's errata says that clock is then
/// unstable.
/// </para>
/// <para>
/// These methods run in a program built with ChipSharp. On .NET itself they throw
/// <see cref="PlatformNotSupportedException"/>.
/// </para>
/// </remarks>
public static class Ethernet
{
    /// <summary>
    /// Starts the Ethernet port and waits until the cable's link is up and the network's DHCP server has given an
    /// address, at most <paramref name="timeoutMilliseconds"/> (30 seconds unless the call says). True once it has one:
    /// <see cref="IsConnected"/>, and <see cref="Address"/> is it. False when the time ran out first (no cable, nothing
    /// at its other end, no DHCP server), and then it is not connected: it stops trying. It does not throw for that; a
    /// program that wants to try again calls it again. A Connect while connected leaves first.
    /// </summary>
    /// <remarks>
    /// A timeout of 0 or less stops the program with an <see cref="ArgumentOutOfRangeException"/>'s message. The first
    /// Connect powers the PHY and starts it, inside its time. It waits, so an interrupt handler never calls it.
    /// </remarks>
    public static bool Connect(int timeoutMilliseconds = 30_000) => throw ChipOnly.Method("Ethernet.Connect");

    /// <summary>
    /// Starts the Ethernet port with a fixed address, one that the router does not give out to others: with the
    /// network's <paramref name="subnetMask"/> (255.255.255.0 at most homes), its <paramref name="gateway"/> (the router,
    /// for everything outside the network) and its <paramref name="nameServer"/> (often the router too;
    /// <see cref="IpAddress.None"/> when no name is ever looked up). Waits until the cable's link is up, at most
    /// <paramref name="timeoutMilliseconds"/> (10 seconds unless the call says); true then, false when the time ran out
    /// first (and then it is not connected). A W5500's <c>UseAddress</c> takes the same arguments in the same order.
    /// </summary>
    /// <remarks>
    /// An address of 0.0.0.0, or a timeout of 0 or less, stops the program with an <see cref="ArgumentException"/>'s
    /// message. It waits, so an interrupt handler never calls it.
    /// </remarks>
    public static bool Connect(IpAddress address, IpAddress subnetMask, IpAddress gateway, IpAddress nameServer = default,
        int timeoutMilliseconds = 10_000) => throw ChipOnly.Method("Ethernet.Connect");

    /// <summary>
    /// True from a <see cref="O:ChipSharp.Hardware.Ethernet.Connect"/> that returned true while the cable's link is up and the address is held, until
    /// <see cref="Disconnect"/>. A pulled cable makes it false, and the cable back makes it true again by itself (unlike
    /// <see cref="Wifi.IsConnected"/>): with DHCP once the network has given the address again.
    /// </summary>
    public static bool IsConnected => throw ChipOnly.Method("Ethernet.IsConnected");

    /// <summary>
    /// The board's address, e.g. 192.168.1.42 (<c>Console.WriteLine(Ethernet.Address)</c> prints it so, with no heap);
    /// <see cref="IpAddress.None"/>, 0.0.0.0, while not <see cref="IsConnected"/>.
    /// </summary>
    public static IpAddress Address => throw ChipOnly.Method("Ethernet.Address");

    /// <summary>
    /// Stops the Ethernet port: not <see cref="IsConnected"/> and no <see cref="Address"/> until the next
    /// <see cref="O:ChipSharp.Hardware.Ethernet.Connect"/>, even when the cable stays; nothing when not started. It waits, so an interrupt handler
    /// never calls it.
    /// </summary>
    public static void Disconnect() => throw ChipOnly.Method("Ethernet.Disconnect");
}
