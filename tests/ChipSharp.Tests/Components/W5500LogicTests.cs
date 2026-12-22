extern alias clocked;

using System.Text;
using clocked::ChipSharp.Components;
using ChipSharp.Hardware;
using Net = clocked::ChipSharp.Components.W5500Core<ChipSharp.Tests.Components.W5500ModelDevice>;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' W5500 on .NET, over a register-level model of the chip on a network of scripted hosts
/// (<see cref="W5500Model"/>), whose time is the test's: opening it, and a chip that is not there, goes away or starts
/// again; TCP both ways, refused, reset, with a full memory and with the cable out; a listener and its callers; UDP; an
/// address from a DHCP server, renewed, rebound, lost, declined and refused; names from a name server, forged and hostile
/// answers among them; and the identifiers' cipher against its published vector. After each test the driver has done nothing
/// the datasheet forbids.
/// </summary>
public sealed class W5500LogicTests
{
    private static readonly byte[] Mac = [2, 0, 0, 10, 20, 30];
    private static readonly IpAddress Own = new(192, 168, 1, 50);
    private static readonly IpAddress Router = new(192, 168, 1, 1);
    private static readonly IpAddress Host = new(192, 168, 1, 9);

    private readonly Lan _lan = new();
    private readonly W5500Model _chip;
    private readonly byte[] _buffer = new byte[5_000];

    public W5500LogicTests()
    {
        TestClock.Microseconds = 1_000_000;
        _chip = new W5500Model(_lan);
    }

    // --- the chip

    [Fact]
    public void Open_finds_the_chip_and_gives_it_its_hardware_address()
    {
        var net = new Net(new W5500ModelDevice(_chip));
        Assert.False(net.IsOpen);

        Assert.True(net.Open(Mac));

        Assert.Equal(NetError.None, net.Error);
        Assert.True(net.IsOpen && net.IsLinked);
        Assert.Equal(Mac, _chip.Common[9..15]);
        Assert.Equal(IpAddress.None, net.Address);
        Assert.Equal((-1, NetError.NoNetwork), (net.Connect(Host, 80, 100), net.Error));     // no address yet
        AssertClean();
    }

    [Theory]
    [InlineData(1, 2, 3, 4, 5, 6)]            // the lowest bit of the first byte: a group's address
    [InlineData(0, 0, 0, 0, 0, 0)]
    [InlineData(2, 1)]
    public void A_hardware_address_that_is_none_is_refused(params int[] mac)
    {
        var net = new Net(new W5500ModelDevice(_chip));

        Assert.False(net.Open([.. mac.Select(b => (byte)b)]));

        Assert.Equal(NetError.Failed, net.Error);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0xFF)]
    [InlineData(4)]                          // what the version register would say, on every byte
    public void With_no_chip_Open_is_false_soon(int floating)
    {
        _chip.Present = false;
        _chip.Floating = (byte)floating;
        var net = new Net(new W5500ModelDevice(_chip));
        var before = TestClock.Milliseconds;

        Assert.False(net.Open(Mac));

        Assert.Equal(NetError.NoNetwork, net.Error);
        Assert.InRange(TestClock.Milliseconds - before, 0, 100);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0xFF)]
    [InlineData(0x17)]                       // each a socket's state: connected, UDP, listening
    [InlineData(0x22)]
    [InlineData(0x14)]
    public void With_a_chip_that_went_away_every_call_ends_and_there_is_no_network(int floating)
    {
        _lan.Add("192.168.1.9").Tcp[80] = _ => { };
        var net = Opened();
        var (socket, udp, listener) = (net.Connect(Host, 80), net.OpenUdp(5000), net.Listen(80));
        Assert.True(socket >= 0 && udp >= 0 && listener >= 0);
        _chip.Present = false;
        _chip.Floating = (byte)floating;
        var before = TestClock.Milliseconds;

        net.Read(socket, _buffer, 50);
        net.Write(socket, _buffer.AsSpan(0, 100), 50);
        net.Available(socket);
        net.Receive(udp, _buffer, out _, 50);
        net.Send(udp, new IpEndPoint(Host, 9), _buffer.AsSpan(0, 100));
        net.Accept(listener, 50);
        net.Resolve("a.test", 50);
        net.RequestAddress(50);
        net.Close(socket);
        net.Close(udp);
        net.Close(listener);

        Assert.InRange(TestClock.Milliseconds - before, 0, 8_000);
        Assert.False(net.KeepAddress());
        Assert.Equal((-1, NetError.NoNetwork), (net.Connect(Host, 80, 50), net.Error));
    }

    [Fact]
    public void A_chip_that_started_again_has_lost_its_sockets_and_address_and_can_be_opened_again()
    {
        var router = _lan.Add("192.168.1.1");
        router.Tcp[80] = _ => { };
        _ = new DhcpServer(router, "192.168.1.42");
        var net = new Net(new W5500ModelDevice(_chip));
        Assert.True(net.Open(Mac) && net.RequestAddress());
        var (socket, listener, udp) = (net.Connect(Router, 80), net.Listen(80), net.OpenUdp(9));

        _chip.PowerOn();

        Assert.False(net.IsOpen);
        Assert.False(net.KeepAddress());
        Assert.Equal((-1, NetError.Closed), (net.Read(socket, _buffer, 1_000), net.Error));
        Assert.Equal((-1, NetError.Closed), (net.Accept(listener, 1_000), net.Error));
        Assert.Equal((0, NetError.Closed), (net.Receive(udp, _buffer, out _, 1_000), net.Error));
        Assert.Equal((-1, NetError.NoNetwork), (net.Connect(Router, 80), net.Error));
        Assert.False(net.RequestAddress(100));
        Assert.True(net.Open(Mac) && net.RequestAddress());
        Assert.True(net.Connect(Router, 80) >= 0);
        AssertClean();
    }

    // --- TCP, the program calling

    [Theory]
    [InlineData(1)]
    [InlineData(1_460)]
    [InlineData(2_048)]
    [InlineData(2_049)]
    [InlineData(20_000)]
    public void Bytes_go_there_and_come_back_whole(int count)
    {
        _lan.Add("192.168.1.9").Tcp[80] = peer => peer.DataCame = (p, data) => p.Send(data);
        var net = Opened();
        var socket = net.Connect("192.168.1.9", 80);
        Assert.Equal(new IpEndPoint(Host, 80), net.Remote(socket));
        var data = Random(count);
        var back = new List<byte>();
        for (var sent = 0; back.Count < count;)
        {
            sent += net.Write(socket, data.AsSpan(sent, Math.Min(700, count - sent)), 2_000);
            var read = net.Read(socket, _buffer.AsSpan(0, 333), sent < count ? 0 : 1_000);
            Assert.True(read >= 0 && (read > 0 || sent < count), $"{back.Count} back of {sent} sent: {net.Error}");
            back.AddRange(_buffer[..read]);
        }

        Assert.Equal(data, back);
        AssertClean();
    }

    [Fact]
    public void After_the_other_ends_close_the_bytes_that_wait_come_first_and_the_program_can_still_send()
    {
        Peer? peer = null;
        _lan.Add("192.168.1.9").Tcp[80] = p => peer = p;
        var net = Opened();
        var socket = net.Connect(Host, 80);
        Assert.Equal((0, NetError.Timeout), (net.Read(socket, _buffer), net.Error));
        peer!.Send("last"u8);
        peer.End();
        _lan.Run(2_000);

        Assert.True(net.IsConnected(socket));                                   // while bytes wait
        Assert.Equal(2, net.Read(socket, _buffer.AsSpan(0, 2)));
        Assert.Equal(2, net.Read(socket, _buffer));
        Assert.False(net.IsConnected(socket));
        Assert.Equal((-1, NetError.Closed), (net.Read(socket, _buffer, 100), net.Error));
        Assert.Equal(1, net.Write(socket, "x"u8));
        net.Close(socket);
        _lan.Run(5_000);
        Assert.Equal("x"u8, peer.Received.ToArray());
        Assert.True(peer.FinReceived);
        Assert.Equal((-1, NetError.Closed), (net.Read(socket, _buffer), net.Error));         // the number is nobody's now
        AssertClean();
    }

    [Fact]
    public void A_connection_that_is_refused_not_answered_or_goes_nowhere_says_so_in_its_time()
    {
        _lan.Add("192.168.1.9");
        _lan.Add("192.168.1.10").Silent = true;
        var net = Opened();

        Assert.Equal((-1, NetError.Refused), (net.Connect(Host, 81), net.Error));

        var before = TestClock.Milliseconds;
        Assert.Equal((-1, NetError.Timeout), (net.Connect(new IpAddress(192, 168, 1, 77), 80), net.Error));   // nobody there
        Assert.InRange(TestClock.Milliseconds - before, 1_700, 2_000);                                        // ARP's nine tries

        before = TestClock.Milliseconds;
        Assert.Equal((-1, NetError.Timeout), (net.Connect(new IpAddress(192, 168, 1, 10), 80, 700), net.Error));
        Assert.InRange(TestClock.Milliseconds - before, 690, 720);

        foreach (var (port, timeout) in new[] { (0, 100), (65_536, 100), (-1, 100), (80, 0), (80, -5) })
        {
            Assert.Equal((-1, NetError.Failed), (net.Connect(Host, port, timeout), net.Error));
        }

        Assert.Equal((-1, NetError.Failed), (net.Connect(IpAddress.None, 80), net.Error));
        AssertClean();
    }

    [Fact]
    public void A_reset_ends_the_connection_both_ways()
    {
        Peer? peer = null;
        _lan.Add("192.168.1.9").Tcp[80] = p => peer = p;
        var net = Opened();
        var socket = net.Connect(Host, 80);
        peer!.Reset();
        _lan.Run(1_000);

        Assert.Equal((-1, NetError.Closed), (net.Read(socket, _buffer, 1_000), net.Error));
        Assert.Equal((0, NetError.Closed), (net.Write(socket, "x"u8), net.Error));
        AssertClean();
    }

    [Fact]
    public void A_shut_window_leaves_the_chips_2048_bytes_and_a_timeout_and_nothing_is_sent_twice()
    {
        Peer? peer = null;
        _lan.Add("192.168.1.9").Tcp[80] = p => (peer = p).Window = 300;
        var net = Opened();
        var socket = net.Connect(Host, 80);
        var data = Random(3_000);

        Assert.Equal((2_048, NetError.Timeout), (net.Write(socket, data, 500), net.Error));
        peer!.OpenWindow();
        Assert.Equal(952, net.Write(socket, data.AsSpan(2_048), 5_000));
        net.Close(socket);
        _lan.Run(5_000);

        Assert.Equal(data, peer.Received);
        Assert.True(peer.FinReceived);
        AssertClean();
    }

    [Fact]
    public void A_SEND_that_stops_short_is_gone_on_with()
    {
        Peer? peer = null;
        _lan.Add("192.168.1.9").Tcp[80] = p => peer = p;
        _chip.PartialSend = 137;
        var net = Opened();
        var socket = net.Connect(Host, 80);
        var data = Random(5_000);

        Assert.Equal(5_000, net.Write(socket, data));
        net.Close(socket);
        _lan.Run(5_000);

        Assert.Equal(data, peer!.Received);
        AssertClean();
    }

    [Fact]
    public void With_the_cable_out_a_connection_ends_when_the_chip_gives_up_and_a_new_one_says_no_network()
    {
        _lan.Add("192.168.1.9").Tcp[80] = _ => { };
        var net = Opened();
        var socket = net.Connect(Host, 80);
        _chip.Link = false;

        Assert.False(net.IsLinked);
        Assert.Equal(3, net.Write(socket, "abc"u8));
        Assert.True(net.IsConnected(socket));                                   // nobody knows yet
        Assert.Equal((-1, NetError.NoNetwork), (net.Connect(Host, 80), net.Error));
        Assert.Equal((IpAddress.None, NetError.NoNetwork), (net.Resolve("a.test"), net.Error));
        _chip.Sockets.Single(s => s.State == 0x17).TimeOut();
        Assert.Equal((-1, NetError.Closed), (net.Read(socket, _buffer, 100), net.Error));
        AssertClean();
    }

    // --- TCP, the program called

    [Fact]
    public void A_listener_takes_seven_clients_keeps_its_number_and_has_the_next_one_wait()
    {
        _lan.Add("192.168.1.9");
        var net = Opened();
        var listener = net.Listen(80);
        Assert.Equal((-1, NetError.InUse), (net.Listen(80), net.Error));
        Assert.False(net.IsConnected(listener));
        var before = TestClock.Milliseconds;
        Assert.Equal((-1, NetError.Timeout), (net.Accept(listener, 300), net.Error));
        Assert.InRange(TestClock.Milliseconds - before, 290, 310);

        var clients = new List<(Peer Peer, int Socket)>();
        for (var i = 0; i < 7; i++)
        {
            var peer = Call(4000 + i);
            var socket = net.Accept(listener, 1_000);
            Assert.True(socket >= 0 && socket != listener && clients.All(c => c.Socket != socket), $"client {i}: {socket} {net.Error}");
            Assert.Equal(new IpEndPoint(Host, 4000 + i), net.Remote(socket));
            clients.Add((peer, socket));
        }

        Call(5000);
        _lan.Run(1_000);
        Assert.Equal((-1, NetError.NoSocket), (net.Accept(listener), net.Error));
        Assert.Equal((-1, NetError.NoSocket), (net.OpenUdp(), net.Error));
        foreach (var (peer, socket) in clients)
        {
            peer.Send(Encoding.ASCII.GetBytes($"I am {peer.Port}"));
            var read = net.Read(socket, _buffer, 100);
            net.Write(socket, _buffer.AsSpan(0, read));
            net.Close(socket);
        }

        _lan.Run(5_000);
        Assert.All(clients, c => Assert.Equal($"I am {c.Peer.Port}", Encoding.ASCII.GetString([.. c.Peer.Received])));
        Assert.All(clients, c => Assert.True(c.Peer.FinReceived));
        Assert.Equal(5000, net.Remote(net.Accept(listener)).Port);              // the one that waited
        AssertClean();
    }

    [Fact]
    public void Three_hundred_callers_in_a_row_each_get_their_page_though_some_go_away_or_never_close()
    {
        _lan.Add("192.168.1.9");
        var net = Opened();
        var listener = net.Listen(80);
        var page = Random(600);
        for (var i = 0; i < 300; i++)
        {
            var peer = Call(6000 + i, p =>
            {
                p.NeverCloses = i % 5 == 0;
                p.Opened = o =>
                {
                    o.Send("GET"u8);
                    if (i % 3 == 0)
                    {
                        o.End();
                    }
                };
            });
            if (i % 7 == 1)                                                     // gone before the program looks
            {
                _lan.Run(500);
                peer.Reset();
                _lan.Run(500);
                Assert.Equal(-1, net.Accept(listener, 50));
                continue;
            }

            var socket = net.Accept(listener, 50);
            Assert.True(socket >= 0, $"caller {i}: {net.Error}");
            Assert.Equal(3, net.Read(socket, _buffer, 100));
            Assert.Equal(600, net.Write(socket, page));
            net.Close(socket);
            _lan.Run(3_000);
            Assert.Equal(page, peer.Received);
        }

        net.Close(listener);
        _lan.Run(1_000);
        var late = Call(7000);
        _lan.Run(1_000);
        Assert.True(late.Refused);
        Assert.Equal((-1, NetError.Closed), (net.Accept(listener), net.Error));
        AssertClean();
    }

    // --- UDP

    [Theory]
    [InlineData(1)]
    [InlineData(29)]
    [InlineData(1_472)]
    public void A_datagram_goes_from_the_sockets_port_and_the_answer_says_who_sent_it(int count)
    {
        Datagram? got = null;
        _lan.Add("192.168.1.9").Udp[9000] = d =>
        {
            got = d;
            d.Answer([.. d.Data, (byte)'!']);
        };
        var net = Opened();
        var socket = net.OpenUdp(5000);
        Assert.Equal((-1, NetError.InUse), (net.OpenUdp(5000), net.Error));
        var data = Random(count);

        Assert.True(net.Send(socket, new IpEndPoint(Host, 9000), data));
        Assert.Equal(count + 1, net.Receive(socket, _buffer, out var from, 1_000));

        Assert.Equal(data, got!.Data);
        Assert.Equal((Own.Value, 5000), (got.From, got.FromPort));
        Assert.Equal(new IpEndPoint(Host, 9000), from);
        Assert.Equal(from, net.Remote(socket));
        Assert.Equal(data, _buffer[..count]);
        AssertClean();
    }

    [Fact]
    public void Datagrams_that_wait_come_one_by_one_cut_to_the_buffer_and_an_empty_one_is_no_timeout()
    {
        var net = Opened();
        var socket = net.OpenUdp(5000);
        for (var i = 0; i < 3; i++)
        {
            _chip.Arrive(Lan.Ip("10.0.0.1"), 70 + i, Own.Value, 5000, Random(100 + i));
        }

        Assert.Equal(303, net.Available(socket));
        Assert.Equal(10, net.Receive(socket, _buffer.AsSpan(0, 10), out var from));
        Assert.Equal(70, from.Port);
        Assert.Equal(101, net.Receive(socket, _buffer, out _));                  // whole: the rest of the first is dropped
        Assert.Equal(102, net.Receive(socket, _buffer, out _));

        _chip.Arrive(1, 2, Own.Value, 5000, []);
        Assert.Equal((0, NetError.None), (net.Receive(socket, _buffer, out from), net.Error));
        Assert.Equal(2, from.Port);
        Assert.Equal((0, NetError.Timeout), (net.Receive(socket, _buffer, out from), net.Error));
        Assert.Equal(default, from);
        AssertClean();
    }

    [Fact]
    public void A_datagram_nobody_can_get_is_unreachable_and_leaves_nothing_in_the_next_one()
    {
        List<byte[]> got = [];
        _lan.Add("192.168.1.9").Udp[9000] = d => got.Add(d.Data);
        var net = Opened();
        var socket = net.OpenUdp(5000);
        var to = new IpEndPoint(Host, 9000);

        Assert.False(net.Send(socket, new IpEndPoint(new IpAddress(192, 168, 1, 99), 9), "gone"u8));
        Assert.Equal(NetError.Unreachable, net.Error);
        Assert.True(net.Send(socket, to, "next"u8));
        _lan.Run(3_000);
        Assert.Equal("next"u8, Assert.Single(got));

        foreach (var length in new[] { 0, 1_473 })
        {
            Assert.False(net.Send(socket, to, new byte[length]));
            Assert.Equal(NetError.Failed, net.Error);
        }

        Assert.False(net.Send(socket, new IpEndPoint(Host, 0), "x"u8));
        AssertClean();
    }

    [Fact]
    public void A_broken_header_in_the_receive_memory_is_passed_and_the_next_datagram_comes()
    {
        var net = Opened();
        var socket = net.OpenUdp(5000);
        var hardware = _chip.Sockets.Single(s => s.Port == 5000);
        foreach (var broken in new byte[][] { [1, 2, 3, 4, 5, 6, 0xFF, 0xFF, 9, 9, 9], [1, 2, 3] })
        {
            hardware.Put(broken);
            Assert.Equal(0, net.Receive(socket, _buffer, out _, 50));
            _chip.Arrive(9, 9, Own.Value, 5000, [1, 2]);
            Assert.Equal(2, net.Receive(socket, _buffer, out _, 50));
        }
    }

    // --- an address from the network

    [Fact]
    public void A_DHCP_server_gives_the_address_mask_gateway_and_name_server()
    {
        var server = new DhcpServer(_lan.Add("192.168.1.1"), "192.168.1.42");
        var net = new Net(new W5500ModelDevice(_chip));
        Assert.True(net.Open(Mac));

        Assert.True(net.RequestAddress());

        Assert.Equal((new IpAddress(192, 168, 1, 42), new IpAddress(255, 255, 255, 0), Router, Router),
            (net.Address, net.SubnetMask, net.Gateway, net.NameServer));
        Assert.True(net.KeepAddress());
        Assert.Equal([DhcpServer.Discover, DhcpServer.Request], server.Kinds);
        Assert.All(server.Seen, seen =>
        {
            Assert.Equal((300, uint.MaxValue, 0u), (seen.Message.Length, seen.To, seen.From));
            Assert.Equal([1, 1, 6, 0], seen.Message[..4]);                      // BOOTREQUEST, Ethernet, six bytes, no hops
            Assert.Equal(0x80, seen.Message[10]);                               // answer to everybody: it has no address
            Assert.Equal(Mac, seen.Message[28..34]);
            Assert.Equal([1, .. Mac], DhcpServer.Options(seen.Message)[61]);    // the client identifier
        });
        Assert.Equal(server.Seen[0].Message[4..8], server.Seen[1].Message[4..8]);   // one exchange, one xid
        Assert.False(DhcpServer.Options(server.Seen[0].Message).ContainsKey(54));
        var request = DhcpServer.Options(server.Seen[1].Message);
        Assert.Equal([192, 168, 1, 42], request[50]);
        Assert.Equal([192, 168, 1, 1], request[54]);
        Assert.Equal((2_000, 8), (_chip.RetryTime, _chip.RetryCount));          // as they were, after the look for the address
        Assert.All(_chip.Sockets, socket => Assert.Equal(0, socket.State));
        AssertClean();
    }

    [Fact]
    public void Without_a_server_the_request_ends_in_its_time_and_KeepAddress_goes_on_asking()
    {
        var host = _lan.Add("192.168.1.1");
        var net = new Net(new W5500ModelDevice(_chip));
        Assert.True(net.Open(Mac));
        var before = TestClock.Milliseconds;
        Assert.False(net.RequestAddress(5_000));
        Assert.Equal(NetError.Timeout, net.Error);
        Assert.InRange(TestClock.Milliseconds - before, 4_990, 5_100);

        var server = new DhcpServer(host, "192.168.1.42") { Lost = 2 };
        for (var i = 0; i < 600 && !net.KeepAddress(); i++)
        {
            _lan.Run(100_000);
        }

        Assert.Equal(new IpAddress(192, 168, 1, 42), net.Address);
        Assert.True(server.Seen.Count >= 4);
        AssertClean();
    }

    [Fact]
    public void An_address_that_another_device_has_is_declined_and_the_next_is_asked_for_after_ten_seconds()
    {
        var server = new DhcpServer(_lan.Add("192.168.1.1"), "192.168.1.42");
        _lan.Add("192.168.1.42");
        var net = new Net(new W5500ModelDevice(_chip));
        Assert.True(net.Open(Mac));

        Assert.False(net.RequestAddress(8_000));

        Assert.Equal([DhcpServer.Discover, DhcpServer.Request, DhcpServer.Decline], server.Kinds);
        var decline = DhcpServer.Options(server.Seen[2].Message);
        Assert.True(decline.ContainsKey(50) && decline.ContainsKey(54) && !decline.ContainsKey(55));   // RFC 2131, table 5
        Assert.Equal(IpAddress.None, net.Address);

        server.Offer = Lan.Ip("192.168.1.43");
        for (var i = 0; i < 1_200 && !net.KeepAddress(); i++)
        {
            _lan.Run(50_000);
        }

        Assert.Equal(new IpAddress(192, 168, 1, 43), net.Address);
        Assert.True(server.Seen[3].At - server.Seen[2].At >= 10_000_000);        // RFC 2131, 3.1, item 5
        AssertClean();
    }

    [Fact]
    public void A_server_that_refuses_is_not_asked_in_a_storm()
    {
        var server = new DhcpServer(_lan.Add("192.168.1.1"), "192.168.1.42") { Refuses = true };
        var net = new Net(new W5500ModelDevice(_chip));
        Assert.True(net.Open(Mac));

        Assert.False(net.RequestAddress(7_000));
        Assert.InRange(server.Seen.Count, 4, 10);

        server.Refuses = false;
        server.Lease = 1;                                                       // nor for a lease of a second
        Assert.True(net.RequestAddress());
        server.Seen.Clear();
        KeepFor(ref net, 20, () => false);
        Assert.InRange(server.Seen.Count, 1, 80);
        AssertClean();
    }

    [Fact]
    public void An_address_is_renewed_at_half_its_lease_from_its_server_rebound_at_seven_eighths_and_then_lost()
    {
        var router = _lan.Add("192.168.1.1");
        var server = new DhcpServer(router, "192.168.1.42") { Lease = 1_000 };
        var net = new Net(new W5500ModelDevice(_chip));
        Assert.True(net.Open(Mac) && net.RequestAddress());
        var asked = server.Seen[^1].At;
        server.Seen.Clear();

        KeepFor(ref net, 900, () => server.Seen.Count > 0);
        var renewal = server.Seen[0];
        Assert.InRange(renewal.At - asked, 500_000_000, 502_000_000);
        Assert.Equal((router.Address, Lan.Ip("192.168.1.42")), (renewal.To, renewal.From));
        Assert.Equal([192, 168, 1, 42], renewal.Message[12..16]);               // ciaddr
        Assert.Equal(0, renewal.Message[10]);
        var options = DhcpServer.Options(renewal.Message);
        Assert.False(options.ContainsKey(50) || options.ContainsKey(54));       // RFC 2131, 4.3.2 and table 5

        // the server falls silent: asked at T1 and later, everybody at T2, the end after the lease
        _lan.Run(5_000);
        Assert.True(net.KeepAddress());
        var udp = net.OpenUdp(5000);
        server.Mute = true;
        server.Seen.Clear();
        KeepFor(ref net, 1_100, () => net.Address == IpAddress.None);
        Assert.InRange(TestClock.Microseconds - renewal.At, 1_000_000_000, 1_002_000_000);
        Assert.InRange(server.Seen.First(s => s.To == router.Address).At - renewal.At, 500_000_000, 502_000_000);
        Assert.InRange(server.Seen.First(s => s.To == uint.MaxValue).At - renewal.At, 875_000_000, 877_000_000);
        Assert.Equal(0u, _chip.Address);
        Assert.Equal((0, NetError.Closed), (net.Receive(udp, _buffer, out _), net.Error));
        net.Close(udp);

        // and it comes back by itself, by the server's own times
        (server.Mute, server.Offer, server.T1, server.T2) = (false, Lan.Ip("192.168.1.60"), 100, 300);
        KeepFor(ref net, 200, () => net.Address != IpAddress.None);
        Assert.Equal(new IpAddress(192, 168, 1, 60), net.Address);
        asked = server.Seen[^1].At;
        server.Seen.Clear();
        KeepFor(ref net, 400, () => server.Seen.Count > 0);
        Assert.InRange(server.Seen[0].At - asked, 100_000_000, 102_000_000);
        AssertClean();
    }

    [Fact]
    public void A_lease_for_ever_is_never_asked_for_again_and_one_of_40_days_is_renewed_across_the_clocks_wrap()
    {
        const long HalfDay = 43_200_000_000;
        var server = new DhcpServer(_lan.Add("192.168.1.1"), "192.168.1.42") { Lease = uint.MaxValue };
        var net = new Net(new W5500ModelDevice(_chip));
        Assert.True(net.Open(Mac) && net.RequestAddress());
        server.Seen.Clear();
        for (var i = 0; i < 200; i++)
        {
            _lan.Run(HalfDay);
            Assert.True(net.KeepAddress());
        }

        Assert.Empty(server.Seen);

        server.Lease = 40 * 86_400;
        Assert.True(net.RequestAddress());
        var asked = server.Seen[^1].At;
        server.Seen.Clear();
        for (var i = 0; i < 82 && server.Seen.Count == 0; i++)
        {
            _lan.Run(HalfDay);
            net.KeepAddress();
        }

        Assert.Equal(20, (server.Seen[0].At - asked) / (2 * HalfDay));
        AssertClean();
    }

    [Fact]
    public void A_listener_outlives_its_address_and_its_clients_do_not()
    {
        var server = new DhcpServer(_lan.Add("192.168.1.1"), "192.168.1.42") { Lease = 60 };
        var net = new Net(new W5500ModelDevice(_chip));
        Assert.True(net.Open(Mac) && net.RequestAddress());
        var listener = net.Listen(80);
        _chip.Call(Router.Value, 4000, 80);
        var client = net.Accept(listener, 100);
        Assert.True(client >= 0);

        server.Mute = true;
        KeepFor(ref net, 70, () => net.Address == IpAddress.None);
        Assert.Equal(-1, net.Read(client, _buffer));
        Assert.Equal((-1, NetError.Timeout), (net.Accept(listener), net.Error));
        net.Close(client);

        server.Mute = false;
        KeepFor(ref net, 70, () => net.Address != IpAddress.None);
        _chip.Call(Router.Value, 4001, 80);
        client = net.Accept(listener, 100);
        Assert.Equal(4001, net.Remote(client).Port);
        AssertClean();
    }

    [Fact]
    public void An_offer_from_somebody_else_or_of_another_exchange_does_not_count()
    {
        var server = new DhcpServer(_lan.Add("192.168.1.1"), "192.168.1.42");
        byte[] Forged(byte[] answer, Action<byte[]> change)
        {
            var forged = answer.ToArray();
            (forged[16], forged[17], forged[18], forged[19]) = (192, 168, 1, 66);
            change(forged);
            return forged;
        }

        foreach (var forge in new Action<Datagram, byte[]>[]
        {
            (d, m) => d.Answer(Forged(m, f => f[4] ^= 1), Router.Value, 67, 50, uint.MaxValue, 68),           // another xid
            (d, m) => d.Answer(Forged(m, f => f[28] ^= 2), Router.Value, 67, 50, uint.MaxValue, 68),          // another's address
            (d, m) => d.Answer(Forged(m, f => f[0] = 1), Router.Value, 67, 50, uint.MaxValue, 68),            // a request
            (d, m) => d.Answer(Forged(m, f => f[236] = 0), Router.Value, 67, 50, uint.MaxValue, 68),          // no cookie
            (d, m) => d.Answer(Forged(m, _ => { }), Router.Value, 6767, 50, uint.MaxValue, 68),               // another port
        })
        {
            var net = new Net(new W5500ModelDevice(_chip));
            Assert.True(net.Open(Mac));
            server.Before = forge;
            Assert.True(net.RequestAddress());
            Assert.Equal(new IpAddress(192, 168, 1, 42), net.Address);
        }

        AssertClean();
    }

    [Fact]
    public void No_changed_answer_of_a_DHCP_server_keeps_the_program_or_gives_an_address_no_device_can_have()
    {
        var server = new DhcpServer(_lan.Add("192.168.1.1"), "192.168.1.42");
        var random = new Random(11);
        server.Change = (_, answer) => random.Next(3) == 0 ? answer : ChangedBytes.Of(answer, random);
        var net = new Net(new W5500ModelDevice(_chip));
        Assert.True(net.Open(Mac));
        var given = 0;
        for (var i = 0; i < 1_500; i++)
        {
            server.Lease = (uint)random.Next(2, 100_000);
            var before = TestClock.Milliseconds;
            given += net.RequestAddress(1_500) ? 1 : 0;
            Assert.InRange(TestClock.Milliseconds - before, 0, 4_000);
            _lan.Run(random.Next(3_000_000));
            net.KeepAddress();
            Assert.False(net.Address != IpAddress.None && net.Address.Value >> 24 is 0 or 127 or >= 224, $"{net.Address}");
        }

        Assert.InRange(given, 100, 1_400);
        server.Change = null;
        Assert.True(net.RequestAddress());
        AssertClean();
    }

    // --- names

    [Fact]
    public void Names_are_looked_up_through_aliases_in_any_order_and_case()
    {
        var label = new string('a', 63);
        var longest = string.Join('.', label, label, label, new string('b', 61));
        Assert.Equal(253, longest.Length);
        var server = Dns(new()
        {
            ["a.test"] = "1.2.3.4", ["b.test"] = "=c.test", ["c.test"] = "=d.test", ["d.test"] = "5.6.7.8,9.9.9.9",
            ["empty.test"] = "=nowhere.test", ["loop.test"] = "=loop2.test", ["loop2.test"] = "=loop.test", [longest] = "7.7.7.7",
            ["zero.test"] = "0.0.0.0",
        });
        var net = Opened();

        Assert.Equal(new IpAddress(1, 2, 3, 4), net.Resolve("a.test"));
        Assert.Equal(new IpAddress(1, 2, 3, 4), net.Resolve("A.TeSt."));
        Assert.Equal(new IpAddress(5, 6, 7, 8), net.Resolve("b.test"));
        server.Reverses = true;
        Assert.Equal(new IpAddress(9, 9, 9, 9), net.Resolve("b.test"));
        (server.Reverses, server.Compresses) = (false, false);
        Assert.Equal(new IpAddress(5, 6, 7, 8), net.Resolve("b.test"));
        Assert.Equal(new IpAddress(7, 7, 7, 7), net.Resolve(longest));
        foreach (var none in new[] { "no.test", "empty.test", "loop.test", "zero.test" })
        {
            Assert.Equal((none, IpAddress.None, NetError.NotFound), (none, net.Resolve(none), net.Error));
        }

        AssertClean();
    }

    [Fact]
    public void A_dotted_address_and_a_name_that_is_none_are_not_asked_for()
    {
        var server = Dns(new() { ["a.test"] = "1.2.3.4" });
        var net = Opened();

        Assert.Equal(new IpAddress(10, 0, 2, 2), net.Resolve("10.0.2.2"));
        foreach (var bad in new[] { "", ".", "a..b", ".a", "a b", "a\r\nb", new string('a', 64) + ".test", "é.test", "a/b", null! })
        {
            Assert.Equal((bad, IpAddress.None, NetError.Failed), (bad, net.Resolve(bad), net.Error));
        }

        Assert.Equal(IpAddress.None, net.Resolve("a.test", 0));
        Assert.Empty(server.Seen);
    }

    [Fact]
    public void A_lost_question_is_asked_again_every_two_seconds_and_one_never_answered_ends_in_its_time()
    {
        var server = Dns(new() { ["a.test"] = "1.2.3.4" });
        var net = Opened();
        server.Lost = 2;
        var before = TestClock.Milliseconds;
        Assert.Equal(new IpAddress(1, 2, 3, 4), net.Resolve("a.test"));
        Assert.InRange(TestClock.Milliseconds - before, 4_000, 4_200);

        server.Lost = 99;
        before = TestClock.Milliseconds;
        Assert.Equal((IpAddress.None, NetError.Timeout), (net.Resolve("a.test", 3_000), net.Error));
        Assert.InRange(TestClock.Milliseconds - before, 2_990, 3_050);
        AssertClean();
    }

    [Theory]
    [InlineData("address")]
    [InlineData("port")]
    [InlineData("identifier")]
    [InlineData("name")]
    [InlineData("type")]
    [InlineData("a question")]
    [InlineData("two questions")]
    public void A_forged_answer_that_comes_first_does_not_count(string what)
    {
        var server = Dns(new() { ["a.test"] = "1.2.3.4" });
        server.Before = (question, answer) =>
        {
            var forged = answer.ToArray();
            forged.AsSpan(forged.Length - 4).Fill(6);                           // 6.6.6.6
            switch (what)
            {
                case "identifier": forged[1] ^= 1; break;
                case "name": forged[13] = (byte)'x'; break;
                case "type": forged[21] = 28; break;
                case "a question": forged[2] = 1; break;
                case "two questions": forged[5] = 2; break;
            }

            question.Answer(forged, from: what == "address" ? Lan.Ip("192.168.1.66") : null, fromPort: what == "port" ? 5353 : null,
                delay: 50);
        };

        Assert.Equal(new IpAddress(1, 2, 3, 4), Opened().Resolve("a.test", 5_000));
        AssertClean();
    }

    [Fact]
    public void Answers_made_to_be_read_for_ever_end_at_once()
    {
        var server = Dns([]);
        var net = Opened();
        byte[] ending = [0, 1, 0, 1, 0, 0, 0, 1, 0, 4, 1, 1, 1, 1];              // an address record after its name
        foreach (var records in new Func<byte, byte[]>[]
        {
            at => [0xC0, at, .. ending],                                        // a pointer at itself
            at => [0xC0, (byte)(at + 2), 0xC0, at, .. ending],                  // two at each other
            at => [1, (byte)'a', 0xC0, at, 0, 5, 0, 1, 0, 0, 0, 1, 0, 2, 0xC0, 12],
            _ => [0xC0, 0, .. ending],                                          // into the header
            _ => [0xFF, 0xFF, .. ending],                                       // past the end
            _ => [0xC0, 12, 0, 1, 0, 1, 0, 0, 0, 1, 0xFF, 0xFF, 1, 1, 1, 1],    // a length past the end
            _ => [64, .. new byte[70], .. ending],                              // a label of 64
            _ => [0xC0, 12, 0, 1, 0, 1, 0, 0, 0, 1, 0, 5, 1, 1, 1, 1, 1],       // an address of five bytes
            _ => [.. Enumerable.Repeat(new byte[] { 0xC0, 12, 0, 5, 0, 1, 0, 0, 0, 1, 0, 2, 0xC0, 12 }, 85).SelectMany(r => r)],
        })
        {
            server.Change = question =>
            {
                var head = question[..DnsServer.Question(question).End];
                (head[2], head[3], head[6], head[7]) = (0x81, 0x80, 0xFF, 0xFF);   // 65,535 records, it says
                return [.. head, .. records((byte)head.Length)];
            };
            var before = TestClock.Milliseconds;

            Assert.Equal(IpAddress.None, net.Resolve("a.test", 300));

            Assert.InRange(TestClock.Milliseconds - before, 0, 500);
        }

        AssertClean();
    }

    [Fact]
    public void Without_a_name_server_or_a_free_socket_a_look_up_says_why()
    {
        Dns(new() { ["a.test"] = "1.2.3.4" });
        var net = Opened();
        for (var i = 0; i < 8; i++)
        {
            Assert.True(net.OpenUdp() >= 0);
        }

        Assert.Equal((IpAddress.None, NetError.NoSocket), (net.Resolve("a.test"), net.Error));
        Assert.True(net.UseAddress(Own, new IpAddress(255, 255, 255, 0), Router));
        Assert.Equal((IpAddress.None, NetError.NotSupported), (net.Resolve("a.test"), net.Error));
    }

    // --- the identifiers

    [Fact]
    public void The_identifiers_cipher_gives_the_vector_of_its_paper()
    {
        // Speck32/64: key 1918 1110 0908 0100, 6574 694c -> a868 42f2 ("The SIMON and SPECK Families", appendix C)
        var secret = new NetSecret();
        secret.Stir(0x0908_0100);
        secret.Stir(0x1918_1110);
        TestClock.Microseconds = 0x694C;
        var number = 0u;
        for (var count = 4; count < 0x6574; count++)                            // each number counts one on, after the four stirs
        {
            number = secret.Next();
        }

        Assert.Equal(0xA868_42F2, number);
    }

    [Fact]
    public void The_identifiers_and_ports_of_questions_do_not_repeat()
    {
        var server = Dns(new() { ["a.test"] = "1.2.3.4" });
        var net = Opened();
        for (var i = 0; i < 200; i++)
        {
            net.Resolve("a.test");
        }

        Assert.True(server.Seen.Select(s => s.Identifier).Distinct().Count() > 190);
        Assert.True(server.Seen.Select(s => s.Port).Distinct().Count() > 190);
        Assert.All(server.Seen, s => Assert.InRange(s.Port, 1_024, 65_535));
    }

    // --- helpers

    /// <summary>The driver on the model with a fixed address, and the router for its gateway and name server.</summary>
    private Net Opened()
    {
        var net = new Net(new W5500ModelDevice(_chip));
        Assert.True(net.Open(Mac));
        Assert.True(net.UseAddress(Own, new IpAddress(255, 255, 255, 0), Router, Router));
        return net;
    }

    private DnsServer Dns(Dictionary<string, string> names) => new(_lan.Add("192.168.1.1")) { Names = names };

    private Peer Call(int fromPort, Action<Peer>? setUp = null) => _chip.Call(Host.Value, fromPort, 80, setUp);

    /// <summary>Calls KeepAddress five times a second until <paramref name="done"/>, or for so many seconds.</summary>
    private void KeepFor(ref Net net, int seconds, Func<bool> done)
    {
        for (var i = 0; i < 5 * seconds && !done(); i++)
        {
            net.KeepAddress();
            _lan.Run(200_000);
        }
    }

    private static byte[] Random(int count)
    {
        var bytes = new byte[count];
        new Random(count).NextBytes(bytes);
        return bytes;
    }

    private void AssertClean() => Assert.Empty(_chip.Violations.Distinct());
}
