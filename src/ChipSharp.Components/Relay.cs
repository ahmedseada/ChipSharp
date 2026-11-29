using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A relay module on a pin (its IN), or any load switched on and off through a transistor: a lamp, a pump, an active
/// buzzer (one with an oscillator of its own). Make one for each; <c>new</c> makes the pin an output and the relay off;
/// then switch it:
/// <code>
/// var pump = new Relay(pin: 7);             // a common module: IN low switches it on
/// pump.On();
/// Timing.DelayMilliseconds(2000);
/// pump.Off();
/// var lamp = new Relay(8, activeLow: false); // a module (or a transistor) that IN high switches on
/// lamp.Toggle();
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// Most one-channel relay modules (an SRD-05VDC-SL-C relay, with a transistor or an optocoupler to drive its coil) are
/// "low level trigger": IN low pulls the coil on, IN high (or open) leaves it off, which is the default here; some have
/// an H/L jumper, and a module or transistor that IN high switches on takes <c>activeLow: false</c>. The coil needs
/// 5 V and about 70 mA (Songle's SRD datasheet: 71.4 mA for the 0.36 W coil): from the module's own VCC (or JD-VCC), never
/// from a pin. A 5 V module whose IN goes to its optocoupler's LED through a resistor from VCC may not quite switch off
/// at a 3.3 V board's high level: use a module made for 3.3 V, or power its VCC from 3.3 V and JD-VCC from 5 V.
/// </para>
/// <para>
/// <see cref="Pin.Output"/> starts a pin low on every chip ChipSharp runs on (each runtime clears the pin's output
/// level before it turns the driver on, so a <see cref="Pin.Write"/> before it does not last), and <c>new</c> writes
/// the off level right after it: an active-low relay's IN is low for the time of one <see cref="Pin.Write"/> (measured
/// in the simulators: 0.15 us on the Pico, 7.6 us on the Uno, 10 us on the STM8), where a relay takes 5 to 10 ms to
/// pull in. Before <c>new</c>, from reset, the
/// pin is an input: the module's own resistor keeps it off.
/// </para>
/// <para>
/// A struct of 3 bytes and no heap: as many as a program has pins for, on a chip without a heap too. Nothing waits, so
/// an interrupt handler can call it; nothing allocates and nothing stops the program; a relay made with <c>default</c>
/// has no pin and switches nothing, nor does one on a pin number outside 0 to 254.
/// </para>
/// <para>
/// How it is proven, so far: <see cref="Level"/> by PC unit tests (the level for on and off, both polarities); the
/// struct by a PC test that checks and lowers a program of it as chipsharp does for the Uno and the CH32V003 (no
/// heap). Builds for each chip, their sizes, and runs in the simulators and on a board come later: a real module on a
/// board will be its first run.
/// </para>
/// <para>
/// Plain C# over <see cref="Pin.Output"/> and <see cref="Pin.Write"/>: ChipSharp compiles what a program calls of it
/// with the program, and nothing of it into one that does not. On .NET itself <c>new</c> reaches ChipSharp.Hardware,
/// which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Relay
{
    private readonly byte _pin;            // the pin + 1, so that 0 (a relay made with default) is none
    private readonly bool _activeLow;
    private bool _on;

    /// <summary>
    /// A relay on <paramref name="pin"/>, switched on by a low level when <paramref name="activeLow"/> (most modules;
    /// the default), else by a high one: makes the pin an output and the relay off.
    /// </summary>
    public Relay(int pin, bool activeLow = true)
    {
        _pin = (uint)pin < 255 ? (byte)(pin + 1) : (byte)0;
        _activeLow = activeLow;
        _on = false;
        Pin.Output(_pin - 1);
        Pin.Write(_pin - 1, Level(false, activeLow));
    }

    /// <summary>Whether it is on: as the last <see cref="On"/>, <see cref="Off"/>, <see cref="Set"/> or <see cref="Toggle"/> left it.</summary>
    public readonly bool IsOn => _on;

    /// <summary>Switches it on.</summary>
    public void On() => Set(true);

    /// <summary>Switches it off.</summary>
    public void Off() => Set(false);

    /// <summary>Switches it on (true) or off.</summary>
    public void Set(bool on)
    {
        _on = on;
        Pin.Write(_pin - 1, Level(on, _activeLow));
    }

    /// <summary>Switches it on when it is off, off when it is on.</summary>
    public void Toggle() => Set(!_on);

    /// <summary>
    /// The level of the pin that switches a relay on (<paramref name="on"/> true) or off: high for on and low for off,
    /// the other way round when <paramref name="activeLow"/>.
    /// </summary>
    public static bool Level(bool on, bool activeLow) => on != activeLow;
}
