using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.ArmV6M;
using ChipSharp.Runtime.Avr;

namespace ChipSharp.Runtime.Atmega328p;

/// <summary>
/// The runtime of Microchip ATmega328P programs (target "atmega328p" and its boards, e.g. "uno", the Arduino Uno): the AVR
/// runtime (<see cref="AvrRuntime"/>: reset handler, vector table, math helpers, float in software, failures, the stops)
/// plus what this chip needs, at the board's clock: 16 MHz (a crystal: the Uno, the Nano, atmega328p-bare-16mhz) or 8 MHz
/// (the internal RC oscillator: atmega328p-bare), whose timing <see cref="BoardClock"/> gives the C files:
/// <list type="bullet">
/// <item><see cref="SourceFileName"/>: chip start-up (Timer1, the clock) and the runtime functions programs call:
/// <c>ChipSharp_Runtime_Pin*</c> by the Uno's pin numbers (0-13 are D0-D13, 14-19 are A0-A5; the Nano's A6 and A7, 20
/// and 21, are analog inputs only),
/// <c>ChipSharp_Runtime_Delay*</c>, <c>ChipSharp_Runtime_Clock*</c> (DateTime.Now, Stopwatch: Timer1 counting half
/// microseconds), <c>ChipSharp_Runtime_Register*</c> (one byte at a data address); <c>chipsharp_console_write</c>, where
/// the console output goes, and <c>chipsharp_failure_write</c>, where the AVR runtime's failure messages go: USART0 (D1,
/// 115200 baud).</item>
/// <item><see cref="ConsoleFileName"/>: Console.Write and Console.WriteLine of every type, and
/// <see cref="FloatTextFileName"/>, floats and doubles as text, shared with the other runtimes
/// (src/ChipSharp.Runtime.Shared).</item>
/// <item><see cref="UartFileName"/>: USART0 as ChipSharp.Hardware.Uart's port 0 and the console's input (Console.Read):
/// a receive buffer of 64 bytes, filled by its interrupt.</item>
/// <item><see cref="I2cFileName"/>, <see cref="SpiFileName"/>, <see cref="AdcFileName"/> and <see cref="PwmFileName"/>:
/// ChipSharp.Hardware's I2c (the TWI on A4 and A5), Spi (D13, D11, D12), Adc (A0-A5, and A6 and A7 on a board with the
/// 32-pin package, 0 to 1023 against 5 V, and the temperature sensor) and Pwm (D3, D5, D6 and D11 on Timer0 and Timer2,
/// D9 on Timer1's compare A), with <see cref="FailuresFileName"/>, the messages of their mistakes.</item>
/// <item>The AVR runtime's bit streams (ChipSharp.Hardware.Bitstream: <see cref="AvrRuntime.Bitstream"/>), a loop
/// counted in the clock's cycles on any pin, at 16 MHz with ST and at 8 MHz with OUT for each port.</item>
/// <item><see cref="BoardHeaderFileName"/>, which the runtime writes for the target from its file
/// (<see cref="BoardHeader"/>): the board's analog inputs, its name in the messages, its clock and what the runtime
/// times from it, and the clock prescaler the start-up sets.</item>
/// <item><see cref="InterruptsFileName"/>, with the vector table: the entries of the interrupts the runtime uses (INT0,
/// INT1, PCINT0-2, TIMER1_COMPB, USART_RX, TIMER1_COMPA), which go to the handler the runtime file that uses each put in, if any.</item>
/// <item><see cref="EventsFileName"/>: the pin and timer events of the program's <c>[Interrupt]</c> methods
/// (<c>ChipSharp_Runtime_Pin*Watch</c>, <c>ChipSharp_Runtime_Timer*</c>), which call the methods' entries by the numbers
/// of the target's "interrupts" table.</item>
/// </list>
/// </summary>
public sealed class Atmega328pRuntime : IArchRuntime, ILiveLoaderRuntime, IStorageRuntime, IDeviceModeRuntime
{
    /// <summary>The C file of ChipSharp.Hardware.I2cTarget (the TWI as a target); only a program that uses it has it.</summary>
    public const string I2cTargetFileName = "atmega328p_i2c_target.c";

    /// <summary>The C file of ChipSharp.Hardware.SpiPeripheral (SPI as a peripheral); only a program that uses it has it.</summary>
    public const string SpiPeripheralFileName = "atmega328p_spi_peripheral.c";

    /// <summary>What SpiPeripheral shares with <see cref="EventsFileName"/>, which looks for this file: port B's interrupt.</summary>
    public const string SpiPeripheralHeaderFileName = "atmega328p_spi_peripheral.h";

    /// <summary>I2cTarget's file (<see cref="IDeviceModeRuntime"/>), for a program that uses it.</summary>
    public RuntimeSources I2cTarget(TargetDescription target) => new([Source(I2cTargetFileName)]);

    /// <summary>SpiPeripheral's files (<see cref="IDeviceModeRuntime"/>), for a program that uses it.</summary>
    public RuntimeSources SpiPeripheral(TargetDescription target) =>
        new([Source(SpiPeripheralHeaderFileName), Source(SpiPeripheralFileName)]);

    /// <summary>The live loader's hooks on this chip: the 1 KB EEPROM, two 512-byte slots, the program copied to RAM.</summary>
    public const string LiveHooksFileName = "atmega328p_live.c";

    /// <inheritdoc />
    public string LiveStore =>
        "EEPROM: two 512-byte slots in the 1 KB EEPROM, the program copied to RAM to run (an AVR writes its flash only from " +
        "the boot loader's section, and the Uno's optiboot 4.4 has no entry for that)";

    /// <summary>The live loader (<see cref="ILiveLoaderRuntime"/>): chipsharp_live.c and .h, and <see cref="LiveHooksFileName"/>.</summary>
    public RuntimeSources LiveLoader(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources([Source("chipsharp_live.h"), Source("chipsharp_live.c"), Source(LiveHooksFileName)]);
    }

    /// <summary>The C file with the chip's start-up and runtime functions.</summary>
    public const string SourceFileName = "atmega328p_runtime.c";

    /// <summary>The C file with Console.Write and Console.WriteLine, which write through <see cref="SourceFileName"/>.</summary>
    public const string ConsoleFileName = "chipsharp_console.c";

    /// <summary>The C file that writes floats and doubles as .NET does, for Console.Write and Console.WriteLine.</summary>
    public const string FloatTextFileName = "chipsharp_float_text.c";

    /// <summary>The C file with USART0 as a serial port (Uart) and the console's input (Console.Read).</summary>
    public const string UartFileName = "atmega328p_uart.c";

    /// <summary>The C file with the I2C bus (the TWI) as ChipSharp.Hardware.I2c's bus 0.</summary>
    public const string I2cFileName = "atmega328p_i2c.c";

    /// <summary>The C file with the SPI controller as ChipSharp.Hardware.Spi's bus 0.</summary>
    public const string SpiFileName = "atmega328p_spi.c";

    /// <summary>The C file with the analog inputs (Adc): the board's (A0-A5, the Nano's A6 and A7 too) and the temperature sensor.</summary>
    public const string AdcFileName = "atmega328p_adc.c";

    /// <summary>The C file with the PWM outputs (Pwm): D3, D5, D6, D9 and D11.</summary>
    public const string PwmFileName = "atmega328p_pwm.c";

    /// <summary>The C file with the messages the peripherals' functions stop a program with.</summary>
    public const string FailuresFileName = "atmega328p_failures.c";

    /// <summary>The assembly file with the entries of the interrupts the runtime uses.</summary>
    public const string InterruptsFileName = "atmega328p_interrupts.S";

    /// <summary>The C file with the pin and timer events of <c>[Interrupt]</c> methods.</summary>
    public const string EventsFileName = "atmega328p_events.c";

    /// <summary>
    /// The header the runtime writes for the target (<see cref="BoardHeader"/>): the board's analog inputs and its name,
    /// for Adc and the messages of the peripherals' mistakes; its clock (<see cref="BoardClock"/>).
    /// </summary>
    public const string BoardHeaderFileName = "atmega328p_board.h";

    /// <summary>
    /// The internal RC oscillator's frequency, which "clock.divider" divides (the ATmega328/P datasheet,
    /// Atmel-42735B-ATmega328/P_Datasheet_Complete-11/2016, 13.6: "8.0MHz").
    /// </summary>
    public const int RcHertz = 8_000_000;

    /// <summary>The first analog input's pin, A0: the ADC's input n is pin 14 + n.</summary>
    public const int FirstAnalogPin = 14;

    /// <summary>The ADC's pin inputs, ADC0 to ADC7: ADC6 and ADC7 only in the 32-pin packages (the Nano's TQFP).</summary>
    public const int AdcInputs = 8;

    /// <summary>A4 and A5, the I2C bus's SDA and SCL (the TWI's), which are no analog inputs while the bus is open.</summary>
    private const int I2cSda = 18, I2cScl = 19;

    private readonly AvrRuntime _avr = new();

    public string Name => "atmega328p";

    /// <summary>
    /// The storage area's files (<see cref="IStorageRuntime"/>), for a program that uses ChipSharp.Hardware.Storage: the
    /// ATmega328P's 1024-byte data EEPROM (EECR at 0x3F), through avr_storage.c.
    /// </summary>
    public RuntimeSources Storage(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return AvrRuntime.Storage("ATmega328P", eecr: 0x3F, size: 1024);
    }

    /// <summary>
    /// The AVR start-up and helpers, the chip's own start-up and runtime functions, the console output, the serial port
    /// and console input, the buses, analog inputs and PWM outputs (which the linker leaves out of a program that does
    /// not use them).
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
            Source(UartFileName),
            Source(I2cFileName),
            Source(SpiFileName),
            Source(AdcFileName),
            Source(PwmFileName),
            Source(FailuresFileName),
            .. AvrRuntime.Bitstream(target, "ATmega328P", BoardClock.Of(target).Hertz, BitstreamPorts, PinCount).Files,
        ]);
    }

    /// <summary>
    /// The ports of the bit streams' loops (Bitstream, the AVR runtime's avr_bitstream.c): each one's PINx data address,
    /// ports B, C and D (the datasheet's register summary: PINB 0x23, PINC 0x26, PIND 0x29).
    /// </summary>
    public static IReadOnlyList<int> BitstreamPorts { get; } = [0x23, 0x26, 0x29];

    /// <summary>The pin numbers the runtime knows, 0 to 19 (D0-D13, A0-A5): atmega328p_runtime.c's PIN_COUNT.</summary>
    public const int PinCount = 20;

    /// <summary>
    /// The AVR vector table, the entries of the interrupts the runtime uses (<see cref="InterruptsFileName"/>) and the
    /// events of <c>[Interrupt]</c> methods (<see cref="EventsFileName"/>); the clock's overflow interrupt is in
    /// <see cref="SourceFileName"/>.
    /// </summary>
    public RuntimeSources InterruptEntry(TargetDescription target) =>
        new([.. _avr.InterruptEntry(target).Files, Source(InterruptsFileName), Source(EventsFileName)]);

    public RuntimeSources Atomics(TargetDescription target) => _avr.Atomics(target);

    /// <summary>
    /// How many analog inputs <paramref name="target"/>'s board has: its "pinFunctions.adc", which must be A0 and the
    /// pins after it, pins 14 to 19 (A0 to A5, every package's) or more, up to 21 (A7: the 32-pin packages' ADC6 and
    /// ADC7, the Nano's), as the ADC reads pin 14 + n on its input n.
    /// </summary>
    /// <exception cref="ChipSharpException">The target's analog inputs are not pins the runtime reads so.</exception>
    public static int AnalogInputs(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var pins = target.Settings["pinFunctions"]?["adc"] is JsonArray list
            && list.All(pin => pin is JsonValue value && value.TryGetValue(out int _))
            ? list.Select(pin => pin!.GetValue<int>()).ToList()
            : null;
        return pins is { Count: > 0 and <= AdcInputs } && pins.Select((pin, i) => pin == FirstAnalogPin + i).All(same => same)
            ? pins.Count
            : throw new ChipSharpException($"Target '{target.Name}': the atmega328p runtime reads the analog inputs " +
                $"A0 to A{AdcInputs - 1} as pins {FirstAnalogPin} to {FirstAnalogPin + AdcInputs - 1}, the ADC's inputs 0 to " +
                $"{AdcInputs - 1}: \"pinFunctions.adc\" must be pins {FirstAnalogPin}, {FirstAnalogPin + 1}, ... in order, " +
                $"e.g. [14, 15, 16, 17, 18, 19] (the Uno's A0 to A5), not " +
                $"{target.Settings["pinFunctions"]?["adc"]?.ToJsonString() ?? "none"}.");
    }

    /// <summary>
    /// The clock the runtime times <paramref name="target"/> by: its "clockHz", 16 MHz (also when it gives none, as the
    /// chip's own target) or 8 MHz, and what the C files
    /// take from it (the ATmega328/P datasheet, Atmel-42735B). Timer1 counts the clock / 8, a count every 8 cycles either
    /// way: 2^CountShift counts a microsecond (2 at 16 MHz, 1 at 8). The clock is 16 MHz >> ClockShift, for the buses'
    /// and the PWM outputs' dividers and the messages that name them. USART0's 115200 baud is UBRR0 16 (117647 baud, 2.1%
    /// fast) at 16 MHz, 8 (111111 baud, 3.5% slow) at 8 MHz, with U2X0 (Table 24-6). The ADC's clock / 128 at 16 MHz,
    /// / 64 at 8: 125 kHz. And the clock prescaler the start-up sets (CLKPR's CLKPS, 13.12.2), for a board whose
    /// "clock" is the internal RC oscillator divided by its "divider" ("clock": { "source": "rc", "divider": 1 }: a new
    /// chip's CKDIV8, a division by 8, undone); null for a board that leaves CLKPR as the fuses set it (no "clock", or
    /// "clock": { "source": "crystal" }: the crystal's, with CKDIV8 unprogrammed).
    /// </summary>
    /// <exception cref="ChipSharpException">A clock the runtime does not time, or a "clock" it does not know.</exception>
    public sealed record BoardClock(long Hertz, int CountShift, int ClockShift, int UsartDivisor, int AdcPrescaler,
        int? StartPrescaler)
    {
        /// <summary>The clock of <paramref name="target"/>.</summary>
        public static BoardClock Of(TargetDescription target)
        {
            ArgumentNullException.ThrowIfNull(target);
            // a target that gives no clock (the chip's own, atmega328p) is timed as the Uno, at 16 MHz
            var text = target.Setting("clockHz");
            var clock = text is null ? 16_000_000
                : long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var hertz) ? hertz : -1;
            int? start = null;
            if (target.Setting("clock.source") is "crystal" or null && target.Setting("clock.divider") is null)
            {
                // the fuses' clock, as it is: no prescaler to set
            }
            else if (target.Setting("clock.divider") is not { } dividerText)
            {
                throw new ChipSharpException($"Target '{target.Name}': \"clock.source\" is \"{target.Setting("clock.source")}\"; " +
                    "the atmega328p runtime knows \"crystal\" (the fuses' clock, as the Uno's) and \"rc\" with a divider " +
                    "(\"clock\": { \"source\": \"rc\", \"divider\": 1 }).");
            }
            else
            {
                if (target.Setting("clock.source") != "rc"
                    || !int.TryParse(dividerText, NumberStyles.None, CultureInfo.InvariantCulture, out var divider)
                    || divider is < 1 or > 256 || !BitOperations.IsPow2(divider))
                {
                    throw new ChipSharpException($"Target '{target.Name}': the atmega328p runtime sets the clock prescaler " +
                        "for the internal RC oscillator divided by 1, 2, 4, ... or 256 (\"clock\": { \"source\": \"rc\", " +
                        $"\"divider\": 1 }}), not \"clock.source\" \"{target.Setting("clock.source")}\" and \"clock.divider\" " +
                        $"\"{dividerText}\".");
                }

                if (clock != RcHertz / divider)
                {
                    throw new ChipSharpException($"Target '{target.Name}': its \"clockHz\" is \"{text}\", but the internal " +
                        $"RC oscillator / {divider} is {RcHertz / divider} Hz.");
                }

                start = BitOperations.Log2((uint)divider);
            }

            return clock switch
            {
                16_000_000 => new BoardClock(clock, 1, 0, 16, 7, start),
                8_000_000 => new BoardClock(clock, 0, 1, 8, 6, start),
                _ => throw new ChipSharpException($"Target '{target.Name}': the atmega328p runtime runs the chip at 16 MHz " +
                    "(a crystal, \"clockHz\": 16000000) or 8 MHz (the internal RC oscillator, \"clockHz\": 8000000), not " +
                    $"\"clockHz\" {text ?? "none"}."),
            };
        }
    }

    /// <summary>
    /// <see cref="BoardHeaderFileName"/> for <paramref name="target"/>: its analog inputs (<see cref="AnalogInputs"/>),
    /// how the messages name them ("pins 14 to 19 (A0 to A5)", by the target's "pinNames"), and the board's name
    /// ("boardName": "the Arduino Uno"; a target without one is named by its own name, "the target 'atmega328p'"); its
    /// clock and the clock prescaler the start-up sets (<see cref="BoardClock"/>), for C.
    /// </summary>
    /// <exception cref="ChipSharpException">The target's analog inputs or clock are not ones the runtime has.</exception>
    public static string BoardHeader(TargetDescription target)
    {
        var inputs = AnalogInputs(target);
        var clock = BoardClock.Of(target);
        var last = FirstAnalogPin + inputs - 1;
        var names = target.Settings["pinNames"] as JsonArray;
        string Name(int pin, string otherwise) =>
            names is not null && pin < names.Count && names[pin] is JsonValue value && value.TryGetValue(out string? name)
                && name.Length > 0 ? name : otherwise;
        string AnalogName(int pin) => Name(pin, $"A{pin - FirstAnalogPin}");
        var analog = inputs == 1
            ? $"pin {FirstAnalogPin} ({AnalogName(FirstAnalogPin)})"
            : $"pins {FirstAnalogPin} to {last} ({AnalogName(FirstAnalogPin)} to {AnalogName(last)})";

        // the analog inputs but A4 and A5, the I2C bus's while it is open: a run of three or more as one
        var free = Enumerable.Range(FirstAnalogPin, inputs).Where(pin => pin is not (I2cSda or I2cScl)).ToList();
        var parts = new List<string>();
        for (var i = 0; i < free.Count;)
        {
            var end = i;
            while (end + 1 < free.Count && free[end + 1] == free[end] + 1)
            {
                end++;
            }

            parts.AddRange(end - i >= 2
                ? [$"{AnalogName(free[i])} to {AnalogName(free[end])}"]
                : free.Skip(i).Take(end - i + 1).Select(AnalogName));
            i = end + 1;
        }

        var besideI2c = parts.Count switch
        {
            0 => "another pin",
            1 => parts[0],
            _ => $"{string.Join(", ", parts.Take(parts.Count - 1))} or {parts[^1]}",
        };
        var board = target.Setting("boardName") is { Length: > 0 } boardName
            ? "the " + boardName
            : $"the target '{target.Name}'";
        string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
        var text = new StringBuilder()
            .Append("// atmega328p board: written by the atmega328p runtime for target '").Append(target.Name)
            .Append("', from its \"pinFunctions.adc\", \"pinNames\", \"boardName\", \"clockHz\" and \"clock\".\n\n")
            .Append("#ifndef ATMEGA328P_BOARD_H\n#define ATMEGA328P_BOARD_H\n\n")
            .Append("// the board's analog inputs: pins ").Append(FirstAnalogPin).Append(" to ").Append(last)
            .Append(", the ADC's inputs 0 to ").Append(inputs - 1).Append('\n')
            .Append("#define ATMEGA328P_ANALOG_INPUTS ").Append(inputs).Append("u\n")
            .Append("// how the messages name them\n")
            .Append("#define ATMEGA328P_ANALOG_PINS ").Append(CString(analog)).Append('\n')
            .Append("// those that are not the I2C bus's (A4 and A5)\n")
            .Append("#define ATMEGA328P_ANALOG_BESIDE_I2C ").Append(CString(besideI2c)).Append('\n')
            .Append("// the board, as the messages name it: \"on the Arduino Uno it is pin 1 (D1)\"\n")
            .Append("#define ATMEGA328P_BOARD ").Append(CString(board)).Append("\n\n")
            .Append("// the clock, in hertz: 16 MHz >> CLOCK_SHIFT\n")
            .Append("#define ATMEGA328P_CLOCK_HZ ").Append(Number(clock.Hertz)).Append("ul\n")
            .Append("#define ATMEGA328P_CLOCK_SHIFT ").Append(Number(clock.ClockShift)).Append('\n')
            .Append("// Timer1 counts the clock / 8: 2^COUNT_SHIFT counts a microsecond\n")
            .Append("#define ATMEGA328P_COUNT_SHIFT ").Append(Number(clock.CountShift)).Append('\n')
            .Append("// UBRR0 for 115200 baud, with U2X0: the clock / (8 * (UBRR0 + 1))\n")
            .Append("#define ATMEGA328P_UBRR_115200 ").Append(Number(clock.UsartDivisor)).Append("u\n")
            .Append("// the ADC's clock: the clock / 2^ADPS, 125 kHz\n")
            .Append("#define ATMEGA328P_ADC_PRESCALER ").Append(Number(clock.AdcPrescaler)).Append("u\n");
        if (clock.StartPrescaler is { } prescaler)
        {
            text.Append("// the clock prescaler the start-up sets (CLKPR's CLKPS): the internal RC oscillator / ")
                .Append(Number(1L << prescaler)).Append('\n')
                .Append("#define ATMEGA328P_CLKPS ").Append(Number(prescaler)).Append("u\n");
        }

        return text.Append("\n#endif\n").ToString();
    }

    /// <summary><paramref name="text"/> as a C string literal: its quotes and backslashes escaped, any other character as it is.</summary>
    private static string CString(string text) =>
        "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    /// <summary>One of this runtime's files by name, e.g. <see cref="UartFileName"/>.</summary>
    public static GeneratedFile Source(string fileName) =>
        new(fileName, EmbeddedText.Read(typeof(Atmega328pRuntime), fileName));
}
