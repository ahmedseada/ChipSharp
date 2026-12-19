using System.Reflection;
using System.Runtime.CompilerServices;
using ChipSharp.Components;
using ChipSharp.Frontend;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Ir;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' Mcp4822 on .NET: its logic, Mcp4822Core, over a model of Microchip's MCP4802/4812/4822
/// (<see cref="Mcp4822Model"/>, DS20002249B: each 16-bit frame read as Register 5-1 to 5-3 has it, the input and output
/// registers and LDAC as sections 3.5 and 5.2 have them, each output's volts by Equation 4-1, both outputs off at
/// power-on as 4.1.3 has it). The words for both outputs, both gains, shutdown and all three chips; the step and the gain
/// for a voltage, against the equation, for every millivolt; LDAC tied to GND (each output changes as it is written) and
/// on a pin (both change at Latch, LDAC low at least the datasheet's 100 ns); nothing for a channel it does not have.
/// The part itself: its size and members, made with default it sends nothing, made with pins it reaches
/// ChipSharp.Hardware, which runs on a chip only; and in a program for the Uno and the Pico, <c>chipsharp check</c> clean,
/// no heap, no floating-point code, over the runtime's bus, pin and wait functions only. Builds, sizes and runs in the
/// simulators and on boards come later.
/// </summary>
public sealed class Mcp4822LogicTests
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    [Fact]
    public void It_is_a_struct_of_4_bytes_with_these_members()
    {
        Assert.Equal(4, Unsafe.SizeOf<Mcp4822>());
        Assert.True(typeof(Mcp4822).IsValueType);
        Assert.Equal("ChipSharp.Components", typeof(Mcp4822).Namespace);
        Assert.Equal(
            [
                ".ctor(Int32 bus, Int32 cs, Int32 ldac = -1, Int32 bits = 12)",
                "Command(Int32 channel, Int32 value, Boolean doubleGain, Boolean active, Int32 bits)", "Latch()",
                "Millivolts(Int32 channel, Int32 millivolts)", "Shutdown(Int32 channel)",
                "Step(Int32 millivolts, Int32 bits, Boolean& doubleGain)", "Write(Int32 channel, Int32 value, Boolean doubleGain = False)",
                "get_Highest()",
            ],
            Members(typeof(Mcp4822)));
    }

    [Theory]
    [InlineData(0, 0, false, true, 12, 0x3000)]         // VOUTA, 1x (GA 1), on (SHDN 1), step 0
    [InlineData(0, 2048, false, true, 12, 0x3800)]
    [InlineData(1, 4095, true, true, 12, 0x9FFF)]       // VOUTB (A/B 1), 2x (GA 0), on, the highest step
    [InlineData(1, 3000, true, true, 12, 0x9BB8)]
    [InlineData(1, 0, false, false, 12, 0xA000)]        // VOUTB shut down (SHDN 0)
    [InlineData(0, 1234, true, false, 12, 0x04D2)]
    [InlineData(0, 1023, false, true, 10, 0x3FFC)]      // the MCP4812: D9 to D0 in bits 11 to 2
    [InlineData(1, 1, false, true, 10, 0xB004)]
    [InlineData(1, 0xAB, true, true, 8, 0x9AB0)]        // the MCP4802: D7 to D0 in bits 11 to 4
    [InlineData(0, 255, false, true, 8, 0x3FF0)]
    [InlineData(0, 5000, false, true, 12, 0x3FFF)]      // beyond the steps: the nearest end
    [InlineData(0, -1, false, true, 12, 0x3000)]
    [InlineData(0, 300, false, true, 8, 0x3FF0)]
    [InlineData(1, 1024, false, true, 10, 0xBFFC)]
    [InlineData(0, 4095, false, true, 9, 0x3FFF)]       // a width it does not have: 12 bits
    [InlineData(3, 7, false, true, 12, 0xB007)]         // the channel's bit 0 only (Write sends no other)
    public void Command_is_Register_5_1_to_5_3s_word(int channel, int value, bool doubleGain, bool active, int bits, int word)
    {
        Assert.Equal(word, Mcp4822.Command(channel, value, doubleGain, active, bits));
        Assert.Equal(0, word & 0x4000);                 // bit 14, not used: sent as 0
    }

    [Theory]
    [InlineData(1500, 12, 3000, false)]
    [InlineData(0, 12, 0, false)]
    [InlineData(2047, 12, 4094, false)]                 // the top of 1x: 0.5 mV steps
    [InlineData(2048, 12, 2048, true)]                  // above it, 2x: 1 mV steps
    [InlineData(3300, 12, 3300, true)]
    [InlineData(4095, 12, 4095, true)]
    [InlineData(5000, 12, 4095, true)]                  // beyond the top: the highest step
    [InlineData(-5, 12, 0, false)]
    [InlineData(int.MinValue, 12, 0, false)]
    [InlineData(int.MaxValue, 12, 4095, true)]
    [InlineData(1000, 10, 500, false)]                  // the MCP4812: 2 mV steps at 1x
    [InlineData(1001, 10, 501, false)]                  // a half step: up
    [InlineData(2046, 10, 1023, false)]
    [InlineData(2047, 10, 512, true)]
    [InlineData(1000, 8, 125, false)]                   // the MCP4802: 8 mV steps at 1x
    [InlineData(3000, 8, 188, true)]                    // 16 mV steps at 2x: 187.5, a half step up
    public void Step_gives_the_nearest_step_and_the_finer_gain(int millivolts, int bits, int step, bool doubleGain)
    {
        Assert.Equal(step, Mcp4822.Step(millivolts, bits, out var twice));
        Assert.Equal(doubleGain, twice);
    }

    [Fact]
    public void Step_against_Equation_4_1_for_every_millivolt_of_all_three_chips()
    {
        foreach (var bits in new[] { 12, 10, 8 })
        {
            var steps = 1 << bits;
            for (var millivolts = 0; millivolts <= 4095; millivolts++)
            {
                var step = Mcp4822.Step(millivolts, bits, out var doubleGain);
                Assert.InRange(step, 0, steps - 1);

                // 1x whenever its nearest step fits; then the volts of the step within half a step of the gain chosen
                var oneX = (int)Math.Floor(millivolts * steps / 2048.0 + 0.5);
                Assert.Equal(oneX > steps - 1, doubleGain);
                var gain = doubleGain ? 2 : 1;
                var volts = 2048.0 * step / steps * gain;
                var halfStep = 2048.0 / steps * gain / 2;
                var top = 2048.0 * (steps - 1) / steps * gain;
                Assert.True(Math.Abs(volts - Math.Min(millivolts, top)) <= halfStep + 1e-9,
                    $"{millivolts} mV, {bits} bits: step {step} at {gain}x is {volts} mV");
            }
        }
    }

    [Fact]
    public void With_LDAC_tied_to_GND_each_output_changes_as_it_is_written()
    {
        var chip = new Mcp4822Model(12);
        var dac = new Mcp4822Core<FakeSpi>(new FakeSpi(chip), 12);
        Assert.Equal([null, null], chip.Millivolts);    // at power-on both off, 500 kOhm to GND (4.1.3)
        Assert.Empty(chip.Words);

        dac.Write(0, 2048);
        Assert.Equal([1024.0, null], chip.Millivolts);
        dac.Write(1, 3000, doubleGain: true);
        Assert.Equal([1024.0, 3000.0], chip.Millivolts);
        dac.Millivolts(0, 1500);
        dac.Millivolts(1, 3300);
        Assert.Equal([1500.0, 3300.0], chip.Millivolts);
        dac.Millivolts(1, 2000);                        // back to 1x
        Assert.Equal([1500.0, 2000.0], chip.Millivolts);
        Assert.Equal([0x3800, 0x9BB8, 0x3BB8, 0x9CE4, 0xBFA0], chip.Words);

        dac.Shutdown(1);                                // off; A as it was
        Assert.Equal([1500.0, null], chip.Millivolts);
        dac.Write(1, 4095);                             // on again at its next write
        Assert.Equal([1500.0, 2047.5], chip.Millivolts);
        dac.Write(0, 99_999, doubleGain: true);         // beyond the steps: the highest
        Assert.Equal([4095.0, 2047.5], chip.Millivolts);

        dac.Latch();                                    // no pin: changes nothing
        Assert.Equal([4095.0, 2047.5], chip.Millivolts);
        Assert.Equal([0xA000, 0xBFFF, 0x1FFF], chip.Words.Skip(5));
    }

    [Fact]
    public void With_LDAC_on_a_pin_writes_wait_and_Latch_changes_both_outputs_at_once()
    {
        var chip = new Mcp4822Model(12) { LdacWired = true };
        var dac = new Mcp4822Core<FakeSpi>(new FakeSpi(chip), 12);
        Assert.True(chip.Ldac);                         // held high: writes wait

        dac.Write(0, 1000);
        dac.Write(1, 3000);
        Assert.Equal([null, null], chip.Millivolts);
        dac.Latch();
        Assert.Equal([500.0, 1500.0], chip.Millivolts);
        Assert.True(chip.Ldac);
        Assert.Equal(1, chip.Latches);
        Assert.True(chip.ShortestLdacLow >= 0.1, $"LDAC low {chip.ShortestLdacLow} us");   // tLD: 100 ns at least

        dac.Millivolts(0, 2500);
        dac.Shutdown(1);
        Assert.Equal([500.0, 1500.0], chip.Millivolts);
        dac.Latch();
        Assert.Equal([2500.0, null], chip.Millivolts);
        Assert.Equal(2, chip.Latches);
    }

    [Theory]
    [InlineData(10, 1023, 0x3FFC, 2046.0)]
    [InlineData(10, 512, 0x3800, 1024.0)]
    [InlineData(8, 255, 0x3FF0, 2040.0)]
    [InlineData(8, 2000, 0x3FF0, 2040.0)]               // beyond the steps: the highest, 255
    [InlineData(12, 1, 0x3001, 0.5)]
    public void The_MCP4812_and_MCP4802_take_their_steps_in_the_words_high_bits(int bits, int value, int word, double millivolts)
    {
        var chip = new Mcp4822Model(bits);
        var dac = new Mcp4822Core<FakeSpi>(new FakeSpi(chip), bits);
        Assert.Equal((1 << bits) - 1, dac.Highest);

        dac.Write(0, value);
        Assert.Equal(word, Assert.Single(chip.Words));
        Assert.Equal(millivolts, chip.Millivolts[0]);
    }

    [Fact]
    public void A_channel_it_does_not_have_sends_nothing()
    {
        var chip = new Mcp4822Model(12);
        var dac = new Mcp4822Core<FakeSpi>(new FakeSpi(chip), 12);
        dac.Write(2, 100);
        dac.Write(-1, 100);
        dac.Write(int.MinValue, 100, doubleGain: true);
        dac.Millivolts(5, 1000);
        dac.Shutdown(2);
        dac.Shutdown(-1);
        Assert.Empty(chip.Words);
        Assert.Equal([null, null], chip.Millivolts);
    }

    [Fact]
    public void On_dotnet_one_made_with_pins_reaches_ChipSharp_Hardware_and_one_made_with_default_sends_nothing()
    {
        Assert.StartsWith("ChipSharp.Hardware.Pin.Output runs on a chip, not on .NET",
            Assert.Throws<PlatformNotSupportedException>(() => new Mcp4822(bus: 0, cs: 17)).Message);
        Assert.StartsWith("ChipSharp.Hardware.Pin.Output runs on a chip, not on .NET",
            Assert.Throws<PlatformNotSupportedException>(() => new Mcp4822(bus: 0, cs: 17, ldac: 21, bits: 10)).Message);

        // no chip select: no bus, no pin, no wait
        var none = default(Mcp4822);
        none.Write(0, 100);
        none.Millivolts(1, 1000);
        none.Shutdown(0);
        none.Latch();
        Assert.Equal(4095, none.Highest);
    }

    [Theory]
    [InlineData("uno", "0, sck: 13, tx: 11, rx: -1", "10", "8", "9", "7")]
    [InlineData("pico", "0, sck: 18, tx: 19, rx: -1", "17", "20", "21", "25")]
    public void In_a_program_it_passes_the_check_with_no_heap_over_the_runtimes_bus_pin_and_wait_functions(string board,
        string bus, string cs, string cs2, string ldac, string led)
    {
        var target = Shipped.Load(board);
        var assembly = Load($$"""
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            class Program
            {
                static volatile int level = 1500;

                static void Main()
                {
                    Spi.Open({{bus}}, frequency: 8_000_000, mode: 0);
                    var dac = new Mcp4822(bus: 0, cs: {{cs}});
                    var pair = new Mcp4822(bus: 0, cs: {{cs2}}, ldac: {{ldac}}, bits: 10);
                    while (true)
                    {
                        dac.Write(0, level);
                        dac.Write(1, level, doubleGain: true);
                        dac.Millivolts(0, level);
                        dac.Shutdown(1);
                        pair.Write(0, level);
                        pair.Millivolts(1, level);
                        pair.Latch();
                        var step = Mcp4822.Step(level, 12, out var twice);
                        Pin.Write({{led}}, twice || Mcp4822.Command(0, step, twice, true, 12) > dac.Highest);
                    }
                }
            }
            """);

        var check = WholeProgramPass.Check(assembly, target);
        Assert.True(check.Problems.Count == 0, string.Join("\n", check.Problems));
        var program = WholeProgramPass.Analyze(assembly, target);
        var module = IlToTir.Lower(program);
        Assert.False(module.UsesHeap);
        var llvm = string.Concat(new ChipSharp.Backend.Llvm.LlvmCodeGenerator().Generate(module, target.WithoutHeap()).Files
            .Select(f => f.Content));
        Assert.DoesNotMatch(@"\b(double|float)\b", llvm);     // the types, not doubleGain's name

        var externals = module.Functions.Where(f => f.Kind == TirFunctionKind.External).Select(f => f.Name).ToHashSet();
        Assert.Superset(new HashSet<string>
        {
            "ChipSharp.Runtime.SpiOpen", "ChipSharp.Runtime.SpiTransfer", "ChipSharp.Runtime.PinOutput", "ChipSharp.Runtime.PinWrite",
            "ChipSharp.Runtime.DelayMicroseconds",
        }, externals);
        Assert.DoesNotContain(externals, name => name.Contains("Mcp4822", StringComparison.Ordinal));
        var types = program.Methods.Select(m => m.DeclaringType.FullName)
            .Where(name => name.StartsWith("ChipSharp.Components.", StringComparison.Ordinal)).ToHashSet();
        Assert.Contains("ChipSharp.Components.Mcp4822", types);
        Assert.Contains("ChipSharp.Components.SpiDevice", types);
        Assert.Contains(types, name => name.StartsWith("ChipSharp.Components.Mcp4822Core", StringComparison.Ordinal));
    }

    /// <summary>The public members a type declares, as "Name(Type name = default, ...)", in order.</summary>
    private static IEnumerable<string> Members(Type type)
    {
        static string Signature(MethodBase method) =>
            $"{method.Name}({string.Join(", ", method.GetParameters().Select(p => $"{p.ParameterType.Name} {p.Name}" +
                (p.HasDefaultValue ? $" = {p.DefaultValue}" : "")))})";
        const BindingFlags Declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        return type.GetConstructors().Cast<MethodBase>().Concat(type.GetMethods(Declared)).Select(Signature)
            .Order(StringComparer.Ordinal);
    }

    /// <summary>The program in <paramref name="source"/>, with ChipSharp.Components, loaded for the whole-program pass.</summary>
    private static IlAssembly Load(string source)
    {
        var bytes = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "Mcp4822");
        return IlAssembly.Load(bytes, "Mcp4822.dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]);
    }
}

/// <summary>
/// A model of an MCP4802, MCP4812 or MCP4822 (DS20002249B) behind a <see cref="FakeSpi"/>: each transfer is one write
/// with CS low around it (5.1, 5.2), whose 16 bits it reads as Register 5-1 to 5-3 have them (A/B, the unused bit 14, GA,
/// SHDN, the step in the high bits) into that output's input register; as CS rises, and whenever LDAC goes low, both
/// input registers move to the outputs while LDAC is low (3.5). With LDAC tied to GND (<see cref="LdacWired"/> false) the
/// device's own pin changes nothing. Both outputs start off (4.1.3).
/// </summary>
internal sealed class Mcp4822Model(int bits) : ISpiModel
{
    private readonly (int Step, int Gain, bool On)[] _input = [(0, 2, false), (0, 2, false)];
    private readonly (int Step, int Gain, bool On)[] _output = [(0, 2, false), (0, 2, false)];
    private double _lowSince = -1;                 // when the program took LDAC low; -1: not since it set it high
    private double _now;

    /// <summary>Whether LDAC is on a pin of the program's (the device's own pin); false: tied to GND.</summary>
    public bool LdacWired { get; init; }

    /// <summary>LDAC's level: low when tied to GND, else the pin's (low until the program sets it).</summary>
    public bool Ldac { get; private set; }

    /// <summary>Every word written, in order.</summary>
    public List<int> Words { get; } = [];

    /// <summary>How many times LDAC went low and high again.</summary>
    public int Latches { get; private set; }

    /// <summary>The shortest time LDAC stayed low, in microseconds (tLD: 100 ns at least).</summary>
    public double ShortestLdacLow { get; private set; } = double.MaxValue;

    /// <summary>Each output's volts in millivolts by Equation 4-1, 2.048 V × step / 2 to the bits × gain; null while it is off.</summary>
    public double?[] Millivolts =>
        [.. _output.Select(o => o.On ? 2048.0 * o.Step / (1 << bits) * o.Gain : (double?)null)];

    public void Transfer(Span<byte> bytes)
    {
        Assert.Equal(2, bytes.Length);                  // 16 clocks: fewer are dropped, more ignored (5.2)
        var word = bytes[0] << 8 | bytes[1];
        Words.Add(word);
        bytes.Clear();                                  // nothing comes back: the chip has no SDO

        var channel = word >> 15 & 1;
        var gain = (word & 0x2000) != 0 ? 1 : 2;
        var on = (word & 0x1000) != 0;
        var step = (word & 0x0FFF) >> (12 - bits);      // the bits below the step are ignored
        _input[channel] = (step, gain, on);
        if (!Ldac)
        {
            Load();                                     // CS rises with LDAC low: the outputs follow
        }
    }

    public void Enable(bool high)
    {
        if (!LdacWired || high == Ldac)
        {
            return;
        }

        Ldac = high;
        if (!high)
        {
            _lowSince = _now;
            Load();
        }
        else if (_lowSince >= 0)
        {
            Latches++;
            ShortestLdacLow = Math.Min(ShortestLdacLow, _now - _lowSince);
            _lowSince = -1;
        }
    }

    public void Wait(int microseconds) => _now += microseconds;

    private void Load()
    {
        _output[0] = _input[0];
        _output[1] = _input[1];
    }
}
