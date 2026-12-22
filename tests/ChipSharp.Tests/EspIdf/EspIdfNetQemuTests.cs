using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Build;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// ChipSharp.Hardware's Net on the ESP32-S3 and the ESP32 through ESP-IDF's lwIP (networking's N2, merge 925c64c:
/// src/ChipSharp.Runtime.EspIdf/espidf_net.c under src/ChipSharp.Runtime.Shared/chipsharp_net.c), in Espressif's QEMU
/// over its OpenCores Ethernet MAC (QEMU has no radio: test boards with <c>"espIdf": { "network": "openeth" }</c>),
/// against servers on the PC, as docs/hardware/net.md ("On the ESP32-S3 and ESP32", "In QEMU") and the example's README
/// ("Without a board: QEMU") say: the program is 10.0.2.15, the PC's 127.0.0.1 is 10.0.2.2 from it, names go to the
/// gateway (the PC's 127.0.0.1:53, where <see cref="DnsStandIn"/> answers), a server in the program is reached through
/// QEMU's hostfwd, a closed port on the PC is a timeout (slirp answers nothing), and the runs use QEMU's real time (no
/// -icount), so the PC's servers answer within the program's timeouts.
/// <para>
/// One program, every member, on both chips, with the same expected lines (the merge: "The same lines on both chips"):
/// before the first Wifi.Connect every member that needs the network says NoNetwork and nothing stops, a dotted address
/// needs no network; the join; a name from the stand-in, a missing one NotFound, one answered too late Timeout within its
/// time, and that late answer dropped when it comes during the next query (espidf_net.c's query numbers); TCP by name
/// to an echo server (Remote, Write, Available, Read, IsConnected false after the server's close, then -1 Closed); the
/// closed port; UDP both ways (the sender 10.0.2.2 and the server's port), a 200 ms Receive that times out with from
/// 0.0.0.0:0, a datagram cut to the buffer; a listener on 8080, a second Listen of it InUse, the PC's connection through
/// hostfwd accepted from 10.0.2.2; 8 sockets and the 9th NoSocket; and Net.Receive while Interrupts.Off holds the
/// interrupts off stops the program with its message. The build's size: the docs' table (docs/targets/esp-idf.md, "The
/// network's sockets: Net": every member of Net on the QEMU boards, 343.9 KB on the S3, 323.3 KB on the ESP32).
/// </para>
/// </summary>
public sealed partial class EspIdfNetQemuTests(ITestOutputHelper output) : IDisposable
{
    /// <summary>The address slirp's DHCP server gives QEMU's guest (EspIdfWifiQemuTests' SlirpAddress).</summary>
    private const string SlirpAddress = "10.0.2.15";

    /// <summary>The program's listener's port, forwarded from the PC (QemuOptions.NicForwards).</summary>
    private const int ListenerPort = 8080;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>The program: every member of Net, each line what the test reads (the PC's ports put in as constants).</summary>
    private static string Program(int echo, int closed, int udp) => $$"""
        using System;
        using System.Diagnostics;
        using ChipSharp.Hardware;

        Span<byte> buffer = stackalloc byte[16];
        Console.WriteLine("start");

        // before the first Wifi.Connect: no network at all
        Console.WriteLine($"before {Net.Resolve("chipsharp.test", 1000)} {Net.Error}");
        Console.WriteLine($"before {Net.Connect(new IpAddress(10, 0, 2, 2), {{echo}}, 1000)} {Net.Error}");
        Console.WriteLine($"before {Net.OpenUdp(0)} {Net.Error} {Net.Listen({{ListenerPort}})} {Net.Error}");
        Console.WriteLine($"dotted {Net.Resolve("10.0.2.2", 1000)} {Net.Error}");

        Console.WriteLine($"join {Wifi.Connect("ChipSharpNet", "password123", 15_000)} {Wifi.Address}");

        // names: the stand-in at the gateway
        Console.WriteLine($"name {Net.Resolve("chipsharp.test", 5000)} {Net.Error}");
        Console.WriteLine($"missing {Net.Resolve("missing.test", 5000)} {Net.Error}");
        var t = Stopwatch.GetTimestamp();
        var late = Net.Resolve("late.test", 300);
        var took = (long)Stopwatch.GetElapsedTime(t).TotalMilliseconds;
        Console.WriteLine($"late {late} {Net.Error}");
        Console.WriteLine($"took {took}");
        Console.WriteLine($"slow {Net.Resolve("slow.test", 5000)} {Net.Error}");

        // TCP: an echo server on the PC, by name
        var socket = Net.Connect("chipsharp.test", {{echo}}, 5000);
        Console.WriteLine($"connect {socket} {Net.Error} {Net.Remote(socket)} {Net.Write(socket, "abc"u8, 3000)}");
        Timing.DelayMilliseconds(500);
        Console.WriteLine($"available {Net.Available(socket)}");
        var read = Net.Read(socket, buffer, 3000);
        Console.WriteLine($"read {read} {(char)buffer[0]}{(char)buffer[1]}{(char)buffer[2]} connected {Net.IsConnected(socket)}");
        Console.WriteLine($"after {Net.Read(socket, buffer, 3000)} {Net.Error}");
        Net.Close(socket);
        Console.WriteLine($"closed port {Net.Connect(new IpAddress(10, 0, 2, 2), {{closed}}, 1000)} {Net.Error}");

        // UDP: an echo on the PC
        var udp = Net.OpenUdp(0);
        var server = new IpEndPoint(new IpAddress(10, 0, 2, 2), {{udp}});
        Console.WriteLine($"sent {Net.Send(udp, server, "ping"u8)}");
        var got = Net.Receive(udp, buffer, out var from, 3000);
        Console.WriteLine($"udp {got} {(char)buffer[0]}{(char)buffer[1]}{(char)buffer[2]}{(char)buffer[3]} from {from}");
        t = Stopwatch.GetTimestamp();
        var none = Net.Receive(udp, buffer, out var nobody, 200);
        took = (long)Stopwatch.GetElapsedTime(t).TotalMilliseconds;
        Console.WriteLine($"udp none {none} {Net.Error} from {nobody}");
        Console.WriteLine($"took {took}");
        Net.Send(udp, server, "long"u8);
        Console.WriteLine($"cut {Net.Receive(udp, buffer, out _, 3000)} {(char)buffer[0]}{(char)buffer[15]}");
        Console.WriteLine($"after cut {Net.Receive(udp, buffer, out _, 0)} {Net.Error}");
        Net.Close(udp);

        // a listener: the PC connects through hostfwd once this line is out
        var listener = Net.Listen({{ListenerPort}});
        Console.WriteLine($"listen {listener} {Net.Error}");
        Console.WriteLine($"again {Net.Listen({{ListenerPort}})} {Net.Error}");
        var client = Net.Accept(listener, 20000);
        Console.WriteLine($"accept {client} {Net.Error} {Net.Remote(client).Address}");
        Console.WriteLine($"wrote {Net.Write(client, "hi"u8, 3000)}");
        Timing.DelayMilliseconds(200);
        Net.Close(client);
        Net.Close(listener);

        // the socket table: 8
        var count = 0;
        var last = -1;
        for (var i = 0; i < 10; i++)
        {
            var s = Net.OpenUdp(0);
            if (s >= 0)
            {
                count++;
                last = s;
            }
        }

        Console.WriteLine($"sockets {count} of {Net.MaxSockets} last {last} {Net.Error}");

        // a call that waits while Interrupts.Off holds the interrupts off stops the program
        Console.WriteLine("off");
        var state = Interrupts.Off();
        Net.Receive(0, buffer, out _, 0);
        Interrupts.Restore(state);
        Console.WriteLine("not here");
        """;

    [EspIdfTheory]
    [InlineData("esp32s3")]
    [InlineData("esp32")]
    public async Task Every_member_of_Net_runs_against_servers_on_the_PC_with_the_same_lines_on_both_chips(string chip)
    {
        var dns = DnsStandIn.Shared;
        Assert.True(dns.Error is null, $"the DNS stand-in cannot listen on 127.0.0.1:53: {dns.Error}");
        using var echo = new TcpListener(IPAddress.Loopback, 0);
        echo.Start();
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var echoPort = ((IPEndPoint)echo.LocalEndpoint).Port;
        var udpPort = ((IPEndPoint)udp.Client.LocalEndPoint!).Port;
        var closed = FreePort();
        var forwarded = FreePort();
        var folder = Path.Combine(_scratch, chip);
        var source = Program(echoPort, closed, udpPort);
        var build = chip == "esp32s3"
            ? EspIdfTestBuild.Build(source, folder, "openeth", "NetEvery")
            : EspIdfEsp32.Build(source, folder, EspIdfEsp32.DevKitC, "openeth", "NetEvery");
        var options = (chip == "esp32s3" ? EspIdfTestBuild.Options(build, nic: true, milliseconds: 90_000)
            : EspIdfEsp32.Options(build, nic: true, milliseconds: 90_000)) with
        {
            IcountShift = null,                         // QEMU's real time: the PC's servers answer within the timeouts
            BootMilliseconds = 30_000,
            NicForwards = [(forwarded, ListenerPort)],
            Folder = Path.Combine(folder, "qemu"),
        };
        var uart0 = Path.Combine(options.Folder, "uart0.log");

        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var tcp = Task.Run(async () =>
        {
            using var connection = await echo.AcceptTcpClientAsync(stop.Token);
            var stream = connection.GetStream();
            var bytes = new byte[3];
            var count = 0;
            while (count < 3)
            {
                count += await stream.ReadAsync(bytes.AsMemory(count), stop.Token);
            }

            await stream.WriteAsync(bytes, stop.Token);   // the echo, then the server's close
        });
        var datagrams = Task.Run(async () =>
        {
            var received = await udp.ReceiveAsync(stop.Token);
            var ping = Encoding.ASCII.GetString(received.Buffer);
            await udp.SendAsync("pong"u8.ToArray(), received.RemoteEndPoint, stop.Token);
            received = await udp.ReceiveAsync(stop.Token);                     // "long": 24 bytes into the program's 16
            await udp.SendAsync("ABCDEFGHIJKLMNOPQRSTUVWX"u8.ToArray(), received.RemoteEndPoint, stop.Token);
            return ping;
        });
        var connector = Task.Run(async () =>
        {
            // the PC as the listener's client, through hostfwd, once the program has said it listens
            while (!Logged(uart0).Contains("\nlisten ", StringComparison.Ordinal))
            {
                await Task.Delay(100, stop.Token);
            }

            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, forwarded, stop.Token);
            var stream = client.GetStream();
            var bytes = new byte[16];
            var count = 0;
            int read;
            while ((read = await stream.ReadAsync(bytes.AsMemory(count), stop.Token)) > 0)
            {
                count += read;
            }

            return Encoding.ASCII.GetString(bytes, 0, count);
        });

        var run = await EspQemu.RunAsync(options);
        var printed = Printed(run);
        output.WriteLine(printed);

        Assert.True(run.Stop == QemuStop.Failed, run.ToString());
        Assert.Equal("ping", await datagrams.WaitAsync(stop.Token));
        await tcp.WaitAsync(stop.Token);
        Assert.Equal("hi", await connector.WaitAsync(stop.Token));
        var lines = printed.Split("\r\n");
        string[] expected =
        [
            "start",
            "before 0.0.0.0 NoNetwork",
            "before -1 NoNetwork",
            "before -1 NoNetwork -1 NoNetwork",
            "dotted 10.0.2.2 None",
            $"join True {SlirpAddress}",
            "name 10.0.2.2 None",
            "missing 0.0.0.0 NotFound",
            "late 0.0.0.0 Timeout",
            "took #",
            "slow 10.0.2.2 None",                                       // not late.test's answer, which came in its wait
            $"connect 0 None 10.0.2.2:{echoPort} 3",
            "available 3",
            "read 3 abc connected False",
            "after -1 Closed",
            "closed port -1 Timeout",                                   // slirp answers nothing for a closed port
            "sent True",
            $"udp 4 pong from 10.0.2.2:{udpPort}",
            "udp none 0 Timeout from 0.0.0.0:0",
            "took #",
            "cut 16 AP",                                                // the rest dropped
            "after cut 0 Timeout",
            "listen 0 None",
            "again -1 InUse",
            "accept 1 None 10.0.2.2",
            "wrote 2",
            "sockets 8 of 8 last 7 NoSocket",
            "off",
            "Unhandled exception. System.InvalidOperationException: Net.Receive waits for the network, which it cannot do " +
            "while Interrupts.Off holds the interrupts off: call it after Interrupts.Restore.",
            "",
        ];
        Assert.Equal(expected, lines.Select(line => Took().Replace(line, "took #")));

        // the late name timed out after its 300 ms, not before, and the empty Receive after its 200 ms (FreeRTOS's tick is
        // 1 ms here, sdkconfig.runtime's CONFIG_FREERTOS_HZ=1000: a wait counted in ticks ends at most a tick early)
        var tooks = lines.Where(line => line.StartsWith("took ", StringComparison.Ordinal))
            .Select(line => long.Parse(line[5..], CultureInfo.InvariantCulture)).ToList();
        Assert.InRange(tooks[0], 299, 1_500);
        Assert.InRange(tooks[1], 199, 1_500);

        // a dotted address is read with no query; every name asked of the stand-in is one the program asked for
        Assert.DoesNotContain("10.0.2.2", dns.Asked);
        Assert.Contains("chipsharp.test", dns.Asked);
        Assert.Contains("late.test", dns.Asked);
        Assert.DoesNotContain("Guru Meditation", Encoding.UTF8.GetString([.. run.Boot, .. run.Uart0]), StringComparison.Ordinal);

        // the app in the docs' size (docs/targets/esp-idf.md: every member of Net on the QEMU boards), within 5%
        var kilobytes = new FileInfo(build.OutputPath).Length / 1024.0;
        var documented = chip == "esp32s3" ? 343.9 : 323.3;
        output.WriteLine($"{chip}: the app is {kilobytes:0.0} KB, the docs say {documented} KB");
        Assert.True(Math.Abs(kilobytes - documented) <= documented * 0.05, $"the app is {kilobytes:0.0} KB, the docs say {documented} KB");
    }

    // ---- the PC's side ---------------------------------------------------------------------------------------------

    private static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    /// <summary>What QEMU has logged of a UART so far (its logfile, written as the bytes go), or "" before it exists.</summary>
    private static string Logged(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd();
        }
        catch (IOException)
        {
            return "";
        }
    }

    /// <summary>
    /// What the program printed: UART0 from its "start" on, without ESP-IDF's own log lines (open_eth's "mac filter not
    /// supported" at each start and stop, its DRAM log's "W opencores.emac: RX frame dropped": EspIdfWifiQemuTests).
    /// </summary>
    private static string Printed(QemuRun run)
    {
        var all = Encoding.UTF8.GetString([.. run.Boot, .. run.Uart0]);
        var start = all.IndexOf("start\r\n", StringComparison.Ordinal);
        Assert.True(start >= 0, $"'start' is not on UART0:\n{run}");
        return IdfLogLine().Replace(all[start..], "");
    }

    [GeneratedRegex(@"^(\x1b\[[0-9;]*m)?[EWIDV] (\(\d+\) )?[\w.\-]+: [^\n]*\n", RegexOptions.Multiline)]
    private static partial Regex IdfLogLine();

    [GeneratedRegex(@"^took \d+$")]
    private static partial Regex Took();
}

/// <summary>
/// A DNS server on the PC's 127.0.0.1:53, the gateway's from QEMU's guest (10.0.2.2:53), as docs/hardware/net.md's "In
/// QEMU" has a test's stand-in answer: chipsharp.test is 10.0.2.2 (the PC), missing.test no such name (NXDOMAIN),
/// late.test 10.9.9.9 after 1.5 s, slow.test 10.0.2.2 after 2.5 s; any other name none. One for the tests' process (the
/// port is one), started at its first use and answering every run's queries; <see cref="Asked"/> keeps the names.
/// RFC 1035, 4.1: the header, the question, an answer of type A (1) and class IN (1) whose name points at the question's.
/// </summary>
internal sealed class DnsStandIn
{
    private static readonly Lazy<DnsStandIn> Instance = new(() => new DnsStandIn());

    private readonly ConcurrentQueue<string> _asked = new();

    private readonly UdpClient? _socket;

    private DnsStandIn()
    {
        try
        {
            _socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 53));
            _ = Task.Run(AnswerAsync);
        }
        catch (SocketException e)
        {
            Error = e.Message;
        }
    }

    /// <summary>The tests' process's stand-in.</summary>
    public static DnsStandIn Shared => Instance.Value;

    /// <summary>Why it does not listen; null when it does.</summary>
    public string? Error { get; }

    /// <summary>The names asked so far, by every run.</summary>
    public IReadOnlyCollection<string> Asked => [.. _asked];

    private async Task AnswerAsync()
    {
        while (true)
        {
            UdpReceiveResult query;
            try
            {
                query = await _socket!.ReceiveAsync();
            }
            catch (SocketException)
            {
                continue;   // a datagram to a client gone (Windows' ICMP port unreachable on the next receive)
            }

            if (Name(query.Buffer) is not { } question)
            {
                continue;
            }

            _asked.Enqueue(question.Name);
            var (address, delay) = question.Name switch
            {
                "chipsharp.test" => ((byte[]?)[10, 0, 2, 2], 0),
                "late.test" => ([10, 9, 9, 9], 1_500),
                "slow.test" => ([10, 0, 2, 2], 2_500),
                _ => (null, 0),
            };
            var answer = Answer(query.Buffer, question.End, question.Type == 1 ? address : null,
                question.Name != "missing.test" || question.Type != 1 ? 0 : 3);
            _ = Task.Run(async () =>
            {
                await Task.Delay(delay);
                await _socket!.SendAsync(answer, query.RemoteEndPoint);
            });
        }
    }

    /// <summary>The question's name (lower case, dotted), type and where it ends; null for what is not a query of one.</summary>
    private static (string Name, int Type, int End)? Name(byte[] message)
    {
        if (message.Length < 12 || (message[2] & 0x80) != 0 || BinaryPrimitives.ReadUInt16BigEndian(message.AsSpan(4)) != 1)
        {
            return null;
        }

        var labels = new List<string>();
        var at = 12;
        while (at < message.Length && message[at] != 0)
        {
            var length = message[at];
            if (length > 63 || at + 1 + length > message.Length)
            {
                return null;
            }

            labels.Add(Encoding.ASCII.GetString(message, at + 1, length).ToLowerInvariant());
            at += 1 + length;
        }

        if (at + 5 > message.Length)
        {
            return null;
        }

        return (string.Join('.', labels), BinaryPrimitives.ReadUInt16BigEndian(message.AsSpan(at + 1)), at + 5);
    }

    /// <summary>The answer to <paramref name="query"/>: its question, and <paramref name="address"/> when there is one.</summary>
    private static byte[] Answer(byte[] query, int questionEnd, byte[]? address, int code)
    {
        var answer = new List<byte>(query[..questionEnd]);
        answer[2] = (byte)(0x80 | (query[2] & 0x01));    // a response; RD as asked
        answer[3] = (byte)(0x80 | code);                  // RA, the response code (0 no error, 3 no such name)
        answer[6] = 0;
        answer[7] = (byte)(address is null ? 0 : 1);      // ANCOUNT
        answer[8] = answer[9] = answer[10] = answer[11] = 0;
        if (address is not null)
        {
            answer.AddRange([0xC0, 12, 0, 1, 0, 1, 0, 0, 0, 60, 0, 4, .. address]);   // the question's name, A, IN, 60 s, 4 bytes
        }

        return [.. answer];
    }
}
