namespace ChipSharp.Hardware;

/// <summary>
/// The chip's general-purpose input/output pins, by number: on the Raspberry Pi Pico, GPIO 0 to 29, with the LED on
/// GPIO 25. Make a pin an <see cref="Output"/> to drive it (a <see cref="Write"/> just before sets the level it starts
/// at), an <see cref="Input(int)"/> before reading or watching it. A pin number the chip does not have is ignored (and
/// reads as low).
/// </summary>
/// <remarks>
/// These methods run on a chip, in a program built with ChipSharp; there each call becomes a call into the chip's
/// runtime. On .NET itself they throw <see cref="PlatformNotSupportedException"/>.
/// </remarks>
public static class Pin
{
    /// <summary>
    /// Makes <paramref name="pin"/> an output, driven at the level last written to it: low from start-up, or the level a
    /// <see cref="Write"/> before it gave (<c>Pin.Write(relay, true); Pin.Output(relay);</c> starts high, never low for
    /// a moment). An output stays at its level: calling it again changes nothing.
    /// </summary>
    /// <remarks>
    /// On the Uno and the Nano (the ATmega328P) and the CH32V003 the level written is also an input's pull: a pin with
    /// its pull-up on (<see cref="Input(int, Pull)"/> with <see cref="Pull.Up"/>, <see cref="Release"/>) becomes an output
    /// driving high, as Arduino's <c>pinMode</c> has it. To pull a line low from there, use <see cref="Low"/>, or
    /// <see cref="Write"/> low first. On the PFS154 a write to another pin of the same port sets the level of a pin that
    /// is not an output to the one it reads, so there write the pin just before making it an output.
    /// </remarks>
    public static void Output(int pin) => throw ChipOnly.Method("Pin.Output");

    /// <summary>
    /// Makes <paramref name="pin"/> an input with no pull, the same on every chip: the chip stops driving it and
    /// <see cref="Read"/> reads it. A pin nothing drives floats: give it a <see cref="Pull"/> with
    /// <see cref="Input(int, Pull)"/>, or wire a resistor.
    /// </summary>
    public static void Input(int pin) => throw ChipOnly.Method("Pin.Input");

    /// <summary>
    /// Makes <paramref name="pin"/> an input with the chip's own resistor: <see cref="Pull.Up"/> reads high until something
    /// (a button to ground) pulls the pin low, <see cref="Pull.Down"/> reads low until something (a button to the supply)
    /// pulls it high. Every chip has pull-ups; the Raspberry Pi Pico and the ESP32-C5 also have pull-downs, and
    /// <c>chipsharp check</c> refuses <see cref="Pull.Down"/> for a chip without (the ATmega328P of the Uno, the PFS154,
    /// the STM8S103F3). <see cref="Pull.None"/> is <see cref="Input(int)"/>.
    /// </summary>
    public static void Input(int pin, Pull pull) => throw ChipOnly.Method("Pin.Input");

    /// <summary>
    /// Drives the output <paramref name="pin"/> high (true) or low (false); on a pin that is not an output yet, the level
    /// <see cref="Output"/> starts it at.
    /// </summary>
    public static void Write(int pin, bool high) => throw ChipOnly.Method("Pin.Write");

    /// <summary>Drives the output <paramref name="pin"/> to the other level: high if it was low, low if it was high.</summary>
    public static void Toggle(int pin) => throw ChipOnly.Method("Pin.Toggle");

    /// <summary>True when <paramref name="pin"/> is high.</summary>
    public static bool Read(int pin) => throw ChipOnly.Method("Pin.Read");

    /// <summary>
    /// Pulls <paramref name="pin"/> low: an output driving low, as <see cref="Write"/> low then <see cref="Output"/>, in a
    /// few instructions. With <see cref="Release"/>, for a line that a resistor pulls up and any chip on it pulls low (open
    /// drain: a 1-Wire bus, a DHT sensor's data line), whose slots are microseconds long. It never drives the pin high.
    /// </summary>
    public static void Low(int pin) => throw ChipOnly.Method("Pin.Low");

    /// <summary>
    /// Lets go of <paramref name="pin"/>: an input with the chip's pull-up, as <see cref="Input(int, Pull)"/> with
    /// <see cref="Pull.Up"/>, in a few instructions, so the line goes high unless something holds it low; then
    /// <see cref="Read"/> reads it. The line's own resistor (4.7 kOhm on a 1-Wire bus) does the work: the chip's pull-up is
    /// weak.
    /// </summary>
    public static void Release(int pin) => throw ChipOnly.Method("Pin.Release");

    /// <summary>
    /// The length of a pulse on <paramref name="pin"/>, in microseconds, as Arduino's pulseIn: waits for a pulse at the
    /// level <paramref name="high"/> says to start (first for one already going on to end), and times it until the pin
    /// leaves that level; 0 when <paramref name="timeoutMicroseconds"/>, counted from the call, pass first (or it is 0 or
    /// less). The pin is an input (<see cref="Input(int)"/>, <see cref="Release"/>), and the loop is the runtime's (the
    /// pin and the chip's timer, a few instructions a turn), not a loop of <see cref="Read"/> in C#, whose turn takes
    /// microseconds on the 8-bit chips. It waits: an interrupt handler cannot call it. A handler that runs during the pulse
    /// makes it longer: turn <see cref="Interrupts"/> off around it where that matters. <c>chipsharp check</c> refuses it
    /// for a target whose runtime has none (<c>"pulseIn"</c> not true: the PFS154, a PC).
    /// </summary>
    public static int PulseIn(int pin, bool high, int timeoutMicroseconds) => throw ChipOnly.Method("Pin.PulseIn");

    /// <summary>
    /// Runs the program's <c>[Interrupt(Event.Pin)]</c> method each time <paramref name="pin"/> changes, from low to
    /// high and from high to low. Changes from before this call are forgotten.
    /// </summary>
    public static void Watch(int pin) => throw ChipOnly.Method("Pin.Watch");

    /// <summary>
    /// Runs the program's <c>[Interrupt(Event.Pin)]</c> method each time <paramref name="pin"/> goes from low to high,
    /// e.g. when a button between the pin and 3.3 V is pressed. Changes from before this call are forgotten.
    /// </summary>
    public static void WatchRising(int pin) => throw ChipOnly.Method("Pin.WatchRising");

    /// <summary>
    /// Runs the program's <c>[Interrupt(Event.Pin)]</c> method each time <paramref name="pin"/> goes from high to low,
    /// e.g. when a button between the pin and ground is pressed. Changes from before this call are forgotten.
    /// </summary>
    public static void WatchFalling(int pin) => throw ChipOnly.Method("Pin.WatchFalling");

    /// <summary>Stops watching <paramref name="pin"/>: its changes no longer run the <c>[Interrupt(Event.Pin)]</c> method.</summary>
    public static void Unwatch(int pin) => throw ChipOnly.Method("Pin.Unwatch");
}

/// <summary>The chip's own resistor on an input pin: <see cref="Pin.Input(int, Pull)"/>.</summary>
public enum Pull
{
    /// <summary>No pull: the pin floats until something drives it.</summary>
    None = 0,

    /// <summary>A pull-up to the supply: the pin reads high until something pulls it low. Every chip has one.</summary>
    Up = 1,

    /// <summary>A pull-down to ground: the pin reads low until something pulls it high. Only some chips have one.</summary>
    Down = 2,
}
