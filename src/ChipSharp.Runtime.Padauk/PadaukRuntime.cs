using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.ArmV6M;
using ChipSharp.Runtime.Pdk14;

namespace ChipSharp.Runtime.Padauk;

/// <summary>
/// The runtime of Padauk chips' programs (runtime "padauk": the PFS154 and its board "pfs154-bare", and every chip like
/// it, on the PDK13, PDK14 and PDK15 cores): the PDK14 runtime (<see cref="Pdk14Runtime"/>: start-up, the interrupt
/// handler, the stops and failures) plus the hardware contract's functions, one set of files for every such chip. What
/// differs between the chips is data, the chip's target file and its core's (the architecture's "pdk":
/// <see cref="Core"/>), which the runtime writes into files of each build:
/// <list type="bullet">
/// <item><see cref="IoIncludeFileName"/>: the chip's I/O registers ("ioRegisters", as IO_PA, IO_TM2C, ...) and interrupt
/// bits ("interruptSources", as INT_TM2, ...) for the assembly, whether it has TM3 ("ioRegisters.tm3c"), its core
/// (PDK_CORE, the I/O space) and its PWM outputs ("padauk.pwmOutputs"). A chip without port B (no "ports.B") has no
/// IO_PB, and the assembly leaves the port out.</item>
/// <item><see cref="ChipHeaderFileName"/>: the headers ChipSharp.Chips writes from chips/&lt;chip&gt;.json (its
/// registers, interrupts and pins, which every Padauk chip names alike), for the C.</item>
/// <item><see cref="ClockHeaderFileName"/> and <see cref="ClockIncludeFileName"/>: the system clock ("clockHz", "clock"),
/// easypdkprog's calibration marker, the factory's IHRC trim ("padauk.factoryIhrcTrim", the flash chips') and the code
/// options' write ("ioRegisters.rop" and "padauk.rop", the chips that have them).</item>
/// <item><see cref="ConsoleIncludeFileName"/>, on a target with a console: its pin ("consoleTx.pin") and its bits'
/// timing, the system clock's cycles for "consoleTx.baud" (<see cref="ConsoleOf"/>).</item>
/// </list>
/// Each file but <see cref="StartupFileName"/> is in the library SDCC's linker takes from only what a program uses
/// (<see cref="GeneratedFile.Library"/>): a PDK14 chip has at most 2K words of program memory and 128 bytes of RAM, a
/// PDK13 chip 1K words and 64 bytes.
/// <para>
/// The cores differ in their instructions' widths and in two instructions: SDCC's assemblers cut an address too wide for
/// the core without a word (on the PDK13, mov.io 0x32 is mov.io 0x12, PAPH), so every address the runtime writes into
/// a file is held to the core's (<see cref="IoRegister"/>, <see cref="FactoryIhrcTrim"/>, <see cref="CodeOptions"/>,
/// <see cref="ConsoleOf"/>), and the PDK13, which has no cneqsn and no swapc, takes a form of the assembly without them
/// (padauk_pin.s, padauk_console.s).
/// </para>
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
public sealed partial class PadaukRuntime : IArchRuntime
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

    /// <summary>
    /// The architecture every Padauk chip's target file inherits, itself or through its core's (pdk13.json and
    /// pdk15.json inherit it): its runtime is "pdk14", and its "pdk" the PDK14 core's.
    /// </summary>
    public const string Architecture = "pdk14";

    /// <summary>
    /// The Padauk cores' architectures, each a target file in targets/arch: a chip is the target that inherits one
    /// (<see cref="ChipName"/>), and its "pdk" is the core's (<see cref="Core"/>).
    /// </summary>
    public static IReadOnlyList<string> Architectures { get; } = ["pdk13", "pdk14", "pdk15"];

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
    /// and chars as UTF-8 (padauk_console_text.s), ints and uints, bools, ChipSharp.Hardware.ConsolePort, and longs and
    /// ulongs (padauk_console_long.s, last: a file added to the library after the others leaves what a program that
    /// does not use it links as it was). They take <see cref="ConsoleIncludeFileName"/>. After
    /// <see cref="LibraryFileNames"/> in the library: a program that never writes to the console takes none of them, and
    /// every other file as before.
    /// </summary>
    public static IReadOnlyList<string> ConsoleFileNames { get; } =
    [
        "padauk_console.s", "padauk_console_text.s", "padauk_console_number.s", "padauk_console_bool.s",
        "padauk_console_port.s", "padauk_console_long.s",
    ];

    /// <summary>
    /// The console's files in C, in the library after <see cref="ConsoleFileNames"/>, for the toolchain "sdcc" only:
    /// floats (padauk_console_float.c), which ChipSharp's own Padauk back end (the toolchain "padauk", which compiles no
    /// C) refuses.
    /// </summary>
    public static IReadOnlyList<string> SdccConsoleFileNames { get; } = ["padauk_console_float.c"];

    /// <summary>
    /// The toolchain of ChipSharp's own Padauk assembler and linker, which takes no C: for it <see cref="Startup"/> gives
    /// assembly only (<see cref="OwnStartup"/>).
    /// </summary>
    public const string OwnToolchain = Pdk14Runtime.OwnToolchain;

    /// <summary>
    /// The start and the stop in assembly, for <see cref="OwnToolchain"/>, linked whole: <see cref="StartupFileName"/>'s
    /// three functions (the clock and the code options at reset, chipsharp_chip_init, chipsharp_before_halt).
    /// </summary>
    public const string OwnStartupFileName = "padauk_chip_init.s";

    /// <summary>
    /// The assembly's include file the runtime writes for the target for <see cref="OwnStartupFileName"/>: what
    /// <see cref="ClockHeaderFileName"/> gives the C start-up (CLKMD, easypdkprog's marker, the factory's trim, the code
    /// options, PADIER), as equates.
    /// </summary>
    public const string StartIncludeFileName = "padauk_start.inc";

    /// <summary>
    /// The arithmetic helpers ChipSharp's own code generator calls (the toolchain "padauk" only), each file in the library:
    /// their cells (padauk_cs_cells.s: __cs_x, __cs_y, __cs_t), and for 8, 16, 32 and 64 bits the product, the unsigned
    /// quotient and remainder, the signed ones (on the unsigned file), and the shifts left, right unsigned and right
    /// signed by a count in A, a file each, so that a program takes the few it uses. Their rules:
    /// docs/contributing/padauk-backend.md, "The arithmetic helpers".
    /// </summary>
    public static IReadOnlyList<string> HelperFileNames { get; } =
    [
        "padauk_cs_cells.s",
        .. new[] { 8, 16, 32, 64 }.SelectMany(bits => new[] { "mul", "divu", "divs", "shl", "shru", "shrs" }
            .Select(operation => string.Create(CultureInfo.InvariantCulture, $"padauk_cs_{operation}{bits}.s"))),
    ];

    /// <summary>The assembly's include file the runtime writes for a target with a console: its pin and its bits' timing.</summary>
    public const string ConsoleIncludeFileName = "padauk_console.inc";

    /// <summary>
    /// How many bits the console's line stays idle (high) for before its 'U' and after it, the first time: more than a
    /// byte's 10, so that a receiver that has just started (easypdkprog's run mode, a USB-UART adapter) sees the line idle
    /// before a start bit.
    /// </summary>
    public const int ConsoleIdleBits = 16;

    /// <summary>
    /// The cycles of a console's bit that are not its wait's loops on the PDK14 and PDK15 (padauk_console.s: the 5 of the
    /// instructions around the wait, 4 of its call and its loop's start).
    /// </summary>
    public const int ConsoleOverheadCycles = 9;

    /// <summary>
    /// The cycles of a console's bit that are not its wait's loops on the PDK13, which has no swapc: the bit goes on the
    /// pin by two skips, 6 cycles, not swapc's 1 (padauk_console.s).
    /// </summary>
    public const int Pdk13ConsoleOverheadCycles = 14;

    /// <summary>The fewest cycles of a console's bit on the PDK14 and PDK15: the wait's loop once (padauk_console.s).</summary>
    public const int ConsoleMinimumCycles = ConsoleOverheadCycles + 3;

    /// <summary>The most cycles of a console's bit on the PDK14 and PDK15: the wait's loop 255 times and 2 more.</summary>
    public const int ConsoleMaximumCycles = ConsoleOverheadCycles + 3 * 255 + 2;

    /// <summary>How far the console's speed may be from the one asked for: a receiver's own error is to fit beside it.</summary>
    public const double ConsoleTolerance = 0.02;

    /// <summary>
    /// The I/O registers the runtime's files use, which a Padauk chip's "ioRegisters" must give; with port B
    /// ("ports.B"), <see cref="PortBRegisters"/>; and with TM3 ("ioRegisters.tm3c"), TM3's.
    /// </summary>
    public static IReadOnlyList<string> IoRegistersUsed { get; } =
        ["inten", "intrq", "integs", "ihrcr", "pa", "pac", "paph", "tm2c", "tm2ct", "tm2s", "tm2b"];

    /// <summary>Port B's I/O registers, which a chip with port B ("ports.B") gives all of, and a chip without none of.</summary>
    public static IReadOnlyList<string> PortBRegisters { get; } = ["pb", "pbc", "pbph"];

    /// <summary>TM3's I/O registers, which a chip with TM3 gives all of.</summary>
    public static IReadOnlyList<string> Tm3Registers { get; } = ["tm3c", "tm3ct", "tm3s", "tm3b"];

    /// <summary>
    /// The interrupt bits the runtime's files use ("interruptSources"); with port B, "pb0" (PB0's pin event, which a chip
    /// without port B has not); and with TM3, "tm3".
    /// </summary>
    public static IReadOnlyList<string> InterruptBitsUsed { get; } = ["pa0", "t16", "tm2"];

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
    /// whole) and the files of the contract's functions (each in the library); for <see cref="OwnToolchain"/>, their
    /// assembly only (<see cref="OwnStartup"/>).
    /// </summary>
    public RuntimeSources Startup(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.Toolchain == OwnToolchain)
        {
            return OwnStartup(target);
        }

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
            .. (target.HasConsole ? SdccConsoleFileNames : []).Select(name => Source(name) with { Library = true }),
        ]);
    }

    /// <summary>
    /// What <see cref="Startup"/> gives for <see cref="OwnToolchain"/>, which assembles .s files only: the PDK14 runtime's
    /// assembly (<see cref="Pdk14Runtime.OwnStartup"/>), the include files written for the target (and
    /// <see cref="StartIncludeFileName"/>), the start in assembly (linked whole), the library's and the console's files, and
    /// the arithmetic helpers (<see cref="HelperFileNames"/>); no C file and no header.
    /// </summary>
    public static RuntimeSources OwnStartup(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources(
        [
            .. Pdk14Runtime.OwnStartup().Files,
            new GeneratedFile(ClockIncludeFileName, ClockInclude(target)),
            new GeneratedFile(IoIncludeFileName, IoInclude(target)),
            .. target.HasConsole ? [new GeneratedFile(ConsoleIncludeFileName, ConsoleInclude(target))] : Array.Empty<GeneratedFile>(),
            new GeneratedFile(StartIncludeFileName, StartInclude(target)),
            Source(OwnStartupFileName),
            .. LibraryFileNames.Select(name => Source(name) with { Library = true }),
            .. (target.HasConsole ? ConsoleFileNames : []).Select(name => Source(name) with { Library = true }),
            .. HelperFileNames.Select(name => Source(name) with { Library = true }),
        ]);
    }

    /// <summary>
    /// <see cref="StartIncludeFileName"/> for <paramref name="target"/>: CLKMD's value for its system clock
    /// (<see cref="SystemClock"/>), easypdkprog's IHRC calibration marker for that frequency at
    /// <see cref="CalibrationMillivolts"/> (PADAUK_IHRC_MARK_0 to 9, each an and a, #k), the factory's trim's word
    /// (PADAUK_FACTORY_TRIM, <see cref="FactoryIhrcTrim"/>) and the code options (PADAUK_ROP, <see cref="CodeOptions"/>),
    /// each left out where the chip has none, and PADIER's (PADAUK_PADIER, <see cref="DigitalInputs"/>): what
    /// <see cref="ClockHeader"/> gives the C start-up, as equates for padauk_chip_init.s.
    /// </summary>
    /// <exception cref="ChipSharpException">The target's clock is not one the runtime sets up.</exception>
    public static string StartInclude(TargetDescription target)
    {
        var (hertz, divider, mode) = SystemClock(target);
        var marker = IhrcCalibrationMarker((uint)hertz, CalibrationMillivolts);
        var text = new StringBuilder()
            .Append("; padauk start: written by the padauk runtime for target '").Append(target.Name)
            .Append("', for padauk_chip_init.s.\n\n")
            .Append("; CLKMD for the system clock, the IHRC / ").Append(divider)
            .Append(": the IHRC and the ILRC on, the watchdog off, PA5 a pin\n")
            .Append("    PADAUK_CLKMD = 0x").Append(Hex(mode)).Append('\n')
            .Append("; easypdkprog's IHRC calibration marker (Free-PDK's EASY_PDK_CALIBRATE_IHRC) for ").Append(hertz)
            .Append(" Hz at ").Append(CalibrationMillivolts).Append(" mV: and a, #k\n");
        for (var i = 0; i < marker.Count; i++)
        {
            text.Append("    PADAUK_IHRC_MARK_").Append(i).Append(" = 0x").Append(Hex(marker[i] & 0xff)).Append('\n');
        }

        text.Append("; the factory's IHRC trim (\"padauk.factoryIhrcTrim\"): the word of its ret k; none on a chip without one\n");
        if (FactoryIhrcTrim(target) is { } trim)
        {
            text.Append("    PADAUK_FACTORY_TRIM = 0x").Append(trim.ToString("x3", CultureInfo.InvariantCulture)).Append('\n');
        }

        text.Append("; the code options (\"padauk.rop\"), written into ROP once; none on a chip without ROP\n");
        if (CodeOptions(target) is var (_, value))
        {
            text.Append("    PADAUK_ROP = 0x").Append(Hex(value)).Append('\n');
        }

        return text.Append("; PADIER, every pin's digital input on (\"padauk.padier\"; 0xff unless the chip has bits to keep 0)\n")
            .Append("    PADAUK_PADIER = 0x").Append(Hex(DigitalInputs(target))).Append('\n').ToString();
    }

    /// <summary>The PDK14 interrupt handler, into which the event and clock files put their parts.</summary>
    public RuntimeSources InterruptEntry(TargetDescription target) => _pdk14.InterruptEntry(target);

    public RuntimeSources Atomics(TargetDescription target) => _pdk14.Atomics(target);

    /// <summary>
    /// The chip of <paramref name="target"/>: the target of its chain that inherits one of <see cref="Architectures"/>,
    /// the first of them in the chain (pfs154 for pfs154-bare -> pfs154 -> pdk14; pms150c for pms150c-bare -> pms150c ->
    /// pdk13 -> pdk14), whose name its headers and chipsim's chip have.
    /// </summary>
    /// <exception cref="ChipSharpException">The target is not a Padauk chip's.</exception>
    public static string ChipName(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var chain = target.InheritanceChain;
        var arch = -1;
        for (var i = 0; i < chain.Count; i++)
        {
            if (Architectures.Contains(chain[i], StringComparer.OrdinalIgnoreCase))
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
    /// The core of <paramref name="target"/>'s chip, its architecture's "pdk" (pdk13.json, pdk14.json, pdk15.json): the
    /// instruction set (13, 14 or 15 bits a word) and how far its instructions reach, the I/O space, the program memory
    /// and RAM. Each must be what free-pdk's instruction set of that core says, which the runtime's assembly is written
    /// for: the PDK13 32 I/O registers, 1024 words, 64 bytes; the PDK14 64, 2048, 128; the PDK15 128, 4096, 256.
    /// </summary>
    /// <exception cref="ChipSharpException">"pdk" is missing, or is not one of the three cores.</exception>
    public static PadaukCore Core(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        int? Read(string key) => int.TryParse(target.Setting($"pdk.{key}"), NumberStyles.None, CultureInfo.InvariantCulture,
            out var value) ? value : null;

        if (Read("core") is not { } number || Read("ioSpace") is not { } io || Read("programWords") is not { } words
            || Read("ramBytes") is not { } ram)
        {
            throw new ChipSharpException($"Target '{target.Name}': the Padauk runtime needs its core, \"pdk\": " +
                "{ \"core\", \"ioSpace\", \"programWords\", \"ramBytes\" }, which targets/arch/pdk13.json, pdk14.json " +
                "and pdk15.json give: inherit the one of its chip's core.");
        }

        var core = new PadaukCore(number, io, words, ram);
        return number is >= 13 and <= 15 && core == PadaukCore.Of(number)
            ? core
            : throw new ChipSharpException(FormattableString.Invariant(
                $"Target '{target.Name}': its \"pdk\" says core {number}, {io} I/O registers, {words} words of program ") +
                FormattableString.Invariant($"memory and {ram} bytes of RAM; the Padauk runtime is written for the PDK13 ") +
                "(32, 1024, 64), the PDK14 (64, 2048, 128) and the PDK15 (128, 4096, 256).");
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
        CheckHeaderAddresses(target, chip);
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
    /// Holds each I/O register of <paramref name="chip"/>'s registers header (<c>__sfr __at(address) NAME;</c>, from
    /// chips/&lt;chip&gt;.json) to the target's core: SDCC's C only warns of an address past the I/O space ("warning 182:
    /// absolute address for __sfr ... probably out of range") and its assembler cuts it to the core's width, another
    /// register.
    /// </summary>
    private static void CheckHeaderAddresses(TargetDescription target, string chip)
    {
        var core = Core(target);
        var header = $"{chip}_registers.h";
        if (!EmbeddedText.Exists(typeof(PadaukRuntime), header))
        {
            return;
        }

        foreach (Match register in SfrAt().Matches(EmbeddedText.Read(typeof(PadaukRuntime), header)))
        {
            var address = int.Parse(register.Groups[1].Value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            if (address >= core.IoSpace)
            {
                throw new ChipSharpException(FormattableString.Invariant(
                    $"Target '{target.Name}': {header} (chips/{chip}.json) puts {register.Groups[2].Value} at I/O ") +
                    FormattableString.Invariant($"0x{address:x2}, past the PDK{core.Number} core's 0x00-0x{core.IoSpace - 1:x2}: ") +
                    FormattableString.Invariant($"SDCC would cut it to 0x{address & (core.IoSpace - 1):x2}, another register, ") +
                    "with only a warning.");
            }
        }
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
    /// trims the IHRC). It must be a word the core's call reaches (<see cref="PadaukCore.ProgramWords"/>: 0x7ff on the
    /// PDK14, 0xfff on the PDK15's PFS173, whose trim is at 0xbed): SDCC's assembler cuts a larger one to the core's
    /// width, another word.
    /// </summary>
    /// <exception cref="ChipSharpException">The setting is not a word address of the core.</exception>
    public static int? FactoryIhrcTrim(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var text = target.Setting("padauk.factoryIhrcTrim");
        if (text is null)
        {
            return null;
        }

        var core = Core(target);
        return Bounded(target, "padauk.factoryIhrcTrim", text, core.ProgramWords - 1,
            $"a word address of the PDK{core.Number} core, which its call reaches");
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
            (not null, not null) => (IoRegister(target, "rop"), Address(target, "padauk.rop", value, 0xff)),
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

        text.Append("\n// PADIER, every pin's digital input on (\"padauk.padier\"; 0xff unless the chip has bits to keep 0)\n")
            .Append("#define PADAUK_PADIER 0x").Append(Hex(DigitalInputs(target))).Append('\n');
        return text.Append("\n#endif\n").ToString();
    }

    /// <summary>
    /// What the start-up writes into PADIER, the digital inputs of port A ("padauk.padier"): 0xff, every pin's on, unless
    /// the chip has bits to keep 0 (the PMS150C's bits 2-1, "keep 00": PMS150C datasheet V1.13, 6.9; "0xf9").
    /// </summary>
    /// <exception cref="ChipSharpException">The setting is not a byte.</exception>
    public static int DigitalInputs(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Setting("padauk.padier") is { } text ? Address(target, "padauk.padier", text, 0xff) : 0xff;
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
    /// assembly reaches the I/O space by these names only (and FLAG, 0x00, the same on every Padauk chip); equates, which
    /// put nothing in the program. Then the core's (<see cref="Core"/>): PDK_CORE (13, 14, 15), which picks the PDK13's
    /// forms of the assembly, PADAUK_IO_SPACE and PADAUK_IO_MASK (the bits of an address above it), for the tables of
    /// Registers; and the chip's PWM outputs, PADAUK_PWM_0 to PADAUK_PWM_15 (<see cref="PwmPinCodes"/>).
    /// <para>
    /// A chip without port B (no "ports.B": the PMS150C) gives none of <see cref="PortBRegisters"/> and no "pb0": there
    /// is no IO_PB then, and the assembly leaves port B's parts out (.ifdef IO_PB, .ifdef INT_PB0). Its program memory
    /// and RAM must be within its core's (a chip file's mistake SDCC's linker would not see on the PDK15).
    /// </para>
    /// </summary>
    /// <exception cref="ChipSharpException">
    /// The chip's file lacks a register or an interrupt bit the runtime uses, has port B's without port B, an address past
    /// its core's I/O space, memory past its core's, or a PWM pin without its output (<see cref="PwmPinCodes"/>).
    /// </exception>
    public static string IoInclude(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var core = Core(target);
        var registers = Entries(target, "ioRegisters");
        var sources = Entries(target, "interruptSources");
        var tm3 = registers.Any(entry => entry.Key == "tm3c");
        var portB = HasPortB(target);
        IReadOnlyList<string> registersNeeded =
            [.. IoRegistersUsed, .. portB ? PortBRegisters : [], .. tm3 ? Tm3Registers : []];
        IReadOnlyList<string> bitsNeeded =
            [.. InterruptBitsUsed, .. portB ? ["pb0"] : Array.Empty<string>(), .. tm3 ? ["tm3"] : Array.Empty<string>()];
        var missing = registersNeeded.Where(name => registers.All(entry => entry.Key != name))
            .Select(name => $"\"ioRegisters.{name}\"")
            .Concat(bitsNeeded.Where(name => sources.All(entry => entry.Key != name)).Select(name => $"\"interruptSources.{name}\""))
            .ToList();
        if (missing.Count > 0)
        {
            throw new ChipSharpException($"Target '{target.Name}': the Padauk runtime needs {string.Join(", ", missing)} " +
                "of its chip's file.");
        }

        var portBOnly = portB
            ? []
            : PortBRegisters.Where(name => registers.Any(entry => entry.Key == name)).Select(name => $"\"ioRegisters.{name}\"")
                .Concat(sources.Any(entry => entry.Key == "pb0") ? ["\"interruptSources.pb0\""] : Array.Empty<string>())
                .ToList();
        if (portBOnly.Count > 0)
        {
            throw new ChipSharpException($"Target '{target.Name}': its chip has no port B (its \"ports\" has no \"B\"), but " +
                $"its file gives {string.Join(", ", portBOnly)}: give \"ports.B\" too, or take them away.");
        }

        CheckMemory(target, core);
        var pwm = PwmPinCodes(target);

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

        text.Append("; TM3 (\"ioRegisters.tm3c\"): 1 when the chip has it, else 0\n")
            .Append("    PADAUK_HAS_TM3 = ").Append(tm3 ? 1 : 0).Append('\n')
            .Append("; the core (the target's \"pdk\"): PDK").Append(core.Number).Append(", its I/O space, and the bits of an ")
            .Append("address above it\n")
            .Append("    PDK_CORE = ").Append(core.Number).Append('\n')
            .Append("    PADAUK_IO_SPACE = ").Append(core.IoSpace).Append('\n')
            .Append("    PADAUK_IO_MASK = 0x").Append(Hex(core.IoMask)).Append('\n')
            .Append("; each pin's PWM output (\"padauk.pwmOutputs\"): bit 3 port B, bit 2 TM3 (else TM2), bits 1-0 the ")
            .Append("timer's output (TMxC bits 3-2); 0: none\n");
        for (var pin = 0; pin < pwm.Count; pin++)
        {
            text.Append("    PADAUK_PWM_").Append(pin).Append(" = 0x").Append(Hex(pwm[pin])).Append('\n');
        }

        return text.ToString();
    }

    /// <summary>True when <paramref name="target"/>'s chip has port B: its "ports" has "B" (every PDK14 chip; not the PMS150C).</summary>
    public static bool HasPortB(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Settings["ports"]?["B"] is JsonObject;
    }

    /// <summary>
    /// The code of each pin's PWM output, pins 0 to 15, for padauk_pwm.s's table: bit 3 port B (pin 8 and up), bit 2 TM3
    /// (else TM2), bits 1-0 the timer's output, as TMxC's bits 3-2 select it (1-3); 0 for a pin that is no PWM output.
    /// From the chip's "padauk.pwmOutputs", each PWM pin's timer and output, <c>{ "3": "tm2.2", "13": "tm3.1" }</c> (each
    /// chip's datasheet, TM2C and TM3C), each a pin of its "ports". A pin is a PWM output when its "pinFunctions.pwm"
    /// (the pins chipsharp check lets a program give as constants) lists it too, and a TM3 output only on a chip with
    /// TM3 ("ioRegisters.tm3c"; a board that takes TM3 away takes its outputs with it): each pin of "pinFunctions.pwm"
    /// must have an output there. The PFS154's: 0x02 at 3 (PA3, TM2's output 2), 0x09 at 10, 0x0b at 12, 0x0d, 0x0e,
    /// 0x0f at 13-15; the PMS150C's: 0x02 at 3, 0x03 at 4 (PA4, output 3).
    /// </summary>
    /// <exception cref="ChipSharpException">
    /// An output is not a pin of the chip and a timer output, or a pin of "pinFunctions.pwm" has none.
    /// </exception>
    public static IReadOnlyList<int> PwmPinCodes(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var codes = new int[16];
        HashSet<int> pins = target.Settings["pinFunctions"]?["pwm"] is JsonArray list
            ? [.. list.Select(pin => pin is JsonValue value && value.TryGetValue(out int number) ? number : -1)]
            : [];
        var tm3 = target.Setting("ioRegisters.tm3c") is not null;
        foreach (var (key, node) in Entries(target, "padauk.pwmOutputs"))
        {
            var output = node is JsonValue value && value.TryGetValue(out string? text) ? PwmOutput().Match(text) : null;
            if (!int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var pin) || pin > 15
                || !PortPins(target, pin / 8).Contains(pin % 8) || output is not { Success: true })
            {
                throw new ChipSharpException($"Target '{target.Name}': \"padauk.pwmOutputs.{key}\" is {node.ToJsonString()}; " +
                    "each is a pin of the chip's \"ports\" by ChipSharp's number (port * 8 + bit) and the timer output it " +
                    "has, \"tm2.1\" to \"tm2.3\" or \"tm3.1\" to \"tm3.3\" (TMxC's output bits), e.g. { \"3\": \"tm2.2\" } " +
                    "for PA3 on TM2's output 2.");
            }

            var onTm3 = output.Groups[1].Value == "3";
            if (pins.Contains(pin) && (tm3 || !onTm3))
            {
                codes[pin] = (pin >= 8 ? 0x08 : 0) | (onTm3 ? 0x04 : 0)
                    | int.Parse(output.Groups[2].Value, CultureInfo.InvariantCulture);
            }
        }

        var without = pins.Where(pin => pin is < 0 or > 15 || codes[pin] == 0).Order().ToList();
        return without.Count == 0
            ? codes
            : throw new ChipSharpException($"Target '{target.Name}': the Padauk runtime takes each PWM pin's timer output from " +
                $"\"padauk.pwmOutputs\" (e.g. {{ \"3\": \"tm2.2\" }} for PA3 on TM2's output 2), which has none for " +
                $"{(without.Count == 1 ? "pin" : "pins")} {string.Join(", ", without)} of \"pinFunctions.pwm\"" +
                (tm3 ? "." : " on a chip without TM3."));
    }

    /// <summary>
    /// Holds <paramref name="target"/>'s program memory ("link.code"'s region, in words) and RAM ("link.data"'s) to its
    /// core's: a chip file's mistake that SDCC's linker would not see where the core reaches further than its largest
    /// chip (the PDK15's linker allows more than 4K words).
    /// </summary>
    private static void CheckMemory(TargetDescription target, PadaukCore core)
    {
        var code = target.Setting("link.code") is { Length: > 0 } c ? c : "program";
        var data = target.Setting("link.data") is { Length: > 0 } d ? d : "ram";
        var wordSize = ulong.TryParse(target.Setting($"memory.{code}.wordSize"), NumberStyles.None, CultureInfo.InvariantCulture,
            out var size) && size > 0 ? size : 2;
        if (target.Memory.TryGetValue(code, out var program) && program.End / wordSize > (ulong)core.ProgramWords)
        {
            throw new ChipSharpException(FormattableString.Invariant(
                $"Target '{target.Name}': its program memory (\"memory.{code}\") reaches word {program.End / wordSize}, ") +
                FormattableString.Invariant($"past the PDK{core.Number} core's {core.ProgramWords} words."));
        }

        if (target.Memory.TryGetValue(data, out var ram) && ram.End > (ulong)core.RamBytes)
        {
            throw new ChipSharpException(FormattableString.Invariant(
                $"Target '{target.Name}': its RAM (\"memory.{data}\") reaches byte {ram.End}, past the ") +
                FormattableString.Invariant($"PDK{core.Number} core's {core.RamBytes} bytes."));
        }
    }

    /// <summary>
    /// The console of <paramref name="target"/>: the pin its text goes out on ("consoleTx.pin": by ChipSharp's numbers,
    /// port * 8 + bit; one of its chip's "ports" but PA5, the reset pin, an open-drain output on most of the chips), its
    /// port's data and control registers, and the bits' timing for "consoleTx.baud" at the system clock: a bit is the
    /// system clock / baud cycles, rounded, within <see cref="ConsoleTolerance"/> of the speed and from
    /// <see cref="ConsoleMinimumCycles"/> to <see cref="ConsoleMaximumCycles"/>; padauk_console.s's wait takes all but 9
    /// of them (5 around it, 4 of the call and the loop's start) as a loop of 3 cycles and 0 to 2 more. On the PDK13,
    /// which has no swapc, all but 14 (<see cref="ConsoleCycles"/>): from 17 to 781 cycles.
    /// </summary>
    /// <exception cref="ChipSharpException">The pin, the speed or the clock is not one the console can have.</exception>
    public static ConsoleTiming ConsoleOf(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var (hertz, _, _) = SystemClock(target);
        var (overhead, minimum, maximum) = ConsoleCycles(Core(target));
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
        if (cycles < minimum || cycles > maximum || Math.Abs(error) > ConsoleTolerance)
        {
            var how = error >= 0 ? "fast" : "slow";
            throw new ChipSharpException(
                FormattableString.Invariant($"Target '{target.Name}': its console cannot send {baud} baud at its {hertz} Hz ") +
                FormattableString.Invariant($"system clock (a bit would be {cycles} cycles, {Math.Abs(error) * 100:0.0}% {how}): ") +
                FormattableString.Invariant($"give \"consoleTx.baud\" a speed within {ConsoleTolerance * 100:0}% and from ") +
                FormattableString.Invariant($"{minimum} to {maximum} cycles a bit, e.g. 57600 at ") +
                "2 MHz, 115200 at 8 MHz.");
        }

        var port = pin / 8 == 0 ? "A" : "B";
        return new ConsoleTiming(pin, IoAddress(target, $"ports.{port}.data", target.Setting($"ports.{port}.data") ?? ""),
            IoAddress(target, $"ports.{port}.control", target.Setting($"ports.{port}.control") ?? ""), pin % 8, baud,
            cycles, (cycles - overhead) / 3, (cycles - overhead) % 3, actual);
    }

    /// <summary>
    /// The cycles of a console's bit on <paramref name="core"/> that are not its wait's loops (padauk_console.s:
    /// <see cref="ConsoleOverheadCycles"/>, <see cref="Pdk13ConsoleOverheadCycles"/> on the PDK13), and the fewest and
    /// most a bit can have: the wait's loop once, and 255 times with 2 cycles more.
    /// </summary>
    public static (int Overhead, int Minimum, int Maximum) ConsoleCycles(PadaukCore core)
    {
        ArgumentNullException.ThrowIfNull(core);
        var overhead = core.Number == 13 ? Pdk13ConsoleOverheadCycles : ConsoleOverheadCycles;
        return (overhead, overhead + 3, overhead + 3 * 255 + 2);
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
    /// first, and IHRCR's address, 0x0b (the same on every Padauk chip, the PMS150C's and the PFS173's too: free-pdk's
    /// pms150c.h, pfs173.h). The words are the PDK14's; <see cref="ClockHeader"/> writes their low bytes as
    /// <c>and a, #k</c>, which SDCC's assembler encodes for the target's core (0x1400 | k on the PDK13, 0x5400 | k on the
    /// PDK15), as easypdkprog looks for them (fpdkiccalib.c).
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

    /// <summary>
    /// The address of the I/O register <paramref name="name"/> of <paramref name="target"/>'s chip ("ioRegisters"), in its
    /// core's I/O space (<see cref="PadaukCore.IoSpace"/>: 0x00-0x1f on the PDK13, 0x00-0x3f on the PDK14, 0x00-0x7f on
    /// the PDK15). SDCC's assemblers cut a larger address to the core's width without a word, another register (mov.io
    /// 0x32 on the PDK13 is mov.io 0x12, PAPH), so a larger one is an error here.
    /// </summary>
    /// <exception cref="ChipSharpException">The chip's file has no such register, or not as an I/O address of its core.</exception>
    public static int IoRegister(TargetDescription target, string name)
    {
        ArgumentNullException.ThrowIfNull(target);
        var key = $"ioRegisters.{name}";
        return target.Setting(key) is { } text
            ? IoAddress(target, key, text)
            : throw new ChipSharpException($"Target '{target.Name}': the Padauk runtime needs \"{key}\" of its chip's file.");
    }

    /// <summary>The I/O address in setting <paramref name="key"/>, held to the core's I/O space (<see cref="IoRegister"/>).</summary>
    private static int IoAddress(TargetDescription target, string key, string text)
    {
        var core = Core(target);
        return Bounded(target, key, text, core.IoSpace - 1, $"an I/O address of the PDK{core.Number} core");
    }

    /// <summary>
    /// The entries of the object setting <paramref name="key"/> (a dotted path: "padauk.pwmOutputs"), in its order, but
    /// those set to null (a board's way to take one away).
    /// </summary>
    private static List<KeyValuePair<string, JsonNode>> Entries(TargetDescription target, string key)
    {
        JsonNode? node = target.Settings;
        foreach (var part in key.Split('.'))
        {
            node = node is JsonObject parent ? parent[part] : null;
        }

        return node is JsonObject entries
            ? [.. entries.Where(entry => entry.Value is not null).Select(entry => KeyValuePair.Create(entry.Key, entry.Value!))]
            : [];
    }

    /// <summary>A setting's number, "0x..." (or decimal), from 0 to <paramref name="most"/>.</summary>
    private static int Address(TargetDescription target, string key, string text, int most) =>
        Parse(text) is { } value && value <= most
            ? value
            : throw new ChipSharpException($"Target '{target.Name}': \"{key}\" is \"{text}\"; it must be a number from 0 " +
                $"to 0x{most:x}, e.g. \"0x{most:x}\".");

    /// <summary>
    /// A setting's address, "0x..." (or decimal), from 0 to <paramref name="most"/>, the largest the core's instruction
    /// takes: a larger one is an error that says what SDCC's assembler would make of it (<paramref name="what"/>: "an I/O
    /// address of the PDK13 core").
    /// </summary>
    private static int Bounded(TargetDescription target, string key, string text, int most, string what)
    {
        var value = Parse(text);
        if (value is { } address && address > most)
        {
            throw new ChipSharpException(FormattableString.Invariant(
                $"Target '{target.Name}': \"{key}\" is \"{text}\"; it must be {what}, from 0 to 0x{most:x}: SDCC's ") +
                FormattableString.Invariant($"assembler would cut 0x{address:x} to 0x{address & most:x}, another one, ") +
                "with no error.");
        }

        return Address(target, key, text, most);
    }

    /// <summary>A setting's number, "0x..." or decimal; null when it is neither.</summary>
    private static int? Parse(string text) =>
        (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? int.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value)
            : int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value)) && value >= 0
            ? value
            : null;

    /// <summary>A PWM output of "padauk.pwmOutputs": "tm2.2" (TM2's output 2), "tm3.1" (TM3's output 1).</summary>
    [GeneratedRegex(@"^tm([23])\.([1-3])$")]
    private static partial Regex PwmOutput();

    /// <summary>An I/O register of a chip's SDCC header: <c>__sfr __at(0x1c) TM2C;</c>.</summary>
    [GeneratedRegex(@"__sfr __at\(0x([0-9a-fA-F]+)\) (\w+);")]
    private static partial Regex SfrAt();

    private static string Hex(int value) => value.ToString("x2", CultureInfo.InvariantCulture);
}

/// <summary>
/// A Padauk core (<see cref="PadaukRuntime.Core"/>, the architecture's "pdk"): its instruction set's
/// <paramref name="Number"/> (13, 14 or 15: the bits of a word), and how far its instructions reach: the I/O registers
/// (mov.io, set0, set1, t0sn, t1sn), the words of program memory (goto, call) and the bytes of RAM. Free-pdk's
/// instruction sets: https://free-pdk.github.io/instruction-sets/PDK13 (5-bit I/O addresses, 10-bit code addresses,
/// 6-bit RAM addresses), PDK14 (6, 11, 7), PDK15 (7, 12, 8).
/// </summary>
public sealed record PadaukCore(int Number, int IoSpace, int ProgramWords, int RamBytes)
{
    /// <summary>The bits of a byte above the I/O space (0xe0, 0xc0, 0x80): an address with one is past it.</summary>
    public int IoMask => 0x100 - IoSpace;

    /// <summary>The core <paramref name="number"/> as its instruction set has it: PDK13 (32, 1024, 64), PDK14 (64, 2048, 128), PDK15 (128, 4096, 256).</summary>
    /// <exception cref="ArgumentOutOfRangeException">Not 13, 14 or 15.</exception>
    public static PadaukCore Of(int number) => number is >= 13 and <= 15
        ? new PadaukCore(number, 1 << (number - 8), 1 << (number - 3), 1 << (number - 7))
        : throw new ArgumentOutOfRangeException(nameof(number), number, "A Padauk core is 13, 14 or 15.");
}

/// <summary>
/// A Padauk target's console (<see cref="PadaukRuntime.ConsoleOf"/>): its pin by ChipSharp's number, its port's data and
/// control registers (I/O addresses), the pin's bit there; the speed asked for, a bit's cycles of the system clock, the
/// wait's loops and extra cycles that make them (padauk_console.s), and the speed those cycles give.
/// </summary>
public sealed record ConsoleTiming(int Pin, int Data, int Control, int Bit, int Baud, int Cycles, int Loops, int Extra,
    double ActualBaud);
