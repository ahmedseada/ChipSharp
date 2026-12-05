using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Devices;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Conformance;

/// <summary>
/// The ESP32-C3 SuperMini (esp32c3-supermini; not yet tried on a real board) in ChipSharp's own simulator (chipsim's
/// "esp32c3", in process), which loads the .elf (or the ESP image) the build makes and runs it as the ROM leaves the chip.
/// Pins are GPIO numbers. The suite's programs take 14 pins and the board brings out 13 (GPIO0-10, 20, 21), so every one
/// of them is used here, the strapping pins 8 and 9 (the LED's and BOOT's) as I2C0's SDA and SCL, the board's labels in
/// Arduino's pin map; and SPI0's SCK and MOSI are GPIO18 and GPIO19, the USB port's D- and D+, which chipsim's USB
/// Serial/JTAG port does not need: the programs are built for a copy of the board whose SPI bus takes them too
/// (<see cref="SuiteBoard"/>; the GPIO matrix gives any pin to SPI on the chip). UART0 (GPIO21 TX, GPIO20 RX) is serial port
/// 0 and the USB Serial/JTAG port, the console, is port 1 here (<see cref="ConsolePort"/>). SPI0's MISO is GPIO7, the
/// analog input GPIO4 (ADC1's channel 4, 12 bits, 4.4 V at 12 dB) and the PWM output GPIO0 (a LEDC channel); chipsim
/// puts the shared devices on the buses and the voltages on the input.
/// </summary>
internal sealed partial class Esp32c3ChipSimulator() : ChipSimulator("esp32c3-supermini")
{
    /// <summary>
    /// The board the suite's programs are built for: esp32c3-supermini, its SPI bus's SCK and MOSI on GPIO18 and GPIO19
    /// too (above), in a copy of the shipped target files.
    /// </summary>
    public const string SuiteBoard = "esp32c3-supermini-suite";

    private static readonly Lazy<string> SuiteTargets = new(() => ChipSharp.Tests.Build.TargetFiles.WithShipped(
        Path.Combine(Path.GetTempPath(), "chipsharp-tests", $"esp32c3-suite-targets-{Environment.ProcessId}"), (SuiteBoard, """
            {
              "inherits": "esp32c3-supermini",
              "spi": {
                "buses": [ { "sck": [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 18, 19, 20, 21],
                             "tx": [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 18, 19, 20, 21],
                             "rx": [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 20, 21] } ]
              }
            }
            """)));

    /// <summary>As the base builds it, for <see cref="SuiteBoard"/>.</summary>
    public override string Build(string source, string name, string folder)
    {
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = SuiteBoard,
            TargetsFolder = SuiteTargets.Value,
            OutputFolder = Path.Combine(folder, Target),
            KeepIntermediates = true,
        }).OutputPath;
    }

    private string? _missing;
    private bool _checked;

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

    private string? FindMissing()
    {
        if (PicoTools.MissingLlvm.Value is { } llvm)
        {
            return llvm;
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
            : "The ESP32-C3's runtime does not implement the hardware contract: 'esp32c3-supermini' runs the " +
                "conformance suite in chipsim's esp32c3 once it does.";
    }

    /// <summary>The console is the USB Serial/JTAG port: serial port 1 of this adapter (0 is UART0).</summary>
    public override int ConsolePort => 1;

    public override ChipPins Pins { get; } = new(Output: 3, Second: 5, Pass: 6, Fail: 10, Input: 1)
    {
        Uart0 = (21, 20),
        I2c0 = (8, 9),
        Spi0 = (18, 19, 7),
        Adc = 4,
        Pwm = 0,
    };

    // ADC1 in 12 bits, 12 dB attenuation: 4095 is 4.4 V (the TRM's Vref 1.1 V over k 25%), so 4096 counts a 4095th more
    public override ChipAdc Adc { get; } = new(4096, 4.4 * 4096 / 4095);

    // 40 MHz (the crystal), a peripheral access a few cycles more; the delays and the clock on SYSTIMER's 16 MHz count
    public override ChipTolerances Tolerances { get; } = new(DelaySlackMilliseconds: 0.020, LatencyMilliseconds: 0.010,
        ClockMilliseconds: 0.010)
    {
        PwmMicroseconds = 2,
    };

    public override Task<ChipRun> RunAsync(string image, ChipStimulus stimulus)
    {
        return Task.Run(() =>
        {
            var result = Simulation.Run(new SimulationOptions
            {
                Chip = "esp32c3",
                Image = image,
                Milliseconds = stimulus.Milliseconds,
                Inputs = [.. stimulus.Inputs.Select(input => new PinInput(Name(input.Pin), input.High, input.AtMilliseconds))],
                Sends = [.. stimulus.Sends.Select(send => send.Port switch
                {
                    0 => new SerialSend(send.Bytes, send.AtMilliseconds, "UART0"),
                    1 => new SerialSend(send.Bytes, send.AtMilliseconds, "USB"),
                    _ => throw new NotSupportedException("the ESP32-C3's adapter has two serial ports, 0 (UART0) and 1 (USB)."),
                })],
                Devices = [.. stimulus.Devices.Select(device => device.Bus == "i2c"
                    ? new BusDevice("i2c", device.Number, device.Device, device.Address)
                    : new BusDevice("spi", device.Number, device.Device, Pin: device.Pin is { } pin ? Name(pin) : null))],
                Analog = [.. stimulus.Analog.Select(input => new AnalogInput(Name(input.Pin), input.Volts, null,
                    input.AtMilliseconds))],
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
                Output = result.ToString(),
            };
        });
    }

    private static string Name(int pin) => "GPIO" + pin.ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^\[\s*[0-9.]+ ms\] ((?:I2C|SPI)\d .+)$")]
    private static partial Regex BusLine();

    [GeneratedRegex(@"^\[\s*(?<ms>[0-9.]+) ms\] GPIO(?<pin>\d+) PWM (?:(?<hz>[0-9.]+) Hz, duty [0-9.]+% \((?<high>[0-9.]+) us high\)|steady \w+)$")]
    private static partial Regex PwmLine();

    [GeneratedRegex(@"\bChipSharp_Runtime_PinOutput\s*\([^;{]*\)\s*\{")]
    private static partial Regex PinOutputDefinition();
}
