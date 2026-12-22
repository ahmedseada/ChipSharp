using System.Globalization;

namespace ChipSharp.Simulators;

/// <summary>
/// What a pin does, as the simulators print it: an input (with its pull-up, its pull-down or neither), or an output, low
/// or high.
/// </summary>
public enum PinState
{
    Input,
    InputPullUp,
    Low,
    High,
    InputPullDown,
}

/// <summary>
/// A GPIO port of up to 8 pins (PA0-PA7, ...), as the chip's registers set it up: each pin an input, with its pull-up,
/// its pull-down (on a chip that has them) or neither, or an output, push-pull or open-drain (released when it outputs
/// 1); a peripheral can drive a pin itself (a timer's PWM output). From outside, an --input drives a pin's level, and an
/// input follows it; a pin nothing drives reads high with its pull-up, else low (its pull-down's level, or a floating
/// pin's as the simulators take it). Every change of what a pin does is printed ("PA3 high", "PA3 input pull-up",
/// "GPIO4 input pull-down"), but a pin a timer drives is
/// measured instead: a line for each PWM period that differs from the one before, as tools/avr-sim does.
/// <para>
/// A chip whose GPIO is a model of its own (rp2040js's, avr8js's) gives its pins through <see cref="IExternalPins"/>
/// instead: the port then has no registers of its own and prints nothing; it is how the devices reach those pins.
/// </para>
/// </summary>
public sealed class GpioPort
{
    private readonly SimulatedChip _chip;
    private readonly IExternalPins? _external;
    private readonly IReadOnlyList<string?>? _names;
    private readonly PinState[] _states = new PinState[8];
    private readonly PwmMeter?[] _meters = new PwmMeter?[8];

    /// <summary>
    /// A port named <paramref name="letter"/>, with the pins of <paramref name="pins"/> (a bit each); on a chip that
    /// numbers its pins instead (GPIO0, GPIO1, ...), <paramref name="firstGpio"/> is the number of the port's bit 0.
    /// </summary>
    public GpioPort(SimulatedChip chip, char letter, byte pins, int? firstGpio = null)
    {
        _chip = chip;
        Letter = letter;
        Pins = pins;
        FirstGpio = firstGpio;
    }

    /// <summary>
    /// A port whose pins are the chip's own model's (<paramref name="external"/>): their levels and states are its, an
    /// input from outside goes to it (<see cref="DriveFromOutside"/>), and the chip says when a pin changes
    /// (<see cref="ExternalChanged"/>; <see cref="Update"/> works every level out again, once the model is there).
    /// Nothing is printed (<see cref="Quiet"/>: every pin): the chip prints its pins' changes itself.
    /// <paramref name="names"/> names the pins as the board does (the Uno's D13, A0), by bit, instead of PA3 or GPIOn; a
    /// pin with none there keeps the port's name.
    /// </summary>
    public GpioPort(SimulatedChip chip, char letter, byte pins, int? firstGpio, IExternalPins external,
        IReadOnlyList<string?>? names = null)
        : this(chip, letter, pins, firstGpio)
    {
        ArgumentNullException.ThrowIfNull(external);
        _external = external;
        _names = names;
        Quiet = 0xFF;
    }

    /// <summary>The chip the port is on.</summary>
    internal SimulatedChip Chip => _chip;

    /// <summary>The port's letter: 'A' for PA0-PA7.</summary>
    public char Letter { get; }

    /// <summary>The pins the chip has (a bit each).</summary>
    public byte Pins { get; }

    /// <summary>What the program outputs on each pin (ODR, PA).</summary>
    public byte Output { get; set; }

    /// <summary>Which pins are outputs (DDR, PAC).</summary>
    public byte Direction { get; set; }

    /// <summary>Which outputs drive high as well as low; the others are open-drain. Every pin unless the chip says.</summary>
    public byte PushPull { get; set; } = 0xFF;

    /// <summary>Which inputs have their pull-up on.</summary>
    public byte PullUp { get; set; }

    /// <summary>Which inputs have their pull-down on (a pull-up on too wins).</summary>
    public byte PullDown { get; set; }

    /// <summary>Which pins a peripheral drives itself (a timer's output), whatever the registers above say.</summary>
    public byte PeripheralDriven { get; private set; }

    /// <summary>The levels the peripheral drives those pins at.</summary>
    public byte PeripheralLevel { get; private set; }

    /// <summary>Which pins an --input drives from outside.</summary>
    public byte OutsideDriven { get; private set; }

    /// <summary>The levels it drives them at.</summary>
    public byte OutsideLevel { get; private set; }

    /// <summary>Every pin's level, as the program reads it (IDR, PA): 1 high.</summary>
    public byte Levels { get; private set; }

    /// <summary>
    /// Pins whose changes are not printed, neither as a level nor as PWM: a device on the pin says what it reads of them
    /// instead (a --pin chain of WS2812 LEDs, whose line changes a million times a second).
    /// </summary>
    public byte Quiet { get; set; }

    /// <summary>Called when a pin's level changes (the bit, whether it is high now), after the change is printed.</summary>
    public Action<int, bool>? LevelChanged { get; set; }

    /// <summary>
    /// Called when what a pin does changes (the bit, its state now: an output low or high, an input and its pull), once
    /// <see cref="Update"/> has worked out the levels and told their changes, on a port with registers of its own: a device
    /// that takes a pin's state, not only its level, listens to it (a TM1638 board's DIO, open drain: the program drives it
    /// low or lets it go, whatever its level).
    /// </summary>
    public event Action<int, PinState>? StateChanged;

    /// <summary>The GPIO number of bit 0, on a chip that numbers its pins; null on one that names them by port (PA3).</summary>
    public int? FirstGpio { get; }

    /// <summary>A pin's name: "PA3", or "GPIO11" on a chip that numbers its pins (or the board's name, when given).</summary>
    public string PinName(int bit) => _names is { } names && bit < names.Count && names[bit] is { } name ? name : FirstGpio is { } first
        ? $"GPIO{(first + bit).ToString(CultureInfo.InvariantCulture)}"
        : $"P{Letter}{bit.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>What a pin does now.</summary>
    public PinState State(int bit) => _external?.State(bit) ?? _states[bit];

    /// <summary>
    /// The chip's own model says a pin changed (a port made with <see cref="IExternalPins"/>): the levels are worked out
    /// again, and the pin's change goes to those who watch it (<see cref="LevelChanged"/>,
    /// <see cref="SimulatedChip.PinLevelChanged"/>), with its level now.
    /// </summary>
    public void ExternalChanged(int bit)
    {
        if (_external is null)
        {
            throw new InvalidOperationException($"port {Letter} has registers of its own: Update works its pins out.");
        }

        Levels = ExternalLevels();
        var high = (Levels & (1 << bit)) != 0;
        LevelChanged?.Invoke(bit, high);
        _chip.OnPinLevelChanged(this, bit, high);
    }

    /// <summary>Drives a pin from outside, as an --input does (the chip's own model's input, on a port made with <see cref="IExternalPins"/>).</summary>
    public void DriveFromOutside(int bit, bool high)
    {
        if (_external is not null)
        {
            _external.Drive(bit, high);
            return;
        }

        OutsideDriven |= (byte)(1 << bit);
        OutsideLevel = (byte)(high ? OutsideLevel | (1 << bit) : OutsideLevel & ~(1 << bit));
        Update();
    }

    /// <summary>
    /// A peripheral drives a pin (<paramref name="drives"/>), at <paramref name="high"/>; its edges are measured as PWM,
    /// with periods of about <paramref name="periodTicks"/> until one is measured. Not driving it gives it back to the port.
    /// </summary>
    public void DriveFromPeripheral(int bit, bool drives, bool high, long periodTicks)
    {
        if (_external is not null)
        {
            throw new InvalidOperationException($"port {Letter}'s pins are the chip's own model's: its peripherals drive them there.");
        }

        var mask = (byte)(1 << bit);
        if (!drives)
        {
            if ((PeripheralDriven & mask) != 0)
            {
                PeripheralDriven &= (byte)~mask;
                _meters[bit]?.Stop();
                _meters[bit] = null;
                _states[bit] = (PinState)(-1); // printed again, whatever it is
            }

            Update();
            return;
        }

        PeripheralDriven |= mask;
        PeripheralLevel = (byte)(high ? PeripheralLevel | mask : PeripheralLevel & ~mask);
        if ((Quiet & mask) == 0)
        {
            (_meters[bit] ??= new PwmMeter(_chip, PinName(bit))).ExpectedPeriod = Math.Max(periodTicks, 1) * TickNanoseconds;
        }

        Update();
    }

    /// <summary>Works out every pin's level and state from the registers and what drives them; prints what changed.</summary>
    public void Update()
    {
        if (_external is not null)
        {
            Levels = ExternalLevels();
            return;
        }

        byte levels = 0;
        byte states = 0; // the pins whose state changed
        for (var bit = 0; bit < 8; bit++)
        {
            var mask = 1 << bit;
            if ((Pins & mask) == 0)
            {
                continue;
            }

            PinState state;
            bool high;
            if ((PeripheralDriven & mask) != 0)
            {
                high = (PeripheralLevel & mask) != 0;
                state = high ? PinState.High : PinState.Low;
            }
            else if ((Direction & mask) != 0 && ((PushPull & mask) != 0 || (Output & mask) == 0))
            {
                high = (Output & mask) != 0;
                state = high ? PinState.High : PinState.Low;
            }
            else
            {
                var pullUp = (Direction & mask) == 0 && (PullUp & mask) != 0;
                var pullDown = !pullUp && (Direction & mask) == 0 && (PullDown & mask) != 0;
                state = pullUp ? PinState.InputPullUp : pullDown ? PinState.InputPullDown : PinState.Input;
                high = (OutsideDriven & mask) != 0 ? (OutsideLevel & mask) != 0 : pullUp;
            }

            levels |= (byte)(high ? mask : 0);
            if (state != _states[bit])
            {
                _states[bit] = state;
                states |= (byte)mask;
                if (_meters[bit] is { } meter)
                {
                    meter.Edge(high);
                }
                else if ((Quiet & mask) == 0)
                {
                    _chip.Print($"{PinName(bit)} {Text(state)}");
                }
            }
        }

        var changed = (byte)(levels ^ Levels);
        Levels = levels;
        for (var bit = 0; changed != 0 && bit < 8; bit++)
        {
            if ((changed & (1 << bit)) != 0)
            {
                LevelChanged?.Invoke(bit, (levels & (1 << bit)) != 0);
                _chip.OnPinLevelChanged(this, bit, (levels & (1 << bit)) != 0);
            }
        }

        for (var bit = 0; states != 0 && bit < 8; bit++)
        {
            if ((states & (1 << bit)) != 0)
            {
                StateChanged?.Invoke(bit, _states[bit]);
            }
        }
    }

    // The levels of the pins of a port made with IExternalPins, as its chip's model gives them.
    private byte ExternalLevels()
    {
        byte levels = 0;
        for (var bit = 0; bit < 8; bit++)
        {
            if ((Pins & (1 << bit)) != 0 && _external!.Level(bit))
            {
                levels |= (byte)(1 << bit);
            }
        }

        return levels;
    }

    // A tick of the 16 MHz base clock, in nanoseconds: what DriveFromPeripheral's periods count.
    private const double TickNanoseconds = 1e9 / SimulatedChip.TicksPerSecond;

    /// <summary>A pin state as lines print it.</summary>
    public static string Text(PinState state) => state switch
    {
        PinState.Low => "low",
        PinState.High => "high",
        PinState.InputPullUp => "input pull-up",
        PinState.InputPullDown => "input pull-down",
        _ => "input",
    };

    /// <summary>
    /// A PWM output's edges, measured: a whole period (rising edge to rising edge, high until the falling edge between)
    /// is printed when it differs from the one before ("PB4 PWM 1000.00 Hz, duty 25.00% (250.00 us high)"); no edge for
    /// 2.5 periods (rounded down to a tick of the base clock) is printed as "PB4 PWM steady low" (or high). Its times are
    /// the chip's nanoseconds, each edge's at the tick it came at.
    /// </summary>
    private sealed class PwmMeter(SimulatedChip chip, string name)
    {
        private double? _rise;
        private double? _fall;
        private double _period;
        private bool _high;
        private string? _printed;
        private int _version;

        /// <summary>The period the timer's registers give now, in nanoseconds: 2.5 of it (or of the one measured, the longer) without an edge is steady.</summary>
        public double ExpectedPeriod { get; set; }

        public void Edge(bool high)
        {
            _high = high;
            // the edge's tick, in nanoseconds (the chip's nanoseconds, a whole number of ticks)
            var now = Math.Round(chip.Nanoseconds / TickNanoseconds) * TickNanoseconds;
            if (high && _rise is { } rise && _fall is { } fall && fall > rise)
            {
                _period = now - rise;
                var hertz = 1e9 / _period;
                var duty = 100.0 * (fall - rise) / _period;
                var microseconds = (fall - rise) / 1000;
                Say(string.Create(CultureInfo.InvariantCulture,
                    $"{hertz:F2} Hz, duty {duty:F2}% ({microseconds:F2} us high)"));
            }

            if (high)
            {
                _rise = now;
            }
            else
            {
                _fall = now;
            }

            var version = ++_version;
            chip.Schedule(Math.Floor(2.5 * Math.Max(_period, ExpectedPeriod) / TickNanoseconds) * TickNanoseconds, () =>
            {
                if (version == _version)
                {
                    Say($"steady {(_high ? "high" : "low")}");
                    _rise = null; // the next period starts with the next rising edge
                    _fall = null;
                }
            });
        }

        public void Stop() => _version++;

        private void Say(string text)
        {
            if (text != _printed)
            {
                chip.Print($"{name} PWM {text}");
                _printed = text;
            }
        }
    }
}

/// <summary>
/// The pins of a port whose chip has a GPIO model of its own (rp2040js's, avr8js's), for a <see cref="GpioPort"/> made
/// with it: each pin's level and state as the model has them, and an input from outside into the model (rp2040js's
/// setInputValue, avr8js's setPin).
/// </summary>
public interface IExternalPins
{
    /// <summary>The pin's level now: true high.</summary>
    bool Level(int bit);

    /// <summary>What the pin does now (an output low or high, an input and its pull).</summary>
    PinState State(int bit);

    /// <summary>Drives the pin from outside, at <paramref name="high"/>, as an --input does.</summary>
    void Drive(int bit, bool high);
}
