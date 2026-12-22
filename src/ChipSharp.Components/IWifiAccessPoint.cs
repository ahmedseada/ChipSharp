using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Wi-Fi part as an access point, as code over it reaches it: <see cref="WifiAccessPoint"/>'s five members, signature
/// for signature, so that the same code runs over the chip's own radio (<see cref="WifiRadio"/>) or, later, over another
/// part. Code that takes it as a type argument (<c>where TRadio : struct, IWifiAccessPoint</c>) is compiled for the
/// struct it gets, which ChipSharp calls directly, with no heap and no boxing.
/// <code>
/// static bool Serve&lt;TRadio&gt;(TRadio radio) where TRadio : struct, IWifiAccessPoint
/// {
///     if (!radio.Start("ChipSharp", "password123"))
///     {
///         return false;
///     }
///
///     Console.WriteLine(radio.Address);         // 192.168.4.1
///     return true;
/// }
///
/// Serve(new WifiRadio());                       // the chip's own radio
/// </code>
/// </summary>
/// <remarks>
/// Each member does what <see cref="WifiAccessPoint"/>'s member of the same name does; see there. To come, behind this
/// interface: an ESP-AT modem's access point (its AT+CWSAP), in a later round (docs/hardware/wifi-access-point.md).
/// </remarks>
public interface IWifiAccessPoint
{
    /// <summary>
    /// Starts the access point <paramref name="network"/> (<see cref="WifiAccessPoint.Start"/>): true once it is up.
    /// </summary>
    bool Start(string network, string password, int channel = 1, int maxStations = 4);

    /// <summary>Stops the access point; nothing when it is not started (<see cref="WifiAccessPoint.Stop"/>).</summary>
    void Stop();

    /// <summary>True from a <see cref="Start"/> that returned true until <see cref="Stop"/> (<see cref="WifiAccessPoint.IsStarted"/>).</summary>
    bool IsStarted { get; }

    /// <summary>The access point's own address; <see cref="IpAddress.None"/> when not started (<see cref="WifiAccessPoint.Address"/>).</summary>
    IpAddress Address { get; }

    /// <summary>How many stations have joined it now (<see cref="WifiAccessPoint.Stations"/>).</summary>
    int Stations { get; }
}
