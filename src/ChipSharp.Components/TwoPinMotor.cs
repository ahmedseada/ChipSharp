using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A DC motor through one channel of an H-bridge driver that has two inputs a motor and no enable pin: a DRV8833 module
/// (AIN1 and AIN2, or BIN1 and BIN2), or an "L298N mini" module, whose chip is an MX1508 or one like it (IN1 and IN2, or
/// IN3 and IN4). Both inputs go to PWM pins, which carry the speed and the direction together. Make one for each motor (a
/// dual board is two); <c>new</c> makes both pins PWM outputs, low, the motor free; then drive it as a <see cref="Motor"/>:
/// <code>
/// var left = new TwoPinMotor(in1: 2, in2: 3);                 // a DRV8833's AIN1, AIN2 (Pico: GPIO 2 and 3, one PWM slice)
/// var right = new TwoPinMotor(in1: 4, in2: 5, standby: 6);   // its BIN1, BIN2, and nSLEEP on a pin of its own
/// left.Speed(60);                           // forward at 60%
/// right.Speed(-100);                        // backward, full
/// left.Brake();                             // stops it short
/// right.Coast();                            // lets it run down
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// How the chips take their two inputs. The DRV8833 (Texas Instruments, SLVSAR1E, 7.3.2 "Bridge Control and Decay
/// Modes"), Table 1 "H-Bridge Logic": xIN1 0 and xIN2 0 coast (fast decay: the outputs off), 0 and 1 reverse, 1 and 0
/// forward, 1 and 1 brake (slow decay: both outputs low). Its Table 2 "PWM Control of Motor Speed": PWM on xIN1 with xIN2
/// 0 is forward with fast decay, xIN1 1 with PWM on xIN2 forward with slow decay, xIN1 0 with PWM on xIN2 reverse with
/// fast decay, PWM on xIN1 with xIN2 1 reverse with slow decay. The MX1508's datasheet (its logic truth table) has the same
/// four rows: INA and INB low standby (the outputs off), INA high forward, INB high reverse, both high brake (both outputs
/// low). Both chips take 2 V and more as high (VIH), so a 3.3 V board drives them, and pull their inputs low inside, so a
/// motor is free while its pins are not driven.
/// </para>
/// <para>
/// What this driver sets: slow decay, the PWM's other half a brake. <see cref="Speed"/> holds one input high and runs the
/// PWM on the other, whose high part of each period brakes and whose low part drives: forward at 60% is IN1 high and IN2
/// high 40% of each period (brake), low 60% (forward); backward is the same the other way round. Why slow decay: TI's
/// words are "in fast decay mode, the H-bridge is disabled and recirculation current flows through the body diodes; in
/// slow decay, the motor winding is shorted". Shorted, the motor's current keeps flowing through the off part of each
/// period, so its speed follows the share asked for about in proportion and it keeps its pull at low speeds; in fast
/// decay (the PWM on one input, the other low) the current dies away every period, the motor coasts that part, and a
/// low share may not turn it at all. It is also how <see cref="Motor"/> drives a TB6612FNG, whose PWM pin low is a short
/// brake. <see cref="Brake"/> sets both inputs high; <see cref="Coast"/> (and <c>Speed(0)</c>) both low: free.
/// <see cref="Drive"/> and <see cref="Pulse"/> work it out. A big L298N module with its ENA and ENB jumpers on, or a
/// TB6612FNG with PWMA tied high, takes the same two inputs; on the L298 both low is a stop too (its IN1 = IN2 with EN
/// high), so there <see cref="Coast"/> brakes.
/// </para>
/// <para>
/// The standby pin, when there is one, is set high (running) by <c>new</c>: the DRV8833's nSLEEP, which a resistor of
/// 500 kOhm inside pulls low, asleep, and from which the chip takes up to 1 ms to wake (7.3.4); modules usually pull it
/// high on the board (a pin marked SLP, EEP or nSLEEP), so it can be left alone there. The MX1508 has none. The PWM runs at 1000 Hz unless <c>frequency</c> says otherwise,
/// both pins at the one frequency; the duty cycle is a pulse of whole microseconds, as <see cref="Motor"/>'s, and fully
/// on or off at the ends. Two pins whose PWM shares one counter suit a motor: on the Pico GPIO 2n and 2n + 1 (one slice);
/// on the Uno D5 and D6 (Timer0, 977 Hz) or D3 and D11 (Timer2, 980 Hz; D11 is not a PWM pin while the SPI bus is open),
/// which make a few frequencies only: ask 977 or 980 there for exact shares. D9 is the Uno's fifth PWM pin, alone.
/// </para>
/// <para>
/// A readonly struct of 8 bytes and no heap. Nothing waits, so an interrupt handler can call it; nothing allocates and
/// nothing stops the program but a pin or frequency the chip's PWM cannot make (as <see cref="Pwm.Output"/>): a speed
/// outside -100 to 100 is the nearest end. A motor made with <c>default</c> has no pins and drives nothing, nor do pin
/// numbers outside 0 to 254. A motor draws far more current than a pin gives: the driver's own supply runs it (VM, 2.7 to
/// 10.8 V on the DRV8833; 2 to 9.6 V on the MX1508), its GND the board's too.
/// </para>
/// <para>
/// A struct of its own rather than a constructor of <see cref="Motor"/>: ChipSharp compiles what a program's calls reach,
/// and one <see cref="Speed"/> for both ways would bring both into every program, so a program of <see cref="Motor"/>
/// builds to the image it did before this one was written.
/// </para>
/// <para>
/// How it is proven, so far: <see cref="Drive"/> and <see cref="Pulse"/> by PC unit tests (forward, backward, brake,
/// coast, the ends, against both chips' tables); the struct by a PC test that checks and lowers a program of it as
/// chipsharp does for the Uno, the CH32V003 and the Pico (no heap, no floating-point code). Builds for each chip, their
/// sizes, and runs in the simulators and on a board come later: a real driver and motor on a board will be its first run.
/// </para>
/// <para>
/// Plain C# over <see cref="Pin.Output"/>, <see cref="Pin.Write"/>, <see cref="Pwm.Output"/> and
/// <see cref="Pwm.PulseMicroseconds"/>: ChipSharp compiles what a program calls of it with the program, and nothing of
/// it into one that does not. On .NET itself <c>new</c> reaches ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public readonly struct TwoPinMotor
{
    private readonly byte _in1, _in2, _standby;   // each pin + 1, so that 0 (a motor made with default) is none
    private readonly int _period;                 // the PWM's period, in microseconds

    /// <summary>
    /// A motor whose driver takes its speed and direction on <paramref name="in1"/> and <paramref name="in2"/>, both PWM
    /// pins, with a standby pin (a DRV8833's nSLEEP; -1 for none): sets the standby pin high, and makes both inputs PWM
    /// outputs at <paramref name="frequency"/> Hz (1000), low: the motor free.
    /// </summary>
    public TwoPinMotor(int in1, int in2, int standby = -1, int frequency = 1000)
    {
        _in1 = Stored(in1);
        _in2 = Stored(in2);
        _standby = Stored(standby);
        frequency = frequency > 0 ? frequency : 1000;
        _period = 1_000_000 / frequency;
        Pin.Write(_standby - 1, true);
        Pin.Output(_standby - 1);
        if (_in1 != 0)
        {
            Pwm.Output(_in1 - 1, frequency);
        }

        if (_in2 != 0)
        {
            Pwm.Output(_in2 - 1, frequency);
        }
    }

    /// <summary>
    /// Runs the motor at <paramref name="percent"/> of full speed, -100 to 100 (any other as the nearest end): forward
    /// (IN1 high, IN2's PWM low that share of each period) above 0, backward (IN2 high, IN1's PWM) below, free at 0
    /// (<see cref="Coast"/>).
    /// </summary>
    public void Speed(int percent)
    {
        Drive(percent, false, out var in1, out var in2);
        Set(in1, in2);
    }

    /// <summary>Stops the motor short: both inputs high, a brake on the DRV8833 and the MX1508 alike.</summary>
    public void Brake()
    {
        Drive(0, true, out var in1, out var in2);
        Set(in1, in2);
    }

    /// <summary>Lets the motor run down by itself: both inputs low, the driver's outputs off.</summary>
    public void Coast() => Speed(0);

    /// <summary>
    /// What a driver's two inputs take for <paramref name="percent"/> of full speed (-100 to 100, any other as the
    /// nearest end), or for a brake (<paramref name="brake"/>): the share of each period, in percent, that
    /// <paramref name="in1"/> and <paramref name="in2"/> are high (0 always low, 100 always high). Forward: in1 100 and
    /// in2 100 - percent; backward: in1 100 + percent (100 - the speed) and in2 100; 0: both 0 (the motor free); a brake:
    /// both 100.
    /// </summary>
    public static void Drive(int percent, bool brake, out int in1, out int in2)
    {
        if (brake)
        {
            in1 = 100;
            in2 = 100;
            return;
        }

        percent = percent > 100 ? 100 : percent < -100 ? -100 : percent;
        in1 = percent > 0 ? 100 : percent < 0 ? 100 + percent : 0;
        in2 = percent < 0 ? 100 : percent > 0 ? 100 - percent : 0;
    }

    /// <summary>
    /// The pulse, in microseconds, of <paramref name="percent"/> (0 to 100) of a <paramref name="period"/> of that many
    /// microseconds, rounded; at 100, twice the period, which keeps the pin high on every chip whatever period its PWM
    /// really makes (<see cref="Motor.Pulse"/>).
    /// </summary>
    public static int Pulse(int percent, int period) => Motor.Pulse(percent, period);

    /// <summary>The inputs' PWM to <paramref name="in1"/> and <paramref name="in2"/> percent of each period.</summary>
    private void Set(int in1, int in2)
    {
        if (_in1 != 0)
        {
            Pwm.PulseMicroseconds(_in1 - 1, Pulse(in1, _period));
        }

        if (_in2 != 0)
        {
            Pwm.PulseMicroseconds(_in2 - 1, Pulse(in2, _period));
        }
    }

    /// <summary>A pin as the fields keep it: its number + 1; 0 for -1 and any other that is not 0 to 254.</summary>
    private static byte Stored(int pin) => (uint)pin < 255 ? (byte)(pin + 1) : (byte)0;
}
