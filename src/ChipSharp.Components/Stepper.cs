using System.Diagnostics;
using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A unipolar stepper motor through a ULN2003 driver board on four pins (IN1 to IN4): the 28BYJ-48, 4096 half-steps a
/// turn of its shaft. Make one for each motor; <c>new</c> makes the pins outputs, the coils off; then step it, waiting
/// (<see cref="Step"/>) or while the program does other things (<see cref="Move"/> and <see cref="Update"/>):
/// <code>
/// var motor = new Stepper(in1: 2, in2: 3, in3: 4, in4: 5);
/// motor.Step(Stepper.HalfStepsPerTurn / 4);  // a quarter turn, 500 half-steps a second: about 2 s
/// motor.Step(-512, stepsPerSecond: 250);     // an eighth of a turn back, slower
/// motor.Release();                           // the coils off: no more holding, no more heat
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The 28BYJ-48 (Kiatronics' datasheet, 5 V): 4 phases, a stride of 5.625 degrees / 64 a half-step through its gears of
/// about 1:64 (63.68395:1 by its teeth), so 4096 half-steps (2048 full steps) a turn as the datasheet counts them, about
/// 4076 by the true ratio. It turns up to about 15 rpm (some 1000 half-steps a second, unloaded at 5 V; 500 with
/// margin, the default here); start slower under load. The ULN2003 board's IN1 to IN4 drive coils A to D (blue, pink,
/// yellow, orange; red is the common +5 V). The half-step sequence over IN1 to IN4 is the datasheet's: 1000, 1100,
/// 0100, 0110, 0010, 0011, 0001, 1001; full steps (two coils at a time, more torque, <c>halfStep: false</c>) are 1100,
/// 0110, 0011, 1001. A positive count goes forward through the sequence, a negative one backward; which way the shaft
/// turns for forward depends on the motor's wiring, so try it, and give the other sign (or the pins the other way
/// round) to turn it the other way. Arduino's Stepper library (Stepper.cpp) drives four wires as an H-bridge does, which
/// is why its users pass a ULN2003's pins as IN1, IN3, IN2, IN4; this driver takes them in order.
/// </para>
/// <para>
/// Each coil draws about 250 mA at 5 V while it is on, from the board's own 5 V, never from a pin; between moves the
/// coils stay on and hold the shaft, and the motor and the ULN2003 grow warm: <see cref="Release"/> turns them off.
/// The steps are timed from <see cref="Stopwatch.GetTimestamp"/>, each due one interval after the one before, so the
/// rate does not drift with the time the calls take. <see cref="Step"/> waits between steps
/// (<see cref="Timing.DelayMicroseconds"/>), so an interrupt handler cannot call it; <see cref="Move"/>,
/// <see cref="Update"/> and <see cref="Release"/> do not wait: <see cref="Update"/> takes the next step when it is due,
/// so call it more often than the steps come (or from a timer's event: then keep the motor in a static field the
/// handler alone uses, made in its initializer, as a struct field cannot be shared with <c>Main</c>).
/// </para>
/// <para>
/// A struct of 24 bytes (21 on the Uno) and no heap: as many motors as a program has pins for. Nothing allocates and
/// nothing stops the program: a speed of 0 or less is 1 step a second. A motor made with <c>default</c> has no pins
/// and drives nothing (it steps all the same, in its <see cref="Position"/>), nor do pin numbers outside 0 to 254.
/// </para>
/// <para>
/// How it is proven, so far: <see cref="Coils"/> and <see cref="Interval"/> by PC unit tests (the 8 half-steps and the
/// 4 full steps, one coil change at a time, going round both ways); the struct by a PC test that checks and lowers a
/// program of it as chipsharp does for the Uno and the CH32V003 (no heap, its table constant data). Its flash on each
/// chip: the tables in docs/components/pin-pwm-serial-parts.md. Runs in the simulators and on a board come later: a
/// real 28BYJ-48 on a board will be its first run.
/// </para>
/// <para>
/// Plain C# over <see cref="Pin.Output"/>, <see cref="Pin.Write"/>, <see cref="Stopwatch.GetTimestamp"/> and
/// <see cref="Timing.DelayMicroseconds"/>: ChipSharp compiles what a program calls of it with the program, and nothing
/// of it into one that does not. On .NET itself <c>new</c> reaches ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Stepper
{
    /// <summary>The half-steps a turn of a 28BYJ-48's shaft, as its datasheet counts them (2048 full steps).</summary>
    public const int HalfStepsPerTurn = 4096;

    private readonly byte _in1, _in2, _in3, _in4;   // each pin + 1, so that 0 (a motor made with default) is none
    private readonly bool _halfStep;
    private int _position;                          // the steps taken, forward up: where the sequence is
    private int _left;                              // of the move: the steps still to take, negative backward
    private int _interval;                          // of the move: microseconds from one step to the next
    private int _due;                               // when the next step is due, in microseconds

    /// <summary>
    /// A motor whose ULN2003 board takes IN1 to IN4 on <paramref name="in1"/> to <paramref name="in4"/>, in half-steps
    /// (<paramref name="halfStep"/>, the default) or full steps: makes the pins outputs, every coil off.
    /// </summary>
    public Stepper(int in1, int in2, int in3, int in4, bool halfStep = true)
    {
        _in1 = Stored(in1);
        _in2 = Stored(in2);
        _in3 = Stored(in3);
        _in4 = Stored(in4);
        _halfStep = halfStep;
        _position = 0;
        _left = 0;
        _interval = 0;
        _due = 0;
        Pin.Output(_in1 - 1);
        Pin.Output(_in2 - 1);
        Pin.Output(_in3 - 1);
        Pin.Output(_in4 - 1);
    }

    /// <summary>The steps taken since <c>new</c> (or since it was set), forward up, backward down.</summary>
    public int Position
    {
        readonly get => _position;
        set => _position = value;
    }

    /// <summary>Whether a move <see cref="Move"/> started still has steps to take.</summary>
    public readonly bool Moving => _left != 0;

    /// <summary>
    /// Takes <paramref name="steps"/> steps (half-steps, or full steps), forward, or backward when negative, at
    /// <paramref name="stepsPerSecond"/> (500): the first at once, then one each interval; it returns once the last
    /// interval is over, so moves one after the other keep the rate. The coils stay on. It waits.
    /// </summary>
    public void Step(int steps, int stepsPerSecond = 500)
    {
        Move(steps, stepsPerSecond);
        while (Update())
        {
            var wait = _due - Now();
            if (wait > 0)
            {
                Timing.DelayMicroseconds(wait);
            }
        }

        var rest = _due - Now();
        if (rest > 0)
        {
            Timing.DelayMicroseconds(rest);
        }
    }

    /// <summary>
    /// Starts a move of <paramref name="steps"/> steps (negative: backward) at <paramref name="stepsPerSecond"/>,
    /// which <see cref="Update"/> takes, the first at its first call. It does not wait; a move under way is replaced.
    /// </summary>
    public void Move(int steps, int stepsPerSecond = 500)
    {
        _left = steps;
        _interval = Interval(stepsPerSecond);
        _due = Now();
    }

    /// <summary>
    /// Takes the next step of the move when it is due; true while the move has steps to take (<see cref="Moving"/>).
    /// It does not wait. A step called late is taken at once, and when it is a whole interval late or more the next is
    /// due an interval after it, so steps never come in a burst.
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

        var forward = _left > 0;
        _position += forward ? 1 : -1;
        _left -= forward ? 1 : -1;
        Write(Coils(_position, _halfStep));
        _due += _interval;
        if (_due - now <= 0)
        {
            _due = now + _interval;
        }

        return _left != 0;
    }

    /// <summary>Turns every coil off: the shaft no longer holds, and nothing grows warm. A move under way stops.</summary>
    public void Release()
    {
        _left = 0;
        Write(0);
    }

    /// <summary>
    /// The coils that are on at step <paramref name="step"/> of the sequence (any int: the sequence goes round), bit 0
    /// for IN1 to bit 3 for IN4: in half-steps 1000, 1100, 0100, 0110, 0010, 0011, 0001, 1001 over IN1 to IN4 (0x1, 0x3,
    /// 0x2, 0x6, 0x4, 0xC, 0x8, 0x9), in full steps 1100, 0110, 0011, 1001 (0x3, 0x6, 0xC, 0x9).
    /// </summary>
    public static int Coils(int step, bool halfStep) => HalfSteps[halfStep ? step & 7 : (step * 2 + 1) & 7];

    /// <summary>The microseconds from one step to the next at <paramref name="stepsPerSecond"/> (1 for 0 or less).</summary>
    public static int Interval(int stepsPerSecond) => 1_000_000 / (stepsPerSecond > 0 ? stepsPerSecond : 1);

    /// <summary>The half-step sequence, IN1 in bit 0: constant data, in flash. Full steps are its odd entries.</summary>
    private static ReadOnlySpan<byte> HalfSteps => [0x1, 0x3, 0x2, 0x6, 0x4, 0xC, 0x8, 0x9];

    /// <summary>IN1 to IN4 as <paramref name="coils"/> has them, bit 0 for IN1.</summary>
    private readonly void Write(int coils)
    {
        Pin.Write(_in1 - 1, (coils & 1) != 0);
        Pin.Write(_in2 - 1, (coils & 2) != 0);
        Pin.Write(_in3 - 1, (coils & 4) != 0);
        Pin.Write(_in4 - 1, (coils & 8) != 0);
    }

    /// <summary>The time now, in microseconds: the low 32 bits of the chip's clock.</summary>
    private static int Now() => (int)Stopwatch.GetTimestamp();

    /// <summary>A pin as the fields keep it: its number + 1; 0 for -1 and any other that is not 0 to 254.</summary>
    private static byte Stored(int pin) => (uint)pin < 255 ? (byte)(pin + 1) : (byte)0;
}
