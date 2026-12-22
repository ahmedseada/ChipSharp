using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// DNS's messages (RFC 1035, section 4): the question for a name's IPv4 address, and the answer to it. What comes is
/// untrusted: nothing is copied out of it but four bytes, every length and pointer is held to the message, and no name is
/// followed for longer than one can be.
/// </summary>
/// <remarks>Places in a message are 16 bits, and 0 stands for none: a name is never in the header.</remarks>
internal static class DnsMessage
{
    private const byte HeaderBytes = 12;          // 4.1.1
    private const byte MostLabel = 63;            // 2.3.4: a label's bytes, and a name's in the form of a message
    private const byte MostName = 255;
    private const byte TypeA = 1;                 // 3.2.2
    private const byte TypeAlias = 5;             // CNAME
    private const byte ClassInternet = 1;         // 3.2.4
    private const byte NoSuchName = 3;            // 4.1.1, RCODE
    private const byte MostAliases = 8;           // one after another, in one answer

    /// <summary>
    /// Whether <paramref name="host"/> can be asked for: letters, digits, <c>-</c>, <c>_</c> and dots, 1 to 253 characters
    /// (<see cref="NetText.IsHost"/>), in labels of 1 to 63 between the dots; a dot may end it.
    /// </summary>
    public static bool IsName(string? host)
    {
        if (!NetText.IsHost(host))
        {
            return false;
        }

        byte label = 0;
        for (byte i = 0; i < host!.Length; i++)
        {
            if (host[i] != '.')
            {
                label++;
            }
            else if (label == 0)
            {
                return false;
            }
            else
            {
                label = 0;
            }

            if (label > MostLabel)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Writes the question: the header with recursion wanted, the name, type A, class IN.</summary>
    public static void Ask<TMessage>(ref TMessage message, ushort identifier, string host) where TMessage : struct, INetMessage
    {
        NetMessage.Put16(ref message, identifier);
        NetMessage.Put16(ref message, 0x0100);    // RD
        NetMessage.Put32(ref message, 1 << 16);   // one question, and no records
        NetMessage.Put32(ref message, 0);
        Name(ref message, host, write: true);
        NetMessage.Put32(ref message, TypeA << 16 | ClassInternet);
    }

    /// <summary>
    /// Reads a datagram as the answer to <see cref="Ask"/>: it must be a response with the same identifier and the same
    /// one question (RFC 5452, 9.1); <see cref="NetError.Timeout"/> when it is not, or is broken: the wait goes on. Its address
    /// record must be the name's asked for, or that of the name it is an alias of, which may be one too.
    /// <see cref="NetError.NotFound"/> when there is none, <see cref="NetError.Failed"/> when the server would not say.
    /// </summary>
    public static NetError Read<TMessage>(ref TMessage message, ushort identifier, string host, out uint address)
        where TMessage : struct, INetMessage
    {
        address = 0;
        if (message.Length < HeaderBytes || NetMessage.At16(ref message, 0) != identifier
            || (message.At(2) & 0xF8) != 0x80 || NetMessage.At16(ref message, 4) != 1)
        {
            return NetError.Timeout;              // too short, another's, no response, or not to one question
        }

        var records = Name(ref message, host, write: false);
        if (records == 0 || records + 4 > message.Length
            || NetMessage.At32(ref message, records) != (TypeA << 16 | ClassInternet))
        {
            return NetError.Timeout;
        }

        records += 4;
        var code = message.At(3) & 0x0F;
        if (code != 0)
        {
            return code == NoSuchName ? NetError.NotFound : NetError.Failed;
        }

        var count = NetMessage.At16(ref message, 6);
        ushort wanted = HeaderBytes;              // where the name is that an address is wanted for
        for (byte aliases = 0; aliases <= MostAliases && wanted != 0; aliases++)
        {
            var name = wanted;
            var at = records;
            wanted = 0;
            for (ushort i = 0; i < count; i++)
            {
                // a record: its name, type, class, 4 bytes of time to live, its data's length and the data (4.1.3)
                var fields = Skip(ref message, at);
                var data = (ushort)(fields + 10);
                if (fields == 0 || data > message.Length)
                {
                    return NetError.Timeout;
                }

                var length = NetMessage.At16(ref message, (ushort)(fields + 8));
                if (length > message.Length - data)
                {
                    return NetError.Timeout;
                }

                var type = NetMessage.At16(ref message, fields);
                if (type is TypeA or TypeAlias && NetMessage.At16(ref message, (ushort)(fields + 2)) == ClassInternet
                    && IsSame(ref message, at, name))
                {
                    if (type == TypeA)
                    {
                        address = length == 4 ? NetMessage.At32(ref message, data) : 0;
                        return length != 4 ? NetError.Timeout : address == 0 ? NetError.NotFound : NetError.None;
                    }

                    wanted = data;
                }

                at = (ushort)(data + length);
            }
        }

        // no address in it; of an answer cut to fit a datagram (TC) that says nothing
        return (message.At(2) & 0x02) != 0 ? NetError.Failed : NetError.NotFound;
    }

    /// <summary>
    /// Writes <paramref name="host"/> as a message has a name, each label after its length and a zero at the end (3.1), or
    /// compares it with the question's name, whatever the case of the letters (2.3.3): where the name ends, 0 when it is
    /// another.
    /// </summary>
    private static ushort Name<TMessage>(ref TMessage message, string host, bool write) where TMessage : struct, INetMessage
    {
        ushort at = HeaderBytes;
        byte left = 0;                            // of the label
        for (var i = -1; i < host.Length; i++)
        {
            byte value;
            if (left == 0)
            {
                // where a dot is, and before the first label: the length of the next, 0 after the last
                while (i + 1 + left < host.Length && host[i + 1 + left] != '.')
                {
                    left++;
                }

                value = left;
            }
            else
            {
                value = (byte)host[i];
                left--;
            }

            if (write)
            {
                message.Put(value);
            }
            else if (Lower(message.At(at)) != Lower(value))
            {
                return 0;
            }

            at++;
        }

        if (host[^1] != '.')
        {
            if (write)
            {
                message.Put(0);
            }
            else if (message.At(at) != 0)
            {
                return 0;
            }

            at++;
        }

        return at;
    }

    /// <summary>The end of the name at <paramref name="at"/>, where a pointer ends it too (4.1.4); 0 when it is none.</summary>
    private static ushort Skip<TMessage>(ref TMessage message, ushort at) where TMessage : struct, INetMessage
    {
        while (true)
        {
            var length = message.At(at++);
            if (length == 0)
            {
                return at;
            }

            if (length < 0 || length > MostLabel)
            {
                return length >= 0xC0 ? (ushort)(at + 1) : (ushort)0;
            }

            at += (ushort)length;
        }
    }

    /// <summary>Whether the names at two places of the message are the same, whatever the case of their letters.</summary>
    private static bool IsSame<TMessage>(ref TMessage message, ushort first, ushort second) where TMessage : struct, INetMessage
    {
        byte left = 0;                            // of the label

        // a name has 255 bytes at most, so names that go round in a loop of pointers come to an end here
        for (byte bytes = 0; bytes < MostName; bytes++)
        {
            if (left == 0)
            {
                first = Follow(ref message, first);
                second = Follow(ref message, second);
            }

            var c = message.At(first++);
            if (c < 0 || Lower(c) != Lower(message.At(second++)))
            {
                return false;
            }

            if (left != 0)
            {
                left--;
            }
            else if (c == 0 || c > MostLabel)
            {
                return c == 0;
            }
            else
            {
                left = (byte)c;
            }
        }

        return false;
    }

    /// <summary>
    /// Where the label is that <paramref name="at"/> means: there, or where a pointer there points (4.1.4), which must be
    /// nearer the message's start, so that a chain of them ends. Outside every message when it points nowhere.
    /// </summary>
    private static ushort Follow<TMessage>(ref TMessage message, ushort at) where TMessage : struct, INetMessage
    {
        while (message.At(at) >= 0xC0)
        {
            var to = (ushort)((message.At(at) & 0x3F) << 8 | (byte)message.At((ushort)(at + 1)));
            if (to >= at || to < HeaderBytes)
            {
                return ushort.MaxValue;
            }

            at = to;
        }

        return at;
    }

    private static short Lower(short c) => c is >= (short)'A' and <= (short)'Z' ? (short)(c + 32) : c;
}
