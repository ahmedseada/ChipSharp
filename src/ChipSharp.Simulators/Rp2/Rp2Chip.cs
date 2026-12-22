// ChipSharp's own (W6e P2): the seam that puts an RP2 chip (rp2040js's RP2040, ported in Rp2040/; rp2350js's RP2350
// later) on chipsim's shared device layer (Devices/), as tools/rp2040-sim/run.mjs and devices/buses.mjs hand rp2040js's
// clock, pins and buses to the devices of devices/catalog.mjs.

using System.Globalization;
using ChipSharp.Simulators.Devices;
using ChipSharp.Simulators.Rp2040;

namespace ChipSharp.Simulators.Rp2;

/// <summary>
/// What <see cref="Rp2Chip"/> needs of an RP2 chip's model: its clock's time and alarms, its GPIO pins (rp2040js's
/// GPIOPin: its value, the level outside its pad, an input from outside, its listeners), its clocks, its I2C and SPI
/// controllers. rp2040js's RP2040 gives it through <see cref="Rp2040Model"/>; rp2350js's RP2350 will give it the same way.
/// </summary>
public interface IRp2Model
{
    /// <summary>The chip's name, as messages give it: "RP2040".</summary>
    string Name { get; }

    /// <summary>The clock's time in nanoseconds (rp2040js's clock.nanos): inside an alarm's callback, the alarm's time.</summary>
    double Nanos { get; }

    /// <summary>
    /// An alarm of the chip's clock (rp2040js's clock.createAlarm(callback)), whose Schedule(nanos) runs the callback that
    /// many nanoseconds from now, in the clock's order (an alarm scheduled for a time others are due at runs before them);
    /// <paramref name="signal"/> marks it as a signal's (rp2040-sim's pin-waves.mjs: alarm.signal), which does not keep a
    /// sleeping program running.
    /// </summary>
    IAlarm CreateAlarm(Action callback, bool signal);

    /// <summary>How many GPIO pins the chip has (GPIO0 to GPIOn-1).</summary>
    int GpioCount { get; }

    /// <summary>What the pin does now (rp2040js's gpio[pin].value).</summary>
    GPIOPinState PinState(int pin);

    /// <summary>The level outside the pin's pad (rp2040js's gpio[pin].rawInputValue): what an input from outside set.</summary>
    bool RawInputValue(int pin);

    /// <summary>Drives the pin's pad from outside (rp2040js's gpio[pin].setInputValue).</summary>
    void SetInputValue(int pin, bool high);

    /// <summary>Whether the pin's function is its PWM slice's (rp2040js's gpio[pin].functionSelect === FUNCTION_PWM).</summary>
    bool IsPwmOutput(int pin);

    /// <summary>Calls <paramref name="listener"/> at each change of what the pin does (rp2040js's gpio[pin].addListener).</summary>
    void AddPinListener(int pin, GPIOPinListener listener);

    /// <summary>clk_sys in hertz (rp2040js's clkSys).</summary>
    double ClkSys { get; }

    /// <summary>clk_peri in hertz (rp2040js's clkPeri).</summary>
    double ClkPeri { get; }

    /// <summary>The I2C controllers, by number.</summary>
    IReadOnlyList<IRp2I2c> I2c { get; }

    /// <summary>The SPI controllers, by number.</summary>
    IReadOnlyList<IRp2Spi> Spi { get; }

    /// <summary>The SRAM, from its first address.</summary>
    byte[] Ram { get; }

    /// <summary>The core's program counter.</summary>
    int ProgramCounter { get; }
}

/// <summary>
/// What devices/buses.mjs uses of an I2C controller (rp2040js's RPI2C): its user callbacks, which it answers through the
/// Complete methods, and its SCL counts, which give the bus's clock.
/// </summary>
public interface IRp2I2c
{
    Action<bool> OnStart { get; set; }

    Action<int, I2CMode> OnConnect { get; set; }

    Action<uint> OnWriteByte { get; set; }

    Action<bool> OnReadByte { get; set; }

    Action OnStop { get; set; }

    uint SclHighPeriod { get; }

    uint SclLowPeriod { get; }

    void CompleteStart();

    void CompleteConnect(bool ack, int nackByte = 0);

    void CompleteWrite(bool ack);

    void CompleteRead(uint value);

    void CompleteStop();
}

/// <summary>
/// What devices/buses.mjs uses of an SPI controller (rp2040js's RPSPI): its user callback, which it answers through
/// CompleteTransmit, and SSPCR0 and CPSDVSR, which give the bus's mode and clock.
/// </summary>
public interface IRp2Spi
{
    Action<uint> OnTransmit { get; set; }

    uint Control0 { get; }

    uint ClockDivisor { get; }

    void CompleteTransmit(uint rxValue);
}

/// <summary>rp2040js's RP2040 as <see cref="Rp2Chip"/> needs it.</summary>
public sealed class Rp2040Model(RP2040 mcu) : IRp2Model
{
    public string Name => "RP2040";

    public double Nanos => mcu.Clock.Nanos;

    public IAlarm CreateAlarm(Action callback, bool signal)
    {
        var alarm = mcu.Clock.CreateAlarm(callback);
        if (alarm is ClockAlarm clockAlarm)
        {
            clockAlarm.Signal = signal;
        }

        return alarm;
    }

    public int GpioCount => mcu.Gpio.Length;

    public GPIOPinState PinState(int pin) => mcu.Gpio[pin].Value;

    // rawInputValue is the GPIO's private field; its STATUS register's INFROMPAD (bit 17) is that bit (gpio-pin.ts's status)
    public bool RawInputValue(int pin) => (mcu.Gpio[pin].Status & (1 << 17)) != 0;

    public void SetInputValue(int pin, bool high) => mcu.Gpio[pin].SetInputValue(high);

    public bool IsPwmOutput(int pin) => mcu.Gpio[pin].FunctionSelect == GPIOPin.FUNCTION_PWM;

    public void AddPinListener(int pin, GPIOPinListener listener) => mcu.Gpio[pin].AddListener(listener);

    public double ClkSys => mcu.ClkSys;

    public double ClkPeri => mcu.ClkPeri;

    public IReadOnlyList<IRp2I2c> I2c => mcu.I2c;

    public IReadOnlyList<IRp2Spi> Spi => mcu.Spi;

    public byte[] Ram => mcu.Sram;

    public int ProgramCounter => unchecked((int)mcu.Core.PC);
}

/// <summary>
/// An RP2 chip on chipsim's shared device layer: a <see cref="SimulatedChip"/> whose time is the chip's own clock
/// (<see cref="IRp2Model.Nanos"/>, its alarms for <see cref="Schedule"/>), whose ports are the chip's GPIO pins (GPIO0 to
/// GPIO7 the first port, and so on, named GPIOn), whose I2C and SPI buses are the chip's controllers' (wired by
/// <see cref="Rp2Buses"/>, as devices/buses.mjs wires them), and whose analog inputs are the ADC's GPIO26 to GPIO29. It
/// runs no instruction itself: the runner (<see cref="Rp2040Run"/>) runs run.mjs's main loop; it prints with run.mjs's
/// times. A pin a device drives from outside is driven as run.mjs's --input drives it (<see cref="Drive"/>: in
/// <see cref="Driven"/>, then setInputValue).
/// </summary>
public sealed class Rp2Chip : SimulatedChip
{
    private readonly IRp2Model _model;
    private readonly int _imageBytes;
    private readonly GpioPort[] _ports;
    private readonly I2cBus[] _i2c;
    private readonly SpiBus[] _spi;
    private readonly AnalogInputs _analog;
    private readonly Dictionary<Action, IAlarm> _alarms = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The chip of <paramref name="model"/>, its image <paramref name="imageBytes"/> long; each line it prints goes to
    /// <paramref name="log"/> with its time.
    /// </summary>
    public Rp2Chip(IRp2Model model, int imageBytes, Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(model);
        _model = model;
        _imageBytes = imageBytes;
        Log = log;
        _ports = new GpioPort[(model.GpioCount + 7) / 8];
        for (var index = 0; index < _ports.Length; index++)
        {
            var pins = Math.Min(8, model.GpioCount - 8 * index);
            _ports[index] = new GpioPort(this, (char)('A' + index), (byte)((1 << pins) - 1), 8 * index, new Pins(this, 8 * index));
        }

        _i2c = [.. model.I2c.Select((_, bus) => new I2cBus($"I2C{bus.ToString(CultureInfo.InvariantCulture)}", Print))];
        _spi = [.. model.Spi.Select((_, bus) => new SpiBus($"SPI{bus.ToString(CultureInfo.InvariantCulture)}", Print))];
        _analog = new AnalogInputs(["GPIO26", "GPIO27", "GPIO28", "GPIO29"], 3.3, 4096);
    }

    /// <summary>The chip's model.</summary>
    public IRp2Model Model => _model;

    /// <summary>
    /// The pins driven from outside (run.mjs's driven: an --input's, a device's), from their first drive on: the runner
    /// leaves them alone, where it has an undriven input follow its pad's pull.
    /// </summary>
    public HashSet<int> Driven { get; } = [];

    /// <summary>
    /// The pins whose changes go to the devices only while the chip drives them, high or low, and not as a PWM output: a
    /// --pin chain's, the --lcd's (run.mjs hands them its listener's High and Low states, after pwmEdge).
    /// </summary>
    public HashSet<int> DevicePins { get; } = [];

    /// <summary>
    /// The pins whose changes go to the devices only when their level changes (driven high, or not driven low with a high
    /// outside): the Padauk socket's (padauk-socket.mjs's attachPadaukRp2 listens to them so).
    /// </summary>
    public HashSet<int> LevelPins { get; } = [];

    public override string Name => _model.Name;

    public override IReadOnlyList<GpioPort> Ports => _ports;

    public override int ImageBytes => _imageBytes;

    public override byte[] Ram => _model.Ram;

    public override int ProgramCounter => _model.ProgramCounter;

    public override IReadOnlyList<I2cBus> I2cBuses => _i2c;

    public override IReadOnlyList<SpiBus> SpiBuses => _spi;

    /// <summary>The ADC's inputs on GPIO26 to GPIO29, 0 to 3.3 V reading 0 to 4095 (the Pico's: ADC_VREF is its 3.3 V).</summary>
    public override AnalogInputs Analog => _analog;

    /// <summary>The chip's clock's time (run.mjs's devices take clock.nanos).</summary>
    public override double Nanoseconds => _model.Nanos;

    /// <summary>The chip's clock's time: inside an alarm's callback, the alarm's own (rp2040js's tick sets it).</summary>
    public override double EventNanoseconds => _model.Nanos;

    /// <summary>run.mjs's milliseconds(clock.nanos): "[   12.000 ms]", toFixed's rounding.</summary>
    public override string Timestamp() => Milliseconds(_model.Nanos);

    /// <summary>run.mjs's milliseconds(nanos).</summary>
    public static string Milliseconds(double nanos) => $"[{JsText.Fixed(nanos / 1e6, 3).PadLeft(10)} ms]";

    /// <summary>
    /// An alarm of the chip's clock, scheduled <paramref name="nanoseconds"/> from now as rp2040js's alarm.schedule takes
    /// it (the time not rounded, not moved on: a time already past runs at the clock's next tick), marked as a signal's
    /// when <paramref name="signal"/> (ClockAlarm.Signal: pin-waves.mjs's onlySignals).
    /// </summary>
    public override void Schedule(double nanoseconds, Action action, bool signal = false)
    {
        ArgumentNullException.ThrowIfNull(action);
        IAlarm alarm = null!;
        alarm = _model.CreateAlarm(() =>
        {
            if (_alarms.TryGetValue(action, out var scheduled) && ReferenceEquals(scheduled, alarm))
            {
                _alarms.Remove(action);
            }

            action();
        }, signal);
        _alarms[action] = alarm;
        alarm.Schedule(nanoseconds);
    }

    /// <summary>An alarm due now: it runs at the clock's next tick (the end of the instruction running now).</summary>
    public override void RunSoon(Action action) => Schedule(0, action);

    /// <summary>
    /// False: an RP2 chip runs through its runner's loop on its clock (<see cref="Step"/> is never called), so an event
    /// put in <see cref="SimulatedChip.At"/>'s queue would never happen; Schedule and RunSoon go to the clock instead.
    /// </summary>
    protected override bool RunsTickEvents => false;

    /// <summary>The alarm <see cref="Schedule"/> made for <paramref name="action"/> is cancelled: it leaves the clock's list.</summary>
    public override void Unschedule(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (_alarms.Remove(action, out var alarm))
        {
            alarm.Cancel();
        }
    }

    /// <summary>devices/buses.mjs's chip select: mcu.gpio[select].value === GPIOPinState.Low.</summary>
    public override bool DrivenLow(GpioPort port, int bit) => _model.PinState(Gpio(port, bit)) == GPIOPinState.Low;

    /// <summary>devices/buses.mjs's pins.level and run.mjs's waves' level: mcu.gpio[pin].value === GPIOPinState.High.</summary>
    public override bool DrivenHigh(GpioPort port, int bit) => _model.PinState(Gpio(port, bit)) == GPIOPinState.High;

    /// <summary>A pin by its number ("17") or its name ("GPIO17"), as the options take it; null when the chip has none.</summary>
    public override (GpioPort Port, int Bit)? FindPin(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var digits = name.StartsWith("GPIO", StringComparison.OrdinalIgnoreCase) ? name[4..] : name;
        return digits.Length is > 0 and <= 2 && digits.All(char.IsAsciiDigit) &&
            int.Parse(digits, CultureInfo.InvariantCulture) is var pin && pin < _model.GpioCount ? Pin(pin) : null;
    }

    /// <summary>A pin by its number or name; a <see cref="UsageException"/> when the chip has none.</summary>
    public (GpioPort Port, int Bit) Pin(string text) =>
        FindPin(text) ?? throw new UsageException($"the {Name} has no pin {text}.");

    /// <summary>GPIO<paramref name="pin"/>'s port and bit.</summary>
    public (GpioPort Port, int Bit) Pin(int pin) => (_ports[pin / 8], pin % 8);

    /// <summary>run.mjs's drive(pin, high): the pin is driven from outside from now on (<see cref="Driven"/>), at that level.</summary>
    public void Drive(int pin, bool high)
    {
        Driven.Add(pin);
        _model.SetInputValue(pin, high);
        Pin(pin).Port.Update(); // (the port's levels, which the shared devices read, follow the pin's input)
    }

    /// <summary>
    /// A pin's level as the devices see it: driven high, or not driven low with a high outside its pad (padauk-socket.mjs's
    /// level: the programmer's when it drives the pin, else what is outside it).
    /// </summary>
    public bool Level(int pin)
    {
        var state = _model.PinState(pin);
        return state == GPIOPinState.High || (state != GPIOPinState.Low && _model.RawInputValue(pin));
    }

    /// <summary>
    /// Adds to each pin the listener that hands its changes to the devices that watch pins (through
    /// <see cref="GpioPort.ExternalChanged"/>: a latch, a chip select, a --pin chain, the --lcd, the Padauk socket), in
    /// the order their attaching subscribed. The runner calls it right after adding run.mjs's own listener, so that each
    /// pin's devices hear of a change after run.mjs has printed it, as buses.mjs's and padauk-socket.mjs's listeners come
    /// after run.mjs's: a pin of <see cref="DevicePins"/> only for High and Low while it is no PWM output, one of
    /// <see cref="LevelPins"/> at each change of its <see cref="Level"/>, any other at every change.
    /// </summary>
    public void ListenToPins()
    {
        for (var pin = 0; pin < _model.GpioCount; pin++)
        {
            var index = pin;
            var (port, bit) = Pin(index);
            var level = false;
            _model.AddPinListener(index, (state, _) =>
            {
                if (DevicePins.Contains(index))
                {
                    if ((state == GPIOPinState.High || state == GPIOPinState.Low) && !_model.IsPwmOutput(index))
                    {
                        port.ExternalChanged(bit);
                    }

                    return;
                }

                if (LevelPins.Contains(index))
                {
                    var now = Level(index);
                    if (now != level)
                    {
                        level = now;
                        port.ExternalChanged(bit);
                    }

                    return;
                }

                port.ExternalChanged(bit);
            });
        }
    }

    /// <summary>
    /// Not used: an RP2 chip runs through its runner's main loop (run.mjs's), whose time is the chip's clock;
    /// <see cref="SimulatedChip.Run"/>'s tick loop would give other output.
    /// </summary>
    protected override void Step(long limit) =>
        throw new NotSupportedException("an RP2 chip runs through its runner, as tools/rp2040-sim/run.mjs's main loop");

    private static int Gpio(GpioPort port, int bit)
    {
        ArgumentNullException.ThrowIfNull(port);
        return port.FirstGpio!.Value + bit;
    }

    private static PinState Shared(GPIOPinState state) => state switch
    {
        GPIOPinState.Low => PinState.Low,
        GPIOPinState.High => PinState.High,
        GPIOPinState.InputPullUp => PinState.InputPullUp,
        GPIOPinState.InputPullDown => PinState.InputPullDown,
        _ => PinState.Input,
    };

    // A port's pins as the devices see them: each pin's level (Level), what it does, and a drive from outside (Drive).
    private sealed class Pins(Rp2Chip chip, int first) : IExternalPins
    {
        public bool Level(int bit) => chip.Level(first + bit);

        public PinState State(int bit) => Shared(chip._model.PinState(first + bit));

        public void Drive(int bit, bool high) => chip.Drive(first + bit, high);
    }
}
