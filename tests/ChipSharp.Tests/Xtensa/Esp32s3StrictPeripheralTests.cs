using System.Text;
using ChipSharp.Build;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Esp32;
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

    /// <summary>
    /// The I2C controller works with the timing it took at the last CONF_UPGATE (the TRM's 27.4.5: SCL_LOW_PERIOD and
    /// SCL_HIGH_PERIOD among the registers "synchronized by first writing configuration registers and then writing 1 to
    /// I2C_CONF_UPGATE"), and a list with a command it does not have never finishes. A list run by hand: 100 kHz's
    /// periods written over the 400 kHz of I2c.Open, run without CONF_UPGATE (400 kHz still), then with it (100 kHz);
    /// then a command of op_code 5 (none: RSTART 6, WRITE 1, READ 3, STOP 2, END 4), whose list never ends.
    /// </summary>
    [XtensaFact]
    public void The_I2C_controller_takes_its_timing_with_CONF_UPGATE_and_never_finishes_a_command_it_does_not_have()
    {
        var image = Build("I2cUpgate", """
            using ChipSharp.Hardware;

            const uint I2c0 = 0x60013000u, TransStart = 1u << 5, ConfUpgate = 1u << 11;
            I2c.Open(0, sda: 8, scl: 9, frequency: 400_000);
            Console.WriteLine(I2c.Probe(0, 0x27));
            Registers.Write(I2c0, 199);                       // SCL_LOW_PERIOD: 200 cycles of the crystal
            Registers.Write(I2c0 + 0x38, 102u | (98u << 9));  // SCL_HIGH_PERIOD and its WAIT_HIGH: 200 more
            Console.WriteLine(Run(true));
            Registers.Write(I2c0 + 0x04, Registers.Read(I2c0 + 0x04) | ConfUpgate);
            Console.WriteLine(Run(true));
            Console.WriteLine(Run(false));

            // a probe of 0x27 by hand (RSTART, the address written, STOP), or a command of op_code 5: whether the list
            // ended (INT_RAW's TRANS_COMPLETE)
            static uint Run(bool known)
            {
                Registers.Write(I2c0 + 0x24, 0x7FFFFu);
                Registers.Write(I2c0 + 0x1C, 0x27u << 1);
                Registers.Write(I2c0 + 0x58, known ? 6u << 11 : 5u << 11);
                Registers.Write(I2c0 + 0x5C, (1u << 11) | 0x100u | 1u);
                Registers.Write(I2c0 + 0x60, 2u << 11);
                Registers.Write(I2c0 + 0x04, Registers.Read(I2c0 + 0x04) | TransStart);
                Timing.DelayMilliseconds(2);
                return (Registers.Read(I2c0 + 0x20) >> 7) & 1;
            }
            """);

        var run = Simulation.Run(SimulationOptions.Parse("esp32s3", [image, "--ms", "100", "--i2c", "0:0x27=lcd1602"]));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("True\r\n1\r\n1\r\n0\r\n", Encoding.ASCII.GetString(run.SerialOf("USB")));
        // the first list by hand at 400 kHz still, the second at 100 kHz
        Assert.Equal(["I2C0 400000 Hz", "I2C0 100000 Hz"], run.After("I2C0 ").Where(line => line.EndsWith(" Hz", StringComparison.Ordinal)));
        Assert.Contains("I2C0 command 0 has op_code 5, which the controller does not have: the list never ends", run.Output);
    }

    /// <summary>
    /// A device that does not answer: the controller stops the list and sends a STOP itself (the TRM's 27.4.9: "the
    /// master will generate an I2C_NACK_INT interrupt and a STOP condition"), which the runtime waits for, as ESP-IDF's
    /// s_i2c_send_commands does (i2c_ll_is_bus_busy). Before, it reset the whole controller at the NACK, before that STOP
    /// was out (chipsim now says so: a reset while a list is on the bus), and set it up again, for every address a scan
    /// found empty.
    /// </summary>
    [XtensaFact]
    public void A_device_that_does_not_answer_ends_with_the_controllers_own_STOP_and_nothing_is_reset()
    {
        var image = Build("I2cNack", """
            using ChipSharp.Hardware;

            I2c.Open(0, sda: 8, scl: 9, frequency: 100_000);
            Console.WriteLine(I2c.Probe(0, 0x40));
            Console.WriteLine(I2c.Probe(0, 0x41));
            Span<byte> data = stackalloc byte[2];
            Console.WriteLine(I2c.Write(0, 0x42, data));
            Console.WriteLine(I2c.Probe(0, 0x27));
            """);

        var run = Simulation.Run(SimulationOptions.Parse("esp32s3", [image, "--ms", "100", "--i2c", "0:0x27=lcd1602"]));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("False\r\nFalse\r\nFalse\r\nTrue\r\n", Encoding.ASCII.GetString(run.SerialOf("USB")));
        Assert.Contains("I2C0 0x40 read: no answer", run.After("I2C0 0x40"));
        Assert.Contains("I2C0 0x42 write: no answer", run.After("I2C0 0x42"));
        Assert.DoesNotContain(run.Lines, line => line.Contains("while a list was still on the bus", StringComparison.Ordinal));
    }

    /// <summary>
    /// GP-SPI works with the settings it took at the last CMD.UPDATE (the TRM's SPI_UPDATE: "synchronize SPI registers from
    /// APB clock domain into SPI module clock domain"), as ESP-IDF's spi_ll_apply_config before each transaction: SPI2 at
    /// 1 MHz in mode 0 (Spi.Open), then 2 MHz and mode 1 written into CLOCK and USER and a byte sent by hand without
    /// UPDATE (at 5 ms: 1 MHz, mode 0 still), then with it (at 10 ms: 2 MHz, mode 1).
    /// </summary>
    [XtensaFact]
    public void GP_SPI_takes_its_clock_and_mode_with_CMD_UPDATE()
    {
        var image = Build("SpiUpdate", """
            using ChipSharp.Hardware;

            const uint Spi2 = 0x60024000u, Update = 1u << 23, Usr = 1u << 24, TransDone = 1u << 12;
            Spi.Open(0, sck: 12, tx: 11, rx: 13, frequency: 1_000_000, mode: 0);
            Span<byte> data = stackalloc byte[1];
            Spi.Write(0, data);
            Registers.Write(Spi2 + 0x0C, 19u | (9u << 6) | (19u << 12));                  // CLOCK: the crystal over 20
            Registers.Write(Spi2 + 0x10, 1u | (1u << 9) | (1u << 27) | (1u << 28));        // USER: mode 1
            Timing.DelayMilliseconds(5);
            Send(false);
            Timing.DelayMilliseconds(5);
            Send(true);

            // a byte by hand (MS_DLEN 7), with CMD.UPDATE first or not
            static void Send(bool update)
            {
                Registers.Write(Spi2 + 0x1C, 7);
                Registers.Write(Spi2 + 0x38, TransDone);
                if (update)
                {
                    Registers.Write(Spi2, Update);
                    while ((Registers.Read(Spi2) & Update) != 0)
                    {
                    }
                }

                Registers.Write(Spi2, Usr);
                while ((Registers.Read(Spi2 + 0x3C) & TransDone) == 0)
                {
                }
            }
            """);

        var run = Simulation.Run(SimulationOptions.Parse("esp32s3", [image, "--ms", "50", "--spi", "0=loopback"]));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["SPI0 mode 0, 1000000 Hz", "SPI0 mode 1, 2000000 Hz"], run.After("SPI0 mode"));
        Assert.InRange(run.Times("SPI0 mode 1")[0] - run.Times("SPI0 mode 0")[0], 9.5, 11);
    }

    /// <summary>
    /// SYSTIMER's unit 0 stops while a core it is told to stall with is stalled (TIMER_UNIT0_CORE1_STALL_EN, 0 after reset),
    /// and core 1 never runs: the runtime's start-up clears the bit, as ESP-IDF does for a core that does not run
    /// (esp_timer_impl_systimer.c), where before it left it as it found it. Here the run starts with it set, as a boot
    /// before it may have left it: the delay ends, and the time counts.
    /// </summary>
    [XtensaFact]
    public void SYSTIMER_counts_whatever_the_boot_left_of_core_1s_stall()
    {
        var image = Build("Stall", """
            using ChipSharp.Hardware;

            Timing.DelayMilliseconds(10);
            Console.WriteLine("done");
            Console.WriteLine((Registers.Read(0x60023000u) >> 27) & 1);
            """);

        var run = Simulation.Run(new SimulationOptions { Chip = "esp32s3", Image = image, Milliseconds = 100 }, setUp: chip =>
            ((EspXtensaChip)chip).Write(0x6002_3000, 4, 0x4600_0000u | (1u << 27)));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("done\r\n0\r\n", Encoding.ASCII.GetString(run.SerialOf("USB")));
    }

    /// <summary>
    /// Before each reading the runtime sets the SAR's reference (DREF 4) and initial code (the eFuses', ADC calib V1:
    /// chipsim's chip has 2200 for ADC1 and 2130 for ADC2 at 12 dB) over the analog I2C bus, as ESP-IDF's adc_oneshot_read
    /// does, and the temperature sensor's range, TSENS_DAC 15 (the offset 0 its formula takes), by the bus master's
    /// registers, as the ROM's rom_i2c_writeReg_Mask does (no ROM call). Before, it wrote none of them: chipsim says a
    /// chip's readings would then be off. And the bus's SAR block takes no write while ANA_CONFIG masks it.
    /// </summary>
    [XtensaFact]
    public void The_ADCs_reference_and_initial_code_and_the_sensors_range_go_over_the_analog_I2C_bus()
    {
        var image = Build("AnalogI2c", """
            using ChipSharp.Hardware;

            // a write to the SAR block (DREF 2) with ANA_CONFIG as after reset: lost
            Registers.Write(0x6000E000u, 0x69u | (2u << 8) | (0x20u << 16) | (1u << 24) | (1u << 26));
            Adc.Input(1);
            Adc.Input(12);
            Console.WriteLine(Adc.Read(1));
            Console.WriteLine(Adc.Read(12));
            Console.WriteLine(Adc.Read(1));
            Console.WriteLine((int)(Adc.Temperature() * 10));
            """);

        var run = Simulation.Run(SimulationOptions.Parse("esp32s3",
            [image, "--ms", "100", "--adc", "GPIO1=0.5V", "--adc", "GPIO12=1.55V"]));

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("660\r\n2047\r\n660\r\n250\r\n", Encoding.ASCII.GetString(run.SerialOf("USB")));
        Assert.Contains(run.Lines, line => line.Contains("analog I2C: a write to the SAR block (0x69) on host 0", StringComparison.Ordinal)
            && line.EndsWith("so the write is lost", StringComparison.Ordinal));
        Assert.Equal(
            ["analog I2C: SAR ADC1 DREF 4", "analog I2C: SAR ADC1 initial code 2048", "analog I2C: SAR ADC1 initial code 2200",
                "analog I2C: SAR ADC2 DREF 4", "analog I2C: SAR ADC2 initial code 2048", "analog I2C: SAR ADC2 initial code 2130",
                "analog I2C: TSENS_DAC 15"],
            run.After("analog I2C: ").Where(line => !line.Contains("lost", StringComparison.Ordinal)));
        Assert.DoesNotContain(run.Lines, line => line.Contains("converts without", StringComparison.Ordinal)
            || line.Contains("none of ESP-IDF's ranges", StringComparison.Ordinal));
    }

    /// <summary>Builds C# (with ChipSharp.Hardware) for esp32s3-devkitc as <c>chipsharp build</c> does: the ROM-direct image's path.</summary>
    private string Build(string name, string source, bool ledc = false)
    {
        // the LEDC's registers and helpers: the constants before the program's statements, the functions after them. The
        // source's using is taken out whatever its line endings (a raw string has the file's: CRLF in a checkout that
        // converts them, where an "...;\n" alone would leave it after the constants, CS1529)
        if (ledc)
        {
            source = "using ChipSharp.Hardware;\n" + LedcConstants
                + source.ReplaceLineEndings("\n").Replace("using ChipSharp.Hardware;\n", "", StringComparison.Ordinal) + LedcFunctions;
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
