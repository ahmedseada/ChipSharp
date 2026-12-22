using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.Padauk;
using ChipSharp.Simulators.Pdk14;
using ChipSharp.Targets;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Padauk;

/// <summary>
/// The Padauk runtime on its three cores (src/ChipSharp.Runtime.Padauk; targets/arch/pdk13.json, pdk14.json,
/// pdk15.json): each core as its arch's "pdk" gives it, the chip of a target, the addresses each chip's file gives held to
/// its core (SDCC's assemblers cut a wider one to another register without a word) with the errors that say so, word for
/// word, the PWM outputs as data ("padauk.pwmOutputs"), what padauk_io.inc and padauk_clock.h say of the core, and the
/// console's timing per core. On every Padauk board (<see cref="PadaukScratchChips.AllBoards"/>: the shipped ones and,
/// until C2 and C3 ship them, the PMS150C's and PFS173's of the handoff's data), so a new chip's files are data these
/// take without an edit. The SDCC side (each board's assembly with its core's assembler) is
/// <see cref="PadaukCoreAssemblyTests"/>.
/// </summary>
public sealed partial class PadaukCoreTests : IDisposable
{
    private static TargetLoader Targets => PadaukScratchChips.Targets;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Theory]
    [InlineData("pfs154-bare", 14, 64, 2048, 128)]
    [InlineData("pfs154-bare-8mhz", 14, 64, 2048, 128)]
    [InlineData("pms152-bare", 14, 64, 2048, 128)]
    [InlineData("pms150c-bare", 13, 32, 1024, 64)]
    [InlineData("pms150c-bare-8mhz", 13, 32, 1024, 64)]
    [InlineData("pfs173-bare", 15, 128, 4096, 256)]
    public void A_targets_core_is_its_archs_pdk(string board, int number, int ioSpace, int programWords, int ramBytes)
    {
        Assert.Equal(new PadaukCore(number, ioSpace, programWords, ramBytes), PadaukRuntime.Core(Targets.Load(board)));
    }

    [Theory]
    [InlineData(13, 32, 1024, 64, 0xe0)]
    [InlineData(14, 64, 2048, 128, 0xc0)]
    [InlineData(15, 128, 4096, 256, 0x80)]
    public void Each_core_is_as_free_pdks_instruction_set_has_it(int number, int ioSpace, int programWords, int ramBytes, int ioMask)
    {
        var core = PadaukCore.Of(number);

        Assert.Equal((number, ioSpace, programWords, ramBytes, ioMask),
            (core.Number, core.IoSpace, core.ProgramWords, core.RamBytes, core.IoMask));
    }

    [Theory]
    [InlineData(12)]
    [InlineData(16)]
    public void There_is_no_other_core(int number)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PadaukCore.Of(number));
    }

    [Theory]
    [InlineData("""{ "name": "m-nopdk", "inherits": "pfs154-bare", "pdk": null }""")]
    [InlineData("""{ "name": "m-nopdk", "inherits": "pfs154-bare", "pdk": { "ramBytes": null } }""")]
    public void A_target_without_its_core_is_an_error_that_says_where_it_comes_from(string json)
    {
        var targets = Variant(("m-nopdk", json));

        Assert.Equal("Target 'm-nopdk': the Padauk runtime needs its core, \"pdk\": { \"core\", \"ioSpace\", \"programWords\", " +
            "\"ramBytes\" }, which targets/arch/pdk13.json, pdk14.json and pdk15.json give: inherit the one of its chip's core.",
            Assert.Throws<ChipSharpException>(() => PadaukRuntime.Core(targets.Load("m-nopdk"))).Message);
    }

    [Fact]
    public void A_core_the_runtime_is_not_written_for_is_an_error_that_names_the_three()
    {
        var targets = Variant(("m-core", """{ "name": "m-core", "inherits": "pfs154-bare", "pdk": { "ioSpace": 128 } }"""));

        Assert.Equal("Target 'm-core': its \"pdk\" says core 14, 128 I/O registers, 2048 words of program memory and 128 bytes " +
            "of RAM; the Padauk runtime is written for the PDK13 (32, 1024, 64), the PDK14 (64, 2048, 128) and the PDK15 (128, " +
            "4096, 256).", Assert.Throws<ChipSharpException>(() => PadaukRuntime.Core(targets.Load("m-core"))).Message);
    }

    [Theory]
    [InlineData("pfs154-bare", "pfs154")]
    [InlineData("pfs154-bare-8mhz", "pfs154")]
    [InlineData("pms150c-bare", "pms150c")]
    [InlineData("pms150c-bare-8mhz", "pms150c")]
    [InlineData("pfs173-bare", "pfs173")]
    [InlineData("pfs173-bare-8mhz", "pfs173")]
    public void A_targets_chip_is_the_one_that_inherits_a_core(string board, string chip)
    {
        Assert.Equal(chip, PadaukRuntime.ChipName(Targets.Load(board)));
    }

    /// <summary>The three cores' arch files: their "pdk" is the core's, their SDCC port its own, chipsim's core the same.</summary>
    [Theory]
    [InlineData("pdk13")]
    [InlineData("pdk14")]
    [InlineData("pdk15")]
    public void Each_cores_arch_file_says_its_core_its_SDCC_port_and_chipsim_runs_that_core(string arch)
    {
        var target = Targets.Load(arch);
        var number = int.Parse(target.Setting("pdk.core")!, CultureInfo.InvariantCulture);

        Assert.Contains(arch, PadaukRuntime.Architectures);
        Assert.Equal($"pdk{number}", arch);
        Assert.Equal(PadaukCore.Of(number), PadaukRuntime.Core(target));
        Assert.Equal(arch, target.Setting("sdcc.port"));
        // every core inherits pdk14.json: its runtimes, its SDCC flags, the C code generator's sizes
        Assert.Equal(PadaukRuntime.Architecture, target.InheritanceChain[^1]);
        var simulated = PdkCore.All.Single(core => core.Number == number);
        Assert.Equal((number, PadaukRuntime.Core(target).IoSpace, PadaukRuntime.Core(target).ProgramWords,
            PadaukRuntime.Core(target).RamBytes), (simulated.Number, simulated.IoSpace, simulated.ProgramWords, simulated.RamBytes));
    }

    /// <summary>
    /// Every address a Padauk board's files give is one its core's instructions reach, so that nothing SDCC's assembler
    /// would cut to another is ever written (the padauk-cores handoff, 3.4): the I/O registers, the ports' registers and
    /// ROP below the I/O space; the factory's trim and every reserved word below the words call reaches; the program memory
    /// and the RAM within the core's; the chip's header's __sfr below the I/O space; and the runtime's files written for it.
    /// </summary>
    [Theory]
    [MemberData(nameof(PadaukScratchChips.Boards), MemberType = typeof(PadaukScratchChips))]
    public void Every_address_a_Padauk_boards_files_give_is_within_its_core(string board)
    {
        var target = Targets.Load(board);
        var core = PadaukRuntime.Core(target);

        foreach (var (name, address) in Entries(target, "ioRegisters"))
        {
            Assert.True(Number(address) < core.IoSpace, $"{board}: ioRegisters.{name} {address} past the PDK{core.Number}'s I/O space");
        }

        foreach (var (letter, port) in Entries(target, "ports"))
        {
            foreach (var key in new[] { "data", "control", "pullHigh", "digitalInput" })
            {
                if (port[key] is { } address)
                {
                    Assert.True(Number(address) < core.IoSpace, $"{board}: ports.{letter}.{key} {address}");
                }
            }
        }

        if (PadaukRuntime.FactoryIhrcTrim(target) is { } trim)
        {
            Assert.InRange(trim, 0, core.ProgramWords - 1);
        }

        foreach (var (word, _) in Entries(target, "programReserved"))
        {
            Assert.InRange(Number(JsonValue.Create(word)!), 0, core.ProgramWords - 1);
        }

        Assert.InRange(target.Memory["program"].End / 2, 1UL, (ulong)core.ProgramWords);
        Assert.InRange(target.Memory["ram"].End, 1UL, (ulong)core.RamBytes);
        if (PadaukScratchChips.IsShipped("chip", PadaukRuntime.ChipName(target)))
        {
            // the C side's registers, from chips/<chip>.json (ChipFactsTests holds them to the target's ioRegisters)
            var header = PadaukRuntime.Source($"{PadaukRuntime.ChipName(target)}_registers.h").Content;
            foreach (Match register in SfrAt().Matches(header))
            {
                Assert.True(int.Parse(register.Groups[1].Value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture) < core.IoSpace,
                    $"{board}: {register.Value}");
            }

            Assert.Contains("_registers.h", PadaukRuntime.ChipHeader(target), StringComparison.Ordinal);
        }

        // and the runtime's files for it are written without an error
        Assert.NotEmpty(PadaukRuntime.IoInclude(target));
        Assert.NotEmpty(PadaukRuntime.ClockHeader(target));
        Assert.NotEmpty(PadaukRuntime.ConsoleInclude(target));
    }

    [Fact]
    public void An_IO_register_past_the_cores_IO_space_is_an_error_that_says_what_SDCC_would_make_of_it()
    {
        var targets = Variant(
            ("m-misc", """{ "name": "m-misc", "inherits": "pfs154-bare", "ioRegisters": { "misc": "0x48" } }"""),
            ("m-rop", """{ "name": "m-rop", "inherits": "pfs154-bare", "ioRegisters": { "rop": "0x67" }, "padauk": { "rop": "0x00" } }"""));

        Assert.Equal("Target 'm-misc': \"ioRegisters.misc\" is \"0x48\"; it must be an I/O address of the PDK14 core, from 0 to " +
            "0x3f: SDCC's assembler would cut 0x48 to 0x8, another one, with no error.",
            Assert.Throws<ChipSharpException>(() => PadaukRuntime.IoInclude(targets.Load("m-misc"))).Message);
        Assert.Equal("Target 'm-rop': \"ioRegisters.rop\" is \"0x67\"; it must be an I/O address of the PDK14 core, from 0 to " +
            "0x3f: SDCC's assembler would cut 0x67 to 0x27, another one, with no error.",
            Assert.Throws<ChipSharpException>(() => PadaukRuntime.ClockHeader(targets.Load("m-rop"))).Message);
        // the same registers on the PDK15, whose I/O space reaches them: the PFS173's ROP at 0x67
        Assert.Equal((0x67, 0), PadaukRuntime.CodeOptions(Targets.Load("pfs173-bare")));
    }

    [Fact]
    public void A_factory_trim_past_the_words_call_reaches_is_an_error_but_the_PFS173s_is_its_cores()
    {
        var targets = Variant(("m-trim", """{ "name": "m-trim", "inherits": "pfs154-bare", "padauk": { "factoryIhrcTrim": "0xbed" } }"""));

        Assert.Equal("Target 'm-trim': \"padauk.factoryIhrcTrim\" is \"0xbed\"; it must be a word address of the PDK14 core, " +
            "which its call reaches, from 0 to 0x7ff: SDCC's assembler would cut 0xbed to 0x3ed, another one, with no error.",
            Assert.Throws<ChipSharpException>(() => PadaukRuntime.FactoryIhrcTrim(targets.Load("m-trim"))).Message);
        Assert.Equal(0xbed, PadaukRuntime.FactoryIhrcTrim(Targets.Load("pfs173-bare")));
        Assert.Null(PadaukRuntime.FactoryIhrcTrim(Targets.Load("pms150c-bare")));
    }

    [Fact]
    public void A_chips_header_register_past_the_cores_IO_space_is_an_error_that_names_it()
    {
        // the PFS154's chip on the PDK13's core: its header's registers past 0x1f
        var targets = Variant(("m-header", """
            { "name": "m-header", "inherits": "pfs154-bare", "pdk": { "core": 13, "ioSpace": 32, "programWords": 1024, "ramBytes": 64 } }
            """));

        Assert.Equal("Target 'm-header': pfs154_registers.h (chips/pfs154.json) puts ILRCR at I/O 0x39, past the PDK13 core's " +
            "0x00-0x1f: SDCC would cut it to 0x19, another register, with only a warning.",
            Assert.Throws<ChipSharpException>(() => PadaukRuntime.ChipHeader(targets.Load("m-header"))).Message);
    }

    [Fact]
    public void Program_memory_or_RAM_past_the_cores_is_an_error()
    {
        var targets = Variant(
            ("m-ram", """{ "name": "m-ram", "inherits": "pfs154-bare", "memory": { "ram": { "size": "200" } } }"""),
            ("m-program", """{ "name": "m-program", "inherits": "pfs154-bare", "memory": { "program": { "size": "4200" } } }"""));

        Assert.Equal("Target 'm-ram': its RAM (\"memory.ram\") reaches byte 200, past the PDK14 core's 128 bytes.",
            Assert.Throws<ChipSharpException>(() => PadaukRuntime.IoInclude(targets.Load("m-ram"))).Message);
        Assert.Equal("Target 'm-program': its program memory (\"memory.program\") reaches word 2100, past the PDK14 core's " +
            "2048 words.", Assert.Throws<ChipSharpException>(() => PadaukRuntime.IoInclude(targets.Load("m-program"))).Message);
    }

    [Fact]
    public void Port_Bs_registers_without_port_B_are_an_error_and_a_chip_without_it_has_none_in_its_include()
    {
        var targets = Variant(("m-pbonly", """{ "name": "m-pbonly", "inherits": "pfs154-bare", "ports": { "B": null } }"""));

        Assert.Equal("Target 'm-pbonly': its chip has no port B (its \"ports\" has no \"B\"), but its file gives " +
            "\"ioRegisters.pb\", \"ioRegisters.pbc\", \"ioRegisters.pbph\", \"interruptSources.pb0\": give \"ports.B\" too, " +
            "or take them away.", Assert.Throws<ChipSharpException>(() => PadaukRuntime.IoInclude(targets.Load("m-pbonly"))).Message);

        // the PMS150C, with port A only: no IO_PB, no INT_PB0, so the assembly leaves port B out
        var pms150c = Targets.Load("pms150c-bare");
        var include = PadaukRuntime.IoInclude(pms150c);
        Assert.False(PadaukRuntime.HasPortB(pms150c));
        Assert.DoesNotContain("IO_PB", include, StringComparison.Ordinal);
        Assert.DoesNotContain("INT_PB0", include, StringComparison.Ordinal);
        Assert.Contains("    IO_PA = 0x10\n", include, StringComparison.Ordinal);
        Assert.True(PadaukRuntime.HasPortB(Targets.Load("pfs173-bare")));
    }

    [Fact]
    public void A_PWM_pin_without_its_timer_output_or_an_output_that_is_none_is_an_error_that_shows_the_form()
    {
        var targets = Variant(
            ("m-nopwm", """{ "name": "m-nopwm", "inherits": "pfs154-bare", "padauk": { "pwmOutputs": { "10": null } } }"""),
            ("m-notm3", """
                {
                  "name": "m-notm3", "inherits": "pfs154-bare",
                  "ioRegisters": { "tm3c": null, "tm3ct": null, "tm3s": null, "tm3b": null }, "interruptSources": { "tm3": null },
                  "pinFunctions": { "pwm": [3, 10, 12, 13] }
                }
                """),
            ("m-badpwm", """{ "name": "m-badpwm", "inherits": "pfs154-bare", "padauk": { "pwmOutputs": { "3": "tm4.2" } } }"""),
            ("m-nopin", """{ "name": "m-nopin", "inherits": "pms150c-bare", "padauk": { "pwmOutputs": { "13": "tm3.1" } } }"""));

        Assert.Equal("Target 'm-nopwm': the Padauk runtime takes each PWM pin's timer output from \"padauk.pwmOutputs\" (e.g. " +
            "{ \"3\": \"tm2.2\" } for PA3 on TM2's output 2), which has none for pin 10 of \"pinFunctions.pwm\".",
            Assert.Throws<ChipSharpException>(() => PadaukRuntime.PwmPinCodes(targets.Load("m-nopwm"))).Message);
        Assert.Equal("Target 'm-notm3': the Padauk runtime takes each PWM pin's timer output from \"padauk.pwmOutputs\" (e.g. " +
            "{ \"3\": \"tm2.2\" } for PA3 on TM2's output 2), which has none for pin 13 of \"pinFunctions.pwm\" on a chip " +
            "without TM3.", Assert.Throws<ChipSharpException>(() => PadaukRuntime.PwmPinCodes(targets.Load("m-notm3"))).Message);
        Assert.Equal("Target 'm-badpwm': \"padauk.pwmOutputs.3\" is \"tm4.2\"; each is a pin of the chip's \"ports\" by " +
            "ChipSharp's number (port * 8 + bit) and the timer output it has, \"tm2.1\" to \"tm2.3\" or \"tm3.1\" to \"tm3.3\" " +
            "(TMxC's output bits), e.g. { \"3\": \"tm2.2\" } for PA3 on TM2's output 2.",
            Assert.Throws<ChipSharpException>(() => PadaukRuntime.PwmPinCodes(targets.Load("m-badpwm"))).Message);
        // a pin of port B on a chip without it
        Assert.StartsWith("Target 'm-nopin': \"padauk.pwmOutputs.13\" is \"tm3.1\"; each is a pin of the chip's \"ports\"",
            Assert.Throws<ChipSharpException>(() => PadaukRuntime.PwmPinCodes(targets.Load("m-nopin"))).Message,
            StringComparison.Ordinal);
    }

    /// <summary>Each PWM pin's code for padauk_pwm.s: bit 3 port B, bit 2 TM3, bits 1-0 the timer's output (TMxC bits 3-2).</summary>
    [Fact]
    public void The_PWM_pins_codes_are_each_chips_data()
    {
        int[] Codes(params (int Pin, int Code)[] codes)
        {
            var all = new int[16];
            foreach (var (pin, code) in codes)
            {
                all[pin] = code;
            }

            return all;
        }

        // the PFS154: PA3 on TM2's output 2, PB2 and PB4 on its 1 and 3, PB5-PB7 on TM3's 1-3
        Assert.Equal(Codes((3, 0x02), (10, 0x09), (12, 0x0b), (13, 0x0d), (14, 0x0e), (15, 0x0f)),
            PadaukRuntime.PwmPinCodes(Targets.Load("pfs154-bare")));
        // the PMS152, without TM3
        Assert.Equal(Codes((3, 0x02), (10, 0x09), (12, 0x0b)), PadaukRuntime.PwmPinCodes(Targets.Load("pms152-bare")));
        // a board that takes TM3 away takes its outputs with it, the chip's entries for them dropped without an error
        var switches = Variant(("padauk-switches", """
            {
              "name": "padauk-switches", "inherits": "pfs154-bare",
              "ioRegisters": { "tm3c": null, "tm3ct": null, "tm3s": null, "tm3b": null, "rop": "0x3d" },
              "interruptSources": { "tm3": null },
              "padauk": { "factoryIhrcTrim": null, "rop": "0x00" },
              "pinFunctions": { "pwm": [3, 10, 12] },
              "capabilities": { "pwm": 1, "timers": 2 }
            }
            """));
        Assert.Equal(Codes((3, 0x02), (10, 0x09), (12, 0x0b)), PadaukRuntime.PwmPinCodes(switches.Load("padauk-switches")));
        // the PMS150C: PA3 on TM2's output 2, PA4 on its 3 (its 1 is reserved)
        Assert.Equal(Codes((3, 0x02), (4, 0x03)), PadaukRuntime.PwmPinCodes(Targets.Load("pms150c-bare")));
        Assert.Equal(Codes((3, 0x02), (10, 0x09), (12, 0x0b), (13, 0x0d), (14, 0x0e), (15, 0x0f)),
            PadaukRuntime.PwmPinCodes(Targets.Load("pfs173-bare")));
    }

    [Theory]
    [MemberData(nameof(PadaukScratchChips.Boards), MemberType = typeof(PadaukScratchChips))]
    public void Every_PWM_pin_check_lets_a_program_give_has_its_output_and_no_other_pin_has_one(string board)
    {
        var target = Targets.Load(board);
        var pins = target.Settings["pinFunctions"]!["pwm"]!.AsArray().Select(pin => pin!.GetValue<int>()).ToHashSet();

        var codes = PadaukRuntime.PwmPinCodes(target);

        Assert.Equal(16, codes.Count);
        Assert.Equal(pins.Order(), Enumerable.Range(0, 16).Where(pin => codes[pin] != 0));
        Assert.All(pins, pin => Assert.Equal(pin >= 8, (codes[pin] & 0x08) != 0));
        Assert.All(pins, pin => Assert.InRange(codes[pin] & 0x03, 1, 3));
        Assert.Equal(target.Setting("ioRegisters.tm3c") is not null, pins.Any(pin => (codes[pin] & 0x04) != 0));
    }

    /// <summary>padauk_io.inc's core: PDK_CORE picks the PDK13's forms of the assembly; the I/O space bounds Registers.</summary>
    [Theory]
    [MemberData(nameof(PadaukScratchChips.Boards), MemberType = typeof(PadaukScratchChips))]
    public void The_assemblys_include_says_the_boards_core_its_IO_space_and_the_bits_above_it(string board)
    {
        var target = Targets.Load(board);
        var number = int.Parse(target.Setting("pdk.core")!, CultureInfo.InvariantCulture);
        var (ioSpace, mask) = number switch
        {
            13 => (32, "0xe0"),
            14 => (64, "0xc0"),
            _ => (128, "0x80"),
        };

        var include = PadaukRuntime.IoInclude(target);

        Assert.Contains($"    PDK_CORE = {number}\n    PADAUK_IO_SPACE = {ioSpace}\n    PADAUK_IO_MASK = {mask}\n", include,
            StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(PadaukScratchChips.Boards), MemberType = typeof(PadaukScratchChips))]
    public void The_clock_header_turns_every_digital_input_on_but_the_bits_a_chip_keeps_0(string board)
    {
        var header = PadaukRuntime.ClockHeader(Targets.Load(board));

        // the PMS150C's PADIER bits 2-1 "keep 00" (its datasheet V1.13, 6.9); every other chip's all on
        Assert.Contains(PadaukRuntime.ChipName(Targets.Load(board)) == "pms150c" ? "#define PADAUK_PADIER 0xf9\n" : "#define PADAUK_PADIER 0xff\n",
            header, StringComparison.Ordinal);
    }

    [Fact]
    public void The_PFS173s_start_up_calls_its_trim_at_0xbed_and_writes_ROP_at_0x67()
    {
        var header = PadaukRuntime.ClockHeader(Targets.Load("pfs173-bare"));

        Assert.Contains("#define PADAUK_FACTORY_TRIM \"call #0xbed\\n\" \\\n    \"mov.io 0x0b, a\\n\"\n", header, StringComparison.Ordinal);
        Assert.Contains("#define PADAUK_ROP \"mov a, #0x00\\n\" \\\n    \"mov.io 0x67, a\\n\"\n", header, StringComparison.Ordinal);
        // the PMS150C: no trim (an OTP chip: easypdkprog's calibration alone), no ROP
        var pms150c = PadaukRuntime.ClockHeader(Targets.Load("pms150c-bare"));
        Assert.Contains("#define PADAUK_FACTORY_TRIM \"\"\n", pms150c, StringComparison.Ordinal);
        Assert.Contains("#define PADAUK_ROP \"\"\n", pms150c, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(13, 14, 17, 781)]
    [InlineData(14, 9, 12, 776)]
    [InlineData(15, 9, 12, 776)]
    public void A_console_bits_cycles_are_its_cores(int number, int overhead, int minimum, int maximum)
    {
        Assert.Equal((overhead, minimum, maximum), PadaukRuntime.ConsoleCycles(PadaukCore.Of(number)));
        Assert.Equal((12, 776), (PadaukRuntime.ConsoleMinimumCycles, PadaukRuntime.ConsoleMaximumCycles));
    }

    /// <summary>A console's bit: the system clock's cycles for its speed, the wait's loops of 3 cycles and what is left.</summary>
    [Theory]
    [InlineData("pms150c-bare", 57600, 35, 7, 0)]
    [InlineData("pms150c-bare-8mhz", 115200, 69, 18, 1)]
    [InlineData("pfs154-bare", 57600, 35, 8, 2)]
    [InlineData("pfs154-bare-8mhz", 115200, 69, 20, 0)]
    [InlineData("pfs173-bare", 57600, 35, 8, 2)]
    [InlineData("pfs173-bare-8mhz", 115200, 69, 20, 0)]
    public void The_consoles_wait_is_the_bit_less_its_cores_other_cycles(string board, int baud, int cycles, int loops, int extra)
    {
        var console = PadaukRuntime.ConsoleOf(Targets.Load(board));

        Assert.Equal((7, baud, cycles, loops, extra), (console.Pin, console.Baud, console.Cycles, console.Loops, console.Extra));
        Assert.Contains($"    PADAUK_CONSOLE_LOOPS = {loops}\n; and this many cycles more\n    PADAUK_CONSOLE_EXTRA = {extra}\n",
            PadaukRuntime.ConsoleInclude(Targets.Load(board)), StringComparison.Ordinal);
    }

    /// <summary>The shipped targets and the scratch chips, and <paramref name="boards"/> (name, JSON) beside them, in the scratch folder.</summary>
    private TargetLoader Variant(params (string Name, string Json)[] boards)
    {
        var folder = Path.Combine(_scratch, "targets");
        var shipped = Path.Combine(AppContext.BaseDirectory, "targets");
        foreach (var file in Directory.GetFiles(shipped, "*.json", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(folder, Path.GetRelativePath(shipped, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy, overwrite: true);
        }

        PadaukScratchChips.WriteUnshipped(folder);
        foreach (var (name, json) in boards)
        {
            File.WriteAllText(Path.Combine(folder, "board", name + ".json"), json);
        }

        return new TargetLoader(folder);
    }

    /// <summary>The entries of the object setting <paramref name="key"/>, but those a board sets to null.</summary>
    private static List<(string Key, JsonNode Value)> Entries(TargetDescription target, string key) =>
        [.. (target.Settings[key] as JsonObject ?? new JsonObject()).Where(entry => entry.Value is not null).Select(entry => (entry.Key, entry.Value!))];

    private static int Number(JsonNode node) => node.GetValueKind() == System.Text.Json.JsonValueKind.Number
        ? node.GetValue<int>()
        : int.Parse(node.GetValue<string>()[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    /// <summary>An I/O register of a chip's SDCC header: <c>__sfr __at(0x1c) TM2C;</c>.</summary>
    [GeneratedRegex(@"__sfr __at\(0x([0-9a-fA-F]+)\) (\w+);")]
    private static partial Regex SfrAt();
}
