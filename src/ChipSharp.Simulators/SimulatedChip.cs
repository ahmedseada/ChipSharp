using System.Globalization;

namespace ChipSharp.Simulators;

/// <summary>
/// What a program did that the chip cannot do (an instruction it does not have, an address with no memory, a stack past
/// the end of RAM): the run stops there as a failure, with this message.
/// </summary>
public sealed class ProgramFault(string message) : Exception(message);

/// <summary>
/// A simulated chip: its CPU, memories and peripherals, and the simulated time. Time is counted in ticks of a 16 MHz
/// base clock (62.5 ns), which both chips' clocks divide (the STM8S103's HSI is 16 MHz, the PFS154's IHRC too); a CPU
/// cycle is as many ticks as its clock divides that by. The chip prints what it does (pin changes, serial lines) with
/// the time, as tools/avr-sim/run.mjs does, through <see cref="Log"/>, and keeps a timeline of events: the inputs a
/// simulation gives (<see cref="At"/>), and the chip's own (a PWM output that went steady).
/// </summary>
public abstract class SimulatedChip
{
    /// <summary>The base clock: ticks a second.</summary>
    public const long TicksPerSecond = 16_000_000;

    private readonly PriorityQueue<(Action Action, bool External), (long Tick, long Order)> _events = new();
    private long _order;
    private int _externalEvents;
    private long _stepLimit = long.MaxValue;

    /// <summary>The simulated time, in ticks of <see cref="TicksPerSecond"/>.</summary>
    public long Ticks { get; protected set; }

    /// <summary>
    /// Sets the time for a moment, for what a peripheral prints while it catches up with an instruction's cycles: the
    /// tick its edge really came at, before the end of the instruction. The chip sets it back.
    /// </summary>
    internal void SetTime(long ticks) => Ticks = ticks;

    /// <summary>Why the run stopped (the program finished, or failed); null while it runs.</summary>
    public string? StopReason { get; private set; }

    /// <summary>Whether the run stopped because the program went wrong (a fault, a breakpoint, a watchdog reset).</summary>
    public bool Failed { get; private set; }

    /// <summary>Where the lines the chip prints go, each with its time (<see cref="Print"/>).</summary>
    public Action<string>? Log { get; set; }

    /// <summary>The chip's name, e.g. "PFS154".</summary>
    public abstract string Name { get; }

    /// <summary>The chip's GPIO ports.</summary>
    public abstract IReadOnlyList<GpioPort> Ports { get; }

    /// <summary>The serial port --send sends to, or null when the chip has none.</summary>
    public virtual ISerialInput? SerialInput => null;

    /// <summary>What the chip's serial port has written, or null when it has none.</summary>
    public virtual SerialMonitor? SerialOutput => null;

    /// <summary>Every serial port --send can send to (by its name: --send UART0=...), the default one (<see cref="SerialInput"/>) first.</summary>
    public virtual IReadOnlyList<ISerialInput> SerialInputs => SerialInput is { } input ? [input] : [];

    /// <summary>What every serial port has written, the default one (<see cref="SerialOutput"/>) first.</summary>
    public virtual IReadOnlyList<SerialMonitor> SerialOutputs => SerialOutput is { } output ? [output] : [];

    /// <summary>How many bytes of program memory the image filled.</summary>
    public abstract int ImageBytes { get; }

    /// <summary>The RAM, from data address 0.</summary>
    public abstract byte[] Ram { get; }

    /// <summary>The address of the next instruction, as the chip's listings give it (in bytes).</summary>
    public abstract int ProgramCounter { get; }

    /// <summary>
    /// Calls made before the instruction at an address (in bytes, as <see cref="ProgramCounter"/>) runs, e.g. for a test
    /// that reads a result whenever the program calls a function. Null for none.
    /// </summary>
    public IReadOnlyDictionary<int, Action<SimulatedChip>>? Hooks { get; set; }

    /// <summary>Told of every instruction the CPU runs (see <see cref="ICycleProfiler"/>); null for none.</summary>
    public ICycleProfiler? Profiler { get; set; }

    /// <summary>
    /// The simulated time in nanoseconds, as the devices on the chip's buses count it: here the ticks' time; a chip that
    /// keeps a time of its own (its CPU's cycles at its clock) gives that.
    /// </summary>
    public virtual double Nanoseconds => Ticks * 1e9 / TicksPerSecond;

    /// <summary>
    /// The time, in nanoseconds, the scheduled callback running now was due at (<see cref="EventTicks"/>'s), or
    /// <see cref="Nanoseconds"/> between callbacks: a device that times what a peripheral's event does takes this time.
    /// </summary>
    public virtual double EventNanoseconds => EventTicks * 1e9 / TicksPerSecond;

    /// <summary>
    /// The tick the event running now was scheduled for (<see cref="At"/>), or <see cref="Ticks"/> between events. An event
    /// runs once the instruction it falls in is done, a little after its tick: a device that times what a peripheral's
    /// event does (an edge of a bit stream) takes this time, the one the peripheral made it for.
    /// </summary>
    public long EventTicks => _eventTick ?? Ticks;

    private long? _eventTick;

    /// <summary>
    /// Called for every pin whose level changed, after the change is printed: its port, its bit, whether it is high now.
    /// The devices that watch a pin of the chip (a shift register's latch, a chip select) listen to it.
    /// </summary>
    public event Action<GpioPort, int, bool>? PinLevelChanged;

    /// <summary>
    /// Called when an analog output's voltage changes (the ESP32's DACs), with its pin ("GPIO25") and its volts, or null
    /// when it is off: the devices that follow a voltage the program sets (a Padauk socket's supplies) listen to it.
    /// </summary>
    public event Action<string, double?>? AnalogOutputChanged;

    /// <summary>The I2C buses the chip's controllers drive, by number, for --i2c; none unless the chip has them.</summary>
    public virtual IReadOnlyList<Devices.I2cBus> I2cBuses => [];

    /// <summary>The SPI buses the chip's controllers drive, by number, for --spi; none unless the chip has them.</summary>
    public virtual IReadOnlyList<Devices.SpiBus> SpiBuses => [];

    /// <summary>The analog inputs, by pin name, and the volts a reading of the full scale would be; null for none.</summary>
    public virtual Devices.AnalogInputs? Analog => null;

    /// <summary>
    /// The memory the chip keeps when the power goes, which a program writes (the CH32V003's flash, the ESP32-C5's SPI
    /// flash, the STM8S103's EEPROM), for --flash-file; null when the chip has none the simulator writes.
    /// </summary>
    public virtual byte[]? KeptMemory => null;

    /// <summary>
    /// Puts <paramref name="kept"/> (what <see cref="KeptMemory"/> was at the end of a run before) back, as the chip finds it
    /// after a reset: the image's own bytes stay as they are (it was flashed over them).
    /// </summary>
    public virtual void RestoreKeptMemory(byte[] kept)
    {
        ArgumentNullException.ThrowIfNull(kept);
        if (KeptMemory is { } memory)
        {
            kept.AsSpan(0, Math.Min(kept.Length, memory.Length)).CopyTo(memory);
        }
    }

    /// <summary>Whether events from outside (inputs, text to send) are still to come: what could wake a sleeping chip.</summary>
    protected bool InputsAhead => _externalEvents > 0;

    /// <summary>An alarm for a device: it runs <paramref name="callback"/> once each time it is scheduled, unless cancelled first.</summary>
    public Devices.DeviceAlarm CreateAlarm(Action callback) => new(this, callback);

    /// <summary>
    /// Runs <paramref name="action"/> once, <paramref name="nanoseconds"/> after <see cref="Nanoseconds"/> (none or less: as
    /// soon as the chip's time steps allow). Here the time is rounded to the nearest tick, a half up, and is at least one
    /// tick, as tools/avr-sim/run.mjs's clock rounds it to the CPU's cycles (Math.max(1, Math.round(...))): what
    /// <see cref="Devices.DeviceAlarm"/> has always done. <paramref name="signal"/> marks the alarm of a pin's wave or
    /// loop, or of a device's signal (pin-waves.mjs's alarm.signal): an alarm that must not keep a sleeping program
    /// running, which a chip that stops a sleeping program with only such alarms ahead takes into account; here it changes
    /// nothing (an alarm is not an input from outside, <see cref="At"/>'s external). Callbacks due at the same time may
    /// run in any order: a chip keeps its own (a new one before those already due, as rp2040js's clock).
    /// </summary>
    public virtual void Schedule(double nanoseconds, Action action, bool signal = false) =>
        At(Ticks + Math.Max(1, (long)Devices.JsText.Round(nanoseconds * TicksPerSecond / 1e9)), action);

    /// <summary>Runs <paramref name="action"/> once the instruction running now is done (here at this tick).</summary>
    public virtual void RunSoon(Action action) => At(Ticks, action);

    /// <summary>
    /// <paramref name="action"/>, given to <see cref="Schedule"/> and not run yet, will not run: a cancelled alarm
    /// (<see cref="Devices.DeviceAlarm.Cancel"/>). Here it stays among the events and runs as nothing (the alarm sees it
    /// was cancelled); a chip whose events take turns (avr8js's clock runs one an instruction) takes it out.
    /// </summary>
    public virtual void Unschedule(Action action)
    {
    }

    /// <summary>
    /// Whether the chip drives the pin low now, for a device that takes a low pin as "selected" (an SPI chip select):
    /// here its level is low. A chip whose pins say more than a level (an output, an input and its pull) asks its own.
    /// </summary>
    public virtual bool DrivenLow(GpioPort port, int bit)
    {
        ArgumentNullException.ThrowIfNull(port);
        return (port.Levels & (1 << bit)) == 0;
    }

    /// <summary>
    /// Whether the chip drives the pin high now, for a device that reads a pin of the chip's (a display's DC, a latch's
    /// rising edge): here its level is high. A chip whose pins say more than a level asks its own.
    /// </summary>
    public virtual bool DrivenHigh(GpioPort port, int bit)
    {
        ArgumentNullException.ThrowIfNull(port);
        return (port.Levels & (1 << bit)) != 0;
    }

    internal void OnPinLevelChanged(GpioPort port, int bit, bool high) => PinLevelChanged?.Invoke(port, bit, high);

    internal void OnAnalogOutputChanged(string pin, double? volts) => AnalogOutputChanged?.Invoke(pin, volts);

    /// <summary>The tick of the next event, or <see cref="long.MaxValue"/>.</summary>
    protected long NextEventTick => _events.TryPeek(out _, out var key) ? key.Tick : long.MaxValue;

    /// <summary>
    /// The tick the running <see cref="Step"/> must stop at: the limit <see cref="Run"/> gave it (the next event, or the
    /// run's end), pulled in when an event for an earlier tick is queued meanwhile (<see cref="At"/>: a peripheral's, from a
    /// register write the step made). A chip whose step runs many instructions checks it after each, so that every event
    /// runs on time, not when something else ends the step.
    /// </summary>
    protected long StepLimit => _stepLimit;

    /// <summary>
    /// Runs <paramref name="action"/> at <paramref name="tick"/> (or as soon as the current instruction is done, when that
    /// has passed). <paramref name="external"/>: an event from outside the chip, which can wake it (an input, a byte sent).
    /// The running step stops by then (<see cref="StepLimit"/>).
    /// </summary>
    public void At(long tick, Action action, bool external = false)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (!RunsTickEvents)
        {
            // a chip with its own loop and time (the AVR chips) never runs this queue: an event put here would never
            // happen, so the device that asked is told at once
            throw new InvalidOperationException($"{Name} keeps its own time and never runs At's events: schedule through "
                + "Schedule or RunSoon (a device of the shared layer must not use At or Ticks).");
        }

        _events.Enqueue((action, external), (tick, _order++));
        _externalEvents += external ? 1 : 0;
        if (tick < _stepLimit)
        {
            _stepLimit = tick;
        }
    }

    /// <summary>
    /// Whether <see cref="Run"/> runs this chip, and so the events <see cref="At"/> queues: true for the chips of the
    /// 16 MHz ticks; false for a chip with its own loop and time (the AVR chips), whose <see cref="At"/> then throws
    /// rather than queue an event that would never happen. A chip that says false overrides <see cref="Schedule"/> and
    /// <see cref="RunSoon"/>, which call <see cref="At"/> by default.
    /// </summary>
    protected virtual bool RunsTickEvents => true;

    /// <summary>Runs until the time is <paramref name="end"/> or the run stops (<see cref="StopReason"/>).</summary>
    public void Run(long end)
    {
        while (StopReason is null && Ticks < end)
        {
            while (_events.TryPeek(out _, out var key) && key.Tick <= Ticks)
            {
                var (action, external) = _events.Dequeue();
                _externalEvents -= external ? 1 : 0;
                _eventTick = key.Tick;
                try
                {
                    action();
                }
                finally
                {
                    _eventTick = null;
                }
            }

            if (StopReason is not null)
            {
                break;
            }

            try
            {
                _stepLimit = Math.Min(end, NextEventTick);
                Step(_stepLimit);
            }
            catch (ProgramFault fault)
            {
                Fail(fault.Message);
            }
        }
    }

    /// <summary>Prints <paramref name="text"/> with the simulated time, as the other simulators do.</summary>
    public void Print(string text) => Log?.Invoke($"{Timestamp()} {text}");

    /// <summary>The time a line printed now starts with (<see cref="Timestamp(long)"/>'s, of <see cref="Ticks"/> here).</summary>
    public virtual string Timestamp() => Timestamp(Ticks);

    /// <summary>The time a line starts with: "[   12.000 ms]".</summary>
    public static string Timestamp(long ticks) =>
        $"[{(ticks * 1000.0 / TicksPerSecond).ToString("F3", CultureInfo.InvariantCulture),10} ms]";

    /// <summary>The port named <paramref name="letter"/> ('A', 'B', ...), or null.</summary>
    public GpioPort? Port(char letter) => Ports.FirstOrDefault(port => port.Letter == char.ToUpperInvariant(letter));

    /// <summary>The pin named <paramref name="name"/> ("PA3"; "GPIO11" on a chip that numbers its pins), or null.</summary>
    public virtual (GpioPort Port, int Bit)? FindPin(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Length != 3 || char.ToUpperInvariant(name[0]) != 'P' || Port(name[1]) is not { } port || name[2] is < '0' or > '7')
        {
            return null;
        }

        var bit = name[2] - '0';
        return (port.Pins & (1 << bit)) != 0 ? (port, bit) : null;
    }

    /// <summary>Stops the run: the program has finished.</summary>
    protected void Finish(string why) => StopReason ??= why;

    /// <summary>Stops the run: the program went wrong.</summary>
    protected void Fail(string why)
    {
        if (StopReason is null)
        {
            StopReason = why;
            Failed = true;
        }
    }

    /// <summary>
    /// Runs one instruction, with what it makes the peripherals do, and the interrupt it lets in; when the CPU sleeps, lets
    /// time pass instead, to <paramref name="limit"/> at most (the next event, or the end of the run).
    /// </summary>
    protected abstract void Step(long limit);

    /// <summary>Runs the hook for <paramref name="address"/>, if there is one.</summary>
    protected void RunHook(int address)
    {
        if (Hooks is not null && Hooks.TryGetValue(address, out var hook))
        {
            hook(this);
        }
    }
}

/// <summary>A serial port's receiver, which --send sends bytes to.</summary>
public interface ISerialInput
{
    /// <summary>The port's name, as lines print it: "UART1".</summary>
    string Name { get; }

    /// <summary>The port's speed as the program set it, in bits a second, or 0 before it has.</summary>
    int BaudRate { get; }

    /// <summary>A byte arrives (its stop bit has).</summary>
    void Receive(byte value);
}

/// <summary>What a serial port writes: every byte, and each line printed as it ends ("UART1: Hello").</summary>
public sealed class SerialMonitor(SimulatedChip chip, string name)
{
    private readonly List<byte> _bytes = [];
    private readonly List<byte> _line = [];

    /// <summary>The port's name, as lines print it.</summary>
    public string Name { get; } = name;

    /// <summary>Every byte written.</summary>
    public IReadOnlyList<byte> Bytes => _bytes;

    /// <summary>A byte has gone out (its stop bit has).</summary>
    public void Write(byte value)
    {
        _bytes.Add(value);
        if (value == '\n')
        {
            chip.Print($"{Name}: {Text(_line).TrimEnd('\r')}");
            _line.Clear();
        }
        else
        {
            _line.Add(value);
        }
    }

    /// <summary>Prints the last line when it has no line ending.</summary>
    public void Finish()
    {
        if (_line.Count > 0)
        {
            chip.Print($"{Name}: {Text(_line)} (no line ending)");
            _line.Clear();
        }
    }

    private static string Text(List<byte> bytes) => System.Text.Encoding.Latin1.GetString([.. bytes]);
}
