namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.Wifi"/>: Connect checks its arguments as every target does (the
/// name at most 32 bytes of UTF-8, the password at most 64, the timeout above 0) and hands both to the runtime
/// (<see cref="ChipRuntime"/>: on the PC chipsharp_wifi.c) as UTF-8 in spans on the stack, so nothing allocates; the
/// address arrives as its uint.
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.Wifi))]
internal static class Wifi
{
    /// <summary>The most bytes a network's name (its SSID) has.</summary>
    private const int NameBytes = 32;

    /// <summary>The most bytes a password has: WPA2's key as 64 hex digits (a passphrase has 8 to 63 characters).</summary>
    private const int PasswordBytes = 64;

    public static bool Connect(string network, string password, int timeoutMilliseconds)
    {
        if (network is null)
        {
            Runtime.Throw("System.ArgumentNullException", "Value cannot be null.", "network");
        }

        if (password is null)
        {
            Runtime.Throw("System.ArgumentNullException", "Value cannot be null.", "password");
        }

        if (timeoutMilliseconds <= 0)
        {
            Runtime.ThrowValue("The time Wifi.Connect waits must be above 0 milliseconds.", "timeoutMilliseconds",
                timeoutMilliseconds);
        }

        Span<byte> name = stackalloc byte[NameBytes];
        var nameCount = Utf8(network, name);
        if (nameCount < 0)
        {
            Runtime.Throw("System.ArgumentException", "A Wi-Fi network's name has at most 32 bytes of UTF-8.", "network");
        }

        Span<byte> key = stackalloc byte[PasswordBytes];
        var keyCount = Utf8(password, key);
        if (keyCount < 0)
        {
            Runtime.Throw("System.ArgumentException", "A Wi-Fi password has at most 64 bytes of UTF-8.", "password");
        }

        return ChipRuntime.WifiConnect(in name[0], nameCount, in key[0], keyCount, timeoutMilliseconds);
    }

    public static bool IsConnected => ChipRuntime.WifiConnected();

    public static IpAddress Address => new(ChipRuntime.WifiAddress());

    public static void Disconnect() => ChipRuntime.WifiDisconnect();

    /// <summary>
    /// <paramref name="text"/> in UTF-8 into <paramref name="bytes"/>, as .NET's Encoding.UTF8 writes it (a surrogate
    /// without its other half as U+FFFD): how many bytes it took, or -1 when they do not fit.
    /// </summary>
    private static int Utf8(string text, Span<byte> bytes)
    {
        var count = 0;
        for (var i = 0; i < text.Length; i++)
        {
            int c = text[i];
            if (c >= 0xD800 && c <= 0xDBFF && i + 1 < text.Length && text[i + 1] >= 0xDC00 && text[i + 1] <= 0xDFFF)
            {
                c = 0x10000 + ((c - 0xD800) << 10) + (text[i + 1] - 0xDC00);
                i++;
            }
            else if (c >= 0xD800 && c <= 0xDFFF)
            {
                c = 0xFFFD;
            }

            var size = c < 0x80 ? 1 : c < 0x800 ? 2 : c < 0x10000 ? 3 : 4;
            if (count + size > bytes.Length)
            {
                return -1;
            }

            if (size == 1)
            {
                bytes[count] = (byte)c;
            }
            else if (size == 2)
            {
                bytes[count] = (byte)(0xC0 | c >> 6);
                bytes[count + 1] = (byte)(0x80 | (c & 0x3F));
            }
            else if (size == 3)
            {
                bytes[count] = (byte)(0xE0 | c >> 12);
                bytes[count + 1] = (byte)(0x80 | (c >> 6 & 0x3F));
                bytes[count + 2] = (byte)(0x80 | (c & 0x3F));
            }
            else
            {
                bytes[count] = (byte)(0xF0 | c >> 18);
                bytes[count + 1] = (byte)(0x80 | (c >> 12 & 0x3F));
                bytes[count + 2] = (byte)(0x80 | (c >> 6 & 0x3F));
                bytes[count + 3] = (byte)(0x80 | (c & 0x3F));
            }

            count += size;
        }

        return count;
    }
}
