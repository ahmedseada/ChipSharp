using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Host;

/// <summary>
/// The mistakes that stop a program that uses Net, on the PC (host, host-c, host-vm), with the message .NET's exception
/// would have (docs/hardware/net.md): the runtime's (src/ChipSharp.Runtime.Shared/chipsharp_net.c), for what only it can
/// see, a socket number that is not open and one of the wrong kind, each saying what to call instead; the library's
/// (src/ChipSharp.Library/Net.cs), for the arguments: a null, empty or too long host, a port outside 1 to 65535 (a UDP
/// socket's own: 0 to 65535), a datagram's port 0, a datagram over 1472 bytes, a negative timeout, one of 0 for Connect and
/// Resolve. The runtime's eighth stop, a call between Interrupts.Off and Interrupts.Restore, cannot happen on the PC, whose
/// Interrupts.Off holds nothing off: there the call runs. On host and host-c one program, each case chosen by the
/// character the test types into it; on host-vm a program a case. Each stop exits with 1 after what the program printed
/// before it.
/// </summary>
public sealed class NetStopTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>
    /// The program: on host and host-c it reads the case from standard input (ConsolePort's raw bytes; System.Console has
    /// no reading console on the PC) and writes through ConsolePort; on host-vm, whose interpreter has no ConsolePort, the
    /// case is built in (<paramref name="which"/>) and it writes with Console.
    /// </summary>
    private static string Program(int listen, char? which) => (which is null
        ? """
            using System;
            using ChipSharp.Hardware;

            ConsolePort.Open();
            Span<byte> typed = stackalloc byte[1];
            while (ConsolePort.Read(typed) == 0)
            {
            }

            int which = typed[0];

            static void Say(ReadOnlySpan<byte> text)
            {
                ConsolePort.Write(text);
                ConsolePort.Flush();
            }

            """
        : $$"""
            using System;
            using ChipSharp.Hardware;

            int which = '{{which}}';

            static void Say(ReadOnlySpan<byte> text)
            {
                foreach (var b in text)
                {
                    Console.Write((char)b);
                }
            }

            """) + $$"""
        Span<byte> buffer = stackalloc byte[8];
        Span<byte> big = stackalloc byte[1473];
        Span<byte> one = stackalloc byte[1];
        one[0] = (byte)which;
        Say("case "u8);
        Say(one);
        Say("\r\n"u8);
        var zero = which / 1000;               // 0, though no check can see it: the arguments below are the program's
        if (which == 'a') Net.Receive(zero + 5, buffer, out _, 0);
        if (which == 'b') Net.Available(zero + 3);
        if (which == 'c') Net.Read(Net.OpenUdp(0), buffer, 0);
        if (which == 'd') Net.Write(Net.OpenUdp(0), buffer, 0);
        if (which == 'e') { Net.OpenUdp(0); Net.Write(Net.Listen({{listen}}), buffer, 0); }
        if (which == 'f') Net.Accept(Net.OpenUdp(0), 0);
        if (which == 'g') { Net.OpenUdp(0); Net.Send(Net.Listen({{listen}}), new IpEndPoint(IpAddress.Loopback, 9), buffer); }
        if (which == 'h') Net.Receive(Net.Listen({{listen}}), buffer, out _, 0);
        if (which == 'i')
        {
            var on = Interrupts.Off();
            var udp = Net.OpenUdp(0);
            Net.Close(udp);
            Interrupts.Restore(on);
            Say(udp >= 0 ? "a socket under Interrupts.Off True\r\n"u8 : "a socket under Interrupts.Off False\r\n"u8);
        }

        string? none = null;
        if (which == 'j') Net.Resolve(none!, 1000);
        if (which == 'k') Net.Connect("", 80, 1000);
        if (which == 'l') Net.Resolve(new string('a', 254), 1000);
        if (which == 'm') Net.Connect("localhost", zero, 1000);
        if (which == 'n') Net.Connect(IpAddress.Loopback, zero + 65536, 1000);
        if (which == 'o') Net.Listen(zero - 1);
        if (which == 'p') Net.OpenUdp(zero + 65536);
        if (which == 'q') Net.Send(Net.OpenUdp(0), new IpEndPoint(IpAddress.Loopback, zero), buffer);
        if (which == 'r') Net.Send(Net.OpenUdp(0), new IpEndPoint(IpAddress.Loopback, 9), big);
        if (which == 's') Net.Read(Net.OpenUdp(0), buffer, zero - 1);
        if (which == 't') Net.Connect("localhost", 80, zero);
        if (which == 'u') Net.Resolve("localhost", zero);
        if (which == 'v') Net.Accept(Net.Listen({{listen}}), zero - 5);
        Say("went on\r\n"u8);
        """;

    private const string Invalid = "System.InvalidOperationException: ";

    /// <summary>The runtime's stops: the case, and the exception's line.</summary>
    public static TheoryData<string, char, string> RuntimeStops()
    {
        var data = new TheoryData<string, char, string>();
        foreach (var target in Targets)
        {
            data.Add(target, 'a', Invalid + "Net.Receive: socket 5 is not open.");
            data.Add(target, 'b', Invalid + "Net.Available: socket 3 is not open.");
            data.Add(target, 'c', Invalid + "Net.Read: socket 0 is a UDP socket: use Net.Receive.");
            data.Add(target, 'd', Invalid + "Net.Write: socket 0 is a UDP socket: use Net.Send.");
            data.Add(target, 'e', Invalid + "Net.Write: socket 1 is a listener: use the sockets Net.Accept gives.");
            data.Add(target, 'f', Invalid + "Net.Accept: socket 0 is not a listener.");
            data.Add(target, 'g', Invalid + "Net.Send: socket 1 is not a UDP socket: use Net.Write.");
            data.Add(target, 'h', Invalid + "Net.Receive: socket 0 is not a UDP socket: use Net.Read.");
        }

        return data;
    }

    /// <summary>The library's stops: the case, and the exception .NET would throw for it (its type's name and message).</summary>
    public static TheoryData<string, char, string> ArgumentStops()
    {
        const string Host = "A host is a name of 1 to 253 bytes of UTF-8 (RFC 1035: 255 in the form a name server is sent) or a " +
            "dotted address such as \"10.0.2.2\".";
        var data = new TheoryData<string, char, string>();
        foreach (var target in Targets)
        {
            data.Add(target, 'j', Line(new ArgumentNullException("host", "Value cannot be null.")));
            data.Add(target, 'k', Line(new ArgumentException(Host, "host")));
            data.Add(target, 'l', Line(new ArgumentException(Host, "host")));
            data.Add(target, 'm', Line(new ArgumentOutOfRangeException("port", 0, "A port is 1 to 65535.")));
            data.Add(target, 'n', Line(new ArgumentOutOfRangeException("port", 65536, "A port is 1 to 65535.")));
            data.Add(target, 'o', Line(new ArgumentOutOfRangeException("port", -1, "A port is 1 to 65535.")));
            data.Add(target, 'p', Line(new ArgumentOutOfRangeException("localPort", 65536,
                "A UDP socket's own port is 0 to 65535: 0 for any free port.")));
            data.Add(target, 'q', Line(new ArgumentOutOfRangeException("to", 0, "A datagram goes to a port of 1 to 65535.")));
            data.Add(target, 'r', Line(new ArgumentException("A UDP datagram has at most 1472 bytes: an Ethernet frame's 1500, less " +
                "20 for IPv4's header and 8 for UDP's (no fragments).", "datagram")));
            data.Add(target, 's', Line(new ArgumentOutOfRangeException("timeoutMilliseconds", -1,
                "The time a Net call waits cannot be negative: 0 does not wait.")));
            data.Add(target, 't', Line(new ArgumentOutOfRangeException("timeoutMilliseconds", 0,
                "The time Net.Connect waits must be above 0 milliseconds.")));
            data.Add(target, 'u', Line(new ArgumentOutOfRangeException("timeoutMilliseconds", 0,
                "The time Net.Resolve waits must be above 0 milliseconds.")));
            data.Add(target, 'v', Line(new ArgumentOutOfRangeException("timeoutMilliseconds", -5,
                "The time a Net call waits cannot be negative: 0 does not wait.")));
        }

        return data;
    }

    private static readonly string[] Targets = ["host", "host-c", "host-vm"];

    private static string Line(Exception exception) => $"{exception.GetType().FullName}: {exception.Message}";

    [HostTheory]
    [MemberData(nameof(RuntimeStops))]
    public async Task A_socket_that_is_not_open_or_of_the_wrong_kind_stops_the_program_saying_what_to_call(string target,
        char which, string exception) =>
        await StopsAsync(target, which, exception);

    [HostTheory]
    [MemberData(nameof(ArgumentStops))]
    public async Task An_argument_outside_what_the_network_takes_stops_the_program_with_dotnets_exception(string target,
        char which, string exception) =>
        await StopsAsync(target, which, exception);

    [HostTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    [InlineData("host-vm")]
    public async Task A_call_between_Interrupts_Off_and_Restore_runs_on_the_PC(string target)
    {
        var exe = await BuildAsync(target, 'i');

        var (output, errors, exitCode) = await RunAsync(exe, 'i');

        Assert.True(exitCode == 0, output + errors);
        Assert.Equal("case i\r\na socket under Interrupts.Off True\r\nwent on\r\n", output);
        Assert.Empty(errors);
    }

    private async Task StopsAsync(string target, char which, string exception)
    {
        var exe = await BuildAsync(target, which);

        var (output, errors, exitCode) = await RunAsync(exe, which);

        Assert.Equal($"case {which}\r\n", output);
        Assert.Equal($"Unhandled exception. {exception}\r\n", errors);
        Assert.Equal(1, exitCode);
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<Task<string>>> Built = new();

    /// <summary>
    /// The program built for <paramref name="target"/>, once for the test run on host and host-c (each case runs it
    /// again), once a case on host-vm: its listener on a port free when it was built, which a run that stops gives back.
    /// </summary>
    private Task<string> BuildAsync(string target, char which)
    {
        var vm = target == "host-vm";
        var key = vm ? $"{target}-{which}" : target;
        return Built.GetOrAdd(key, _ => new Lazy<Task<string>>(async () =>
        {
            var folder = Path.Combine(Path.GetTempPath(), "chipsharp-tests", "net-stops-" + Environment.ProcessId, key);
            return await Pico.ChipBuilds.CliBuildAsync(Program(FreePort(), vm ? which : null), "NetStops", target, folder, ".exe");
        })).Value;
    }

    private static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    /// <summary>Runs <paramref name="exe"/> with <paramref name="which"/> typed into it: its output, its errors, its exit code.</summary>
    private async Task<(string Output, string Errors, int ExitCode)> RunAsync(string exe, char which)
    {
        Directory.CreateDirectory(_scratch);
        using var process = Process.Start(new ProcessStartInfo(ProgramStore.Runnable(exe))
        {
            WorkingDirectory = _scratch,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        })!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        await process.StandardInput.WriteAsync(which);
        process.StandardInput.Close();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"'{exe}' ran for more than a minute.");
        }

        return (await output, await errors, process.ExitCode);
    }
}
