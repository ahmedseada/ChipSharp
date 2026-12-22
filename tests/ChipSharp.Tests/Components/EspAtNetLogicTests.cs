extern alias clocked;

using System.Text;
using clocked::ChipSharp.Components;
using ChipSharp.Hardware;
using Core = clocked::ChipSharp.Components.EspAtCore<ChipSharp.Tests.Components.EspAtNetPort>;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' ESP-AT modem as a network (EspAtNet, over <c>EspAtCore</c>) on .NET, against a model of the modem
/// with each firmware's forms (<see cref="EspAtNetModem"/>), whose time is the test's: the set-up commands and their order;
/// TCP with data that looks like the modem's own lines, at every buffer size; names it must not send; links and sockets; a
/// listener whose client goes and another takes its link; UDP; a modem that answers late, starts again, falls silent, loses
/// bytes anywhere, says things that are not true, or says nonsense without end; and a port it shares with what the program
/// prints. Joining is <see cref="EspAtLogicTests"/>'.
/// </summary>
public sealed class EspAtNetLogicTests
{
    private static readonly IpAddress Far = new(10, 0, 0, 1);

    private readonly byte[] _buffer = new byte[256];

    /// <summary>The firmwares that have networking.</summary>
    public static TheoryData<EspAtFirmware> Firmwares => [EspAtFirmware.V17, EspAtFirmware.V22, EspAtFirmware.V33];

    // --- a connection

    [Theory]
    [MemberData(nameof(Firmwares))]
    public void The_first_call_sets_the_modem_up_and_a_page_is_read_to_its_end(EspAtFirmware firmware)
    {
        var (modem, net) = Joined(firmware);
        modem.Got = (link, _) =>
        {
            modem.Arrive(link, "HTTP/1.1 200 OK\r\n\r\nhello"u8.ToArray());
            modem.End(link);
        };

        var socket = net.Connect("example.com", 80, 2_000);

        Assert.Equal((4, NetError.None), (socket, net.Error));
        Assert.Equal([.. SetUp(firmware), "AT+CIPDOMAIN=\"example.com\"", "AT+CIPSTART=4,\"TCP\",\"93.184.216.34\",80"], modem.Commands);
        Assert.Equal(5, net.Write(socket, "GET /"u8, 1_000));
        Assert.Equal(24, net.Available(socket));
        Assert.True(net.IsSocketConnected(socket));                             // while bytes wait
        Assert.Equal("HTTP/1.1 200 OK\r\n\r\nhello", Encoding.ASCII.GetString([.. ReadAll(ref net, socket, 10)]));
        Assert.Equal(NetError.Closed, net.Error);
        Assert.False(net.IsSocketConnected(socket));
        Assert.Equal((0, NetError.Closed), (net.Write(socket, "x"u8, 100), net.Error));

        // closing what has ended sends nothing; the next connection needs no set-up
        modem.Commands.Clear();
        net.Close(socket);
        Assert.Equal(4, net.Connect(Far, 81, 1_000));
        net.Close(4);
        Assert.Equal(["AT+CIPSTART=4,\"TCP\",\"10.0.0.1\",81", "AT+CIPCLOSE=4"], modem.Commands);
    }

    [Theory]
    [MemberData(nameof(Firmwares))]
    public void Data_that_looks_like_the_modems_own_lines_is_read_as_data_at_every_buffer_size(EspAtFirmware firmware)
    {
        foreach (var (size, byteTime) in new[] { (1, 0), (64, 0), (64, 87), (700, 87), (4_096, 0) })
        {
            var (modem, net) = Joined(firmware);
            var data = Lookalike(size == 1 ? 300 : 5_000);
            var socket = net.Connect(Far, 7, 2_000);
            modem.ByteTime = byteTime;
            modem.Arrive(socket, data[..100]);
            modem.Arrive(socket, data[100..200]);
            modem.Arrive(socket, data[200..]);
            modem.End(socket);

            Assert.Equal(data, ReadAll(ref net, socket, size));
            Assert.Equal(NetError.Closed, net.Error);
        }
    }

    [Theory]
    [MemberData(nameof(Firmwares))]
    public void Reads_that_never_wait_get_bytes_that_trickle_in(EspAtFirmware firmware)
    {
        var (modem, net) = Joined(firmware);
        var data = Lookalike(1_500);
        modem.ByteTime = 60;
        var socket = net.Connect(Far, 7, 2_000);
        var (sent, got) = (0, new List<byte>());
        for (var end = TestClock.Milliseconds + 6_000; TestClock.Milliseconds < end;)
        {
            if (sent < data.Length)
            {
                var piece = Math.Min(130, data.Length - sent);
                modem.Arrive(socket, data[sent..(sent + piece)]);
                sent += piece;
                if (sent == data.Length)
                {
                    modem.End(socket);
                }
            }

            var read = net.Read(socket, _buffer);
            if (read < 0)
            {
                break;
            }

            got.AddRange(_buffer[..read]);
            TestClock.Milliseconds += 1;
        }

        Assert.Equal(data, got);
    }

    [Theory]
    [MemberData(nameof(Firmwares))]
    public void A_modem_that_does_not_tell_of_what_a_read_left_loses_nothing(EspAtFirmware firmware)
    {
        foreach (var tells in new[] { true, false })
        {
            var (modem, net) = Joined(firmware);
            modem.TellsAgain = tells;
            var socket = net.Connect(Far, 7, 2_000);
            modem.Arrive(socket, new byte[100]);
            modem.Arrive(socket, new byte[100]);
            modem.Arrive(socket, new byte[56]);
            var total = 0;
            int read;
            while ((read = net.Read(socket, _buffer.AsSpan(0, 128), 300)) > 0)
            {
                total += read;
            }

            Assert.Equal((256, 0, NetError.Timeout), (total, read, net.Error));
            Assert.True(net.IsSocketConnected(socket));
        }
    }

    [Theory]
    [MemberData(nameof(Firmwares))]
    public void A_long_Write_goes_in_pieces_of_2048_bytes(EspAtFirmware firmware)
    {
        var (modem, net) = Joined(firmware);
        var got = new List<byte>();
        modem.Got = (_, data) => got.AddRange(data);
        var socket = net.Connect(Far, 7, 2_000);
        modem.Lines.Clear();
        var sent = Lookalike(5_000);

        Assert.Equal(5_000, net.Write(socket, sent, 3_000));

        Assert.Equal(sent, got);
        Assert.Equal(["AT+CIPSEND=4,2048", "<2048 bytes>", "AT+CIPSEND=4,2048", "<2048 bytes>", "AT+CIPSEND=4,904", "<904 bytes>"],
            modem.Lines);
        Assert.Equal((0, NetError.None), (net.Write(socket, default, 100), net.Error));
    }

    [Theory]
    [MemberData(nameof(Firmwares))]
    public void A_send_that_fails_ends_the_connection_and_one_answered_late_counts_its_bytes(EspAtFirmware firmware)
    {
        var (modem, net) = Joined(firmware);
        var socket = net.Connect(Far, 7, 2_000);
        (modem.SendTime, modem.FailsNextSend) = (50, true);

        Assert.Equal((0, NetError.Closed), (net.Write(socket, "abc"u8, 1_000), net.Error));
        Assert.False(net.IsSocketConnected(socket));
        Assert.Equal(-1, net.Read(socket, _buffer, 100));
        net.Close(socket);

        modem.SendTime = 0;
        Assert.Equal(4, net.Connect(Far, 7, 1_000));
        modem.SendTime = 2_600;                                                 // later than the time given, and than its two seconds
        modem.Lines.Clear();
        var before = TestClock.Milliseconds;
        Assert.Equal((3, NetError.Timeout), (net.Write(4, "abc"u8, 100), net.Error));
        Assert.InRange(TestClock.Milliseconds - before, 1_900, 2_500);
        modem.SendTime = 0;
        Assert.Equal(3, net.Write(4, "def"u8, 3_000));                           // it waits for the first one's end
        Assert.Equal(["AT+CIPSEND=4,3", "<3 bytes>"], modem.Lines.Take(2));
        Assert.Equal(["AT", "AT+CIPSEND=4,3", "<3 bytes>"], modem.Lines.TakeLast(3));
    }

    [Theory]
    [MemberData(nameof(Firmwares))]
    public void When_the_prompt_is_lost_the_connection_ends_and_the_modem_answers_again(EspAtFirmware firmware)
    {
        var (modem, net) = Joined(firmware);
        var socket = net.Connect(Far, 7, 1_000);
        modem.Lost = modem.Written + (firmware == EspAtFirmware.V17 ? 6 : 8);   // the ">" after CR LF OK CR LF (CR LF)

        Assert.Equal((0, NetError.Timeout), (net.Write(socket, new byte[100], 100), net.Error));

        Assert.False(net.IsSocketConnected(socket));
        net.Close(socket);
        Assert.Equal(4, net.Connect(Far, 7, 2_000));
        Assert.Equal(3, net.Write(4, "abc"u8, 1_000));
    }

    // --- names, links and sockets

    [Theory]
    [MemberData(nameof(Firmwares))]
    public void Names_that_could_end_the_command_are_never_sent(EspAtFirmware firmware)
    {
        var (modem, net) = Joined(firmware);
        Assert.Equal(new IpAddress(93, 184, 216, 34), net.Resolve("example.com", 1_000));
        Assert.Equal((IpAddress.None, NetError.NotFound), (net.Resolve("missing.invalid", 1_000), net.Error));
        Assert.Equal((-1, NetError.NotFound), (net.Connect("missing.invalid", 80, 1_000), net.Error));
        modem.Commands.Clear();

        Assert.Equal(new IpAddress(10, 0, 2, 2), net.Resolve("10.0.2.2", 1_000));
        foreach (var bad in new[] { "a\r\nAT+RST", "a\"b", "a,b", "a\\b", "a b", "\n", "x\0y", "10.0.2.2\r\n", "é.test" })
        {
            Assert.Equal((bad, IpAddress.None, NetError.NotFound), (bad, net.Resolve(bad, 1_000), net.Error));
        }

        Assert.Equal((IpAddress.None, NetError.NotSupported), (net.Resolve(new string('a', 240), 1_000), net.Error));
        foreach (var none in new[] { null, "" })
        {
            Assert.Equal((IpAddress.None, NetError.Failed), (net.Resolve(none!, 1_000), net.Error));
        }

        Assert.Equal((IpAddress.None, NetError.Failed), (net.Resolve("example.com", 0), net.Error));
        Assert.Equal((-1, NetError.Failed), (net.Connect("example.com", 70_000, 1_000), net.Error));
        Assert.Empty(modem.Commands);

        net.Resolve(new string('b', 239), 1_000);                               // the longest: a command has 256 bytes with its CR LF
        Assert.Equal(254, Assert.Single(modem.Commands).Length);
    }

    [Theory]
    [MemberData(nameof(Firmwares))]
    public void Connections_take_the_links_from_the_highest_down_and_five_are_all(EspAtFirmware firmware)
    {
        var (modem, net) = Joined(firmware);
        modem.Accepts = port => port != 9;
        Assert.Equal((-1, NetError.Failed), (net.Connect(Far, 9, 1_000), net.Error));

        for (var link = 4; link >= 0; link--)
        {
            Assert.Equal(link, net.Connect(Far, 10, 1_000));
        }

        Assert.Equal((-1, NetError.NoSocket), (net.Connect(Far, 10, 1_000), net.Error));
        Assert.Equal((-1, NetError.NoSocket), (net.OpenUdp(), net.Error));
        net.Close(2);
        Assert.Equal(2, net.Connect(Far, 10, 1_000));
        Assert.Equal(6, net.MaxSockets);
    }

    [Theory]
    [MemberData(nameof(Firmwares))]
    public void An_answer_that_comes_after_the_time_was_up_is_not_the_next_commands(EspAtFirmware firmware)
    {
        var (modem, net) = Joined(firmware);
        net.Resolve("example.com", 1_000);
        modem.ConnectTime = 700;
        var before = TestClock.Milliseconds;
        Assert.Equal((-1, NetError.Timeout), (net.Connect(Far, 9, 200), net.Error));
        Assert.InRange(TestClock.Milliseconds - before, 200, 400);
        Assert.Equal((-1, NetError.Timeout), (net.Connect(Far, 10, 100), net.Error));
        modem.ConnectTime = 0;
        Assert.Equal(4, net.Connect(Far, 11, 3_000));                           // the late one was connected after all, and is closed first
        Assert.Equal(11, Assert.Single(modem.Links, link => link.IsOpen).Port);
        net.Close(4);

        modem.NameTime = 500;
        Assert.Equal((IpAddress.None, NetError.Timeout), (net.Resolve("example.com", 100), net.Error));
        modem.NameTime = 0;
        Assert.Equal(4, net.Connect(new IpAddress(10, 9, 8, 7), 11, 3_000));
        Assert.Equal("10.9.8.7", modem.Links[4].Ip);
    }

    [Fact]
    public void Numbers_that_are_no_socket_and_calls_before_a_network_do_nothing()
    {
        var modem = new EspAtNetModem(EspAtFirmware.V22);
        var net = new Core(new EspAtNetPort(modem));
        Assert.Equal((-1, NetError.NoNetwork), (net.Connect("10.0.0.1", 80, 100), net.Error));
        Assert.Empty(modem.Commands);
        Assert.True(net.Open(1_000));
        Assert.Equal((-1, NetError.NoNetwork), (net.Connect("10.0.0.1", 80, 100), net.Error));

        // a network's name or password with a line end would be a command of its own
        modem.Commands.Clear();
        foreach (var (network, password) in new[] { ("x\r\nAT+RST", "pw"), ("lab", "a\nb"), ("l\0b", "pw") })
        {
            Assert.False(net.Connect(network, password, 1_000));
        }

        Assert.Empty(modem.Commands);
        foreach (var socket in new[] { -1, 0, 4, 5, 6, int.MaxValue, int.MinValue })
        {
            Assert.Equal((-1, 0, 0), (net.Read(socket, _buffer), net.Write(socket, "x"u8), net.Available(socket)));
            Assert.False(net.IsSocketConnected(socket));
            Assert.Equal((default, -1), (net.Remote(socket), net.Accept(socket)));
            net.Close(socket);
        }
    }

    [Fact]
    public void A_firmware_before_1_7_joins_a_network_and_has_no_sockets()
    {
        var (modem, net) = Joined(EspAtFirmware.V16);

        Assert.Equal((-1, NetError.NotSupported), (net.Connect("example.com", 80, 1_000), net.Error));

        Assert.True(net.IsConnected);
        modem.Commands.Clear();
        Assert.Equal((-1, NetError.NotSupported), (net.Listen(80), net.Error));
        Assert.Empty(modem.Commands);                                           // asked once
    }

    // --- a server, and UDP

    [Theory]
    [MemberData(nameof(Firmwares))]
    public void A_listener_gives_each_client_its_socket_though_another_takes_the_link_of_one_that_went(EspAtFirmware firmware)
    {
        var (modem, net) = Joined(firmware);
        var listener = net.Listen(80);
        Assert.Equal((5, 80), (listener, modem.ServerPort));
        Assert.Equal((-1, NetError.NotSupported), (net.Listen(81), net.Error));
        Assert.Equal((-1, NetError.Timeout), (net.Accept(listener, 50), net.Error));
        Assert.False(net.IsSocketConnected(listener));

        modem.Client("10.0.0.7", 1234);
        modem.Arrive(0, "GET /a"u8.ToArray());
        modem.Client("10.0.0.8", 1235);
        var first = net.Accept(listener);
        Assert.Equal((0, "10.0.0.7:1234"), (first, net.Remote(first).ToString()));
        Assert.Equal(6, net.Read(first, _buffer, 100));
        var second = net.Accept(listener);
        Assert.Equal((1, "10.0.0.8:1235"), (second, net.Remote(second).ToString()));

        // the first goes, and a third gets its link before the program has closed the socket
        modem.End(0);
        modem.Client("10.0.0.9", 1236);
        modem.Arrive(0, "GET /c"u8.ToArray());
        Assert.Equal(-1, net.Read(first, _buffer, 100));
        Assert.Equal(0, net.Available(first));
        Assert.Equal(-1, net.Accept(listener));
        modem.Commands.Clear();
        net.Close(first);
        Assert.Empty(modem.Commands);                                           // the third's connection stays
        var third = net.Accept(listener);
        Assert.Equal(6, net.Read(third, _buffer, 100));
        Assert.Equal("GET /c", Encoding.ASCII.GetString(_buffer, 0, 6));

        // the program's own connection beside them; closing the listener ends a client it did not accept, and no other
        Assert.Equal(4, net.Connect(Far, 7, 1_000));
        modem.Client("10.0.0.12", 5);
        net.Close(listener);
        Assert.Equal(0, modem.ServerPort);
        Assert.DoesNotContain(modem.Links, link => link.IsOpen && link.Ip == "10.0.0.12");
        Assert.Equal((-1, NetError.Closed), (net.Accept(listener), net.Error));
        Assert.True(net.IsSocketConnected(second));
        Assert.Equal(5, net.Listen(8080));
    }

    [Theory]
    [InlineData(EspAtFirmware.V22)]
    [InlineData(EspAtFirmware.V33)]
    public void A_client_that_left_its_bytes_and_went_is_still_accepted(EspAtFirmware firmware)
    {
        var (modem, net) = Joined(firmware);
        var listener = net.Listen(80);
        modem.Client("10.0.0.10", 1);
        modem.Arrive(0, "bye"u8.ToArray());
        modem.End(0);
        modem.Client("10.0.0.11", 2);                                           // and one that went with nothing is not
        modem.End(1);

        var client = net.Accept(listener);

        Assert.Equal(3, net.Read(client, _buffer, 100));
        Assert.Equal(-1, net.Read(client, _buffer, 100));
        Assert.Equal(-1, net.Accept(listener));
    }

    [Theory]
    [MemberData(nameof(Firmwares))]
    public void Datagrams_go_both_ways_with_their_sender_and_are_cut_to_the_buffer(EspAtFirmware firmware)
    {
        var (modem, net) = Joined(firmware);
        modem.GotDatagram = (link, ip, port, data) => modem.Arrive(link, [.. "re:"u8, .. data], ip, port);
        var udp = net.OpenUdp();
        modem.Commands.Clear();
        var to = new IpEndPoint(new IpAddress(10, 0, 0, 5), 123);

        Assert.True(net.Send(udp, to, "ping"u8));

        Assert.Contains(modem.Commands, c => c.StartsWith("AT+CIPSTART=4,\"UDP\",\"10.0.0.5\",123,", StringComparison.Ordinal)
            && c.EndsWith(",2", StringComparison.Ordinal));                     // mode 2: any sender may answer
        Assert.Contains("AT+CIPSEND=4,4,\"10.0.0.5\",123", modem.Commands);
        Assert.True(modem.Links[4].LocalPort >= 49_152);
        Assert.Equal(7, net.Available(udp));
        Assert.Equal(7, net.Receive(udp, _buffer, out var from, 500));
        Assert.Equal(("re:ping", to, to), (Encoding.ASCII.GetString(_buffer, 0, 7), from, net.Remote(udp)));
        Assert.Equal((0, NetError.Timeout), (net.Receive(udp, _buffer, out from, 100), net.Error));
        Assert.Equal(default, from);

        modem.Arrive(udp, Lookalike(300), "10.0.0.6", 9);
        Assert.Equal(16, net.Receive(udp, _buffer.AsSpan(0, 16), out from, 500));
        Assert.Equal(Lookalike(300)[..16], _buffer[..16]);
        Assert.Equal("10.0.0.6:9", from.ToString());
        Assert.Equal(0, net.Receive(udp, _buffer, out _, 100));                 // the rest is dropped

        Assert.False(net.Send(udp, to, new byte[1_473]));
        Assert.Equal(NetError.Failed, net.Error);
        Assert.False(net.Send(udp, to, default));
        Assert.Equal(-1, net.Read(udp, _buffer));
        Assert.Equal((0, NetError.Closed), (net.Write(udp, "x"u8), net.Error));
        net.Close(udp);
        Assert.False(modem.Links[4].IsOpen);
    }

    [Theory]
    [MemberData(nameof(Firmwares))]
    public void A_connections_data_beside_a_UDP_socket_is_not_taken_for_a_senders_address(EspAtFirmware firmware)
    {
        var (modem, net) = Joined(firmware);
        var udp = net.OpenUdp(5353);
        Assert.Equal(0, net.Receive(udp, _buffer, out _, 50));
        Assert.Contains(modem.Commands, c => c.Contains(",\"UDP\",\"0.0.0.0\",5353,5353,2", StringComparison.Ordinal));
        var socket = net.Connect(Far, 7, 1_000);
        modem.Arrive(socket, "\"1.2.3.4\",80,x"u8.ToArray());

        Assert.Equal(14, net.Read(socket, _buffer, 500));

        Assert.Equal("\"1.2.3.4\",80,x", Encoding.ASCII.GetString(_buffer, 0, 14));
        modem.Arrive(udp, "again"u8.ToArray(), "10.0.0.7", 10);
        Assert.Equal(5, net.Receive(udp, _buffer, out var from, 500));
        if (firmware != EspAtFirmware.V17)                                      // 1.7 keeps no datagram: no sender with it
        {
            Assert.Equal("10.0.0.7:10", from.ToString());
        }
    }

    // --- a modem that does not behave

    [Theory]
    [MemberData(nameof(Firmwares))]
    public void A_modem_that_started_again_has_no_network_and_is_set_up_anew_after_the_next_join(EspAtFirmware firmware)
    {
        var (modem, net) = Joined(firmware);
        var (socket, listener) = (net.Connect(Far, 7, 1_000), net.Listen(80));

        modem.Restart();

        Assert.False(net.IsConnected);
        Assert.Equal((-1, NetError.Closed), (net.Read(socket, _buffer, 100), net.Error));
        Assert.Equal((-1, NetError.Closed), (net.Accept(listener, 100), net.Error));
        Assert.Equal((-1, NetError.NoNetwork), (net.Connect(Far, 7, 500), net.Error));
        net.Close(socket);
        net.Close(listener);
        Assert.True(net.Connect("lab", "secret", 1_000));
        modem.Commands.Clear();
        Assert.Equal(4, net.Connect(Far, 7, 1_000));
        Assert.Equal([.. SetUp(firmware), "AT+CIPSTART=4,\"TCP\",\"10.0.0.1\",7"], modem.Commands);

        // in the middle of a send, and in the middle of the set-up
        RestartAt("AT+CIPSEND");
        Assert.Equal((0, NetError.NoNetwork), (net.Write(4, "abc"u8, 1_000), net.Error));
        Assert.Equal(IpAddress.None, net.Address);
        net.Close(4);
        Assert.True(net.Connect("lab", "secret", 1_000));
        RestartAt("AT+CIPDINFO");
        Assert.Equal((-1, NetError.NoNetwork), (net.Connect(Far, 7, 1_000), net.Error));
        Assert.True(net.Connect("lab", "secret", 1_000));
        Assert.Equal(4, net.Connect(Far, 7, 1_000));

        void RestartAt(string command) => modem.Override = line =>
        {
            if (!line.StartsWith(command, StringComparison.Ordinal))
            {
                return null;
            }

            modem.Override = null;
            modem.Restart();
            return "";
        };
    }

    [Theory]
    [MemberData(nameof(Firmwares))]
    public void Every_call_to_a_modem_that_fell_silent_ends_about_two_seconds_after_its_time(EspAtFirmware firmware)
    {
        var (modem, net) = Joined(firmware);
        var (socket, listener, udp) = (net.Connect(Far, 7, 1_000), net.Listen(80), net.OpenUdp(9));
        modem.Arrive(socket, new byte[10]);
        net.Available(socket);
        modem.Silent = true;

        Ends(2_200, () => Assert.Equal(-1, net.Read(socket, _buffer, 100)));
        Ends(700, () => Assert.Equal((IpAddress.None, NetError.Timeout), (net.Resolve("example.com", 500), net.Error)));
        Ends(700, () => Assert.Equal((-1, NetError.Timeout), (net.Connect(Far, 5, 500), net.Error)));
        Ends(200, () => Assert.Equal(-1, net.Accept(listener, 100)));
        Ends(4_300, () => Assert.False(net.Send(udp, new IpEndPoint(Far, 5), "x"u8)));
        Ends(4_400, () => Assert.Equal(0, net.Receive(udp, _buffer, out _, 100)));
        Ends(2_200, () => net.Close(socket));
        Ends(2_200, () => net.Close(listener));
        Ends(2_200, () => net.Close(udp));
        Ends(1_300, () => Assert.False(net.Connect("lab", "x", 1_000)));

        static void Ends(int within, Action call)
        {
            var before = TestClock.Milliseconds;
            call();
            Assert.InRange(TestClock.Milliseconds - before, 0, within);
        }
    }

    [Theory]
    [MemberData(nameof(Firmwares))]
    public void Bytes_lost_anywhere_in_a_session_never_give_wrong_data_and_the_next_connection_works(EspAtFirmware firmware)
    {
        var data = Lookalike(600)[200..400];
        var (whole, cut) = (0, 0);
        for (var lost = 0; lost < 1_100; lost++)
        {
            foreach (var count in new[] { 1, 3 + lost % 57 })
            {
                var (modem, net) = Joined(firmware);
                (modem.Lost, modem.LostCount) = (modem.Written + lost, count);
                var first = true;
                modem.Got = (link, _) =>
                {
                    if (first)
                    {
                        first = false;
                        modem.Arrive(link, data);
                        modem.End(link);
                    }
                };
                var before = TestClock.Milliseconds;

                var socket = net.Connect("example.com", 80, 1_500);
                List<byte> got = [];
                if (socket >= 0)
                {
                    net.Write(socket, "GET"u8, 1_000);
                    got = ReadAll(ref net, socket, 90, mayStop: true);
                    net.Close(socket);
                }

                Assert.True(got.Count <= data.Length && got.SequenceEqual(data[..got.Count]), $"{count} lost at {lost}: wrong data");
                Assert.InRange(TestClock.Milliseconds - before, 0, 20_000);
                _ = got.Count == data.Length ? whole++ : cut++;
                modem.Lost = -1;
                Assert.True(net.IsConnected || net.Connect("lab", "secret", 3_000));
                Assert.True(net.Connect(Far, 7, 4_000) >= 0, $"{count} lost at {lost}: {net.Error}, {string.Join(" | ", modem.Lines.TakeLast(8))}");
            }
        }

        Assert.True(whole > 100 && cut > 100, $"{whole} whole, {cut} cut short: the losses test one side only");
    }

    [Theory]
    [InlineData(EspAtFirmware.V17)]
    [InlineData(EspAtFirmware.V33)]
    public void Lines_that_are_not_true_never_give_wrong_data_or_write_outside_the_buffer(EspAtFirmware firmware)
    {
        string[] lies =
        [
            "+IPD,4,99999999999\r\n", "+IPD,9,5\r\n", "+IPD,,\r\n", "+IPD\r\n", "+CIPRECVDATA:70000,abc\r\n", "+CIPRECVDATA:\r\n",
            "+CIPRECVLEN:1,2,3,4,5,6,7,8,9,10\r\n", "+CIPRECVLEN:-1,-1,-1,-1,99999999\r\n", "7,CLOSED\r\n", "4,CONNECT FAIL\r\n",
            "4,CLOSEDX\r\n", "+CIPDOMAIN:999.1.1.1\r\n", "+CIPSTATE:4,\"TCP\",\"1.2.3.4\",99999,1,0\r\n", "Will force to restart!!!\r\n",
            "\0\0\0\u00ff\r\n", ">", "OKAY\r\n", " OK \r\n", "0,CONNECT\r\n0,CLOSED\r\n", "+IPD,2,3:abc",
            "+IPD,3,10,\"1.2.3.4\",5:0123456789", ",,,,:::\r\n", "+++++\r\n", "SEND\r\n", "Recv 100 bytes\r\n", "\r\r\r\n\n\n",
        ];
        for (var seed = 0; seed < 300; seed++)
        {
            var random = new Random(seed);
            var (modem, net) = Joined(firmware);
            net.Resolve("example.com", 1_000);
            var data = Lookalike(600);
            var first = true;
            modem.Noise = () => random.Next(3) == 0 ? lies[random.Next(lies.Length)] : null;
            modem.Got = (link, _) =>
            {
                if (first)
                {
                    first = false;
                    modem.Arrive(link, data);
                    modem.End(link);
                }
            };
            var before = TestClock.Milliseconds;
            var socket = net.Connect("example.com", 80, 3_000);
            if (socket >= 0)
            {
                net.Write(socket, "GET"u8, 1_000);
                var got = ReadAll(ref net, socket, 100, mayStop: true);
                Assert.True(got.Count <= data.Length && got.SequenceEqual(data[..got.Count]), $"seed {seed}: wrong data");
                net.Close(socket);
            }

            var (listener, udp) = (net.Listen(80), net.OpenUdp());
            net.Accept(listener, 10);
            net.Send(udp, new IpEndPoint(Far, 5), "x"u8);
            net.Receive(udp, _buffer, out _, 50);
            net.Remote(udp);
            net.Close(udp);
            net.Close(listener);
            Assert.InRange(TestClock.Milliseconds - before, 0, 40_000);
        }
    }

    [Fact]
    public void Nonsense_without_end_does_not_keep_a_call()
    {
        var alphabet = "+IPD,CIRVATLENOKSUBY0123456789:.\"\r\n>-busy ready"u8.ToArray();
        for (var seed = 0; seed < 8; seed++)
        {
            var random = new Random(seed);
            var (modem, net) = Joined(EspAtFirmware.V22);
            net.Connect(Far, 5, 1_000);
            modem.Endless = () => random.Next(8) == 0 ? (byte)random.Next(256) : alphabet[random.Next(alphabet.Length)];
            _buffer.AsSpan().Fill(0xA5);
            for (var i = 0; i < 40; i++)
            {
                var before = TestClock.Milliseconds;
                switch (random.Next(8))
                {
                    case 0: net.Read(random.Next(-1, 7), _buffer.AsSpan(0, 16), 20); break;
                    case 1: net.Write(random.Next(-1, 7), "abc"u8, 20); break;
                    case 2: net.Connect("example.com", 80, 50); break;
                    case 3: net.Accept(5, 10); break;
                    case 4: net.Receive(random.Next(-1, 7), _buffer.AsSpan(0, 16), out _, 20); break;
                    case 5: net.Available(random.Next(-1, 7)); break;
                    case 6: net.Close(random.Next(-1, 7)); break;
                    default: net.OpenUdp(); net.Listen(80); break;
                }

                Assert.InRange(TestClock.Milliseconds - before, 0, 12_000);
                Assert.True(_buffer.AsSpan(16).IndexOfAnyExcept((byte)0xA5) < 0, "written outside the buffer");
            }
        }
    }

    // --- the console on the modem's port

    [Theory]
    [InlineData(EspAtFirmware.V17, "joining\r\n")]
    [InlineData(EspAtFirmware.V17, "one\r\ntwo\r\n")]
    [InlineData(EspAtFirmware.V17, "no line end")]
    [InlineData(EspAtFirmware.V33, "joining\r\n")]
    [InlineData(EspAtFirmware.V33, "no line end")]
    [InlineData(EspAtFirmware.V33, "\r\n")]
    public void What_the_program_prints_between_the_calls_on_a_shared_port_does_not_disturb_them(EspAtFirmware firmware, string text)
    {
        var modem = new EspAtNetModem(firmware) { ByteTime = 87 };
        var net = new Core(new EspAtNetPort(modem), shared: true);
        void Print()
        {
            foreach (var b in Encoding.ASCII.GetBytes(text))                    // the modem takes it for commands
            {
                modem.WriteByte(b);
            }
        }

        Print();
        Assert.True(net.Open(2_000));
        Print();
        Assert.True(net.Connect("lab", "secret", 3_000));
        Print();
        modem.Got = (link, _) =>
        {
            modem.Arrive(link, Lookalike(200));
            modem.End(link);
        };
        var socket = net.Connect("example.com", 80, 3_000);
        Assert.Equal(4, socket);
        Print();
        Assert.Equal(3, net.Write(socket, "GET"u8, 1_000));
        var got = new List<byte>();
        int read;
        do
        {
            Print();
            read = net.Read(socket, _buffer.AsSpan(0, 64), 2_000);
            got.AddRange(_buffer[..Math.Max(read, 0)]);
        }
        while (read > 0);
        Assert.Equal(-1, read);
        Assert.Equal(Lookalike(200), got);
        Print();
        net.Close(socket);
        Print();
        Assert.Equal(5, net.Listen(80));
    }

    // --- helpers

    private static (EspAtNetModem Modem, Core Net) Joined(EspAtFirmware firmware)
    {
        var modem = new EspAtNetModem(firmware);
        var net = new Core(new EspAtNetPort(modem));
        Assert.True(net.Open(1_000) && net.Connect("lab", "secret", 1_000));
        modem.Commands.Clear();
        modem.Lines.Clear();
        return (modem, net);
    }

    /// <summary>What the first networking call sends: AT+CIPRECVMODE only where AT+CIPRECVTYPE is not known.</summary>
    private static string[] SetUp(EspAtFirmware firmware) =>
    [
        "ATE0", "AT+CIPSERVER=0,1", "AT+CIPCLOSE=5", "AT+CIPMUX=1", "AT+CIPDINFO=0", "AT+CIPRECVTYPE=5,1",
        .. firmware == EspAtFirmware.V33 ? Array.Empty<string>() : ["AT+CIPRECVMODE=1"],
    ];

    /// <summary>Reads to the end, or with <paramref name="mayStop"/> until a read fails or gives nothing; the bytes behind the span stay.</summary>
    private static List<byte> ReadAll(ref Core net, int socket, int size, bool mayStop = false)
    {
        var buffer = new byte[size + 8];
        buffer.AsSpan(size).Fill(0xA5);
        List<byte> got = [];
        int read;
        while ((read = net.Read(socket, buffer.AsSpan(0, size), 1_500)) > 0)
        {
            got.AddRange(buffer[..read]);
        }

        Assert.True(mayStop || read == -1, $"the read ended with {read}, {net.Error}");
        Assert.True(buffer.AsSpan(size).IndexOfAnyExcept((byte)0xA5) < 0, "written outside the buffer");
        return got;
    }

    /// <summary>Data full of what the modem itself says.</summary>
    private static byte[] Lookalike(int count)
    {
        var text = ("\r\nOK\r\n+IPD,0,5:abcde\r\n0,CLOSED\r\nERROR\r\nSEND OK\r\nready\r\n>\r\n+CIPRECVDATA:9,\"1.2.3.4\",80,x\r\n"
            + "4,CLOSED\r\nbusy p...\r\n+++");
        var random = new Random(1);
        return [.. Enumerable.Range(0, count).Select(i => i % 400 < text.Length ? (byte)text[i % 400] : (byte)random.Next(256))];
    }
}
