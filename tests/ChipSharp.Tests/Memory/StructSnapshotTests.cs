using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Simulators.Avr;
using ChipSharp.Targets;
using ChipSharp.Tests.Analysis;
using ChipSharp.Tests.Llvm;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Memory;

/// <summary>
/// A struct copied by value from memory that others can reach is a snapshot (LlvmFunctionWriter's CopyInto): its copy has a
/// fence on both sides when it comes from a static, an array element, an object or a ref, and none between two locals. With
/// an interrupt handler that writes the original at every point of the copy and of what reads it, in twelve shapes (a
/// volatile or a plain flag after the copy or in the callee, no flag, returned from the array or after the flag, static to
/// static, through a ref, more arguments than the AVR's registers, through two calls, written to memory the handler reads),
/// no round sees the handler's bytes: on the simulated Uno at 40 bytes, the handler entered after the n-th instruction of
/// round n (the harness every1.sh ran, inj-avr.mjs, in the test's own loop); on the simulated ESP32-C3 at 128 and 1100 bytes, the
/// timer's own tick moved a little further into the shape each round. And Structs/Large keeps under 200 bytes of the Uno's
/// stack.
/// </summary>
public sealed class StructSnapshotTests(ITestOutputHelper output) : IDisposable
{
    private const string Fence = "call void asm sideeffect \"\", \"~{memory}\"()";

    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    // ---- the .ll

    /// <summary>
    /// Copies of a struct of <paramref name="size"/> bytes from a static, an array, an object (with a heap) and a ref, and of
    /// one as large between two locals.
    /// </summary>
    private static string Copies(int size, bool heap) => $$"""
        using System;
        using System.Runtime.CompilerServices;

        class Program
        {
            static Packet s_item;
            static readonly Packet[] s_items = new Packet[2];
            {{(heap ? "static readonly Box s_box = new Box();" : "")}}

            static void Main()
            {
                Console.WriteLine(FromStatic() + FromArray() + {{(heap ? "FromObject() + " : "")}}FromRef(ref s_items[1]) + BetweenLocals(3));
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            static int FromStatic() { var p = s_item; s_item.Data[0] = 1; return p.Data[0] + p.Data[5]; }

            [MethodImpl(MethodImplOptions.NoInlining)]
            static int FromArray() { var p = s_items[0]; s_items[0].Data[0] = 1; return p.Data[0] + p.Data[5]; }

            {{(heap ? "[MethodImpl(MethodImplOptions.NoInlining)] static int FromObject() { var p = s_box.Item; s_box.Item.Data[0] = 1; return p.Data[0] + p.Data[5]; }" : "")}}

            [MethodImpl(MethodImplOptions.NoInlining)]
            static int FromRef(ref Packet r) { var p = r; r.Data[0] = 1; return p.Data[0] + p.Data[5]; }

            // (of fields: an inline array's element is reached through its address, which makes the local one others may reach)
            [MethodImpl(MethodImplOptions.NoInlining)]
            static int BetweenLocals(int k) { Fields a = default; a.Q0.A = k; var b = a; a.Q0.A = 1; return (int)(b.Q0.A + a.Q0.A); }
        }

        sealed class Box { public Packet Item; }

        struct Packet { public Data Data; }

        [InlineArray({{size}})]
        struct Data { byte e; }

        struct Q { public long A, B, C, D, E; }

        struct Fields { {{string.Join(" ", Enumerable.Range(0, size / 40).Select(i => $"public Q Q{i};"))}} }
        """;

    [Theory]
    [InlineData("pico", 2_040)]
    [InlineData("uno", 40)]
    public void A_copy_from_a_static_an_array_an_object_or_a_ref_has_a_fence_on_both_sides_and_one_between_locals_none(string target,
        int size)
    {
        var heap = target == "pico";
        var ll = Generate(Copies(size, heap), target);

        foreach (var function in heap ? new[] { "FromStatic", "FromArray", "FromObject", "FromRef" } : ["FromStatic", "FromArray", "FromRef"])
        {
            var copies = CopiesIn(LlvmSamples.Define(ll, "Program_" + function));
            Assert.True(copies.Count > 0, function);
            Assert.True(copies.Exists(copy => copy.Fenced), $"{function}: {string.Join("\n", copies)}");
        }

        var locals = CopiesIn(LlvmSamples.Define(ll, "Program_BetweenLocals"));
        Assert.NotEmpty(locals);
        Assert.All(locals, copy => Assert.False(copy.Fenced, copy.Line));
        Assert.DoesNotContain(Fence, LlvmSamples.Define(ll, "Program_BetweenLocals"));
    }

    /// <summary>The memcpy and memmove calls of a function's .ll, each with whether a fence comes right before it and right after.</summary>
    private static List<(string Line, bool Fenced)> CopiesIn(string define)
    {
        var lines = define.Split('\n').Select(line => line.Trim()).ToArray();
        return
        [
            .. Enumerable.Range(1, lines.Length - 2).Where(i => Regex.IsMatch(lines[i], @"^call void @llvm\.mem(cpy|move)\.p0\.p0"))
                .Select(i => (lines[i], lines[i - 1] == Fence && lines[i + 1] == Fence)),
        ];
    }

    // ---- the interrupt at every point

    /// <summary>
    /// The snapshot against a handler that writes the original at every point (struct-copy-every.cs): for each shape the
    /// handler comes once in each round, a little later each time (the harness, or the round's delay, moves it). SHAPES, SIZE,
    /// ROUNDS, WINDOW and STEP are filled in, one shape a program, by <see cref="Every"/>.
    /// </summary>
    private const string EveryProgram = """
        // The snapshot against a handler that writes the original at every point: for each shape the handler comes once in each round, a little later each time (the harness, or the round's delay, moves it).
        using System; using System.Runtime.CompilerServices; using ChipSharp.Hardware;
        #if SWEEP
        Timing.EveryMilliseconds(1); Sweep.Calibrate();
        #else
        Timing.EveryMilliseconds(1000);
        #endif
        for (var s = 0; s < SHAPES; s++) { var wrong = 0; Box.Shape = s; for (var n = 0; n < ROUNDS; n++) { Box.Set((byte)(n * 7 + s)); Box.IsrWrong = 0;
        #if SWEEP
         Sweep.Wait(n);
        #endif
         Box.Mark = n; if (Shapes.Run(s, Box.First) != 0) wrong++; Box.Mark = -1; wrong += Box.IsrWrong; } Console.WriteLine(wrong); Console.WriteLine(Box.Hits); }
        Console.WriteLine("end"); Box.Shape = -1; if (Box.Ticks == 987654321) { for (var i = 1; i < Box.Ticks; i++) Console.WriteLine(Shapes.More(Box.Last, (byte)i, i)); }
        [Interrupt(Event.Timer)] static void Tick() { Box.Ticks++; var s = Box.Shape; if (s < 0 || Box.Mark < 0) return;
         if (s == 11) { if (!Box.Busy) { Box.Hits++; var f = Box.Items[1].Data[0]; for (var i = 1; i < Packet.Size; i++) if (Box.Items[1].Data[i] != (byte)(f + i)) { Box.IsrWrong++; return; } } return; }
         if (s == 4 || (s == 1 || s == 3 ? Box.Plain[0] : Box.Empty)) { Box.Hits++; for (var i = 0; i < Packet.Size; i++) Box.Items[0].Data[i] = (byte)(200 - i * 5); } }
        static class Shapes {
         public static int Run(int s, byte f) { switch (s) {
          case 0: { var p = Box.Items[0]; Box.Empty = true; return Check(p, f, 1); }                      // a volatile flag after the copy
          case 1: { var p = Box.Items[0]; Box.Plain[0] = true; return Check(p, f, 1); }                 // a plain field after it
          case 2: return GiveThenCheck(Box.Items[0], f, 1);                                               // the volatile write in the callee, before it reads
          case 3: return PlainThenCheck(Box.Items[0], f, 1);                                              // a plain write there
          case 4: { var p = Box.Items[0]; var a = Hash(p, 1); Box.Dummy = 1; var b = Hash(p, 1); return a - b; } // no flag: torn is C#'s own, but it must stay what it was
          case 5: { var p = Take(); Box.Empty = true; return Check(p, f, 1); }                            // returned straight from the array
          case 6: { var p = TakeAndGive(); return Check(p, f, 1); }                                       // returned after the flag
          case 7: { Box.Last = Box.Items[0]; Box.Empty = true; return Check(Box.Last, f, 1); }            // straight from one static to another
          case 8: return ByRef(ref Box.Items[0], f);                                                      // read through a ref
          case 9: { var p = Box.Items[0]; Box.Empty = true; return Many(p, f, 1, 2, 3, 4, 5, 6, 7, 8); }  // more arguments than an AVR's registers hold
          case 10: return Outer(Box.Items[0], f);                                                         // through two calls
          default: { var p = Make(f); Box.Busy = true; Box.Items[1] = p; Box.Busy = false; var q = Make((byte)(f + 9)); Box.Busy = true; Box.Items[1] = q; Box.Busy = false; return 0; } // written to memory the handler reads
         } }
         static int Check(Packet p, byte f, int step) { var bad = 0; var a = 1; var b = 2; for (var i = 0; i < Packet.Size; i++) { if (p.Data[i] != (byte)(f + i)) bad++; a = a * 31 + p.Data[i] * step; b ^= a >> 3; if ((a & 7) == step) b += a; else if ((b & 3) == 1) a -= b; } for (var i = Packet.Size - 1; i >= 0; i -= step) { if (p.Data[i] != (byte)(f + i)) bad++; a += p.Data[i] * b; b = b * 5 + a; if (b == 12345) a++; } return (a ^ b) == 123456789 ? 1000 : bad; }
         static int GiveThenCheck(Packet p, byte f, int step) { Box.Empty = true; var bad = 0; var a = 1; var b = 2; for (var i = 0; i < Packet.Size; i++) { if (p.Data[i] != (byte)(f + i)) bad++; a = a * 29 + p.Data[i] * step; b ^= a >> 3; if ((a & 7) == step) b += a; else if ((b & 3) == 1) a -= b; } for (var i = Packet.Size - 1; i >= 0; i -= step) { if (p.Data[i] != (byte)(f + i)) bad++; a += p.Data[i] * b; b = b * 7 + a; if (b == 12345) a++; } return (a ^ b) == 123456789 ? 1000 : bad; }
         static int PlainThenCheck(Packet p, byte f, int step) { Box.Plain[0] = true; var bad = 0; var a = 1; var b = 2; for (var i = 0; i < Packet.Size; i++) { if (p.Data[i] != (byte)(f + i)) bad++; a = a * 27 + p.Data[i] * step; b ^= a >> 3; if ((a & 7) == step) b += a; else if ((b & 3) == 1) a -= b; } for (var i = Packet.Size - 1; i >= 0; i -= step) { if (p.Data[i] != (byte)(f + i)) bad++; a += p.Data[i] * b; b = b * 9 + a; if (b == 12345) a++; } return (a ^ b) == 123456789 ? 1000 : bad; }
         static int Many(Packet p, byte f, long a1, long a2, long a3, long a4, long a5, long a6, long a7, long a8) { var bad = 0; long a = a1; var b = a2; for (var i = 0; i < Packet.Size; i++) { if (p.Data[i] != (byte)(f + i)) bad++; a = a * a3 + p.Data[i] * a4; b ^= a >> 3; if ((a & 7) == a5) b += a; else if ((b & 3) == a6) a -= b; } for (var i = Packet.Size - 1; i >= 0; i--) { if (p.Data[i] != (byte)(f + i)) bad++; a += p.Data[i] * b; b = b * a7 + a; if (b == a8) a++; } return (a ^ b) == 123456789 ? 1000 : bad; }
         static int Hash(Packet p, int step) { var a = 1; var b = 2; for (var i = 0; i < Packet.Size; i++) { a = a * 31 + p.Data[i] * step; b ^= a >> 3; if ((a & 7) == step) b += a; else if ((b & 3) == 1) a -= b; } for (var i = Packet.Size - 1; i >= 0; i -= step) { a += p.Data[i] * b; b = b * 5 + a; if (b == 12345) a++; } return a + b; }
         public static int More(Packet p, byte f, int s) => Check(p, f, s) + Check(Box.Last, 3, s + 1) + GiveThenCheck(p, f, s) + GiveThenCheck(Box.Last, 3, s + 1) + PlainThenCheck(p, f, s) + PlainThenCheck(Box.Last, 3, s + 1) + Many(p, f, s, 2, 3, 4, 5, 6, 7, 8) + Many(Box.Last, f, 1, s, 3, 4, 5, 6, 7, 8);
         static Packet Take() => Box.Items[0];
         static Packet TakeAndGive() { var p = Box.Items[0]; Box.Empty = true; return p; }
         static int ByRef(ref Packet from, byte f) { var p = from; Box.Empty = true; return Check(p, f, 1); }
         static int Outer(Packet p, byte f) { Box.Empty = true; return Check(p, f, 1); }
         static Packet Make(byte f) { Packet p = default; for (var i = 0; i < Packet.Size; i++) p.Data[i] = (byte)(f + i); return p; }
        }
        #if SWEEP
        static class Sweep { static int period; public static void Calibrate() { Loop(1); var t = Box.Ticks; while (Box.Ticks == t) ; Box.Limit = 1000000; period = Loop(Box.Limit); Box.Limit = 1000000; while (Box.Ticks == t + 1) ; period = Math.Min(period, Loop(Box.Limit)); Console.WriteLine(period); }
         static int Loop(int n) { var t = Box.Ticks; var i = 0; for (; i < n && Box.Ticks == t; i++) Box.Dummy = i; return i; }
         public static void Wait(int n) { var t = Box.Ticks; while (Box.Ticks == t) ; Box.Limit = period - WINDOW + n * STEP; Loop(Box.Limit); } }
        #endif
        static class Box { public static readonly Packet[] Items = new Packet[2]; public static Packet Last; public static volatile bool Empty, Busy; public static readonly bool[] Plain = new bool[1]; public static volatile int Mark, Shape, Dummy, IsrWrong, Ticks, Hits, Limit; public static int Sink; public static byte First;
         public static void Set(byte f) { Mark = -1; Empty = false; Plain[0] = false; First = f; for (var i = 0; i < Packet.Size; i++) { Items[0].Data[i] = (byte)(f + i); Items[1].Data[i] = (byte)(f + i); } } }
        struct Packet { public const int Size = SIZE; public Data Data; } [InlineArray(Packet.Size)] struct Data { byte e; }
        """;

    /// <summary>
    /// every.mjs: <see cref="EveryProgram"/> with one <paramref name="shape"/> only (0 to 11), its struct of
    /// <paramref name="size"/> bytes, <paramref name="rounds"/> rounds, and with <paramref name="sweep"/> the timer's own tick
    /// moved by <paramref name="step"/> loops a round from <paramref name="window"/> loops before its time.
    /// </summary>
    internal static string Every(int shape, int size, int rounds, int window, int step, bool sweep)
    {
        var lines = EveryProgram.Split('\n').ToList();
        var first = lines.FindIndex(line => line.Contains("switch (s) {", StringComparison.Ordinal));
        var last = lines.FindIndex(first, line => line.Trim() == "} }");
        var body = lines.GetRange(first + 1, last - first - 1)
            .First(line => line.Trim().StartsWith(shape == 11 ? "default:" : $"case {shape}:", StringComparison.Ordinal));
        body = Regex.Replace(Regex.Replace(body, "//.*$", ""), @"^\s*(case \d+|default):\s*", "").Trim();
        if (shape == 4)
        {
            body = "{ var p = Box.Items[0]; var h = 0; for (var i = 0; i < Packet.Size; i++) h = h * 3 + p.Data[i]; Box.Dummy = h; return h - Sum3(p, 1); }";
        }

        lines.RemoveRange(first, last - first + 1);
        lines.InsertRange(first,
        [
            " public static int Run(int s, byte f) { " + body + " }",
            " static int Sum3(Packet p, int step) { var h = 0; for (var i = 0; i < Packet.Size; i++) h = h * 3 + p.Data[i]; var a = 1; var b = 2; for (var i = 0; i < Packet.Size; i++) { a = a * 31 + p.Data[i] * step; b ^= a >> 3; if ((a & 7) == step) b += a; else if ((b & 3) == 1) a -= b; } for (var i = Packet.Size - 1; i >= 0; i -= step) { a += p.Data[i] * b; b = b * 5 + a; if (b == 12345) a++; } return (a ^ b) == 123456789 ? 1000 : h; }",
        ]);
        var text = string.Join('\n', lines).Replace("for (var s = 0; s < SHAPES; s++)", $"for (var s = {shape}; s < {shape + 1}; s++)", StringComparison.Ordinal)
            .Replace("SIZE", size.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("ROUNDS", rounds.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("WINDOW", window.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("STEP", step.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        return (sweep ? "#define SWEEP\n" : "") + text;
    }

    /// <summary>The rounds on the Uno: the handler comes after the n-th instruction of round n, n from 0 to 599.</summary>
    private const int UnoRounds = 600;

    public static TheoryData<int> Shapes() => [.. Enumerable.Range(0, 12)];

    [SimulatorTheory]
    [MemberData(nameof(Shapes))]
    public async Task On_the_Uno_at_40_bytes_no_round_sees_the_handlers_bytes_with_it_after_every_instruction(int shape)
    {
        var image = await ChipRuns.BuildAsync(Every(shape, 40, UnoRounds, 0, 0, sweep: false), $"Every{shape}x40", "uno", _scratch);
        var symbols = ChipRuns.Symbols(image);
        var injection = new Injection(symbols["Box_Mark"], symbols["timer_next"]);

        var run = await Task.Run(() => ChipRuns.Uno(image, 5_000, injection.After)).WaitAsync(TimeSpan.FromMinutes(3));
        output.WriteLine($"{run}\nrounds {injection.Rounds}, handler entered by the harness {injection.Fired}, rounds over before it {injection.Late}");

        Assert.True(run.ExitCode == 0, run.ToString());
        var lines = run.Console.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);
        Assert.Equal("0", lines[0]);                                                 // wrong rounds
        Assert.Equal("end", lines[2]);
        Assert.InRange(injection.Rounds, UnoRounds, UnoRounds + 1);                 // (and Mark's 0 before the first round)
        Assert.True(injection.Fired > UnoRounds / 2, $"the handler came in {injection.Fired} rounds");
        Assert.True(int.Parse(lines[1], CultureInfo.InvariantCulture) > 0, "the handler never wrote the original");
    }

    /// <summary>
    /// inj-avr.mjs's harness: once Box.Mark has held a round's number n for two instructions, the timer's own interrupt is off
    /// (TIMSK1's OCIE1B) and the n-th instruction after it enters Timer1's compare B interrupt with the time of the next event
    /// set to 0 (timer_next), so that the runtime calls the handler; with interrupts off then, the next instruction that has
    /// them on. A round whose mark goes back to -1 first is over before it.
    /// </summary>
    private sealed class Injection(uint mark, uint next)
    {
        private const int Timsk1 = 0x6f;
        private const int Timer1CompareB = 24;                    // the vector's word address: vector 12
        private int _last;
        private int _same;
        private int _shape;
        private bool _on;
        private long _left = -1;

        public int Rounds { get; private set; }

        public int Fired { get; private set; }

        public int Late { get; private set; }

        public void After(AvrCpu cpu)
        {
            var data = cpu.Data;
            var m = data[mark] | data[mark + 1] << 8 | data[mark + 2] << 16 | data[mark + 3] << 24;
            _same = m == _last ? _same + 1 : 0;
            _last = m;
            if (_on && m >= 0 && m != _shape)
            {
                (_left, _shape) = (m, m);
            }

            if (m >= 0 && !_on && _same == 2)
            {
                (_on, _shape, _left) = (true, m, m);
                Rounds++;
                data[Timsk1] &= unchecked((byte)~4);
            }
            else if (m < 0)
            {
                if (_on && _left > 0)
                {
                    Late++;
                }

                (_on, _left) = (false, -1);
            }

            if (_on && _left >= 0 && --_left < 0)
            {
                if ((cpu.SREG & 0x80) != 0)
                {
                    data.AsSpan((int)next, 4).Clear();
                    cpu.Interrupt(Timer1CompareB);
                    Fired++;
                }
                else
                {
                    _left = 0;
                }
            }
        }
    }

    /// <summary>The rounds on the ESP32-C3: the tick from 220 loops into the shape to 21, one loop earlier each round.</summary>
    private const int SweepRounds = 200;

    [SimulatorTheory]
    [InlineData(4, 1_100)]
    [InlineData(6, 1_100)]
    [InlineData(4, 128)]
    [InlineData(6, 128)]
    public async Task On_the_ESP32_C3_no_round_sees_the_handlers_bytes_with_the_tick_moved_over_the_shape(int shape, int size)
    {
        var image = await ChipRuns.BuildAsync(Every(shape, size, SweepRounds, SweepRounds + 20, 1, sweep: true), $"Sweep{shape}x{size}",
            "esp32c3", _scratch);

        var run = await ChipRuns.RunAsync("esp32c3", image, 4_000);
        output.WriteLine(run.ToString());

        Assert.True(run.ExitCode == 0, run.ToString());
        var lines = run.Console.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(4, lines.Length);                                               // the loops a tick, wrong, the handler's writes, end
        Assert.True(int.Parse(lines[0], CultureInfo.InvariantCulture) > SweepRounds + 20, lines[0]);
        Assert.Equal("0", lines[1]);
        Assert.True(int.Parse(lines[2], CultureInfo.InvariantCulture) > 0, "the handler never wrote the original");
        Assert.Equal("end", lines[3]);
    }

    // ---- what it costs

    [SimulatorFact]
    public async Task On_the_Uno_Structs_Large_takes_under_200_bytes_of_stack_and_prints_what_dotnet_prints()
    {
        var dotnet = (await HostRun.RunOnDotnetAsync(CSharpCompiler.Compile(StructPrograms.Large, "Large"), "Large",
            Path.Combine(_scratch, "dotnet"))).Text.ReplaceLineEndings("\r\n");
        var image = await ChipRuns.BuildAsync(StructPrograms.Large, "Large", "uno", _scratch);
        var top = ChipRuns.Symbols(image)["__chipsharp_stack_top"];

        var run = ChipRuns.Uno(image, 2_000);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(dotnet, run.Console);
        Assert.InRange(top - run.LowestStack, 1, 199);
    }

    private static string Generate(string source, string target)
    {
        var description = Targets.Load(target);
        var module = IlToTir.Lower(WholeProgramPass.Analyze(InterruptCheckTests.Load(source), description));
        return string.Join('\n', new LlvmCodeGenerator().Generate(module, description).Files
            .Where(file => file.FileName.EndsWith(".ll", StringComparison.Ordinal)).Select(file => file.Content));
    }
}
