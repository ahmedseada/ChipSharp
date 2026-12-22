using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Wi-Fi part as code over it reaches it: <see cref="Wifi"/>'s four members, signature for signature, so that the
/// same code runs over the chip's own radio (<see cref="WifiRadio"/>), over an ESP-AT modem on any serial port
/// (<see cref="EspAtCore{TPort}"/>), or, later, over another part. Code that takes it as a type argument
/// (<c>where TWifi : struct, IWifi</c>) is compiled for the struct it gets, which ChipSharp calls directly, with no heap
/// and no boxing; a test on .NET gives the same code a fake instead.
/// <code>
/// static bool Join&lt;TWifi&gt;(ref TWifi wifi) where TWifi : struct, IWifi
/// {
///     if (!wifi.Connect("MyNetwork", "password"))
///     {
///         return false;
///     }
///
///     Console.WriteLine(wifi.Address);        // 192.168.1.42
///     return true;
/// }
///
/// var radio = new WifiRadio();                // the chip's own radio
/// Join(ref radio);
///
/// var modem = new EspAtCore&lt;UartPort&gt;(new UartPort(1));   // an ESP-AT modem on UART1
/// if (modem.Open())
/// {
///     Join(ref modem);
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// Each member does what <see cref="Wifi"/>'s member of the same name does; see there. Pass the part by <c>ref</c>
/// when it keeps state (<see cref="EspAtCore{TPort}"/> does: its connection and the modem's replies), so that the code
/// works on the caller's part and not on a copy of it; <see cref="WifiRadio"/> keeps none.
/// </para>
/// <para>
/// To come, behind this interface: the Pico W's CYW43439 (on SPI beside the RP2040), and the chip's own radio on the
/// chips whose Wi-Fi comes after the ESP32-S3's (docs/hardware/wifi.md).
/// </para>
/// </remarks>
public interface IWifi
{
    /// <summary>
    /// Joins <paramref name="network"/> and waits for an address, at most <paramref name="timeoutMilliseconds"/>
    /// (<see cref="Wifi.Connect"/>): true once it has one.
    /// </summary>
    bool Connect(string network, string password, int timeoutMilliseconds = 30_000);

    /// <summary>True from a <see cref="Connect"/> that returned true until <see cref="Disconnect"/> or a lost connection (<see cref="Wifi.IsConnected"/>).</summary>
    bool IsConnected { get; }

    /// <summary>The address the network gave; <see cref="IpAddress.None"/> while not connected (<see cref="Wifi.Address"/>).</summary>
    IpAddress Address { get; }

    /// <summary>Leaves the network; nothing when not connected (<see cref="Wifi.Disconnect"/>).</summary>
    void Disconnect();
}

/// <summary>
/// The chip's own Wi-Fi radio as an <see cref="IWifi"/>: each member is <see cref="Wifi"/>'s. <c>new WifiRadio()</c>
/// wherever code takes a <c>TWifi : struct, IWifi</c>; and as an <see cref="IWifiAccessPoint"/>, whose members are
/// <see cref="WifiAccessPoint"/>'s, wherever code takes a <c>TRadio : struct, IWifiAccessPoint</c>.
/// </summary>
/// <remarks>
/// A readonly struct with no fields: the chip has one radio, <see cref="Wifi"/>'s, and the struct only reaches it. Where
/// <see cref="Wifi"/> runs, it runs (the PC, as the PC's own connection; an ESP32-S3 board, whose program is then built
/// with ESP-IDF), and <c>chipsharp check</c> refuses it where it refuses <see cref="Wifi"/> (docs/hardware/wifi.md); its
/// access point's members where it refuses <see cref="WifiAccessPoint"/>. They are written as the interface's own
/// (<c>IWifiAccessPoint.Start</c>, ...), so that <see cref="Address"/> stays the station's and <c>radio.Stop()</c> is
/// not mistaken for leaving the network: code reaches them through the interface. On .NET itself its members reach
/// ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </remarks>
public readonly struct WifiRadio : IWifi, IWifiAccessPoint
{
    /// <inheritdoc/>
    public bool Connect(string network, string password, int timeoutMilliseconds = 30_000) =>
        Wifi.Connect(network, password, timeoutMilliseconds);

    /// <inheritdoc/>
    public bool IsConnected => Wifi.IsConnected;

    /// <inheritdoc/>
    public IpAddress Address => Wifi.Address;

    /// <inheritdoc/>
    public void Disconnect() => Wifi.Disconnect();

    /// <inheritdoc/>
    bool IWifiAccessPoint.Start(string network, string password, int channel, int maxStations) =>
        WifiAccessPoint.Start(network, password, channel, maxStations);

    /// <inheritdoc/>
    void IWifiAccessPoint.Stop() => WifiAccessPoint.Stop();

    /// <inheritdoc/>
    bool IWifiAccessPoint.IsStarted => WifiAccessPoint.IsStarted;

    /// <inheritdoc/>
    IpAddress IWifiAccessPoint.Address => WifiAccessPoint.Address;

    /// <inheritdoc/>
    int IWifiAccessPoint.Stations => WifiAccessPoint.Stations;
}
