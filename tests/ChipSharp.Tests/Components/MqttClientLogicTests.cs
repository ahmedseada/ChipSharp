extern alias clocked;

using System.Text;
using clocked::ChipSharp.Components;
using ChipSharp.Hardware;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' MqttClient on .NET, over a scripted server (<see cref="NetworkScript"/>) whose time is the test's.
/// The expected bytes are MQTT 3.1.1's (OASIS, 29 October 2014), written out by hand: CONNECT with every field, SUBSCRIBE,
/// PUBLISH, UNSUBSCRIBE, PUBACK, PINGREQ and DISCONNECT. A whole session read a byte at a time and cut at every place;
/// every answer a server may give and those it may not; messages that fit the program's buffer to the byte, are longer, or
/// find it full; the keep-alive across both wraps of the millisecond count; packet identifiers all the way round; what a
/// program may not pass; and 4,000 changed sessions, none of which hangs the client or makes it write outside the buffer.
/// </summary>
public sealed class MqttClientLogicTests
{
    private static readonly byte[] Accepted = [0x20, 2, 0, 0];          // CONNACK, return code 0
    private static readonly byte[] PingAnswer = [0xD0, 0];

    // --- connecting

    [Fact]
    public void CONNECT_has_a_clean_session_a_keep_alive_of_a_minute_and_the_client_id()
    {
        var script = new NetworkScript(Accepted);
        var client = Client(script);

        Assert.True(client.Connect("h"));

        Assert.Equal((MqttError.None, true, 0), (client.Error, client.IsConnected, client.ReturnCode));
        Assert.Equal("1015" + "00044D515454" + "04" + "02" + "003C" + "0009" + Hex("chipsharp"), Hex(script.Sent));
        client.Disconnect();
        Assert.Equal("E000", Hex(script.Sent)[^4..]);
        Assert.False(client.IsConnected);
        Assert.True(script.IsBalanced);
    }

    [Fact]
    public void CONNECT_carries_a_will_a_user_name_and_a_password_and_an_empty_client_id()
    {
        var script = new NetworkScript(Accepted);
        var client = Client(script);

        Assert.True(client.Connect("h", 1883, "", 65535, "us\u00e9r", "", "w/t", "bye"u8, MqttQos.AtLeastOnce, willRetain: true));

        // flags: user name, password, will retain, will QoS 1, will, clean session
        Assert.Equal("101F" + "00044D515454" + "04" + "EE" + "FFFF" + "0000" + "0003" + Hex("w/t") + "0003" + Hex("bye")
            + "0005" + "7573C3A972" + "0000", Hex(script.Sent));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void A_CONNACK_with_a_return_code_is_refused_and_closes_the_connection(int code)
    {
        var script = new NetworkScript([0x20, 2, 0, (byte)code], closes: true);
        var client = Client(script);

        Assert.False(client.Connect("h"));

        Assert.Equal((MqttError.Refused, code, false), (client.Error, client.ReturnCode, client.IsConnected));
        Assert.True(script.IsBalanced);
    }

    [Theory]
    [InlineData("20020100")]                 // session present, after a clean session
    [InlineData("2003000000")]
    [InlineData("21020000")]
    [InlineData("D000")]
    [InlineData("3004000161" + "62")]        // a PUBLISH first
    [InlineData("485454502F312E3120343030")] // HTTP/1.1 400
    [InlineData("208080808001")]             // a length of five bytes
    public void What_is_no_CONNACK_is_a_protocol_error_and_closes_the_connection(string answer)
    {
        var script = new NetworkScript(Convert.FromHexString(answer));
        var client = Client(script);

        Assert.False(client.Connect("h"));

        Assert.Equal(MqttError.Protocol, client.Error);
        Assert.True(script.IsBalanced);
    }

    [Fact]
    public void A_server_that_is_silent_slow_closes_or_is_not_there_ends_Connect_in_its_time()
    {
        var before = TestClock.Milliseconds;
        var client = Client(new NetworkScript([]));
        Assert.False(client.Connect("h", timeoutMilliseconds: 3_000));
        Assert.Equal((MqttError.Timeout, 3_000), (client.Error, TestClock.Milliseconds - before));

        before = TestClock.Milliseconds;                                        // a byte each second
        var slow = new NetworkScript();
        slow.Input.AddRange(Accepted.Select((b, i) => (before + 1_000 * (i + 1), new[] { b })));
        client = Client(slow);
        Assert.False(client.Connect("h", timeoutMilliseconds: 3_500));
        Assert.Equal((MqttError.Timeout, 3_500), (client.Error, TestClock.Milliseconds - before));

        client = Client(new NetworkScript([], closes: true));
        Assert.False(client.Connect("h"));
        Assert.Equal((MqttError.Network, NetError.Closed), (client.Error, client.NetworkError));

        client = Client(new NetworkScript { ConnectError = NetError.Refused });
        Assert.False(client.Connect("h"));
        Assert.Equal((MqttError.Network, NetError.Refused), (client.Error, client.NetworkError));
    }

    // --- a session

    [Fact]
    public void A_whole_session_reads_the_same_a_byte_at_a_time_and_cut_at_every_place()
    {
        var kept = Publish("a/b", "kept", 0x31);                                // retained
        var first = Publish("a/\u00e9", "", 0x32, 7);
        var again = Publish("a/\u00e9", "2", 0x3A, 7);                          // the same identifier with DUP: handed out again
        var y = new string('y', 150);
        byte[] session =
        [
            .. Accepted, .. kept, .. SubAck(1, 1), .. first, .. again, .. PingAnswer, .. Ack(0x40, 2), .. Ack(0x40, 99),
            .. Publish("z", y), .. Ack(0xB0, 3), .. Publish("end", "x"),
        ];
        for (var cut = -1; cut < session.Length; cut++)
        {
            var script = cut < 0 ? new NetworkScript(session) { Piece = 1 }
                : new NetworkScript { Input = { (0, session[..cut]), (0, session[cut..]) } };
            var client = Client(script, 200);
            Assert.True(client.Connect("h", keepAliveSeconds: 0));
            Assert.True(client.Subscribe("a/#", MqttQos.AtLeastOnce));
            Assert.Equal(1, client.ReturnCode);
            Assert.True(client.Publish("p", "hi"u8, MqttQos.AtLeastOnce, retain: true));
            Assert.Equal((cut, "a/b=kept q0 retained;a/\u00e9= q1;a/\u00e9=2 q1 again;"), (cut, Messages(ref client, 3)));
            Assert.True(client.Unsubscribe("a/#"));
            Assert.Equal((cut, $"z={y} q0;end=x q0;"), (cut, Messages(ref client, 20)));

            // SUBSCRIBE 1, PUBLISH 2 with QoS 1 and RETAIN, two PUBACKs of 7, UNSUBSCRIBE 3
            Assert.Equal("8208" + "0001" + "0003612F23" + "01" + "3307" + "000170" + "0002" + "6869" + "40020007" + "40020007"
                + "A207" + "0003" + "0003612F23", Hex(script.Sent)[46..]);
        }
    }

    [Theory]
    [InlineData(0, MqttError.None)]
    [InlineData(1, MqttError.None)]
    [InlineData(2, MqttError.None)]
    [InlineData(128, MqttError.Refused)]
    [InlineData(3, MqttError.Protocol)]
    [InlineData(127, MqttError.Protocol)]
    [InlineData(255, MqttError.Protocol)]
    public void SUBACKs_code_says_whether_the_server_subscribed_the_client(int code, MqttError error)
    {
        var client = Client(new NetworkScript([.. Accepted, .. SubAck(1, code)]));
        Assert.True(client.Connect("h"));

        Assert.Equal(error == MqttError.None, client.Subscribe("a"));

        Assert.Equal((error, error != MqttError.Protocol), (client.Error, client.IsConnected));
        Assert.Equal(error == MqttError.Protocol ? 0 : code, client.ReturnCode);
    }

    [Fact]
    public void A_SUBACK_that_comes_after_its_Subscribe_gave_up_is_not_the_next_ones()
    {
        var now = TestClock.Milliseconds;
        var client = Client(new NetworkScript { Input = { (0, Accepted), (now + 6_000, SubAck(1, 128)), (now + 6_100, SubAck(2, 0)) } });
        Assert.True(client.Connect("h"));

        Assert.False(client.Subscribe("a"));
        Assert.Equal((MqttError.Timeout, true, now + 5_000), (client.Error, client.IsConnected, TestClock.Milliseconds));
        Assert.True(client.Subscribe("a"));
        Assert.Equal(now + 6_100, TestClock.Milliseconds);
    }

    [Fact]
    public void Identifiers_go_from_1_to_65535_and_round_and_are_never_0()
    {
        var used = new HashSet<int>();
        var last = 0;
        var script = new NetworkScript(Accepted);
        script.Written = () =>
        {
            if (script.Sent[0] == 0x32)
            {
                last = script.Sent[5] << 8 | script.Sent[6];                    // after the length and the topic "t"
                used.Add(last);
                script.Restart(Ack(0x40, last));
            }

            script.Sent.Clear();
        };
        var client = Client(script);
        Assert.True(client.Connect("h"));

        for (var i = 0; i < 65_540; i++)
        {
            Assert.True(client.Publish("t", default, MqttQos.AtLeastOnce));
        }

        Assert.Equal((65_535, false, 5), (used.Count, used.Contains(0), last));
    }

    [Fact]
    public void A_long_PUBLISH_has_a_length_of_three_bytes_and_goes_whole_without_a_buffer()
    {
        var script = new NetworkScript([.. Accepted, .. Ack(0x40, 1)]);
        var client = Client(script, 0);
        Assert.True(client.Connect("h"));
        script.Sent.Clear();

        Assert.True(client.Publish("\ud83d\ude00\u20ac", Enumerable.Repeat((byte)7, 70_000).ToArray(), MqttQos.AtLeastOnce));

        // 70,011 bytes after the length: 7-bit groups 0x7B, 0x22, 0x04
        Assert.Equal("32FBA204" + "0007" + "F09F9880E282AC" + "0001" + "0707", Hex(script.Sent.Take(17)));
        Assert.Equal(4 + 70_011, script.Sent.Count);
    }

    // --- the program's buffer

    [Theory]
    [InlineData(18, "t=0123456789 q0;")]                                      // 2 + 5 bytes a message beside topic and payload
    [InlineData(17, "!TooLong")]
    [InlineData(0, "!TooLong")]
    public void A_message_that_fills_the_buffer_to_the_byte_comes_and_one_byte_more_is_too_long(int size, string expected)
    {
        var client = Client(new NetworkScript([.. Accepted, .. Publish("t", "0123456789")]), size);
        Assert.True(client.Connect("h"));

        Assert.Equal(expected, Messages(ref client, 3));
        Assert.True(client.IsConnected);                                        // only that message is lost
    }

    [Fact]
    public void A_message_that_is_too_long_is_acknowledged_and_the_next_one_comes()
    {
        var script = new NetworkScript([.. Accepted, .. Publish("t", "0123456789", 0x32, 0x1234), .. Publish("u", "", 0x32, 5)]);
        var client = Client(script, 12);
        Assert.True(client.Connect("h"));

        Assert.Contains("u= q1;", Messages(ref client, 5));
        Assert.Equal("40021234" + "40020005", Hex(script.Sent)[46..]);
    }

    [Fact]
    public void A_full_buffer_ends_a_wait_at_once_and_loses_nothing()
    {
        // two messages fit; the third waits in the network, and the SUBACKs behind it
        var script = new NetworkScript([.. Accepted, .. Publish("a", "11111"), .. Publish("b", "22222", 0x32, 9),
            .. Publish("c", "33333", 0x32, 10), .. SubAck(1, 0), .. SubAck(2, 0)]);
        var client = Client(script, 30);
        Assert.True(client.Connect("h"));
        var before = TestClock.Milliseconds;

        Assert.False(client.Subscribe("x"));
        Assert.Equal((MqttError.Full, true, before), (client.Error, client.IsConnected, TestClock.Milliseconds));
        Assert.True(client.Poll(out var message));
        Assert.False(client.Subscribe("x"));                                    // the message is the program's until the next Poll
        Assert.Equal((MqttError.Full, "a=11111 q0;"), (client.Error, Text(message)));
        Assert.Equal("b=22222 q1;c=33333 q1;", Messages(ref client, 10));
        Assert.Contains("40020009", Hex(script.Sent));
        Assert.EndsWith("4002000A", Hex(script.Sent));
    }

    [Fact]
    public void A_messages_own_payload_can_be_published_again_while_others_come_in_behind_it()
    {
        var script = new NetworkScript([.. Accepted, .. Publish("in", "abc"), .. Publish("in", "def"), .. Ack(0x40, 1),
            .. Publish("in", "ghi"), .. Ack(0x40, 2), .. Ack(0x40, 3)]);
        var client = Client(script, 60);
        Assert.True(client.Connect("h"));
        var seen = "";
        for (var i = 0; i < 3; i++)
        {
            Assert.True(client.Poll(out var message));
            Assert.True(client.Publish("out", message.Payload, MqttQos.AtLeastOnce));
            seen += Text(message);
        }

        Assert.Equal("in=abc q0;in=def q0;in=ghi q0;", seen);
        var sent = Hex(script.Sent);
        Assert.Contains("0001616263", sent);                                    // identifier and payload
        Assert.Contains("0002646566", sent);
        Assert.EndsWith("0003676869", sent);
    }

    // --- what a server may not send

    [Theory]
    [InlineData("3406000161" + "000162")]    // QoS 2, which the client did not ask for
    [InlineData("3606000161" + "000162")]    // QoS 3
    [InlineData("3804000161" + "62")]        // DUP with QoS 0
    [InlineData("3206000161" + "000062")]    // identifier 0
    [InlineData("3003000062")]               // no topic
    [InlineData("300500026123" + "62")]      // a wildcard in a topic
    [InlineData("300500026100" + "62")]      // a NUL
    [InlineData("3000")]
    [InlineData("300400094141")]             // the topic goes past the packet
    [InlineData("320400014100")]             // no room for an identifier
    [InlineData("30050002C08001")]           // overlong UTF-8
    [InlineData("30050003EDA080")]           // a surrogate
    [InlineData("30060004F4908080")]         // above U+10FFFF
    [InlineData("30040002C328")]
    [InlineData("20020000")]                 // a second CONNACK
    [InlineData("1000")]
    [InlineData("82050001000000")]
    [InlineData("C000")]
    [InlineData("D00100")]
    [InlineData("D100")]
    [InlineData("4003000101")]
    [InlineData("50020001")]
    [InlineData("F000")]
    [InlineData("0000")]
    [InlineData("30FFFFFFFF7F")]             // a length of five bytes
    public void What_a_server_may_not_send_ends_the_connection_as_a_protocol_error(string packet)
    {
        var script = new NetworkScript([.. Accepted, .. Convert.FromHexString(packet)]);
        var client = Client(script);
        Assert.True(client.Connect("h"));

        Assert.Equal("!Protocol", Messages(ref client, 5));

        Assert.False(client.IsConnected);
        Assert.True(script.IsBalanced);
    }

    [Fact]
    public void A_connection_that_ends_in_the_middle_of_a_message_still_gives_the_whole_ones_before_it()
    {
        var script = new NetworkScript([.. Accepted, .. Publish("a", "b"), .. Publish("c", "d"), .. Publish("half", "message")[..7]],
            closes: true);
        var client = Client(script);
        Assert.True(client.Connect("h"));

        Assert.False(client.Subscribe("q"));

        Assert.Equal((MqttError.Network, NetError.Closed, false), (client.Error, client.NetworkError, client.IsConnected));
        Assert.Equal("a=b q0;c=d q0;!NotConnected", Messages(ref client, 5));
        Assert.False(client.Publish("a", default));
        Assert.Equal(MqttError.NotConnected, client.Error);
    }

    [Fact]
    public void A_flood_of_small_packets_does_not_keep_Poll()
    {
        var script = new NetworkScript(Accepted);
        script.Input.AddRange(Enumerable.Repeat((0L, PingAnswer), 1_000));
        var client = Client(script);
        Assert.True(client.Connect("h"));
        var before = script.Reads;

        Assert.False(client.Poll(out _));

        Assert.InRange(script.Reads - before, 1, 64);
    }

    // --- the keep-alive

    /// <summary>The times at which the millisecond count a chip has changes its sign and wraps.</summary>
    public static TheoryData<long> Begins => [1_000, int.MaxValue - 25_000L, uint.MaxValue - 25_000L];

    [Theory]
    [MemberData(nameof(Begins))]
    public void A_ping_goes_after_half_the_keep_alive_and_without_an_answer_the_connection_ends(long begin)
    {
        TestClock.Milliseconds = begin;
        var pings = new List<long>();
        var script = Pinged(at => pings.Add(at - begin), answers: true);
        var client = Client(script);
        Assert.True(client.Connect("h", keepAliveSeconds: 20));

        for (var i = 0; i < 1_000; i++)
        {
            client.Poll(out _);
            TestClock.Milliseconds += 100;
        }

        Assert.True(client.IsConnected);
        Assert.Equal([10_000, 20_000, 30_000, 40_000, 50_000, 60_000, 70_000, 80_000, 90_000], pings);

        script.Written = null;                                                  // the server is gone, and nobody said so
        var end = 0L;
        for (var i = 0; i < 1_000 && client.IsConnected; i++)
        {
            client.Poll(out _);
            end = TestClock.Milliseconds;
            TestClock.Milliseconds += 100;
        }

        // the ping of 100 s, and half as long again as the keep-alive after the last answer at the latest (3.1.2.10)
        Assert.Equal((MqttError.Timeout, 120_000), (client.Error, end - begin));
        Assert.True(script.IsBalanced);
    }

    [Theory]
    [MemberData(nameof(Begins))]
    public void A_client_that_publishes_often_enough_sends_no_ping(long begin)
    {
        TestClock.Milliseconds = begin;
        var pings = 0;
        var client = Client(Pinged(_ => pings++, answers: false));
        Assert.True(client.Connect("h", keepAliveSeconds: 20));
        for (var i = 0; i < 1_000; i++)
        {
            Assert.True(i % 90 != 0 || client.Publish("t", "x"u8));
            client.Poll(out _);
            TestClock.Milliseconds += 100;
        }

        Assert.Equal((true, 0), (client.IsConnected, pings));
    }

    [Theory]
    [MemberData(nameof(Begins))]
    public void A_long_wait_for_an_answer_pings_too_and_ends_in_its_time(long begin)
    {
        TestClock.Milliseconds = begin;
        var pings = 0;
        var client = Client(Pinged(_ => pings++, answers: true));
        Assert.True(client.Connect("h", keepAliveSeconds: 10));

        Assert.False(client.Subscribe("t", timeoutMilliseconds: 50_000));

        Assert.Equal((MqttError.Timeout, 50_000, true), (client.Error, TestClock.Milliseconds - begin, client.IsConnected));
        Assert.InRange(pings, 8, 10);
    }

    [Fact]
    public void A_server_that_never_ends_a_packet_is_given_up_though_bytes_come()
    {
        var begin = TestClock.Milliseconds;
        var script = new NetworkScript([.. Accepted, 0x30, 0xFF, 0x7F, 0, 200]);
        script.Input.AddRange(Enumerable.Range(0, 1_000).Select(i => (begin + 500 * i, new byte[] { 65 })));
        var client = Client(script, 20_000);
        Assert.True(client.Connect("h", keepAliveSeconds: 10));
        for (var i = 0; i < 2_000 && client.IsConnected; i++)
        {
            client.Poll(out _);
            TestClock.Milliseconds += 100;
        }

        Assert.Equal(MqttError.Timeout, client.Error);
        Assert.InRange(TestClock.Milliseconds - begin, 10_000, 15_200);
    }

    [Fact]
    public void A_keep_alive_of_0_never_pings_and_a_late_Poll_takes_the_answer_that_waits_first()
    {
        var pings = 0;
        var client = Client(Pinged(_ => pings++, answers: false));
        Assert.True(client.Connect("h", keepAliveSeconds: 0));
        for (var i = 0; i < 100; i++)
        {
            client.Poll(out _);
            TestClock.Milliseconds += 100_000_000;
        }

        Assert.Equal((true, 0), (client.IsConnected, pings));

        client = Client(Pinged(_ => pings++, answers: true));
        Assert.True(client.Connect("h", keepAliveSeconds: 20));
        for (var i = 0; i < 10; i++)
        {
            TestClock.Milliseconds += 300_000;                                   // the program was away for five minutes
            client.Poll(out _);
        }

        Assert.Equal((true, 10), (client.IsConnected, pings));
    }

    // --- what the program passes

    [Fact]
    public void Before_Connect_every_call_says_not_connected()
    {
        var client = Client(new NetworkScript(Accepted));

        Assert.False(client.Publish("a", default));
        Assert.Equal(MqttError.NotConnected, client.Error);
        Assert.False(client.Subscribe("a"));
        Assert.Equal(MqttError.NotConnected, client.Error);
        Assert.False(client.Poll(out _));
        Assert.Equal(MqttError.NotConnected, client.Error);

        MqttClient<ScriptedNetwork> none = default;
        Assert.False(none.Poll(out _));
        Assert.Equal(MqttError.NotConnected, none.Error);
    }

    [Fact]
    public void Strings_that_MQTT_does_not_have_are_refused_before_anything_is_opened()
    {
        var script = new NetworkScript(Accepted);
        var client = Client(script);
        foreach (var bad in new[]
        {
            "a\rb", "a\nb", "a\0b", "\x1f", "\x7f", "\x85", "\ud800", "\ud800x", "\udc00", new string('a', 65_536),
            new string('\u20ac', 21_846),                                       // 65,538 bytes
        })
        {
            Assert.False(client.Connect("h", clientId: bad));
            Assert.Equal(MqttError.BadArgument, client.Error);
            Assert.False(client.Connect("h", userName: bad));
            Assert.Equal(MqttError.BadArgument, client.Error);
            Assert.False(client.Connect("h", userName: "a", password: bad));
            Assert.Equal(MqttError.BadArgument, client.Error);
            Assert.False(client.Connect("h", 1883, "a", 60, null, null, bad, default));
            Assert.Equal(MqttError.BadArgument, client.Error);
            Assert.False(client.Connect(bad));
            Assert.Equal(MqttError.BadArgument, client.Error);
        }

        Assert.False(client.Connect("h", clientId: null!));
        Assert.False(client.Connect("h", password: "x"));                        // a password without a user name (3.1.2.9)
        Assert.Equal(MqttError.BadArgument, client.Error);
        Assert.False(client.Connect("h", keepAliveSeconds: 65_536));
        Assert.False(client.Connect("h", keepAliveSeconds: -1));
        Assert.False(client.Connect("h", 0));
        Assert.False(client.Connect("h", timeoutMilliseconds: 0));
        Assert.False(client.Connect("h", 1883, "a", 60, null, null, "a/+", default));
        Assert.Equal(MqttError.BadArgument, client.Error);
        Assert.False(client.Connect("h", 1883, "a", 60, null, null, "a", new byte[65_536]));
        Assert.Equal(MqttError.TooLong, client.Error);
        Assert.Equal(0, script.Opened);
        Assert.Empty(script.Sent);
    }

    [Fact]
    public void Topics_filters_and_a_QoS_that_are_none_are_refused_and_the_connection_stays()
    {
        var script = new NetworkScript(Accepted);
        var client = Client(script);
        Assert.True(client.Connect("h"));
        script.Sent.Clear();

        foreach (var topic in new[] { "", "a+", "#", "a/#", "a\0", "a\r\nb", "\ud800", null!, new string('a', 65_536) })
        {
            Assert.False(client.Publish(topic, default));
            Assert.Equal((MqttError.BadArgument, true), (client.Error, client.IsConnected));
        }

        foreach (var filter in new[] { "", "a+", "+a", "a/+b", "a#", "a/#/b", "#/a", "##", "a\0", "a\nb", null! })
        {
            Assert.False(client.Subscribe(filter));
            Assert.Equal(MqttError.BadArgument, client.Error);
            Assert.False(client.Unsubscribe(filter));
            Assert.Equal(MqttError.BadArgument, client.Error);
        }

        Assert.False(client.Publish("a", default, (MqttQos)2));
        Assert.Equal(MqttError.BadArgument, client.Error);
        Assert.False(client.Subscribe("a", (MqttQos)2));
        Assert.Equal(MqttError.BadArgument, client.Error);
        Assert.False(client.Publish("a", default, timeoutMilliseconds: 0));
        Assert.Equal(MqttError.BadArgument, client.Error);
        Assert.Empty(script.Sent);

        // the ones 4.7.1 allows go out, to a server that does not answer
        foreach (var filter in new[] { "+", "#", "a/+", "+/a", "a/+/b", "a/#", "/", "/+", "$SYS/#", "a b" })
        {
            Assert.False(client.Subscribe(filter, timeoutMilliseconds: 1));
            Assert.Equal((filter, MqttError.Timeout), (filter, client.Error));
        }
    }

    [Fact]
    public void A_send_buffer_that_stays_full_ends_the_connection_after_the_timeout()
    {
        var script = new NetworkScript(Accepted) { WriteLimit = 60 };
        var client = Client(script, 0);
        Assert.True(client.Connect("h"));
        var before = TestClock.Milliseconds;

        Assert.False(client.Publish("t", new byte[500], timeoutMilliseconds: 4_000));

        Assert.Equal((MqttError.Timeout, false, 4_000), (client.Error, client.IsConnected, TestClock.Milliseconds - before));
        Assert.True(script.IsBalanced);
    }

    [Fact]
    public void No_changed_session_hangs_the_client_or_makes_it_write_outside_the_buffer_or_keep_the_connection()
    {
        var random = new Random(99);
        byte[] good =
        [
            .. Publish("a/b", "kept", 0x31), .. SubAck(1, 1), .. Publish("a/\u00e9", "", 0x32, 7), .. PingAnswer, .. Ack(0x40, 2),
            .. Publish("z", new string('y', 150)), .. Publish("end", "x", 0x32, 300), .. Publish("\u20ac", "euro"),
        ];
        var (stayed, ended) = (0, 0);
        for (var i = 0; i < 4_000; i++)
        {
            var script = new NetworkScript
            {
                Input = { (0, Accepted), (0, ChangedBytes.Of(good, random)) },
                Piece = random.Next(3) == 0 ? 1 : random.Next(1, 40),
                Closes = random.Next(2) == 0,
            };
            var size = random.Next(0, 200);
            var room = new byte[size + 16];
            room.AsSpan().Fill(0xEE);
            var client = new MqttClient<ScriptedNetwork>(new ScriptedNetwork(script), room.AsSpan(8, size));
            var before = TestClock.Milliseconds;
            Assert.True(client.Connect("h", keepAliveSeconds: random.Next(2) * 10));
            client.Subscribe("a", timeoutMilliseconds: 1_000);
            client.Publish("a", "b"u8, MqttQos.AtLeastOnce, timeoutMilliseconds: 1_000);
            for (var k = 0; k < 200; k++)
            {
                if (client.Poll(out var message))
                {
                    Assert.True(message.Topic.Length + message.Payload.Length <= size, $"session {i}: longer than the buffer");
                }

                TestClock.Milliseconds += 100;
            }

            Assert.InRange(TestClock.Milliseconds - before, 20_000, 60_000);
            _ = client.IsConnected ? stayed++ : ended++;
            client.Disconnect();
            Assert.True(script.IsBalanced, $"session {i} left its connection open");
            Assert.True(room.AsSpan(0, 8).IndexOfAnyExcept((byte)0xEE) < 0 && room.AsSpan(size + 8).IndexOfAnyExcept((byte)0xEE) < 0,
                $"session {i} wrote outside the buffer");
        }

        Assert.True(stayed > 100 && ended > 100, $"{stayed} stayed, {ended} ended: the changes test one side only");
    }

    // --- helpers

    private static MqttClient<ScriptedNetwork> Client(NetworkScript script, int buffer = 64) =>
        new(new ScriptedNetwork(script), new byte[buffer]);

    /// <summary>A server that accepts, and tells the times of the pings it gets, answering each after 50 ms if it is to.</summary>
    private static NetworkScript Pinged(Action<long> ping, bool answers)
    {
        var script = new NetworkScript(Accepted);
        script.Written = () =>
        {
            if (script.Sent is [.., 0xC0, 0])
            {
                ping(TestClock.Milliseconds);
                if (answers)
                {
                    script.Input.Add((TestClock.Milliseconds + 50, PingAnswer));
                }
            }
        };
        return script;
    }

    /// <summary>The messages of <paramref name="polls"/> polls, and each error; one that ends the connection ends them.</summary>
    private static string Messages(ref MqttClient<ScriptedNetwork> client, int polls)
    {
        var text = "";
        for (var i = 0; i < polls; i++)
        {
            if (client.Poll(out var message))
            {
                text += Text(message);
            }
            else if (client.Error != MqttError.None)
            {
                text += "!" + client.Error;
                if (client.Error != MqttError.TooLong)
                {
                    break;
                }
            }
        }

        return text;
    }

    private static string Text(MqttMessage message) =>
        $"{Encoding.UTF8.GetString(message.Topic)}={Encoding.UTF8.GetString(message.Payload)} q{(int)message.Qos}"
        + (message.Retain ? " retained" : "") + (message.Duplicate ? " again" : "") + ";";

    /// <summary>A PUBLISH packet: its first byte has the flags, and a QoS above 0 an identifier (3.3).</summary>
    private static byte[] Publish(string topic, string payload, int first = 0x30, int identifier = 0)
    {
        var name = Encoding.UTF8.GetBytes(topic);
        byte[] rest =
        [
            (byte)(name.Length >> 8), (byte)name.Length, .. name,
            .. (first & 6) != 0 ? new[] { (byte)(identifier >> 8), (byte)identifier } : [], .. Encoding.UTF8.GetBytes(payload),
        ];
        return rest.Length < 128 ? [(byte)first, (byte)rest.Length, .. rest]
            : [(byte)first, (byte)(rest.Length & 127 | 128), (byte)(rest.Length >> 7), .. rest];
    }

    private static byte[] SubAck(int identifier, int code) => [0x90, 3, (byte)(identifier >> 8), (byte)identifier, (byte)code];

    /// <summary>PUBACK (0x40) and UNSUBACK (0xB0).</summary>
    private static byte[] Ack(int first, int identifier) => [(byte)first, 2, (byte)(identifier >> 8), (byte)identifier];

    private static string Hex(IEnumerable<byte> bytes) => Convert.ToHexString([.. bytes]);

    private static string Hex(string text) => Convert.ToHexString(Encoding.UTF8.GetBytes(text));
}
