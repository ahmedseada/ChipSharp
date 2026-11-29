using System.Reflection;
using System.Runtime.CompilerServices;
using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// The logic of ChipSharp.Components' pin, PWM and stepper parts on .NET, where it runs as it does on a chip: Button's
/// debouncing (bounces, a glitch, a long press, the clock going round), Encoder's quadrature table (whole cycles both
/// ways, bounces, an invalid jump, half a cycle and back), Relay's levels, Buzzer's notes and half periods, Servo's
/// angles, Motor's inputs against the L298's and the TB6612FNG's truth tables, Stepper's coil sequences and StepDir's
/// ramp (AccelStepper's first interval, a trapezoid, a triangle, the A4988's and DRV8825's mode tables); the struct
/// sizes and members; and a part made with default doing nothing, while one made with new reaches ChipSharp.Hardware,
/// which runs on a chip only. (<see cref="PinPartsProgramTests"/> checks and lowers them in a program; builds for each
/// chip, their sizes, and runs in the simulators and on boards come later.)
/// </summary>
public sealed class PinPartsLogicTests
{
    [Fact]
    public void Each_part_is_a_struct_of_the_size_its_doc_says_with_the_members_the_README_lists()
    {
        // the layouts as .NET makes them on a 64-bit PC: the same fields as on a chip (the Uno packs them tighter)
        Assert.Equal(12, Unsafe.SizeOf<Button>());
        Assert.Equal(8, Unsafe.SizeOf<Encoder>());
        Assert.Equal(3, Unsafe.SizeOf<Relay>());
        Assert.Equal(8, Unsafe.SizeOf<Buzzer>());
        Assert.Equal(6, Unsafe.SizeOf<Servo>());
        Assert.Equal(8, Unsafe.SizeOf<Motor>());
        Assert.Equal(24, Unsafe.SizeOf<Stepper>());
        Assert.Equal(28, Unsafe.SizeOf<StepDir>());
        Assert.All(new[] { typeof(Button), typeof(Encoder), typeof(Relay), typeof(Buzzer), typeof(Servo), typeof(Motor),
            typeof(Stepper), typeof(StepDir), typeof(Gps) }, type =>
        {
            Assert.True(type.IsValueType, type.Name);
            Assert.Equal("ChipSharp.Components", type.Namespace);
        });

        Assert.Equal(["Down", "Pressed", "Released"], Properties(typeof(Button)));
        Assert.Equal(["Update()"], Methods(typeof(Button)));
        Assert.Equal(["Update()"], Methods(typeof(Encoder)));
        Assert.Equal(["Off()", "On()", "Set(Boolean on)", "Toggle()"], Methods(typeof(Relay)));
        Assert.Equal(["Off()", "Play(Int32 hertz, Int32 milliseconds)", "Tone(Int32 hertz)"], Methods(typeof(Buzzer)));
        Assert.Equal(["Angle(Int32 degrees)", "Pulse(Int32 microseconds)", "Stop()"], Methods(typeof(Servo)));
        Assert.Equal(["Brake()", "Coast()", "Speed(Int32 percent)"], Methods(typeof(Motor)));
        Assert.Equal(["Move(Int32 steps, Int32 stepsPerSecond = 500)", "Release()",
            "Step(Int32 steps, Int32 stepsPerSecond = 500)", "Update()"], Methods(typeof(Stepper)));
        Assert.Equal(["Enable(Boolean on)", "Move(Int32 steps, Int32 stepsPerSecond, Int32 acceleration = 0)",
            "Step(Int32 steps, Int32 stepsPerSecond, Int32 acceleration = 0)", "Update()"], Methods(typeof(StepDir)));
    }

    [Fact]
    public void On_dotnet_a_part_made_with_new_reaches_ChipSharp_Hardware_and_one_made_with_default_does_nothing()
    {
        Assert.StartsWith("ChipSharp.Hardware.Pin.Input runs on a chip",
            Assert.Throws<PlatformNotSupportedException>(() => new Button(2)).Message);
        Assert.StartsWith("ChipSharp.Hardware.Pin.Input runs on a chip",
            Assert.Throws<PlatformNotSupportedException>(() => new Encoder(2, 3)).Message);
        Assert.StartsWith("ChipSharp.Hardware.Pin.Output runs on a chip",
            Assert.Throws<PlatformNotSupportedException>(() => new Relay(7)).Message);
        Assert.StartsWith("ChipSharp.Hardware.Pin.Output runs on a chip",
            Assert.Throws<PlatformNotSupportedException>(() => new Buzzer(15)).Message);
        Assert.StartsWith("ChipSharp.Hardware.Pwm.Output runs on a chip",
            Assert.Throws<PlatformNotSupportedException>(() => new Servo(22)).Message);
        Assert.StartsWith("ChipSharp.Hardware.Pin.Output runs on a chip",
            Assert.Throws<PlatformNotSupportedException>(() => new Motor(2, 3, 4)).Message);
        Assert.StartsWith("ChipSharp.Hardware.Pin.Output runs on a chip",
            Assert.Throws<PlatformNotSupportedException>(() => new Stepper(2, 3, 4, 5)).Message);
        Assert.StartsWith("ChipSharp.Hardware.Pin.Output runs on a chip",
            Assert.Throws<PlatformNotSupportedException>(() => new StepDir(2, 3)).Message);

        // no pin: nothing read, no PWM started, no move
        var button = default(Button);
        Assert.False(button.Update());
        Assert.False(button.Down || button.Pressed || button.Released);
        var knob = default(Encoder);
        Assert.Equal(0, knob.Update());
        Assert.Equal(0, knob.Position);
        var buzzer = default(Buzzer);
        buzzer.Tone(Note.A4);
        buzzer.Off();
        var servo = default(Servo);
        servo.Angle(90);
        servo.Pulse(1500);
        servo.Stop();
        var stepper = default(Stepper);
        Assert.False(stepper.Moving);
        Assert.False(stepper.Update());
        var axis = default(StepDir);
        Assert.False(axis.Moving);
        Assert.False(axis.Update());
        Assert.False(default(Relay).IsOn);
    }

    [Fact]
    public void A_button_counts_a_press_10_ms_after_its_last_bounce_and_a_release_10_ms_after_it_is_let_go()
    {
        // the simulators' schedule: down at 100 ms, bouncing until 101.8 ms, up at 300 ms; read every 0.1 ms
        var events = Debounce(10_000, 400_000, 100, (100_000, true), (100_400, false), (100_900, true), (101_300, false),
            (101_800, true), (300_000, false));

        Assert.Equal([(111_800, "pressed"), (310_000, "released")], events);
    }

    [Fact]
    public void A_glitch_shorter_than_the_debounce_time_counts_nothing_and_a_long_press_counts_once()
    {
        Assert.Empty(Debounce(10_000, 100_000, 100, (20_000, true), (29_900, false)));
        Assert.Equal([(60_000, "pressed"), (2_060_000, "released")],
            Debounce(10_000, 3_000_000, 1000, (50_000, true), (2_050_000, false)));

        // 0: every change at once; another debounce time, read every 1 ms
        Assert.Equal([(5_000, "pressed"), (6_000, "released")], Debounce(0, 10_000, 1000, (5_000, true), (6_000, false)));
        Assert.Equal([(25_000, "pressed")], Debounce(20_000, 50_000, 1000, (5_000, true)));
    }

    [Fact]
    public void A_button_debounces_across_the_clocks_low_32_bits_going_round()
    {
        var since = 0;
        var start = int.MaxValue - 3_000;
        var state = Button.Step(0, true, start, ref since, 10_000);
        Assert.Equal(Button.StateRead, state);
        state = Button.Step(state, true, unchecked(start + 9_999), ref since, 10_000);
        Assert.Equal(Button.StateRead, state);
        state = Button.Step(state, true, unchecked(start + 10_000), ref since, 10_000);
        Assert.Equal(Button.StateDown | Button.StateRead | Button.StateChanged, state);
        Assert.Equal(Button.StateDown | Button.StateRead, Button.Step(state, true, unchecked(start + 20_000), ref since, 10_000));
    }

    [Fact]
    public void An_encoder_counts_a_detent_at_the_end_of_each_whole_cycle_up_clockwise_when_A_falls_first()
    {
        // at rest both high; clockwise A (CLK) falls first, then B (DT), A rises, B rises
        (bool, bool)[] clockwise = [(false, true), (false, false), (true, false), (true, true)];
        (bool, bool)[] anticlockwise = [(true, false), (false, false), (false, true), (true, true)];

        Assert.Equal([0, 0, 0, 1], Turn(clockwise));
        Assert.Equal([0, 0, 0, -1], Turn(anticlockwise));

        // three detents clockwise, one back: the positions the simulators' runs print
        var positions = new List<int>();
        var position = 0;
        var state = 0;
        foreach (var (a, b) in clockwise.Concat(clockwise).Concat(clockwise).Concat(anticlockwise))
        {
            state = Encoder.Step(state, a, b, out var delta);
            if (delta != 0)
            {
                position += delta;
                positions.Add(position);
            }
        }

        Assert.Equal([1, 2, 3, 2], positions);
        Assert.Equal(0, state);
    }

    [Fact]
    public void An_encoder_counts_nothing_for_bounces_an_invalid_jump_or_half_a_cycle_and_back()
    {
        // A bounces as it closes, B as it opens: still one detent
        Assert.Equal(1, Turn((false, true), (true, true), (false, true), (false, false), (true, false), (true, true),
            (true, false), (true, true)).Sum());
        Assert.Equal(-1, Turn((true, false), (true, true), (true, false), (false, false), (false, true), (false, false),
            (false, true), (true, true)).Sum());

        // both at once, and back; half a cycle each way and back
        Assert.Equal(0, Turn((false, false), (true, true)).Sum(d => Math.Abs(d)));
        Assert.Equal(0, Turn((false, true), (false, false), (false, true), (true, true)).Sum(d => Math.Abs(d)));
        Assert.Equal(0, Turn((true, false), (false, false), (true, false), (true, true)).Sum(d => Math.Abs(d)));

        // a state from elsewhere counts as at rest
        Assert.Equal(Encoder.Step(0, false, true, out _), Encoder.Step(9, false, true, out var none));
        Assert.Equal(0, none);
    }

    [Fact]
    public void A_relay_is_on_at_a_low_level_when_active_low_and_at_a_high_one_otherwise()
    {
        Assert.False(Relay.Level(on: true, activeLow: true));
        Assert.True(Relay.Level(on: false, activeLow: true));
        Assert.True(Relay.Level(on: true, activeLow: false));
        Assert.False(Relay.Level(on: false, activeLow: false));
    }

    [Fact]
    public void Each_note_is_440_Hz_times_2_to_the_n_over_12_rounded_as_Arduinos_pitches_h_has_it()
    {
        var notes = typeof(Note).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.Name != nameof(Note.Rest))
            .ToDictionary(field => field.Name, field => (int)field.GetRawConstantValue()!);
        string[] names = ["C", "Cs", "D", "Ds", "E", "F", "Fs", "G", "Gs", "A", "As", "B"];
        string[] expected = [.. names.Select(name => name + "4"), .. names.Select(name => name + "5"), "C6"];
        Assert.Equal(expected.Order(StringComparer.Ordinal), notes.Keys.Order(StringComparer.Ordinal));
        for (var i = 0; i < expected.Length; i++)
        {
            // C4 is 9 semitones below A4
            var hertz = 440 * Math.Pow(2, (i - 9) / 12.0);
            Assert.True(Math.Round(hertz, MidpointRounding.AwayFromZero) == notes[expected[i]],
                $"{expected[i]}: {notes[expected[i]]} Hz, not {hertz:F2}");
        }

        // pitches.h's own
        Assert.Equal([262, 294, 330, 349, 392, 440, 494, 523],
            new[] { Note.C4, Note.D4, Note.E4, Note.F4, Note.G4, Note.A4, Note.B4, Note.C5 });
        Assert.Equal(0, Note.Rest);
    }

    [Fact]
    public void A_buzzer_is_high_half_of_each_period_to_the_microsecond()
    {
        Assert.Equal(1136, Buzzer.HalfPeriod(Note.A4));     // 2272.7 us a period
        Assert.Equal(956, Buzzer.HalfPeriod(Note.C5));
        Assert.Equal(500_000, Buzzer.HalfPeriod(1));
        Assert.Equal(50, Buzzer.HalfPeriod(10_000));
        Assert.Equal(0, Buzzer.HalfPeriod(0));
        Assert.Equal(0, Buzzer.HalfPeriod(-440));
    }

    [Fact]
    public void A_servo_turns_in_proportion_between_its_two_ends_and_no_further()
    {
        Assert.Equal([1000, 1250, 1500, 1750, 2000], new[] { 0, 45, 90, 135, 180 }.Select(d => Servo.Microseconds(d, 1000, 2000)));
        Assert.Equal([1000, 1000, 2000, 2000], new[] { -1, int.MinValue, 181, int.MaxValue }.Select(d => Servo.Microseconds(d, 1000, 2000)));

        // Arduino's Servo library's range: 1472 at 90, as its map() has it; and a servo turned round
        Assert.Equal([544, 1472, 2400], new[] { 0, 90, 180 }.Select(d => Servo.Microseconds(d, 544, 2400)));
        Assert.Equal([2000, 1500, 1000], new[] { 0, 90, 180 }.Select(d => Servo.Microseconds(d, 2000, 1000)));
        Assert.Equal(50, Servo.Frequency);
    }

    [Fact]
    public void A_motors_inputs_run_it_brake_it_and_free_it_as_the_L298s_and_the_TB6612FNGs_tables_say()
    {
        // forward, backward, free, a brake; beyond the ends
        Assert.Equal((60, true, false), Drive(60));
        Assert.Equal((60, false, true), Drive(-60));
        Assert.Equal((0, false, false), Drive(0));
        Assert.Equal((100, true, false), Drive(250));
        Assert.Equal((100, false, true), Drive(int.MinValue));
        Assert.Equal((100, true, true), Drive(0, brake: true));

        // what each chip does with them (STBY high on the TB6612FNG)
        Assert.Equal("forward 60%", L298(Drive(60)));
        Assert.Equal("reverse 60%", L298(Drive(-60)));
        Assert.Equal("free running stop", L298(Drive(0)));
        Assert.Equal("fast stop", L298(Drive(0, brake: true)));
        Assert.Equal("CW 60%, short brake 40%", Tb6612(Drive(60)));
        Assert.Equal("CCW 60%, short brake 40%", Tb6612(Drive(-60)));
        Assert.Equal("stop", Tb6612(Drive(0)));
        Assert.Equal("short brake", Tb6612(Drive(0, brake: true)));
        Assert.Equal("CW 100%", Tb6612(Drive(100)));

        // the duty cycle as a pulse of the period: rounded, full on as twice the period
        Assert.Equal(600, Motor.Pulse(60, 1000));
        Assert.Equal(17, Motor.Pulse(33, 50));
        Assert.Equal(2000, Motor.Pulse(100, 1000));
        Assert.Equal(0, Motor.Pulse(0, 1000));
        Assert.Equal(99_000, Motor.Pulse(99, 100_000));
    }

    [Fact]
    public void A_stepper_goes_through_the_28BYJ_48s_half_steps_and_full_steps_one_coil_change_at_a_time()
    {
        // IN1 in bit 0: 1000, 1100, 0100, 0110, 0010, 0011, 0001, 1001 over IN1 to IN4
        Assert.Equal([0x1, 0x3, 0x2, 0x6, 0x4, 0xC, 0x8, 0x9], Enumerable.Range(0, 8).Select(step => Stepper.Coils(step, true)));
        Assert.Equal([0x3, 0x6, 0xC, 0x9], Enumerable.Range(0, 4).Select(step => Stepper.Coils(step, false)));
        Assert.Equal(["1000", "1100", "0100", "0110", "0010", "0011", "0001", "1001"],
            Enumerable.Range(0, 8).Select(step => Levels(Stepper.Coils(step, true))));

        // round both ways, from any int
        foreach (var step in new[] { -1, -8, 7, 8, 1001, int.MaxValue, int.MinValue })
        {
            Assert.Equal(Stepper.Coils(((step % 8) + 8) % 8, true), Stepper.Coils(step, true));
            Assert.Equal(Stepper.Coils(((step % 4) + 4) % 4, false), Stepper.Coils(step, false));
        }

        // a half-step changes one coil, a full step two (one off, one on), and full steps keep two on
        for (var step = -16; step < 16; step++)
        {
            Assert.Equal(1, int.PopCount(Stepper.Coils(step, true) ^ Stepper.Coils(step + 1, true)));
            Assert.Equal(2, int.PopCount(Stepper.Coils(step, false) ^ Stepper.Coils(step + 1, false)));
            Assert.Equal(2, int.PopCount(Stepper.Coils(step, false)));
        }

        Assert.Equal(2000, Stepper.Interval(500));
        Assert.Equal(1_000_000, Stepper.Interval(0));
        Assert.Equal(4096, Stepper.HalfStepsPerTurn);
    }

    [Fact]
    public void StepDirs_first_interval_is_AccelSteppers_c0_and_each_next_one_Austins_equation_13()
    {
        foreach (var acceleration in new[] { 1, 2, 10, 100, 1000, 4000, 12345, 100_000, 2_000_000 })
        {
            var c0 = 0.676 * Math.Sqrt(2.0 / acceleration) * 1_000_000;
            Assert.True(Math.Abs(StepDir.FirstInterval(acceleration) - c0) <= Math.Max(1, c0 * 0.0002),
                $"{acceleration}: {StepDir.FirstInterval(acceleration)} us, not {c0:F1}");
        }

        Assert.Equal(956_008, StepDir.FirstInterval(1));
        Assert.Equal(30_231, StepDir.FirstInterval(1000));
        Assert.Equal(StepDir.FirstInterval(1), StepDir.FirstInterval(0));
        Assert.Equal(StepDir.FirstInterval(2_000_000), StepDir.FirstInterval(int.MaxValue));

        // c1 = 0.6 c0, and n = -1 undoes it
        Assert.Equal(600, StepDir.NextInterval(1000, 1));
        Assert.Equal(1000, StepDir.NextInterval(600, -1));
        Assert.Equal(7000, StepDir.NextInterval(9000, 2));
        Assert.Equal(9000, StepDir.NextInterval(7000, -2));
        Assert.Equal(1000, StepDir.Interval(1000));
        Assert.Equal(1_000_000, StepDir.Interval(-5));
    }

    [Fact]
    public void StepDirs_intervals_without_a_division_are_what_Cs_division_gives()
    {
        // NextInterval, FirstInterval and Interval divide with a long division of their own (no runtime division or its
        // divisor check on the small chips): the quotients of C#'s / for every speed and ramp step tried, both signs,
        // and the ends of int
        var random = new Random(7219);
        var intervals = new List<int> { 0, 1, 2, 255, 256, 1000, 30_231, 956_008, 244_738_048, int.MaxValue, int.MinValue, -1, -956_008 };
        var steps = new List<int> { 1, 2, 3, 100, 12_345, -1, -2, -3, -12_345, int.MaxValue / 4, int.MinValue / 4 + 1, int.MaxValue, int.MinValue };
        for (var i = 0; i < 300; i++)
        {
            intervals.Add(random.Next(int.MinValue, int.MaxValue));
            steps.Add(random.Next(-100_000, 100_000));
        }

        foreach (var interval in intervals)
        {
            foreach (var n in steps.Where(n => n != 0))
            {
                Assert.Equal(interval - 2 * interval / (4 * n + 1), StepDir.NextInterval(interval, n));
            }
        }

        foreach (var speed in new[] { int.MinValue, -1, 0, 1, 2, 3, 7, 400, 999, 1000, 1001, 65_536, 999_999, 1_000_000, 1_000_001, int.MaxValue }
            .Concat(Enumerable.Range(0, 300).Select(_ => random.Next(1, 2_000_000))))
        {
            Assert.Equal(1_000_000 / (speed > 0 ? speed : 1), StepDir.Interval(speed));
        }

        foreach (var acceleration in new[] { int.MinValue, 0, 1, 2, 3, 4, 5, 127, 128, 129, 511, 512, 513, 1_999_999, 2_000_000, int.MaxValue }
            .Concat(Enumerable.Range(0, 300).Select(_ => random.Next(1, 2_000_000))))
        {
            Assert.Equal(FirstIntervalWithDivision(acceleration), StepDir.FirstInterval(acceleration));
        }
    }

    [Fact]
    public void A_ramped_move_speeds_up_evenly_holds_its_speed_and_slows_down_to_end_as_it_began()
    {
        // 2000 steps a second at 4000 steps a second each second, in StepDir's 1/256 us: v^2 / 2a = 500 steps up
        const int Unit = 256;
        var minimum = Unit * StepDir.Interval(2000);
        var intervals = RampedMove(3000, Unit * StepDir.FirstInterval(4000), minimum);

        Assert.Equal(2999, intervals.Count);
        Assert.Equal(Unit * StepDir.FirstInterval(4000), intervals[0]);
        var up = intervals.TakeWhile(interval => interval > minimum).Count();
        var down = Enumerable.Reverse(intervals).TakeWhile(interval => interval > minimum).Count();
        Assert.InRange(up, 490, 510);
        Assert.InRange(down, up - 1, up + 1);
        Assert.All(intervals.Skip(up).Take(intervals.Count - up - down), interval => Assert.Equal(minimum, interval));
        for (var i = 1; i < up; i++)
        {
            Assert.True(intervals[i] < intervals[i - 1], $"step {i}: {intervals[i]} after {intervals[i - 1]}");
        }

        for (var i = intervals.Count - down; i < intervals.Count; i++)
        {
            Assert.True(intervals[i] >= intervals[i - 1], $"step {i}: {intervals[i]} after {intervals[i - 1]}");
        }

        // as long to speed up as v / a (0.5 s), and the last interval within a few percent of the first
        var speedingUp = intervals.Take(up).Sum(interval => (double)interval) / Unit / 1_000_000;
        Assert.InRange(speedingUp, 0.49, 0.51);
        Assert.InRange(intervals[^1], intervals[0] * 0.95, intervals[0] * 1.10);
    }

    [Fact]
    public void A_move_too_short_to_reach_its_speed_turns_round_half_way_and_one_without_a_ramp_keeps_its_speed()
    {
        const int Unit = 256;
        var minimum = Unit * StepDir.Interval(2000);
        var intervals = RampedMove(101, Unit * StepDir.FirstInterval(4000), minimum);

        Assert.Equal(100, intervals.Count);
        Assert.All(intervals, interval => Assert.True(interval > minimum));
        var fastest = intervals.IndexOf(intervals.Min());
        Assert.InRange(fastest, 48, 51);
        for (var i = 0; i < intervals.Count; i++)
        {
            // the way down mirrors the way up, to the rounding of whole 1/256 us
            Assert.InRange(intervals[intervals.Count - 1 - i], intervals[i] * 0.99, intervals[i] * 1.01);
        }

        Assert.All(RampedMove(50, minimum, minimum), interval => Assert.Equal(minimum, interval));
        Assert.Empty(RampedMove(1, minimum, minimum));
    }

    /// <summary>StepDir.FirstInterval as it was written with C#'s division and shifts by a number worked out.</summary>
    private static int FirstIntervalWithDivision(int acceleration)
    {
        var a = acceleration < 1 ? 1 : acceleration > 2_000_000 ? 2_000_000 : acceleration;
        var shift = 11;
        while (a > int.MaxValue >> (2 * shift))
        {
            shift--;
        }

        var scaled = a << (2 * shift);
        var root = (int)Math.Sqrt(scaled);
        while ((long)root * root > scaled)
        {
            root--;
        }

        while ((long)(root + 1) * (root + 1) <= scaled)
        {
            root++;
        }

        if (scaled - root * root > root)
        {
            root++;
        }

        return ((956_008 << shift) + root / 2) / root;
    }

    [Fact]
    public void The_A4988s_and_the_DRV8825s_microstep_levels_are_their_datasheets_tables()
    {
        // MS1 MS2 MS3: LLL, HLL, LHL, HHL, HHH
        Assert.Equal([0b000, 0b001, 0b010, 0b011, 0b111], new[] { 1, 2, 4, 8, 16 }.Select(StepDir.A4988Mode));
        // MODE0 MODE1 MODE2: 000, 100, 010, 110, 001, 101 (bit 0 MODE0)
        Assert.Equal([0b000, 0b001, 0b010, 0b011, 0b100, 0b101], new[] { 1, 2, 4, 8, 16, 32 }.Select(StepDir.Drv8825Mode));
        Assert.Equal(0, StepDir.A4988Mode(32));
        Assert.Equal(0, StepDir.Drv8825Mode(3));
    }

    /// <summary>
    /// The events a button sees, as (microseconds, "pressed" or "released"): read every <paramref name="every"/> us
    /// from 0 to <paramref name="until"/>, the pin going down (true) or up at each change's time.
    /// </summary>
    private static List<(int, string)> Debounce(int debounce, int until, int every, params (int At, bool Down)[] changes)
    {
        var events = new List<(int, string)>();
        var state = 0;
        var since = 0;
        for (var now = 0; now <= until; now += every)
        {
            var down = changes.LastOrDefault(change => change.At <= now).Down;
            state = Button.Step(state, down, now, ref since, debounce);
            if ((state & Button.StateChanged) != 0)
            {
                events.Add((now, (state & Button.StateDown) != 0 ? "pressed" : "released"));
            }
        }

        return events;
    }

    /// <summary>What Encoder.Step gives for each of <paramref name="levels"/> (A, B), from rest.</summary>
    private static List<int> Turn(params (bool A, bool B)[] levels)
    {
        var deltas = new List<int>();
        var state = 0;
        foreach (var (a, b) in levels)
        {
            state = Encoder.Step(state, a, b, out var delta);
            deltas.Add(delta);
        }

        return deltas;
    }

    private static (int Duty, bool In1, bool In2) Drive(int percent, bool brake = false)
    {
        var duty = Motor.Drive(percent, brake, out var in1, out var in2);
        return (duty, in1, in2);
    }

    /// <summary>The L298's bidirectional control table: what the motor does with EN's duty cycle, IN1 (C) and IN2 (D).</summary>
    private static string L298((int Duty, bool In1, bool In2) inputs) => inputs switch
    {
        { Duty: 0 } => "free running stop",
        { In1: true, In2: false } => $"forward {inputs.Duty}%",
        { In1: false, In2: true } => $"reverse {inputs.Duty}%",
        _ => "fast stop",
    };

    /// <summary>The TB6612FNG's H-SW control function table, STBY high: PWM high its duty cycle, low the rest.</summary>
    private static string Tb6612((int Duty, bool In1, bool In2) inputs)
    {
        string High(bool in1, bool in2) => (in1, in2) switch
        {
            (true, true) => "short brake",
            (false, true) => "CCW",
            (true, false) => "CW",
            _ => "stop",
        };

        string Low(bool in1, bool in2) => in1 || in2 ? "short brake" : "stop";

        return inputs switch
        {
            { In1: true, In2: true } => "short brake",
            { In1: false, In2: false } => "stop",
            { Duty: 100 } => $"{High(inputs.In1, inputs.In2)} 100%",
            _ => $"{High(inputs.In1, inputs.In2)} {inputs.Duty}%, {Low(inputs.In1, inputs.In2)} {100 - inputs.Duty}%",
        };
    }

    /// <summary>The intervals between the steps of a ramped move of <paramref name="steps"/>, as StepDir.Update makes them.</summary>
    private static List<int> RampedMove(int steps, int first, int minimum)
    {
        var intervals = new List<int>();
        var index = -1;
        var interval = first < minimum ? minimum : first;
        for (var left = steps - 1; left > 0; left--)
        {
            interval = StepDir.Ramp(interval, minimum, left, ref index);
            intervals.Add(interval);
        }

        return intervals;
    }

    /// <summary>IN1 to IN4 as 1s and 0s, IN1 first.</summary>
    private static string Levels(int coils) => string.Concat(Enumerable.Range(0, 4).Select(bit => (coils >> bit & 1) != 0 ? '1' : '0'));

    private static string[] Properties(Type type) =>
        [.. type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name).Order(StringComparer.Ordinal)];

    private static string[] Methods(Type type) =>
    [
        .. type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(method => !method.IsSpecialName)
            .Select(method => $"{method.Name}({string.Join(", ", method.GetParameters().Select(p =>
                $"{p.ParameterType.Name} {p.Name}" + (p.HasDefaultValue ? $" = {p.DefaultValue}" : "")))})")
            .Order(StringComparer.Ordinal),
    ];
}
