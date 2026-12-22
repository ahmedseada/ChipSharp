using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A datagram that is read and one that is written, byte by byte, where they are: in a network chip's own memory, so that a
/// DNS or DHCP message takes no buffer of the program's. <see cref="DnsMessage"/> and <see cref="DhcpMessage"/> are written
/// over it, so they do for any network part whose address and names ChipSharp must find itself.
/// </summary>
internal interface INetMessage
{
    /// <summary>The bytes of the datagram that came.</summary>
    ushort Length { get; }

    /// <summary>
    /// Its byte at <paramref name="offset"/>, 0 to 255; -1 for one outside it. Also -1 once a message has been asked for
    /// more bytes than any honest one needs, so that reading one always ends soon.
    /// </summary>
    short At(ushort offset);

    /// <summary>The bytes written so far of the datagram that goes out.</summary>
    ushort Written { get; }

    /// <summary>Its next byte.</summary>
    void Put(byte value);
}

/// <summary>Numbers of a message, the most significant byte first. One that is not all there reads as something: hold its place to the length first.</summary>
internal static class NetMessage
{
    public static ushort At16<TMessage>(ref TMessage message, ushort offset) where TMessage : struct, INetMessage =>
        (ushort)(message.At(offset) << 8 | (byte)message.At((ushort)(offset + 1)));

    public static uint At32<TMessage>(ref TMessage message, ushort offset) where TMessage : struct, INetMessage =>
        (uint)At16(ref message, offset) << 16 | At16(ref message, (ushort)(offset + 2));

    public static void Put16<TMessage>(ref TMessage message, ushort value) where TMessage : struct, INetMessage
    {
        message.Put((byte)(value >> 8));
        message.Put((byte)value);
    }

    public static void Put32<TMessage>(ref TMessage message, uint value) where TMessage : struct, INetMessage
    {
        Put16(ref message, (ushort)(value >> 16));
        Put16(ref message, (ushort)value);
    }
}
