using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Renode;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Conformance;

/// <summary>
/// A board in Renode (<see cref="RenodeRun"/>, Antmicro's emulator, which ChipSharp did not write), for the chips ChipSharp
/// has no simulator of its own for: the Blue Pill (the STM32F103C8) on Renode's STM32F103 platform, its machine
/// <see cref="RenodeMachine.BluePill"/>; the Black Pill (the STM32F411CE) on its STM32F412 with the F411's memory,
/// <see cref="RenodeMachine.BlackPill"/>; and the nRF52840 SuperMini on Renode's nRF52840,
/// <see cref="RenodeMachine.Nrf52840SuperMini"/>. The build's .elf runs as Renode loads it; the pins are the target's
/// numbers, which the watch of the GPIO's registers reports; serial port 0 is the console. What the platform does not model (the Blue
/// Pill's SPI and ADC: Renode has none; its I2C has no device of the suite's) is skipped, saying so
/// (<see cref="RenodeMachine.Gaps"/>). A later chip adds its <see cref="RenodeMachine"/> and an adapter like this one: the
/// WeAct MiniSTM32H743 (the STM32H743VI) on Renode's STM32H743, <see cref="RenodeMachine.H743"/>, whose ADC1 takes the
/// suite's voltages (<see cref="RenodeMachine.AnalogInputs"/>), its 16-bit readings and its own tolerances given here.
/// </summary>
internal sealed class RenodeChipSimulator(RenodeMachine machine, ChipPins pins, ChipAdc? adc = null,
    ChipTolerances? tolerances = null, ChipDac? dac = null) : ChipSimulator(machine.Target)
{
    /// <summary>
    /// The Blue Pill: PB13, PB14, PB15 and PB5 the outputs (the pass and fail pins too), PB12 the input; USART1 on PA9
    /// and PA10, I2C1 on PB7 and PB6, SPI1 on PA5-PA7, ADC IN0 on PA0, TIM1's channel 1 on PA8.
    /// </summary>
    public static RenodeChipSimulator BluePill { get; } = new(RenodeMachine.BluePill,
        new ChipPins(Output: 29, Second: 30, Pass: 31, Fail: 21, Input: 28)
        {
            Uart0 = (9, 10),
            I2c0 = (23, 22),
            Spi0 = (5, 7, 6),
            Adc = 0,
            Pwm = 8,
        });

    /// <summary>
    /// The Black Pill: the Blue Pill's pins, which the STM32F411CE has too: PB13, PB14, PB15 and PB5 the outputs (the pass
    /// and fail pins too), PB12 the input; USART1 on PA9 and PA10, I2C1 on PB7 and PB6, SPI1 on PA5-PA7, ADC IN0 on PA0,
    /// TIM1's channel 1 on PA8.
    /// </summary>
    public static RenodeChipSimulator BlackPill { get; } = new(RenodeMachine.BlackPill,
        new ChipPins(Output: 29, Second: 30, Pass: 31, Fail: 21, Input: 28)
        {
            Uart0 = (9, 10),
            I2c0 = (23, 22),
            Spi0 = (5, 7, 6),
            Adc = 0,
            Pwm = 8,
        });

    /// <summary>
    /// The nRF52840 SuperMini: P0.24, P1.00, P0.11 and P1.04 the outputs (the pass and fail pins too), P0.22 the input;
    /// UARTE0 on P0.06 and P0.08, TWIM0 on P0.17 and P0.20, SPIM2 on P1.13, P1.15 and P1.11, AIN0 on P0.02, PWM on P1.06.
    /// </summary>
    public static RenodeChipSimulator Nrf52840SuperMini { get; } = new(RenodeMachine.Nrf52840SuperMini,
        new ChipPins(Output: 24, Second: 32, Pass: 11, Fail: 36, Input: 22)
        {
            Uart0 = (6, 8),
            I2c0 = (17, 20),
            Spi0 = (45, 47, 43),
            Adc = 2,
            Pwm = 38,
        });

    /// <summary>
    /// The WeAct MiniSTM32H743: PB13, PB14, PB15 and PB5 the outputs (the pass and fail pins too), PB12 the input (pins
    /// the board leaves free, the Blue Pill's); USART1 on PA9 and PA10, I2C1 on PB7 and PB6, SPI1 on PB3, PD7 and PB4
    /// (SCK, MOSI, MISO), ADC1's INP16 on PA0 (16 bits against 3.3 V), TIM1's channel 1 on PE9, DAC1's OUT1 on PA4 (12
    /// bits against 3.3 V, the overlay's model of DAC1: <see cref="RenodeMachine.H743"/>). At 400 MHz: the delays
    /// sleep until TIM5's compare, a microsecond's count, and an event's entry is a few dozen cycles, as on the Blue Pill.
    /// </summary>
    public static RenodeChipSimulator WeactH743 { get; } = new(RenodeMachine.H743,
        new ChipPins(Output: 29, Second: 30, Pass: 31, Fail: 21, Input: 28)
        {
            Uart0 = (9, 10),
            I2c0 = (23, 22),
            Spi0 = (19, 55, 20),
            Adc = 0,
            Pwm = 73,
            Dac = 4,
        },
        new ChipAdc(65536, 3.3),
        new ChipTolerances(DelaySlackMilliseconds: 0.050, LatencyMilliseconds: 0.020, ClockMilliseconds: 0.020)
        {
            PwmMicroseconds = 2,
        },
        new ChipDac(4095, 3.3, 4096));

    public RenodeMachine Machine { get; } = machine;

    public override ChipPins Pins { get; } = pins;

    public override string? Missing => !TargetExists
        ? $"The target '{Target}' is not in ChipSharp."
        : PicoTools.MissingLlvm.Value ?? RenodeTools.Missing;

    public override string? MissingFor(IReadOnlyList<string> needs) =>
        Missing ?? needs.Select(need => Machine.Gaps.TryGetValue(need, out var gap) ? gap : null).FirstOrDefault(gap => gap is not null);

    // the Blue Pill's 72 MHz, the Black Pill's 96, the nRF52840's 64 (unless the board gives its own, as the H743 does):
    // the delays sleep until a timer's compare in microseconds (TIM4's, TIM5's, TIMER1's); an event's entry a few dozen
    // cycles
    public override ChipTolerances Tolerances { get; } = tolerances ?? new(DelaySlackMilliseconds: 0.050,
        LatencyMilliseconds: 0.020, ClockMilliseconds: 0.020)
    {
        PwmMicroseconds = 2,
    };

    public override ChipAdc Adc { get; } = adc ?? new(4096, 3.3);

    public override ChipDac? Dac { get; } = dac;

    /// <summary>
    /// As every adapter builds, but the .elf is what Renode loads: a board whose build packages an image (the SuperMini's
    /// .uf2) keeps the .elf it was made from beside it (BuildOptions.KeepIntermediates), and that is the run's.
    /// </summary>
    public override string Build(string source, string name, string folder)
    {
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        var output = ChipSharp.Build.ChipSharpBuilder.Build(dll, new ChipSharp.Build.BuildOptions
        {
            Target = Target,
            TargetsFolder = TargetsFolderFor(folder),
            OutputFolder = Path.Combine(folder, Target),
            KeepIntermediates = Description.Image is not null,
        }).OutputPath;
        return Path.ChangeExtension(output, ".elf");
    }

    public override async Task<ChipRun> RunAsync(string image, ChipStimulus stimulus)
    {
        if ((stimulus.Analog.Count > 0 && Machine.AnalogInputs.Count == 0) || stimulus.Devices.Count > 0)
        {
            throw new NotSupportedException($"Renode's {Machine.Platform} has no analog inputs or devices of the suite's.");
        }

        var run = await RenodeRun.RunAsync(new RenodeOptions(Machine, image, stimulus.Milliseconds)
        {
            Inputs = [.. stimulus.Inputs.Select(input => new RenodeInput(input.Pin, input.High, input.AtMilliseconds ?? 0))],
            Sends = [.. stimulus.Sends.Select(send => new RenodeSend(send.Port, send.Bytes, send.AtMilliseconds ?? 0))],
            Voltages = [.. stimulus.Analog.Select(analog => new RenodeVoltage(analog.Pin, analog.Volts, analog.AtMilliseconds ?? 0))],
        }, Path.Combine(Path.GetDirectoryName(image)!, "renode"));

        return new ChipRun
        {
            Stop = run.Stop switch
            {
                RenodeStop.Finished => ChipStop.Finished,
                RenodeStop.Failed => ChipStop.Failed,
                _ => ChipStop.TimeUp,
            },
            Pins = [.. run.Pins.Select(p => new ChipPinChange(p.Milliseconds, p.Pin, p.State))],
            Serial = Machine.Uarts.ToDictionary(uart => uart.Port, uart => run.SerialOf(uart.Port)),
            BaudRates = Machine.Uarts.ToDictionary(uart => uart.Port, uart => (IReadOnlyList<int>)[.. run.Events
                .Where(e => e.Kind == "baud" && e.Number == uart.Port).Select(e => int.Parse(e.Value,
                    System.Globalization.CultureInfo.InvariantCulture))]),
            Bus = [],
            Pwm = Periods(run),
            Dac = [.. run.Events.Where(e => e.Kind == "dac").Select(e => new ChipDacLevel(e.Milliseconds, e.Number,
                e.Value == "off" ? null
                : double.TryParse(e.Value.Split(' ')[0], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var volts) ? volts : double.NaN))],
            Output = run.ToString(),
        };
    }

    /// <summary>
    /// The PWM periods of each pin a peripheral drives, from its edges: at each rising edge, the time since the one before
    /// (the frequency) and how long the pin was high in between; each that differs from the one before, as chipsim prints
    /// them.
    /// </summary>
    internal static IReadOnlyList<ChipPwmPeriod> Periods(RenodeResult run)
    {
        var periods = new List<ChipPwmPeriod>();
        foreach (var pin in run.Events.Where(e => e.Kind == "edge").GroupBy(e => e.Number))
        {
            double? rose = null;
            double? fell = null;
            ChipPwmPeriod? last = null;
            foreach (var edge in pin)
            {
                if (edge.Value == "1")
                {
                    if (rose is { } before && fell is { } low && low > before)
                    {
                        var hertz = Math.Round(1000.0 / (edge.Milliseconds - before), 2);
                        var high = Math.Round((low - before) * 1000.0, 3);
                        if (last is null || Math.Abs(last.Hertz - hertz) > 0.01 || Math.Abs(last.HighMicroseconds - high) > 0.01)
                        {
                            last = new ChipPwmPeriod(before, pin.Key, hertz, high);
                            periods.Add(last);
                        }
                    }

                    rose = edge.Milliseconds;
                }
                else
                {
                    fell = edge.Milliseconds;
                }
            }
        }

        return periods;
    }
}
