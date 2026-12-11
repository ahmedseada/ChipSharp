using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Targets;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Conformance;

/// <summary>How a simulated run ended.</summary>
internal enum ChipStop
{
    /// <summary>The program ended: the chip sleeps for good, as the runtime's chipsharp_halt leaves it.</summary>
    Finished,

    /// <summary>The simulated time ran out with the program still running.</summary>
    TimeUp,

    /// <summary>The program failed: the runtime's failure stop (a breakpoint), or the chip went wrong.</summary>
    Failed,
}

/// <summary>A pin's new state, when (simulated milliseconds): "low" or "high" when driven, else "input" and the like.</summary>
internal sealed record ChipPinChange(double Milliseconds, int Pin, string State);

/// <summary>A PWM output's period as the simulator measured it from its edges: when, which pin, its frequency, its high time.</summary>
internal sealed record ChipPwmPeriod(double Milliseconds, int Pin, double Hertz, double HighMicroseconds);

/// <summary>
/// A DAC output's new voltage as the simulator saw it, when (simulated milliseconds), which pin: its volts, or null once
/// the DAC is off.
/// </summary>
internal sealed record ChipDacLevel(double Milliseconds, int Pin, double? Volts);

/// <summary>A pin driven from outside, as a button would: from the start, or from a time on.</summary>
internal sealed record ChipInput(int Pin, bool High, double? AtMilliseconds = null);

/// <summary>Bytes sent to a serial port's receiver at its speed: from the start, or from a time on.</summary>
internal sealed record ChipSend(int Port, byte[] Bytes, double? AtMilliseconds = null);

/// <summary>The voltage on an analog input: from the start, or from a time on.</summary>
internal sealed record ChipAnalog(int Pin, double Volts, double? AtMilliseconds = null);

/// <summary>A square wave on a pin from outside, half high and half low (chipsim's --wave): from the start or from a time on; 0 Hz stops it.</summary>
internal sealed record ChipWave(int Pin, double Hertz, double? AtMilliseconds = null);

/// <summary>
/// A part in a Padauk chip's calibration loop on two pins (chipsim's --loop): on a clock of <paramref name="Hertz"/>,
/// each pass of 7 cycles drives <paramref name="Clock"/> high for 4 and low for 3 and reads <paramref name="Sample"/> 2
/// cycles after the rising edge; from the start or from a time on; 0 Hz stops it.
/// </summary>
internal sealed record ChipLoop(int Clock, int Sample, double Hertz, double? AtMilliseconds = null);

/// <summary>
/// A device of the simulators' shared catalog (tools/rp2040-sim/devices/catalog.mjs) on a bus: an I2C device at an
/// address (<c>mpu6050</c>, <c>bmp280</c>, <c>ds1307</c>, ...), or on an SPI bus (<c>loopback</c>, <c>74hc595</c>, with its
/// latch or chip select pin).
/// </summary>
internal sealed record ChipDevice(string Bus, int Number, string Device, int? Address = null, int? Pin = null);

/// <summary>What the world around the chip does while a program runs, and for how long it runs at most.</summary>
internal sealed record ChipStimulus(int Milliseconds)
{
    public IReadOnlyList<ChipInput> Inputs { get; init; } = [];

    public IReadOnlyList<ChipSend> Sends { get; init; } = [];

    public IReadOnlyList<ChipAnalog> Analog { get; init; } = [];

    public IReadOnlyList<ChipDevice> Devices { get; init; } = [];

    public IReadOnlyList<ChipWave> Waves { get; init; } = [];

    public IReadOnlyList<ChipLoop> Loops { get; init; } = [];
}

/// <summary>What a simulator saw a program do, in the same words for every chip.</summary>
internal sealed class ChipRun
{
    public required ChipStop Stop { get; init; }

    /// <summary>Every pin change the chip made, in order, by the target's pin numbers.</summary>
    public required IReadOnlyList<ChipPinChange> Pins { get; init; }

    /// <summary>The bytes each serial port sent, by port number.</summary>
    public required IReadOnlyDictionary<int, byte[]> Serial { get; init; }

    /// <summary>The speeds the program set on each serial port, in order.</summary>
    public required IReadOnlyDictionary<int, IReadOnlyList<int>> BaudRates { get; init; }

    /// <summary>What the buses did, as catalog.mjs prints it: <c>I2C0 0x68 write 75, read 68</c>, <c>SPI0 mode 0, ... Hz</c>.</summary>
    public required IReadOnlyList<string> Bus { get; init; }

    /// <summary>Each PWM period printed (each that differs from the one before), and <c>steady</c> ones as 0 Hz.</summary>
    public required IReadOnlyList<ChipPwmPeriod> Pwm { get; init; }

    /// <summary>Each change of a DAC output's voltage, in order; none from a simulator without a DAC.</summary>
    public IReadOnlyList<ChipDacLevel> Dac { get; init; } = [];

    /// <summary>Everything the simulator printed, for messages.</summary>
    public required string Output { get; init; }

    /// <summary>The levels <paramref name="pin"/> was driven to, low or high, each change once, with their times.</summary>
    public IReadOnlyList<ChipPinChange> Levels(int pin)
    {
        var levels = new List<ChipPinChange>();
        foreach (var change in Pins.Where(p => p.Pin == pin && p.State is "low" or "high"))
        {
            if (levels.Count == 0 || levels[^1].State != change.State)
            {
                levels.Add(change);
            }
        }

        return levels;
    }

    /// <summary>
    /// Each run of a calibration loop's passes that saw its sample pin high (<see cref="ChipLoop"/>), as the simulators
    /// print it: "loop: GPIO21 high in 16 passes".
    /// </summary>
    public IReadOnlyList<int> LoopPasses =>
    [
        .. Output.Split('\n').Select(line => System.Text.RegularExpressions.Regex.Match(line, @"loop: \S+ high in (\d+) pass"))
            .Where(match => match.Success).Select(match => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)),
    ];

    /// <summary>The bytes a serial port sent; none when it sent nothing.</summary>
    public byte[] SerialOf(int port) => Serial.TryGetValue(port, out var bytes) ? bytes : [];

    public override string ToString() => $"{Stop}\n{Output}";
}

/// <summary>Which pins of a chip the conformance suite's programs use: none of them shares one.</summary>
/// <param name="Output">A plain output.</param>
/// <param name="Second">Another plain output.</param>
/// <param name="Pass">The output a program toggles for each of its checks that holds.</param>
/// <param name="Fail">The output it toggles for each that does not.</param>
/// <param name="Input">An input the simulator drives, which the chip can also watch (the pin event).</param>
internal sealed record ChipPins(int Output, int Second, int Pass, int Fail, int Input)
{
    /// <summary>An analog input.</summary>
    public int? Adc { get; init; }

    /// <summary>A PWM output.</summary>
    public int? Pwm { get; init; }

    /// <summary>A DAC output (on the ESP32 a plain output's pin too: the DAC's case uses no other pin).</summary>
    public int? Dac { get; init; }

    /// <summary>Serial port 0's TX and RX pins.</summary>
    public (int Tx, int Rx)? Uart0 { get; init; }

    /// <summary>A serial port besides port 0, not the console's (the Pico's UART1, the ESP32's UART2): its number, TX and RX pins.</summary>
    public (int Port, int Tx, int Rx)? OtherUart { get; init; }

    /// <summary>I2C bus 0's SDA and SCL pins.</summary>
    public (int Sda, int Scl)? I2c0 { get; init; }

    /// <summary>SPI bus 0's SCK, TX (MOSI) and RX (MISO) pins.</summary>
    public (int Sck, int Tx, int Rx)? Spi0 { get; init; }

    /// <summary>A pulse counter's input, and the output its Gate drives (a pin a program uses).</summary>
    public (int Input, int Gate)? Counter { get; init; }
}

/// <summary>How far a chip's runtime, as its simulator measures it, may be from the exact times and values.</summary>
/// <param name="DelaySlackMilliseconds">How much longer than given a delay may take, the loop around it included.</param>
/// <param name="LatencyMilliseconds">How long after its time, or its pin's change, an event's handler may toggle a pin.</param>
/// <param name="ClockMilliseconds">How far from the time a busy loop on the clock may toggle a pin.</param>
internal sealed record ChipTolerances(double DelaySlackMilliseconds, double LatencyMilliseconds, double ClockMilliseconds)
{
    /// <summary>The part a serial port's speed may be off what was asked for (the dividers' rounding).</summary>
    public double Baud { get; init; } = 0.025;

    /// <summary>How many microseconds a PWM output's high time may be off (the timer's resolution, the simulator's).</summary>
    public double PwmMicroseconds { get; init; } = 4;

    /// <summary>
    /// The fastest clock of a part in a calibration loop (<see cref="ChipLoop"/>) whose passes PulseCounter.Gate keeps
    /// step with: 8 MHz, the fastest a Padauk chip's system clock runs, on the chips that do it in hardware or fast enough.
    /// </summary>
    public double GateHertz { get; init; } = 8_000_000;
}

/// <summary>An analog input's range: the reading the reference voltage would be (one more than the highest), and the reference.</summary>
internal sealed record ChipAdc(int FullScale, double ReferenceVolts);

/// <summary>
/// A DAC's steps: the highest, and the volts a step is, the reference over <paramref name="Divisor"/> (the ESP32's 255,
/// the STM32H743's 4096).
/// </summary>
internal sealed record ChipDac(int Highest, double ReferenceVolts, int Divisor)
{
    /// <summary>The volts of <paramref name="step"/>.</summary>
    public double Volts(int step) => ReferenceVolts * step / Divisor;

    /// <summary>The step nearest <paramref name="volts"/>, as Dac.Volts takes it: a half step up, 0 to the highest.</summary>
    public int Step(double volts)
    {
        var step = volts * Divisor / ReferenceVolts + 0.5;
        return step <= 0 ? 0 : step >= Highest ? Highest : (int)step;
    }
}

/// <summary>
/// The simulator adapter: what the conformance suite needs of a chip to run the same C# on every target and see what
/// it did in the same words: the target, the pins its programs use there, its tolerances, a build of C# for it (the
/// build pipeline's, the same for every target), and a run of the image in its simulator with the stimulus given (pin
/// levels, serial input, analog inputs, devices on its buses), which comes back as a <see cref="ChipRun"/>: pin changes,
/// serial output, bus transfers, PWM periods and why it stopped.
/// </summary>
/// <remarks>
/// A chip whose tools are not on this machine, or whose runtime or simulator is not in ChipSharp yet, says why in
/// <see cref="Missing"/>, and its cases are skipped with that reason: a new chip gets its adapter first, and passes the
/// suite when its runtime does.
/// </remarks>
internal abstract class ChipSimulator
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly Lazy<TargetDescription> _description;

    protected ChipSimulator(string target)
    {
        Target = target;
        _description = new(() => Targets.Load(target));
    }

    /// <summary>The target, e.g. "pico".</summary>
    public string Target { get; }

    /// <summary>The target's file, merged.</summary>
    public TargetDescription Description => _description.Value;

    /// <summary>
    /// Whether the target's file is in ChipSharp: a chip's adapter can come before its target (the CH32V003's), and its
    /// cases are skipped until then.
    /// </summary>
    public bool TargetExists => Targets.Names.Contains(Target, StringComparer.OrdinalIgnoreCase);

    /// <summary>Null when programs build and run for this chip here; otherwise why not.</summary>
    public abstract string? Missing { get; }

    /// <summary>
    /// Null when a test that needs <paramref name="needs"/> (the hardware contract's guards) runs on this chip here;
    /// otherwise why not: <see cref="Missing"/>, or a part of the hardware the simulator does not model yet.
    /// </summary>
    public virtual string? MissingFor(IReadOnlyList<string> needs) => Missing;

    /// <summary>
    /// Null when the conformance case <paramref name="test"/> (its method's name), which needs <paramref name="needs"/>,
    /// runs on this chip here; otherwise why not: <see cref="MissingFor(IReadOnlyList{string})"/>, or a case whose
    /// program the chip has no room for.
    /// </summary>
    public virtual string? MissingFor(string test, IReadOnlyList<string> needs) => MissingFor(needs);

    /// <summary>
    /// The name of the suite's cases on this simulator (their one argument): the target's, or more for a second simulator of
    /// the same board ("esp32-devkitc+qemu").
    /// </summary>
    public virtual string CaseName => Target;

    /// <summary>
    /// Whether the conformance case <paramref name="test"/> (its method's name) is one for this simulator at all: a second
    /// simulator of a board that sees only part of the chip (QEMU, the console) has cases only for that part.
    /// </summary>
    public virtual bool Runs(string test) => true;

    public abstract ChipPins Pins { get; }

    public abstract ChipTolerances Tolerances { get; }

    /// <summary>The analog inputs' range; null for a chip without them.</summary>
    public virtual ChipAdc? Adc => null;

    /// <summary>The DAC's steps; null for a chip without one.</summary>
    public virtual ChipDac? Dac => null;

    /// <summary>The serial port Console.Write writes to.</summary>
    public virtual int ConsolePort => 0;

    /// <summary>
    /// Whether a failure says what happened on the console ("Unhandled exception. ..."): on every chip with a console, but
    /// the Padauk chips', whose failures say nothing (a message would take a word of program memory a character).
    /// </summary>
    public virtual bool SaysWhyItFails => Description.HasConsole;

    /// <summary>
    /// True when the target has <paramref name="need"/>: "chip" (every chip), a capability (true, or a number above 0),
    /// or an event of its interrupts table ("interrupts.timer"), as the hardware contract's guards say; a target not in
    /// ChipSharp yet has only "chip".
    /// </summary>
    public bool Has(string need) => need == "chip" || (TargetExists && HardwareContract.Has(Description, need));

    /// <summary>
    /// <paramref name="source"/> (C# with ChipSharp.Hardware) compiled and built for the target by the build pipeline,
    /// as <c>chipsharp build -t</c> does, in <paramref name="folder"/>: the image's path (.uf2, .hex).
    /// </summary>
    public virtual string Build(string source, string name, string folder)
    {
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = Target,
            TargetsFolder = TargetsFolderFor(folder),
            OutputFolder = Path.Combine(folder, Target),
        }).OutputPath;
    }

    /// <summary>The folder of target files a build in <paramref name="folder"/> reads: the shipped ones.</summary>
    protected virtual string TargetsFolderFor(string folder) => Path.Combine(AppContext.BaseDirectory, "targets");

    /// <summary>Runs <paramref name="image"/> in the chip's simulator with <paramref name="stimulus"/>.</summary>
    public abstract Task<ChipRun> RunAsync(string image, ChipStimulus stimulus);

    public override string ToString() => CaseName;

    /// <summary>
    /// A time as the simulators' options take it, e.g. "@12.5ms", to the nanosecond (a serial line's edges, a bit apart);
    /// nothing for the start.
    /// </summary>
    protected static string At(double? milliseconds) =>
        milliseconds is { } at ? "@" + at.ToString("0.######", CultureInfo.InvariantCulture) + "ms" : "";

    /// <summary>Bytes as the simulators' --send takes them: each as \xHH.</summary>
    protected static string Escaped(byte[] bytes) => string.Concat(bytes.Select(b => $"\\x{b:x2}"));
}
