namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.Can"/>: the runtime's functions (on the ESP32s, espressif_twai.c or
/// esp32c5_twai.c; on the STM32s, stm32f103_can.c and stm32h743_can.c), which check the bus, the pins, the bitrate, the
/// id and the length themselves. A frame goes to the runtime as its id, its kind and remote bits (flags: 1 extended, 2
/// remote), its data's first byte and its length; one comes back as its data, written into the frame's own bytes, and one
/// long: -1 for none, else the id (bits 0-28), extended (bit 29), remote (bit 30) and the length (bits 32-35).
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.Can))]
internal static class Can
{
    private const int ExtendedFlag = 1;
    private const int RemoteFlag = 2;
    private const long ExtendedBit = 1L << 29;
    private const long RemoteBit = 1L << 30;

    public static void Open(int bus, int tx, int rx, int bitrate) =>
        ChipRuntime.CanOpen(bus, tx, rx, bitrate, (int)CanMode.Normal);

    public static void Open(int bus, int tx, int rx, int bitrate, CanMode mode) =>
        ChipRuntime.CanOpen(bus, tx, rx, bitrate, (int)mode);

    public static bool Send(int bus, in CanFrame frame) =>
        ChipRuntime.CanSend(bus, frame.Id, (frame.Extended ? ExtendedFlag : 0) | (frame.Remote ? RemoteFlag : 0),
            in frame.Data[0], frame.Length);

    public static bool Send(int bus, int id, ReadOnlySpan<byte> data) => SendData(bus, id, 0, data);

    public static bool SendExtended(int bus, int id, ReadOnlySpan<byte> data) => SendData(bus, id, ExtendedFlag, data);

    public static bool Receive(int bus, out CanFrame frame)
    {
        frame = default;
        var header = ChipRuntime.CanReceive(bus, ref frame.Data[0], CanFrame.DataBytes);
        if (header < 0)
        {
            return false;
        }

        frame.Id = (int)(header & CanFrame.MaxExtendedId);
        frame.Extended = (header & ExtendedBit) != 0;
        frame.Remote = (header & RemoteBit) != 0;
        frame.Length = (int)(header >> 32);
        return true;
    }

    public static int Available(int bus) => ChipRuntime.CanAvailable(bus);

    public static void Filter(int bus, int filter, int id, int mask) => ChipRuntime.CanFilter(bus, filter, id, mask, false);

    public static void FilterExtended(int bus, int filter, int id, int mask) =>
        ChipRuntime.CanFilter(bus, filter, id, mask, true);

    public static void AcceptAll(int bus) => ChipRuntime.CanAcceptAll(bus);

    public static CanState State(int bus) => (CanState)ChipRuntime.CanState(bus);

    public static int TransmitErrors(int bus) => ChipRuntime.CanTransmitErrors(bus);

    public static int ReceiveErrors(int bus) => ChipRuntime.CanReceiveErrors(bus);

    public static int Lost(int bus) => ChipRuntime.CanLost(bus);

    public static void Recover(int bus) => ChipRuntime.CanRecover(bus);

    public static void Close(int bus) => ChipRuntime.CanClose(bus);

    /// <summary>A data frame of <paramref name="data"/>'s bytes (an empty span as a local's byte and 0).</summary>
    private static bool SendData(int bus, int id, int flags, ReadOnlySpan<byte> data)
    {
        byte none = 0;
        return data.IsEmpty
            ? ChipRuntime.CanSend(bus, id, flags, in none, 0)
            : ChipRuntime.CanSend(bus, id, flags, in data[0], data.Length);
    }
}

/// <summary><see cref="ChipSharp.Hardware.CanMode"/>, with its values, handed to the runtime as its number.</summary>
[Substitute(typeof(ChipSharp.Hardware.CanMode))]
internal enum CanMode
{
    Normal = 0,
    Loopback = 1,
    ListenOnly = 2,
}

/// <summary><see cref="ChipSharp.Hardware.CanState"/>, with its values, as the runtime gives its number.</summary>
[Substitute(typeof(ChipSharp.Hardware.CanState))]
internal enum CanState
{
    Active = 0,
    Warning = 1,
    Passive = 2,
    BusOff = 3,
}

/// <summary>
/// <see cref="ChipSharp.Hardware.CanFrame"/>: the same fields in the same order (the id, its kind, remote, the length, 8
/// data bytes), and its constructor.
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.CanFrame))]
internal struct CanFrame
{
    /// <summary>How many data bytes a frame holds: Data's 8.</summary>
    public const int DataBytes = 8;

    public const int MaxStandardId = 2047;

    public const int MaxExtendedId = 536_870_911;

    public int Id;

    public bool Extended;

    public bool Remote;

    public int Length;

    public Bytes8 Data;

    public CanFrame(int id, ReadOnlySpan<byte> data)
    {
        Id = id;
        Length = data.Length;
        for (var i = 0; i < data.Length && i < DataBytes; i++)
        {
            Data[i] = data[i];
        }
    }
}
