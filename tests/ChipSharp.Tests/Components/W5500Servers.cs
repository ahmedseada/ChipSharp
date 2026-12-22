extern alias clocked;

using System.Buffers.Binary;
using System.Text;
using clocked::ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>A DHCP server on the model's network, from RFC 2131 and 2132: it offers <see cref="Offer"/> and keeps every message it got.</summary>
internal sealed class DhcpServer
{
    public const int Discover = 1;
    public const int Request = 3;
    public const int Decline = 4;

    private readonly uint _address;

    public DhcpServer(LanHost host, string offer)
    {
        _address = host.Address;
        Offer = Lan.Ip(offer);
        host.Udp[67] = Got;
    }

    public uint Offer { get; set; }

    public uint Lease { get; set; } = 3_600;

    /// <summary>The times to renew and to rebind; 0: the client's own.</summary>
    public uint T1 { get; set; }

    public uint T2 { get; set; }

    public bool Mute { get; set; }

    /// <summary>It answers a request with a DHCPNAK.</summary>
    public bool Refuses { get; set; }

    /// <summary>How many of the next messages it does not hear.</summary>
    public int Lost { get; set; }

    /// <summary>Changes an answer before it goes.</summary>
    public Func<Datagram, byte[], byte[]>? Change { get; set; }

    /// <summary>What else goes over the wire just before an answer.</summary>
    public Action<Datagram, byte[]>? Before { get; set; }

    public List<(int Kind, byte[] Message, uint To, uint From, long At)> Seen { get; } = [];

    public IEnumerable<int> Kinds => Seen.Select(message => message.Kind);

    /// <summary>A message's options, by their number.</summary>
    public static Dictionary<int, byte[]> Options(byte[] message)
    {
        var options = new Dictionary<int, byte[]>();
        for (var i = 240; i < message.Length && message[i] != 255;)
        {
            if (message[i] == 0)
            {
                i++;
                continue;
            }

            options[message[i]] = message[(i + 2)..(i + 2 + message[i + 1])];
            i += 2 + message[i + 1];
        }

        return options;
    }

    private void Got(Datagram datagram)
    {
        var kind = Options(datagram.Data)[53][0];
        Seen.Add((kind, datagram.Data, datagram.To, datagram.From, TestClock.Microseconds));
        if (Mute || Lost-- > 0 || kind == Decline)
        {
            return;
        }

        var answer = Reply(datagram.Data, kind == Discover ? 2 : Refuses ? 6 : 5);
        answer = Change?.Invoke(datagram, answer) ?? answer;
        Before?.Invoke(datagram, answer);
        var broadcast = (datagram.Data[10] & 0x80) != 0;                        // the client's flag: it has no address yet
        datagram.Answer(answer, _address, 67, 500, broadcast ? uint.MaxValue : datagram.From, 68);
    }

    public byte[] Reply(byte[] request, int kind)
    {
        var message = new byte[240];
        (message[0], message[1], message[2]) = (2, 1, 6);                       // BOOTREPLY, Ethernet, six bytes
        request.AsSpan(4, 4).CopyTo(message.AsSpan(4));                         // xid
        request.AsSpan(10, 2).CopyTo(message.AsSpan(10));                       // flags
        request.AsSpan(28, 16).CopyTo(message.AsSpan(28));                      // chaddr
        new byte[] { 99, 130, 83, 99 }.CopyTo(message, 236);                    // the options' magic cookie
        List<byte> options = [53, 1, (byte)kind, .. Option(54, _address)];
        if (kind != 6)
        {
            BinaryPrimitives.WriteUInt32BigEndian(message.AsSpan(16), Offer);   // yiaddr
            options.AddRange(Option(51, Lease));
            options.AddRange(T1 != 0 ? Option(58, T1) : []);
            options.AddRange(T2 != 0 ? Option(59, T2) : []);
            options.AddRange(Option(1, Lan.Ip("255.255.255.0")));
            options.AddRange(Option(3, _address, _address + 1));
            options.AddRange(Option(6, _address, _address + 1));
        }

        byte[] all = [.. message, .. options, 255];
        return all.Length < 300 ? [.. all, .. new byte[300 - all.Length]] : all;
    }

    private static byte[] Option(byte number, params uint[] values) =>
        [number, (byte)(4 * values.Length), .. values.SelectMany(v => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v })];
}

/// <summary>
/// A name server on the model's network, from RFC 1035: <see cref="Names"/> has a name's addresses ("5.6.7.8,9.9.9.9") or,
/// after "=", the name it is an alias of.
/// </summary>
internal sealed class DnsServer
{
    public DnsServer(LanHost host) => host.Udp[53] = Got;

    public Dictionary<string, string> Names { get; init; } = [];

    /// <summary>How many of the next questions it does not hear.</summary>
    public int Lost { get; set; }

    /// <summary>The answer's names repeat the question's by a pointer (4.1.4).</summary>
    public bool Compresses { get; set; } = true;

    /// <summary>The records in the reverse order.</summary>
    public bool Reverses { get; set; }

    public Func<byte[], byte[]>? Change { get; set; }

    public Action<Datagram, byte[]>? Before { get; set; }

    public List<(int Identifier, int Port)> Seen { get; } = [];

    /// <summary>The name a question asks for, and where the question ends.</summary>
    public static (string Name, int End) Question(byte[] message)
    {
        var labels = new List<string>();
        var at = 12;
        for (; message[at] != 0; at += message[at] + 1)
        {
            labels.Add(Encoding.ASCII.GetString(message, at + 1, message[at]));
        }

        return (string.Join('.', labels), at + 5);
    }

    private void Got(Datagram datagram)
    {
        Seen.Add((datagram.Data[0] << 8 | datagram.Data[1], datagram.FromPort));
        if (Lost-- > 0)
        {
            return;
        }

        var answer = Reply(datagram.Data);
        Before?.Invoke(datagram, answer);
        datagram.Answer(Change?.Invoke(datagram.Data) ?? answer);
    }

    private byte[] Reply(byte[] question)
    {
        var (name, end) = Question(question);
        List<byte[]> records = [];
        var known = false;
        var owner = name;
        for (var hops = 0; hops < 20 && Names.TryGetValue(owner.ToLowerInvariant(), out var value); hops++)
        {
            known = true;
            var of = Compresses && owner == name ? [0xC0, 12] : Labels(owner);
            if (value[0] != '=')
            {
                records.AddRange(value.Split(',').Select(address => Record(of, 1, [.. address.Split('.').Select(byte.Parse)])));
                break;
            }

            owner = value[1..];
            records.Add(Record(of, 5, Labels(owner)));
        }

        if (Reverses)
        {
            records.Reverse();
        }

        var answer = question[..end];
        (answer[2], answer[3], answer[7]) = (0x81, known ? (byte)0x80 : (byte)0x83, (byte)records.Count);
        return [.. answer, .. records.SelectMany(record => record)];
    }

    private static byte[] Labels(string name) =>
        [.. name.Split('.').SelectMany(label => (byte[])[(byte)label.Length, .. Encoding.ASCII.GetBytes(label)]), 0];

    private static byte[] Record(byte[] owner, byte type, byte[] data) =>
        [.. owner, 0, type, 0, 1, 0, 0, 0, 60, 0, (byte)data.Length, .. data];
}
