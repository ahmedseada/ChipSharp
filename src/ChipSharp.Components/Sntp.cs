using System.Buffers.Binary;
using System.Diagnostics;
using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// The date and time from a time server (SNTP, version 4), over any network part (<see cref="INetwork"/>), for a chip
/// whose clock starts at 1 January 2000 each time it starts. No heap.
/// <code>
/// if (Sntp.Sync(new NetStack(), "192.168.1.1"))         // a router that serves the time; it sets the clock
/// {
///     Console.WriteLine(DateTime.UtcNow);
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// <b>Not authenticated.</b> Nothing in plain SNTP proves who answered: whoever is on the way can give any time. Do not
/// hang a lock, a certificate's dates or anything else that must be sure on it.
/// </para>
/// <para>
/// <b>Be considerate with public time servers.</b> They are run by volunteers. RFC 4330 (section 10): never ask a server
/// more often than every 15 seconds, wait longer after each call that fails, use a server of your own network when there
/// is one. The NTP pool's terms (https://www.ntppool.org/tos.html) allow one request in 30 minutes at most, and ask for
/// one at start-up and then every day or so: a crystal of 50 ppm is off by 4 seconds after a day. A product's default must
/// not be <c>pool.ntp.org</c> itself: the pool gives its maker a name of its own
/// (https://www.ntppool.org/en/vendors.html).
/// </para>
/// <para>
/// One datagram each way over UDP, 48 bytes, to port 123 (RFC 5905, 7.3 and 9.1): version 4, mode 3 (client), and as the
/// transmit timestamp a number of the client's, which is not the time (its clock may not be set). An answer counts when it
/// comes from the address and port asked, is mode 4 (server) and repeats that number as its origin timestamp (RFC 4330,
/// section 5, checks 1 to 4); any other datagram is passed over, and the wait goes on. The server's answer is no time when
/// its stratum is 0 (a Kiss-o'-Death, RFC 5905, 7.4: it asks the client to stop or to slow down) or above 15, when its
/// leap indicator is 3 (its own clock is not synchronized) or its transmit timestamp 0.
/// </para>
/// <para>
/// The time is the server's transmit timestamp and half of the way there and back (RFC 5905, section 8: the time between,
/// less what the server took), so it is right to about half of what the two ways differ, some milliseconds on most
/// networks. Timestamps count seconds since 1900 in 32 bits, which begin again on 7 February 2036: a number with its top
/// bit set is 1968 to 2036, one without 2036 to 2104 (RFC 4330, section 3).
/// </para>
/// <para>
/// Lost datagrams are not sent again (that would be two requests in a few seconds): the call says false, and the program
/// tries later. Nothing allocates and nothing stops the program. ESP-AT's own SNTP commands are not used: this runs over
/// a modem's UDP like over any other network.
/// </para>
/// </remarks>
public static class Sntp
{
    private const int MessageBytes = 48;                            // RFC 5905, Figure 8, up to the transmit timestamp
    private const long Epoch = 599_266_080_000_000_000;             // DateTime's ticks on 1 January 1900
    private const long Era = 4_294_967_296;                         // the seconds the 32 bits count before they start again

    /// <summary>
    /// Asks the time server <paramref name="server"/> for the time: true, and it in <paramref name="utc"/> (UTC, its Kind
    /// Utc), when a server that knows it answered within <paramref name="timeoutMilliseconds"/>; else false, and
    /// <paramref name="utc"/> is <c>default</c>. It does not set the clock (<see cref="Sync"/>).
    /// </summary>
    /// <remarks>
    /// False also when the server says it does not know the time or asks not to be asked (a Kiss-o'-Death), at once; for a
    /// name that is none, a port outside 1 to 65535 or a timeout of 0 or less, with nothing sent. After a false, wait
    /// before the next call, longer each time.
    /// </remarks>
    /// <param name="network">The network part: <c>new NetStack()</c>, or a modem's.</param>
    /// <param name="server">The server's name or dotted address.</param>
    /// <param name="utc">The time when the call returns.</param>
    /// <param name="timeoutMilliseconds">How long all of it may take, the name's look-up too; above 0.</param>
    /// <param name="port">The server's UDP port: 123 unless it is one of your own on another.</param>
    public static bool Query<TNet>(TNet network, string server, out DateTime utc, int timeoutMilliseconds = 5_000, int port = 123)
        where TNet : struct, INetwork
    {
        utc = default;
        if (!NetText.IsHost(server) || port is < 1 or > 65535 || timeoutMilliseconds <= 0)
        {
            return false;
        }

        var start = Environment.TickCount;
        var address = network.Resolve(server, timeoutMilliseconds);
        if (address == IpAddress.None)
        {
            return false;
        }

        var socket = network.OpenUdp();
        if (socket < 0)
        {
            return false;
        }

        var known = Ask(ref network, socket, new IpEndPoint(address, port), start, timeoutMilliseconds, out var ticks);
        network.Close(socket);
        if (known)
        {
            utc = new DateTime(ticks, DateTimeKind.Utc);
        }

        return known;
    }

    /// <summary>
    /// <see cref="Query"/>, and sets the clock to the answer (<see cref="Clock.Start"/>), so that <c>DateTime.UtcNow</c> goes
    /// on from it: true when it did; false, the clock as it was, when it did not.
    /// </summary>
    /// <remarks>
    /// The one member of ChipSharp.Components that knows a public server: called with no name it asks
    /// <c>pool.ntp.org</c>, the volunteers' pool, whose rules the class's remarks have. Name a server of your own network,
    /// your provider's, or the pool's zone of your product instead when there is one.
    /// </remarks>
    /// <param name="network">The network part: <c>new NetStack()</c>, or a modem's.</param>
    /// <param name="server">The server's name or dotted address.</param>
    /// <param name="timeoutMilliseconds">How long all of it may take, the name's look-up too; above 0.</param>
    /// <param name="port">The server's UDP port: 123 unless it is one of your own on another.</param>
    public static bool Sync<TNet>(TNet network, string server = "pool.ntp.org", int timeoutMilliseconds = 5_000, int port = 123)
        where TNet : struct, INetwork
    {
        if (!Query(network, server, out var utc, timeoutMilliseconds, port))
        {
            return false;
        }

        Clock.Start(utc);
        return true;
    }

    /// <summary>The request, and the answer to it: true, and the time it arrived at, in DateTime's ticks.</summary>
    private static bool Ask<TNet>(ref TNet network, int socket, IpEndPoint server, int start, int timeout, out long ticks)
        where TNet : struct, INetwork
    {
        ticks = 0;
        Span<byte> message = stackalloc byte[MessageBytes];
        message.Clear();
        message[0] = 4 << 3 | 3;                                    // leap indicator 0, version 4, mode 3 (client)

        // the transmit timestamp, which the answer repeats: the counter of uptime, never 0 (RFC 4330, section 5)
        var sent = Stopwatch.GetTimestamp();
        var mark = sent | 1;
        BinaryPrimitives.WriteInt64BigEndian(message.Slice(40), mark);
        if (!network.Send(socket, server, message))
        {
            return false;
        }

        while (true)
        {
            var left = NetText.Left(start, timeout);
            if (left == 0)
            {
                return false;
            }

            var count = network.Receive(socket, message, out var from, left);
            var arrived = Stopwatch.GetTimestamp();
            if (count <= 0 && network.Error is not (NetError.None or NetError.Timeout))
            {
                return false;
            }

            if (count < MessageBytes || from != server || (message[0] & 7) != 4
                || BinaryPrimitives.ReadInt64BigEndian(message.Slice(24)) != mark)
            {
                continue;                                           // nothing yet, or not the answer to this request
            }

            var received = BinaryPrimitives.ReadUInt64BigEndian(message.Slice(32));
            var transmitted = BinaryPrimitives.ReadUInt64BigEndian(message.Slice(40));
            if (message[0] >> 6 == 3 || message[1] is 0 or > 15 || transmitted == 0)
            {
                return false;                                       // not synchronized, or a Kiss-o'-Death
            }

            // half the way there and back: the time between, less what the server says it took, which cannot be more
            var way = Stopwatch.GetElapsedTime(sent, arrived).Ticks;
            var took = (long)(transmitted - received);
            if (took > 0)
            {
                var less = Ticks((ulong)took);
                way = less < way ? way - less : 0;
            }

            var seconds = (long)(transmitted >> 32);
            ticks = Epoch + (seconds < Era / 2 ? Era * TimeSpan.TicksPerSecond : 0) + Ticks(transmitted) + way / 2;
            return true;
        }
    }

    /// <summary>A timestamp's 32 bits of seconds and 32 of fraction (RFC 5905, section 6), in ticks of 100 ns: at most 2^32 seconds, which a long holds.</summary>
    private static long Ticks(ulong stamp) =>
        (long)((stamp >> 32) * TimeSpan.TicksPerSecond + ((stamp & uint.MaxValue) * TimeSpan.TicksPerSecond >> 32));
}
