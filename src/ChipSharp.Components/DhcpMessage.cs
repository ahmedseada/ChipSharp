using System.Runtime.CompilerServices;

namespace ChipSharp.Components;

/// <summary>What a DHCP server's message says that a client needs (RFC 2131, table 3): the fields and options of one message.</summary>
internal struct DhcpReply
{
    // the options' places; one that did not come is 0
    public const byte Mask = 0;
    public const byte Router = 1;                 // the first of them
    public const byte NameServer = 2;             // the first of them
    public const byte Lease = 3;                  // seconds; uint.MaxValue: for ever (RFC 2131, 3.3)
    public const byte Server = 4;                 // the server identifier
    public const byte RenewAfter = 5;             // T1
    public const byte RebindAfter = 6;            // T2
    private const byte Count = 7;

    public byte Kind;                             // an offer, an acknowledgement, a refusal
    public uint Address;                          // yiaddr: the client's
    public Values Options;

    [InlineArray(Count)]
    public struct Values
    {
        private uint _first;
    }
}

/// <summary>
/// DHCP's messages (RFC 2131, figure 1 and tables 3 and 5; the options of RFC 2132): a client's, written, and a server's,
/// read. What comes is untrusted: every option is held to the field it is in, one of a wrong length spoils the message,
/// and nothing is copied out of it but numbers.
/// </summary>
internal static class DhcpMessage
{
    // the message type option's values (RFC 2132, 9.6)
    public const byte Discover = 1;
    public const byte Offer = 2;
    public const byte Request = 3;
    public const byte Decline = 4;
    public const byte Acknowledge = 5;
    public const byte Refuse = 6;

    public const byte ServerPort = 67;            // RFC 2131, 4.1
    public const byte ClientPort = 68;

    // where the fields are (figure 1)
    private const byte Identifier = 4;
    private const byte YourAddress = 16;
    private const byte ClientHardware = 28;
    private const byte ServerName = 44;           // 64 bytes
    private const byte BootFile = 108;            // 128 bytes
    private const byte Cookie = 236;
    private const byte Options = 240;
    private const ushort Smallest = 300;          // RFC 1542, 2.1: a shorter message is dropped

    private const uint MagicCookie = 0x63825363;  // 99.130.83.99 (RFC 2131, section 3)

    // the options (RFC 2132)
    private const byte Pad = 0;
    private const byte SubnetMask = 1;
    private const byte Routers = 3;
    private const byte NameServers = 6;
    private const byte RequestedAddress = 50;
    private const byte LeaseTime = 51;
    private const byte Overload = 52;
    private const byte MessageType = 53;
    private const byte ServerIdentifier = 54;
    private const byte Parameters = 55;
    private const byte RenewalTime = 58;
    private const byte RebindingTime = 59;
    private const byte ClientIdentifier = 61;
    private const byte End = 255;

    private const byte Alone = 254;               // Place's
    private const byte Passed = 255;

    /// <summary>
    /// Writes a client's message. <paramref name="current"/> is the address the client has (its ciaddr; 0 while it has none:
    /// the answer is then asked for as a broadcast, as a chip with no address takes no other), <paramref name="requested"/>
    /// and <paramref name="server"/> the options of those names, 0 for none.
    /// </summary>
    public static void Write<TMessage>(ref TMessage message, byte kind, uint identifier, ushort macStart, uint macEnd, uint current,
        uint requested, uint server) where TMessage : struct, INetMessage
    {
        NetMessage.Put32(ref message, 0x01010600);                  // BOOTREQUEST, Ethernet, six bytes of address, no hops
        NetMessage.Put32(ref message, identifier);
        NetMessage.Put16(ref message, 0);                           // the seconds since it began may be 0 (table 5)
        message.Put(current == 0 && kind != Decline ? (byte)0x80 : (byte)0);
        message.Put(0);
        NetMessage.Put32(ref message, current);
        Zeros(ref message, ClientHardware);
        NetMessage.Put16(ref message, macStart);
        NetMessage.Put32(ref message, macEnd);
        Zeros(ref message, Cookie);
        NetMessage.Put32(ref message, MagicCookie);
        message.Put(ClientIdentifier);
        NetMessage.Put16(ref message, 7 << 8 | 1);                  // its length, and Ethernet
        NetMessage.Put16(ref message, macStart);
        NetMessage.Put32(ref message, macEnd);
        Address(ref message, RequestedAddress, requested);
        Address(ref message, ServerIdentifier, server);
        if (kind != Decline)
        {
            NetMessage.Put32(ref message, Parameters << 24 | 6 << 16 | SubnetMask << 8 | Routers);
            NetMessage.Put32(ref message, NameServers << 24 | LeaseTime << 16 | RenewalTime << 8 | RebindingTime);
        }

        NetMessage.Put32(ref message, (uint)(MessageType << 24 | 1 << 16 | kind << 8 | End));
        Zeros(ref message, Smallest);
    }

    /// <summary>
    /// Reads a datagram as a server's message to this client: a BOOTREPLY with its identifier and its hardware address, and
    /// options that are whole. False for anything else.
    /// </summary>
    public static bool Read<TMessage>(ref TMessage message, uint identifier, ushort macStart, uint macEnd, out DhcpReply reply)
        where TMessage : struct, INetMessage
    {
        reply = default;
        if (message.Length < Options || NetMessage.At32(ref message, 0) >> 8 != 0x020106
            || NetMessage.At32(ref message, Identifier) != identifier || NetMessage.At32(ref message, Cookie) != MagicCookie
            || NetMessage.At16(ref message, ClientHardware) != macStart || NetMessage.At32(ref message, ClientHardware + 2) != macEnd)
        {
            return false;
        }

        reply.Address = NetMessage.At32(ref message, YourAddress);

        // the options, then those in the file and server name fields when the first say so (4.1); each must fit in its field
        byte overload = 0;
        for (byte field = 0; field < 3; field++)
        {
            if (field != 0 && (overload & field) == 0)
            {
                continue;
            }

            ushort at = field == 0 ? Options : field == 1 ? BootFile : ServerName;
            var end = field == 0 ? message.Length : field == 1 ? Cookie : BootFile;
            while (at < end)
            {
                var option = message.At(at++);
                if (option == Pad)
                {
                    continue;
                }

                if (option == End)
                {
                    break;
                }

                var length = message.At(at++);
                if (option < 0 || length < 0 || length > end - at)
                {
                    return false;
                }

                // four bytes; of routers and name servers one or more times four, of which the first counts
                var place = Place((byte)option);
                if (place == Alone ? length != 1 : place != Passed
                    && (length == 0 || (place is DhcpReply.Router or DhcpReply.NameServer ? (length & 3) != 0 : length != 4)))
                {
                    return false;
                }

                if (option == Overload)
                {
                    overload = (byte)message.At(at);
                }
                else if (option == MessageType)
                {
                    reply.Kind = (byte)message.At(at);
                }
                else if (place != Passed)
                {
                    reply.Options[place] = NetMessage.At32(ref message, at);
                }

                at += (ushort)length;
            }
        }

        return reply.Kind != 0;
    }

    /// <summary>Where an option's number goes in <see cref="DhcpReply.Options"/>; <see cref="Alone"/> for one of a byte, <see cref="Passed"/> for one that is not read.</summary>
    private static byte Place(byte option) => option switch
    {
        SubnetMask => DhcpReply.Mask,
        Routers => DhcpReply.Router,
        NameServers => DhcpReply.NameServer,
        LeaseTime => DhcpReply.Lease,
        ServerIdentifier => DhcpReply.Server,
        RenewalTime => DhcpReply.RenewAfter,
        RebindingTime => DhcpReply.RebindAfter,
        MessageType or Overload => Alone,
        _ => Passed,
    };

    private static void Address<TMessage>(ref TMessage message, byte option, uint address) where TMessage : struct, INetMessage
    {
        if (address != 0)
        {
            message.Put(option);
            message.Put(4);
            NetMessage.Put32(ref message, address);
        }
    }

    /// <summary>Zeros up to the message's byte <paramref name="end"/>.</summary>
    private static void Zeros<TMessage>(ref TMessage message, ushort end) where TMessage : struct, INetMessage
    {
        while (message.Written < end)
        {
            message.Put(0);
        }
    }
}
