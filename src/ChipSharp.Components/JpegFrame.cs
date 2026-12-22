namespace ChipSharp.Components;

/// <summary>What <see cref="JpegFrame.Check"/> makes of the bytes a camera sent.</summary>
public enum JpegState
{
    /// <summary>A JPEG picture from its start to its end.</summary>
    Whole = 0,

    /// <summary>The start of one, with nothing wrong in it, but its end is missing.</summary>
    Cut = 1,

    /// <summary>No JPEG picture: it does not start as one, or has something no JPEG has.</summary>
    Damaged = 2,
}

/// <summary>
/// Finds the end of a JPEG picture in a camera's frame, which is longer: the picture has no fixed size, and the camera
/// fills up what is left. It reads the picture's structure, not its colours.
/// </summary>
/// <remarks>
/// <para>
/// The structure is that of ITU-T T.81 (09/92), "Digital compression and coding of continuous-tone still images", Annex B.
/// A marker is 0xFF and a byte that is neither 0 nor 0xFF, with any number of 0xFF before it (B.1.1.2). A picture starts
/// with SOI and ends with EOI; between them come segments, each a marker and a length of two bytes that counts itself
/// (B.1.1.4), one of them the frame's header (SOF), and the last the scan's (SOS), after which the coded picture follows. In
/// that, a 0xFF is followed by 0 (B.1.1.5), or by a restart marker (RST0 to RST7), or it begins EOI. Anything else there is a
/// sign of bytes lost or changed.
/// </para>
/// <para>
/// One scan is taken, as a camera makes: a progressive picture, or one with a table between two scans, counts as damaged.
/// It cannot see every damage: bytes changed inside the coded picture are often still a picture's.
/// </para>
/// </remarks>
public static class JpegFrame
{
    private const byte Marker = 0xFF;
    private const byte StartOfImage = 0xD8;
    private const byte EndOfImage = 0xD9;
    private const byte StartOfScan = 0xDA;

    /// <summary>
    /// Whether <paramref name="frame"/> starts with a whole JPEG picture; <paramref name="length"/> is then its bytes, its
    /// end marker's among them, and otherwise 0.
    /// </summary>
    public static JpegState Check(ReadOnlySpan<byte> frame, out int length)
    {
        length = 0;
        if (frame.Length < 2 || frame[0] != Marker || frame[1] != StartOfImage)
        {
            return JpegState.Damaged;
        }

        // the segments, up to the scan's
        var at = 2;
        var header = false;
        byte code;
        do
        {
            if (at >= frame.Length)
            {
                return JpegState.Cut;
            }

            if (frame[at] != Marker)
            {
                return JpegState.Damaged;
            }

            while (at < frame.Length && frame[at] == Marker)
            {
                at++;
            }

            if (at >= frame.Length)
            {
                return JpegState.Cut;
            }

            code = frame[at];
            if (StandsAlone(code))
            {
                return JpegState.Damaged;
            }

            if (at + 2 >= frame.Length)
            {
                return JpegState.Cut;
            }

            var size = frame[at + 1] << 8 | frame[at + 2];
            if (size < 2)
            {
                return JpegState.Damaged;
            }

            header |= IsFrameHeader(code);
            at += 1 + size;
        }
        while (code != StartOfScan);

        if (!header)
        {
            return JpegState.Damaged;
        }

        // the coded picture, up to the end marker
        var start = at;
        while (at + 1 < frame.Length)
        {
            if (frame[at] != Marker)
            {
                at++;
                continue;
            }

            var next = frame[at + 1];
            if (next == EndOfImage)
            {
                if (at == start)
                {
                    return JpegState.Damaged;
                }

                length = at + 2;
                return JpegState.Whole;
            }

            if (next == Marker)
            {
                at++;       // a fill byte before a marker
            }
            else if (next == 0 || next is >= 0xD0 and <= 0xD7)
            {
                at += 2;    // a 0xFF of the picture's own, or a restart marker
            }
            else
            {
                return JpegState.Damaged;
            }
        }

        return JpegState.Cut;
    }

    /// <summary>True for a code with no segment of its own (T.81, table B.1): no marker at all (0), TEM, RST0-7, SOI, EOI.</summary>
    private static bool StandsAlone(byte code) => code is 0 or 1 or >= 0xD0 and <= EndOfImage;

    /// <summary>True for a start of frame, SOF0 to SOF15 but for DHT, JPG and DAC, whose codes lie between (T.81, table B.1).</summary>
    private static bool IsFrameHeader(byte code) => code is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC);
}
