extern alias clocked;

using System.Buffers.Binary;
using clocked::ChipSharp.Components;
using ChipSharp.Hardware;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' Sntp.Query on .NET, over a scripted time server whose clock is the test's: the 48 bytes of a
/// request (RFC 4330, section 5), the time worked out from an answer that was 40 ms on its way, in the era of 1900 and in the
/// one that begins on 7 February 2036, and the answers that are no time: another's, a short one, a server that says it does
/// not know the time, sends the client away (a kiss-o'-death) or answers something else than was asked. Wrong ones do not
/// make the wait longer, and a right one after them counts.
/// </summary>
public sealed class SntpLogicTests
{
    private static readonly DateTime Now = Utc(2026, 12, 22, 10);

    [Fact]
    public void The_request_is_48_bytes_of_version_4_from_a_client_with_nothing_but_its_transmit_time()
    {
        byte[] request = [];
        Ask((script, asked, to) =>
        {
            request = asked;
            Assert.Equal(123, to.Port);
            script.Datagrams.Add((TestClock.Milliseconds, to, Answer(asked, Now, Now)));
        });

        Assert.Equal(48, request.Length);
        Assert.Equal(0x23, request[0]);                                          // leap 0, version 4, mode 3 (client)
        Assert.All(request[1..40], b => Assert.Equal(0, b));
        Assert.Contains(request[40..], b => b != 0);                              // the number an answer must repeat
    }

    [Fact]
    public void The_time_is_the_servers_and_half_the_way_there_and_back()
    {
        // 40 ms there and back; the server's clock when it got the request and when it answered
        Assert.Equal(Now, Time(Now.AddMilliseconds(-20), Now.AddMilliseconds(-20)), TimeSpan.FromMicroseconds(2));
        Assert.Equal(Now, Time(Now.AddMilliseconds(-25), Now.AddMilliseconds(-15)), TimeSpan.FromMicroseconds(2));

        // a server that says it took longer than the whole way, and one whose clock went back while it worked
        Assert.Equal(Now, Time(Now.AddHours(-9), Now), TimeSpan.FromMicroseconds(2));
        Assert.Equal(Now, Time(Now.AddHours(9), Now.AddMilliseconds(-20)), TimeSpan.FromMicroseconds(2));
    }

    [Theory]
    [InlineData("1968-01-20T03:14:09Z")]     // the first second whose top bit is set: the era of 1900 is meant from here
    [InlineData("2036-02-07T06:28:15Z")]     // its last
    [InlineData("2036-02-07T06:28:17Z")]     // the next era's first
    [InlineData("2036-02-08T00:00:00Z")]
    [InlineData("2104-02-26T09:42:23Z")]     // the last with the top bit clear
    public void Both_eras_of_the_32_bit_seconds_are_told_apart_by_their_top_bit(string time)
    {
        var utc = DateTime.Parse(time, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AdjustToUniversal);

        Assert.Equal(utc, Time(utc.AddMilliseconds(-20), utc.AddMilliseconds(-20)), TimeSpan.FromMicroseconds(2));
    }

    [Fact]
    public void An_answer_across_the_change_of_the_era_is_right_too()
    {
        var change = Utc(2036, 2, 7, 6, 28, 16);

        Assert.Equal(change.AddMilliseconds(20), Time(change.AddMilliseconds(-10), change.AddMilliseconds(10)),
            TimeSpan.FromMicroseconds(2));
    }

    [Theory]
    [InlineData("leap 3")]                   // the server's clock is not set
    [InlineData("stratum 0")]                // a kiss-o'-death: go away
    [InlineData("stratum 16")]
    [InlineData("transmit 0")]
    public void A_server_that_has_no_time_ends_the_query_at_once(string what)
    {
        var before = TestClock.Milliseconds;

        var (came, utc) = Ask((script, asked, to) => script.Datagrams.Add((TestClock.Milliseconds + 40, to, Bad(what, asked))));

        Assert.False(came);
        Assert.Equal(default, utc);
        Assert.Equal(40, TestClock.Milliseconds - before);
    }

    [Theory]
    [InlineData("origin")]
    [InlineData("mode 3")]
    [InlineData("mode 5")]
    [InlineData("47 bytes")]
    [InlineData("no bytes")]
    public void An_answer_that_is_not_to_this_request_is_passed_over_until_the_time_is_up(string what)
    {
        var before = TestClock.Milliseconds;

        Assert.False(Ask((script, asked, to) => script.Datagrams.Add((TestClock.Milliseconds + 40, to, Bad(what, asked)))).Came);

        Assert.Equal(5_000, TestClock.Milliseconds - before);
    }

    [Fact]
    public void An_answer_from_another_address_or_port_does_not_count()
    {
        foreach (var from in new IpEndPoint[] { new(new IpAddress(127, 0, 0, 2), 123), new(IpAddress.Loopback, 124) })
        {
            Assert.False(Ask((script, asked, _) => script.Datagrams.Add((TestClock.Milliseconds + 40, from, Answer(asked, Now, Now)))).Came);
        }
    }

    [Fact]
    public void Wrong_answers_do_not_start_the_time_again_and_a_right_one_among_them_counts()
    {
        foreach (var (right, took) in new[] { (0, 5_000), (7, 700) })
        {
            var before = TestClock.Milliseconds;

            var (came, _) = Ask((script, asked, to) =>
            {
                for (var i = 1; i < 200; i++)
                {
                    script.Datagrams.Add((before + 100 * i, to, i == right ? Answer(asked, Now, Now) : Bad("origin", asked)));
                }
            });

            Assert.Equal((right != 0, took), (came, TestClock.Milliseconds - before));
        }
    }

    [Fact]
    public void A_longer_answer_and_one_that_warns_of_a_leap_second_are_taken()
    {
        Assert.True(Ask((script, asked, to) => script.Datagrams.Add((0, to, [.. Answer(asked, Now, Now), .. new byte[20]]))).Came);
        Assert.True(Ask((script, asked, to) => script.Datagrams.Add((0, to, Answer(asked, Now, Now, leap: 1)))).Came);
    }

    [Fact]
    public void A_host_a_port_and_a_timeout_that_cannot_be_one_send_nothing()
    {
        foreach (var host in new[] { "", null!, "a b", "a\r\nb", "a\"b", new string('x', 300) })
        {
            Assert.False(Ask((_, _, _) => Assert.Fail("sent"), host: host).Came);
        }

        Assert.False(Ask((_, _, _) => Assert.Fail("sent"), timeout: 0).Came);
        Assert.False(Ask((_, _, _) => Assert.Fail("sent"), port: 0).Came);
    }

    [Fact]
    public void No_changed_answer_keeps_the_query_or_gives_a_time_with_false()
    {
        var random = new Random(5);
        for (var i = 0; i < 4_000; i++)
        {
            var before = TestClock.Milliseconds;

            var (came, utc) = Ask((script, asked, to) =>
                script.Datagrams.Add((TestClock.Milliseconds + random.Next(3_000), to, ChangedBytes.Of(Answer(asked, Now, Now), random))));

            Assert.InRange(TestClock.Milliseconds - before, 0, 5_000);
            Assert.True(came || utc == default);
        }
    }

    // --- helpers

    private static DateTime Utc(int year, int month, int day, int hour, int minute = 0, int second = 0) =>
        new(year, month, day, hour, minute, second, DateTimeKind.Utc);

    /// <summary>The time the query gives when the answer comes after 40 ms with the server's two times.</summary>
    private static DateTime Time(DateTime received, DateTime sent)
    {
        var (came, utc) = Ask((script, asked, to) =>
            script.Datagrams.Add((TestClock.Milliseconds + 40, to, Answer(asked, received, sent))));
        Assert.True(came);
        Assert.Equal(DateTimeKind.Utc, utc.Kind);
        return utc;
    }

    /// <summary>One query to a server that does <paramref name="server"/> with the request; its socket is closed after it.</summary>
    private static (bool Came, DateTime Utc) Ask(Action<NetworkScript, byte[], IpEndPoint> server, int timeout = 5_000,
        string host = "time.example", int port = 123)
    {
        var script = new NetworkScript();
        script.DatagramSent = (asked, to) => server(script, asked, to);
        var came = Sntp.Query(new ScriptedNetwork(script), host, out var utc, timeout, port);
        Assert.True(script.IsBalanced);
        return (came, utc);
    }

    /// <summary>A server's answer: version 4, mode 4, stratum 2, the request's transmit time as the origin, and its own two times.</summary>
    private static byte[] Answer(byte[] asked, DateTime received, DateTime sent, int leap = 0)
    {
        var answer = new byte[48];
        answer[0] = (byte)(leap << 6 | 4 << 3 | 4);
        answer[1] = 2;
        asked.AsSpan(40, 8).CopyTo(answer.AsSpan(24));
        BinaryPrimitives.WriteUInt64BigEndian(answer.AsSpan(32), Stamp(received));
        BinaryPrimitives.WriteUInt64BigEndian(answer.AsSpan(40), Stamp(sent));
        return answer;
    }

    private static byte[] Bad(string what, byte[] asked)
    {
        var answer = Answer(asked, Now, Now, what == "leap 3" ? 3 : 0);
        switch (what)
        {
            case "stratum 0":
                answer[1] = 0;
                "RATE"u8.CopyTo(answer.AsSpan(12));
                break;
            case "stratum 16":
                answer[1] = 16;
                break;
            case "transmit 0":
                answer.AsSpan(40).Clear();
                break;
            case "origin":
                answer[31] ^= 1;
                break;
            case "mode 3":
            case "mode 5":
                answer[0] = (byte)(answer[0] & ~7 | what[^1] - '0');
                break;
            case "47 bytes":
                return answer[..47];
            case "no bytes":
                return [];
        }

        return answer;
    }

    /// <summary>NTP's timestamp: the seconds since 1900 in 32 bits, which wrap in 2036, and 32 bits of fraction (RFC 5905, 6).</summary>
    private static ulong Stamp(DateTime time) =>
        (ulong)((UInt128)(time - Utc(1900, 1, 1, 0)).Ticks * (UInt128.One << 32) / 10_000_000);
}
