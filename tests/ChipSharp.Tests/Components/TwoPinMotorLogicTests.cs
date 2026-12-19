using System.Reflection;
using System.Runtime.CompilerServices;
using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' TwoPinMotor on .NET, where its logic runs as it does on a chip: a DC motor on a driver with two
/// inputs and no enable pin, the DRV8833 and the MX1508 ("L298N mini"). Drive's two inputs for every speed, a brake and
/// the ends; each input's level through a period, as Pwm.PulseMicroseconds makes it (high for the pulse, from the
/// period's start), read through the DRV8833's Table 1 "H-Bridge Logic" and Table 2 "PWM Control of Motor Speed" (TI
/// SLVSAR1E, 7.3.2) and the MX1508's truth table: slow decay, the share of the period that drives the speed asked for,
/// the rest a brake; the struct's size and members (Motor's); and one made with default doing nothing, while one made
/// with new reaches ChipSharp.Hardware, which runs on a chip only. (<see cref="TwoPinMotorProgramTests"/> checks and
/// lowers it in a program; builds for each chip, their sizes, and runs in the simulators and on boards come later.)
/// </summary>
public sealed class TwoPinMotorLogicTests
{
    [Fact]
    public void It_is_a_readonly_struct_of_8_bytes_with_the_members_of_Motor()
    {
        Assert.Equal(8, Unsafe.SizeOf<TwoPinMotor>());
        Assert.True(typeof(TwoPinMotor).IsValueType);
        Assert.NotNull(typeof(TwoPinMotor).GetCustomAttribute<IsReadOnlyAttribute>());
        Assert.Equal("ChipSharp.Components", typeof(TwoPinMotor).Namespace);

        // a program reads the same with either: Speed, Brake, Coast, and the static Drive and Pulse
        Assert.Equal(["Brake()", "Coast()", "Speed(Int32 percent)"], Methods(typeof(TwoPinMotor), BindingFlags.Instance));
        Assert.Equal(Methods(typeof(Motor), BindingFlags.Instance), Methods(typeof(TwoPinMotor), BindingFlags.Instance));
        Assert.Equal(["Drive(Int32 percent, Boolean brake, Int32& in1, Int32& in2)", "Pulse(Int32 percent, Int32 period)"],
            Methods(typeof(TwoPinMotor), BindingFlags.Static));
        Assert.Equal(["Drive", "Pulse"], typeof(Motor).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Select(method => method.Name).Order(StringComparer.Ordinal));
        Assert.Equal("Void .ctor(Int32, Int32, Int32, Int32)", Assert.Single(typeof(TwoPinMotor).GetConstructors()).ToString());
        Assert.Equal([-1, 1000], typeof(TwoPinMotor).GetConstructors()[0].GetParameters().Skip(2).Select(p => (int)p.DefaultValue!));
    }

    [Fact]
    public void On_dotnet_new_reaches_ChipSharp_Hardware_and_one_made_with_default_drives_nothing()
    {
        Assert.StartsWith("ChipSharp.Hardware.Pin.Write runs on a chip",
            Assert.Throws<PlatformNotSupportedException>(() => new TwoPinMotor(2, 3)).Message);
        Assert.StartsWith("ChipSharp.Hardware.Pin.Write runs on a chip",
            Assert.Throws<PlatformNotSupportedException>(() => new TwoPinMotor(2, 3, standby: 4, frequency: 20_000)).Message);

        // no pins: no PWM is touched, so nothing reaches ChipSharp.Hardware
        var none = default(TwoPinMotor);
        none.Speed(60);
        none.Speed(-100);
        none.Brake();
        none.Coast();
    }

    [Theory]
    [InlineData(60, 100, 40)]                       // forward: IN1 high, IN2 high 40% (brake) and low 60% (forward)
    [InlineData(-60, 40, 100)]                      // backward: the other way round
    [InlineData(1, 100, 99)]
    [InlineData(-1, 99, 100)]
    [InlineData(100, 100, 0)]                       // full: IN1 high, IN2 low, all the time
    [InlineData(-100, 0, 100)]
    [InlineData(0, 0, 0)]                           // free: both low
    [InlineData(150, 100, 0)]                       // beyond the ends: the nearest end
    [InlineData(-101, 0, 100)]
    [InlineData(int.MaxValue, 100, 0)]
    [InlineData(int.MinValue, 0, 100)]
    public void Drive_gives_each_inputs_share_of_the_period_for_a_speed(int percent, int in1, int in2)
    {
        TwoPinMotor.Drive(percent, false, out var high1, out var high2);
        Assert.Equal((in1, in2), (high1, high2));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(60)]
    [InlineData(-100)]
    [InlineData(int.MinValue)]
    public void A_brake_is_both_inputs_high_whatever_the_speed(int percent)
    {
        TwoPinMotor.Drive(percent, true, out var in1, out var in2);
        Assert.Equal((100, 100), (in1, in2));
    }

    [Fact]
    public void Through_a_period_the_DRV8833_and_the_MX1508_drive_the_share_asked_for_and_brake_the_rest()
    {
        Assert.Equal("forward 60%, brake 40%", Drv8833(Speed(60)));
        Assert.Equal("reverse 60%, brake 40%", Drv8833(Speed(-60)));
        Assert.Equal("forward 100%", Drv8833(Speed(100)));
        Assert.Equal("reverse 100%", Drv8833(Speed(-100)));
        Assert.Equal("brake 99%, forward 1%", Drv8833(Speed(1)));
        Assert.Equal("coast 100%", Drv8833(Speed(0)));
        Assert.Equal("brake 100%", Drv8833(Brake()));

        Assert.Equal("forward 60%, brake 40%", Mx1508(Speed(60)));
        Assert.Equal("brake 75%, reverse 25%", Mx1508(Speed(-25)));
        Assert.Equal("standby 100%", Mx1508(Speed(0)));
        Assert.Equal("brake 100%", Mx1508(Brake()));

        // every speed: that share of the period drives the way asked, the rest brakes; never the other way, never free
        for (var percent = -100; percent <= 100; percent++)
        {
            var (in1, in2) = Speed(percent);
            var states = Period(in1, in2, 1000);
            Assert.Equal(Math.Abs(percent) * 10, states.Count(s => s == (percent > 0 ? (true, false) : (false, true))));
            Assert.Equal(percent == 0 ? 1000 : 0, states.Count(s => s == (false, false)));
            Assert.Equal(percent == 0 ? 0 : 1000 - Math.Abs(percent) * 10, states.Count(s => s == (true, true)));
            Assert.Equal(0, states.Count(s => s == (percent > 0 ? (false, true) : (true, false))));
        }
    }

    [Fact]
    public void Its_PWM_is_the_DRV8833s_slow_decay_one_input_held_high_and_the_other_switched()
    {
        Assert.Equal("Forward PWM, slow decay", Table2(Speed(60)));
        Assert.Equal("Forward PWM, slow decay", Table2(Speed(1)));
        Assert.Equal("Reverse PWM, slow decay", Table2(Speed(-60)));
        Assert.Equal("Reverse PWM, slow decay", Table2(Speed(-99)));

        // the ends and the stops are Table 1's static rows: no PWM
        Assert.Equal("Forward", Table2(Speed(100)));
        Assert.Equal("Reverse", Table2(Speed(-100)));
        Assert.Equal("Coast/fast decay", Table2(Speed(0)));
        Assert.Equal("Brake/slow decay", Table2(Brake()));
    }

    [Fact]
    public void Pulse_is_Motors_a_share_of_the_period_rounded_and_full_on_as_twice_the_period()
    {
        Assert.Equal(400, TwoPinMotor.Pulse(40, 1000));
        Assert.Equal(17, TwoPinMotor.Pulse(33, 50));
        Assert.Equal(2000, TwoPinMotor.Pulse(100, 1000));
        Assert.Equal(0, TwoPinMotor.Pulse(0, 1000));
        foreach (var period in new[] { 50, 1000, 1023, 1024, 20_000 })
        {
            for (var percent = -5; percent <= 105; percent++)
            {
                Assert.Equal(Motor.Pulse(percent, period), TwoPinMotor.Pulse(percent, period));
            }
        }
    }

    private static (int In1, int In2) Speed(int percent)
    {
        TwoPinMotor.Drive(percent, false, out var in1, out var in2);
        return (in1, in2);
    }

    private static (int In1, int In2) Brake()
    {
        TwoPinMotor.Drive(0, true, out var in1, out var in2);
        return (in1, in2);
    }

    /// <summary>
    /// Both inputs' levels in each microsecond of a <paramref name="period"/>, as two PWM outputs of one frequency make
    /// them from Pulse's microseconds: each high from the period's start for its pulse (all of it from the period up).
    /// </summary>
    private static List<(bool In1, bool In2)> Period(int in1, int in2, int period)
    {
        var pulse1 = TwoPinMotor.Pulse(in1, period);
        var pulse2 = TwoPinMotor.Pulse(in2, period);
        return [.. Enumerable.Range(0, period).Select(t => (t < pulse1, t < pulse2))];
    }

    /// <summary>The share of a 1000 us period in each state, in a chip's words, the larger first, as "forward 60%, brake 40%".</summary>
    private static string Shares((int In1, int In2) inputs, Func<bool, bool, string> table) =>
        string.Join(", ", Period(inputs.In1, inputs.In2, 1000).GroupBy(s => table(s.In1, s.In2))
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key} {g.Count() / 10}%"));

    /// <summary>The DRV8833's Table 1 "H-Bridge Logic": xIN1, xIN2 to what the bridge does.</summary>
    private static string Drv8833((int In1, int In2) inputs) => Shares(inputs, (in1, in2) => (in1, in2) switch
    {
        (false, false) => "coast",                  // xOUT1 Z, xOUT2 Z: coast/fast decay
        (false, true) => "reverse",                 // L, H
        (true, false) => "forward",                 // H, L
        (true, true) => "brake",                    // L, L: brake/slow decay
    });

    /// <summary>The MX1508's logic truth table: INAx, INBx to its function (standby, forward, reverse, brake).</summary>
    private static string Mx1508((int In1, int In2) inputs) => Shares(inputs, (ina, inb) => (ina, inb) switch
    {
        (false, false) => "standby",                // OUTA Z, OUTB Z
        (true, false) => "forward",                 // H, L
        (false, true) => "reverse",                 // L, H
        (true, true) => "brake",                    // L, L
    });

    /// <summary>
    /// The DRV8833's Table 2 "PWM Control of Motor Speed" for each input's share (0 held low, 100 held high, between a
    /// PWM), or Table 1's function when neither switches.
    /// </summary>
    private static string Table2((int In1, int In2) inputs)
    {
        static string Level(int share) => share <= 0 ? "0" : share >= 100 ? "1" : "PWM";

        return (Level(inputs.In1), Level(inputs.In2)) switch
        {
            ("PWM", "0") => "Forward PWM, fast decay",
            ("1", "PWM") => "Forward PWM, slow decay",
            ("0", "PWM") => "Reverse PWM, fast decay",
            ("PWM", "1") => "Reverse PWM, slow decay",
            ("0", "0") => "Coast/fast decay",
            ("0", "1") => "Reverse",
            ("1", "0") => "Forward",
            ("1", "1") => "Brake/slow decay",
            var other => $"not in the tables: {other}",
        };
    }

    private static string[] Methods(Type type, BindingFlags kind) =>
    [
        .. type.GetMethods(BindingFlags.Public | kind | BindingFlags.DeclaredOnly)
            .Where(method => !method.IsSpecialName)
            .Select(method => $"{method.Name}({string.Join(", ", method.GetParameters().Select(p =>
                $"{p.ParameterType.Name} {p.Name}" + (p.HasDefaultValue ? $" = {p.DefaultValue}" : "")))})")
            .Order(StringComparer.Ordinal),
    ];
}
