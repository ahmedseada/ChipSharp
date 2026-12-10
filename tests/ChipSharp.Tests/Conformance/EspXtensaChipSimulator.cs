using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Devices;
using ChipSharp.Tests.Simulators;

namespace ChipSharp.Tests.Conformance;

/// <summary>
/// The slots of Espressif's Xtensa chips (the ESP32 and ESP32-S3 milestone): the ESP32-DevKitC (esp32-devkitc: an ESP32-WROOM-32) and the
/// ESP32-S3-DevKitC-1 (esp32s3-devkitc), in ChipSharp's own simulator (chipsim's "esp32" and "esp32s3", in process),
/// which loads the .elf (or the ESP image) the build makes and runs it as the ROM's loader leaves the chip. Pins are GPIO
/// numbers, those the boards leave free (not the strapping pins, the module's flash and PSRAM pins, UART0's and USB's).
/// The ESP32: outputs GPIO25, 26, 27 and 32, the input GPIO33, UART0 on GPIO1 (TX) and 3 (RX), the console; I2C0 on
/// GPIO21 (SDA) and 22 (SCL), SPI0 (SPI2) through the GPIO matrix on GPIO18 (SCK), 23 (MOSI) and 19 (MISO), the analog
/// input GPIO34 (ADC1's channel 6, 12 bits at 12 dB), the PWM output GPIO4 (an LEDC channel), the DAC output GPIO25
/// (DAC1; the plain output's pin, which the DAC's case does not use otherwise) and the pulse counter's input GPIO16 (a
/// PCNT unit), its Gate's output GPIO17. The ESP32-S3: outputs
/// GPIO4-7, the input GPIO15, UART0 on GPIO43 and 44 (port 0, which the console shares) and the USB Serial/JTAG console
/// (port 1); I2C0 on GPIO8 (SDA) and 9 (SCL), SPI0 (GP-SPI2) through the GPIO matrix on GPIO12 (SCK), 11 (MOSI) and 13
/// (MISO), the analog input GPIO2 (ADC1's channel 1, 12 bits at 12 dB: 3.1 V is 4095), the PWM output GPIO17 (an LEDC
/// channel) and the pulse counter's input GPIO16, its Gate's output GPIO18. A board's cases are skipped, saying why, until its runtime implements the hardware contract.
/// </summary>
internal sealed partial class EspXtensaChipSimulator : ChipSimulator
{
    private readonly string _chip;
    private string? _missing;
    private bool _checked;

    private EspXtensaChipSimulator(string target, string chip, ChipPins pins, int consolePort) : base(target)
    {
        _chip = chip;
        Pins = pins;
        ConsolePort = consolePort;
    }

    /// <summary>The ESP32-DevKitC.</summary>
    public static EspXtensaChipSimulator Esp32 { get; } = new("esp32-devkitc", "esp32",
        new ChipPins(Output: 25, Second: 26, Pass: 27, Fail: 32, Input: 33)
        {
            Uart0 = (1, 3),
            OtherUart = (2, 13, 14),
            I2c0 = (21, 22),
            Spi0 = (18, 23, 19),
            Adc = 34,
            Pwm = 4,
            Dac = 25,
            Counter = (16, 17),
        }, consolePort: 0);

    /// <summary>The ESP32-S3-DevKitC-1.</summary>
    public static EspXtensaChipSimulator Esp32s3 { get; } = new("esp32s3-devkitc", "esp32s3",
        new ChipPins(Output: 4, Second: 5, Pass: 6, Fail: 7, Input: 15)
        {
            Uart0 = (43, 44),
            I2c0 = (8, 9),
            Spi0 = (12, 11, 13),
            Adc = 2,
            Pwm = 17,
            Counter = (16, 18),
        }, consolePort: 1);

    public override string? Missing
    {
        get
        {
            if (!_checked)
            {
                _missing = FindMissing();
                _checked = true;
            }

            return _missing;
        }
    }

    public override ChipPins Pins { get; }

    /// <summary>
    /// What chipsim's ESP32 and ESP32-S3 do not have: the ROM's functions, which the storage area's runtime calls
    /// (espressif_storage.c): its case runs in Espressif's QEMU, with the chips' own ROMs.
    /// </summary>
    public override string? MissingFor(IReadOnlyList<string> needs) => Missing ?? (needs.Contains("storage")
        ? $"chipsim's {_chip} has no ROM functions, which Storage calls (esp_rom_spiflash_*): the case runs in Espressif's QEMU."
        : null);

    public override int ConsolePort { get; }

    // ADC1 in 12 bits, 12 dB attenuation: on the ESP32 a reading of 4096 is 3.0 times the design's Vref of 1.1 V (ESP-IDF's
    // line, adc1_vref_atten_scale[3] 196602 / 65536: esp32_adc.c); on the S3 4095 is 3.1 V (ESP-IDF's ADC guide for the
    // S3: Vmax at 12 dB; esp32s3_adc.c)
    public override ChipAdc Adc => _chip == "esp32" ? new(4096, 1.1 * 196602 / 65536) : new(4096, 3.1 * 4096 / 4095);

    // the ESP32's two 8-bit DACs: VDD3P3_RTC (the DevKitC's 3.3 V) * step / 255 (esp32_adc.c); the S3 has none
    public override ChipDac? Dac => _chip == "esp32" ? new(255, 3.3, 255) : null;

    // up to 240 MHz, a peripheral access a few cycles more
    public override ChipTolerances Tolerances { get; } = new(DelaySlackMilliseconds: 0.020, LatencyMilliseconds: 0.010,
        ClockMilliseconds: 0.010)
    {
        PwmMicroseconds = 2,
    };

    private string? FindMissing()
    {
        if (XtensaTools.MissingClang.Value is { } clang)
        {
            return clang;
        }

        if (!TargetExists)
        {
            return $"The target '{Target}' is not in ChipSharp yet (the Xtensa chips' wave 0): its cases run in chipsim's {_chip} " +
                "once the target is, and its runtime implements the hardware contract (wave 1).";
        }

        var registry = DefaultComponents.CreateRegistry(new BuildContext(new BuildOptions(), Description, "Program",
            Path.GetTempPath()));
        if (!registry.TryGet<IArchRuntime>(Description.Runtime!, out var runtime))
        {
            return $"The runtime \"{Description.Runtime}\" is not in ChipSharp yet.";
        }

        // the hardware contract's first function, Pin.Output, defined in a C file: a runtime that has it implements the
        // contract
        return runtime.Startup(Description).Files.Any(file => !file.FileName.EndsWith(".h", StringComparison.Ordinal) &&
            PinOutputDefinition().IsMatch(file.Content))
            ? null
            : $"The {_chip} runtime does not implement the hardware contract yet (pins, the clock and the delays, the console, " +
                $"the events: the Xtensa chips' wave 1): '{Target}' runs the conformance suite in chipsim's {_chip} once it does.";
    }

    public override Task<ChipRun> RunAsync(string image, ChipStimulus stimulus)
    {
        return Task.Run(() =>
        {
            var result = Simulation.Run(new SimulationOptions
            {
                Chip = _chip,
                Image = image,
                Milliseconds = stimulus.Milliseconds,
                Inputs = [.. stimulus.Inputs.Select(input => new PinInput(Name(input.Pin), input.High, input.AtMilliseconds))],
                Sends = [.. stimulus.Sends.Select(send => send.Port switch
                {
                    0 => new SerialSend(send.Bytes, send.AtMilliseconds, "UART0"),
                    1 when _chip == "esp32s3" => new SerialSend(send.Bytes, send.AtMilliseconds, "USB"),
                    2 when _chip == "esp32" => new SerialSend(send.Bytes, send.AtMilliseconds, "UART2"),
                    _ => throw new NotSupportedException($"the {_chip}'s adapter has no serial port {send.Port}."),
                })],
                Devices = [.. stimulus.Devices.Select(device => device.Bus == "i2c"
                    ? new BusDevice("i2c", device.Number, device.Device, device.Address)
                    : new BusDevice("spi", device.Number, device.Device, Pin: device.Pin is { } pin ? Name(pin) : null))],
                Analog = [.. stimulus.Analog.Select(input => new AnalogInput(Name(input.Pin), input.Volts, null,
                    input.AtMilliseconds))],
                Waves = [.. stimulus.Waves.Select(wave => new PinWave(Name(wave.Pin), wave.Hertz, wave.AtMilliseconds))],
                Loops = [.. stimulus.Loops.Select(loop => new PinLoop(Name(loop.Clock), Name(loop.Sample), loop.Hertz,
                    loop.AtMilliseconds))],
            });
            return new ChipRun
            {
                Stop = result.ExitCode == 3 ? ChipStop.Failed
                    : result.Stopped.StartsWith("stopped: the program has finished", StringComparison.Ordinal) ? ChipStop.Finished
                    : ChipStop.TimeUp,
                Pins = [.. result.Pins.Where(p => p.Pin.StartsWith("GPIO", StringComparison.Ordinal))
                    .Select(p => new ChipPinChange(p.Milliseconds, int.Parse(p.Pin[4..], CultureInfo.InvariantCulture), p.State))],
                Serial = new Dictionary<int, byte[]> { [0] = result.SerialOf("UART0"), [1] = result.SerialOf("USB") },
                BaudRates = new Dictionary<int, IReadOnlyList<int>>
                {
                    [0] = [.. result.After("UART0 baud ").Select(line => int.Parse(line["UART0 baud ".Length..],
                        CultureInfo.InvariantCulture))],
                },
                Bus = [.. result.Lines.Select(line => BusLine().Match(line)).Where(m => m.Success).Select(m => m.Groups[1].Value)],
                Pwm = [.. result.Lines.Select(line => PwmLine().Match(line)).Where(m => m.Success)
                    .Select(m => new ChipPwmPeriod(double.Parse(m.Groups["ms"].Value, CultureInfo.InvariantCulture),
                        int.Parse(m.Groups["pin"].Value, CultureInfo.InvariantCulture),
                        m.Groups["hz"].Success ? double.Parse(m.Groups["hz"].Value, CultureInfo.InvariantCulture) : 0,
                        m.Groups["high"].Success ? double.Parse(m.Groups["high"].Value, CultureInfo.InvariantCulture) : 0))],
                Dac = [.. result.Lines.Select(line => DacLine().Match(line)).Where(m => m.Success)
                    .Select(m => new ChipDacLevel(double.Parse(m.Groups["ms"].Value, CultureInfo.InvariantCulture),
                        int.Parse(m.Groups["pin"].Value, CultureInfo.InvariantCulture),
                        m.Groups["v"].Success ? double.Parse(m.Groups["v"].Value, CultureInfo.InvariantCulture)
                            : m.Groups["state"].Value == "off" ? null : double.NaN))],
                Output = result.ToString(),
            };
        });
    }

    private static string Name(int pin) => "GPIO" + pin.ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^\[\s*[0-9.]+ ms\] ((?:I2C|SPI)\d .+)$")]
    private static partial Regex BusLine();

    [GeneratedRegex(@"^\[\s*(?<ms>[0-9.]+) ms\] GPIO(?<pin>\d+) PWM (?:(?<hz>[0-9.]+) Hz, duty [0-9.]+% \((?<high>[0-9.]+) us high\)|steady \w+)$")]
    private static partial Regex PwmLine();

    // "GPIO25 DAC 1.294 V (step 100)", "GPIO25 DAC off", or a source chipsim does not model (NaN volts)
    [GeneratedRegex(@"^\[\s*(?<ms>[0-9.]+) ms\] GPIO(?<pin>\d+) DAC (?:(?<v>[0-9.]+) V \(step \d+\)|(?<state>.+))$")]
    private static partial Regex DacLine();

    [GeneratedRegex(@"\bChipSharp_Runtime_PinOutput\s*\([^;{]*\)\s*\{")]
    private static partial Regex PinOutputDefinition();
}
