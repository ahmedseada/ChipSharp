namespace ChipSharp.Components;

/// <summary>
/// The records of an NDEF message, what an NFC tag carries for phones: a link, a text, or something else, one after
/// another. <see cref="Pn532.ReadNdef"/> reads the message into a span; <see cref="Next"/> goes through it, in place:
/// <code>
/// var at = 0;
/// while (Ndef.Next(message[..length], ref at, out var record))
/// {
///     if (record.Kind == NdefKind.Uri) Console.Write(Ndef.UriPrefix(record.UriCode) ?? "?");   // https://
///     for (var i = 0; i &lt; record.Length; i++) Console.Write((char)message[record.Start + i]);
///     Console.WriteLine();
/// }
/// </code>
/// </summary>
/// <remarks>
/// The layout as the NFC Forum's "NFC Data Exchange Format (NDEF)" 1.0 has it (section 3.2): a byte of flags (bit 6 the
/// last record, bit 5 a part of a longer one, bit 4 a payload length of one byte instead of four, bit 3 an id, bits 2
/// to 0 what kind of type follows), the type's length, the payload's, the id's, then the type, the id and the payload.
/// A text ("T") begins with a byte whose bits 5 to 0 are the length of its language's name and whose bit 7 says UTF-16
/// ("Text Record Type Definition" 1.0, 3.2.1); a link ("U") with a code for how it starts ("URI Record Type Definition"
/// 1.0, table 3). Every length comes from a tag that anybody may have written: each is checked against the message, and
/// one that does not fit ends it. A text or a link is a stranger's: show it, do not follow it. Plain C# over spans:
/// nothing allocates, and it runs on .NET as on a chip.
/// </remarks>
public static class Ndef
{
    /// <summary>
    /// The record at <paramref name="at"/> of <paramref name="message"/>, and <paramref name="at"/> moved to the one
    /// after it. True when there is one; false at the end, and when its lengths do not fit the message. Start with 0.
    /// </summary>
    public static bool Next(ReadOnlySpan<byte> message, ref int at, out NdefRecord record)
    {
        record = default;
        var next = at;
        at = message.Length;                    // whatever is wrong ends the message
        if (next < 0 || message.Length - next < 3)
        {
            return false;
        }

        int flags = message[next];
        int typeLength = message[next + 1];
        next += 2;
        uint length;
        if ((flags & 0x10) != 0)
        {
            length = message[next++];
        }
        else
        {
            if (message.Length - next < 4)
            {
                return false;
            }

            length = (uint)message[next] << 24 | (uint)message[next + 1] << 16 | (uint)message[next + 2] << 8 | message[next + 3];
            next += 4;
        }

        var idLength = 0;
        if ((flags & 0x08) != 0)
        {
            if (next >= message.Length)
            {
                return false;
            }

            idLength = message[next++];
        }

        var left = message.Length - next - typeLength - idLength;
        if (left < 0 || length > (uint)left)
        {
            return false;
        }

        // a well-known type of one letter, whole in this record: a text or a link
        var letter = (flags & 0x27) == 0x01 && typeLength == 1 ? message[next] : 0;
        var start = next + typeLength + idLength;
        var size = (int)length;
        at = (flags & 0x40) != 0 ? message.Length : start + size;
        if (letter == 'U' && size > 0)
        {
            record = new NdefRecord(NdefKind.Uri, start + 1, size - 1, message[start]);
        }
        else if (letter == 'T' && size > 0 && (message[start] & 0x80) == 0 && (message[start] & 0x3F) < size)
        {
            var skip = 1 + (message[start] & 0x3F);
            record = new NdefRecord(NdefKind.Text, start + skip, size - skip, 0);
        }
        else
        {
            record = new NdefRecord(NdefKind.Other, start, size, 0);
        }

        return true;
    }

    /// <summary>
    /// What a link's <see cref="NdefRecord.UriCode"/> stands for, before the rest of it: "" for 0, "http://www.",
    /// "https://www.", "http://", "https://", "tel:" and "mailto:" for 1 to 6; null for the others, which are rare.
    /// </summary>
    public static string? UriPrefix(int code) => code switch
    {
        0 => "",
        1 => "http://www.",
        2 => "https://www.",
        3 => "http://",
        4 => "https://",
        5 => "tel:",
        6 => "mailto:",
        _ => null,
    };
}

/// <summary>What a record of an NDEF message holds (<see cref="Ndef.Next"/>).</summary>
public enum NdefKind
{
    /// <summary>Something else: a business card, an app's name, a text in UTF-16, a part of a longer record.</summary>
    Other = 0,

    /// <summary>A text, in UTF-8.</summary>
    Text = 1,

    /// <summary>A link: <see cref="Ndef.UriPrefix"/> of its code, then the rest.</summary>
    Uri = 2,
}

/// <summary>A record of an NDEF message: where its bytes are in it (<see cref="Ndef.Next"/>). A readonly struct, no heap.</summary>
public readonly struct NdefRecord
{
    private readonly int _start;
    private readonly int _length;
    private readonly byte _kind;
    private readonly byte _uriCode;

    internal NdefRecord(NdefKind kind, int start, int length, int uriCode)
    {
        _kind = (byte)kind;
        _start = start;
        _length = length;
        _uriCode = (byte)uriCode;
    }

    /// <summary>What it holds.</summary>
    public NdefKind Kind => (NdefKind)_kind;

    /// <summary>Where in the message its text, the rest of its link, or its payload starts.</summary>
    public int Start => _start;

    /// <summary>How many bytes that is.</summary>
    public int Length => _length;

    /// <summary>A link's code for how it starts (<see cref="Ndef.UriPrefix"/>); 0 for the others.</summary>
    public int UriCode => _uriCode;
}
