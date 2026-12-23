using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

using ChipSharp.Simulators.Renode.Core;
using ChipSharp.Simulators.Renode.Core.Extensions;
using ChipSharp.Simulators.Renode.Peripherals.Bus;
using ChipSharp.Simulators.Renode.Peripherals.IRQControllers;
using ChipSharp.Simulators.Renode.Peripherals.Miscellaneous;

namespace RenodeDiff;

/// <summary>
/// The framework and NVIC differentials (a steps file that starts with <c>cfg</c>): the steps are Renode monitor
/// commands, each output after a marker S&lt;n&gt;. kind=nvic runs Renode's NVIC (with a halted Cortex-M3 or M4, its
/// SysTick at <c>freq</c>, <c>mask</c> its priority mask); kind=probe runs FrameworkProbe (renode/FrameworkProbe.cs), a
/// peripheral that drives the framework's registers, timers, threads, scheduled actions and GPIO. <see cref="Script"/>
/// writes Renode's script (and its platform); <see cref="Run"/> is the C# side; both outputs become one line a step
/// (<see cref="Canonical"/>), "S&lt;n&gt; &lt;output&gt;", which the runner compares.
/// </summary>
internal static partial class MonitorRun
{
    private static List<string> Lines(string file) =>
        File.ReadAllLines(file).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();

    private static Dictionary<string, string> Config(List<string> steps) =>
        steps[0].Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(kv => kv.Split('=')).ToDictionary(kv => kv[0], kv => kv[1]);

    /// <summary>Renode's script for <paramref name="stepsFile"/>; its platform goes to <paramref name="replFile"/>.</summary>
    public static string Script(string stepsFile, string replFile, string toolRoot)
    {
        var steps = Lines(stepsFile);
        var cfg = Config(steps);
        var output = new List<string>();
        if (cfg["kind"] == "nvic")
        {
            File.WriteAllText(replFile, $"""
                nvic: IRQControllers.NVIC @ sysbus 0xE000E000
                    priorityMask: {cfg["mask"]}
                    systickFrequency: {cfg["freq"]}
                    IRQ -> cpu@0

                cpu: CPU.CortexM @ sysbus
                    cpuType: "{cfg["cpu"]}"
                    nvic: nvic

                mem0: Memory.MappedMemory @ sysbus 0x0
                    size: 0x1000

                flash: Memory.MappedMemory @ sysbus 0x08000000
                    size: 0x20000

                sram: Memory.MappedMemory @ sysbus 0x20000000
                    size: 0x5000

                """.Replace("\r\n", "\n", StringComparison.Ordinal));
            output.AddRange(["mach create \"m\"", $"machine LoadPlatformDescription @{replFile}", "cpu IsHalted true"]);
        }
        else
        {
            File.WriteAllText(replFile, """
                nvic: IRQControllers.NVIC @ sysbus 0xE000E000
                    IRQ -> cpu@0

                cpu: CPU.CortexM @ sysbus
                    cpuType: "cortex-m3"
                    nvic: nvic

                mem0: Memory.MappedMemory @ sysbus 0x0
                    size: 0x1000

                probe: Miscellaneous.FrameworkProbe @ sysbus 0x40000000

                """.Replace("\r\n", "\n", StringComparison.Ordinal));
            output.AddRange([$"include @{Path.Combine(toolRoot, "renode", "FrameworkProbe.cs")}", "mach create \"m\"",
                $"machine LoadPlatformDescription @{replFile}", "cpu IsHalted true"]);
        }

        for (var n = 0; n < steps.Count - 1; n++)
        {
            var p = steps[n + 1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            void Mark() => output.Add($"echo \"S{n}\"");
            switch (p[0])
            {
            case "w": output.Add($"sysbus WriteDoubleWord {p[1]} {p[2]}"); break;
            case "wb": output.Add($"sysbus WriteByte {p[1]} {p[2]}"); break;
            case "ww": output.Add($"sysbus WriteWord {p[1]} {p[2]}"); break;
            case "r": Mark(); output.Add($"sysbus ReadDoubleWord {p[1]}"); break;
            case "rb": Mark(); output.Add($"sysbus ReadByte {p[1]}"); break;
            case "t": output.Add($"emulation RunFor \"{p[1]}\""); break;
            case "irq": output.Add($"nvic OnGPIO {p[1]} {(p[2] == "1" ? "true" : "false")}"); break;
            case "ack": Mark(); output.Add("nvic AcknowledgeIRQ"); break;
            case "done": Mark(); output.Add($"nvic CompleteIRQ {p[1]}"); break;
            case "pend": output.Add($"nvic SetPendingIRQ {p[1]}"); break;
            case "find": Mark(); output.Add("nvic FindPendingInterrupt"); break;
            case "line": Mark(); output.Add("nvic IRQ IsSet"); break;
            case "masked": Mark(); output.Add("nvic MaskedInterruptPresent"); break;
            case "pending": Mark(); output.Add("nvic GetPendingInterrupts"); break;
            case "call": Mark(); output.Add("probe " + string.Join(' ', p.Skip(1))); break;
            case "get": Mark(); output.Add($"probe {p[1]}"); break;
            default: throw new InvalidDataException(steps[n + 1]);
            }
        }

        output.Add("echo \"END\"");
        output.Add("quit");
        return string.Join("\n", output) + "\n";
    }

    /// <summary>
    /// Renode's console output, or the C# side's, as one line a step: "S&lt;n&gt; " and the step's output with its white
    /// space collapsed (Renode's log lines and the monitor's prompts left out); a last line "END" when the script ran to
    /// its end.
    /// </summary>
    public static List<string> Canonical(string text, bool renode)
    {
        var result = new List<string>();
        int? current = null;
        var buffer = new List<string>();
        var ended = false;
        void Flush()
        {
            if (current is int n)
            {
                result.Add($"S{n} " + string.Join(' ', string.Join(' ', buffer).Split(' ', StringSplitOptions.RemoveEmptyEntries)));
            }
        }

        foreach (var line in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            if (renode && (LogLine().IsMatch(line) || line.StartsWith("(monitor)", StringComparison.Ordinal)
                    || line.StartsWith("Renode", StringComparison.Ordinal) || line.StartsWith("(m)", StringComparison.Ordinal)))
            {
                continue;
            }

            var marker = Marker().Match(line.Trim());
            if (marker.Success || line.Trim() == "END")
            {
                Flush();
                current = marker.Success ? int.Parse(marker.Groups[1].Value, CultureInfo.InvariantCulture) : null;
                ended |= !marker.Success;
                buffer.Clear();
                continue;
            }

            if (current is not null)
            {
                buffer.Add(line.Trim());
            }
        }

        Flush();
        if (ended)
        {
            result.Add("END");
        }

        return result;
    }

    /// <summary>Runs <paramref name="stepsFile"/> on the port and writes what Renode's monitor would print.</summary>
    public static string Run(string stepsFile, bool coarse)
    {
        var steps = Lines(stepsFile);
        var cfg = Config(steps);
        var chip = new HarnessChip { Coarse = coarse };
        var machine = new Machine(chip);
        var output = new StringBuilder();
        NVIC nvic = null!;
        FrameworkProbe probe = null!;
        IDoubleWordPeripheral bus;
        long baseAddress;

        if (cfg["kind"] == "nvic")
        {
            nvic = new NVIC(machine, ulong.Parse(cfg["freq"], CultureInfo.InvariantCulture), (byte)Convert.ToUInt32(cfg["mask"], 16));
            var core = new FakeCortexM(cfg["cpu"]);
            machine.Bus.RegisterCPU(core);
            nvic.AttachCPU(core);
            bus = nvic;
            baseAddress = 0xE000E000;
        }
        else
        {
            probe = new FrameworkProbe(machine);
            bus = probe;
            baseAddress = 0x40000000;
        }

        for (var n = 0; n < steps.Count - 1; n++)
        {
            var step = steps[n + 1];
            var p = step.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            void Out(string s) => output.Append(CultureInfo.InvariantCulture, $"S{n}\n{s}\n");
            switch (p[0])
            {
            case "w":
                bus.WriteDoubleWord(Num(p[1]) - baseAddress, (uint)Num(p[2]));
                break;
            case "wb":
                bus.WriteByteUsingDoubleWord(Num(p[1]) - baseAddress, (byte)Num(p[2]));
                break;
            case "ww":
                bus.WriteWordUsingDoubleWord(Num(p[1]) - baseAddress, (ushort)Num(p[2]));
                break;
            case "r":
                Out(Hex(bus.ReadDoubleWord(Num(p[1]) - baseAddress)));
                break;
            case "rb":
                Out("0x" + bus.ReadByteUsingDoubleWord(Num(p[1]) - baseAddress).ToString("X2", CultureInfo.InvariantCulture));
                break;
            case "t":
                chip.AdvanceBy(RenodeTime(p[1]));
                break;
            case "irq":
                nvic.OnGPIO(int.Parse(p[1], CultureInfo.InvariantCulture), p[2] == "1");
                break;
            case "ack":
                Out(Opt(nvic.AcknowledgeIRQ()));
                break;
            case "done":
                Out(nvic.CompleteIRQ(int.Parse(p[1], CultureInfo.InvariantCulture)) ? "True" : "False");
                break;
            case "pend":
                nvic.SetPendingIRQ(int.Parse(p[1], CultureInfo.InvariantCulture));
                break;
            case "find":
                Out(Opt(nvic.FindPendingInterrupt()));
                break;
            case "line":
                Out(nvic.IRQ.IsSet ? "True" : "False");
                break;
            case "masked":
                Out(nvic.MaskedInterruptPresent ? "True" : "False");
                break;
            case "pending":
                Out("[ " + string.Concat(nvic.GetPendingInterrupts().Select(i => Hex((uint)i) + ", ")) + "]");
                break;
            case "call":
            {
                var method = typeof(FrameworkProbe).GetMethod(p[1])!;
                var arguments = method.GetParameters().Select((x, i) => Convert.ChangeType(
                    x.ParameterType == typeof(bool) ? p[2 + i] == "true" : Num(p[2 + i]), x.ParameterType, CultureInfo.InvariantCulture)).ToArray();
                var result = method.Invoke(probe, arguments);
                Out(result is null ? "" : Format(result));
                break;
            }
            case "get":
                Out(Format(typeof(FrameworkProbe).GetProperty(p[1])!.GetValue(probe)!));
                break;
            default:
                throw new InvalidOperationException(step);
            }
        }

        output.Append("END\n");
        return output.ToString();
    }

    private static string Format(object r) => r switch
    {
        bool b => b ? "True" : "False",
        uint u => Hex(u),
        int i => Hex((uint)i),
        ulong l => Hex((uint)l),
        _ => r.ToString()!,
    };

    private static long Num(string s) => s.StartsWith("0x", StringComparison.Ordinal)
        ? Convert.ToInt64(s[2..], 16)
        : long.Parse(s, CultureInfo.InvariantCulture);

    private static string Hex(uint v) => "0x" + v.ToString("X8", CultureInfo.InvariantCulture);

    private static string Opt(int? v) => v is int i ? Hex((uint)i) : "";

    // as Renode's TimeInterval.TryParse reads "hh:mm:ss.decimals": the decimals as a double times 10^9, cut to an integer
    private static long RenodeTime(string s)
    {
        var parts = s.Split(':');
        var sec = parts[^1];
        var dot = sec.IndexOf('.', StringComparison.Ordinal);
        var whole = ulong.Parse(dot < 0 ? sec : sec[..dot], CultureInfo.InvariantCulture);
        var dec = dot < 0 ? 0UL : (ulong)(double.Parse("0" + sec[dot..], CultureInfo.InvariantCulture) * 1_000_000_000UL);
        var ticks = dec + whole * 1_000_000_000UL;
        if (parts.Length > 1)
        {
            ticks += ulong.Parse(parts[^2], CultureInfo.InvariantCulture) * 60_000_000_000UL;
        }

        if (parts.Length > 2)
        {
            ticks += ulong.Parse(parts[^3], CultureInfo.InvariantCulture) * 3_600_000_000_000UL;
        }

        return (long)ticks;
    }

    [GeneratedRegex(@"^\[\d\d:\d\d:\d\d\.\d+\] \[")]
    private static partial Regex LogLine();

    [GeneratedRegex(@"^S(\d+)$")]
    private static partial Regex Marker();
}
