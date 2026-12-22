using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Host;

/// <summary>
/// The network clients (HttpClient, MqttClient, Sntp) compiled by ChipSharp and run on the PC over Net, against servers of this
/// test on 127.0.0.1: the example pc-network, its own Program.cs with its two ports changed and its ten seconds of MQTT made
/// one, prints the page and the messages as its README shows; and the time from a server on a port of its own. The clients'
/// logic, byte by byte, is HttpClientLogicTests', MqttClientLogicTests' and SntpLogicTests'.
/// </summary>
public sealed class NetworkClientsHostTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [HostTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task The_PCs_example_reads_a_page_and_talks_to_an_MQTT_server(string target)
    {
        using var web = Listener();
        using var mqtt = Listener();
        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(5));      // the program is built meanwhile
        var asked = ServePageAsync(web, stop.Token);
        var packets = ServeMqttAsync(mqtt, stop.Token);
        var source = await File.ReadAllTextAsync(Path.Combine(Repository.Examples, "pc-network", "Program.cs"), stop.Token);
        foreach (var (from, to) in new[]
        {
            ("const int WebPort = 8080;", $"const int WebPort = {Port(web)};"), ("const int MqttPort = 1883;", $"const int MqttPort = {Port(mqtt)};"),
            ("Environment.TickCount - start < 10_000", "Environment.TickCount - start < 1_000"),
        })
        {
            Assert.Contains(from, source);
            source = source.Replace(from, to, StringComparison.Ordinal);
        }

        var run = await RunAsync(source, "PcNetwork", target);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(
        [
            $"http://127.0.0.1:{Port(web)}/: 200", "  Content-Type: text/html; charset=utf-8", "  Transfer-Encoding: chunked",
            "<html>", "27 bytes", "Ten seconds of MQTT: publish to chipsharp/ from elsewhere to see it here",
            "  chipsharp/hello: hi.", "Goodbye",
        ], run.Text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries));
        Assert.StartsWith($"GET / HTTP/1.1\r\nHost: 127.0.0.1:{Port(web)}\r\nConnection: close\r\n", await asked);
        // CONNECT, SUBSCRIBE, one PUBLISH with QoS 1 in the first two seconds, and DISCONNECT
        Assert.Equal(["10", "82", "32", "E0"], (await packets).Select(packet => packet[..2]));
        Assert.EndsWith(Convert.ToHexString("chipsharp/#"u8) + "00", (await packets)[1]);
        Assert.EndsWith("000F" + Convert.ToHexString("chipsharp/count"u8) + "0002" + "30", (await packets)[2]);
    }

    [HostTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    [InlineData("host-vm")]
    public async Task The_time_comes_from_a_server_and_sets_the_programs_clock(string target)
    {
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(5));      // the program is built meanwhile
        var now = new DateTime(2036, 2, 7, 6, 28, 20, DateTimeKind.Utc);           // in NTP's second era
        var answering = Task.Run(async () =>
        {
            var request = await server.ReceiveAsync(stop.Token);
            var answer = new byte[48];
            (answer[0], answer[1]) = (0x24, 2);                                    // version 4, a server, stratum 2
            request.Buffer.AsSpan(40, 8).CopyTo(answer.AsSpan(24));
            var seconds = (uint)(ulong)((now - new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc)).Ticks / TimeSpan.TicksPerSecond);
            BinaryPrimitives.WriteUInt32BigEndian(answer.AsSpan(32), seconds);
            BinaryPrimitives.WriteUInt32BigEndian(answer.AsSpan(40), seconds);
            await server.SendAsync(answer, request.RemoteEndPoint, stop.Token);
            return request.Buffer;
        }, stop.Token);

        var run = await RunAsync($$"""
            using System;
            using ChipSharp.Components;

            Console.WriteLine(Sntp.Sync(new NetStack(), "127.0.0.1", 10_000, {{((IPEndPoint)server.Client.LocalEndPoint!).Port}}));
            var time = DateTime.UtcNow;
            Console.WriteLine(time.Year);
            Console.WriteLine(time.Month * 100 + time.Day);
            Console.WriteLine(time.Hour * 100 + time.Minute);
            Console.WriteLine(time.Second);
            """, "Time", target);

        Assert.True(run.ExitCode == 0, run.ToString());
        var lines = run.Text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(["True", "2036", "207", "628"], lines[..4]);
        Assert.InRange(int.Parse(lines[4]), 20, 40);
        Assert.Equal((48, 0x23), ((await answering).Length, (await answering)[0]));
    }

    private static TcpListener Listener()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return listener;
    }

    private static int Port(TcpListener listener) => ((IPEndPoint)listener.LocalEndpoint).Port;

    /// <summary>One page in two chunks to one request, which it gives back.</summary>
    private static async Task<string> ServePageAsync(TcpListener listener, CancellationToken stop)
    {
        using var client = await listener.AcceptTcpClientAsync(stop);
        var stream = client.GetStream();
        var request = "";
        var buffer = new byte[512];
        while (!request.EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            var count = await stream.ReadAsync(buffer, stop);
            Assert.NotEqual(0, count);
            request += Encoding.ASCII.GetString(buffer, 0, count);
        }

        // (the example prints the first bytes that come and counts the rest)
        await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nTransfer-Encoding: chunked\r\n\r\n6\r\n<html>\r\n"u8.ToArray(), stop);
        await Task.Delay(50, stop);
        await stream.WriteAsync("15\r\n<h1>Hello</h1></html>\r\n0\r\n\r\n"u8.ToArray(), stop);
        return request;
    }

    /// <summary>
    /// An MQTT server for one client: it accepts, grants the subscription and sends a message, acknowledges what is published,
    /// and gives back the packets it got, in hex, when the client has gone.
    /// </summary>
    private static async Task<List<string>> ServeMqttAsync(TcpListener listener, CancellationToken stop)
    {
        using var client = await listener.AcceptTcpClientAsync(stop);
        var stream = client.GetStream();
        List<string> packets = [];
        var head = new byte[2];
        while (await stream.ReadAtLeastAsync(head, 2, throwOnEndOfStream: false, stop) == 2)
        {
            Assert.InRange(head[1], 0, 127);                                       // the example's packets are short
            var rest = new byte[head[1]];
            await stream.ReadExactlyAsync(rest, stop);
            packets.Add(Convert.ToHexString([.. head, .. rest]));
            byte[] answer = head[0] switch
            {
                0x10 => [0x20, 2, 0, 0],
                0x82 => [0x90, 3, rest[0], rest[1], 0, 0x30, 20, 0, 15, .. "chipsharp/hello"u8, .. "hi\u0007"u8],
                0x32 => [0x40, 2, rest[2 + (rest[0] << 8 | rest[1])], rest[3 + (rest[0] << 8 | rest[1])]],
                _ => [],
            };
            await stream.WriteAsync(answer, stop);
        }

        return packets;
    }

    private async Task<ProgramRun> RunAsync(string source, string name, string target)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_scratch, name + target)).FullName;
        var dll = Path.Combine(folder, name + ".dll");
        await File.WriteAllBytesAsync(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], name));
        File.Copy(PicoBuild.ComponentsAssembly, Path.Combine(folder, "ChipSharp.Components.dll"));
        File.Copy(PicoBuild.HardwareAssembly, Path.Combine(folder, "ChipSharp.Hardware.dll"));
        return await HostRun.RunAsync(await ChipBuilds.CliBuildDllAsync(dll, name, target, folder, ".exe"), [], folder);
    }
}
