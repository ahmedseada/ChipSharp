using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A hobby servo (an SG90, an MG996R, ...) on a PWM pin: its arm turns to the angle the length of a pulse says, a pulse
/// every 20 ms. Make one for each; <c>new</c> starts the pulses with the arm in the middle; then turn it:
/// <code>
/// var arm = new Servo(pin: 22);             // 1000 us at 0 degrees, 2000 us at 180; on the Uno: pin 9
/// arm.Angle(45);
/// var wide = new Servo(9, minMicroseconds: 544, maxMicroseconds: 2400); // Arduino's Servo library's range
/// wide.Pulse(1500);
/// arm.Stop();                               // no more pulses: the arm no longer holds
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// A servo reads a pulse 50 times a second (every 20 ms): 1.0 ms turns it to one end, 2.0 ms to the other, 1.5 ms to
/// the middle, the nominal range this repository's examples use (<c>examples/pico-servo</c>: 1000 + angle * 1000 /
/// 180). Many servos (an SG90, an MG996R) turn their whole 180 degrees only over about 0.5 to 2.4 ms: Arduino's Servo
/// library maps 0 to 180 degrees to 544 to 2400 us (Servo.h, <c>MIN_PULSE_WIDTH</c> and <c>MAX_PULSE_WIDTH</c>), which
/// <c>minMicroseconds: 544, maxMicroseconds: 2400</c> gives (90 degrees is then 1472 us). Find a servo's own ends by
/// trying: one driven past them strains against its stop. A minimum above the maximum turns the servo the other way.
/// </para>
/// <para>
/// <see cref="Pwm.Output"/> at 50 Hz makes the pulses, <see cref="Pwm.PulseMicroseconds"/> their length: the chip makes
/// them on its own, whole microseconds, so a program that turns servos links no floating-point code. A new angle takes
/// effect at the next period, and <see cref="Angle"/> and <see cref="Pulse"/> do not restart the period, so they can
/// come as often as a program likes. <see cref="Stop"/> stops the pulses (the pin no longer driven): the servo stops
/// holding its arm; the next <see cref="Angle"/> or <see cref="Pulse"/> starts them again. On the Raspberry Pi Pico any
/// GPIO works, and two servos on one PWM slice share its 50 Hz happily; on the Arduino Uno use pin 9 (Timer1, whose
/// pulses are exact to the half microsecond: pins 3, 5, 6 and 11 make 61 Hz at best, in steps of 64 us). The ESP32-C5's
/// LEDC and the CH32V003's TIM1 and TIM2 make them on their PWM pins too.
/// </para>
/// <para>
/// A struct of 6 bytes and no heap. Nothing waits, so an interrupt handler can call it; nothing allocates and nothing
/// stops the program: an angle outside 0 to 180 is the nearest end, a pulse outside the range the nearest end of it. A
/// servo made with <c>default</c> has no pin and makes no pulses, nor does one on a pin number outside 0 to 254.
/// </para>
/// <para>
/// How it is proven, so far: <see cref="Microseconds"/> by PC unit tests (0, 90 and 180 degrees, the ends, a custom
/// range, a reversed one); the struct by a PC test that checks and lowers a program of it as chipsharp does for the
/// Uno and the CH32V003 (no heap, no floating-point code). Builds for each chip, their sizes, and runs in the
/// simulators and on a board come later: a real servo on a board will be its first run.
/// </para>
/// <para>
/// Plain C# over <see cref="Pwm.Output"/>, <see cref="Pwm.PulseMicroseconds"/> and <see cref="Pwm.Stop"/>: ChipSharp
/// compiles what a program calls of it with the program, and nothing of it into one that does not. On .NET itself
/// <c>new</c> reaches ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Servo
{
    /// <summary>The pulses a second a servo reads: one every 20 ms.</summary>
    public const int Frequency = 50;

    private readonly byte _pin;            // the pin + 1, so that 0 (a servo made with default) is none
    private bool _running;                 // whether the pin is a PWM output, making pulses
    private readonly ushort _min, _max;    // the pulse at 0 and at 180 degrees, in microseconds

    /// <summary>
    /// A servo on <paramref name="pin"/> that turns to 0 degrees at a pulse of <paramref name="minMicroseconds"/> (1000)
    /// and to 180 at <paramref name="maxMicroseconds"/> (2000), each 0 to 20000: starts the pulses, 50 a second, with
    /// the arm in the middle.
    /// </summary>
    public Servo(int pin, int minMicroseconds = 1000, int maxMicroseconds = 2000)
    {
        _pin = (uint)pin < 255 ? (byte)(pin + 1) : (byte)0;
        _running = false;
        _min = (ushort)Clamp(minMicroseconds, 0, 20_000);
        _max = (ushort)Clamp(maxMicroseconds, 0, 20_000);
        Pulse((_min + _max) / 2);
    }

    /// <summary>
    /// Turns the arm to <paramref name="degrees"/>, 0 to 180 (any other as the nearest end): a pulse of
    /// <see cref="Microseconds"/>, from the next period on.
    /// </summary>
    public void Angle(int degrees) => Pulse(Microseconds(degrees, _min, _max));

    /// <summary>
    /// Makes the pulses <paramref name="microseconds"/> long (kept within the servo's range, its two ends included),
    /// from the next period on; starts them after <see cref="Stop"/>.
    /// </summary>
    public void Pulse(int microseconds)
    {
        if (_pin == 0)
        {
            return;
        }

        if (!_running)
        {
            Pwm.Output(_pin - 1, Frequency);
            _running = true;
        }

        Pwm.PulseMicroseconds(_pin - 1, _min < _max ? Clamp(microseconds, _min, _max) : Clamp(microseconds, _max, _min));
    }

    /// <summary>Stops the pulses: the pin is no longer driven, and the servo no longer holds its arm.</summary>
    public void Stop()
    {
        if (_pin == 0 || !_running)
        {
            return;
        }

        Pwm.Stop(_pin - 1);
        _running = false;
    }

    /// <summary>
    /// The pulse, in microseconds, that turns a servo to <paramref name="degrees"/> (0 to 180; any other as the nearest
    /// end) when <paramref name="min"/> turns it to 0 and <paramref name="max"/> to 180: in proportion between them,
    /// rounded down as Arduino's <c>map</c> does (1500 at 90 degrees for 1000 to 2000, 1472 for 544 to 2400).
    /// </summary>
    public static int Microseconds(int degrees, int min, int max) => min + (max - min) * Clamp(degrees, 0, 180) / 180;

    private static int Clamp(int value, int low, int high) => value < low ? low : value > high ? high : value;
}
