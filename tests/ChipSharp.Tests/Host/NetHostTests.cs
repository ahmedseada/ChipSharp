using System.Net;
using System.Net.Sockets;
using System.Text;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Host;

/// <summary>
/// Net on the PC (networking N1: Winsock 2 under the core every IP stack will share), on host, host-c and host-vm, against
/// servers this test runs on 127.0.0.1: names (localhost; missing.invalid not found), a TCP echo and the peer's close
/// (the bytes still there to read, then IsConnected false and -1 Closed), a port nobody listens on refused, a UDP round
/// trip, a receive with no wait and a datagram cut to the buffer (the rest dropped), a dotted address, a listener and the connection it accepts (a second listener on the port InUse), the
/// eight sockets of the table; and ws2_32 imported only by a program that uses Net.
/// </summary>
public sealed class NetHostTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private static string Program(int echo, int closed, int udp, int listen) => $$"""
        using System;
        using ChipSharp.Hardware;

        Span<byte> buffer = stackalloc byte[16];
        Console.WriteLine($"localhost {Net.Resolve("localhost", 3000).Equals(IpAddress.Loopback)} {(int)Net.Error}");
        Console.WriteLine($"missing {Net.Resolve("missing.invalid", 5000).Equals(IpAddress.None)} {(int)Net.Error}");
        Console.WriteLine($"dotted {Net.Resolve("10.0.2.2", 1000).Equals(new IpAddress(10, 0, 2, 2))} {(int)Net.Error}");

        var socket = Net.Connect("127.0.0.1", {{echo}}, 3000);
        Console.WriteLine($"connect {socket >= 0} {Net.Write(socket, "abc"u8, 3000)}");
        Timing.DelayMilliseconds(500);
        Console.WriteLine($"available {Net.Available(socket)}");
        var read = Net.Read(socket, buffer, 3000);
        Console.WriteLine($"read {read} {(char)buffer[0]}{(char)buffer[1]}{(char)buffer[2]} connected {Net.IsConnected(socket)}");
        Console.WriteLine($"after {Net.Read(socket, buffer, 3000)} {(int)Net.Error}");
        Net.Close(socket);

        Console.WriteLine($"refused {Net.Connect("127.0.0.1", {{closed}}, 3000)} {(int)Net.Error}");

        var udp = Net.OpenUdp(0);
        Console.WriteLine($"sent {Net.Send(udp, new IpEndPoint(IpAddress.Loopback, {{udp}}), "ping"u8)}");
        var got = Net.Receive(udp, buffer, out var from, 3000);
        Console.WriteLine($"udp {got} {(char)buffer[0]}{(char)buffer[1]}{(char)buffer[2]}{(char)buffer[3]} from {from.Port == {{udp}}}");
        Console.WriteLine($"udp none {Net.Receive(udp, buffer, out _, 0)} {(int)Net.Error}");
        Net.Send(udp, new IpEndPoint(IpAddress.Loopback, {{udp}}), "long"u8);
        Console.WriteLine($"cut {Net.Receive(udp, buffer, out _, 3000)} {(char)buffer[0]}{(char)buffer[15]}");
        Console.WriteLine($"after cut {Net.Receive(udp, buffer, out _, 0)} {(int)Net.Error}");
        Net.Close(udp);

        var listener = Net.Listen({{listen}});
        Console.WriteLine($"listen {listener >= 0}");
        Console.WriteLine($"again {Net.Listen({{listen}})} {(int)Net.Error}");
        var client = Net.Accept(listener, 10000);
        Console.WriteLine($"accepted {client >= 0}");
        Net.Close(client);
        Net.Close(listener);

        var count = 0;
        for (var i = 0; i < 10; i++)
        {
            if (Net.OpenUdp(0) >= 0)
            {
                count++;
            }
        }

        Console.WriteLine($"sockets {count} of {Net.MaxSockets} {(int)Net.Error}");
        """;

    private static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    [HostTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    [InlineData("host-vm")]
    public async Task Net_runs_names_TCP_UDP_and_listeners_over_Winsock_on_each_PC_target(string target)
    {
        using var echo = new TcpListener(IPAddress.Loopback, 0);
        echo.Start();
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var closed = FreePort();
        var listen = FreePort();
        var echoPort = ((IPEndPoint)echo.LocalEndpoint).Port;
        var udpPort = ((IPEndPoint)udp.Client.LocalEndPoint!).Port;
        var exe = await Pico.ChipBuilds.CliBuildAsync(Program(echoPort, closed, udpPort, listen), "NetProgram", target, _scratch,
            ".exe");

        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var tcp = Task.Run(async () =>
        {
            using var client = await echo.AcceptTcpClientAsync(stop.Token);
            var stream = client.GetStream();
            var bytes = new byte[3];
            var count = 0;
            while (count < 3)
            {
                count += await stream.ReadAsync(bytes.AsMemory(count), stop.Token);
            }

            await stream.WriteAsync(bytes, stop.Token);   // the echo, then the peer's close
        });
        var datagrams = Task.Run(async () =>
        {
            var received = await udp.ReceiveAsync(stop.Token);
            await udp.SendAsync("pong"u8.ToArray(), received.RemoteEndPoint, stop.Token);
            received = await udp.ReceiveAsync(stop.Token);                     // "long": 24 bytes into the program's 16
            await udp.SendAsync("ABCDEFGHIJKLMNOPQRSTUVWX"u8.ToArray(), received.RemoteEndPoint, stop.Token);
        });
        var connector = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    using var client = new TcpClient();
                    await client.ConnectAsync(IPAddress.Loopback, listen, stop.Token);
                    await Task.Delay(1000, stop.Token);
                    return;
                }
                catch (SocketException)
                {
                    await Task.Delay(50, stop.Token);
                }
            }
        });

        var run = await HostRun.RunAsync(exe, [], _scratch);
        await stop.CancelAsync();

        var lines = Encoding.ASCII.GetString(run.Output).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.True(run.ExitCode == 0, string.Join("\n", lines) + run.Errors);
        Assert.Equal(
            [
                "localhost True 0",
                "missing True 2",                    // NetError.NotFound
                "dotted True 0",
                "connect True 3",
                "available 3",
                "read 3 abc connected False",
                "after -1 5",                        // NetError.Closed
                "refused -1 3",                      // NetError.Refused
                "sent True",
                "udp 4 pong from True",
                "udp none 0 1",                      // NetError.Timeout
                "cut 16 AP",                         // the rest dropped
                "after cut 0 1",
                "listen True",
                "again -1 8",                        // NetError.InUse
                "accepted True",
                "sockets 8 of 8 7",                  // NetError.NoSocket
            ],
            lines);
    }

    [HostFact]
    public async Task Only_a_program_that_uses_Net_imports_ws2_32()
    {
        var net = await Pico.ChipBuilds.CliBuildAsync("using ChipSharp.Hardware;\n\nNet.Close(Net.OpenUdp(0));\n", "UsesNet", "host",
            _scratch, ".exe");
        var plain = await Pico.ChipBuilds.CliBuildAsync("System.Console.WriteLine(1);\n", "Plain", "host", _scratch, ".exe");

        Assert.Contains("ws2_32.dll", Encoding.ASCII.GetString(File.ReadAllBytes(net)), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ws2_32.dll", Encoding.ASCII.GetString(File.ReadAllBytes(plain)), StringComparison.OrdinalIgnoreCase);
    }
}
