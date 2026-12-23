using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Tests.Qemu;

namespace ChipSharp.Tests.Renode;

/// <summary>A pin driven from outside from a time on (milliseconds of virtual time).</summary>
internal sealed record RenodeInput(int Pin, bool High, double AtMilliseconds);

/// <summary>Bytes a serial port receives at a time.</summary>
internal sealed record RenodeSend(int Port, byte[] Bytes, double AtMilliseconds);

/// <summary>The voltage on an analog input from a time on (milliseconds of virtual time): one of the machine's <see cref="RenodeAnalogInput"/>.</summary>
internal sealed record RenodeVoltage(int Pin, double Volts, double AtMilliseconds);

/// <summary>What a run is: the board, the program (an .elf), how long it runs at most, what the world does meanwhile.</summary>
internal sealed record RenodeOptions(RenodeMachine Machine, string Elf, double Milliseconds)
{
    public IReadOnlyList<RenodeInput> Inputs { get; init; } = [];

    public IReadOnlyList<RenodeSend> Sends { get; init; } = [];

    public IReadOnlyList<RenodeVoltage> Voltages { get; init; } = [];

    /// <summary>
    /// The times (milliseconds of virtual time) the core is reset, as the board's reset button does it: the core starts
    /// again from the vector table (<c>cpu Reset</c>, the machine's VTOR set again), while the memories keep what they
    /// hold, the flash's storage area among them; each a line <c>reset 0 cpu</c> in the events. Renode's peripherals are
    /// not reset with it: the program's start-up sets up again what it uses.
    /// </summary>
    public IReadOnlyList<double> Resets { get; init; } = [];

    /// <summary>
    /// Monitor commands run once the program is loaded and the watches are set, before the time runs: what the board has
    /// that the platform's description cannot say, such as an SD card from an image file (<c>machine SdCardFromFile</c>).
    /// </summary>
    public IReadOnlyList<string> Commands { get; init; } = [];
}

/// <summary>How a run ended: the program ended (chipsharp_halt), it failed (a fault or the failure stop), or the time ran out.</summary>
internal enum RenodeStop
{
    Finished,
    Failed,
    TimeUp,
}

/// <summary>A line of the events file: when, what (pin, edge, baud), which pin or port, and its value.</summary>
internal sealed record RenodeEvent(double Milliseconds, string Kind, int Number, string Value);

/// <summary>What a run saw: why it stopped, where the core was, the watches' events, what each serial port sent.</summary>
internal sealed class RenodeResult
{
    public required RenodeStop Stop { get; init; }

    /// <summary>The function the core was in when the run ended (Renode's sysbus FindSymbolAt of its PC).</summary>
    public required string StoppedIn { get; init; }

    public required IReadOnlyList<RenodeEvent> Events { get; init; }

    public required IReadOnlyDictionary<int, byte[]> Serial { get; init; }

    /// <summary>What Renode's monitor said, for messages.</summary>
    public required string Monitor { get; init; }

    public byte[] SerialOf(int port) => Serial.TryGetValue(port, out var bytes) ? bytes : [];

    public string Text(int port = 0) => Encoding.UTF8.GetString(SerialOf(port));

    /// <summary>The pins' changes: (milliseconds, pin, state), "low" and "high" while driven.</summary>
    public IEnumerable<(double Milliseconds, int Pin, string State)> Pins =>
        Events.Where(e => e.Kind == "pin").Select(e => (e.Milliseconds, e.Number, e.Value));

    public override string ToString() =>
        $"{Stop} in {StoppedIn}\nserial 0: {Text()}\n" +
        string.Join("\n", Events.Take(400).Select(e => string.Create(CultureInfo.InvariantCulture,
            $"[{e.Milliseconds,10:0.000} ms] {e.Kind} {e.Number} {e.Value}")));
}

/// <summary>
/// Runs a program in Renode, headless (<c>--disable-gui</c>), driven through its monitor over a socket (<c>-P</c>): the
/// machine's platform with ChipSharp's overlay, the .elf, the watches of <see cref="RenodeScript"/>, a server socket
/// terminal on each serial port (<c>emulation CreateServerSocketTerminal</c>, <c>connector Connect</c>), which the run
/// reads; then the virtual time run in steps (<c>emulation RunFor</c>) to each time the world acts (a pin driven,
/// <c>chipsharp_drive</c>; bytes received, the UART's <c>WriteChar</c>), and to the end. Time is virtual and advances at
/// once while the core sleeps (<c>emulation SetAdvanceImmediately</c>): a run is as fast as Renode executes the program's
/// instructions. At most two runs at a time: the PC is shared.
/// </summary>
internal static partial class RenodeRun
{
    /// <summary>The Renode runs at once, two at most: this class's, and tools/stm32-sim/device-mode.mjs's (DeviceModeRun).</summary>
    internal static readonly SemaphoreSlim Runs = new(2);

    /// <summary>Runs <paramref name="options"/>; <paramref name="folder"/> holds its files (the platform, the script, the events).</summary>
    public static async Task<RenodeResult> RunAsync(RenodeOptions options, string folder)
    {
        var renode = RenodeTools.Renode ?? throw new InvalidOperationException(RenodeTools.Missing);
        Directory.CreateDirectory(folder);
        var machine = options.Machine;
        var platform = Path.Combine(folder, machine.Target + ".repl");
        var script = Path.Combine(folder, "chipsharp.py");
        var events = Path.Combine(folder, "events.txt");
        await File.WriteAllTextAsync(platform, machine.Description());
        await File.WriteAllTextAsync(script, machine.Script(events));

        await Runs.WaitAsync();
        try
        {
            return await RunInRenodeAsync(renode, options, platform, script, events);
        }
        finally
        {
            Runs.Release();
        }
    }

    private static async Task<RenodeResult> RunInRenodeAsync(string renode, RenodeOptions options, string platform,
        string script, string events)
    {
        var machine = options.Machine;
        var monitorPort = FreePort();
        var start = new ProcessStartInfo(renode)
        {
            WorkingDirectory = Path.GetDirectoryName(renode)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        // a configuration of its own: two Renodes at once both write the monitor's history (%APPDATA%\renode\history, the
        // configuration's history-path), and the second one's write fails and ends it
        var folder = Path.GetDirectoryName(platform)!;
        var configuration = Path.Combine(folder, "renode.config");
        await File.WriteAllTextAsync(configuration, $"[general]\nhistory-path = {Path.Combine(folder, "history")}\n");
        foreach (var argument in new[]
        {
            "--disable-gui", "--plain", "--config", configuration, "-P", monitorPort.ToString(CultureInfo.InvariantCulture),
        })
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        KillOnClose.Add(process);
        var log = new StringBuilder();
        process.OutputDataReceived += (_, e) => { lock (log) { log.AppendLine(e.Data); } };
        process.ErrorDataReceived += (_, e) => { lock (log) { log.AppendLine(e.Data); } };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        var said = new StringBuilder();
        var terminals = new List<(RenodeUart Uart, Task<byte[]> Read)>();
        try
        {
            using var monitor = await RenodeMonitor.ConnectAsync(monitorPort, process);
            async Task<string> Do(string command)
            {
                string answer;
                try
                {
                    answer = await monitor.SendAsync(command);
                }
                catch (IOException e)
                {
                    await Task.Delay(500);
                    throw new InvalidOperationException($"Renode stopped answering at: {command}\n{said}\n{Text(log)}", e);
                }

                said.Append("(monitor) ").AppendLine(command).Append(answer);
                if (answer.Contains("There was an error executing command", StringComparison.Ordinal)
                    || answer.Contains("Traceback (most recent call last)", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException($"Renode: {command}\n{answer}\n{Text(log)}");
                }

                return answer;
            }

            foreach (var model in machine.Models)
            {
                await Do($"include @{Slashes(model)}");
            }

            await Do($"mach create \"{machine.Target}\"");
            await Do($"machine LoadPlatformDescription @{Slashes(platform)}");
            await Do("logLevel 3");
            if (machine.SoftDevice is { } softDevice)
            {
                // what the board keeps below the program (ChipSharp's stand-in for the MBR and the SoftDevice), first
                await Do($"sysbus LoadBinary @{Slashes(softDevice.WriteImage(folder))} 0x0");
            }

            await Do($"sysbus LoadELF @{Slashes(options.Elf)}");
            await Do($"cpu VectorTableOffset 0x{machine.VectorTable:x}");
            await Do($"include @{Slashes(script)}");
            if (machine.UsbController is { } controller)
            {
                // the USB host terminal on the chip's core: it enumerates the device once the program connects
                await Do($"{RenodeMachine.UsbTerminal} Register {controller} 0");
            }

            foreach (var command in options.Commands)
            {
                await Do(command);
            }

            foreach (var uart in machine.Uarts)
            {
                var port = FreePort();
                await Do($"emulation CreateServerSocketTerminal {port} \"term{uart.Port}\" false");
                await Do($"connector Connect sysbus.{uart.Peripheral} term{uart.Port}");
                terminals.Add((uart, ReadAllAsync(port)));
            }

            await Do("emulation SetAdvanceImmediately true");

            // the world's acts in time order, then the rest of the time
            var acts = options.Inputs.Select(input => (input.AtMilliseconds, Command: Drive(machine, input)))
                .Concat(options.Sends.SelectMany(send => Send(machine, send).Select(command => (send.AtMilliseconds, Command: command))))
                .Concat(options.Voltages.Select(voltage => (voltage.AtMilliseconds, Command: Voltage(machine, voltage))))
                .Concat(options.Resets.SelectMany(at => Reset(machine).Select(command => (AtMilliseconds: at, Command: command))))
                .OrderBy(act => act.AtMilliseconds).ToList();
            var now = 0.0;
            foreach (var (at, command) in acts)
            {
                if (at > now)
                {
                    await Do($"emulation RunFor \"{Interval(at - now)}\"");
                    now = at;
                }

                await Do(command);
            }

            if (options.Milliseconds > now)
            {
                await Do($"emulation RunFor \"{Interval(options.Milliseconds - now)}\"");
            }

            var stoppedIn = Last(await Do("sysbus FindSymbolAt `cpu PC`"));
            await monitor.QuitAsync();
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
            var serial = new Dictionary<int, byte[]>();
            foreach (var (uart, read) in terminals)
            {
                serial[uart.Port] = await read.WaitAsync(TimeSpan.FromSeconds(10));
            }

            var watched = ReadEvents(events);
            // a machine's script that saw the program reach its failure stop says so ("stop 0 chipsharp_halt_failure": the
            // SoftDevice stand-in's), as a debugger stops at the stop's BKPT, which Renode turns into a HardFault instead
            if (watched.FirstOrDefault(e => e.Kind == "stop") is { } stop)
            {
                stoppedIn = stop.Value;
            }

            return new RenodeResult
            {
                Stop = stoppedIn switch
                {
                    "chipsharp_halt" => RenodeStop.Finished,
                    "chipsharp_unhandled_exception" or "chipsharp_halt_failure" or "fail" => RenodeStop.Failed,
                    _ => RenodeStop.TimeUp,
                },
                StoppedIn = stoppedIn,
                Events = watched,
                Serial = serial,
                Monitor = said.ToString(),
            };
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }

    /// <summary>What Renode printed (its log), its last lines.</summary>
    private static string Text(StringBuilder log)
    {
        lock (log)
        {
            var lines = log.ToString().Split('\n');
            return string.Join('\n', lines.Skip(Math.Max(0, lines.Length - 40)));
        }
    }

    /// <summary>The monitor's command that drives <paramref name="input"/>'s pin from outside.</summary>
    private static string Drive(RenodeMachine machine, RenodeInput input) =>
        machine.PinOf(input.Pin) is null
            ? throw new ArgumentException($"{machine.Target} has no pin {input.Pin} in Renode.")
            : string.Create(CultureInfo.InvariantCulture, $"python \"chipsharp_drive({input.Pin}, {(input.High ? "True" : "False")})\"");

    /// <summary>The monitor's commands that put <paramref name="send"/>'s bytes into its port's UART, one at a time.</summary>
    private static IEnumerable<string> Send(RenodeMachine machine, RenodeSend send)
    {
        var uart = machine.Uarts.SingleOrDefault(u => u.Port == send.Port)
            ?? throw new ArgumentException($"{machine.Target} has no serial port {send.Port} in Renode.");
        return send.Bytes.Select(b => string.Create(CultureInfo.InvariantCulture, $"sysbus.{uart.Peripheral} WriteChar 0x{b:x2}"));
    }

    /// <summary>The monitor's command that puts <paramref name="voltage"/> on its pin's ADC channel (SetVoltage, in microvolts).</summary>
    private static string Voltage(RenodeMachine machine, RenodeVoltage voltage)
    {
        var input = machine.AnalogInputs.SingleOrDefault(a => a.Pin == voltage.Pin)
            ?? throw new ArgumentException($"{machine.Target} has no analog input on pin {voltage.Pin} in Renode.");
        var microvolts = (long)Math.Round(Math.Max(0, voltage.Volts) * 1_000_000);
        return string.Create(CultureInfo.InvariantCulture, $"sysbus.{input.Peripheral} SetVoltage {microvolts} {input.Channel}");
    }

    /// <summary>
    /// The monitor's commands that reset the core (<see cref="RenodeOptions.Resets"/>): a line in the events, the core's
    /// reset, and its vector table where the machine has it (the reset puts VTOR back to 0).
    /// </summary>
    private static string[] Reset(RenodeMachine machine) =>
    [
        "python \"chipsharp_emit('reset 0 cpu')\"",
        "cpu Reset",
        string.Create(CultureInfo.InvariantCulture, $"cpu VectorTableOffset 0x{machine.VectorTable:x}"),
    ];

    private static IReadOnlyList<RenodeEvent> ReadEvents(string path)
    {
        if (!File.Exists(path))
        {
            return [];
        }

        List<RenodeEvent> events = [];
        foreach (var line in File.ReadAllLines(path))
        {
            var parts = line.Split(' ', 4);
            if (parts.Length >= 4 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var ms)
                && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
            {
                events.Add(new RenodeEvent(ms, parts[1], number, parts[3]));
            }
        }

        return events;
    }

    /// <summary>A virtual time as RunFor takes it: hh:mm:ss.ffffff.</summary>
    private static string Interval(double milliseconds) =>
        TimeSpan.FromTicks((long)Math.Round(milliseconds * TimeSpan.TicksPerMillisecond))
            .ToString(@"hh\:mm\:ss\.ffffff", CultureInfo.InvariantCulture);

    /// <summary>The last line of a monitor's answer that says something.</summary>
    private static string Last(string answer) =>
        answer.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() ?? "";

    // a space escaped: the monitor's @path ends at a space (a user's temp folder, C:\Users\First Last\...), not at "\ "
    internal static string Slashes(string path) => Path.GetFullPath(path).Replace('\\', '/').Replace(" ", "\\ ", StringComparison.Ordinal);

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    /// <summary>Everything a server socket terminal sends, until Renode closes it.</summary>
    private static async Task<byte[]> ReadAllAsync(int port)
    {
        using var client = new TcpClient();
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await client.ConnectAsync(IPAddress.Loopback, port);
                break;
            }
            catch (SocketException) when (attempt < 50)
            {
                await Task.Delay(100);
            }
        }

        using var stream = client.GetStream();
        using var bytes = new MemoryStream();
        var buffer = new byte[4096];
        try
        {
            int read;
            while ((read = await stream.ReadAsync(buffer)) > 0)
            {
                bytes.Write(buffer, 0, read);
            }
        }
        catch (IOException)
        {
            // Renode closed it as it quit
        }

        return bytes.ToArray();
    }
}

/// <summary>Renode's monitor over its socket (telnet): a command, and its answer up to the next prompt.</summary>
internal sealed partial class RenodeMonitor : IDisposable
{
    private readonly TcpClient _client;
    private readonly NetworkStream _stream;
    private readonly StringBuilder _received = new();
    private readonly byte[] _buffer = new byte[65536];

    private RenodeMonitor(TcpClient client)
    {
        _client = client;
        _stream = client.GetStream();
    }

    /// <summary>Connects to the monitor of the Renode just started, and reads its banner.</summary>
    public static async Task<RenodeMonitor> ConnectAsync(int port, Process renode)
    {
        var client = new TcpClient();
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await client.ConnectAsync(IPAddress.Loopback, port);
                break;
            }
            catch (SocketException) when (attempt < 300 && !renode.HasExited)
            {
                await Task.Delay(100);
            }
        }

        var monitor = new RenodeMonitor(client);
        await monitor.ReadAnswerAsync();
        return monitor;
    }

    /// <summary>Sends <paramref name="command"/>; its answer (what Renode printed after the echo, before the prompt).</summary>
    public async Task<string> SendAsync(string command)
    {
        await _stream.WriteAsync(Encoding.UTF8.GetBytes(command + "\n"));
        var answer = await ReadAnswerAsync();
        var echo = answer.IndexOf(command, StringComparison.Ordinal);
        return (echo >= 0 ? answer[(echo + command.Length)..] : answer).Trim('\r', '\n', ' ');
    }

    /// <summary>quit: Renode ends.</summary>
    public async Task QuitAsync()
    {
        try
        {
            await _stream.WriteAsync(Encoding.UTF8.GetBytes("quit\n"));
        }
        catch (IOException)
        {
        }
    }

    public void Dispose()
    {
        _stream.Dispose();
        _client.Dispose();
    }

    private async Task<string> ReadAnswerAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        while (true)
        {
            var text = _received.ToString();
            var prompt = Prompt().Match(text);
            if (prompt.Success)
            {
                _received.Clear();
                return text[..prompt.Index];
            }

            var read = await _stream.ReadAsync(_buffer, timeout.Token);
            if (read == 0)
            {
                throw new IOException($"Renode's monitor closed:\n{text}");
            }

            _received.Append(Telnet().Replace(Encoding.Latin1.GetString(_buffer, 0, read), ""));
        }
    }

    /// <summary>The monitor's prompt, (monitor) or (the machine's name), at the end of what came.</summary>
    [GeneratedRegex(@"\((?:monitor|[\w\-]+)\) $")]
    private static partial Regex Prompt();

    /// <summary>Telnet's negotiation (IAC WILL/WONT/DO/DONT option), which the monitor sends first.</summary>
    [GeneratedRegex("ÿ[û-þ].")]
    private static partial Regex Telnet();
}
