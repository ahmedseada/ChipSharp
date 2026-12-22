namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.Ethernet"/>: the Connects check their arguments as every target does
/// (the timeout above 0, a fixed address not 0.0.0.0) and hand them to the runtime (<see cref="ChipRuntime"/>: on an ESP32
/// board espidf_ethernet.c), the addresses as their uints, so nothing allocates; the address arrives as its uint.
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.Ethernet))]
internal static class Ethernet
{
    public static bool Connect(int timeoutMilliseconds)
    {
        if (timeoutMilliseconds <= 0)
        {
            Runtime.ThrowValue("The time Ethernet.Connect waits must be above 0 milliseconds.", "timeoutMilliseconds",
                timeoutMilliseconds);
        }

        return ChipRuntime.EthernetConnect(timeoutMilliseconds);
    }

    public static bool Connect(IpAddress address, IpAddress subnetMask, IpAddress gateway, IpAddress nameServer,
        int timeoutMilliseconds)
    {
        if (address.Value == 0)
        {
            Runtime.Throw("System.ArgumentException", "A fixed address is not 0.0.0.0: give the board's own address.", "address");
        }

        if (timeoutMilliseconds <= 0)
        {
            Runtime.ThrowValue("The time Ethernet.Connect waits must be above 0 milliseconds.", "timeoutMilliseconds",
                timeoutMilliseconds);
        }

        return ChipRuntime.EthernetUseAddress(address.Value, subnetMask.Value, gateway.Value, nameServer.Value,
            timeoutMilliseconds);
    }

    public static bool IsConnected => ChipRuntime.EthernetConnected();

    public static IpAddress Address => new(ChipRuntime.EthernetAddress());

    public static void Disconnect() => ChipRuntime.EthernetDisconnect();
}
