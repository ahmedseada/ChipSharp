using System.Globalization;
using System.Text;
using System.Text.Json;
using ChipSharp.Image.Uf2;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Avr;
using ChipSharp.Simulators.Ch32v003;
using ChipSharp.Simulators.Esp32c3;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Memory;

/// <summary>What a program printed on a simulated chip, how the run ended, and its RAM at the end where the test can read it.</summary>
/// <param name="ExitCode">0: it ran to its end or for the whole time; 3: it stopped as a failure (Stack overflow., a breakpoint).</param>
/// <param name="Console">What the program wrote to the board's console.</param>
/// <param name="Output">The simulator's lines.</param>
/// <param name="Read">The bytes of RAM at an address, after the run; null for a chip whose RAM the test does not read.</param>
/// <param name="LowestStack">The stack pointer's lowest value in the run.</param>
internal sealed record ChipRun(int ExitCode, string Console, string Output, Func<uint, int, byte[]>? Read, long LowestStack)
{
    public override string ToString() => $"exit code {ExitCode}\n{Console}\n{Output}";
}

/// <summary>
/// Runs programs built by chipsharp build on the simulated Pico, ESP32-C3, ESP32, CH32V003, STM8S103 and Uno, in this process,
/// keeping what a test of memory needs: the console's text, the stack pointer's lowest value (chipsim's --profile on the
/// Pico; a profiler, or the Uno's own loop, on the others) and the RAM at the end. The Uno runs in a loop of the test's own,
/// run.mjs's main loop, which can do something after each instruction: <see cref="Uno"/>.
/// </summary>
internal static class ChipRuns
{
    /// <summary>The board each chip is built for, its image's extension and its console's port.</summary>
    public static (string Board, string Extension, string Port) Of(string chip) => chip switch
    {
        "pico" => ("pico", ".uf2", "UART0"),
        "esp32c3" => ("esp32c3-supermini", ".elf", "USB"),
        "esp32" => ("esp32-devkitc", ".elf", "UART0"),
        "ch32v003" => ("ch32v003-evt", ".elf", "USART1"),
        "stm8s103" => ("stm8s103-board", ".hex", "UART1"),
        "uno" => ("uno", ".hex", "USART0"),
        _ => throw new ArgumentException($"no chip '{chip}'", nameof(chip)),
    };

    /// <summary>
    /// <paramref name="source"/> compiled against ChipSharp.Hardware and built by chipsharp build --keep for
    /// <paramref name="chip"/>'s board into <paramref name="scratch"/>: the image to run, with the ELF, the .ll and the
    /// TIR beside it.
    /// </summary>
    public static async Task<string> BuildAsync(string source, string name, string chip, string scratch)
    {
        Directory.CreateDirectory(scratch);
        var dll = Path.Combine(scratch, name + ".dll");
        await File.WriteAllBytesAsync(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly], name));
        var output = Path.Combine(scratch, "out-" + name + "-" + chip);
        var (exitCode, _, error) = await ChipSharpCli.RunAsync("build", dll, "-t", Of(chip).Board, "-o", output, "--no-cache", "--keep");
        Assert.True(exitCode == 0, error);
        return Path.Combine(output, name + Of(chip).Extension);
    }

    /// <summary>
    /// The ELF next to <paramref name="image"/>: its symbols, an AVR's data addresses as the CPU has them (the ELF has them
    /// 0x800000 higher).
    /// </summary>
    public static IReadOnlyDictionary<string, uint> Symbols(string image) =>
        ElfFile.Read(Path.ChangeExtension(image, ".elf")).Symbols.ToDictionary(symbol => symbol.Key,
            symbol => image.EndsWith(".hex", StringComparison.Ordinal) && symbol.Value is >= 0x80_0000 and < 0x81_0000
                ? symbol.Value - 0x80_0000 : symbol.Value);

    /// <summary>Runs <paramref name="image"/> on <paramref name="chip"/> for at most <paramref name="milliseconds"/> of simulated time.</summary>
    public static async Task<ChipRun> RunAsync(string chip, string image, int milliseconds)
    {
        if (chip == "uno")
        {
            return await Task.Run(() => Uno(image, milliseconds)).WaitAsync(TimeSpan.FromMinutes(3));
        }

        if (chip == "pico")
        {
            var profile = Path.ChangeExtension(image, ".profile.json");
            var pico = await Rp2040Simulator.RunAsync(image, milliseconds, "--profile", profile);
            return new ChipRun(pico.ExitCode, Encoding.UTF8.GetString(pico.Uart0), pico.Output, null, LowestStack(profile));
        }

        uint start = chip switch
        {
            "esp32c3" => Esp32c3Map.DramStart,
            "esp32" => 0x3FFA_E000,                              // SRAM2, chipsim's ESP32 RAM (EspXtensaMap.Esp32's bank 2)
            "ch32v003" => Ch32v003Map.SramStart,
            _ => 0,                                              // the STM8S103's RAM is at 0
        };

        // from the first stack pointer in the program's stack: before, it is the ROM's (the ESP32's boot), or 0 (a RISC-V's
        // reset); and only those in the RAM (the ESP32's register windows have an a1 of 0 a moment, when the overflow's stop
        // drops them)
        var symbols = Symbols(image);
        var lowest = new LowestStackPointer(symbols.GetValueOrDefault("__chipsharp_stack_bottom"),
            symbols.GetValueOrDefault("__chipsharp_stack_top", uint.MaxValue), start);
        var run = await Task.Run(() => Simulation.Run(SimulationOptions.Parse(chip,
                [image, "--ms", milliseconds.ToString(CultureInfo.InvariantCulture)]), setUp: simulated => simulated.Profiler = lowest))
            .WaitAsync(TimeSpan.FromMinutes(3));
        var ram = run.Chip.Ram;
        return new ChipRun(run.ExitCode, Encoding.UTF8.GetString(run.SerialOf(Of(chip).Port)), run.Output,
            (address, count) => ram.AsSpan((int)(address - start), count).ToArray(), lowest.Lowest);
    }

    /// <summary>
    /// The Uno's ATmega328P at 16 MHz, run as run.mjs's main loop runs it (a breakpoint or a sleep with interrupts off stops
    /// it), and <paramref name="after"/> told of each instruction once it has run, before the clock's events.
    /// </summary>
    public static ChipRun Uno(string hex, int milliseconds, Action<AvrCpu>? after = null)
    {
        var lines = new List<string>();
        var options = new AtmegaOptions { Board = Atmega328pChip.Board, ClockHz = 16_000_000, Image = hex, Milliseconds = milliseconds };
        var image = AtmegaImage.Load(hex, Atmega328pChip.Board.Name);
        var chip = new Atmega328pChip(options, image, lines.Add);
        var cpu = chip.Cpu;
        var end = milliseconds * 16_000L;
        var (exitCode, stopped, lowest) = (0, $"{milliseconds} ms of simulated time have passed", (long)cpu.SP);
        while (cpu.Cycles < end)
        {
            var pc = cpu.Pc;
            if (pc >= image.Program.Length || !image.Loaded[pc])
            {
                (exitCode, stopped) = (3, $"the program ran into flash the image does not fill, at pc {pc * 2}");
                break;
            }

            if (image.Program[pc] == BreakOpcode)
            {
                (exitCode, stopped) = (3, "the program hit a breakpoint");
                break;
            }

            if (image.Program[pc] == SleepOpcode && (cpu.SREG & InterruptsOn) == 0)
            {
                stopped = "the program has finished";
                break;
            }

            AvrInstruction.Execute(cpu);
            lowest = Math.Min(lowest, cpu.SP);
            after?.Invoke(cpu);
            cpu.Tick();
        }

        lines.Add("stopped: " + stopped);
        var data = cpu.Data;
        return new ChipRun(exitCode, Encoding.Latin1.GetString([.. chip.UsartBytes]), string.Join('\n', lines),
            (address, count) => data.AsSpan((int)address, count).ToArray(), lowest);
    }

    /// <summary>The lowest stack pointer a --profile file has.</summary>
    private static long LowestStack(string profile) =>
        JsonDocument.Parse(File.ReadAllText(profile)).RootElement.GetProperty("minStackPointer").GetInt64();

    private const int BreakOpcode = 0x9598;
    private const int SleepOpcode = 0x9588;
    private const int InterruptsOn = 0x80;

    /// <summary>
    /// The stack pointer's lowest value in the RAM (from <paramref name="ram"/>), as a chip tells its instructions, from the
    /// first time it is in the program's stack, <paramref name="bottom"/> to <paramref name="top"/>.
    /// </summary>
    private sealed class LowestStackPointer(uint bottom, uint top, uint ram) : ICycleProfiler
    {
        private bool _started;

        public long Lowest { get; private set; } = long.MaxValue;

        public void Executed(int address, int cycles, int stackPointer)
        {
            _started |= (uint)stackPointer >= bottom && (uint)stackPointer <= top;
            if (_started && (uint)stackPointer >= ram)
            {
                Lowest = Math.Min(Lowest, (uint)stackPointer);
            }
        }
    }
}
