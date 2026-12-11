using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.ArmV6M;
using ChipSharp.Runtime.Pdk14;

namespace ChipSharp.Runtime.Padauk;

/// <summary>
/// The runtime of Padauk PDK14 chips' programs (runtime "padauk": the PFS154 and its board "pfs154-bare", and every chip
/// like it): the PDK14 runtime (<see cref="Pdk14Runtime"/>: start-up, the interrupt handler, the stops and failures) plus
/// the hardware contract's functions, one set of files for every such chip. What differs between the chips is data, the
/// chip's target file, which the runtime writes into files of each build:
/// <list type="bullet">
/// <item><see cref="IoIncludeFileName"/>: the chip's I/O registers ("ioRegisters", as IO_PA, IO_TM2C, ...) and interrupt
/// bits ("interruptSources", as INT_TM2, ...) for the assembly, and whether it has TM3 ("ioRegisters.tm3c").</item>
/// <item><see cref="ChipHeaderFileName"/>: the headers ChipSharp.Chips writes from chips/&lt;chip&gt;.json (its
/// registers, interrupts and pins, which every Padauk chip names alike), for the C.</item>
/// <item><see cref="ClockHeaderFileName"/> and <see cref="ClockIncludeFileName"/>: the system clock ("clockHz", "clock"),
/// easypdkprog's calibration marker, the factory's IHRC trim ("padauk.factoryIhrcTrim", the flash chips') and the code
/// options' write ("ioRegisters.rop" and "padauk.rop", the chips that have them).</item>
/// <item><see cref="ConsoleIncludeFileName"/>, on a target with a console: its pin ("consoleTx.pin") and its bits'
/// timing, the system clock's cycles for "consoleTx.baud" (<see cref="ConsoleOf"/>).</item>
/// </list>
/// Each file but <see cref="StartupFileName"/> is in the library SDCC's linker takes from only what a program uses
/// (<see cref="GeneratedFile.Library"/>): a PDK14 chip has at most 2K words of program memory and 128 bytes of RAM.
/// <list type="bullet">
/// <item><see cref="StartupFileName"/> (linked whole): the clock before anything else (the factory's trim of the IHRC,
/// CLKMD, easypdkprog's calibration marker, then the code options), <c>chipsharp_chip_init</c> (T16 counting
/// microseconds, the digital inputs on) and <c>chipsharp_before_halt</c>.</item>
/// <item><see cref="LibraryFileNames"/>, most in assembly, as SDCC's C keeps every value it works out in RAM of its
/// own: Pin by ChipSharp's numbers (port * 8 + bit; an input has no pull-high, and Input(pin, Pull.Up) turns it on in
/// PAPH or PBPH, a file of its own); T16's count of microseconds, the delays on it, and the clock (T16 and its rounds, 48
/// bits: Stopwatch, Environment.TickCount64, DateTime.UtcNow and Clock.Start); the timer event (TM2 wakes the handler
/// when the clock says) and the pin event (PA0 and PB0, the pins with an interrupt); PWM on TM3's pins (PB5-PB7, on a
/// chip with TM3) and TM2's (PA3, PB2, PB4, while the timer event is off), a pin a timer; and Registers, the I/O space
/// by its addresses; the string types' two words (by their address only).</item>
/// <item><see cref="ConsoleFileNames"/>, on a target with a console: Console.Write and WriteLine sent bit by bit on a
/// pin, 8N1, interrupts off for each byte, a 'U' first for easypdkprog's run mode; their text, chars, ints, uints and
/// bools as .NET writes them; ChipSharp.Hardware.ConsolePort; in assembly, no buffer.</item>
/// </list>
/// A failure and a mistake (a pin that cannot do what it is asked) are the failure stop, the reset instruction, which
/// chipsim stops at, without a message even on a target with a console: each message would take a word of program memory
/// for each of its characters, in every program that can fail so, whether it writes to the console or not.
/// </summary>
public sealed class PadaukRuntime : IArchRuntime
{
    /// <summary>The C file with the clock's set-up, chipsharp_chip_init and chipsharp_before_halt, linked whole.</summary>
    public const string StartupFileName = "padauk_startup.c";

    /// <summary>The header the runtime writes for the target: its system clock, the calibration marker, the trim and ROP.</summary>
    public const string ClockHeaderFileName = "padauk_clock.h";

    /// <summary>The assembly's include file the runtime writes for the target: its system clock.</summary>
    public const string ClockIncludeFileName = "padauk_clock.inc";

    /// <summary>The assembly's include file the runtime writes for the target's chip: its I/O registers and interrupt bits.</summary>
    public const string IoIncludeFileName = "padauk_io.inc";

    /// <summary>The header the runtime writes for the target's chip: it includes the chip's headers (<see cref="ChipHeaders"/>).</summary>
    public const string ChipHeaderFileName = "padauk_chip.h";

    /// <summary>The header of what the runtime's files share.</summary>
    public const string HeaderFileName = "padauk_runtime.h";

    /// <summary>The architecture every Padauk chip's target file inherits: the chip is the target that inherits it.</summary>
    public const string Architecture = "pdk14";

    /// <summary>
    /// The files of the contract's functions, each in the library, so that a program has the ones it uses: the pins (a
    /// file each, and padauk_pin.s, the pin of a number), T16's count, the delays (a file each), the clock
    /// (padauk_clock.s: its rounds, Stopwatch's timestamp and frequency; Environment.TickCount64, GetElapsedTime's ticks
    /// and the date, a file each), the timer and pin events, PWM, Registers (a table of the I/O space each way), Pin.Low
    /// and Pin.Release (a file each), and Interrupts.Off and Restore. No Pin.PulseIn (the target's "pulseIn": false).
    /// The order is the library's, which the linker's choice of what to take follows: keep it.
    /// </summary>
    public static IReadOnlyList<string> LibraryFileNames { get; } =
    [
        "padauk_pin.s", "padauk_pin_output.s", "padauk_pin_input.s", "padauk_pin_input_pull.s", "padauk_pin_write.s",
        "padauk_pin_toggle.s",
        "padauk_pin_read.s", "padauk_t16.s", "padauk_delay_milliseconds.s", "padauk_delay_microseconds.s",
        "padauk_clock.s", "padauk_tick_count.s", "padauk_elapsed.s", "padauk_date.s", "padauk_timer.s",
        "padauk_pin_event.s", "padauk_pwm.s", "padauk_register_read.s", "padauk_register_write.s",
        "padauk_pin_low.s", "padauk_pin_release.s", "padauk_interrupts.s", "padauk_string_types.s",
    ];

    /// <summary>
    /// The console's files, each in the library too, on a target with a console (the capability "console", every
    /// Padauk board's): the bytes sent bit by bit on the pin (padauk_console.s, with chipsharp_console_write), the text
    /// and chars as UTF-8 (padauk_console_text.s), ints and uints, bools, and ChipSharp.Hardware.ConsolePort. They take
    /// <see cref="ConsoleIncludeFileName"/>. After <see cref="LibraryFileNames"/> in the library: a program that never
    /// writes to the console takes none of them, and every other file as before.
    /// </summary>
    public static IReadOnlyList<string> ConsoleFileNames { get; } =
    [
        "padauk_console.s", "padauk_console_text.s", "padauk_console_number.s", "padauk_console_bool.s",
        "padauk_console_port.s",
    ];

    /// <summary>The assembly's include file the runtime writes for a target with a console: its pin and its bits' timing.</summary>
    public const string ConsoleIncludeFileName = "padauk_console.inc";

    /// <summary>
    /// How many bits the console's line stays idle (high) for before its 'U' and after it, the first time: more than a
    /// byte's 10, so that a receiver that has just started (easypdkprog's run mode, a USB-UART adapter) sees the line idle
    /// before a start bit.
    /// </summary>
    public const int ConsoleIdleBits = 16;

    /// <summary>The fewest cycles of a console's bit: the wait's loop once (padauk_console.s).</summary>
    public const int ConsoleMinimumCycles = 12;

    /// <summary>The most cycles of a console's bit: the wait's loop 255 times and 2 more.</summary>
    public const int ConsoleMaximumCycles = 9 + 3 * 255 + 2;

    /// <summary>How far the console's speed may be from the one asked for: a receiver's own error is to fit beside it.</summary>
    public const double ConsoleTolerance = 0.02;

    /// <summary>
    /// The I/O registers the runtime's files use, which a Padauk chip's "ioRegisters" must give; and with TM3
    /// ("ioRegisters.tm3c"), TM3's.
    /// </summary>
    public static IReadOnlyList<string> IoRegistersUsed { get; } =
        ["inten", "intrq", "integs", "ihrcr", "pa", "pac", "paph", "pb", "pbc", "pbph", "tm2c", "tm2ct", "tm2s", "tm2b"];

    /// <summary>TM3's I/O registers, which a chip with TM3 gives all of.</summary>
    public static IReadOnlyList<string> Tm3Registers { get; } = ["tm3c", "tm3ct", "tm3s", "tm3b"];

    /// <summary>The interrupt bits the runtime's files use ("interruptSources"); and with TM3, "tm3".</summary>
    public static IReadOnlyList<string> InterruptBitsUsed { get; } = ["pa0", "pb0", "t16", "tm2"];

    /// <summary>The supply easypdkprog calibrates the IHRC at, in millivolts: the Easy PDK programmer's 5.0 V.</summary>
    public const int CalibrationMillivolts = 5000;

    /// <summary>A PDK14 chip's internal oscillator, the IHRC, once trimmed: 16 MHz on every one.</summary>
    public const int IhrcHertz = 16_000_000;

    /// <summary>
    /// CLKMD for the system clock IHRC / divider: the IHRC and ILRC on, the watchdog off, PA5 a pin. The same on every
    /// PDK14 chip (each datasheet's 5.4.3, Table 3, and 6.3, CLKMD).
    /// </summary>
    private static readonly Dictionary<int, byte> ClockModes = new()
    {
        [2] = 0x34, [4] = 0x14, [8] = 0x3c, [16] = 0x1c, [32] = 0x7c, [64] = 0x9c,
    };

    private readonly Pdk14Runtime _pdk14 = new();

    public string Name => "padauk";

    /// <summary>
    /// The PDK14 start-up and helpers, the chip's headers and the files written for the target, its start-up (linked
    /// whole) and the files of the contract's functions (each in the library).
    /// </summary>
    public RuntimeSources Startup(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources(
        [
            .. _pdk14.Startup(target).Files,
            .. ChipHeaders(target).Select(Source),
            new GeneratedFile(ChipHeaderFileName, ChipHeader(target)),
            Source(HeaderFileName),
            new GeneratedFile(ClockHeaderFileName, ClockHeader(target)),
            new GeneratedFile(ClockIncludeFileName, ClockInclude(target)),
            new GeneratedFile(IoIncludeFileName, IoInclude(target)),
            .. target.HasConsole ? [new GeneratedFile(ConsoleIncludeFileName, ConsoleInclude(target))] : Array.Empty<GeneratedFile>(),
            Source(StartupFileName),
            .. LibraryFileNames.Select(name => Source(name) with { Library = true }),
            .. (target.HasConsole ? ConsoleFileNames : []).Select(name => Source(name) with { Library = true }),
        ]);
    }

    /// <summary>The PDK14 interrupt handler, into which the event and clock files put their parts.</summary>
    public RuntimeSources InterruptEntry(TargetDescription target) => _pdk14.InterruptEntry(target);

    public RuntimeSources Atomics(TargetDescription target) => _pdk14.Atomics(target);

    /// <summary>
    /// The chip of <paramref name="target"/>: the target of its chain that inherits <see cref="Architecture"/> (pfs154
    /// for pfs154-bare), whose name its headers and chipsim's chip have.
    /// </summary>
    /// <exception cref="ChipSharpException">The target is not a PDK14 chip's.</exception>
    public static string ChipName(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var chain = target.InheritanceChain;
        var arch = -1;
        for (var i = 0; i < chain.Count; i++)
        {
            if (string.Equals(chain[i], Architecture, StringComparison.OrdinalIgnoreCase))
            {
                arch = i;
                break;
            }
        }

        return arch > 0
            ? chain[arch - 1]
            : throw new ChipSharpException($"Target '{target.Name}': the Padauk runtime builds for a chip whose target " +
                $"file inherits \"{Architecture}\", not {string.Join(" -> ", chain)}.");
    }

    /// <summary>
    /// The headers ChipSharp.Chips writes from chips/&lt;chip&gt;.json for <paramref name="target"/>'s chip
    /// (src/ChipSharp.Chips/Generated, in this assembly): its registers, interrupts and pins.
    /// </summary>
    /// <exception cref="ChipSharpException">The runtime has no headers of the chip.</exception>
    public static IReadOnlyList<string> ChipHeaders(TargetDescription target)
    {
        var chip = ChipName(target);
        string[] headers = [$"{chip}_registers.h", $"{chip}_interrupts.h", $"{chip}_pins.h"];
        var missing = headers.Where(header => !EmbeddedText.Exists(typeof(PadaukRuntime), header)).ToList();
        return missing.Count == 0
            ? headers
            : throw new ChipSharpException($"Target '{target.Name}': the Padauk runtime has no {string.Join(", ", missing)} " +
                $"of the chip '{chip}': ChipSharp.Chips writes them from chips/{chip}.json into " +
                $"src/ChipSharp.Chips/Generated (the tests, with CHIPSHARP_REGENERATE=1), which ChipSharp.Runtime.Padauk " +
                "embeds.");
    }

    /// <summary>
    /// <see cref="ChipHeaderFileName"/> for <paramref name="target"/>: the headers of its chip (<see cref="ChipHeaders"/>),
    /// which the runtime's C includes by this one name whatever the chip.
    /// </summary>
    public static string ChipHeader(TargetDescription target)
    {
        var chip = ChipName(target);
        var text = new StringBuilder()
            .Append("// padauk chip: written by the padauk runtime for target '").Append(target.Name).Append("': the headers ")
            .Append("of its chip, ").Append(chip).Append(", which\n// ChipSharp.Chips writes from chips/").Append(chip)
            .Append(".json.\n\n")
            .Append("#ifndef PADAUK_CHIP_H\n#define PADAUK_CHIP_H\n\n");
        foreach (var header in ChipHeaders(target))
        {
            text.Append("#include \"").Append(header).Append("\"\n");
        }

        return text.Append("\n#endif\n").ToString();
    }

    /// <summary>
    /// The system clock of <paramref name="target"/>: the IHRC divided by its "clock.divider" (2, 4, 8, 16, 32 or 64;
    /// "clock.source" "ihrc"), which its "clockHz" must be; and CLKMD's value for it.
    /// </summary>
    /// <exception cref="ChipSharpException">The target's clock is not one the runtime sets up.</exception>
    public static (int Hertz, int Divider, byte ClockMode) SystemClock(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var source = target.Setting("clock.source");
        var dividerText = target.Setting("clock.divider");
        var hertzText = target.Setting("clockHz");
        if (source != "ihrc" || !int.TryParse(dividerText, NumberStyles.None, CultureInfo.InvariantCulture, out var divider)
            || !ClockModes.TryGetValue(divider, out var mode))
        {
            throw new ChipSharpException($"Target '{target.Name}': the Padauk runtime runs it on the IHRC divided by 2, " +
                $"4, 8, 16, 32 or 64 (\"clock\": {{ \"source\": \"ihrc\", \"divider\": 8 }}), not \"clock.source\" " +
                $"\"{source}\" and \"clock.divider\" \"{dividerText}\".");
        }

        var hertz = IhrcHertz / divider;
        return hertzText == hertz.ToString(CultureInfo.InvariantCulture)
            ? (hertz, divider, mode)
            : throw new ChipSharpException($"Target '{target.Name}': its \"clockHz\" is \"{hertzText}\", but the IHRC / " +
                $"{divider} is {hertz} Hz.");
    }

    /// <summary>
    /// The word address of <paramref name="target"/>'s factory IHRC trim ("padauk.factoryIhrcTrim": a <c>ret k</c> the
    /// start-up calls, the flash chips'), or null when its chip has none (the OTP chips: easypdkprog's calibration alone
    /// trims the IHRC).
    /// </summary>
    /// <exception cref="ChipSharpException">The setting is not a word address.</exception>
    public static int? FactoryIhrcTrim(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var text = target.Setting("padauk.factoryIhrcTrim");
        return text is null ? null : Address(target, "padauk.factoryIhrcTrim", text, 0x7ff);
    }

    /// <summary>
    /// The address of <paramref name="target"/>'s ROP register (its code options: "ioRegisters.rop") and the value the
    /// start-up writes there ("padauk.rop"), or null when its chip has none.
    /// </summary>
    /// <exception cref="ChipSharpException">One is given without the other, or is not a byte.</exception>
    public static (int Address, int Value)? CodeOptions(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var address = target.Setting("ioRegisters.rop");
        var value = target.Setting("padauk.rop");
        return (address, value) switch
        {
            (null, null) => null,
            (not null, not null) => (Address(target, "ioRegisters.rop", address, 0x3f), Address(target, "padauk.rop", value, 0xff)),
            (null, _) => throw new ChipSharpException($"Target '{target.Name}': \"padauk.rop\" is what the start-up writes " +
                "into the chip's ROP register, which its \"ioRegisters\" has no \"rop\" for."),
            _ => throw new ChipSharpException($"Target '{target.Name}': its chip has a ROP register (\"ioRegisters.rop\"), " +
                "the code options: \"padauk\": { \"rop\": \"0x00\" } gives what the start-up writes there."),
        };
    }

    /// <summary>
    /// <see cref="ClockHeaderFileName"/> for <paramref name="target"/>: its system clock (<see cref="SystemClock"/>), the
    /// shift of its ticks in the IHRC's, CLKMD's value, easypdkprog's IHRC calibration marker for that frequency at
    /// <see cref="CalibrationMillivolts"/>, the factory's trim (<see cref="FactoryIhrcTrim"/>) and the code options'
    /// write (<see cref="CodeOptions"/>), each "" where the chip has none, for C.
    /// </summary>
    /// <exception cref="ChipSharpException">The target's clock is not one the runtime sets up.</exception>
    public static string ClockHeader(TargetDescription target)
    {
        var (hertz, divider, mode) = SystemClock(target);
        var marker = IhrcCalibrationMarker((uint)hertz, CalibrationMillivolts);
        var text = new StringBuilder()
            .Append("// padauk clock: written by the padauk runtime for target '").Append(target.Name).Append("'.\n\n")
            .Append("#ifndef PADAUK_CLOCK_H\n#define PADAUK_CLOCK_H\n\n")
            .Append("// the system clock: the IHRC / ").Append(divider).Append(", the target's \"clockHz\"\n")
            .Append("#define PADAUK_SYSTEM_CLOCK_HZ ").Append(hertz).Append("ul\n")
            .Append("// its ticks, in ticks of the IHRC: 2 to this power\n")
            .Append("#define PADAUK_SYSTEM_CLOCK_SHIFT ").Append(BitOperations.Log2((uint)divider)).Append("u\n")
            .Append("// CLKMD for it: the IHRC and the ILRC on, the watchdog off, PA5 a pin\n")
            .Append("#define PADAUK_CLKMD \"0x").Append(Hex(mode)).Append("\"\n")
            .Append("// easypdkprog's IHRC calibration marker (Free-PDK's EASY_PDK_CALIBRATE_IHRC) for it at ")
            .Append(CalibrationMillivolts).Append(" mV\n")
            .Append("#define PADAUK_IHRC_CALIBRATION");
        foreach (var word in marker)
        {
            text.Append(" \\\n    \"and a, #0x").Append(Hex(word & 0xff)).Append("\\n\"");
        }

        text.Append("\n// the factory's IHRC trim (\"padauk.factoryIhrcTrim\"): its ret k called, into IHRCR; none on a chip ")
            .Append("without one\n#define PADAUK_FACTORY_TRIM");
        if (FactoryIhrcTrim(target) is { } trim)
        {
            text.Append(" \"call #0x").Append(trim.ToString("x3", CultureInfo.InvariantCulture)).Append("\\n\" \\\n    ")
                .Append("\"mov.io 0x").Append(Hex(IoRegister(target, "ihrcr"))).Append(", a\\n\"");
        }
        else
        {
            text.Append(" \"\"");
        }

        text.Append("\n// the code options (\"ioRegisters.rop\", \"padauk.rop\"): ROP written once; none on a chip without ")
            .Append("ROP\n#define PADAUK_ROP");
        if (CodeOptions(target) is var (address, value))
        {
            text.Append(" \"mov a, #0x").Append(Hex(value)).Append("\\n\" \\\n    \"mov.io 0x").Append(Hex(address))
                .Append(", a\\n\"");
        }
        else
        {
            text.Append(" \"\"");
        }

        return text.Append("\n\n#endif\n").ToString();
    }

    /// <summary>
    /// <see cref="ClockIncludeFileName"/> for <paramref name="target"/>: the shift of its system clock's ticks in the
    /// IHRC's (<see cref="SystemClock"/>), for the assembly (PWM on the system clock).
    /// </summary>
    /// <exception cref="ChipSharpException">The target's clock is not one the runtime sets up.</exception>
    public static string ClockInclude(TargetDescription target)
    {
        var (_, divider, _) = SystemClock(target);
        return $"; padauk clock: written by the padauk runtime for target '{target.Name}'.\n\n" +
            $"; the system clock's ticks, in ticks of the IHRC: 2 to this power (the IHRC / {divider})\n" +
            $"    PADAUK_SYSTEM_CLOCK_SHIFT = {BitOperations.Log2((uint)divider)}\n";
    }

    /// <summary>
    /// <see cref="IoIncludeFileName"/> for <paramref name="target"/>: each of its chip's I/O registers ("ioRegisters") as
    /// IO_ and its name in capitals (IO_PA = 0x10), each interrupt source's bit of INTEN and INTRQ ("interruptSources") as
    /// INT_ and its name (INT_TM2 = 6), and PADAUK_HAS_TM3, 1 when the chip has TM3 ("ioRegisters.tm3c"), else 0. The
    /// assembly reaches the I/O space by these names only (and FLAG, 0x00, the same on every PDK14 chip); equates, which
    /// put nothing in the program.
    /// </summary>
    /// <exception cref="ChipSharpException">The chip's file lacks a register or an interrupt bit the runtime uses.</exception>
    public static string IoInclude(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var registers = Entries(target, "ioRegisters");
        var sources = Entries(target, "interruptSources");
        var tm3 = registers.Any(entry => entry.Key == "tm3c");
        IReadOnlyList<string> registersNeeded = tm3 ? [.. IoRegistersUsed, .. Tm3Registers] : IoRegistersUsed;
        IReadOnlyList<string> bitsNeeded = tm3 ? [.. InterruptBitsUsed, "tm3"] : InterruptBitsUsed;
        var missing = registersNeeded.Where(name => registers.All(entry => entry.Key != name))
            .Select(name => $"\"ioRegisters.{name}\"")
            .Concat(bitsNeeded.Where(name => sources.All(entry => entry.Key != name)).Select(name => $"\"interruptSources.{name}\""))
            .ToList();
        if (missing.Count > 0)
        {
            throw new ChipSharpException($"Target '{target.Name}': the Padauk runtime needs {string.Join(", ", missing)} " +
                "of its chip's file.");
        }

        var text = new StringBuilder()
            .Append("; padauk io: written by the padauk runtime for target '").Append(target.Name).Append("' (chip ")
            .Append(ChipName(target)).Append(").\n\n")
            .Append("; the chip's I/O registers (the target's \"ioRegisters\"), for mov.io, set0, set1, t0sn and t1sn\n");
        foreach (var (name, _) in registers)
        {
            text.Append("    IO_").Append(name.ToUpperInvariant()).Append(" = 0x")
                .Append(Hex(IoRegister(target, name))).Append('\n');
        }

        text.Append("; the interrupt sources' bits of INTEN and INTRQ (the target's \"interruptSources\")\n");
        foreach (var (name, node) in sources)
        {
            var bit = node is JsonValue value && value.TryGetValue(out int number) && number is >= 0 and <= 7
                ? number
                : throw new ChipSharpException($"Target '{target.Name}': \"interruptSources.{name}\" must be a bit, 0 to 7.");
            text.Append("    INT_").Append(name.ToUpperInvariant()).Append(" = ").Append(bit).Append('\n');
        }

        return text.Append("; TM3 (\"ioRegisters.tm3c\"): 1 when the chip has it, else 0\n")
            .Append("    PADAUK_HAS_TM3 = ").Append(tm3 ? 1 : 0).Append('\n')
            .ToString();
    }

    /// <summary>
    /// The console of <paramref name="target"/>: the pin its text goes out on ("consoleTx.pin": by ChipSharp's numbers,
    /// port * 8 + bit; one of its chip's "ports" but PA5, the reset pin, an open-drain output on most of the chips), its
    /// port's data and control registers, and the bits' timing for "consoleTx.baud" at the system clock: a bit is the
    /// system clock / baud cycles, rounded, within <see cref="ConsoleTolerance"/> of the speed and from
    /// <see cref="ConsoleMinimumCycles"/> to <see cref="ConsoleMaximumCycles"/>; padauk_console.s's wait takes all but 9
    /// of them (5 around it, 4 of the call and the loop's start) as a loop of 3 cycles and 0 to 2 more.
    /// </summary>
    /// <exception cref="ChipSharpException">The pin, the speed or the clock is not one the console can have.</exception>
    public static ConsoleTiming ConsoleOf(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var (hertz, _, _) = SystemClock(target);
        var pinText = target.Setting("consoleTx.pin");
        var baudText = target.Setting("consoleTx.baud");
        if (!int.TryParse(pinText, NumberStyles.None, CultureInfo.InvariantCulture, out var pin) || pin is < 0 or > 15
            || pin == 5 || !PortPins(target, pin / 8).Contains(pin % 8))
        {
            throw new ChipSharpException($"Target '{target.Name}': \"consoleTx.pin\" is \"{pinText}\"; the console sends on a " +
                "pin of its chip's \"ports\" but PA5 (the reset pin), by ChipSharp's numbers (port * 8 + bit), e.g. 7 for PA7.");
        }

        if (!int.TryParse(baudText, NumberStyles.None, CultureInfo.InvariantCulture, out var baud) || baud <= 0)
        {
            throw new ChipSharpException($"Target '{target.Name}': \"consoleTx.baud\" is \"{baudText}\"; give the console's " +
                "speed in baud, e.g. 57600 at 2 MHz or 115200 at 8 MHz.");
        }

        var cycles = (int)Math.Round((double)hertz / baud, MidpointRounding.AwayFromZero);
        var actual = (double)hertz / Math.Max(cycles, 1);
        var error = (actual - baud) / baud;
        if (cycles is < ConsoleMinimumCycles or > ConsoleMaximumCycles || Math.Abs(error) > ConsoleTolerance)
        {
            var how = error >= 0 ? "fast" : "slow";
            throw new ChipSharpException(
                FormattableString.Invariant($"Target '{target.Name}': its console cannot send {baud} baud at its {hertz} Hz ") +
                FormattableString.Invariant($"system clock (a bit would be {cycles} cycles, {Math.Abs(error) * 100:0.0}% {how}): ") +
                FormattableString.Invariant($"give \"consoleTx.baud\" a speed within {ConsoleTolerance * 100:0}% and from ") +
                FormattableString.Invariant($"{ConsoleMinimumCycles} to {ConsoleMaximumCycles} cycles a bit, e.g. 57600 at ") +
                "2 MHz, 115200 at 8 MHz.");
        }

        var port = pin / 8 == 0 ? "A" : "B";
        return new ConsoleTiming(pin, Address(target, $"ports.{port}.data", target.Setting($"ports.{port}.data") ?? "", 0x3f),
            Address(target, $"ports.{port}.control", target.Setting($"ports.{port}.control") ?? "", 0x3f), pin % 8, baud,
            cycles, (cycles - 9) / 3, (cycles - 9) % 3, actual);
    }

    /// <summary>
    /// <see cref="ConsoleIncludeFileName"/> for <paramref name="target"/>: its console's pin and bits' timing
    /// (<see cref="ConsoleOf"/>), and the idle line's bits (<see cref="ConsoleIdleBits"/>), as equates for padauk_console.s.
    /// </summary>
    /// <exception cref="ChipSharpException">The pin, the speed or the clock is not one the console can have.</exception>
    public static string ConsoleInclude(TargetDescription target)
    {
        var console = ConsoleOf(target);
        var error = (console.ActualBaud - console.Baud) / console.Baud;
        static string Invariant(FormattableString text) => FormattableString.Invariant(text);
        return Invariant($"; padauk console: written by the padauk runtime for target '{target.Name}', from its ") +
            "\"consoleTx\" and \"clockHz\".\n\n" +
            Invariant($"; the console's pin: {(console.Pin < 8 ? "PA" : "PB")}{console.Bit}, its port's data and control ") +
            "registers\n" +
            Invariant($"    PADAUK_CONSOLE_DATA = 0x{Hex(console.Data)}\n") +
            Invariant($"    PADAUK_CONSOLE_CONTROL = 0x{Hex(console.Control)}\n") +
            Invariant($"    PADAUK_CONSOLE_BIT = {console.Bit}\n") +
            Invariant($"; a bit: {console.Cycles} cycles of the system clock for {console.Baud} baud ({console.ActualBaud:0} ") +
            Invariant($"baud, {Math.Abs(error) * 100:0.0}% {(error >= 0 ? "fast" : "slow")}): the wait's loop this many ") +
            "times (3 cycles each)\n" +
            Invariant($"    PADAUK_CONSOLE_LOOPS = {console.Loops}\n") +
            "; and this many cycles more\n" +
            Invariant($"    PADAUK_CONSOLE_EXTRA = {console.Extra}\n") +
            "; the line idle (high) before the first 'U' and after it, in bits\n" +
            Invariant($"    PADAUK_CONSOLE_IDLE = {ConsoleIdleBits}\n");
    }

    /// <summary>The bits of port <paramref name="port"/> (0 A, 1 B) that are pins of the target's chip ("ports.A.pins").</summary>
    private static IReadOnlyList<int> PortPins(TargetDescription target, int port) =>
        target.Settings["ports"]?[port == 0 ? "A" : "B"]?["pins"] is JsonArray pins
            ? [.. pins.Select(bit => bit is JsonValue value && value.TryGetValue(out int number) ? number : -1)]
            : [];

    /// <summary>
    /// The ten words of easypdkprog's IHRC calibration marker, as easypdkprog finds them (Free-PDK's
    /// EASY_PDK_CALIBRATE_IHRC; ChipSharp.Flasher.EasyPdkProg's IhrcCalibrationMarker): <c>and a, #k</c> (0x2c00 | k) for
    /// 'R', 'C', 1 (the IHRC), the system clock in hertz (4 bytes) and the supply in millivolts (2 bytes), each low byte
    /// first, and IHRCR's address, 0x0b (the same on every PDK14 chip).
    /// </summary>
    public static IReadOnlyList<ushort> IhrcCalibrationMarker(uint frequency, ushort millivolts)
    {
        byte[] values =
        [
            (byte)'R', (byte)'C', 1,
            (byte)frequency, (byte)(frequency >> 8), (byte)(frequency >> 16), (byte)(frequency >> 24),
            (byte)millivolts, (byte)(millivolts >> 8),
            0x0b,
        ];
        return [.. values.Select(value => (ushort)(0x2c00 | value))];
    }

    /// <summary>One of this runtime's files by name, e.g. <see cref="StartupFileName"/>, linked whole.</summary>
    public static GeneratedFile Source(string fileName) =>
        new(fileName, EmbeddedText.Read(typeof(PadaukRuntime), fileName));

    /// <summary>The address of the I/O register <paramref name="name"/> of <paramref name="target"/>'s chip ("ioRegisters").</summary>
    /// <exception cref="ChipSharpException">The chip's file has no such register, or not as an I/O address.</exception>
    public static int IoRegister(TargetDescription target, string name)
    {
        ArgumentNullException.ThrowIfNull(target);
        var key = $"ioRegisters.{name}";
        return target.Setting(key) is { } text
            ? Address(target, key, text, 0x3f)
            : throw new ChipSharpException($"Target '{target.Name}': the Padauk runtime needs \"{key}\" of its chip's file.");
    }

    /// <summary>The entries of the object setting <paramref name="key"/>, in its order, but those set to null (a board's way to take one away).</summary>
    private static List<KeyValuePair<string, JsonNode>> Entries(TargetDescription target, string key) =>
        target.Settings[key] is JsonObject entries
            ? [.. entries.Where(entry => entry.Value is not null).Select(entry => KeyValuePair.Create(entry.Key, entry.Value!))]
            : [];

    /// <summary>A setting's number, "0x..." (or decimal), from 0 to <paramref name="most"/>.</summary>
    private static int Address(TargetDescription target, string key, string text, int most)
    {
        var parsed = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? int.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value)
            : int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        return parsed && value <= most
            ? value
            : throw new ChipSharpException($"Target '{target.Name}': \"{key}\" is \"{text}\"; it must be a number from 0 " +
                $"to 0x{most:x}, e.g. \"0x{most:x}\".");
    }

    private static string Hex(int value) => value.ToString("x2", CultureInfo.InvariantCulture);
}

/// <summary>
/// A Padauk target's console (<see cref="PadaukRuntime.ConsoleOf"/>): its pin by ChipSharp's number, its port's data and
/// control registers (I/O addresses), the pin's bit there; the speed asked for, a bit's cycles of the system clock, the
/// wait's loops and extra cycles that make them (padauk_console.s), and the speed those cycles give.
/// </summary>
public sealed record ConsoleTiming(int Pin, int Data, int Control, int Bit, int Baud, int Cycles, int Loops, int Extra,
    double ActualBaud);
