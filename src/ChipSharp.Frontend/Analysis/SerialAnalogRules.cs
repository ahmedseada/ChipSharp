using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// What a program may use of a target's serial ports, analog inputs and PWM outputs (ChipSharp.Hardware's Uart, Adc and
/// Pwm, and Console.Read and Console.ReadLine), from its target file:
/// <list type="bullet">
/// <item>the capability "pullDown" (true when the chip has pull-down resistors): Pin.Input(pin, Pull.Down) is a problem on a chip without;</item>
/// <item>the capability "pulseIn" (true when the chip's runtime times pulses): Pin.PulseIn is a problem on a target without (the PFS154's, the PC);</item>
/// <item>a PC (no "memory" and no "interrupts": host, host-c, host-vm) has no pins and no registers: Pin.Output, Input,
/// Write, Toggle, Read, Low and Release and Registers.Read and Write are problems there;</item>
/// <item>the capability "uartControl" (true when the chip's runtime has Uart.Close and Uart.DetectBaud): either is a problem on a target with serial ports but without it;</item>
/// <item>the capability "uartLine" (true when the chip's runtime has Uart's line control: Open with a frame format,
/// WaitSent, Sending, SendBreak, BreakReceived and DriverEnable): each is a problem on a target with serial ports but
/// without it; and "uart.formats", the frame formats its UART sends ("8E1" and the like): a frame format of Open's,
/// given as constants, that it does not list is a problem, and so are data bits other than 7 or 8; DriverEnable's pin,
/// as a pin a program uses; DriverEnable on a target whose UART cannot switch the pin ("uartDriverEnable": false, the
/// ESP8266's);</item>
/// <item>the capability "pulseCounter" (how many pins count edges in hardware at once): PulseCounter is a problem on a
/// target without, and a constant pin "pinFunctions.pulseCounter" does not list (Gate's output: "pin"'s);</item>
/// <item>"pinFunctions.bitstream" on a target with a bit stream ("bitstream": true, which <see cref="BitstreamRules"/>
/// checks): a constant pin of Bitstream.Open or Write, or of the constructor of ChipSharp.Components' Ws2812Pin, which
/// gives its pin to Bitstream (<see cref="PartPins"/>), it does not list (the ESP32-CAM's camera's pins, a board's USB
/// pins), where a target lists them;</item>
/// <item>the capabilities "uart" (how many serial ports), "adc" (how many analog inputs), "pwm" (how many PWM
/// outputs) and "consoleInput" (true when the console reads too, Console.KeyAvailable with it): a call of a class the
/// target has none of is a problem, and so is Console.ReadLine, which makes a string, on a target without a heap;
/// Adc.Temperature on a chip without a temperature sensor ("adcTemperature": false, the CH32V003) is one too;</item>
/// <item>"pinFunctions", the pins each can use ("uart1.tx": [4, 8, 20, 24], "adc": [26, 27, 28, 29], "pwm": [...]; and
/// "pin", the pins Pin.Output, Input, Write, Toggle and Read can use on a board that keeps some pins for itself (the
/// ESP32-C5-DevKitC's strapping, flash and USB pins), and "pinEvent", the pins Pin.Watch and its kin can watch on a chip
/// that cannot watch every pin, the PFS154's PA0 and PB0): a pin or a port the program gives as a constant (C# passes it with ldc.i4) that the target does not have for it
/// is a problem, before the program runs. The runtime checks every pin and port when it runs, constant or not.</item>
/// <item>"ports", the chip's ports and the bits of each that are pins (<see cref="ChipPins"/>: the Padauk chips', the
/// STM8S103's): where the target lists no pins for what the program does with a pin ("pinFunctions"), a constant pin its
/// chip does not have is a problem: Pin.Output(8) on the PMS150C, which has no port B.</item>
/// <item>"pwm.frequency" and "uart.baud", the lowest and highest a chip's PWM timers and serial ports make: a constant
/// frequency (Pwm.Output's) or speed (Uart.Open's) outside is a problem.</item>
/// <item>"dac" (how many DAC outputs), "pinFunctions.dac" and "dac.value", the DAC's steps: Dac on a chip without one,
/// a constant pin the target does not have for it, and a constant Dac.Write value outside the steps are problems.</item>
/// <item>"pinEvent.lines", the pins each line of a chip's pin event watches one at a time (the CH32V003's EXTI line n
/// watches pin n of one port: PC3 or PD3), and "pwm.timers", the pins each PWM timer drives at one frequency (its TIM1
/// and TIM2): two pins of one line both watched, or two pins of one timer at different frequencies, all constants, are
/// a problem at the second pin's places, in a program that never unwatches a pin (Pin.Unwatch) or stops a PWM output
/// (Pwm.Stop), which would free them. The runtime stops a program that does it while it runs.</item>
/// </list>
/// The whole-program pass applies them when it checks a program for a target; checked without one, a program may use
/// what any target has.
/// </summary>
internal static class SerialAnalogRules
{
    private const string Uart = "ChipSharp.Hardware.Uart";
    private const string Adc = "ChipSharp.Hardware.Adc";
    private const string Pwm = "ChipSharp.Hardware.Pwm";
    private const string Dac = "ChipSharp.Hardware.Dac";
    private const string PulseCounter = "ChipSharp.Hardware.PulseCounter";
    private const string Bitstream = "ChipSharp.Hardware.Bitstream";
    private const string PinType = "ChipSharp.Hardware.Pin";
    private const string Registers = "ChipSharp.Hardware.Registers";
    private const int PullDown = 2; // ChipSharp.Hardware.Pull.Down

    /// <summary>
    /// Adds a problem to <paramref name="problems"/> for each place in the program's own <paramref name="methods"/> that
    /// uses a serial port, analog input or PWM output <paramref name="target"/> does not have. True when there is one.
    /// </summary>
    public static bool Apply(TargetDescription? target, IReadOnlyList<IlMethod> methods, List<Problem> problems)
    {
        if (target is null)
        {
            return false;
        }

        var found = false;
        var uses = new SharedUses();
        foreach (var method in methods.Where(method => !LibrarySubstitutes.Defines(method)))
        {
            var instructions = method.Body?.Instructions ?? [];
            HashSet<int>? targets = null;
            for (var i = 0; i < instructions.Count; i++)
            {
                // a call, or a part's constructor that takes a pin (Ws2812Pin's, a call or a newobj), which is checked as
                // the class it gives the pin to
                var part = PartPins.Of(instructions[i]);
                if (instructions[i] is not { Operand: IlMethodOperand { Method: var callee } } instruction
                    || instruction.OpCode != IlOpCode.Call && part is null
                    || callee.DeclaringType is not IlNamedType { FullName: var type })
                {
                    continue;
                }

                targets ??= BranchTargets(instructions);
                var shift = 0;
                if (part is (var hardware, var argument, _))
                {
                    (type, shift) = (hardware, argument);
                }

                int? Constant(int index) => ConstantArgument(method, instructions, i, index + shift, targets);
                if (Check(target, type, callee, Constant) is { } unsupported)
                {
                    problems.Add(Problem.At(method, instructions[i], unsupported));
                    found = true;
                }
                else
                {
                    uses.Note(method, instructions[i], type, callee, Constant);
                }
            }
        }

        return SharedLines(target, uses, problems) | SharedTimers(target, uses, problems) | found;
    }

    /// <summary>
    /// The pins the program watches and makes PWM outputs as constants, where (and, for PWM, at which constant
    /// frequency), and whether it ever unwatches a pin or stops an output, which frees a line or a timer.
    /// </summary>
    private sealed class SharedUses
    {
        public List<(IlMethod Method, IlInstruction At, int Pin)> Watched { get; } = [];

        public List<(IlMethod Method, IlInstruction At, int Pin, int Hertz)> Outputs { get; } = [];

        /// <summary>The pins of a Pwm.Output whose frequency is not a constant: they may run at any.</summary>
        public HashSet<int> AnyFrequency { get; } = [];

        public bool Unwatches { get; private set; }

        public bool Stops { get; private set; }

        public void Note(IlMethod method, IlInstruction at, string type, IlMethodReference callee, Func<int, int?> constant)
        {
            switch (type)
            {
                case PinType when callee.Name is "Watch" or "WatchRising" or "WatchFalling" && callee.ParameterTypes.Count == 1:
                    if (constant(0) is { } pin)
                    {
                        Watched.Add((method, at, pin));
                    }

                    break;
                case PinType when callee.Name == "Unwatch":
                    Unwatches = true;
                    break;
                case Pwm when callee.Name == "Output" && callee.ParameterTypes.Count == 2:
                    if (constant(0) is { } output)
                    {
                        if (constant(1) is { } hertz)
                        {
                            Outputs.Add((method, at, output, hertz));
                        }
                        else
                        {
                            AnyFrequency.Add(output);
                        }
                    }

                    break;
                case Pwm when callee.Name == "Stop":
                    Stops = true;
                    break;
            }
        }
    }

    /// <summary>
    /// A problem at each place that watches a pin of a "pinEvent.lines" line whose first pin the program watches too
    /// (its first in the order the methods are checked), in a program that never unwatches one; true when there is one.
    /// </summary>
    private static bool SharedLines(TargetDescription target, SharedUses uses, List<Problem> problems)
    {
        if (uses.Unwatches || uses.Watched.Count < 2)
        {
            return false;
        }

        var found = false;
        foreach (var (name, pins) in Groups(target, "pinEvent", "lines"))
        {
            var watched = uses.Watched.Where(use => pins.Contains(use.Pin)).ToList();
            if (watched.Count == 0)
            {
                continue;
            }

            var first = watched[0].Pin;
            foreach (var use in watched.Where(use => use.Pin != first))
            {
                problems.Add(Problem.At(use.Method, use.At, Unsupported.SharedPinEventLine(target, use.Pin, first, name)));
                found = true;
            }
        }

        return found;
    }

    /// <summary>
    /// A problem at each place that makes a pin of a "pwm.timers" timer a PWM output at a frequency none of the
    /// timer's other pins the program gives runs at, when they all are constants (the frequencies each pin is given
    /// have nothing in common), in a program that never stops an output; true when there is one.
    /// </summary>
    private static bool SharedTimers(TargetDescription target, SharedUses uses, List<Problem> problems)
    {
        if (uses.Stops || uses.Outputs.Count < 2)
        {
            return false;
        }

        var found = false;
        foreach (var (name, pins) in Groups(target, "pwm", "timers"))
        {
            var outputs = uses.Outputs.Where(use => pins.Contains(use.Pin) && !uses.AnyFrequency.Contains(use.Pin)).ToList();
            var frequencies = outputs.GroupBy(use => use.Pin)
                .ToDictionary(pin => pin.Key, pin => pin.Select(use => use.Hertz).ToHashSet());
            if (frequencies.Count < 2)
            {
                continue;
            }

            var first = outputs[0];
            foreach (var use in outputs.Where(use => use.Pin != first.Pin && !frequencies[use.Pin].Overlaps(frequencies[first.Pin])))
            {
                problems.Add(Problem.At(use.Method, use.At,
                    Unsupported.SharedPwmTimer(target, use.Pin, use.Hertz, first.Pin, first.Hertz, name)));
                found = true;
            }
        }

        return found;
    }

    /// <summary>
    /// The groups of pins the target's "<paramref name="setting"/>.<paramref name="list"/>" gives, each with its name:
    /// <c>"lines": [ { "name": "EXTI line 3", "pins": [19, 27] }, ... ]</c>; none when it gives none.
    /// </summary>
    /// <exception cref="ChipSharpException">The entry is not a list of groups with a name and pin numbers.</exception>
    private static IEnumerable<(string Name, IReadOnlyList<int> Pins)> Groups(TargetDescription target, string setting,
        string list)
    {
        if (target.Settings[setting]?[list] is not { } node)
        {
            return [];
        }

        return node is JsonArray groups && groups.All(group => group is JsonObject
                && group["name"] is JsonValue name && name.TryGetValue(out string? _)
                && group["pins"] is JsonArray pins && pins.All(pin => pin is JsonValue value && value.TryGetValue(out int _)))
            ? [.. groups.Select(group => (group!["name"]!.GetValue<string>(),
                (IReadOnlyList<int>)[.. group["pins"]!.AsArray().Select(pin => pin!.GetValue<int>())]))]
            : throw new ChipSharpException($"Target '{target.Name}': '{setting}.{list}' must be a list of groups of " +
                "pins, each with its name, e.g. [ { \"name\": \"TIM1\", \"pins\": [26, 1, 19, 20] } ].");
    }

    /// <summary>The problem with a call of <paramref name="callee"/>, a method of <paramref name="type"/>; null when there is none.</summary>
    private static Unsupported? Check(TargetDescription target, string type, IlMethodReference callee,
        Func<int, int?> constant)
    {
        switch (type)
        {
            case "System.Console" when callee.Name is "Read" or "ReadLine" && callee.ParameterTypes.Count == 0:
                return !target.HasCapability("consoleInput") ? Unsupported.NoConsoleInput(target.Name)
                    : callee.Name == "ReadLine" && !target.HasHeap ? Unsupported.ReadLineWithoutHeap(target.Name)
                    : null;

            case "System.Console" when callee.Name == "get_KeyAvailable" && callee.ParameterTypes.Count == 0:
                return !target.HasCapability("consoleInput") ? Unsupported.NoConsoleKeys(target.Name) : null;

            case Uart:
                var ports = Count(target, "uart");
                if (ports == 0)
                {
                    return Unsupported.NoHardware(Uart, "a serial port (UART)", target.Name);
                }

                if (callee.Name is "Close" or "DetectBaud" && !target.HasCapability("uartControl"))
                {
                    return Unsupported.NoUartControl(target.Name, callee.Name);
                }

                var formatted = callee.Name == "Open" && callee.ParameterTypes.Count == 7;
                if ((formatted || callee.Name is "WaitSent" or "Sending" or "SendBreak" or "BreakReceived" or "DriverEnable")
                    && !target.HasCapability("uartLine"))
                {
                    return Unsupported.NoUartLine(target.Name, formatted ? "Open with a frame format" : callee.Name);
                }

                if (callee.Name == "DriverEnable" && IsFalse(target, "uartDriverEnable"))
                {
                    return Unsupported.NoUartDriverEnable(target.Name);
                }

                if (formatted && FormatProblem(target, constant(4), constant(5), constant(6)) is { } format)
                {
                    return format;
                }

                if (constant(0) is not { } port)
                {
                    return callee.Name == "DriverEnable" ? PinProblem(target, "pin", constant(1), "a pin a program uses") : null;
                }

                if (port < 0 || port >= ports)
                {
                    return Unsupported.NoSuchPort(port, ports, target.Name);
                }

                return callee.Name == "Open" && callee.ParameterTypes.Count is 4 or 7
                    ? PinProblem(target, $"uart{port}.tx", constant(1), $"UART{port}'s TX")
                        ?? PinProblem(target, $"uart{port}.rx", constant(2), $"UART{port}'s RX")
                        ?? (OutOfRange(target, "uart", "baud", constant(3)) is (var baud, var lowest, var highest)
                            ? Unsupported.BaudRate(target.Name, baud, lowest, highest) : null)
                    : callee.Name == "DriverEnable" ? PinProblem(target, "pin", constant(1), "a pin a program uses")
                    : null;

            case Adc:
                return Count(target, "adc") == 0
                    ? target.Setting("adcRefused") is { Length: > 0 } why
                        ? Unsupported.AdcRefused(Adc, target.Name, why)
                        : Unsupported.NoHardware(Adc, "analog inputs (an ADC)", target.Name)
                    : callee.Name == "Temperature" && IsFalse(target, "adcTemperature")
                        ? Unsupported.NoTemperatureSensor(target.Name)
                    : callee.ParameterTypes.Count == 1 ? PinProblem(target, "adc", constant(0), "an analog input")
                    : null;

            case Pwm:
                return Count(target, "pwm") == 0 ? Unsupported.NoHardware(Pwm, "PWM outputs", target.Name)
                    : callee.Name == "Duty" && IsFalse(target, "double64") ? Unsupported.DutyWithoutDouble(target.Name)
                    : PinProblem(target, "pwm", constant(0), "a PWM output")
                        ?? (callee.Name == "Output" && callee.ParameterTypes.Count == 2
                            ? FrequencyProblem(target, constant(1)) : null);

            case Dac:
                return Count(target, "dac") == 0 ? Unsupported.NoDac(target.Name)
                    : PinProblem(target, "dac", constant(0), "a DAC output")
                        ?? (callee.Name == "Write" && OutOfRange(target, "dac", "value", constant(1))
                            is (var step, var lowestStep, var highestStep)
                            ? Unsupported.DacValue(target.Name, step, lowestStep, highestStep) : null);

            case PulseCounter:
                return Count(target, "pulseCounter") == 0 ? Unsupported.NoPulseCounter(target.Name)
                    : PinProblem(target, "pulseCounter", constant(0), "a pulse counter's input")
                        ?? (callee.Name == "Gate" && callee.ParameterTypes.Count == 4
                            ? PinProblem(target, "pin", constant(1), "a pin a program uses") : null);

            case Bitstream when target.HasCapability("bitstream"):
                return PinProblem(target, "bitstream", constant(0), "a bit stream");

            case PinType when callee.Name == "PulseIn" && callee.ParameterTypes.Count == 3:
                return !target.HasCapability("pulseIn") ? Unsupported.NoPulseIn(target.Name)
                    : PinProblem(target, "pin", constant(0), "a pin a program uses");

            case PinType when callee.Name is "Output" or "Input" or "Write" or "Toggle" or "Read" or "Low" or "Release"
                && callee.ParameterTypes.Count >= 1:
                return IsPc(target) ? Unsupported.NoPins(target.Name)
                    : PinProblem(target, "pin", constant(0), "a pin a program uses")
                    ?? (callee.Name == "Input" && callee.ParameterTypes.Count == 2 && constant(1) == PullDown
                        && !target.HasCapability("pullDown") ? Unsupported.NoPullDown(target.Name) : null);

            case PinType when callee.Name is "Watch" or "WatchRising" or "WatchFalling" or "Unwatch"
                && callee.ParameterTypes.Count == 1:
                return PinProblem(target, "pinEvent", constant(0), "watched (the pin event)");

            case Registers when callee.Name is "Read" or "Write" && IsPc(target):
                return Unsupported.NoRegisters(target.Name);

            default:
                return null;
        }
    }

    /// <summary>
    /// True for a PC (host, host-c, host-vm): a target with neither a chip's memory map ("memory") nor interrupts. Its
    /// runtime (src/ChipSharp.Runtime.Windows) has no pins and no registers to drive, so Pin's and Registers' calls are
    /// problems there, as a handler is (<see cref="Unsupported.NoInterrupts"/>), and not a link that fails.
    /// </summary>
    private static bool IsPc(TargetDescription target) =>
        target.Memory.Count == 0 && ChipSharp.Frontend.Interrupts.ForTarget(target).Count == 0;

    /// <summary>
    /// The problem with <paramref name="pin"/> as <paramref name="role"/> ("UART1's TX", "an analog input"), when it is
    /// a constant the target's "pinFunctions.<paramref name="function"/>" does not list; or, where the target lists no
    /// pins for the function, a constant its chip does not have (<see cref="ChipPins"/>: its "ports"). Null when it is
    /// not a constant, it is one of those, or the target says neither.
    /// </summary>
    internal static Unsupported? PinProblem(TargetDescription target, string function, int? pin, string role) =>
        pin is not { } number ? null
        : Pins(target, function) is { } pins ? pins.Contains(number) ? null : Unsupported.WrongPin(target, number, role, pins)
        : ChipPins.Of(target) is { } chip && !chip.Contains(number) ? Unsupported.NoSuchPin(target, number, chip)
        : null;

    /// <summary>
    /// The problem with Uart.Open's frame format, from its constants (null for one that is not): data bits other than 7
    /// or 8, a parity or stop bits that is not one of its enum's values, or a format the target's "uart.formats" (its
    /// UART's formats, "8E1" and the like) lacks, of those the constants leave possible (7 data bits with no parity, on a
    /// chip that sends 7 only with a parity bit, whatever the stop bits). Null when there is no problem, or the target
    /// lists no formats.
    /// </summary>
    /// <exception cref="ChipSharpException">"uart.formats" is not a list of formats such as "8N1".</exception>
    private static Unsupported? FormatProblem(TargetDescription target, int? parity, int? dataBits, int? stopBits)
    {
        if (dataBits is { } bits && bits is not (7 or 8))
        {
            return Unsupported.UartDataBits(bits);
        }

        if (parity is { } value && value is not (0 or 1 or 2))
        {
            return Unsupported.UartFrameValue("parity", value, "UartParity.None, UartParity.Odd and UartParity.Even");
        }

        if (stopBits is { } stops && stops is not (1 or 2))
        {
            return Unsupported.UartFrameValue("stopBits", stops, "UartStopBits.One and UartStopBits.Two");
        }

        if (target.Settings["uart"]?["formats"] is not { } node || parity is null && dataBits is null && stopBits is null)
        {
            return null;
        }

        var formats = node is JsonArray list && list.All(item => item is JsonValue text && text.TryGetValue(out string? name)
                && name is [>= '5' and <= '9', 'N' or 'E' or 'O', '1' or '2'])
            ? list.Select(item => item!.GetValue<string>()).ToList()
            : throw new ChipSharpException($"Target '{target.Name}': 'uart.formats' must be a list of frame formats, " +
                "each its data bits, parity (N, E or O) and stop bits, e.g. [\"8N1\", \"8E1\"].");
        var letter = parity switch { 0 => 'N', 1 => 'O', 2 => 'E', _ => '?' };
        if (formats.Any(format => (dataBits is null || format[0] == (char)('0' + dataBits)) && (parity is null || format[1] == letter)
            && (stopBits is null || format[2] == (char)('0' + stopBits))))
        {
            return null;
        }

        string[] words =
        [
            .. dataBits is { } data ? [$"{data} data bits"] : Array.Empty<string>(),
            .. parity is { } kind ? [kind == 0 ? "no parity" : kind == 1 ? "odd parity" : "even parity"] : Array.Empty<string>(),
            .. stopBits is { } count ? [count == 1 ? "1 stop bit" : $"{count} stop bits"] : Array.Empty<string>(),
        ];
        var described = words.Length == 1 ? words[0]
            : $"{string.Join(", ", words.Take(words.Length - 1))} and {words[^1]}";
        return Unsupported.UartFormat(target.Name,
            dataBits is not null && parity is not null && stopBits is not null ? $"{described} ({dataBits}{letter}{stopBits})" : described,
            formats);
    }

    /// <summary>
    /// The problem with a constant PWM frequency (Pwm.Output's second argument) that the target's "pwm.frequency" range
    /// (lowest and highest, in Hz) does not hold; null when it is not a constant or the target gives no range.
    /// </summary>
    private static Unsupported? FrequencyProblem(TargetDescription target, int? hertz) =>
        OutOfRange(target, "pwm", "frequency", hertz) is (var value, var lowest, var highest)
            ? Unsupported.PwmFrequency(target.Name, value, lowest, highest)
            : null;

    /// <summary>
    /// A constant <paramref name="value"/> outside the range the target's "<paramref name="setting"/>.<paramref
    /// name="key"/>" gives (lowest and highest: "uart.baud": [733, 3000000]), with the range; null when it is not a
    /// constant, the target gives no range, or the range holds it.
    /// </summary>
    private static (int Value, int Lowest, int Highest)? OutOfRange(TargetDescription target, string setting, string key,
        int? value) =>
        value is { } number && target.Settings[setting]?[key] is JsonArray { Count: 2 } range
            && range[0]?.GetValue<int>() is { } lowest && range[1]?.GetValue<int>() is { } highest
            && (number < lowest || number > highest)
            ? (number, lowest, highest)
            : null;

    /// <summary>Whether the target says the capability is false ("double64": false), as opposed to true or not saying.</summary>
    private static bool IsFalse(TargetDescription target, string capability) =>
        target.Capabilities.TryGetValue(capability, out var value)
        && string.Equals(value, "false", StringComparison.OrdinalIgnoreCase);

    /// <summary>A count capability: "uart": 2 is 2, true is 1; false, none or anything else is 0.</summary>
    private static int Count(TargetDescription target, string capability) =>
        !target.Capabilities.TryGetValue(capability, out var value) ? 0
        : int.TryParse(value, out var count) && count > 0 ? count
        : target.HasCapability(capability) ? 1
        : 0;

    /// <summary>The pins the target's "pinFunctions" gives <paramref name="function"/>, in order; null when it gives none.</summary>
    /// <exception cref="ChipSharpException">The entry is not a list of pin numbers.</exception>
    internal static IReadOnlyList<int>? Pins(TargetDescription target, string function)
    {
        if (target.Settings["pinFunctions"]?[function] is not { } node)
        {
            return null;
        }

        return node is JsonArray list && list.All(item => item is JsonValue value && value.TryGetValue(out int _))
            ? [.. list.Select(item => item!.GetValue<int>())]
            : throw new ChipSharpException(
                $"Target '{target.Name}': 'pinFunctions.{function}' must be a list of pin numbers, e.g. [26, 27, 28].");
    }

    /// <summary>
    /// The value of argument <paramref name="index"/> of the call at <paramref name="at"/> when C# passes a constant
    /// there (an ldc.i4 that only that argument comes from); null otherwise.
    /// </summary>
    internal static int? ConstantArgument(IlMethod method, IReadOnlyList<IlInstruction> instructions, int at, int index,
        HashSet<int> targets) =>
        ArgumentSource(method, instructions, at, index, targets) is { } source ? LoadedConstant(source) : null;

    /// <summary>
    /// The instruction that pushes argument <paramref name="index"/> of the call at <paramref name="at"/> when only that
    /// argument comes from it (an ldc.i4, an ldstr, ...); null when no one instruction does (a branch on the way). With
    /// <paramref name="copies"/> also when C# uses the value a second time and so copies it (dup): the instruction before.
    /// </summary>
    internal static IlInstruction? ArgumentSource(IlMethod method, IReadOnlyList<IlInstruction> instructions, int at,
        int index, HashSet<int> targets, bool copies = false)
    {
        if (instructions[at].Operand is not IlMethodOperand { Method: var callee } || index >= callee.ParameterTypes.Count)
        {
            return null;
        }

        // back from the call, through what the arguments after this one take and leave on the stack, to the
        // instruction that pushes it; a branch, or a place another branch comes to, on the way: not one value
        var wanted = callee.ParameterTypes.Count - index; // this argument's place on the stack, from the top
        for (var i = at - 1; i >= 0; i--)
        {
            var instruction = instructions[i];
            if (targets.Contains(instructions[i + 1].Offset)
                || instruction.Operand is IlBranchOperand or IlSwitchOperand
                || instruction.OpCode is IlOpCode.Ret or IlOpCode.Throw or IlOpCode.Rethrow)
            {
                return null;
            }

            var (pops, pushes) = IlStackEffects.Of(instruction, method);
            if (wanted <= pushes)
            {
                if (copies && instruction.OpCode == IlOpCode.Dup)
                {
                    wanted = 1;
                    continue;
                }

                return pushes == 1 ? instruction : null;
            }

            wanted += pops - pushes;
        }

        return null;
    }

    /// <summary>The int an ldc.i4 instruction loads; null for any other instruction.</summary>
    private static int? LoadedConstant(IlInstruction instruction) => instruction.OpCode switch
    {
        >= IlOpCode.Ldc_I4_M1 and <= IlOpCode.Ldc_I4_8 => (int)instruction.OpCode - (int)IlOpCode.Ldc_I4_0,
        IlOpCode.Ldc_I4_S or IlOpCode.Ldc_I4 when instruction.Operand is IlInt32Operand { Value: var value } => value,
        _ => null,
    };

    /// <summary>The offsets branches of the method go to.</summary>
    internal static HashSet<int> BranchTargets(IReadOnlyList<IlInstruction> instructions)
    {
        var targets = new HashSet<int>();
        foreach (var instruction in instructions)
        {
            switch (instruction.Operand)
            {
                case IlBranchOperand branch:
                    targets.Add(branch.Target);
                    break;
                case IlSwitchOperand table:
                    targets.UnionWith(table.Targets);
                    break;
            }
        }

        return targets;
    }
}
