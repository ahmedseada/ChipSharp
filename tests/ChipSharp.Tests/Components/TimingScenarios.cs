using System.Globalization;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Components;

/// <summary>
/// The pins a board's timing tests use: the line of a 1-Wire bus, a DHT, an HC-SR04's ECHO, an IR receiver or an HX711's
/// DOUT; a second pin (TRIG, PD_SCK); three outputs that show when handlers run; a watched input; a keypad's rows and
/// columns.
/// </summary>
internal sealed record TimingPins(int Line, int Second, int Mark, int Timer, int Edge, int Watched, int[] Rows, int[] Columns)
{
    public static readonly TimingPins Pico = new(15, 14, 16, 17, 18, 13, [2, 3, 4, 5], [6, 7, 8, 9]);
    public static readonly TimingPins Uno = new(10, 11, 12, 13, 19, 14, [2, 3, 4, 5], [6, 7, 8, 9]);
    public static readonly TimingPins Esp32c5 = new(10, 23, 24, 25, 26, 28, [0, 1, 4, 5], [6, 7, 8, 9]);
    public static readonly TimingPins Ch32v003 = new(26, 27, 28, 24, 16, 17, [16, 17, 18, 19], [20, 21, 22, 23]);   // PD2, PD3, ...; PC0-PC7
    public static readonly TimingPins Stm8 = new(19, 20, 21, 22, 23, 26, [19, 20, 21, 22], [23, 26, 27, 28]);         // PC3-PC7, PD2-PD4
    public static readonly TimingPins Esp32 = new(23, 22, 25, 26, 27, 4, [13, 14, 16, 17], [18, 19, 21, 32]);
    public static readonly TimingPins Esp32s3 = new(12, 13, 14, 15, 16, 17, [4, 5, 6, 7], [8, 9, 10, 11]);
}

/// <summary>
/// A 1-Wire read slot's timing on a board, from its pin log: how long the line was low (fall to release; on a log to the
/// microsecond each width is off by up to one, and their mean over the 64 slots, whose falls come at every fraction of a
/// microsecond, is nearer), and when it was sampled after the fall: after <see cref="After"/> and before
/// <see cref="Before"/> microseconds (the scheduled lows that the read saw and did not see), widened by the log's own
/// resolution.
/// </summary>
internal sealed record SlotTiming(double LowMin, double LowMax, double LowMean, double After, double Before)
{
    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"low {LowMin:0.##}-{LowMax:0.##} us (mean {LowMean:0.##}), sampled {After:0.##}-{Before:0.##} us after the fall");
}

/// <summary>What the 1-Wire probe measured: H1's calls back to back, OneWire's own slots, and its reset's presence.</summary>
internal sealed record OneWireTiming(SlotTiming Raw, SlotTiming Driver, double ResetLow, IReadOnlyList<double> WriteOneLows,
    IReadOnlyList<double> WriteZeroLows, double ShortestSlot, double ShortestRecovery, bool PresenceWithout, bool PresenceWith);

/// <summary>What the interrupts probe measured, in microseconds: each event's delay with interrupts on and after Restore.</summary>
internal sealed record MaskTiming(double TimerOn, double PinOn, double OffFor, double TimerAfterRestore, double PinAfterRestore,
    bool TimerHeld, bool PinHeld, double PairMicroseconds, string Counts);

/// <summary>
/// The timing tests of ChipSharp.Hardware's H1 calls (Pin.Low, Pin.Release, Pin.PulseIn, Interrupts.Off and Restore) and of
/// the timing-protocol parts (Ultrasonic, Dht, OneWire, Hx711, IrNec, Keypad) on any <see cref="TimingBoard"/>: the same
/// C# programs, each board's pins put in, and what its simulator's pin log and console show. The answers of the parts are
/// pins driven on a schedule (--input): a simulated program is deterministic, so a first run gives the times of what the
/// program drives (a start pulse's release, a clock's edges, a keypad row's turn) and a second run answers at times
/// after them. Nothing answers as it goes, as a device model would.
/// </summary>
internal static class TimingScenarios
{

    // the 1-Wire probe: 64 read slots of H1's calls from 5 ms on, then OneWire's reset at 25 ms and a byte written, then
    // 64 of its read slots from 28 ms on, each slot 300 us after the one before; the second run drives the line low at
    // 0.5 us, 1 us, ... 32 us after each slot's fall, until 60 us after it
    private const int Slots = 64;
    private const int SlotPeriod = 300;
    private const int RawStart = 5_000;
    private const int ResetAt = 25_000;
    private const int DriverStart = 28_000;
    private const double SweepStep = 0.5;
    private const double SweepHold = 60;

    /// <summary>
    /// A 1-Wire read slot, timed: H1's calls back to back with interrupts off (Pin.Low, Pin.Release, Pin.Read), and
    /// OneWire.ReadBit after a Reset (which stretches the low and the wait to the read by counting Pin.Read calls); the
    /// reset's low, the write slots of 0xCC, and the presence pulse a device would give, driven 30 us after the reset's
    /// release, seen (and none without it). Each slot's sample time comes from 64 slots, each with the line driven low
    /// half a microsecond later after its fall than the one before: a read that still sees it high was before.
    /// </summary>
    public static async Task<OneWireTiming> OneWireSlots(TimingBoard board, TimingPins pins, string scratch, ITestOutputHelper output)
    {
        var image = board.Build(scratch, "OneWireSlots", $$"""
            using System;
            using System.Diagnostics;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            const int Line = {{pins.Line}};
            Pin.Release(Line);
            Span<bool> raw = stackalloc bool[{{Slots}}];   // a bool stored as it is: the same path for 0 and 1
            for (var k = 0; k < {{Slots}}; k++)
            {
                long at = {{RawStart}} + k * {{SlotPeriod}}L;
                while (Stopwatch.GetTimestamp() < at)
                {
                }

                var state = Interrupts.Off();
                Pin.Low(Line);
                Pin.Release(Line);
                var bit = Pin.Read(Line);
                Interrupts.Restore(state);
                raw[k] = bit;
            }

            var bus = new OneWire(Line);
            while (Stopwatch.GetTimestamp() < {{ResetAt}})
            {
            }

            var present = bus.Reset();
            bus.Write(0xCC);
            Span<bool> slots = stackalloc bool[{{Slots}}];
            for (var k = 0; k < {{Slots}}; k++)
            {
                long at = {{DriverStart}} + k * {{SlotPeriod}}L;
                while (Stopwatch.GetTimestamp() < at)
                {
                }

                slots[k] = bus.ReadBit();
            }

            Console.Write(present ? 'T' : 'F');
            Console.Write(' ');
            for (var k = 0; k < {{Slots}}; k++)
            {
                Console.Write(raw[k] ? '1' : '0');
            }

            Console.Write(' ');
            for (var k = 0; k < {{Slots}}; k++)
            {
                Console.Write(slots[k] ? '1' : '0');
            }

            Console.WriteLine();
            """);
        const double End = DriverStart + Slots * SlotPeriod + 2_000;
        const double Printed = End / 1000 + 30;   // the line's 131 chars at 115200 baud: 12 ms
        var first = await board.RunAsync(image, Printed, []);
        var line = first.Of(pins.Line);
        var rawLows = Lows(line, RawStart, ResetAt);
        var reset = Lows(line, ResetAt, ResetAt + 2_000)[0];
        var writes = Lows(line, reset.Release, DriverStart);
        var driverLows = Lows(line, DriverStart, End);
        Assert.True(rawLows.Count == Slots && driverLows.Count == Slots && writes.Count == 8, first.ToString());

        // the second run: the sweeps, and a presence pulse from 30 to 150 us after the reset's release
        var drives = new List<Drive>
        {
            new(pins.Line, false, reset.Release + 30), new(pins.Line, true, reset.Release + 150),
        };
        foreach (var lows in new[] { rawLows, driverLows })
        {
            for (var k = 0; k < Slots; k++)
            {
                // the offsets in an order of their own (29 is prime to 64), so that the first slots, which a reset's
                // presence moves, are spread over them
                drives.Add(new Drive(pins.Line, false, lows[k].Fall + SweepStep * (1 + k * 29 % Slots)));
                drives.Add(new Drive(pins.Line, true, lows[k].Fall + SweepHold));
            }
        }

        var second = await board.RunAsync(image, Printed, drives);
        var said = Assert.Single(first.Lines).Split(' ');
        var swept = Assert.Single(second.Lines).Split(' ');
        Assert.True(said.Length == 3 && swept.Length == 3, second.ToString());
        var line2 = second.Of(pins.Line);
        var raw = Timing(board, Lows(line2, RawStart, ResetAt), rawLows, swept[1], drives, 2);
        var driver = Timing(board, Lows(line2, DriverStart, End), driverLows, swept[2], drives, 2 + 2 * Slots);

        // the write slots: 0xCC least significant bit first is 0, 0, 1, 1, 0, 0, 1, 1
        var ones = new List<double>();
        var zeros = new List<double>();
        for (var i = 0; i < 8; i++)
        {
            ((0xCC >> i & 1) != 0 ? ones : zeros).Add(writes[i].Release - writes[i].Fall);
        }

        var slotsAll = writes.Concat(driverLows.Take(1)).ToList();
        var shortest = Enumerable.Range(1, writes.Count).Min(i => slotsAll[i].Fall - slotsAll[i - 1].Fall);
        var recovery = Enumerable.Range(1, writes.Count).Min(i => slotsAll[i].Fall - slotsAll[i - 1].Release);
        var timing = new OneWireTiming(raw, driver, reset.Release - reset.Fall, ones, zeros, shortest, recovery,
            said[0] == "T", swept[0] == "T");
        output.WriteLine($"{board}: H1's calls back to back: {raw}");
        output.WriteLine($"{board}: OneWire.ReadBit: {driver}");
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{board}: reset low {timing.ResetLow:0.#} us; write 1 low {ones.Min():0.##}-{ones.Max():0.##} us, write 0 low " +
            $"{zeros.Min():0.#}-{zeros.Max():0.#} us; slots at least {shortest:0.#} us apart, {recovery:0.##} us high between"));
        output.WriteLine($"{board}: presence without a device {timing.PresenceWithout}, with one {timing.PresenceWith}");
        return timing;
    }

    /// <summary>
    /// Pin.PulseIn timing known pulses from a schedule: highs of 10, 50, 100, 1000 and 5800 us, a low of 80 us, none
    /// within 1 ms (0), and a high going on at the call (waited out) before one of 70 us.
    /// </summary>
    public static async Task<IReadOnlyList<int>> PulseIn(TimingBoard board, TimingPins pins, string scratch, ITestOutputHelper output)
    {
        var image = board.Build(scratch, "PulseIn", $$"""
            using System;
            using System.Diagnostics;
            using ChipSharp.Hardware;

            const int Line = {{pins.Line}};
            Pin.Input(Line);
            while (Stopwatch.GetTimestamp() < 10_000)
            {
            }

            var a = Pin.PulseIn(Line, true, 20_000);
            var b = Pin.PulseIn(Line, true, 20_000);
            var c = Pin.PulseIn(Line, true, 20_000);
            var d = Pin.PulseIn(Line, true, 20_000);
            var e = Pin.PulseIn(Line, true, 20_000);
            var f = Pin.PulseIn(Line, false, 20_000);
            var g = Pin.PulseIn(Line, true, 1_000);
            while (Stopwatch.GetTimestamp() < 30_200)
            {
            }

            var h = Pin.PulseIn(Line, true, 5_000);
            Console.WriteLine(a);
            Console.WriteLine(b);
            Console.WriteLine(c);
            Console.WriteLine(d);
            Console.WriteLine(e);
            Console.WriteLine(f);
            Console.WriteLine(g);
            Console.WriteLine(h);
            """);
        var line = pins.Line;
        var run = await board.RunAsync(image, 40,
        [
            new(line, false), new(line, true, 10_500), new(line, false, 10_510), new(line, true, 11_500), new(line, false, 11_550),
            new(line, true, 12_500), new(line, false, 12_600), new(line, true, 13_500), new(line, false, 14_500),
            new(line, true, 16_000), new(line, false, 21_800), new(line, true, 22_500), new(line, false, 23_000),
            new(line, true, 23_080), new(line, false, 24_000), new(line, true, 30_000), new(line, false, 30_500),
            new(line, true, 31_000), new(line, false, 31_070),
        ]);
        var widths = run.Lines.Select(text => int.Parse(text, CultureInfo.InvariantCulture)).ToList();
        output.WriteLine($"{board}: Pin.PulseIn of 10, 50, 100, 1000, 5800 high, 80 low, none, 70 after one going on: " +
            string.Join(", ", widths));
        return widths;
    }

    /// <summary>The pulses <see cref="PulseIn"/> times, in microseconds.</summary>
    public static readonly int[] Pulses = [10, 50, 100, 1000, 5800, 80, 0, 70];

    /// <summary>
    /// Interrupts.Off and Restore holding back a timer event and a pin event: with interrupts on, Timing.AfterMicroseconds(200)
    /// at 10 ms and the watched pin falling at 10.3 ms run their handlers then; with interrupts off from 20 ms to 20.5 ms
    /// (the Mark pin high meanwhile), the same at 20.2 and 20.3 ms run after Restore. Then 100 pairs of Off and Restore
    /// between two edges of Mark, against two writes alone, for what a pair costs.
    /// </summary>
    public static async Task<MaskTiming> Masking(TimingBoard board, TimingPins pins, string scratch, ITestOutputHelper output)
    {
        var image = board.Build(scratch, "Masking", $$"""
            using System;
            using System.Diagnostics;
            using ChipSharp.Hardware;

            partial class Program
            {
                static volatile int ticks;
                static volatile int edges;

                static void Main()
                {
                    Pin.Output({{pins.Mark}});
                    Pin.Output({{pins.Timer}});
                    Pin.Output({{pins.Edge}});
                    Pin.Input({{pins.Watched}}, Pull.Up);
                    Pin.Watch({{pins.Watched}});
                    while (Stopwatch.GetTimestamp() < 10_000)
                    {
                    }

                    Timing.AfterMicroseconds(200);
                    while (Stopwatch.GetTimestamp() < 20_000)
                    {
                    }

                    Timing.AfterMicroseconds(200);
                    var state = Interrupts.Off();
                    Pin.Write({{pins.Mark}}, true);
                    while (Stopwatch.GetTimestamp() < 20_500)
                    {
                    }

                    Pin.Write({{pins.Mark}}, false);
                    Interrupts.Restore(state);
                    while (Stopwatch.GetTimestamp() < 25_000)
                    {
                    }

                    Pin.Write({{pins.Mark}}, true);
                    for (var i = 0; i < 100; i++)
                    {
                        var s = Interrupts.Off();
                        Interrupts.Restore(s);
                    }

                    Pin.Write({{pins.Mark}}, false);
                    Pin.Write({{pins.Mark}}, true);
                    Pin.Write({{pins.Mark}}, false);
                    Console.Write(ticks);
                    Console.Write(' ');
                    Console.WriteLine(edges);
                }

                [Interrupt(Event.Timer)]
                static void Tick()
                {
                    ticks++;
                    Pin.Write({{pins.Timer}}, (ticks & 1) != 0);
                }

                [Interrupt(Event.Pin)]
                static void Changed()
                {
                    edges++;
                    Pin.Write({{pins.Edge}}, (edges & 1) != 0);
                }
            }
            """);
        var run = await board.RunAsync(image, 30,
            [new(pins.Watched, true), new(pins.Watched, false, 10_300), new(pins.Watched, true, 20_300)]);
        var mark = run.Levels(pins.Mark).Where(p => p.Microseconds > 5_000).ToList();
        var timer = run.Levels(pins.Timer).Where(p => p.Microseconds > 5_000).ToList();
        var edge = run.Levels(pins.Edge).Where(p => p.Microseconds > 5_000).ToList();
        Assert.True(mark.Count == 6 && timer.Count >= 2 && edge.Count >= 2, run.ToString());
        var (rise, fall) = (mark[0].Microseconds, mark[1].Microseconds);
        var pairs = (mark[3].Microseconds - mark[2].Microseconds - (mark[5].Microseconds - mark[4].Microseconds)) / 100;
        var timing = new MaskTiming(timer[0].Microseconds - 10_200, edge[0].Microseconds - 10_300, fall - rise,
            timer[1].Microseconds - fall, edge[1].Microseconds - fall,
            timer[1].Microseconds > fall, edge[1].Microseconds > fall, pairs, Assert.Single(run.Lines));
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{board}: interrupts on: the timer's handler {timing.TimerOn:0.##} us after 10.2 ms, the pin's {timing.PinOn:0.##} us " +
            $"after its change; off for {timing.OffFor:0.#} us: they ran {timing.TimerAfterRestore:0.##} and " +
            $"{timing.PinAfterRestore:0.##} us after Restore; an Off and Restore pair {pairs:0.###} us; {timing.Counts}"));
        return timing;
    }

    /// <summary>
    /// An HC-SR04 measured at 100 ms: TRIG high at least 10 us, then ECHO high from 100.5 ms to 106.327 ms (5827 us: 100
    /// cm, and 1000.5 mm at 20 C, there and back); the program says the microseconds, centimetres and millimetres; and at
    /// 200 ms, with no echo, 0.
    /// </summary>
    public static async Task<(IReadOnlyList<string> Said, double Trigger, double TriggerEnd)> Ultrasonic(TimingBoard board,
        TimingPins pins, string scratch, ITestOutputHelper output)
    {
        var image = board.Build(scratch, "Ultrasonic", $$"""
            using System;
            using System.Diagnostics;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            var sonar = new Ultrasonic(trigger: {{pins.Second}}, echo: {{pins.Line}});
            while (Stopwatch.GetTimestamp() < 100_000)
            {
            }

            var us = sonar.Microseconds();
            Console.WriteLine(us);
            Console.WriteLine(Ultrasonic.Centimeters(us));
            Console.WriteLine(Ultrasonic.Millimeters(us, 20));
            while (Stopwatch.GetTimestamp() < 200_000)
            {
            }

            Console.WriteLine(sonar.Microseconds(10_000));
            """);
        var run = await board.RunAsync(image, 260,
            [new(pins.Line, false), new(pins.Line, true, 100_500), new(pins.Line, false, 106_327)]);
        var trigger = run.Levels(pins.Second).Where(p => p.Microseconds > 100_000).ToList();
        Assert.True(trigger.Count >= 2 && trigger[0].State == "high", run.ToString());
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{board}: TRIG high {trigger[1].Microseconds - trigger[0].Microseconds:0.##} us, low at " +
            $"{trigger[1].Microseconds / 1000:0.###} ms; said {string.Join(", ", run.Lines)}"));
        return (run.Lines, trigger[1].Microseconds - trigger[0].Microseconds, trigger[1].Microseconds);
    }

    /// <summary>
    /// A DHT22 read at 100 ms: the start's low and its release, from a first run with no sensor (false); then the answer,
    /// 30 us after that release, of 23.5 C and 45.0 % (01 C2 00 EB AE), which it says; then the same with a wrong checksum,
    /// false, and the pin log shows its second try.
    /// </summary>
    public static async Task<(IReadOnlyList<string> None, IReadOnlyList<string> Good, IReadOnlyList<string> Bad, double Start,
        int BadStarts)> Dht(TimingBoard board, TimingPins pins, string scratch, ITestOutputHelper output)
    {
        var image = board.Build(scratch, "Dht", $$"""
            using System;
            using System.Diagnostics;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            var air = new Dht({{pins.Line}});
            while (Stopwatch.GetTimestamp() < 100_000)
            {
            }

            var ok = air.Read();
            Console.WriteLine(ok ? air.CelsiusTenths : -1000);
            Console.WriteLine(air.HumidityTenths);
            """);
        var none = await board.RunAsync(image, 150, []);
        var start = Lows(none.Of(pins.Line), 100_000, 110_000)[0];
        var answer = start.Release + 30;
        var good = await board.RunAsync(image, 150, PinTimeline.From(pins.Line, answer, PinTimeline.Dht([0x01, 0xC2, 0x00, 0xEB, 0xAE])));
        var bad = await board.RunAsync(image, 150, PinTimeline.From(pins.Line, answer, PinTimeline.Dht([0x01, 0xC2, 0x00, 0xEB, 0xAF])));
        var starts = Lows(bad.Of(pins.Line), 100_000, 150_000).Count(low => low.Release - low.Fall > 1_000);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{board}: start low {start.Release - start.Fall:0.#} us, released at {start.Release / 1000:0.###} ms; no sensor: " +
            $"{string.Join(" ", none.Lines)}; 23.5 C 45 %: {string.Join(" ", good.Lines)}; a wrong checksum: " +
            $"{string.Join(" ", bad.Lines)}, {starts} starts"));
        return (none.Lines, good.Lines, bad.Lines, start.Release - start.Fall, starts);
    }

    /// <summary>
    /// An NEC frame (address 0, command 162: Wokwi's remote's Power) on the receiver's pin from 100.5 ms, its repeat code
    /// from 208.5 ms, then nothing: IrNec.Receive, polled, says each and then none; through the program's pin event
    /// (IrNec.Watch and OnPinChanged) with <paramref name="pinEvent"/>.
    /// </summary>
    public static async Task<IReadOnlyList<string>> IrNec(TimingBoard board, TimingPins pins, string scratch, bool pinEvent)
    {
        var source = pinEvent
            ? $$"""
            using System;
            using System.Diagnostics;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            partial class Program
            {
                static void Main()
                {
                    IrNec.Watch({{pins.Line}});
                    while (Stopwatch.GetTimestamp() < 400_000)
                    {
                        if (IrNec.TryRead(out var address, out var command, out var repeat))
                        {
                            Console.Write(address);
                            Console.Write(' ');
                            Console.Write(command);
                            Console.WriteLine(repeat ? " repeat" : "");
                        }
                    }
                }

                [Interrupt(Event.Pin)]
                static void Changed() => IrNec.OnPinChanged();
            }
            """
            : $$"""
            using System;
            using System.Diagnostics;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            var ir = new IrNec({{pins.Line}});
            while (Stopwatch.GetTimestamp() < 100_000)
            {
            }

            for (var i = 0; i < 3; i++)
            {
                if (ir.Receive(out var address, out var command, out var repeat))
                {
                    Console.Write(address);
                    Console.Write(' ');
                    Console.Write(command);
                    Console.WriteLine(repeat ? " repeat" : "");
                }
                else
                {
                    Console.WriteLine("none");
                }
            }
            """;
        var image = board.Build(scratch, pinEvent ? "IrNecEvent" : "IrNec", source);
        var drives = new List<Drive> { new(pins.Line, true) };
        drives.AddRange(PinTimeline.From(pins.Line, 100_500, PinTimeline.Nec(0, 162)));
        drives.AddRange(PinTimeline.From(pins.Line, 208_500, PinTimeline.NecRepeat()));
        var run = await board.RunAsync(image, pinEvent ? 410 : 700, drives);
        return run.Lines;
    }

    /// <summary>
    /// A 4x4 keypad scanned every millisecond from 100 ms on (Keypad.Read), 40 times, each scan's key or '-': with
    /// column 2 held low from 110 to 130 ms (every row sees it: several keys, none said), and the pin log of the scan at
    /// 100 ms (each row low in its turn, then let go).
    /// </summary>
    public static async Task<(string Keys, IReadOnlyList<int> Order, IReadOnlyList<string> RowStates)> KeypadColumnHeld(
        TimingBoard board, TimingPins pins, string scratch)
    {
        var image = KeypadImage(board, pins, scratch);
        var run = await board.RunAsync(image, 150,
            [new(pins.Columns[1], false, 110_000), new(pins.Columns[1], true, 130_000)]);
        var scan = run.Pins.Where(p => pins.Rows.Contains(p.Pin) && p.Microseconds >= 100_000 && p.Microseconds < 100_900).ToList();
        var order = scan.Where(p => p.State == "low").Select(p => Array.IndexOf(pins.Rows, p.Pin)).ToList();
        var states = scan.Where(p => p.Pin == pins.Rows[2]).Select(p => p.State).ToList();
        return (Assert.Single(run.Lines), order, states);
    }

    /// <summary>
    /// The key '8' (row 3, column 2) held for the scans at 105 to 124 ms: column 2 driven low only from between row 2's
    /// turn and row 3's to between row 3's and row 4's in those scans (their times from a run with no key), so that row 3
    /// alone reads it low; the debounce says it once. Where the drives move the scans (a scan that sees a key takes
    /// longer, and the next one's wait for its time ends a turn of its loop later), the times are taken again from the
    /// run with them, until they stay.
    /// </summary>
    public static async Task<string> KeypadKey(TimingBoard board, TimingPins pins, string scratch, ITestOutputHelper output)
    {
        var image = KeypadImage(board, pins, scratch);
        List<((double Fall, double Release) Before, (double Fall, double Release) Turn, (double Fall, double Release) After)> Turns(BoardRun run)
        {
            var (two, three, four) = (RowTurns(run, pins.Rows[1]), RowTurns(run, pins.Rows[2]), RowTurns(run, pins.Rows[3]));
            Assert.True(two.Count == three.Count && three.Count == four.Count, run.ToString());
            return [.. three.Select((turn, i) => (two[i], turn, four[i]))];
        }

        // each scan's pair of drives: low from between row 2's turn and row 3's, high from between row 3's and row 4's
        (Drive Low, Drive High)[] Plan(BoardRun run) =>
        [
            .. Turns(run).Select(scan => (new Drive(pins.Columns[1], false, (scan.Before.Release + scan.Turn.Fall) / 2),
                new Drive(pins.Columns[1], true, (scan.Turn.Release + scan.After.Fall) / 2))),
        ];

        bool[] Fits(BoardRun run, (Drive Low, Drive High)[] drives)
        {
            var turns = Turns(run);
            Assert.Equal(drives.Length, turns.Count);
            return [.. turns.Select((scan, i) =>
                drives[i].Low.Microseconds > scan.Before.Release && drives[i].Low.Microseconds < scan.Turn.Fall
                && drives[i].High.Microseconds > scan.Turn.Release && drives[i].High.Microseconds < scan.After.Fall)];
        }

        var first = await board.RunAsync(image, 150, []);
        var narrowest = Turns(first).Min(scan => Math.Min(scan.Turn.Fall - scan.Before.Release, scan.After.Fall - scan.Turn.Release));
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{board}: {narrowest:0.##} us at least between a row's turn and the next"));
        Assert.True(narrowest >= 4 * board.Resolution,
            $"{board}: the time between two rows' turns ({narrowest} us) is too short for the pin log's {board.Resolution} us");

        // a scan's times hang on what the scans before it saw alone: keep the drives of the scans that fitted, take the
        // others' from the run, and the first scan that does not fit comes later each run
        var drivesNow = Plan(first);
        for (var attempt = 0; attempt < 21; attempt++)
        {
            var run = await board.RunAsync(image, 150, [.. drivesNow.SelectMany(pair => new[] { pair.Low, pair.High })]);
            var fits = Fits(run, drivesNow);
            if (fits.All(fit => fit))
            {
                output.WriteLine($"{board}: the key's drives fitted the scans at run {attempt + 2}");
                return Assert.Single(run.Lines);
            }

            var planned = Plan(run);
            drivesNow = [.. drivesNow.Select((pair, i) => fits[i] ? pair : planned[i])];
        }

        throw new InvalidOperationException($"{board}: the column's drives did not settle between the rows' turns.");
    }

    /// <summary>
    /// An HX711 read at 100 ms with a 20 ms bound: DOUT held low (ready, every bit 0); DOUT held high (never ready, false);
    /// and, where the clock's low phases are long enough for the pin log, 0x3C5A96 served a bit in each low phase before
    /// its rising edge (their times from the first run), as the converter shifts it out.
    /// </summary>
    public static async Task<(string Zero, string NotReady, string? Served, IReadOnlyList<(double Rise, double High)> Pulses)> Hx711(
        TimingBoard board, TimingPins pins, string scratch, ITestOutputHelper output, bool serve)
    {
        var image = board.Build(scratch, "Hx711", $$"""
            using System;
            using System.Diagnostics;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            var scale = new Hx711(clock: {{pins.Second}}, data: {{pins.Line}});
            while (Stopwatch.GetTimestamp() < 100_000)
            {
            }

            var ok = scale.Read(out var raw, 20);
            Console.Write(ok ? 'T' : 'F');
            Console.Write(' ');
            Console.WriteLine(raw);
            """);
        var zero = await board.RunAsync(image, 130, [new(pins.Line, false)]);
        var notReady = await board.RunAsync(image, 130, [new(pins.Line, true)]);
        var pulses = HighPulses(zero.Of(pins.Second), 100_000);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{board}: {pulses.Count} clock pulses, high {pulses.Min(p => p.High):0.##}-{pulses.Max(p => p.High):0.##} us, " +
            $"{(pulses[^1].Rise - pulses[0].Rise) / (pulses.Count - 1):0.##} us apart"));
        if (!serve)
        {
            return (Assert.Single(zero.Lines), Assert.Single(notReady.Lines), null, pulses);
        }

        const int Value = 0x3C5A96;
        List<Drive> Plan(BoardRun run)
        {
            var edges = HighPulses(run.Of(pins.Second), 100_000);
            var drives = new List<Drive> { new(pins.Line, false) };
            for (var k = 1; k < 24; k++)
            {
                var fall = edges[k - 1].Rise + edges[k - 1].High;
                drives.Add(new Drive(pins.Line, (Value >> (23 - k) & 1) != 0, (fall + edges[k].Rise) / 2));
            }

            drives.Add(new Drive(pins.Line, true, edges[^1].Rise + edges[^1].High + 1));
            return drives;
        }

        bool Fits(BoardRun run, List<Drive> drives)
        {
            var edges = HighPulses(run.Of(pins.Second), 100_000);
            return edges.Count == 25 && Enumerable.Range(1, 23).All(k =>
                drives[k].Microseconds > edges[k - 1].Rise + edges[k - 1].High && drives[k].Microseconds < edges[k].Rise);
        }

        var lowest = Enumerable.Range(1, pulses.Count - 1).Min(k => pulses[k].Rise - pulses[k - 1].Rise - pulses[k - 1].High);
        Assert.True(lowest >= 4 * board.Resolution, $"{board}: the clock's low ({lowest} us) is too short for the pin log's {board.Resolution} us");
        var plan = Plan(zero);
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var run = await board.RunAsync(image, 130, plan);
            if (Fits(run, plan))
            {
                return (Assert.Single(zero.Lines), Assert.Single(notReady.Lines), Assert.Single(run.Lines), pulses);
            }

            plan = Plan(run);
        }

        throw new InvalidOperationException($"{board}: the data's drives did not settle inside the clock's low phases.");
    }

    private static string KeypadImage(TimingBoard board, TimingPins pins, string scratch) => board.Build(scratch, "Keypad", $$"""
        using System;
        using System.Diagnostics;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        var keys = new Keypad({{string.Join(", ", pins.Rows.Concat(pins.Columns))}});
        Span<byte> seen = stackalloc byte[40];
        for (var scan = 0; scan < 40; scan++)
        {
            long at = 100_000 + scan * 1_000L;
            while (Stopwatch.GetTimestamp() < at)
            {
            }

            var key = keys.Read();
            seen[scan] = key == '\0' ? (byte)'-' : (byte)key;
        }

        for (var scan = 0; scan < 40; scan++)
        {
            Console.Write((char)seen[scan]);
        }

        Console.WriteLine();
        """);

    /// <summary>A row's turns (low, then let go) in the scans at 105 to 124 ms.</summary>
    private static List<(double Fall, double Release)> RowTurns(BoardRun run, int row) =>
        [.. Lows(run.Of(row), 105_000, 125_000)];

    /// <summary>
    /// A pin's lows in a stretch of its log: each change to low and the first change after it that is not low (the pin
    /// let go, or driven high), in microseconds.
    /// </summary>
    public static List<(double Fall, double Release)> Lows(IReadOnlyList<LoggedPin> pin, double from, double to)
    {
        var lows = new List<(double, double)>();
        for (var i = 0; i < pin.Count; i++)
        {
            if (pin[i].State != "low" || pin[i].Microseconds < from || pin[i].Microseconds >= to || (i > 0 && pin[i - 1].State == "low"))
            {
                continue;
            }

            var end = pin.Skip(i + 1).FirstOrDefault(p => p.State != "low");
            if (end is not null)
            {
                lows.Add((pin[i].Microseconds, end.Microseconds));
            }
        }

        return lows;
    }

    /// <summary>A pin's high pulses from a time on: when each rose and how long it stayed high, in microseconds.</summary>
    public static List<(double Rise, double High)> HighPulses(IReadOnlyList<LoggedPin> pin, double from)
    {
        var pulses = new List<(double, double)>();
        double? rise = null;
        foreach (var change in pin.Where(p => p.Microseconds >= from))
        {
            if (change.State == "high")
            {
                rise ??= change.Microseconds;
            }
            else if (rise is { } start)
            {
                pulses.Add((start, change.Microseconds - start));
                rise = null;
            }
        }

        return pulses;
    }

    /// <summary>
    /// A sweep's slot timing: the lows of the run with the line driven (the drives of slot k at 2k and 2k + 1 from
    /// <paramref name="first"/> on), and what each read said: one that saw the line low sampled after its drive.
    /// </summary>
    private static SlotTiming Timing(TimingBoard board, List<(double Fall, double Release)> lows,
        List<(double Fall, double Release)> unswept, string bits, List<Drive> drives, int first)
    {
        Assert.True(lows.Count == Slots && bits.Length == Slots, $"{board}: {lows.Count} slots, read {bits}");
        var after = double.NegativeInfinity;
        var before = double.PositiveInfinity;
        var used = 0;
        for (var k = 0; k < Slots; k++)
        {
            // the offsets are from this run's own falls: one the drives moved (its loop's wait for the time ended a
            // turn later) still counts, unless the line was let go again before its read could have come
            var offset = drives[first + 2 * k].Microseconds!.Value - lows[k].Fall;
            if (drives[first + 2 * k + 1].Microseconds!.Value - lows[k].Fall < SweepHold / 2)
            {
                continue;
            }

            used++;
            if (bits[k] == '0')
            {
                after = Math.Max(after, offset);
            }
            else
            {
                before = Math.Min(before, offset);
            }
        }

        Assert.True(used >= Slots * 3 / 4, $"{board}: only {used} of the slots stayed where they were");

        // the log's times are rounded to its resolution: a fall is known to half of it
        var half = board.Resolution / 2;
        var widths = unswept.Select(low => low.Release - low.Fall).ToList();
        return new SlotTiming(widths.Min(), widths.Max(), widths.Average(), Math.Max(0, Math.Min(after, before) - half),
            Math.Max(after, before) + half);
    }
}
