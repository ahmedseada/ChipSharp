using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A passive buzzer (a piezo disc or a small magnetic transducer) on a PWM pin, which sounds at the pitch of the square
/// wave it is given: tones and tunes. Make one for each; <c>new</c> makes the pin an output, silent; then play:
/// <code>
/// var buzzer = new Buzzer(pin: 15);         // on the Uno: pin 9
/// buzzer.Play(Note.A4, 200);                // 440 Hz for 200 ms, then silence
/// buzzer.Play(Note.C5, 200);
/// buzzer.Tone(2000);                        // on until told otherwise
/// Timing.DelayMilliseconds(100);
/// buzzer.Off();
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// A passive buzzer needs the pitch from the chip: a square wave, high half of each period (as Arduino's
/// <c>tone()</c>, Tone.cpp, toggles its pin twice a period), loudest near its resonance, about 2 to 4 kHz for the
/// small ones (the rated frequency of its datasheet). An active buzzer has an oscillator of its own and sounds when powered: it is
/// a <see cref="Relay"/> (with <c>activeLow: false</c>), not a Buzzer. The pitches of the notes are
/// <see cref="Note"/>'s, equal temperament from A4 = 440 Hz, as Arduino's pitches.h rounds them.
/// </para>
/// <para>
/// <see cref="Tone"/> makes the pin a PWM output at the frequency (<see cref="Pwm.Output"/>) high for half of each
/// period (<see cref="Pwm.PulseMicroseconds"/>, the half period rounded to the microsecond: <see cref="HalfPeriod"/>,
/// 1136 us of 2273 at 440 Hz, a duty of 49.98%), whole numbers only, so it links no floating-point code on any chip;
/// the same frequency again keeps sounding as it was, and another stops the PWM output and starts it again at that
/// frequency (silent for the microseconds that takes). On the Raspberry Pi Pico any GPIO plays any pitch, but the two
/// pins of a PWM slice (GPIO 2n and 2n + 1) share one frequency. On the Arduino Uno use pin 9: it makes any frequency
/// from 1 Hz to 10 kHz; pins 3, 5, 6 and 11 make a few fixed frequencies only, not tunes. A frequency the chip's PWM
/// cannot make stops the program with a message that says so, as <see cref="Pwm.Output"/> does.
/// </para>
/// <para>
/// <see cref="Play"/> waits for the note (<see cref="Timing.DelayMilliseconds"/>), so an interrupt handler cannot call
/// it; <see cref="Tone"/> and <see cref="Off"/> do not wait. <see cref="Off"/> stops the PWM output and leaves the pin a
/// plain output, low: silent, and the slice or timer free for another frequency.
/// </para>
/// <para>
/// A struct of 8 bytes (5 on the Uno) and no heap. Nothing allocates and nothing stops the program but a frequency the
/// chip cannot make; a buzzer made with <c>default</c> has no pin and plays nothing, nor does one on a pin number
/// outside 0 to 254.
/// </para>
/// <para>
/// How it is proven: <see cref="HalfPeriod"/> and <see cref="Note"/>'s pitches by PC unit tests (every note against
/// 440 x 2^(n/12), rounded); the struct by building into a program for each chip, and on the simulated Pico (any GPIO),
/// Uno (pin 9) and ESP32-C5 (the LEDC) the PWM measured on the pin: 440 Hz, then 523 Hz, half of each period high, and
/// low after <see cref="Off"/>. A real buzzer on a board is its first run on hardware.
/// </para>
/// <para>
/// Plain C# over <see cref="Pwm"/>, <see cref="Pin.Output"/> and <see cref="Timing.DelayMilliseconds"/>: ChipSharp
/// compiles what a program calls of it with the program, and nothing of it into one that does not. On .NET itself
/// <c>new</c> reaches ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Buzzer
{
    private readonly byte _pin;            // the pin + 1, so that 0 (a buzzer made with default) is none
    private int _hertz;                    // the frequency its PWM output runs at; 0 while it is silent

    /// <summary>A buzzer on <paramref name="pin"/>: makes the pin an output, low (silent).</summary>
    public Buzzer(int pin)
    {
        _pin = (uint)pin < 255 ? (byte)(pin + 1) : (byte)0;
        _hertz = 0;
        Pin.Output(_pin - 1);
    }

    /// <summary>
    /// Sounds <paramref name="hertz"/> (e.g. <see cref="Note.A4"/>, 440) until another tone or <see cref="Off"/>: the
    /// pin a PWM output at that frequency, high half of each period. 0 or less is <see cref="Off"/>. It does not wait.
    /// </summary>
    public void Tone(int hertz)
    {
        if (hertz <= 0)
        {
            Off();
            return;
        }

        if (_pin == 0 || hertz == _hertz)
        {
            return;
        }

        if (_hertz != 0)
        {
            // another pitch: stopped first, so its timer starts afresh (on the Uno, pin 9 changed to another frequency
            // while it runs makes one short pulse first)
            Pwm.Stop(_pin - 1);
        }

        Pwm.Output(_pin - 1, hertz);
        Pwm.PulseMicroseconds(_pin - 1, HalfPeriod(hertz));
        _hertz = hertz;
    }

    /// <summary>
    /// Sounds <paramref name="hertz"/> for <paramref name="milliseconds"/>, then is silent: it waits that long. 0 Hz
    /// (<see cref="Note.Rest"/>) is a rest of that length.
    /// </summary>
    public void Play(int hertz, int milliseconds)
    {
        Tone(hertz);
        Timing.DelayMilliseconds(milliseconds);
        Off();
    }

    /// <summary>Silent: stops the PWM output and leaves the pin a plain output, low. It does not wait.</summary>
    public void Off()
    {
        if (_pin == 0 || _hertz == 0)
        {
            return;
        }

        Pwm.Stop(_pin - 1);
        Pin.Output(_pin - 1);
        _hertz = 0;
    }

    /// <summary>
    /// Half the period of <paramref name="hertz"/>, in microseconds, rounded: how long the pin is high each period
    /// (1136 for 440 Hz); 0 for 0 Hz or less.
    /// </summary>
    public static int HalfPeriod(int hertz) => hertz > 0 ? (500_000 + hertz / 2) / hertz : 0;
}

/// <summary>
/// The pitches of the notes from C4 (middle C) to C6, in hertz, as <see cref="Buzzer"/> plays them: equal temperament
/// from A4 = 440 Hz, each semitone 2^(1/12) above the one below, rounded to the hertz as Arduino's pitches.h has them
/// (its NOTE_C4 is <see cref="C4"/>, NOTE_CS4 <see cref="Cs4"/>). An octave up is twice the frequency (to the rounding).
/// </summary>
public static class Note
{
    /// <summary>A rest: no sound (0 Hz).</summary>
    public const int Rest = 0;

    /// <summary>C4, middle C: 261.63 Hz.</summary>
    public const int C4 = 262;

    /// <summary>C sharp 4 (D flat 4): 277.18 Hz.</summary>
    public const int Cs4 = 277;

    /// <summary>D4: 293.66 Hz.</summary>
    public const int D4 = 294;

    /// <summary>D sharp 4 (E flat 4): 311.13 Hz.</summary>
    public const int Ds4 = 311;

    /// <summary>E4: 329.63 Hz.</summary>
    public const int E4 = 330;

    /// <summary>F4: 349.23 Hz.</summary>
    public const int F4 = 349;

    /// <summary>F sharp 4 (G flat 4): 369.99 Hz.</summary>
    public const int Fs4 = 370;

    /// <summary>G4: 392.00 Hz.</summary>
    public const int G4 = 392;

    /// <summary>G sharp 4 (A flat 4): 415.30 Hz.</summary>
    public const int Gs4 = 415;

    /// <summary>A4, the tuning A: 440 Hz.</summary>
    public const int A4 = 440;

    /// <summary>A sharp 4 (B flat 4): 466.16 Hz.</summary>
    public const int As4 = 466;

    /// <summary>B4: 493.88 Hz.</summary>
    public const int B4 = 494;

    /// <summary>C5: 523.25 Hz.</summary>
    public const int C5 = 523;

    /// <summary>C sharp 5 (D flat 5): 554.37 Hz.</summary>
    public const int Cs5 = 554;

    /// <summary>D5: 587.33 Hz.</summary>
    public const int D5 = 587;

    /// <summary>D sharp 5 (E flat 5): 622.25 Hz.</summary>
    public const int Ds5 = 622;

    /// <summary>E5: 659.26 Hz.</summary>
    public const int E5 = 659;

    /// <summary>F5: 698.46 Hz.</summary>
    public const int F5 = 698;

    /// <summary>F sharp 5 (G flat 5): 739.99 Hz.</summary>
    public const int Fs5 = 740;

    /// <summary>G5: 783.99 Hz.</summary>
    public const int G5 = 784;

    /// <summary>G sharp 5 (A flat 5): 830.61 Hz.</summary>
    public const int Gs5 = 831;

    /// <summary>A5: 880 Hz.</summary>
    public const int A5 = 880;

    /// <summary>A sharp 5 (B flat 5): 932.33 Hz.</summary>
    public const int As5 = 932;

    /// <summary>B5: 987.77 Hz.</summary>
    public const int B5 = 988;

    /// <summary>C6: 1046.50 Hz.</summary>
    public const int C6 = 1047;
}
