using System.Net;
using System.Net.Sockets;
using System.Text;
using ChipSharp.Tests.Host;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Library;

/// <summary>
/// WifiAccessPoint on the PC (networking N5a): a stand-in that starts at once, says the PC's loopback address, where the
/// program's own servers are, and that nobody joins; it and Wifi's station leave each other alone. A program serves a page
/// over Net while it is up, to a client of this test on 127.0.0.1. And the messages of the arguments it does not take, which
/// are the library's on every target.
/// </summary>
public sealed class AccessPointHostTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [HostTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    [InlineData("host-vm")]
    public async Task It_starts_at_once_says_the_loopback_address_and_stops_and_starts_again(string target)
    {
        var run = await BuildAndRunAsync("""
            using System;
            using ChipSharp.Hardware;

            State();
            Console.WriteLine(WifiAccessPoint.Start("lab", "password"));
            State();
            WifiAccessPoint.Stop();
            WifiAccessPoint.Stop();
            State();
            Console.WriteLine(WifiAccessPoint.Start("a", "", 13, 15));
            Wifi.Disconnect();                          // the station's: the access point stays
            State();

            static void State()
            {
                Console.WriteLine(WifiAccessPoint.IsStarted);
                Console.WriteLine(WifiAccessPoint.Address);
                Console.WriteLine(WifiAccessPoint.Stations);
            }
            """, "States", target);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["False", "0.0.0.0", "0", "True", "True", "127.0.0.1", "0", "False", "0.0.0.0", "0", "True", "True", "127.0.0.1", "0"],
            Lines(run));
    }

    [HostTheory]
    [InlineData("host")]
    [InlineData("host-vm")]
    public async Task A_page_is_served_over_Net_while_it_is_up(string target)
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        var program = await ChipBuilds.CliBuildAsync($$"""
            using System;
            using ChipSharp.Hardware;

            WifiAccessPoint.Start("lab", "password");
            var listener = Net.Listen({{port}});
            Span<byte> request = stackalloc byte[64];
            var client = Net.Accept(listener, 30_000);
            Console.WriteLine(Net.Read(client, request, 10_000));
            Net.Write(client, "HTTP/1.1 200 OK\r\nConnection: close\r\n\r\nhello"u8, 10_000);
            Net.Close(client);
            Net.Close(listener);
            """, "Page" + target.Replace("-", ""), target, _scratch, ".exe");
        var run = HostRun.RunAsync(program, [], _scratch);

        using var client = new TcpClient();
        for (var tries = 0; !client.Connected; tries++)
        {
            try
            {
                await client.ConnectAsync(IPAddress.Loopback, port);
            }
            catch (SocketException) when (tries < 200 && !run.IsCompleted)
            {
                await Task.Delay(50);                    // the program has not come to its listener yet
            }
        }

        await client.GetStream().WriteAsync("GET / HTTP/1.1\r\n\r\n"u8.ToArray());
        var page = await new StreamReader(client.GetStream(), Encoding.ASCII).ReadToEndAsync();

        Assert.Equal("HTTP/1.1 200 OK\r\nConnection: close\r\n\r\nhello", page);
        Assert.Equal(["18"], Lines(await run));
    }

    [HostTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task What_it_does_not_take_stops_the_program_with_what_it_takes(string target)
    {
        const string Name = "System.ArgumentException: An access point's network name has 1 to 32 bytes of UTF-8. (Parameter 'network')";
        const string Password = "System.ArgumentException: An access point's password is \"\" for an open network, or 8 to 63 characters " +
            "(WPA2's passphrase). (Parameter 'password')";
        static string Channel(int value) =>
            $"System.ArgumentOutOfRangeException: An access point's channel is 1 to 13. (Parameter 'channel')|Actual value was {value}.";
        static string Stations(int value) =>
            $"System.ArgumentOutOfRangeException: An access point takes 1 to 15 stations at a time. (Parameter 'maxStations')|Actual value was {value}.";

        var run = await BuildAndRunAsync("""
            using System;
            using ChipSharp.Hardware;

            Try(null, "password", 1, 4);
            Try("lab", null, 1, 4);
            Try("", "password", 1, 4);
            Try("123456789012345678901234567890123", "password", 1, 4);     // 33 bytes
            Try("€€€€€€€€€€€", "password", 1, 4);                           // 11 characters, 33 bytes
            Try("lab", "1234567", 1, 4);
            Try("lab", "1234567890123456789012345678901234567890123456789012345678901234", 1, 4);   // 64
            Try("lab", "password", 0, 4);
            Try("lab", "password", 14, 4);
            Try("lab", "password", 1, 0);
            Try("lab", "password", 1, 16);
            Try("12345678901234567890123456789012", "123456789012345678901234567890123456789012345678901234567890123", 13, 15);
            Console.WriteLine(WifiAccessPoint.IsStarted);

            static void Try(string network, string password, int channel, int stations)
            {
                try
                {
                    Console.WriteLine(WifiAccessPoint.Start(network, password, channel, stations));
                }
                catch (Exception e)
                {
                    Console.WriteLine($"{e.GetType()}: {e.Message}");
                }
            }
            """, "Arguments", target);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(
        [
            "System.ArgumentNullException: Value cannot be null. (Parameter 'network')",
            "System.ArgumentNullException: Value cannot be null. (Parameter 'password')",
            Name, Name, Name, Password, Password, .. Channel(0).Split('|'), .. Channel(14).Split('|'), .. Stations(0).Split('|'),
            .. Stations(16).Split('|'), "True", "True",                          // 32 bytes and 63 characters: the most
        ], Lines(run));
    }

    private async Task<ProgramRun> BuildAndRunAsync(string source, string name, string target) =>
        await HostRun.RunAsync(await ChipBuilds.CliBuildAsync(source, name + target.Replace("-", ""), target, _scratch, ".exe"), [], _scratch);

    private static string[] Lines(ProgramRun run) => run.Text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
}
