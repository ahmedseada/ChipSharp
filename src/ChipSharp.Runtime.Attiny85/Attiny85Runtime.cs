using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.ArmV6M;
using ChipSharp.Runtime.Avr;

namespace ChipSharp.Runtime.Attiny85;

/// <summary>
/// The runtime of Microchip ATtiny85 programs (target "attiny85", the chip on its own at 8 MHz, and its boards, e.g.
/// "digispark" at 16.5 MHz): the AVR runtime (<see cref="AvrRuntime"/>: reset handler, vector table, math helpers, float
/// in software, failures, the stops; on this chip's avr25 core, with no MUL and no JMP or CALL) plus what this chip needs,
/// at the board's clock. Not yet tried on a real chip.
/// <list type="bullet">
/// <item><see cref="SourceFileName"/>: chip start-up (the clock prescaler, the watchdog off, Timer0) and the runtime
/// functions programs call: pins PB0-PB4 (0-4), delays, the clock (Timer0), registers, and the console, 8N1 sent bit by
/// bit on the board's "consoleTx" pin, which the failure messages take too.</item>
/// <item><see cref="ConsoleFileName"/> and <see cref="FloatTextFileName"/>, shared with the other runtimes.</item>
/// <item><see cref="UsiFileName"/>: the USI as ChipSharp.Hardware.I2c's bus 0 (two-wire mode: SDA PB0, SCL PB2) and
/// Spi's bus 0 (three-wire mode: USCK PB2, DO PB1, DI PB0), one at a time.</item>
/// <item><see cref="AdcFileName"/> and <see cref="PwmFileName"/>: the analog inputs (PB2, PB3, PB4 and the temperature
/// sensor) and the PWM outputs (PB1, PB4: Timer1's OC1A and OC1B), with <see cref="FailuresFileName"/>, the messages of
/// their mistakes.</item>
/// <item><see cref="BoardHeaderFileName"/>, which the runtime writes for the target (<see cref="BoardHeader"/>): the
/// board's name, clock, console pin and speed, analog inputs and PWM pins, and the timing the clock makes of them.</item>
/// <item><see cref="InterruptsFileName"/> and <see cref="EventsFileName"/>: the interrupts of the events of
/// <c>[Interrupt]</c> methods (INT0, PCINT0, Timer0's compare A).</item>
/// <item>The AVR runtime's bit streams (ChipSharp.Hardware.Bitstream: <see cref="AvrRuntime.Bitstream"/>), a loop
/// counted in the clock's cycles that writes port B with OUT, on any of PB0-PB4 (the console's pin too, as Pin's
/// functions: a program that writes to the console as well sends both on it).</item>
/// </list>
/// No UART and no console input (the target's "uart" 0, "consoleInput" false: chipsharp check refuses Uart and
/// Console.Read). Native only: no live loader (<c>ILiveLoaderRuntime</c>) and no interpreter's VM settings in the chip's
/// file.
/// </summary>
public sealed class Attiny85Runtime : IArchRuntime, IStorageRuntime
{
    /// <summary>The C file with the chip's start-up, runtime functions and the console.</summary>
    public const string SourceFileName = "attiny85_runtime.c";

    /// <summary>The C file with Console.Write and Console.WriteLine, which write through <see cref="SourceFileName"/>.</summary>
    public const string ConsoleFileName = "chipsharp_console.c";

    /// <summary>The C file that writes floats and doubles as .NET does, for Console.Write and Console.WriteLine.</summary>
    public const string FloatTextFileName = "chipsharp_float_text.c";

    /// <summary>The C file with the USI as the I2C bus 0 and the SPI bus 0.</summary>
    public const string UsiFileName = "attiny85_usi.c";

    /// <summary>The C file with the analog inputs (Adc).</summary>
    public const string AdcFileName = "attiny85_adc.c";

    /// <summary>The C file with the PWM outputs (Pwm).</summary>
    public const string PwmFileName = "attiny85_pwm.c";

    /// <summary>The C file with the messages the peripherals' functions stop a program with.</summary>
    public const string FailuresFileName = "attiny85_failures.c";

    /// <summary>The assembly file with the entries of the interrupts the runtime's events use.</summary>
    public const string InterruptsFileName = "attiny85_interrupts.S";

    /// <summary>The C file with the pin and timer events of <c>[Interrupt]</c> methods.</summary>
    public const string EventsFileName = "attiny85_events.c";

    /// <summary>The header the runtime writes for the target (<see cref="BoardHeader"/>).</summary>
    public const string BoardHeaderFileName = "attiny85_board.h";

    /// <summary>The pins with an analog input and their ADC channel (MUX3:0, datasheet Table 17-4): PB2 ADC1, PB3 ADC3, PB4 ADC2.</summary>
    public static IReadOnlyDictionary<int, int> AnalogChannels { get; } = new Dictionary<int, int> { [2] = 1, [3] = 3, [4] = 2 };

    /// <summary>The pins with a PWM output the runtime makes: PB1 and PB4, Timer1's OC1A and OC1B.</summary>
    public static IReadOnlyList<int> PwmPins { get; } = [1, 4];

    /// <summary>The pins a program uses, PB0-PB4 (PB5 is the reset).</summary>
    public const int PinCount = 5;

    /// <summary>Timer0's prescalers (CS02:0 1 to 5), the clock's: the runtime takes 64, or more for a slow console.</summary>
    private static readonly int[] Timer0Prescalers = [1, 8, 64, 256, 1024];

    private readonly AvrRuntime _avr = new();

    public string Name => "attiny85";

    /// <summary>
    /// The storage area's files (<see cref="IStorageRuntime"/>), for a program that uses ChipSharp.Hardware.Storage: the
    /// ATtiny85's 512-byte data EEPROM (EECR at 0x3C), through avr_storage.c.
    /// </summary>
    public RuntimeSources Storage(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return AvrRuntime.Storage("ATtiny85", eecr: 0x3C, size: 512);
    }

    /// <summary>
    /// The AVR start-up and helpers, the chip's own start-up and runtime functions, the console output, the buses, analog
    /// inputs and PWM outputs (which the linker leaves out of a program that does not use them).
    /// </summary>
    public RuntimeSources Startup(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources(
        [
            .. _avr.Startup(target).Files,
            new GeneratedFile(BoardHeaderFileName, BoardHeader(target)),
            Source(SourceFileName),
            Source(ConsoleFileName),
            Source(FloatTextFileName),
            Source(UsiFileName),
            Source(AdcFileName),
            Source(PwmFileName),
            Source(FailuresFileName),
            .. AvrRuntime.Bitstream(target, "ATtiny85", BoardTiming.Of(target).ClockHz, BitstreamPorts, PinCount,
                pinMask: "chipsharp_pin_mask").Files,
        ]);
    }

    /// <summary>
    /// The port of the bit streams' loops (Bitstream, the AVR runtime's avr_bitstream.c): port B, its PINB data address
    /// 0x36 (DS 22, the register summary).
    /// </summary>
    public static IReadOnlyList<int> BitstreamPorts { get; } = [0x36];

    /// <summary>
    /// The AVR vector table (15 entries on this chip), the entries of the interrupts the events use
    /// (<see cref="InterruptsFileName"/>) and the events (<see cref="EventsFileName"/>); the clock's overflow is a C handler
    /// in <see cref="SourceFileName"/>.
    /// </summary>
    public RuntimeSources InterruptEntry(TargetDescription target) =>
        new([.. _avr.InterruptEntry(target).Files, Source(InterruptsFileName), Source(EventsFileName)]);

    public RuntimeSources Atomics(TargetDescription target) => _avr.Atomics(target);

    /// <summary>
    /// <see cref="BoardHeaderFileName"/> for <paramref name="target"/>: the board's name ("boardName"), its clock
    /// ("clockHz") and what the runtime times from it (<see cref="BoardTiming"/>), the console's pin and speed
    /// ("consoleTx"), its analog inputs ("pinFunctions.adc") and PWM pins ("pinFunctions.pwm"), each as a mask of pins and
    /// as the messages name them (by "pinNames").
    /// </summary>
    /// <exception cref="ChipSharpException">A clock, console, analog input or PWM pin the runtime cannot have.</exception>
    public static string BoardHeader(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var timing = BoardTiming.Of(target);
        var analog = PinList(target, "adc", AnalogChannels.Keys, "analog input");
        var pwm = PinList(target, "pwm", PwmPins, "PWM output");
        var board = target.Setting("boardName") is { Length: > 0 } boardName
            ? "the " + boardName
            : $"the target '{target.Name}'";
        string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
        return new StringBuilder()
            .Append("// attiny85 board: written by the attiny85 runtime for target '").Append(target.Name)
            .Append("', from its \"boardName\", \"clockHz\", \"consoleTx\", \"pinFunctions.adc\", \"pinFunctions.pwm\" and ")
            .Append("\"pinNames\".\n\n")
            .Append("#ifndef ATTINY85_BOARD_H\n#define ATTINY85_BOARD_H\n\n")
            .Append("// the board, as the messages name it: \"on the Digispark it is pin 0 (P0)\"\n")
            .Append("#define ATTINY85_BOARD ").Append(CString(board)).Append('\n')
            .Append("// the clock, in hertz\n")
            .Append("#define ATTINY85_CLOCK_HZ ").Append(Number(timing.ClockHz)).Append("ul\n\n")
            .Append("// the console: 8N1 on this pin of port B at this speed, each bit ").Append(Number(timing.CyclesPerBit))
            .Append(" cycles (").Append(timing.ConsoleBaudText).Append("): a delay loop of 4 cycles\n")
            .Append("// a count, and this many cycles more (attiny85_runtime.c: 9 + 4 * DELAY + EXTRA)\n")
            .Append("#define ATTINY85_CONSOLE_PIN ").Append(Number(timing.ConsolePin)).Append('\n')
            .Append("#define ATTINY85_CONSOLE_PIN_NAME ").Append(CString(Names(target, [timing.ConsolePin]))).Append('\n')
            .Append("#define ATTINY85_CONSOLE_BAUD ").Append(Number(timing.ConsoleBaud)).Append("ul\n")
            .Append("#define ATTINY85_CONSOLE_DELAY ").Append(Number(timing.ConsoleDelay)).Append('\n')
            .Append("#define ATTINY85_CONSOLE_EXTRA ").Append(Number(timing.ConsoleExtra)).Append("\n\n")
            .Append("// Timer0, the clock: counts the clock / ").Append(Number(timing.Timer0Prescaler))
            .Append(" (CS02:0), a count every 2^COUNT_SHIFT / COUNT_DIVIDER microseconds; a round\n")
            .Append("// of 256 counts is ROUND_US + ROUND_PARTS / COUNT_DIVIDER microseconds\n")
            .Append("#define ATTINY85_TIMER0_CLOCK ").Append(Number(timing.Timer0ClockSelect)).Append('\n')
            .Append("#define ATTINY85_COUNT_SHIFT ").Append(Number(timing.CountShift)).Append('\n')
            .Append("#define ATTINY85_COUNT_DIVIDER ").Append(Number(timing.CountDivider)).Append("u\n")
            .Append("#define ATTINY85_ROUND_US ").Append(Number(timing.RoundMicroseconds)).Append("ul\n")
            .Append("#define ATTINY85_ROUND_PARTS ").Append(Number(timing.RoundParts)).Append("u\n")
            .Append(TimesDivider(timing.CountDivider))
            .Append("// the cycles of a microsecond, rounded up: a short delay's loop takes this many a turn\n")
            .Append("#define ATTINY85_CYCLES_PER_US ").Append(Number(timing.CyclesPerMicrosecond)).Append('\n')
            .Append("// the ADC's clock: the clock / 2^ADPS, 50 to 200 kHz\n")
            .Append("#define ATTINY85_ADC_PRESCALER ").Append(Number(timing.AdcPrescaler)).Append("u\n\n")
            .Append("// the board's analog inputs, a bit each by pin number, and how the messages name them\n")
            .Append("#define ATTINY85_ANALOG_MASK ").Append(Mask(analog)).Append('\n')
            .Append("#define ATTINY85_ANALOG_PINS ").Append(CString(Names(target, analog))).Append('\n')
            .Append("// the board's PWM pins, the same way\n")
            .Append("#define ATTINY85_PWM_MASK ").Append(Mask(pwm)).Append('\n')
            .Append("#define ATTINY85_PWM_PINS ").Append(CString(Names(target, pwm))).Append("\n\n")
            .Append("#endif\n")
            .ToString();
    }

    /// <summary>
    /// ATTINY85_OPAQUE and attiny85_times_divider(x), x times <paramref name="divider"/> as shifts and adds, each shifted
    /// term through memory the optimizer cannot see into: it would make them a multiplication again, a call of __mulsi3
    /// on the avr25 core, which has no MUL, hundreds of cycles long.
    /// </summary>
    private static string TimesDivider(long divider)
    {
        var text = new StringBuilder()
            .Append("// x unchanged, through memory the optimizer cannot see into: it would make shifts and adds a ")
            .Append("multiplication\n// again, a call of __mulsi3 on the avr25 core, which has no MUL\n")
            .Append("#define ATTINY85_OPAQUE(x) __asm__ volatile(\"\" : : \"r\"(&(x)) : \"memory\")\n")
            .Append("// x * ATTINY85_COUNT_DIVIDER by shifts and adds\n")
            .Append("static inline unsigned long attiny85_times_divider(unsigned long x)\n{\n")
            .Append("    unsigned long sum = 0;\n    unsigned long term;\n");
        foreach (var bit in Enumerable.Range(0, 8).Where(bit => (divider >> bit & 1) != 0))
        {
            text.Append("    term = x << ").Append(bit.ToString(CultureInfo.InvariantCulture))
                .Append(";\n    ATTINY85_OPAQUE(term);\n    sum += term;\n");
        }

        return text.Append("    return sum;\n}\n").ToString();
    }

    /// <summary>The target's pins for a peripheral ("pinFunctions.adc", ...), each one the runtime has.</summary>
    private static List<int> PinList(TargetDescription target, string key, IEnumerable<int> possible, string what)
    {
        var allowed = possible.ToHashSet();
        var pins = target.Settings["pinFunctions"]?[key] is JsonArray list
            && list.All(pin => pin is JsonValue value && value.TryGetValue(out int _))
            ? list.Select(pin => pin!.GetValue<int>()).ToList()
            : [];
        var wrong = pins.Where(pin => !allowed.Contains(pin)).ToList();
        return wrong.Count == 0
            ? [.. pins.Distinct().Order()]
            : throw new ChipSharpException($"Target '{target.Name}': the attiny85 runtime has no {what} on " +
                $"{string.Join(", ", wrong)} (\"pinFunctions.{key}\"): its {what}s are pins " +
                $"{string.Join(", ", allowed.Order())}.");
    }

    /// <summary>The pins as a C mask, a bit each: "0x1cu".</summary>
    private static string Mask(IEnumerable<int> pins) =>
        "0x" + pins.Aggregate(0u, (mask, pin) => mask | 1u << pin).ToString("x2", CultureInfo.InvariantCulture) + "u";

    /// <summary>
    /// The pins as the messages name them, by the target's "pinNames", a run of three or more as one, "and" before the
    /// last: "pins 2 to 4 (PB2 to PB4)", "pins 1 (P1) and 4 (P4)", "pin 3 (PB3)"; "none" for none.
    /// </summary>
    public static string Names(TargetDescription target, IReadOnlyList<int> pins)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(pins);
        var names = target.Settings["pinNames"] as JsonArray;
        string Name(int pin) =>
            names is not null && pin < names.Count && names[pin] is JsonValue value && value.TryGetValue(out string? name)
                && name.Length > 0 ? name : $"PB{pin}";
        string Number(int pin) => pin.ToString(CultureInfo.InvariantCulture);
        var parts = new List<string>();
        for (var i = 0; i < pins.Count;)
        {
            var end = i;
            while (end + 1 < pins.Count && pins[end + 1] == pins[end] + 1)
            {
                end++;
            }

            parts.AddRange(end - i >= 2
                ? [$"{Number(pins[i])} to {Number(pins[end])} ({Name(pins[i])} to {Name(pins[end])})"]
                : pins.Skip(i).Take(end - i + 1).Select(pin => $"{Number(pin)} ({Name(pin)})"));
            i = end + 1;
        }

        return parts.Count switch
        {
            0 => "none",
            1 when pins.Count == 1 => "pin " + parts[0],
            1 => "pins " + parts[0],
            _ => $"pins {string.Join(", ", parts.Take(parts.Count - 1))} and {parts[^1]}",
        };
    }

    /// <summary><paramref name="text"/> as a C string literal: its quotes and backslashes escaped.</summary>
    private static string CString(string text) =>
        "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    /// <summary>One of this runtime's files by name, e.g. <see cref="UsiFileName"/>.</summary>
    public static GeneratedFile Source(string fileName) =>
        new(fileName, EmbeddedText.Read(typeof(Attiny85Runtime), fileName));

    /// <summary>
    /// What the runtime times from the board's clock: the console's bits, Timer0's counts and rounds, the short delays'
    /// loop (the cycles of a microsecond, rounded up, at least the loop's 4), the ADC's clock. A clock it cannot time (one whose microsecond is no whole number of a power of two's parts of a count,
    /// as 8, 16 and 16.5 MHz have) or a console speed it cannot make within 2% are refused.
    /// </summary>
    public sealed record BoardTiming(long ClockHz, int ConsolePin, long ConsoleBaud, long CyclesPerBit, long ConsoleDelay,
        long ConsoleExtra, int Timer0Prescaler, int Timer0ClockSelect, int CountShift, long CountDivider,
        long RoundMicroseconds, long RoundParts, int CyclesPerMicrosecond, int AdcPrescaler)
    {
        /// <summary>The baud rate the console really makes, and how far from the one asked for: "115942 baud, 0.6% fast".</summary>
        public string ConsoleBaudText
        {
            get
            {
                var real = (double)ClockHz / CyclesPerBit;
                var off = (real - ConsoleBaud) / ConsoleBaud * 100;
                return string.Create(CultureInfo.InvariantCulture,
                    $"{Math.Round(real)} baud, {Math.Abs(off):0.0}% {(off >= 0 ? "fast" : "slow")}");
            }
        }

        /// <summary>The timing of <paramref name="target"/>, from its "clockHz" and "consoleTx".</summary>
        /// <exception cref="ChipSharpException">A setting missing or out of the runtime's reach.</exception>
        public static BoardTiming Of(TargetDescription target)
        {
            ArgumentNullException.ThrowIfNull(target);
            var clock = Whole(target, "clockHz", "the chip's clock in hertz, e.g. 8000000");
            if (clock is < 1_000_000 or > 20_000_000)
            {
                throw new ChipSharpException($"Target '{target.Name}': \"clockHz\" is {clock}; the ATtiny85 runs at 1 to 20 MHz.");
            }

            var pin = (int)Whole(target, "consoleTx.pin", "the pin of port B the console sends on, e.g. 3");
            if (pin is < 0 or >= PinCount)
            {
                throw new ChipSharpException($"Target '{target.Name}': \"consoleTx.pin\" is {pin}; the console sends on a " +
                    "pin of PB0-PB4 (0 to 4).");
            }

            var baud = Whole(target, "consoleTx.baud", "the console's speed in baud, e.g. 115200");
            var cycles = (long)Math.Round((double)clock / baud, MidpointRounding.AwayFromZero);
            var error = Math.Abs((double)clock / cycles - baud) / baud;
            if (cycles < 13 || cycles > 9 + 4 * 65535L + 3 || error > 0.02)
            {
                throw new ChipSharpException($"Target '{target.Name}': the console cannot send at {baud} baud with a " +
                    $"{clock} Hz clock (a bit would be {cycles} cycles, {error * 100:0.0}% off): give \"consoleTx.baud\" a " +
                    "speed within 2%, e.g. 115200, 57600, 38400, 19200 or 9600.");
            }

            // Timer0's prescaler: 64 (a count of 8 us at 8 MHz), more when a byte of the console, which holds interrupts
            // off, would take more than half a round of Timer0, whose overflow would be missed
            var byteSeconds = 10.0 / baud;
            var prescaler = Timer0Prescalers.Where(p => p >= 64).FirstOrDefault(p => 256.0 * p / clock >= 2 * byteSeconds);
            if (prescaler == 0)
            {
                throw new ChipSharpException($"Target '{target.Name}': the console's {baud} baud is too slow for the " +
                    "clock's Timer0: a byte would take longer than half its round. Give \"consoleTx.baud\" 9600 or more.");
            }

            // a count of Timer0 is prescaler * 10^6 / clock microseconds = 2^shift / divider
            var (countNumerator, countDenominator) = Reduce(prescaler * 1_000_000L, clock);
            if (!BitOperations.IsPow2(countNumerator))
            {
                throw new ChipSharpException($"Target '{target.Name}': the runtime cannot time a {clock} Hz clock: a " +
                    $"microsecond must be a whole number of 1/2^n counts of Timer0 (clock / {prescaler}), as at 1, 8, 16, " +
                    "16.5 and 20 MHz.");
            }

            if (countDenominator > 255)
            {
                throw new ChipSharpException($"Target '{target.Name}': the runtime cannot time a {clock} Hz clock: a " +
                    $"count of Timer0 (clock / {prescaler}) would be 2^n / {countDenominator} microseconds; the runtime takes " +
                    "a divider below 256.");
            }

            var round = 256 * countNumerator;
            var adc = Enumerable.Range(1, 7).First(adps => clock >> adps <= 200_000 || adps == 7);
            return new BoardTiming(clock, pin, baud, cycles, (cycles - 9) / 4, (cycles - 9) % 4, prescaler,
                Array.IndexOf(Timer0Prescalers, prescaler) + 1, BitOperations.Log2((ulong)countNumerator), countDenominator,
                round / countDenominator, round % countDenominator, (int)Math.Max(4, (clock + 999_999) / 1_000_000), adc);
        }

        private static (long Numerator, long Denominator) Reduce(long numerator, long denominator)
        {
            var divisor = (long)BigInteger.GreatestCommonDivisor(numerator, denominator);
            return (numerator / divisor, denominator / divisor);
        }

        private static long Whole(TargetDescription target, string key, string what) =>
            target.Setting(key) is { } text && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
                ? value
                : throw new ChipSharpException($"Target '{target.Name}': \"{key}\" must be {what}, not " +
                    $"{(target.Setting(key) is { } given ? $"'{given}'" : "none")}.");
    }
}
