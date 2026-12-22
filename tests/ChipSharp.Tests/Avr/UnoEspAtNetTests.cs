using System.Net;
using System.Net.Sockets;
using System.Text;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// An ESP-AT modem as the simulated Uno's network, on its one serial port, which is the console's too (avr8js; the modem of
/// tools/rp2040-sim/devices, whose connections are the PC's own sockets): HttpClient over EspAtNet reads a page of 3,000 bytes
/// from this test's server on 127.0.0.1, with the firmware of 1.7 and of 2.2, and says on a pin that every byte was right; the
/// modem takes what the program prints for commands, and nothing of it disturbs the page.
/// </summary>
public sealed class UnoEspAtNetTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [AvrSimulatorTheory]
    [InlineData("1.7")]
    [InlineData("2.2")]
    [RunsLong]
    public async Task A_page_comes_whole_over_the_modem_on_the_consoles_port(string firmware)
    {
        using var web = new TcpListener(IPAddress.Loopback, 0);
        web.Start();
        var serving = Task.Run(async () =>
        {
            using var client = await web.AcceptTcpClientAsync();
            var buffer = new byte[512];
            var request = "";
            while (!request.EndsWith("\r\n\r\n", StringComparison.Ordinal))
            {
                var count = await client.GetStream().ReadAsync(buffer);
                Assert.NotEqual(0, count);
                request += Encoding.ASCII.GetString(buffer, 0, count);
            }

            var page = Enumerable.Range(0, 3_000).Select(i => (byte)(i * 7 + (i >> 8)));
            await client.GetStream().WriteAsync((byte[])[.. "HTTP/1.1 200 OK\r\nContent-Length: 3000\r\n\r\n"u8, .. page]);
            return request;
        });
        var folder = Directory.CreateDirectory(_scratch).FullName;
        var dll = Path.Combine(folder, "UnoWeb.dll");
        await File.WriteAllBytesAsync(dll, CSharpCompiler.Compile(["""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            const int Right = 13, Wrong = 12;
            Pin.Output(Right);
            Pin.Output(Wrong);
            Uart.Open(0, tx: 1, rx: 0, baud: 115200);
            Console.WriteLine("joining");
            var joined = EspAt.Open(0) && EspAt.Connect("lab", "secret");
            Console.WriteLine(joined ? "joined" : "not joined");
            var http = new HttpClient<EspAtNet>(new EspAtNet(), "web.test");
            var good = http.Get("/page") && http.Status == 200;
            Console.WriteLine("reading");
            Bytes64 piece = default;
            var total = 0;
            int count;
            while ((count = http.Read(piece)) > 0)
            {
                for (var i = 0; i < count; i++)
                {
                    good &= piece[i] == (byte)(total * 7 + (total >> 8));
                    total++;
                }
            }

            Pin.Write(good && count == 0 && total == 3000 ? Right : Wrong, true);
            while (true)
            {
            }
            """], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "UnoWeb"));
        File.Copy(PicoBuild.ComponentsAssembly, Path.Combine(folder, "ChipSharp.Components.dll"));
        File.Copy(PicoBuild.HardwareAssembly, Path.Combine(folder, "ChipSharp.Hardware.dll"));
        var image = await ChipBuilds.CliBuildDllAsync(dll, "UnoWeb", "uno", folder, ".hex");

        var run = await AvrSimulator.RunAsync(image, 6_000, "--serial", $"0=espat@{firmware},web.test=127.0.0.1:{((IPEndPoint)web.LocalEndpoint).Port}");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.StartsWith("GET /page HTTP/1.1\r\nHost: web.test\r\n", await serving.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Contains(run.Pins, change => change is { Pin: "D13", State: "high" });
        Assert.DoesNotContain(run.Pins, change => change is { Pin: "D12", State: "high" });
    }
}
