namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.EspNow"/>: each member checks its arguments as every target does (a
/// channel of 0 to 13, a message of 1 to 250 bytes, a timeout above 0) and hands them to the runtime
/// (<see cref="ChipRuntime"/>), a MAC address as two numbers, its first two bytes and its last four, so that the contract
/// has no pointer to one; the sender of a message received is read after it the same way. The runtime's side is the PC's
/// ("espNow": true in host.json: src/ChipSharp.Runtime.Windows/chipsharp_espnow_windows.c, a stand-in with scripted
/// peers) and ESP-IDF's on the ESP32-S3 and the ESP32 (src/ChipSharp.Runtime.EspIdf/espidf_espnow.c).
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.EspNow))]
internal static class EspNow
{
    /// <summary>The most bytes a message has: ESP-IDF's ESP_NOW_MAX_DATA_LEN (esp_now.h, ESP-NOW version 1.0).</summary>
    private const int DataBytes = 250;

    public static bool Start(int channel)
    {
        if (channel < 0 || channel > 13)
        {
            Runtime.ThrowValue("An ESP-NOW channel is 1 to 13, or 0 for the station's.", "channel", channel);
        }

        return ChipRuntime.EspNowStart(channel);
    }

    public static void Stop() => ChipRuntime.EspNowStop();

    public static bool Send(MacAddress peer, ReadOnlySpan<byte> data, int timeoutMilliseconds)
    {
        if (data.IsEmpty || data.Length > DataBytes)
        {
            Runtime.Throw("System.ArgumentException", "An ESP-NOW message has 1 to 250 bytes.", "data");
        }

        if (timeoutMilliseconds <= 0)
        {
            Runtime.ThrowValue("The time EspNow.Send waits for the peer's acknowledgement must be above 0 milliseconds.",
                "timeoutMilliseconds", timeoutMilliseconds);
        }

        return ChipRuntime.EspNowSend(peer.High, peer.Low, in data[0], data.Length, timeoutMilliseconds);
    }

    public static int Receive(Span<byte> buffer, out MacAddress from)
    {
        int count;
        if (buffer.IsEmpty)
        {
            byte none = 0;
            count = ChipRuntime.EspNowReceive(ref none, 0);
        }
        else
        {
            count = ChipRuntime.EspNowReceive(ref buffer[0], buffer.Length);
        }

        from = count > 0 ? new MacAddress(ChipRuntime.EspNowSenderHigh(), ChipRuntime.EspNowSenderLow()) : default;
        return count;
    }

    public static int Available => ChipRuntime.EspNowAvailable();

    public static MacAddress Address => new(ChipRuntime.EspNowAddressHigh(), ChipRuntime.EspNowAddressLow());
}
