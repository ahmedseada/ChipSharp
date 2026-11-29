using System.Diagnostics;
using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// An HC-SR04 ultrasonic distance sensor (or another with its TRIG and ECHO pins: the HC-SR04P, the RCWL-1601) on two
/// pins: a pulse on TRIG sends eight cycles of 40 kHz, and ECHO is high for as long as the sound took to come back.
/// Make one with its pins, then each <see cref="Centimeters()"/> or <see cref="Millimeters(int)"/> measures once:
/// <code>
/// var sonar = new Ultrasonic(trigger: 14, echo: 15);
/// var cm = sonar.Centimeters();                    // 0: nothing within reach, or no sensor
/// var mm = sonar.Millimeters(celsius: 25);         // the speed of sound at 25 °C
/// Timing.DelayMilliseconds(60);                    // the datasheet's 60 ms between measurements
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// What it does, as the HC-SR04 user's manual (ElecFreaks, Cytron) and Tim Eckel's NewPing library have it. ECHO must be
/// low first (an echo still running from the last measurement is a failure, at once); then TRIG goes high for 10 us
/// and low, and <see cref="Microseconds"/> waits for ECHO to rise (up to 6 ms, NewPing's bound: some modules take
/// 5.8 ms) and times how long it stays high, up to the timeout it is given (30 ms unless said, about 5 m). Nothing seen
/// within either bound is 0: no echo (a module that hears none holds ECHO high about 38 ms), nothing within reach, or
/// no sensor. Space measurements 60 ms apart, so that one's echo does not reach the next.
/// </para>
/// <para>
/// The width becomes a distance with the speed of sound, 331.3 + 0.606 × T m/s (343.4 m/s at 20 °C), halved for the way
/// there and back: <see cref="Millimeters(int, int)"/> works it out in 32-bit integers (in two parts, since 30 ms ×
/// 343,420 does not fit one), and <see cref="Centimeters(int)"/> is the datasheet's microseconds / 58; both cut off, not
/// rounded. 5800 us is 100 cm, and 995 mm at 20 °C. They run on .NET too.
/// </para>
/// <para>
/// Timing: the width is the time between two looks at the pin, so it is right to about one turn of the loop that reads
/// it (Pin.Read, and the clock every 16th turn: from 0.2 us on the Pico to 20 us on the CH32V003 and 29 us on the STM8S103,
/// 0.01 to 0.5 cm). An interrupt (a timer, a serial port, the program's events) that runs while ECHO is high adds its
/// time. The waits are counted on <see cref="Stopwatch"/>, whose timestamps are microseconds on a chip. All of the
/// timing is in one small method, which <c>Pin.PulseIn</c> takes over once ChipSharp.Hardware has it.
/// </para>
/// <para>
/// A struct of 2 bytes and no heap: several sensors at once, on a chip without a heap too. A sensor made with
/// <c>default</c> rather than <c>new</c> has no pins and measures 0. <see cref="Microseconds"/> waits up to the timeout
/// and 6 ms more, so an interrupt handler cannot call it. The HC-SR04 is a 5 V part whose ECHO is 5 V: on a 3.3 V board
/// give ECHO a divider (1 kOhm and 2 kOhm) or use a 3.3 V module (HC-SR04P, RCWL-1601); on the Uno it goes straight on.
/// </para>
/// <para>
/// How it is tested so far: its conversions on .NET, against the datasheet's 58 us a centimetre and the speed of sound's
/// formula, at the widths' ends. Builds for each chip, runs in the simulators and on a board come later.
/// </para>
/// <para>
/// Plain C# over <see cref="Pin.Output"/>, <see cref="Pin.Write"/>, <see cref="Pin.Read"/>, <see cref="Timing"/> and
/// <see cref="Stopwatch"/>: ChipSharp compiles what a program calls of it with the program, and nothing of it into one
/// that does not. On .NET itself <c>new</c> reaches ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public readonly struct Ultrasonic
{
    private const int TriggerMicroseconds = 10;       // the datasheet's 10 us on TRIG
    private const int RiseMicroseconds = 6_000;       // how long ECHO may take to rise: NewPing's 5.8 ms, and a little
    private const int LongestMicroseconds = 1_000_000; // a width past any echo, so the arithmetic stays in 32 bits

    // each pin + 1, so that 0 (a sensor made with default) is pin -1, which Pin ignores
    private readonly byte _trigger, _echo;

    /// <summary>
    /// The sensor whose TRIG is on <paramref name="trigger"/> and ECHO on <paramref name="echo"/>: makes TRIG an output,
    /// low, and ECHO an input (the module drives it).
    /// </summary>
    public Ultrasonic(int trigger, int echo)
    {
        _trigger = Stored(trigger);
        _echo = Stored(echo);
        Pin.Output(_trigger - 1);
        Pin.Input(_echo - 1);
    }

    /// <summary>
    /// Measures once: how long ECHO was high, in microseconds. 0 when ECHO was still high from the last measurement,
    /// did not rise within 6 ms, or stayed high longer than <paramref name="timeoutMicroseconds"/> (30 ms, about 5 m).
    /// </summary>
    public readonly int Microseconds(int timeoutMicroseconds = 30_000)
    {
        var echo = _echo - 1;
        if (_trigger == 0 || echo < 0 || Pin.Read(echo))
        {
            return 0;
        }

        Pin.Write(_trigger - 1, true);
        Timing.DelayMicroseconds(TriggerMicroseconds);
        Pin.Write(_trigger - 1, false);
        return Echo(echo, timeoutMicroseconds);
    }

    /// <summary>Measures once, in centimetres (cut off): 0 as <see cref="Microseconds"/> says.</summary>
    public readonly int Centimeters() => Centimeters(Microseconds());

    /// <summary>
    /// Measures once, in millimetres (cut off), with the speed of sound at <paramref name="celsius"/> (20 °C unless
    /// said): 0 as <see cref="Microseconds"/> says.
    /// </summary>
    public readonly int Millimeters(int celsius = 20) => Millimeters(Microseconds(), celsius);

    /// <summary>An echo's width in centimetres, the datasheet's microseconds / 58, cut off: 5800 is 100; 0 for 0 or less.</summary>
    public static int Centimeters(int microseconds) => microseconds > 0 ? microseconds / 58 : 0;

    /// <summary>
    /// An echo's width in millimetres at <paramref name="celsius"/>: microseconds × (331,300 + 606 × celsius) / 2,000,000
    /// (the speed of sound in mm/s, halved for the way back), cut off: 5800 at 20 °C is 995. 0 for 0 or less; widths
    /// above a second count as a second.
    /// </summary>
    public static int Millimeters(int microseconds, int celsius)
    {
        // half the speed of sound in mm/s is 165,650 + 303 × T: a whole number for every T
        var half = 165_650 + 303 * celsius;
        if (microseconds <= 0 || half <= 0)
        {
            return 0;
        }

        // us × half / 1,000,000 in two parts, half's thousands and the rest, so no product passes 2^31
        var us = microseconds < LongestMicroseconds ? microseconds : LongestMicroseconds;
        var thousands = us * (half / 1000);
        return thousands / 1000 + ((thousands % 1000) * 1000 + us * (half % 1000)) / 1_000_000;
    }

    /// <summary>
    /// The timing: waits up to 6 ms for <paramref name="pin"/> to rise, then times its high up to
    /// <paramref name="timeout"/>, in microseconds (a chip's <see cref="Stopwatch"/> counts them); 0 when either bound
    /// passed. The clock is read every 16th turn only, since a read takes 16-18 us on the CH32V003 and the STM8S103.
    /// </summary>
    private static int Echo(int pin, int timeout)
    {
        var start = Stopwatch.GetTimestamp();
        var turns = 0;
        while (!Pin.Read(pin))
        {
            if ((++turns & 15) == 0 && Stopwatch.GetTimestamp() - start > RiseMicroseconds)
            {
                return 0;
            }
        }

        var rise = Stopwatch.GetTimestamp();
        while (Pin.Read(pin))
        {
            if ((++turns & 15) == 0 && Stopwatch.GetTimestamp() - rise > timeout)
            {
                return 0;
            }
        }

        var width = Stopwatch.GetTimestamp() - rise;
        return width <= timeout ? (int)width : 0;
    }

    /// <summary>A pin as the fields keep it: its number + 1; 0 for -1 and any other that is not 0 to 254.</summary>
    private static byte Stored(int pin) => (uint)pin < 255 ? (byte)(pin + 1) : (byte)0;
}
