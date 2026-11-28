using ChipSharp.Simulators;
using ChipSharp.Simulators.Ch32v003;
using ChipSharp.Simulators.Devices;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Simulators;

/// <summary>
/// chipsim's models of the CH32V003's I2C1, SPI1, ADC1, TIM1 and TIM2 as a C program sees them, register by register,
/// what a runtime could get wrong on the chip: TIM1 drives no pin without BDTR's MOE, nor one that is not an
/// alternate-function output; I2C1 reaches its devices only through alternate-function pins; SPI1 as controller with its
/// NSS low has a mode fault; ADC1's inner channels (the 1.2 V reference, the calibration voltage), its calibration and its
/// left alignment. The runtime's own use of them is the conformance suite's (PeripheralConformanceTests).
/// </summary>
public sealed class Ch32v003PeripheralSimulatorTests : IDisposable
{
    private const string Clocks = """
        #define TIM1 0x40012C00
        #define I2C1 0x40005400
        #define SPI1 0x40013000
        #define ADC1 0x40012400
        static void clocks_on(void)
        {
            clock_48mhz();
            RCC_APB2PCENR |= 1u | (1u << 4) | (1u << 5) | (1u << 9) | (1u << 11) | (1u << 12); /* AFIO, GPIOC/D, ADC1, TIM1, SPI1 */
            RCC_APB1PCENR |= 1u | (1u << 21);                                                 /* TIM2, I2C1 */
        }

        static void pin_mode(int port, int pin, uint32_t bits)
        {
            REG(GPIO(port)) = (REG(GPIO(port)) & ~(0xFu << (4 * pin))) | (bits << (4 * pin));
        }
        """;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Ch32v003Fact]
    public async Task TIM1_drives_its_channels_pin_only_with_MOE_and_the_pin_an_alternate_function_output()
    {
        var program = await Ch32v003CProgram.BuildAsync($$"""
            #include "ch32.h"
            {{Clocks}}
            static void periods(int n)
            {
                while (n-- > 0)
                {
                    while ((REG(TIM1 + 0x10) & 1) == 0) {}
                    REG(TIM1 + 0x10) = 0;
                }
            }

            int main(void)
            {
                clocks_on();
                REG(TIM1 + 0x28) = 47;          /* PSC: 1 MHz */
                REG(TIM1 + 0x2C) = 999;         /* ATRLR: 1 kHz */
                REG(TIM1 + 0x40) = 250;         /* CH4CVR */
                REG(TIM1 + 0x1C) = 0x6800;      /* CHCTLR2: OC4M 110, OC4PE */
                REG(TIM1 + 0x20) = 1u << 12;    /* CCER: CC4E */
                REG(TIM1 + 0x14) = 1;           /* UG */
                REG(TIM1 + 0x00) = 0x81;        /* ARPE, CEN */
                pin_mode(2, 4, 0xB);            /* PC4: an alternate-function push-pull output */
                periods(10);                    /* no MOE: nothing */
                REG(TIM1 + 0x44) = 0x8000;      /* BDTR: MOE */
                periods(10);
                pin_mode(2, 4, 0x4);            /* PC4 an input: the timer no longer reaches it */
                periods(5);
                return 0;
            }
            """, _scratch);

        var run = program.Run(100);

        Assert.True(run.ExitCode == 0, run.ToString());
        var lines = run.After("PC4");
        Assert.Contains("PC4 PWM 1000.00 Hz, duty 25.00% (250.00 us high)", lines);
        var first = run.Lines.First(line => line.Contains("PC4 PWM 1000.00 Hz", StringComparison.Ordinal));
        Assert.InRange(double.Parse(first[1..11], System.Globalization.CultureInfo.InvariantCulture), 10, 13);
        Assert.Equal("PC4 input", lines[^1]);
    }

    [Ch32v003Fact]
    public async Task I2C1_reaches_its_devices_only_through_alternate_function_pins()
    {
        var program = await Ch32v003CProgram.BuildAsync($$"""
            #include "ch32.h"
            {{Clocks}}
            volatile uint32_t out;

            static uint32_t address(void)
            {
                REG(I2C1 + 0x00) |= 1u << 8;                       /* START */
                while ((REG(I2C1 + 0x14) & 1) == 0) {}             /* SB */
                REG(I2C1 + 0x10) = 0x68 << 1;                      /* the address, a write */
                uint32_t status;
                while (((status = REG(I2C1 + 0x14)) & 0x402) == 0) {} /* ADDR or AF */
                (void)REG(I2C1 + 0x18);
                REG(I2C1 + 0x14) = 0;                              /* AF cleared */
                REG(I2C1 + 0x00) |= 1u << 9;                       /* STOP */
                while ((REG(I2C1 + 0x00) & (1u << 9)) != 0) {}
                return status & 0x402;
            }

            int main(void)
            {
                clocks_on();
                REG(I2C1 + 0x04) = 48;                             /* FREQ */
                REG(I2C1 + 0x1C) = 240;                            /* CCR: 100 kHz */
                REG(I2C1 + 0x00) = 1;                              /* PE */
                out = address();                                   /* PC1 and PC2 still inputs */
                report();
                pin_mode(2, 1, 0xD);                               /* alternate-function open-drain */
                pin_mode(2, 2, 0xD);
                out = address();
                report();
                return 0;
            }
            """, _scratch);

        var reports = new List<uint>();
        var run = Simulation.Run(new SimulationOptions
        {
            Chip = "ch32v003",
            Image = program.Elf,
            Milliseconds = 50,
            Devices = [new BusDevice("i2c", 0, "mpu6050", 0x68)],
        }, setUp: chip => chip.Hooks = new Dictionary<int, Action<SimulatedChip>>
        {
            [(int)program.Address("report")] = c => reports.Add(((Ch32v003Chip)c).Read(program.Address("out"), 4)),
        });

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal([0x400u, 0x002u], reports); // AF (no answer), then ADDR
        Assert.Equal(["I2C0's pins (SDA PC1, SCL PC2) are not alternate-function outputs: the devices on the bus see " +
            "nothing of I2C1"], run.After("I2C0's pins"));
        Assert.Equal(["I2C0 0x68 write"], run.After("I2C0 0x68"));
        Assert.Equal(["I2C0 100000 Hz"], run.After("I2C0 1"));
    }

    [Ch32v003Fact]
    public async Task SPI1_as_controller_with_its_NSS_low_has_a_mode_fault()
    {
        var program = await Ch32v003CProgram.BuildAsync($$"""
            #include "ch32.h"
            {{Clocks}}
            volatile uint32_t out;

            int main(void)
            {
                clocks_on();
                REG(SPI1 + 0x00) = (1u << 9) | (1u << 6) | (1u << 2); /* SSM, SSI 0: NSS low; SPE, MSTR */
                out = REG(SPI1 + 0x08) | (REG(SPI1 + 0x00) << 16);  /* MODF; MSTR and SPE cleared */
                report();
                REG(SPI1 + 0x00) = (1u << 9) | (1u << 8) | (1u << 6) | (1u << 2) | (5u << 3); /* SSI 1, BR 5 */
                REG(SPI1 + 0x0C) = 0xA5;
                while ((REG(SPI1 + 0x08) & 1) == 0) {}             /* RXNE */
                uint32_t received = REG(SPI1 + 0x0C);
                out = received | (REG(SPI1 + 0x08) << 16);
                report();
                return 0;
            }
            """, _scratch);

        var (run, values) = program.RunReports(20);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(0x0200_0022UL, values[0]); // CTLR1: SSM alone; STATR: MODF, TXE
        Assert.Equal(0x0002_0000UL, values[1]); // nothing on the bus: 0 back; TXE
        Assert.Contains("SPI0's SCK (PC5) is not an alternate-function output: the devices on the bus get no clock",
            run.Output, StringComparison.Ordinal);
    }

    [Ch32v003Fact]
    public async Task ADC1_calibrates_and_reads_its_reference_and_its_calibration_voltage_right_or_left_aligned()
    {
        var program = await Ch32v003CProgram.BuildAsync($$"""
            #include "ch32.h"
            {{Clocks}}
            volatile uint32_t out;

            static uint32_t convert(uint32_t channel)
            {
                REG(ADC1 + 0x34) = channel;                        /* RSQR3's SQ1 */
                REG(ADC1 + 0x08) |= 1u << 22;                      /* SWSTART */
                while ((REG(ADC1 + 0x00) & 2) == 0) {}             /* EOC */
                return REG(ADC1 + 0x4C);
            }

            int main(void)
            {
                clocks_on();
                REG(ADC1 + 0x04) = 1u << 25;                       /* CALVOL 01: half of VDD */
                REG(ADC1 + 0x08) = (7u << 17) | (1u << 20);        /* EXTSEL 111, EXTTRIG */
                REG(ADC1 + 0x10) = 7u << 24;                       /* channel 8: 241 cycles */
                REG(ADC1 + 0x08) |= 1;                             /* ADON */
                REG(ADC1 + 0x08) |= 1u << 3;                       /* RSTCAL */
                while ((REG(ADC1 + 0x08) & (1u << 3)) != 0) {}
                REG(ADC1 + 0x08) |= 1u << 2;                       /* CAL */
                while ((REG(ADC1 + 0x08) & (1u << 2)) != 0) {}
                out = convert(8);                                  /* Vrefint, 1.2 V */
                report();
                out = REG(ADC1 + 0x00) & 2;                        /* reading RDATAR cleared EOC */
                report();
                out = convert(9);                                  /* Vcalint: half of VDD */
                report();
                REG(ADC1 + 0x08) |= 1u << 11;                      /* ALIGN: left */
                out = convert(8);
                report();
                return 0;
            }
            """, _scratch);

        var (run, values) = program.RunReports(20);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal([372UL, 0, 512, 372UL << 6], values); // 1.2 V of 3.3 V, 1024 counts
    }

    [Fact]
    public void Chipsim_puts_the_devices_on_the_CH32V003s_buses_and_its_analog_inputs_on_A0_to_A7()
    {
        Directory.CreateDirectory(_scratch);
        var image = Path.Combine(_scratch, "loop.bin");
        File.WriteAllBytes(image, [0x6F, 0x00, 0x00, 0x00]); // j .

        using var output = new StringWriter();
        using var errors = new StringWriter();
        Assert.Equal(0, Simulation.Command(["ch32v003", image, "--ms", "1", "--i2c", "0:0x27=lcd1602", "--spi",
            "0=74hc595@PC4", "--adc", "PD4=1.65V"], output, errors));
        using var wrongPin = new StringWriter();
        Assert.Equal(2, Simulation.Command(["ch32v003", image, "--adc", "PC0=1V"], output, wrongPin));
        Assert.Contains("the CH32V003 has no analog input on PC0; it has PA2, PA1, PC4, PD2, PD3, PD5, PD6, PD4.",
            wrongPin.ToString(), StringComparison.Ordinal);
        using var wrongBus = new StringWriter();
        Assert.Equal(2, Simulation.Command(["ch32v003", image, "--i2c", "1:0x27=lcd1602"], output, wrongBus));
        Assert.Contains("the CH32V003 has I2C bus 0, not 1", wrongBus.ToString(), StringComparison.Ordinal);
    }
}
