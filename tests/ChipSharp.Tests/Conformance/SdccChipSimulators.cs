using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Devices;
using ChipSharp.Tests.Sdcc;

namespace ChipSharp.Tests.Conformance;

/// <summary>
/// A chip built through C with SDCC (milestone M6), in ChipSharp's own simulators (src/ChipSharp.Simulators, chipsim),
/// in process: pins by the target's "pinNames" (PA0, PB5, ...), UART1 as port 0; on a chip whose console is sent bit by
/// bit on a pin (the target's "consoleTx": the Padauk chips' PA7), that pin read by chipsim's --console as port 0 (unless
/// <paramref name="readsConsole"/> is false: for a program that uses the pin for something else). Its cases run once the build pipeline has
/// its parts (the code generator "c", the chip's runtime, which implements the hardware contract), and are skipped,
/// saying which is missing, until then. chipsim puts the simulators' shared devices on a chip's buses (--i2c, --spi) and
/// voltages on its analog inputs (--adc).
/// </summary>
internal abstract partial class SdccChipSimulator(string target, string chip, bool readsConsole = true) : ChipSimulator(target)
{
    private List<string>? _names;

    public override string? Missing
    {
        get
        {
            if (SdccInstall.Missing.Value is { } sdcc)
            {
                return sdcc;
            }

            var registry = DefaultComponents.CreateRegistry(new BuildContext(new BuildOptions(), Description, "Program",
                Path.GetTempPath()));
            if (!registry.TryGet<ICodeGenerator>(Description.Backend, out _))
            {
                return $"The code generator \"{Description.Backend}\" (C, for SDCC) is not in ChipSharp yet: " +
                    $"'{Target}' runs the conformance suite once it is.";
            }

            return registry.TryGet<IArchRuntime>(Description.Runtime!, out _)
                ? null
                : $"The runtime \"{Description.Runtime}\" is not in ChipSharp yet: '{Target}' runs the conformance suite " +
                    "once it implements the hardware contract.";
        }
    }

    /// <summary>The guards of the hardware whose outside chipsim does not simulate yet, with why (none, today).</summary>
    protected virtual IReadOnlyDictionary<string, string> Unsimulated { get; } = new Dictionary<string, string>();

    /// <summary>The conformance cases (their methods' names) whose programs the chip has no room for, with why.</summary>
    protected virtual IReadOnlyDictionary<string, string> TooBig { get; } = new Dictionary<string, string>();

    public override string? MissingFor(IReadOnlyList<string> needs) =>
        needs.Select(need => Unsimulated.GetValueOrDefault(need)).FirstOrDefault(reason => reason is not null) ?? Missing;

    public override string? MissingFor(string test, IReadOnlyList<string> needs) =>
        MissingFor(needs) ?? TooBig.GetValueOrDefault(test);

    /// <summary>The chip's pin names by number, as chipsim names them.</summary>
    private List<string> Names =>
        _names ??= [.. Description.Settings["pinNames"]!.AsArray().Select(name => name!.GetValue<string>())];

    /// <summary>The console's pin and speed for chipsim's --console, on a target whose console is sent on a pin; else null.</summary>
    private PinConsoleOption? Console => readsConsole && Description.Setting("consoleTx.pin") is { } pin
        ? new PinConsoleOption(Names[int.Parse(pin, CultureInfo.InvariantCulture)],
            int.Parse(Description.Setting("consoleTx.baud")!, CultureInfo.InvariantCulture))
        : null;

    public override Task<ChipRun> RunAsync(string image, ChipStimulus stimulus)
    {
        return Task.Run(() =>
        {
            var result = Simulation.Run(new SimulationOptions
            {
                Chip = chip,
                Image = image,
                Milliseconds = stimulus.Milliseconds,
                Inputs = [.. stimulus.Inputs.Select(input => new PinInput(Names[input.Pin], input.High, input.AtMilliseconds))],
                Sends = [.. stimulus.Sends.Select(send => send.Port == 0
                    ? new SerialSend(send.Bytes, send.AtMilliseconds)
                    : throw new NotSupportedException($"the {chip} has one serial port, 0 (UART1)."))],
                Devices = [.. stimulus.Devices.Select(device => device.Bus == "i2c"
                    ? new BusDevice("i2c", device.Number, device.Device, device.Address)
                    : new BusDevice("spi", device.Number, device.Device, Pin: device.Pin is { } pin ? Names[pin] : null))],
                Analog = [.. stimulus.Analog.Select(input => new AnalogInput(Names[input.Pin], input.Volts, null,
                    input.AtMilliseconds))],
                Console = Console,
            });
            int? Number(string name) => Names.IndexOf(name) is >= 0 and var pin ? pin : null;
            return new ChipRun
            {
                Stop = result.ExitCode == 3 ? ChipStop.Failed
                    : result.Stopped.StartsWith("stopped: the program has finished", StringComparison.Ordinal) ? ChipStop.Finished
                    : ChipStop.TimeUp,
                Pins = [.. result.Pins.Where(p => Number(p.Pin) is not null)
                    .Select(p => new ChipPinChange(p.Milliseconds, Number(p.Pin)!.Value, p.State))],
                Serial = new Dictionary<int, byte[]> { [0] = Console is null ? result.Serial : result.SerialOf(PinConsole.Name) },
                BaudRates = new Dictionary<int, IReadOnlyList<int>>
                {
                    [0] = [.. result.After("UART1 baud ").Select(line => int.Parse(line["UART1 baud ".Length..],
                        CultureInfo.InvariantCulture))],
                },
                Bus = [.. result.Lines.Select(line => BusLine().Match(line)).Where(m => m.Success)
                    .Select(m => m.Groups[1].Value)],
                Pwm = [.. result.Lines.Select(line => PwmLine().Match(line)).Where(m => m.Success && Number(m.Groups["pin"].Value) is not null)
                    .Select(m => new ChipPwmPeriod(Parse(m.Groups["ms"].Value), Number(m.Groups["pin"].Value)!.Value,
                        m.Groups["hz"].Success ? Parse(m.Groups["hz"].Value) : 0,
                        m.Groups["high"].Success ? Parse(m.Groups["high"].Value) : 0))],
                Output = result.ToString(),
            };
        });
    }

    private static double Parse(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^\[\s*[0-9.]+ ms\] ((?:I2C|SPI)\d .+)$")]
    private static partial Regex BusLine();

    [GeneratedRegex(@"^\[\s*(?<ms>[0-9.]+) ms\] (?<pin>P[A-F][0-7]) PWM (?:(?<hz>[0-9.]+) Hz, duty [0-9.]+% \((?<high>[0-9.]+) us high\)|steady \w+)$")]
    private static partial Regex PwmLine();
}

/// <summary>
/// The Padauk PFS154 at 2 MHz (pfs154-bare), in chipsim's "pfs154": pins are port * 8 + bit (PA0-PA7 0-7, PB0-PB7
/// 8-15); PA0 is one of its two pins with an interrupt, PB5 TM3's PWM output. No serial port, ADC or bus; its console,
/// sent bit by bit on PA7 at 57600 baud, read by chipsim's --console. Four cases' programs do not fit its 2K words and
/// 128 bytes (<see cref="TooBig"/>): what their C# needs of TimeSpan and DateTime and of ConsolePort's spans, as the c
/// code generator writes it for SDCC, whose Padauk ports keep every function's values at addresses of their own, and a
/// float's text; the runtime's part of them (the delays, the clock; the console's text, numbers and bools, ConsolePort's
/// bytes) is tested on its own (PadaukRuntimeTests).
/// </summary>
internal sealed class Pfs154ChipSimulator() : SdccChipSimulator("pfs154-bare", "pfs154")
{
    private const string NoRoom = "{0} does not fit the PFS154 (2K words of program memory, 128 bytes of RAM) as the c " +
        "code generator writes it for SDCC, whose Padauk ports keep the values of every function at addresses of their " +
        "own: the case runs there once its C does.";

    protected override IReadOnlyDictionary<string, string> TooBig { get; } = new Dictionary<string, string>
    {
        [nameof(TimingConformanceTests.The_delays_wait_at_least_the_time_given_and_little_more)] = string.Format(
            CultureInfo.InvariantCulture, NoRoom, "Timing.Delay(TimeSpan.FromMilliseconds(2)) (TimeSpan's 64-bit " +
            "arithmetic: about 360 bytes of RAM)"),
        [nameof(TimingConformanceTests.The_clock_counts_the_time_for_Stopwatch_TickCount64_and_DateTime_UtcNow)] =
            string.Format(CultureInfo.InvariantCulture, NoRoom, "The case's Stopwatch.GetElapsedTime, TimeSpan and " +
                "DateTime (about 6000 words of program memory and 1.2 KB of RAM)"),
        [nameof(SerialConformanceTests.Console_writes_text_numbers_chars_bools_and_floats_as_dotnet_with_its_line_endings)] =
            "Console.WriteLine(1.5f) does not fit the PFS154: a float's text (chipsharp_float_text.c) takes about 2800 words " +
            "of program memory in SDCC's C, more than the chip's 2016, so the Padauk console has no float (the build stops " +
            "at the link); its text, chars, ints, uints and bools are PadaukRuntimeTests' " +
            "Console_writes_text_chars_ints_uints_and_bools_on_PA7_as_dotnet_writes_them.",
        [nameof(ConsolePortConformanceTests.A_failure_after_ConsolePort_Open_writes_nothing_on_the_port)] = string.Format(
            CultureInfo.InvariantCulture, NoRoom, "ConsolePort.Write of a span (about 200 bytes of RAM in all; the runtime's " +
            "ConsolePort is PadaukRuntimeTests' ConsolePort_sends_each_byte_as_it_is_with_no_U_and_finds_nothing_to_read)"),
    };

    public override ChipPins Pins { get; } = new(Output: 4, Second: 3, Pass: 9, Fail: 10, Input: 0) { Pwm = 13 };

    /// <summary>
    /// The PFS154's failures say nothing on its console, which sends the program's text only: a message would take a word
    /// of program memory for each of its characters, in every program that can fail so.
    /// </summary>
    public override bool SaysWhyItFails => false;

    /// <summary>
    /// The PFS154's failure stop is its RESET instruction, which chipsim stops at: on the chip the reset itself leaves every
    /// pin an input and every timer off, as at power-on, so its runtime has no outputs to turn off first.
    /// </summary>
    public override string? MissingFor(string test, IReadOnlyList<string> needs) =>
        test == nameof(PeripheralConformanceTests.A_program_that_fails_stops_its_PWM_outputs_low)
            ? "The PFS154's failure stop is the chip's RESET (every pin an input, every timer off, as at power-on), which " +
              "chipsim stops at before it runs: there is no low to see."
            : base.MissingFor(test, needs);

    /// <summary>
    /// The shipped target files with the PDK14's RAM for the stack ("link.stack") at 16 bytes, not the 48 that a timer event
    /// arriving while a pin is written takes: the cases are shallow, and some (a failure's) have 100 bytes of variables.
    /// </summary>
    protected override string TargetsFolderFor(string folder)
    {
        var targets = Path.Combine(folder, "targets");
        if (!Directory.Exists(targets))
        {
            foreach (var file in Directory.GetFiles(base.TargetsFolderFor(folder), "*", SearchOption.AllDirectories))
            {
                var copy = Path.Combine(targets, Path.GetRelativePath(base.TargetsFolderFor(folder), file));
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(file, copy);
            }

            var pdk14 = Path.Combine(targets, "arch", "pdk14.json");
            var text = File.ReadAllText(pdk14);
            if (!text.Contains("\"stack\": \"48\"", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("pdk14.json has no \"stack\": \"48\" to lower");
            }

            File.WriteAllText(pdk14, text.Replace("\"stack\": \"48\"", "\"stack\": \"16\"", StringComparison.Ordinal));
        }

        return targets;
    }

    // 2 MHz, an instruction a cycle (mostly), and 32-bit arithmetic in software: a delay's loop and an event's entry
    // take tens of microseconds
    public override ChipTolerances Tolerances { get; } = new(DelaySlackMilliseconds: 0.300, LatencyMilliseconds: 0.150,
        ClockMilliseconds: 0.200)
    {
        PwmMicroseconds = 8,
    };
}

/// <summary>
/// The STM8S103F3 at 16 MHz (stm8s103-board), in chipsim's "stm8s103": pins are port * 8 + bit (PA1 1, PB5 13, PC3 19,
/// PD6 30); UART1 (PD5, PD6) is port 0, I2C on PB5 and PB4, SPI on PC5-PC7 (their devices chipsim's), AIN3 on PD2 (its
/// voltages chipsim's), TIM2's channel 1 on PD4.
/// </summary>
internal sealed class Stm8ChipSimulator() : SdccChipSimulator("stm8s103-board", "stm8s103")
{
    /// <summary>
    /// The clock case took 7.9 KB of the 8 KB; with SDCC's GCSE and generalized constant propagation off, which made
    /// wrong code (see DifferentialFuzzTests), it takes 41 bytes more than the chip has.
    /// </summary>
    protected override IReadOnlyDictionary<string, string> TooBig { get; } = new Dictionary<string, string>
    {
        [nameof(TimingConformanceTests.The_clock_counts_the_time_for_Stopwatch_TickCount64_and_DateTime_UtcNow)] =
            "The case's Stopwatch.GetElapsedTime, Environment.TickCount64, Clock.Start and DateTime.UtcNow take 8,233 " +
            "bytes of the STM8S103's 8,192 since it compiles without SDCC's GCSE and generalized constant propagation " +
            "(stm8.json: --nogcse --nogenconstprop, for SDCC 4.6's wrong code); the other timing cases (the delays, " +
            "the timer event) still run here, the clock case on every other chip with a clock.",
    };

    public override ChipPins Pins { get; } = new(Output: 1, Second: 2, Pass: 3, Fail: 19, Input: 20)
    {
        Adc = 26,
        Pwm = 28,
        Uart0 = (29, 30),
        I2c0 = (13, 12),
        Spi0 = (21, 22, 23),
    };

    // 16 MHz, and 32-bit arithmetic in SDCC's helpers (TimeSpan's 64-bit divisions in them take a few hundred
    // microseconds): the delays and the clock watch TIM1's microseconds, an event's entry is the runtime's handler
    public override ChipTolerances Tolerances { get; } = new(DelaySlackMilliseconds: 0.150, LatencyMilliseconds: 0.040,
        ClockMilliseconds: 0.040)
    {
        PwmMicroseconds = 1,
    };

    // AIN2-AIN6 in 10 bits against VDD, the board's 3.3 V
    public override ChipAdc Adc { get; } = new(1024, 3.3);
}
