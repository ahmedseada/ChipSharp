using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Renode;

namespace ChipSharp.Tests.Conformance;

/// <summary>
/// A board in Renode (<see cref="RenodeRun"/>, Antmicro's emulator, which ChipSharp did not write), for the chips ChipSharp
/// has no simulator of its own for: the Blue Pill (the STM32F103C8) on Renode's STM32F103 platform, its machine
/// <see cref="RenodeMachine.BluePill"/>. The build's .elf runs as Renode loads it; the pins are the target's numbers, which
/// the watch of the GPIO's registers reports; serial port 0 is the console. What the platform does not model (the Blue
/// Pill's SPI and ADC: Renode has none; its I2C has no device of the suite's) is skipped, saying so
/// (<see cref="RenodeMachine.Gaps"/>). A later chip adds its <see cref="RenodeMachine"/> and an adapter like this one: the
/// WeAct MiniSTM32H743 (the STM32H743VI) on Renode's STM32H743, <see cref="RenodeMachine.H743"/>, whose ADC1 takes the
/// suite's voltages (<see cref="RenodeMachine.AnalogInputs"/>), its 16-bit readings and its own tolerances given here.
/// </summary>
internal sealed class RenodeChipSimulator(RenodeMachine machine, ChipPins pins, ChipAdc? adc = null,
    ChipTolerances? tolerances = null) : ChipSimulator(machine.Target)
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
    /// The WeAct MiniSTM32H743: PB13, PB14, PB15 and PB5 the outputs (the pass and fail pins too), PB12 the input (pins
    /// the board leaves free, the Blue Pill's); USART1 on PA9 and PA10, I2C1 on PB7 and PB6, SPI1 on PB3, PD7 and PB4
    /// (SCK, MOSI, MISO), ADC1's INP16 on PA0 (16 bits against 3.3 V), TIM1's channel 1 on PE9. At 400 MHz: the delays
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
        },
        new ChipAdc(65536, 3.3),
        new ChipTolerances(DelaySlackMilliseconds: 0.050, LatencyMilliseconds: 0.020, ClockMilliseconds: 0.020)
        {
            PwmMicroseconds = 2,
        });

    public RenodeMachine Machine { get; } = machine;

    public override ChipPins Pins { get; } = pins;

    public override string? Missing => !TargetExists
        ? $"The target '{Target}' is not in ChipSharp."
        : PicoTools.MissingLlvm.Value ?? RenodeTools.Missing;

    public override string? MissingFor(IReadOnlyList<string> needs) =>
        Missing ?? needs.Select(need => Machine.Gaps.TryGetValue(need, out var gap) ? gap : null).FirstOrDefault(gap => gap is not null);

    // the Blue Pill's (unless the board gives its own): 72 MHz; the delays sleep until TIM4's compare, a microsecond's
    // count; an event's entry a few dozen cycles
    public override ChipTolerances Tolerances { get; } = tolerances ?? new(DelaySlackMilliseconds: 0.050,
        LatencyMilliseconds: 0.020, ClockMilliseconds: 0.020)
    {
        PwmMicroseconds = 2,
    };

    public override ChipAdc Adc { get; } = adc ?? new(4096, 3.3);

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
