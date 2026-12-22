using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// The protocols' examples on the Pico, their own Program.cs built and run with what their READMEs' simulator commands give
/// them: pico-dmx-sender's frames on the line, each a break, a mark, the start code and 24 slots, and slot 1 a step up with the
/// button; pico-tft-3wire's bar and number, the picture changing with the knob; and pico-espat-web and pico-ethernet-page, each
/// serving its page to a browser, this test on 127.0.0.1, through the simulated ESP-AT modem and the simulated W5500, whose
/// sockets are the PC's. Only what a reader fills in himself is changed: the network's name, and the port of the modem's page.
/// </summary>
public sealed partial class ProtocolExampleTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [SimulatorFact]
    [RunsLong]
    public async Task The_DMX_sender_sends_24_slots_40_times_a_second_and_the_button_raises_the_first()
    {
        var image = await BuildAsync("pico-dmx-sender");

        var (exitCode, output) = await ChipBuilds.TwoChipsAsync(image, image, 80, "--uart", "1=1", "--input", "A15=high", "--input", "A15=low@40ms");

        Assert.True(exitCode == 0, output);
        Assert.Contains("A: slot 1: 64", output);
        // the first chip's frames alone: the other's button is not pressed, and they hear each other on two wires
        var frames = DmxFrame().Matches(output).Select(m => (At: Number(m.Groups[1]), Break: Number(m.Groups[2]), Mark: Number(m.Groups[3]),
            Count: m.Groups[4].Value, Slots: m.Groups[5].Value)).ToList();
        Assert.True(frames.Count >= 3, output);
        Assert.All(frames, frame =>
        {
            Assert.InRange(frame.Break, 92, 200);
            Assert.InRange(frame.Mark, 12, 100);
            Assert.Equal("25", frame.Count);
            Assert.StartsWith("0 ", frame.Slots);                                // the start code of levels
        });
        Assert.Contains(frames, frame => frame.Slots.StartsWith("0 0 0", StringComparison.Ordinal));
        Assert.Contains(frames, frame => frame.At > 40 && frame.Slots.StartsWith("0 64 0", StringComparison.Ordinal));
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_three_wire_TFT_shows_the_knob_as_a_bar_and_a_number()
    {
        var image = await BuildAsync("pico-tft-3wire");
        async Task<byte[]> PictureAsync(string volts)
        {
            var file = Path.Combine(_scratch, volts + ".png");
            var run = await Rp2040Simulator.RunAsync(image, 1_400, "--adc", $"26={volts}V", "--spi", $"0=ili9341-3wire@17,21={file}");
            Assert.True(run.ExitCode == 0, run.ToString());
            Assert.Matches(@"ILI9341 3-wire: \d{5,} frames, \d+ bits of unfinished frames dropped", run.Output);
            return await File.ReadAllBytesAsync(file);
        }

        var pictures = await Task.WhenAll(PictureAsync("0.4"), PictureAsync("2.4"));

        Assert.All(pictures, picture => Assert.True(picture.Length > 500));
        Assert.NotEqual(pictures[0], pictures[1]);
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_ESP_AT_modem_reads_a_page_and_serves_one_that_counts_and_switches_the_LED()
    {
        using var site = new TcpListener(IPAddress.Loopback, 0);
        site.Start();
        var serving = Task.Run(async () =>
        {
            using var client = await site.AcceptTcpClientAsync();
            var request = await ReadRequestAsync(client.GetStream());
            await client.GetStream().WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 11\r\n\r\nhello there"u8.ToArray());
            return request;
        });
        var port = FreePort();
        var image = await BuildAsync("pico-espat-web", ("const string Network = \"\";", "const string Network = \"lab\";"),
            ("const int WebPort = 80;", $"const int WebPort = {port};"));

        var running = Rp2040Simulator.RunAsync(image, 12_000, "--serial", $"1=espat@example.com=127.0.0.1:{((IPEndPoint)site.LocalEndpoint).Port}");
        var pages = await BrowseAsync(port, running, "/", "/led");
        var run = await running;

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.StartsWith("GET / HTTP/1.1\r\nHost: example.com\r\n", await serving);
        var console = Encoding.ASCII.GetString(run.Uart0);
        Assert.Contains("Joined as 192.168.4.77", console);
        Assert.Contains("example.com: status 200, 11 bytes", console);
        Assert.Contains("Asked for 1 times. <a href=/led>", pages[0]);
        Assert.Contains("Asked for 2 times. <a href=/led>", pages[1]);
        Assert.Single(run.Pins, change => change.Pin == 25 && change.State == "high");
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_W5500_gets_an_address_and_serves_its_page()
    {
        var port = FreePort();
        var image = await BuildAsync("pico-ethernet-page");

        var running = Rp2040Simulator.RunAsync(image, 12_000, "--spi", $"0=w5500@17,20=80:{port}");
        var pages = await BrowseAsync(port, running, "/", "/nothing", "/");
        var run = await running;

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("Open this address in a browser:\r\n10.0.2.15", Encoding.ASCII.GetString(run.Uart0));
        Assert.StartsWith("HTTP/1.1 200 ", pages[0]);
        Assert.StartsWith("HTTP/1.1 404 ", pages[1]);
        Assert.StartsWith("HTTP/1.1 200 ", pages[2]);
        Assert.NotEqual(pages[0], pages[2]);                                     // it counts its visits
        Assert.DoesNotContain("misuse", run.Output);                             // what the datasheet forbids
    }

    /// <summary>Asks the program's server for each path, waiting for it to be there; each answer, to the close.</summary>
    private static async Task<List<string>> BrowseAsync(int port, Task<SimulatorRun> running, params string[] paths)
    {
        List<string> pages = [];
        foreach (var path in paths)
        {
            using var client = new TcpClient();
            while (!client.Connected)
            {
                try
                {
                    await client.ConnectAsync(IPAddress.Loopback, port);
                }
                catch (SocketException)
                {
                    if (running.IsCompleted)
                    {
                        Assert.Fail($"the program served nothing on port {port}:\n{await running}");
                    }

                    await Task.Delay(50);
                }
            }

            await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"GET {path} HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n"));
            using var reader = new StreamReader(client.GetStream(), Encoding.ASCII);
            pages.Add(await reader.ReadToEndAsync().WaitAsync(TimeSpan.FromMinutes(2)));
        }

        return pages;
    }

    private static async Task<string> ReadRequestAsync(NetworkStream stream)
    {
        var text = new StringBuilder();
        var buffer = new byte[256];
        while (!text.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
        {
            var count = await stream.ReadAsync(buffer);
            Assert.NotEqual(0, count);
            text.Append(Encoding.ASCII.GetString(buffer, 0, count));
        }

        return text.ToString();
    }

    private static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    /// <summary>The example's Program.cs, with <paramref name="changes"/>, built for the Pico: its .uf2.</summary>
    private async Task<string> BuildAsync(string example, params (string From, string To)[] changes)
    {
        var source = await File.ReadAllTextAsync(Path.Combine(Repository.Examples, example, "Program.cs"));
        foreach (var (from, to) in changes)
        {
            Assert.Contains(from, source);
            source = source.Replace(from, to, StringComparison.Ordinal);
        }

        Directory.CreateDirectory(_scratch);
        var name = string.Concat(example.Split('-').Select(word => char.ToUpperInvariant(word[0]) + word[1..]));
        var dll = Path.Combine(_scratch, name + ".dll");
        await File.WriteAllBytesAsync(dll, CSharpCompiler.Compile(["global using System;", source],
            [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], name));
        File.Copy(PicoBuild.ComponentsAssembly, Path.Combine(_scratch, "ChipSharp.Components.dll"));
        File.Copy(PicoBuild.HardwareAssembly, Path.Combine(_scratch, "ChipSharp.Hardware.dll"));
        return await ChipBuilds.CliBuildDllAsync(dll, name, "pico", _scratch);
    }

    private static double Number(Group group) => double.Parse(group.Value, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"\[ *([\d.]+) ms\] line: break ([\d.]+) us, mark ([\d.]+) us: (\d+) bytes, ([\d .]+) \(at most")]
    private static partial Regex DmxFrame();
}
