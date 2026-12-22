namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.WifiAccessPoint"/>: Start checks its arguments as every target does
/// (the name 1 to 32 bytes of UTF-8, the password none or 8 to 63 bytes, the channel 1 to 13, 1 to 15 stations) and hands
/// the name and password to the runtime (<see cref="ChipRuntime"/>) as UTF-8 in spans on the stack, so nothing
/// allocates; the address arrives as its uint. The runtime's side is the PC's ("wifiAccessPoint": true in host.json:
/// src/ChipSharp.Runtime.Windows/chipsharp_access_point_windows.c, a stand-in) and ESP-IDF's on the ESP32-S3 and the
/// ESP32 (src/ChipSharp.Runtime.EspIdf/espidf_access_point.c).
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.WifiAccessPoint))]
internal static class WifiAccessPoint
{
    /// <summary>The most bytes a network's name (its SSID) has.</summary>
    private const int NameBytes = 32;

    /// <summary>The most bytes a password has: WPA2's passphrase, 8 to 63 ASCII characters.</summary>
    private const int PasswordBytes = 63;

    public static bool Start(string network, string password, int channel, int maxStations)
    {
        if (network is null)
        {
            Runtime.Throw("System.ArgumentNullException", "Value cannot be null.", "network");
        }

        if (password is null)
        {
            Runtime.Throw("System.ArgumentNullException", "Value cannot be null.", "password");
        }

        Span<byte> name = stackalloc byte[NameBytes];
        var nameCount = Utf8Text.Encode(network, name);
        if (nameCount <= 0)
        {
            Runtime.Throw("System.ArgumentException", "An access point's network name has 1 to 32 bytes of UTF-8.",
                "network");
        }

        Span<byte> key = stackalloc byte[PasswordBytes];
        var keyCount = Utf8Text.Encode(password, key);
        if (keyCount < 0 || (keyCount > 0 && keyCount < 8))
        {
            Runtime.Throw("System.ArgumentException", "An access point's password is \"\" for an open network, or 8 to 63 " +
                "characters (WPA2's passphrase).", "password");
        }

        if (channel < 1 || channel > 13)
        {
            Runtime.ThrowValue("An access point's channel is 1 to 13.", "channel", channel);
        }

        if (maxStations < 1 || maxStations > 15)
        {
            Runtime.ThrowValue("An access point takes 1 to 15 stations at a time.", "maxStations", maxStations);
        }

        return ChipRuntime.AccessPointStart(in name[0], nameCount, in key[0], keyCount, channel, maxStations);
    }

    public static void Stop() => ChipRuntime.AccessPointStop();

    public static bool IsStarted => ChipRuntime.AccessPointStarted();

    public static IpAddress Address => new(ChipRuntime.AccessPointAddress());

    public static int Stations => ChipRuntime.AccessPointStations();
}
