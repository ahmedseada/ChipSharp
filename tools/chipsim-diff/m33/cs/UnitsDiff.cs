// The units' differential, the C# side of js/units.mjs: Timer32, Timer32PeriodicAlarm and UnimplementedPeripheral
// driven by the same operations, the same trace written.
using System.Globalization;
using System.Text.Json;
using ChipSharp.Simulators.Rp2040;
using ChipSharp.Simulators.Rp2350;
using IPeripheral = ChipSharp.Simulators.Rp2350.IPeripheral;
using Timer32 = ChipSharp.Simulators.Rp2350.Timer32;
using Timer32PeriodicAlarm = ChipSharp.Simulators.Rp2350.Timer32PeriodicAlarm;
using TimerMode = ChipSharp.Simulators.Rp2350.TimerMode;
using UnimplementedPeripheral = ChipSharp.Simulators.Rp2350.UnimplementedPeripheral;

namespace M33Diff;

internal static class UnitsDiff
{
    private static string DBits(double d) => BitConverter.DoubleToInt64Bits(d).ToString("x16", CultureInfo.InvariantCulture);

    // String(number) for the numbers the operations hold (integers, and a few fractions such as 3.5 and 7.5)
    private static string JsNumber(double d) => d == Math.Floor(d) && Math.Abs(d) < 1e21
        ? ((long)d).ToString(CultureInfo.InvariantCulture)
        : d.ToString("R", CultureInfo.InvariantCulture);

    private sealed class Chip(List<string> output) : FakeChipBase
    {
        public override ILogger Logger { get; } = new ListLogger(output);

        public override TextWriter ConsoleWarn { get; } = new LineWriter(output);
    }

    public static int Run(string[] args)
    {
        if (args.Length != 2)
        {
            Console.Error.WriteLine("usage: m33diff units <ops.json> <trace.txt>");
            return 2;
        }

        using var doc = JsonDocument.Parse(File.ReadAllBytes(args[0]));
        var output = new List<string>();
        var count = 0;
        foreach (var s in doc.RootElement.EnumerateArray())
        {
            count++;
            output.Add("SUITE");
            var clock = new SimulationClock();
            var chip = new Chip(output);
            var timer = new Timer32("T", clock, s.GetProperty("freq").GetDouble());
            var alarm = new Timer32PeriodicAlarm("A", timer, () => output.Add($"fire {DBits(clock.Nanos)} {timer.Counter}"), chip.ConsoleWarn);
            IPeripheral per = new UnimplementedPeripheral(chip, "UNI");
            foreach (var o in s.GetProperty("ops").EnumerateArray())
            {
                var kind = o[0].GetString()!;
                switch (kind)
                {
                    case "tick": clock.Tick(o[1].GetDouble()); break;
                    case "set": timer.Set(o[1].GetDouble(), o[2].GetInt32() != 0); break;
                    case "reset": timer.Reset(); break;
                    case "advance": timer.Advance(o[1].GetDouble()); break;
                    case "top": timer.Top = o[1].GetDouble(); break;
                    case "freq": timer.Frequency = o[1].GetDouble(); break;
                    case "prescaler": timer.Prescaler = o[1].GetDouble(); break;
                    case "enable": timer.Enable = o[1].GetInt32() != 0; break;
                    case "mode": timer.Mode = (TimerMode)o[1].GetInt32(); break;
                    case "aenable": alarm.Enable = o[1].GetInt32() != 0; break;
                    case "target": alarm.Target = o[1].GetDouble(); break;
                    case "per":
                    {
                        var op = o[1].GetInt32();
                        var offset = (uint)o[2].GetInt64();
                        var value = o[3].GetInt64();
                        if (op == 0) output.Add($"PR {per.ReadUint32(offset)}");
                        else if (op == 1) output.Add($"PRV {per.ReadUint32ViaCore(offset, 1)}");
                        else if (op == 2) per.WriteUint32ViaCore(offset, value, 0);
                        else per.WriteUint32Atomic(offset, value, (uint)o[4].GetInt32());
                        break;
                    }
                }

                output.Add($"{kind} c={timer.Counter} raw={DBits(timer.RawCounter)} top={JsNumber(timer.Top)} en={(timer.Enable ? 1 : 0)} " +
                    $"m={(int)timer.Mode} f={JsNumber(timer.Frequency)} p={JsNumber(timer.Prescaler)} t={DBits(clock.Nanos)} " +
                    $"a={(alarm.Enable ? 1 : 0)},{JsNumber(alarm.Target)}");
            }
        }

        File.WriteAllText(args[1], string.Join('\n', output) + "\n");
        Console.Error.WriteLine($"{count} suites, {output.Count} lines");
        return 0;
    }
}
