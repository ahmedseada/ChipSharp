using System.Diagnostics;
using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A stepper motor through a step/direction driver, an A4988 or a DRV8825 module: one pin pulsed for each (micro)step
/// (STEP), one for the way (DIR), and maybe one to switch the outputs on and off (ENABLE). Make one for each motor;
/// <c>new</c> makes the pins outputs, the driver enabled; then step it, waiting (<see cref="Step"/>) or while the program
/// does other things (<see cref="Move"/> and <see cref="Update"/>), with a ramp up to speed and down again:
/// <code>
/// var axis = new StepDir(step: 2, dir: 3, enable: 4);
/// axis.Step(200, stepsPerSecond: 400);                          // a turn of a 1.8-degree motor, in full steps
/// axis.Step(-3200, stepsPerSecond: 2000, acceleration: 4000);   // a turn back at 1/16 steps, ramped
/// axis.Enable(false);                                           // outputs off: no holding, no heat
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The A4988 (Allegro's datasheet, Figure 1 and the pin descriptions): a rising edge on STEP moves one (micro)step, DIR
/// says which way; STEP high and low at least 1 us each, DIR set at least 200 ns before the edge. ENABLE low turns the
/// outputs on, SLEEP low sleeps (1 ms to wake), RESET low resets (the modules tie RESET to SLEEP). The DRV8825 (Texas
/// Instruments SLVSA73, 7.6): STEP high and low at least 1.9 us, DIR 650 ns before, up to 250 kHz; nENBL, nSLEEP and
/// nRESET active low, 1.7 ms to wake. So this driver sets DIR, waits at least 2 us, and makes each STEP pulse at least
/// 2 us high (it waits on the clock, <see cref="Stopwatch.GetTimestamp"/>, not with <see cref="Timing"/>), which serves
/// both. The microsteps are the driver's MS1 MS2 MS3 (A4988) or MODE0 MODE1 MODE2 (DRV8825) pins:
/// <see cref="A4988Mode"/> and <see cref="Drv8825Mode"/> give their levels, <see cref="Microsteps"/> sets three pins to
/// them; a module whose mode pins are wired to levels needs none of it. A motor of 1.8 degrees a step makes 200 full
/// steps a turn, times the microsteps.
/// </para>
/// <para>
/// Above a few hundred steps a second a motor needs to be brought up to speed, or it stalls: with an
/// <c>acceleration</c> (steps a second, each second), a move starts slowly, speeds up evenly to its speed, holds it, and
/// slows down evenly to stop at its last step; a move too short to reach its speed turns round half way. The intervals
/// are David Austin's ("Generate stepper-motor speed profiles in real time", Embedded Systems Programming, January
/// 2005), as AccelStepper's <c>computeNewSpeed</c> has them: the first c0 = 0.676 x sqrt(2 / acceleration) s, then each
/// c(n) = c(n-1) - 2 c(n-1) / (4n + 1) (<see cref="NextInterval"/>), and the same backward to slow down
/// (<see cref="Ramp"/>); kept in 1/256 microseconds, so the ramp does not stall in whole microseconds, whole numbers
/// only (one division a step, and one integer square root a move: no floating-point code). The divisions are a long
/// division of the driver's own, a bit at a time: C#'s <c>/</c> by a variable would bring the runtime's check of the
/// divisor and its message (some 900 bytes on the Arduino Uno). Without an acceleration (0, the default) every step
/// comes at the speed.
/// </para>
/// <para>
/// The steps are timed from <see cref="Stopwatch.GetTimestamp"/>, each due one interval after the one before, so the
/// rate does not drift with the time the calls take. <see cref="Step"/> waits between steps
/// (<see cref="Timing.DelayMicroseconds"/>), so an interrupt handler cannot call it; <see cref="Move"/>,
/// <see cref="Update"/> and <see cref="Enable"/> wait only the 2 us of a pulse: <see cref="Update"/> takes the next step
/// when it is due, so call it more often than the steps come (or from a timer's event: then keep the motor in a static
/// field the handler alone uses, made in its initializer, as a struct field cannot be shared with <c>Main</c>). Each
/// step takes the time of the calls and of its 2 us pulse: on the Arduino Uno at 16 MHz, tens of microseconds, which
/// with the division of a ramp limits it to some thousands of steps a second.
/// </para>
/// <para>
/// A struct of 28 bytes and no heap. Nothing allocates and nothing stops the program: a speed of 0 or
/// less is 1 step a second, an acceleration above 2,000,000 that much. A driver made with <c>default</c> has no pins and
/// steps nothing (it counts, in its <see cref="Position"/>), nor do pin numbers outside 0 to 254.
/// </para>
/// <para>
/// How it is proven, so far: <see cref="NextInterval"/>, <see cref="Ramp"/>, <see cref="FirstInterval"/> and the mode
/// levels by PC unit tests (a ramp up, a hold, a ramp down that ends as it began, a short move that turns round half
/// way, AccelStepper's first intervals, the A4988's and DRV8825's tables); the struct by a PC test that checks and
/// lowers a program of it as chipsharp does for the Uno and the CH32V003 (no heap, no floating-point code); the long
/// division against C#'s for every interval, step and acceleration tried. Its flash on each chip: the tables in
/// docs/components/pin-pwm-serial-parts.md. Runs in the simulators and on a board come later: a real driver and motor
/// on a board will be its first run.
/// </para>
/// <para>
/// Plain C# over <see cref="Pin.Output"/>, <see cref="Pin.Write"/>, <see cref="Stopwatch.GetTimestamp"/> and
/// <see cref="Timing.DelayMicroseconds"/>: ChipSharp compiles what a program calls of it with the program, and nothing
/// of it into one that does not. On .NET itself <c>new</c> reaches ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct StepDir
{
    /// <summary>The 1/256 microseconds of a microsecond: the unit the ramp's intervals are kept in.</summary>
    private const int Fraction = 256;

    /// <summary>0.676 x sqrt(2) x 1,000,000, rounded down: c0 in microseconds is this over the square root of the acceleration.</summary>
    private const int First = 956_008;

    private readonly byte _step, _dir, _enable;     // each pin + 1, so that 0 (a driver made with default) is none
    private byte _carry;                            // the 1/256 microseconds of the next step's time
    private int _position;                          // the steps taken, forward up
    private int _left;                              // of the move: the steps still to take, negative backward
    private int _interval;                          // of the move: 1/256 microseconds from one step to the next
    private int _minimum;                           // of the move: the interval at its speed, in 1/256 microseconds
    private int _ramp;                              // of the move: Ramp's index, -1 before the first step
    private int _due;                               // when the next step is due, in microseconds

    /// <summary>
    /// A driver that takes STEP on <paramref name="step"/> and DIR on <paramref name="dir"/>, and maybe ENABLE (active
    /// low, as the A4988's and the DRV8825's) on <paramref name="enable"/> (-1: none, the module's own pull-down keeps it
    /// enabled): makes them outputs, low, so the driver is enabled.
    /// </summary>
    public StepDir(int step, int dir, int enable = -1)
    {
        _step = Stored(step);
        _dir = Stored(dir);
        _enable = Stored(enable);
        _carry = 0;
        _position = 0;
        _left = 0;
        _interval = 0;
        _minimum = 0;
        _ramp = -1;
        _due = 0;
        Pin.Output(_step - 1);
        Pin.Output(_dir - 1);
        Pin.Output(_enable - 1);
    }

    /// <summary>The steps taken since <c>new</c> (or since it was set), forward (DIR high) up, backward down.</summary>
    public int Position
    {
        readonly get => _position;
        set => _position = value;
    }

    /// <summary>Whether a move <see cref="Move"/> started still has steps to take.</summary>
    public readonly bool Moving => _left != 0;

    /// <summary>
    /// Turns the driver's outputs on (true: ENABLE low) or off (the motor no longer holds, and nothing grows warm).
    /// Nothing without an ENABLE pin.
    /// </summary>
    public readonly void Enable(bool on) => Pin.Write(_enable - 1, !on);

    /// <summary>
    /// Takes <paramref name="steps"/> steps, forward (DIR high), or backward when negative, at
    /// <paramref name="stepsPerSecond"/>, with a ramp of <paramref name="acceleration"/> steps a second each second up to
    /// that speed and down again (0: none, every step at the speed): the first at once; it returns at the last step
    /// (with no ramp, once its interval is over too, so moves one after the other keep the rate). It waits.
    /// </summary>
    public void Step(int steps, int stepsPerSecond, int acceleration = 0)
    {
        Move(steps, stepsPerSecond, acceleration);
        while (Update())
        {
            var wait = _due - Now();
            if (wait > 0)
            {
                Timing.DelayMicroseconds(wait);
            }
        }

        var rest = _due - Now();
        if (acceleration <= 0 && rest > 0)
        {
            Timing.DelayMicroseconds(rest);
        }
    }

    /// <summary>
    /// Starts a move of <paramref name="steps"/> steps (negative: backward) at <paramref name="stepsPerSecond"/>, with a
    /// ramp of <paramref name="acceleration"/> (0: none), which <see cref="Update"/> takes, the first at its first call:
    /// sets DIR and waits the 2 us a driver takes to see it. A move under way is replaced (with no ramp down).
    /// </summary>
    public void Move(int steps, int stepsPerSecond, int acceleration = 0)
    {
        _left = steps;
        _minimum = Fraction * Interval(stepsPerSecond);
        _interval = acceleration > 0 ? Fraction * FirstInterval(acceleration) : _minimum;
        if (_interval < _minimum)
        {
            _interval = _minimum;
        }

        _ramp = -1;
        _carry = 0;
        Pin.Write(_dir - 1, steps > 0);
        Hold(Now());
        _due = Now();
    }

    /// <summary>
    /// Takes the next step of the move when it is due: a pulse on STEP at least 2 us high. True while the move has
    /// steps to take (<see cref="Moving"/>). It waits only for the pulse. A step called late is taken at once, and when
    /// it is a whole interval late or more the next is due an interval after it, so steps never come in a burst.
    /// </summary>
    public bool Update()
    {
        if (_left == 0)
        {
            return false;
        }

        var now = Now();
        if (now - _due < 0)
        {
            return true;
        }

        Pin.Write(_step - 1, true);
        Hold(now);
        Pin.Write(_step - 1, false);
        var forward = _left > 0;
        _position += forward ? 1 : -1;
        _left -= forward ? 1 : -1;
        if (_left == 0)
        {
            _due = now + (_interval >> 8);
            return false;
        }

        // the intervals are never negative: the 1/256 microseconds are their low 8 bits
        _interval = Ramp(_interval, _minimum, forward ? _left : -_left, ref _ramp);
        var time = _carry + _interval;
        _due += time >> 8;
        _carry = (byte)time;
        if (_due - now <= 0)
        {
            _due = now + (_interval >> 8);
        }

        return true;
    }

    /// <summary>
    /// The interval of a constant acceleration after <paramref name="interval"/> (in any unit), at step
    /// <paramref name="n"/> of the ramp: interval - 2 x interval / (4n + 1), Austin's equation 13 (AccelStepper's
    /// <c>_cn</c>). Shorter for n of 1 and up, speeding up; longer for n of -1 and down, slowing down (n = -m undoes step
    /// m); n is not 0. 4n + 1 is odd, so never 0 nor -1: the division always has a result.
    /// </summary>
    public static int NextInterval(int interval, int n) => interval - Quotient(2 * interval, 4 * n + 1);

    /// <summary>
    /// The interval to the next step of a ramped move, after a step that left <paramref name="left"/> steps (more than
    /// 0) to take, from <paramref name="interval"/> (the one before it) and the move's shortest,
    /// <paramref name="minimum"/>, in any one unit; <paramref name="index"/> (-1 before the first step) is where the move
    /// is on the ramp. After the first step the interval stays (the first, c0); then it shortens one ramp step at a time
    /// (<see cref="NextInterval"/>) down to the minimum, and lengthens again, a step for a step, once only as many steps
    /// are left as it took to speed up, so the move ends as slowly as it began. With the minimum from the start (no
    /// ramp) it stays.
    /// </summary>
    public static int Ramp(int interval, int minimum, int left, ref int index)
    {
        if (index < 0)
        {
            index = 0;
            return interval;
        }

        int n;
        if (left - 1 < index)
        {
            n = -index;                         // as many steps left as speeding up took: undo a step of the ramp
            index--;
        }
        else if (interval > minimum && left - 1 > index)
        {
            n = ++index;                        // a step further up the ramp
        }
        else
        {
            return interval;                    // at the speed
        }

        interval = NextInterval(interval, n);
        return interval < minimum ? minimum : interval;
    }

    /// <summary>
    /// The first interval of a ramp of <paramref name="acceleration"/> steps a second each second (1 to 2,000,000; any
    /// other as the nearest end), in microseconds: c0 = 0.676 x sqrt(2 / acceleration) s, AccelStepper's <c>_c0</c>
    /// (956008 us at 1, 30231 us at 1000, where AccelStepper's double makes 30231.6), within 0.01% of it.
    /// </summary>
    public static int FirstInterval(int acceleration)
    {
        var a = acceleration < 1 ? 1 : acceleration > 2_000_000 ? 2_000_000 : acceleration;

        // c0 = First x 2^shift / sqrt(a x 4^shift), with a x 4^shift as large as an int holds (shift at most 11, as
        // First x 2^11 is just below 2^31), so the square root keeps 4 to 5 digits
        var scaled = a;
        var first = First;
        for (var shift = 0; shift < 11 && scaled <= int.MaxValue >> 2; shift++)
        {
            scaled <<= 2;
            first <<= 1;
        }

        var root = SquareRoot(scaled);
        if (scaled - root * root > root)
        {
            root++;                                 // to the nearest
        }

        return (int)Divide((uint)(first + (root >> 1)), (uint)root);
    }

    /// <summary>The microseconds from one step to the next at <paramref name="stepsPerSecond"/> (1 for 0 or less).</summary>
    public static int Interval(int stepsPerSecond) => (int)Divide(1_000_000, (uint)(stepsPerSecond > 0 ? stepsPerSecond : 1));

    /// <summary>
    /// The A4988's MS1, MS2 and MS3 levels (bits 0, 1 and 2, high when set) for steps of 1 / <paramref name="divisor"/>
    /// (Allegro's Table 1): 1 full (000), 2 half (MS1), 4 quarter (MS2), 8 eighth (MS1 MS2), 16 sixteenth (all three);
    /// full steps for any other.
    /// </summary>
    public static int A4988Mode(int divisor) => divisor switch
    {
        2 => 0b001,
        4 => 0b010,
        8 => 0b011,
        16 => 0b111,
        _ => 0b000,
    };

    /// <summary>
    /// The DRV8825's MODE0, MODE1 and MODE2 levels (bits 0, 1 and 2) for steps of 1 / <paramref name="divisor"/>
    /// (SLVSA73, the microstepping table): 1 full (000), 2 (001), 4 (010), 8 (011), 16 (100), 32 (101); full steps for
    /// any other.
    /// </summary>
    public static int Drv8825Mode(int divisor) => divisor switch
    {
        2 => 0b001,
        4 => 0b010,
        8 => 0b011,
        16 => 0b100,
        32 => 0b101,
        _ => 0b000,
    };

    /// <summary>
    /// Makes <paramref name="pin0"/>, <paramref name="pin1"/> and <paramref name="pin2"/> (MS1 MS2 MS3, or MODE0 MODE1
    /// MODE2) outputs at the levels of <paramref name="mode"/>'s bits 0, 1 and 2: e.g.
    /// <c>StepDir.Microsteps(5, 6, 7, StepDir.A4988Mode(16))</c>. Set them while the motor stands.
    /// </summary>
    public static void Microsteps(int pin0, int pin1, int pin2, int mode)
    {
        Pin.Output(pin0);
        Pin.Write(pin0, (mode & 1) != 0);
        Pin.Output(pin1);
        Pin.Write(pin1, (mode & 2) != 0);
        Pin.Output(pin2);
        Pin.Write(pin2, (mode & 4) != 0);
    }

    /// <summary>
    /// Waits until at least 3 microseconds have gone since <paramref name="since"/> (a time read before the pin
    /// changed), on the clock: a STEP pulse's 2 us and more, and DIR's set-up. Where a read of the clock takes longer
    /// than that (5.6 us on the Uno, 15.7 us on the CH32V003), one read is the whole wait.
    /// </summary>
    private static void Hold(int since)
    {
        while (Now() - since < 4)
        {
        }
    }

    /// <summary>The integer square root of <paramref name="value"/> (0 or more): the largest r with r x r at most it.</summary>
    private static int SquareRoot(int value)
    {
        var root = 0;
        for (var bit = 1 << 30; bit != 0; bit >>= 2)
        {
            if (value >= root + bit)
            {
                value -= root + bit;
                root = (root >> 1) + bit;
            }
            else
            {
                root >>= 1;
            }
        }

        return root;
    }

    /// <summary>
    /// <paramref name="dividend"/> / <paramref name="divisor"/> (not 0), a bit at a time: the small chips have no
    /// division instruction, and C#'s <c>/</c> by a variable brings the runtime's check of the divisor and its message
    /// with it (some 900 bytes on the Arduino Uno, with the division's helpers); a long division is a few dozen.
    /// </summary>
    private static uint Divide(uint dividend, uint divisor)
    {
        // the divisor shifted up to the dividend's top bit, then subtracted on the way down where it goes: each time
        // one bit of the quotient (loops as long as the numbers make them, which the compiler keeps loops)
        var bit = 1u;
        while (divisor <= dividend && (divisor & 0x8000_0000) == 0)
        {
            divisor <<= 1;
            bit <<= 1;
        }

        var quotient = 0u;
        while (bit != 0)
        {
            if (dividend >= divisor)
            {
                dividend -= divisor;
                quotient |= bit;
            }

            divisor >>= 1;
            bit >>= 1;
        }

        return quotient;
    }

    /// <summary>
    /// C#'s <paramref name="dividend"/> / <paramref name="divisor"/> (towards zero) for a divisor other than 0 and -1:
    /// the sizes' <see cref="Divide"/>, with the sign.
    /// </summary>
    private static int Quotient(int dividend, int divisor)
    {
        var quotient = (int)Divide(dividend < 0 ? 0u - (uint)dividend : (uint)dividend,
            divisor < 0 ? 0u - (uint)divisor : (uint)divisor);
        return (dividend < 0) != (divisor < 0) ? -quotient : quotient;
    }

    /// <summary>The time now, in microseconds: the low 32 bits of the chip's clock.</summary>
    private static int Now() => (int)Stopwatch.GetTimestamp();

    /// <summary>A pin as the fields keep it: its number + 1; 0 for -1 and any other that is not 0 to 254.</summary>
    private static byte Stored(int pin) => (uint)pin < 255 ? (byte)(pin + 1) : (byte)0;
}
