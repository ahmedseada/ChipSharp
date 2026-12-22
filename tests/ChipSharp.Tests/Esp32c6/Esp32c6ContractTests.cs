using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Frontend;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.Esp32c6;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Esp32c6;

/// <summary>
/// The hardware contract on the ESP32-C6: its runtime defines every function its target has (the pins, the delays, the
/// clock, the events, the console both ways, Uart, I2c, Spi, Adc and Pwm), with the contract's types (each C file that
/// defines one includes the header, which declares it), and the clear functions of its three events: a C program that
/// takes the address of each links with the runtime's files alone.
/// </summary>
public sealed class Esp32c6ContractTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [PicoFact]
    public void The_runtime_defines_every_function_its_target_has_with_the_contracts_types()
    {
        var target = Esp32c6Build.Board.WithoutHeap();
        var names = HardwareContract.For(target).Select(f => f.Name)
            .Concat(Interrupts.ForTarget(target).Values.Select(i => i.Clear).OfType<string>()).ToList();
        var program = new StringBuilder()
            .Append("#include \"").Append(HardwareContract.HeaderFileName).Append("\"\n\n")
            .Append(string.Concat(Interrupts.ForTarget(target).Values.Where(i => i.Clear is not null).Select(i => $"void {i.Clear}(void);\n")))
            .Append("typedef void (*function)(void);\n\nstatic volatile function const used[] =\n{\n")
            .Append(string.Concat(names.Select(name => $"    (function){name},\n")))
            .Append("};\n\nchipsharp_i32 chipsharp_entry(void)\n{\n    chipsharp_i32 count = 0;\n")
            .Append("    for (unsigned int i = 0; i < sizeof used / sizeof used[0]; i++)\n    {\n")
            .Append("        count += used[i] != 0;\n    }\n\n    return count;\n}\n")
            .ToString();
        IArchRuntime runtime = new Esp32c6Runtime();
        var code = new GeneratedCode(
        [
            .. runtime.Startup(target).Files, .. runtime.InterruptEntry(target).Files, .. runtime.Atomics(target).Files,
            .. ConsolePortRuntime.Files, // a program that calls ConsolePort has the runtime's sign of it
            .. ((IStorageRuntime)runtime).Storage(target).Files, // and one that uses Storage the storage area's files
            // and one that uses the serial line control or CAN their files
            .. Contract.ContractParts.Files(runtime, target),
            new GeneratedFile("contract.c", program),
        ]);

        var elf = new ClangToolchain(new ClangToolchainOptions { OutputFolder = _scratch, ProgramName = "Contract", UseCache = false })
            .Build(code, target).Path;

        var symbols = ElfFile.Read(elf).Symbols;
        Assert.Contains("ChipSharp_Runtime_UartOpen", names);
        Assert.Contains("ChipSharp_Runtime_AdcRead", names);
        Assert.Contains("ChipSharp_Runtime_I2cOpen", names);
        Assert.Contains("ChipSharp_Runtime_SpiOpen", names);
        Assert.Contains("ChipSharp_Runtime_PwmOutput", names);
        Assert.All(names, name => Assert.True(symbols.ContainsKey(name), $"{name} is not in the program"));
        // the events' handlers by the CPU lines of the target's "interrupts", and the runtime's own lines
        Assert.Contains("chipsharp_isr_irq16", symbols.Keys); // the delays' alarm
        Assert.Contains("chipsharp_isr_irq20", symbols.Keys); // UART0's receive
        Assert.Contains("chipsharp_isr_irq21", symbols.Keys); // the USB console's receive
    }
}
