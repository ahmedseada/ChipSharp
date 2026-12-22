namespace ChipSharp.Components;

/// <summary>Which bytes a LIN frame's checksum covers.</summary>
public enum LinChecksum
{
    /// <summary>The data bytes and the protected identifier: LIN 2.x.</summary>
    Enhanced = 0,

    /// <summary>The data bytes only: LIN 1.x, and the diagnostic frames 60 and 61 of every version.</summary>
    Classic = 1,
}

/// <summary>How a LIN frame went, as <see cref="LinCommander"/> and <see cref="LinResponder"/> say it.</summary>
public enum LinStatus
{
    /// <summary>Nothing went wrong.</summary>
    Ok = 0,

    /// <summary>
    /// Nothing was sent: the identifier is not 0 to 61, there are not 1 to 8 data bytes, or a responder's
    /// <see cref="LinResponder.Respond"/> did not follow a header.
    /// </summary>
    Refused = 1,

    /// <summary>The header went out, and no responder answered.</summary>
    NoResponse = 2,

    /// <summary>A response began and did not reach its last byte.</summary>
    Incomplete = 3,

    /// <summary>The response's checksum is wrong: its data is not given.</summary>
    BadChecksum = 4,

    /// <summary>More bytes came than the frame has: the two ends do not agree on its length.</summary>
    TooLong = 5,

    /// <summary>
    /// What came back on the bus is not what was sent: another node sent at the same time, or something disturbs the bus.
    /// The rest was not sent.
    /// </summary>
    Disturbed = 6,

    /// <summary>
    /// Nothing at all came back on the bus, not even what was sent: the transceiver has no supply or is asleep, the bus is
    /// held low, or RX is not wired.
    /// </summary>
    Silent = 7,

    /// <summary>A break came, and no sync byte after it: another speed, or noise.</summary>
    BadSync = 8,

    /// <summary>A header's identifier came with wrong parity bits: it is ignored.</summary>
    BadParity = 9,

    /// <summary>
    /// The program answered a header too late: the response could have run into the next frame, so it was not sent.
    /// </summary>
    Late = 10,
}

/// <summary>
/// LIN's numbers and sums, for <see cref="LinCommander"/> and <see cref="LinResponder"/>: the usual speed, the diagnostic
/// identifiers, the parity bits and the checksums.
/// </summary>
/// <remarks>
/// All of it from the LIN Specification Package, revision 2.2A (LIN Consortium, December 31, 2010; read in the copy at
/// https://community.nxp.com/pwmxy87654/attachments/pwmxy87654/16-bit/18786/3/LIN_Specification_Package_2.2A.pdf;
/// ISO 17987, which followed it, is sold and was not read). The commander is that document's master node, a responder
/// its slave node: ISO 17987's newer words.
/// </remarks>
public static class Lin
{
    /// <summary>The speed most LIN buses run at, in bits per second: 19200. The specification has 1000 to 20000 (6.3).</summary>
    public const int Baud = 19_200;

    /// <summary>The data bytes a frame has at most (2.3.1.4).</summary>
    public const int MaxData = 8;

    /// <summary>The diagnostic frame the commander sends, 8 data bytes with the classic checksum: 60 (2.3.1.3).</summary>
    public const int CommanderRequest = 60;

    /// <summary>The diagnostic frame a responder answers with, 8 data bytes with the classic checksum: 61 (2.3.1.3).</summary>
    public const int ResponderResponse = 61;

    // the sync byte, whose bits alternate (2.3.1.2)
    internal const byte Sync = 0x55;

    /// <summary>
    /// The byte that goes on the bus for the identifier <paramref name="id"/> (0 to 63): the identifier in its low six
    /// bits, two parity bits above them (2.3.1.3). For 0 it is 128, for 60 it is 60.
    /// </summary>
    public static byte ProtectedIdentifier(int id)
    {
        // P0 = ID0 ^ ID1 ^ ID2 ^ ID4; P1 = not (ID1 ^ ID3 ^ ID4 ^ ID5)
        var p0 = id ^ (id >> 1) ^ (id >> 2) ^ (id >> 4);
        var p1 = ~((id >> 1) ^ (id >> 3) ^ (id >> 4) ^ (id >> 5));
        return (byte)((id & 0x3F) | ((p0 & 1) << 6) | ((p1 & 1) << 7));
    }

    /// <summary>The identifier in <paramref name="protectedIdentifier"/>, 0 to 63, or -1 when its parity bits are wrong.</summary>
    public static int Identifier(byte protectedIdentifier)
    {
        var id = protectedIdentifier & 0x3F;
        return ProtectedIdentifier(id) == protectedIdentifier ? id : -1;
    }

    /// <summary>
    /// The checksum of the frame <paramref name="id"/> with <paramref name="data"/>: the bytes added up, 255 taken off
    /// each time the sum passes 255, and the result's bits turned round (2.3.1.5). The identifiers from 60 on take the
    /// classic one whatever <paramref name="kind"/> says.
    /// </summary>
    public static byte Checksum(int id, LinChecksum kind, params ReadOnlySpan<byte> data)
    {
        var sum = kind == LinChecksum.Enhanced && id < CommanderRequest ? ProtectedIdentifier(id) : 0;
        for (var i = 0; i < data.Length; i++)
        {
            sum += data[i];
            if (sum > 255)
            {
                sum -= 255;
            }
        }

        return (byte)~sum;
    }

    // Whether there is a frame of this identifier and so many data bytes (62 and 63 are reserved, 2.3.1.3).
    internal static bool IsFrame(int id, int length) => (uint)id <= ResponderResponse && length is >= 1 and <= MaxData;

    // A bit's time in sixteenths of a microsecond, rounded up, which Microseconds takes.
    internal static ushort BitTime(int baud)
    {
        baud = Math.Clamp(baud, 1_000, 20_000);
        return (ushort)((16_000_000 + baud - 1) / baud);
    }

    // At least the time of so many bits, in microseconds.
    internal static int Microseconds(int bits, ushort bitTime) => ((bits * bitTime) >> 4) + 1;
}
