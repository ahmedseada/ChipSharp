using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A DC motor through one channel of an H-bridge driver, an L298N or a TB6612FNG module: a PWM pin for its speed (ENA,
/// or PWMA) and two pins for its direction (IN1 and IN2, or AIN1 and AIN2). Make one for each motor (a dual board is
/// two); <c>new</c> makes the pins outputs and the PWM pin a PWM output, the motor free; then drive it:
/// <code>
/// var left = new Motor(pwm: 2, in1: 3, in2: 4);               // an L298N's ENA, IN1, IN2
/// var right = new Motor(pwm: 6, in1: 7, in2: 8, standby: 9);  // a TB6612FNG's PWMB, BIN1, BIN2 and STBY
/// left.Speed(60);                           // forward at 60%
/// right.Speed(-100);                        // backward, full
/// left.Brake();                             // stops it short
/// right.Coast();                            // lets it run down
/// </code>
/// A driver with two inputs a motor and no enable pin, a DRV8833 or an "L298N mini" (an MX1508), is a
/// <see cref="TwoPinMotor"/>, with the same members.
/// </summary>
/// <remarks>
/// <para>
/// How each chip takes its inputs, and what this driver sets. The L298 (STMicroelectronics' datasheet, the
/// bidirectional DC motor control figure and table): with EN high, IN1 high and IN2 low turn the motor one way, IN1 low
/// and IN2 high the other, IN1 = IN2 is a fast stop (a brake); EN low lets it run free (coast); a PWM on EN sets the
/// speed. The TB6612FNG (Toshiba's datasheet, "H-SW control function"): IN1 high and IN2 low with PWM high is CW, IN1
/// low and IN2 high CCW, PWM low a short brake, IN1 and IN2 both high a short brake, both low a stop with the outputs
/// off, STBY low standby. So <see cref="Speed"/> sets IN1 and IN2 for the direction and the PWM's duty cycle for the
/// speed (while the PWM is low, the L298 lets the motor run, the TB6612FNG brakes it: both run it at about that share of
/// full speed); <see cref="Brake"/> sets both inputs high and the PWM high, a brake on both; <see cref="Coast"/> (and
/// <c>Speed(0)</c>) both inputs low and the PWM low: free on the L298 (EN low), outputs off on the TB6612FNG. The
/// standby pin, when there is one, is set high (running) by <c>new</c>. <see cref="Drive"/> and <see cref="Pulse"/>
/// work it out.
/// </para>
/// <para>
/// The PWM runs at 1000 Hz unless <c>frequency</c> says otherwise (the L298 takes a few tens of kHz at most, the TB6612FNG
/// 100 kHz; 20 kHz is out of hearing). The duty cycle is a pulse of whole microseconds (<see cref="Pwm.PulseMicroseconds"/>:
/// no floating-point code), a share of the period of the frequency asked for: 600 us of 1000 at 60%; above 10 kHz the
/// steps are coarser (at 20 kHz, 1 us is 2%). On the Arduino Uno pin 9 makes 1000 Hz exactly; pins 5 and 6 make 977 Hz
/// and pin 3 980 Hz, so a pulse worked out for 1000 Hz there is 2% short of the share asked (ask those frequencies, 977
/// or 980, for exact shares). Full speed is always fully on.
/// </para>
/// <para>
/// A struct of 8 bytes and no heap. Nothing waits, so an interrupt handler can call it; nothing allocates and nothing
/// stops the program but a frequency the chip's PWM cannot make (as <see cref="Pwm.Output"/>): a speed outside -100 to
/// 100 is the nearest end. A motor made with <c>default</c> has no pins and drives nothing, nor do pin numbers outside 0
/// to 254. A motor draws far more current than a pin gives: the driver's own supply runs it, its GND the board's too.
/// </para>
/// <para>
/// How it is proven, so far: <see cref="Drive"/> and <see cref="Pulse"/> by PC unit tests (forward, backward, brake,
/// coast, the ends, against both chips' truth tables); the struct by a PC test that checks and lowers a program of it
/// as chipsharp does for the Uno and the CH32V003 (no heap, no floating-point code). Builds for each chip, their sizes,
/// and runs in the simulators and on a board come later: a real driver and motor on a board will be its first run.
/// </para>
/// <para>
/// Plain C# over <see cref="Pin.Output"/>, <see cref="Pin.Write"/>, <see cref="Pwm.Output"/> and
/// <see cref="Pwm.PulseMicroseconds"/>: ChipSharp compiles what a program calls of it with the program, and nothing of
/// it into one that does not. On .NET itself <c>new</c> reaches ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Motor
{
    private readonly byte _pwm, _in1, _in2, _standby;   // each pin + 1, so that 0 (a motor made with default) is none
    private readonly int _period;                       // the PWM's period, in microseconds

    /// <summary>
    /// A motor whose driver takes its speed on <paramref name="pwm"/> and its direction on <paramref name="in1"/> and
    /// <paramref name="in2"/>, with a standby pin (a TB6612FNG's STBY; -1 for none, an L298N): makes them outputs, the
    /// standby pin high, and <paramref name="pwm"/> a PWM output at <paramref name="frequency"/> Hz (1000), the motor
    /// free.
    /// </summary>
    public Motor(int pwm, int in1, int in2, int standby = -1, int frequency = 1000)
    {
        _pwm = Stored(pwm);
        _in1 = Stored(in1);
        _in2 = Stored(in2);
        _standby = Stored(standby);
        frequency = frequency > 0 ? frequency : 1000;
        _period = 1_000_000 / frequency;
        Pin.Output(_in1 - 1);
        Pin.Output(_in2 - 1);
        Pin.Output(_standby - 1);
        Pin.Write(_standby - 1, true);
        if (_pwm != 0)
        {
            Pwm.Output(_pwm - 1, frequency);
        }
    }

    /// <summary>
    /// Runs the motor at <paramref name="percent"/> of full speed, -100 to 100 (any other as the nearest end): forward
    /// (IN1 high) above 0, backward (IN2 high) below, free at 0 (<see cref="Coast"/>).
    /// </summary>
    public void Speed(int percent)
    {
        var duty = Drive(percent, false, out var in1, out var in2);
        Set(in1, in2, duty);
    }

    /// <summary>Stops the motor short: both inputs high and the PWM high, a brake on the L298 and the TB6612FNG alike.</summary>
    public void Brake()
    {
        var duty = Drive(0, true, out var in1, out var in2);
        Set(in1, in2, duty);
    }

    /// <summary>Lets the motor run down by itself: both inputs low and the PWM low.</summary>
    public void Coast() => Speed(0);

    /// <summary>
    /// What a driver's inputs take for <paramref name="percent"/> of full speed (-100 to 100, any other as the nearest
    /// end), or for a brake (<paramref name="brake"/>): the duty cycle in percent (0 to 100), and <paramref name="in1"/>
    /// and <paramref name="in2"/>. Forward: in1 high, in2 low; backward: in1 low, in2 high; 0: both low and duty 0 (the
    /// motor free); a brake: both high and duty 100.
    /// </summary>
    public static int Drive(int percent, bool brake, out bool in1, out bool in2)
    {
        if (brake)
        {
            in1 = true;
            in2 = true;
            return 100;
        }

        in1 = percent > 0;
        in2 = percent < 0;
        return percent > 100 ? 100 : percent < -100 ? 100 : percent < 0 ? -percent : percent;
    }

    /// <summary>
    /// The pulse, in microseconds, of <paramref name="percent"/> (0 to 100) of a <paramref name="period"/> of that many
    /// microseconds, rounded; at 100, twice the period, which keeps the pin high on every chip whatever period its PWM
    /// really makes.
    /// </summary>
    public static int Pulse(int percent, int period) =>
        percent >= 100 ? period * 2 : percent <= 0 ? 0 : (period * percent + 50) / 100;

    /// <summary>The inputs to <paramref name="in1"/> and <paramref name="in2"/>, the PWM to <paramref name="duty"/> percent.</summary>
    private readonly void Set(bool in1, bool in2, int duty)
    {
        Pin.Write(_in1 - 1, in1);
        Pin.Write(_in2 - 1, in2);
        if (_pwm != 0)
        {
            Pwm.PulseMicroseconds(_pwm - 1, Pulse(duty, _period));
        }
    }

    /// <summary>A pin as the fields keep it: its number + 1; 0 for -1 and any other that is not 0 to 254.</summary>
    private static byte Stored(int pin) => (uint)pin < 255 ? (byte)(pin + 1) : (byte)0;
}
