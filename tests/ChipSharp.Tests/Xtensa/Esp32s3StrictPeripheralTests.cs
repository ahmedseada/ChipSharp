using ChipSharp.Build;
using ChipSharp.Simulators;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// chipsim's ESP32-S3 as strict as the hardware where its models were more lenient, and the runtime's start-up and
/// peripherals as the hardware needs them (the review of the ESP32 and ESP32-S3 work: nothing had run on a board): the
/// LEDC's timers and channels take their fields only with PARA_UP, at the next overflow (or at once while a timer is held
/// in reset), so the order a timer is set up in decides whether it runs at all; a stopped channel takes its stop only at
/// an overflow, so its timer must not be paused; 100% duty is broken at the LEDC's widest 14 bits; the I2C controller
/// takes its timing only with CONF_UPGATE and finishes no list with a command it does not know; GP-SPI takes its settings
/// only with CMD's UPDATE; SYSTIMER's unit 0 stops while a core it is told to stall with is stalled (core 1, which never
/// runs here).
/// </summary>
public sealed class Esp32s3StrictPeripheralTests : IDisposable
{
    // The S3's LEDC (0x60019000: channel n's CONF0, HPOINT, DUTY, CONF1 0x14n on; timer n's CONF 0xA0 + 8n, its DUTY_RES
    // bits 0-3, CLK_DIV 4-21, PAUSE 22, RST 23, PARA_UP 25; LEDC_CONF 0xD0) and SYSTEM_PERIP_RST_EN0's LEDC_RST (bit 11)
    private const string LedcConstants = """
        const uint Ledc = 0x60019000u, ResetEn0 = 0x600C0020u;
        const uint Pause = 1u << 22, Rst = 1u << 23, ParaUp = 1u << 25;

        """;

    private const string LedcFunctions = """

        // the LEDC reset (its timers as after reset: held, nothing latched), then its clock the crystal again
        static void ResetLedc()
        {
            Registers.Write(ResetEn0, Registers.Read(ResetEn0) | (1u << 11));
            Registers.Write(ResetEn0, Registers.Read(ResetEn0) & ~(1u << 11));
            Registers.Write(Ledc + 0xD0, 3u | (1u << 31));
        }

        // channel n on timer t at a duty of counts, its signal on, taken at the next overflow of the timer it has
        static void Channel(uint n, uint t, uint counts)
        {
            Registers.Write(Ledc + 0x14u * n + 0x04, 0);
            Registers.Write(Ledc + 0x14u * n + 0x08, counts << 4);
            Registers.Write(Ledc + 0x14u * n + 0x0C, (1u << 31) | (1u << 30) | (1u << 20) | (1u << 10));
            Registers.Write(Ledc + 0x14u * n, t | 4u | 16u);
        }
        """;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>
    /// The order the runtime set a timer up in before (the fields with RST, the release, then PARA_UP while it counts)
    /// leaves the timer with the fields of reset, divider 0, which never count, so the PARA_UP waits for an overflow that
    /// never comes: no output at all. ESP-IDF's order (ledc_timer_config: the fields and PARA_UP with RST still set, then
    /// the release) starts it. Both on one program: timer 0 in ESP-IDF's order (channel 0, GPIO4), timer 1 in the old one
    /// (channel 1, GPIO5), each 1 kHz at 13 bits.
    /// </summary>
    [XtensaFact]
    public void A_timer_takes_its_fields_with_PARA_UP_at_once_while_held_in_reset_and_the_old_order_never_starts()
    {
        var image = Build("LedcOrder", """
            using ChipSharp.Hardware;

            Pwm.Output(4, 1000);   // GPIO4 the LEDC's channel 0 and GPIO5 its channel 1, through the GPIO matrix
            Pwm.Output(5, 2000);
            ResetLedc();
            var value = 13u | (1250u << 4);   // 13 bits, the crystal over 1250/256: 1000 Hz
            Registers.Write(Ledc + 0xA0, value | Rst);
            Registers.Write(Ledc + 0xA0, value | Rst | ParaUp);
            Registers.Write(Ledc + 0xA0, value);
            Registers.Write(Ledc + 0xA8, value | Pause | Rst);
            Registers.Write(Ledc + 0xA8, value | Pause);
            Registers.Write(Ledc + 0xA8, value | ParaUp);
            Channel(0, 0, 4096);
            Channel(1, 1, 4096);
            Timing.DelayMilliseconds(30);
            """, ledc: true);

        var run = Simulation.Run(new SimulationOptions { Chip = "esp32s3", Image = image, Milliseconds = 60 });

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains(run.After("GPIO4 PWM"), line => line.Contains("1000.00 Hz, duty 50.00%", StringComparison.Ordinal));
        Assert.DoesNotContain(run.After("GPIO5 PWM"), line => line.Contains(" Hz", StringComparison.Ordinal));
    }

    /// <summary>
    /// 2^DUTY_RES is high all the time, but not at the S3's widest resolution, 14 bits (ESP-IDF's ledc.c: "due to a
    /// hardware bug, 100% duty cycle (i.e. 2**duty_res) is not reachable when the binded timer selects the maximum duty
    /// resolution"): chipsim does not make it a clean 100% there, it keeps the signal low and says why; at 13 bits it is
    /// steady high.
    /// </summary>
    [XtensaFact]
    public void A_full_duty_at_14_bits_is_not_a_clean_100_percent_and_at_13_bits_it_is()
    {
        var image = Build("LedcFull", """
            using ChipSharp.Hardware;

            Pwm.Output(4, 1000);
            Pwm.Output(5, 2000);
            ResetLedc();
            var fourteen = 14u | (625u << 4);   // 1000 Hz at 14 bits
            var thirteen = 13u | (625u << 4);   // 2000 Hz at 13 bits
            Registers.Write(Ledc + 0xA0, fourteen | Rst | ParaUp);
            Registers.Write(Ledc + 0xA0, fourteen);
            Registers.Write(Ledc + 0xA8, thirteen | Rst | ParaUp);
            Registers.Write(Ledc + 0xA8, thirteen);
            Channel(0, 0, 16384);
            Channel(1, 1, 8192);
            Timing.DelayMilliseconds(20);
            """, ledc: true);

        var run = Simulation.Run(new SimulationOptions { Chip = "esp32s3", Image = image, Milliseconds = 40 });

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("LEDC channel 0: a duty of 2^14 at the timer's widest resolution, 14 bits, which the ESP32-S3 " +
            "cannot make", run.Output);
        Assert.DoesNotContain(run.After("GPIO4 PWM"), line => line.Contains("steady high", StringComparison.Ordinal));
        Assert.Contains(run.After("GPIO5 PWM"), line => line.Contains("steady high", StringComparison.Ordinal));
    }

    /// <summary>
    /// A channel stopped and used again at another frequency, on another timer: Pwm.Stop no longer pauses the timer
    /// that was the channel's (a paused counter never overflows, so the channel never took the stop, nor afterwards the
    /// timer it was given: it stayed at the 100% it had). GPIO1 at 1 kHz and 100%, GPIO2 at 10 Hz; GPIO1 stopped, then at
    /// 10 Hz and 25%, which shares GPIO2's timer.
    /// </summary>
    [XtensaFact]
    public void A_stopped_channel_used_again_at_another_frequency_makes_the_new_output()
    {
        var image = Build("PwmReuse", """
            using ChipSharp.Hardware;

            Pwm.Output(1, 1000);
            Pwm.Duty(1, 1.0);
            Pwm.Output(2, 10);
            Pwm.Duty(2, 0.5);
            Timing.DelayMilliseconds(50);
            Pwm.Stop(1);
            Timing.DelayMilliseconds(5);
            Pwm.Output(1, 10);
            Pwm.Duty(1, 0.25);
            Timing.DelayMilliseconds(500);
            """);

        var run = Simulation.Run(new SimulationOptions { Chip = "esp32s3", Image = image, Milliseconds = 600 });

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains(run.After("GPIO1 PWM"), line => line.Contains("steady high", StringComparison.Ordinal));
        Assert.Contains(run.After("GPIO1 PWM"), line => line.Contains("10.00 Hz, duty 25.00%", StringComparison.Ordinal));
        Assert.Contains(run.After("GPIO2 PWM"), line => line.Contains("10.00 Hz, duty 50.00%", StringComparison.Ordinal));
    }

    /// <summary>Builds C# (with ChipSharp.Hardware) for esp32s3-devkitc as <c>chipsharp build</c> does: the ROM-direct image's path.</summary>
    private string Build(string name, string source, bool ledc = false)
    {
        // the LEDC's registers and helpers: the constants before the program's statements, the functions after them
        if (ledc)
        {
            source = "using ChipSharp.Hardware;\n" + LedcConstants + source.Replace("using ChipSharp.Hardware;\n", "", StringComparison.Ordinal)
                + LedcFunctions;
        }

        var folder = Path.Combine(_scratch, name);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile(["using System;\n" + source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "esp32s3-devkitc",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "esp32s3-devkitc"),
            UseCache = false,
        }).FlashPath;
    }
}
