using ChipSharp.Build;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Conformance;

/// <summary>
/// The ESP32-DevKitC (esp32-devkitc) and the ESP32-S3-DevKitC-1 (esp32s3-devkitc) a second time, in Espressif's QEMU
/// (<see cref="EspQemu"/>): the simulator of their CPU, ROM, boot and UARTs that ChipSharp did not write, next to
/// chipsim's (<see cref="EspXtensaChipSimulator"/>, whose pins and tolerances these are). Its cases are named
/// "esp32-devkitc+qemu" and "esp32s3-devkitc+qemu", and are only those that see the console alone: QEMU models no GPIO (a
/// pin's level reads 0, its changes are seen nowhere), nor the ADCs, PWM outputs or the devices the suite puts on the buses.
/// The build's ELF runs as QEMU loads it, or its flash image as the ROM boots it (<see cref="EspQemu.OptionsFor"/>);
/// UART0 is serial port 0 and the console, UART1 and UART2 ports 1 and 2. The S3's USB Serial/JTAG is a stub in QEMU that
/// reads 0, but the S3's console is on UART0 too (wave 1: both of the board's Micro-USB ports), so QEMU runs its console cases
/// there, as chipsim runs them on the USB port (its port 1). The ESP32-C6 SuperMini (esp32c6-supermini+qemu, Espressif's
/// QEMU for RISC-V) has its console on its USB Serial/JTAG port, -serial 2, which QEMU models for output only: it runs the
/// case that writes. The ESP32-C3 SuperMini (esp32c3-supermini+qemu) is built with its console on UART0 (its board's
/// "consolePort": "uart0", <see cref="QemuMachine.QemuBoard"/>), as QEMU's C3 USB Serial/JTAG controller is a stub: it runs
/// both console cases, as the S3 does. Skipped, saying why, until the board's runtime implements the hardware contract.
/// </summary>
internal sealed class QemuChipSimulator(QemuMachine machine, ChipSimulator chipsim) : ChipSimulator(machine.Target)
{
    /// <summary>The conformance cases that see only the console, which QEMU runs.</summary>
    private static readonly HashSet<string> ConsoleCases =
    [
        nameof(SerialConformanceTests.Console_writes_text_numbers_chars_bools_and_floats_as_dotnet_with_its_line_endings),
        nameof(SerialConformanceTests.Console_Read_waits_for_each_char_of_the_input),
        nameof(ConsolePortConformanceTests.ConsolePort_echoes_every_byte_value_as_it_is),
        nameof(StorageConformanceTests.Storage_erases_writes_reads_back_and_refuses_a_write_over_flash_not_erased),
    ];

    public QemuMachine Machine { get; } = machine;

    public override string CaseName => Target + "+qemu";

    public override bool Runs(string test) => Machine.Architecture == QemuArchitecture.RiscV32 && Machine.ConsoleSerial != 0
        ? test == nameof(SerialConformanceTests.Console_writes_text_numbers_chars_bools_and_floats_as_dotnet_with_its_line_endings)
        : ConsoleCases.Contains(test);

    public override string? Missing => Machine.Architecture == QemuArchitecture.RiscV32
        ? QemuTools.MissingFor(Machine) ?? chipsim.Missing
        : XtensaTargets.Missing(Target);

    public override string? MissingFor(string test, IReadOnlyList<string> needs) =>
        Missing ?? (!Runs(test) ? $"QEMU models no GPIO, ADC, PWM or bus devices of the {Machine.Name}: this case is chipsim's." : null);

    /// <summary>
    /// The console's port in QEMU: UART0 (the S3's console is on its USB port too, which QEMU does not model); the C6's USB
    /// Serial/JTAG port, -serial 2.
    /// </summary>
    public override int ConsolePort => Machine.ConsoleSerial;

    public override ChipPins Pins => chipsim.Pins;

    /// <summary>
    /// As the base builds it, with the .elf kept next to the images: QEMU's runs take their entry and stops from it; for the
    /// machine's own board where it has one (<see cref="QemuMachine.BuildTarget"/>: the C3's, its console on UART0).
    /// </summary>
    public override string Build(string source, string name, string folder)
    {
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = Machine.BuildTarget,
            TargetsFolder = Machine.TargetsFolder,
            OutputFolder = Path.Combine(folder, Target),
            KeepIntermediates = true,
        }).OutputPath;
    }

    public override ChipTolerances Tolerances => chipsim.Tolerances;

    public override async Task<ChipRun> RunAsync(string image, ChipStimulus stimulus)
    {
        if (stimulus.Inputs.Count > 0 || stimulus.Analog.Count > 0 || stimulus.Devices.Count > 0)
        {
            throw new NotSupportedException("QEMU models no GPIO, ADC or bus devices: only serial input reaches its chips.");
        }

        // a program that uses Storage finds its own image in the flash (espressif_storage.c): the ROM boots it from there,
        // the ROM-direct image beside the build's, rather than QEMU loading the .elf
        var options = EspQemu.OptionsFor(Machine, image);
        if (options.Kernel is { } elf && File.Exists(Path.ChangeExtension(elf, ".rom.bin"))
            && ChipSharp.Image.Uf2.ElfFile.Read(elf).Symbols.ContainsKey("ChipSharp_Runtime_StorageSize"))
        {
            options = options with { Kernel = null, Flash = Path.ChangeExtension(elf, ".rom.bin"), Symbols = elf };
        }

        var run = await EspQemu.RunAsync(options with
        {
            Milliseconds = stimulus.Milliseconds,
            Sends = [.. stimulus.Sends.Select(send => new QemuSend(send.Port, send.Bytes, send.AtMilliseconds))],
        });
        return new ChipRun
        {
            Stop = run.Stop switch
            {
                QemuStop.Finished => ChipStop.Finished,
                QemuStop.TimeUp => ChipStop.TimeUp,
                _ => ChipStop.Failed,
            },
            Pins = [],
            Serial = Enumerable.Range(0, EspQemu.UartCount).ToDictionary(uart => uart, run.UartOf),
            BaudRates = new Dictionary<int, IReadOnlyList<int>>(),
            Bus = [],
            Pwm = [],
            Output = run.ToString(),
        };
    }
}
