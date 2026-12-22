using System.Globalization;
using System.Reflection;
using System.Text;

using ChipSharp.Simulators.Renode;
using ChipSharp.Simulators.Renode.Core;
using ChipSharp.Simulators.Renode.Core.Structure;
using ChipSharp.Simulators.Renode.Peripherals;
using ChipSharp.Simulators.Renode.Peripherals.Bus;
using ChipSharp.Simulators.Renode.Peripherals.DMA;
using ChipSharp.Simulators.Renode.Peripherals.GPIOPort;
using ChipSharp.Simulators.Renode.Peripherals.I2C;
using ChipSharp.Simulators.Renode.Peripherals.IRQControllers;
using ChipSharp.Simulators.Renode.Peripherals.Miscellaneous;
using ChipSharp.Simulators.Renode.Peripherals.MTD;
using ChipSharp.Simulators.Renode.Peripherals.SPI;
using ChipSharp.Simulators.Renode.Peripherals.Timers;
using ChipSharp.Simulators.Renode.Peripherals.UART;

namespace RenodeDiff;

/// <summary>
/// The model differentials (a steps file that starts with <c>board</c>): the models of a board as Renode's platform and
/// ChipSharp's overlay make them, driven through the bus and their lines, every step and every change of a watched line
/// logged with its time in nanoseconds. <see cref="Script"/> writes the Renode side (renode/recorder.py does the
/// logging there); <see cref="Run"/> is the C# side over the port.
/// </summary>
internal sealed class TraceRun
{
    private readonly StreamWriter _log;
    private readonly HarnessChip _chip = new();
    private readonly Machine _machine;
    private readonly Dictionary<string, object> _models = [];
    private readonly List<object> _order = [];
    private long _runStart;
    private long? _runEnd;

    private TraceRun(string board, StreamWriter log, string renodeFolder, string toolRoot)
    {
        _log = log;
        _machine = new Machine(_chip);
        _machine.ResetRequested += OnMachineReset;
        if (board == "bluepill")
        {
            BluePill();
        }
        else if (board == "blackpill")
        {
            BlackPill();
        }
        else
        {
            throw new InvalidDataException("unknown board " + board);
        }

        Platform.Wire(Platform.Read(MachineFile(toolRoot, board), renodeFolder), _models);
    }

    /// <summary>The platform file of a board: ChipSharp's overlay of tests/scenarios/armv7m, over Renode's own.</summary>
    public static string MachineFile(string toolRoot, string board) =>
        Path.GetFullPath(Path.Combine(toolRoot, "..", "..", "..", "tests", "scenarios", "armv7m", "machines",
            board == "bluepill" ? "bluepill.repl" : "blackpill-f411.repl"));

    /// <summary>The steps' lines, comments and blank lines left out.</summary>
    public static List<string[]> Steps(string file) =>
        File.ReadAllLines(file).Select(l => l.Split('#')[0].Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(l => l.Length > 0).ToList();

    /// <summary>Runs <paramref name="stepsFile"/> on the port, the log in <paramref name="logFile"/>.</summary>
    public static void Run(string stepsFile, string logFile, string renodeFolder, string toolRoot)
    {
        var steps = Steps(stepsFile);
        using var log = new StreamWriter(logFile, false, new UTF8Encoding(false)) { NewLine = "\n" };
        var run = new TraceRun(steps[0][1], log, renodeFolder, toolRoot);
        var watches = steps.Skip(1).TakeWhile(s => s[0] == "watch").SelectMany(s => s.Skip(1)).ToList();
        foreach (var name in watches.Count > 0 ? watches : [.. DefaultWatches[steps[0][1]]])
        {
            run.WatchModel(name);
        }

        foreach (var step in steps.Skip(1).Where(s => s[0] != "watch"))
        {
            run.Step(step);
        }
    }

    /// <summary>The Renode script of <paramref name="stepsFile"/>: Renode writes its log to <paramref name="logFile"/>.</summary>
    public static string Script(string stepsFile, string logFile, string toolRoot)
    {
        var steps = Steps(stepsFile);
        var board = steps[0][1];
        var renodeFiles = Path.Combine(toolRoot, "renode");
        var res = new List<string>();
        if (steps.Any(s => s[0] == "device"))
        {
            res.Add($"include @{Path.Combine(renodeFiles, "TraceDevices.cs")}");
        }

        res.Add($"mach create \"{board}\"");
        res.Add($"machine LoadPlatformDescription @{MachineFile(toolRoot, board)}");
        res.Add("logLevel 3");
        // a WFI loop in the flash: the stack pointer, the reset vector, then WFI; B . (the core sleeps: no interrupt is
        // enabled in the NVIC)
        const uint flash = 0x08000000;
        res.Add($"sysbus WriteDoubleWord 0x{flash:x8} 0x20001000");
        res.Add($"sysbus WriteDoubleWord 0x{flash + 4:x8} 0x{flash + 9:x8}");
        res.Add($"sysbus WriteDoubleWord 0x{flash + 8:x8} 0xE7FDBF30");
        res.Add($"cpu VectorTableOffset 0x{flash:x8}");
        res.Add($"python \"LOGFILE = r'{logFile}'\"");
        res.Add($"include @{Path.Combine(renodeFiles, "recorder.py")}");
        var watches = steps.Skip(1).TakeWhile(s => s[0] == "watch").SelectMany(s => s.Skip(1)).ToList();
        res.Add($"python \"chip_setup('{board}', [{string.Join(", ", watches.Select(w => $"'{w}'"))}])\"");
        res.Add("emulation SetAdvanceImmediately true");
        foreach (var l in steps.Skip(1).Where(s => s[0] != "watch"))
        {
            switch (l[0])
            {
            case "run":
                var ns = long.Parse(l[1], CultureInfo.InvariantCulture);
                // a tenth digit of 5: Renode parses the decimals as a double and truncates, so that 0.001041666 alone
                // would be 1041665 ns
                res.Add($"emulation RunFor \"{ns / 1000000000}.{ns % 1000000000:D9}5\"");
                res.Add("python \"at()\"");
                break;
            case "w" or "ww" or "wb":
                res.Add($"python \"{l[0]}({l[1]}, {l[2]})\"");
                break;
            case "r" or "rw" or "rb":
                res.Add($"python \"{l[0]}({l[1]})\"");
                break;
            case "pin":
                res.Add($"python \"pin('{l[1]}', {l[2]}, {l[3]})\"");
                break;
            case "af":
                res.Add($"python \"af('{l[1]}', {l[2]}, {l[3]}, {l[4]})\"");
                break;
            case "rx":
                res.Add($"python \"rx('{l[1]}', {l[2]})\"");
                break;
            case "reset":
                res.Add($"python \"reset('{l[1]}')\"");
                break;
            case "en":
                res.Add($"python \"en('{l[1]}')\"");
                break;
            case "set":
                res.Add($"python \"setprop('{l[1]}', '{l[2]}', {l[3]})\"");
                break;
            case "device":
                var (address, first) = DeviceArguments(l);
                res.Add(l[2] == "i2c"
                    ? $"machine LoadPlatformDescriptionFromString \"{l[1]}: Miscellaneous.TraceI2C @ {l[3]} 0x{address:x}\""
                    : $"machine LoadPlatformDescriptionFromString \"{l[1]}: Miscellaneous.TraceSPI @ {l[3]}\"");
                res.Add($"python \"device('{l[1]}', '{l[2]}', '{l[3]}', {address}, {first})\"");
                break;
            default:
                throw new InvalidDataException("unknown step " + l[0]);
            }
        }

        res.Add("python \"done()\"");
        res.Add("quit");
        return string.Join("\n", res) + "\n";
    }

    // device NAME i2c PARENT ADDRESS [FIRST] or device NAME spi PARENT [FIRST]
    private static (ulong Address, ulong First) DeviceArguments(string[] l) => l[2] == "i2c"
        ? (Number(l[4]), l.Length > 5 ? Number(l[5]) : 0xA0)
        : (0, l.Length > 4 ? Number(l[4]) : 0x5A);

    // the models a steps file with no watch line watches: phase 1's, as renode/recorder.py's CHIP_DEFAULT
    private static readonly Dictionary<string, string[]> DefaultWatches = new()
    {
        ["bluepill"] = ["usart1", "usart2", "usart3", "exti", "afio", "gpioPortA", "gpioPortB", "gpioPortC", "gpioPortD",
            "gpioPortE", "gpioPortF", "gpioPortG"],
        ["blackpill"] = ["usart1", "usart2", "usart6", "exti", "gpioPortA", "gpioPortB", "gpioPortC", "gpioPortD",
            "gpioPortE", "gpioPortH", "rcc"],
    };

    // what a watch of each kind of model covers, in this order (renode/recorder.py's CHIP_KINDS); null: its numbered lines
    private static readonly Dictionary<Type, object[]?> Kinds = new()
    {
        [typeof(STM32_UART)] = ["IRQ", "DMARequest"],
        [typeof(STM32_Timer)] = ["IRQ", "BreakInterrupt", "UpdateInterrupt", "TriggerInterrupt", "CommutationInterrupt",
            "CaptureCompareInterrupt", 0, 1, 2, 3],
        [typeof(STM32F1_I2C)] = ["EventInterrupt", "ErrorInterrupt", "RxDMARequest", "TxDMARequest"],
        [typeof(STM32F7_I2C)] = ["EventInterrupt", "ErrorInterrupt", "DmaReceive"],
        [typeof(STM32SPI)] = ["IRQ", "DMAReceive", "DMASend"],
        [typeof(STM32F4_RTC)] = ["AlarmIRQ", "WakeupIRQ"],
        [typeof(STM32F4_RCC)] = ["Timer9Reset"],
        [typeof(STM32F4_EXTI)] = null,
        [typeof(STM32F1AFIO)] = null,
        [typeof(STM32F1GPIOPort)] = null,
        [typeof(STM32_GPIOPort)] = null,
        [typeof(STM32DMA)] = null,
        [typeof(STM32G0DMA)] = null,
    };

    private long Now => _chip.Now;

    private void Emit(string text)
    {
        _log.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{Now} {text}"));
        _log.Flush();
    }

    private void Watch(string name, IGPIO line)
    {
        var gpio = (GPIO)line;
        Emit($"s {name} {(gpio.IsSet ? 1 : 0)}");
        gpio.AddStateChangedHook(v => Emit($"g {name} {(v ? 1 : 0)}"));
    }

    private void WatchModel(string name)
    {
        var model = _models[name];
        var kind = Kinds[model.GetType()];
        if (kind is null)
        {
            var connections = ((INumberedGPIOOutput)model).Connections;
            for (var i = 0; i < connections.Count; i++)
            {
                Watch($"{name}.{i}", connections[i]);
            }

            return;
        }

        foreach (var line in kind)
        {
            if (line is int number)
            {
                Watch($"{name}.{number}", ((INumberedGPIOOutput)model).Connections[number]);
            }
            else
            {
                Watch($"{name}.{line}", (IGPIO)model.GetType().GetProperty((string)line)!.GetValue(model)!);
            }
        }

        if (model is STM32_UART uart)
        {
            uart.CharReceived += b => Emit($"tx {name} {b}");
        }
    }

    // Renode's quantum, its default (100 microseconds of virtual time): neither the overlay nor the script sets it
    private const long Quantum = 100000;

    // A model's RequestReset (the IWDG's): Renode resets the machine in its nearest synced state
    // (LocalTimeSource.ExecuteInNearestSyncedState), which inside a RunFor is the next quantum boundary counted from
    // the RunFor's start, or its end, and between RunFor steps (the machine paused) at once (read from Renode 1.17.1:
    // tools/chipsim-diff/renode/steps/models/iwdg_f4.steps)
    private void OnMachineReset()
    {
        if (_runEnd is not long end)
        {
            ResetMachine();
            return;
        }

        var boundary = Math.Min(end, _runStart + (Now - _runStart + Quantum - 1) / Quantum * Quantum);
        if (boundary == Now)
        {
            ResetMachine();
        }
        else
        {
            _chip.Schedule(boundary - Now, ResetMachine);
        }
    }

    // Renode resets every peripheral of the machine and then raises MachineReset (Machine.Reset); here the board's
    // models, in the order they were made
    private void ResetMachine()
    {
        foreach (var model in _order)
        {
            ((IPeripheral)model).Reset();
        }

        Emit("mreset");
    }

    private T Add<T>(string name, T model, ulong address, ulong size) where T : IBusPeripheral
    {
        _models[name] = model;
        _order.Add(model);
        _machine.Bus.Register(model, address, size);
        return model;
    }

    private T Add<T>(string name, T model, ulong address) where T : IBusPeripheral, IKnownSize =>
        Add(name, model, address, (ulong)model.Size);

    // platforms/cpus/stm32f103.repl with ChipSharp's overlay (tests/scenarios/armv7m/machines/bluepill.repl)
    private void BluePill()
    {
        var m = _machine;
        Add("fsmcBank1", new SparseMemory(0x10000000), 0x60000000);
        Add("sram", new SparseMemory(0x10000000), 0x20000000);
        Add("flash", new SparseMemory(0x20000000), 0x00000000);
        Add("usart1", new STM32_UART(m, 72000000), 0x40013800, 0x100);
        Add("usart2", new STM32_UART(m), 0x40004400, 0x100);
        Add("usart3", new STM32_UART(m), 0x40004800, 0x100);
        Add("usart4", new STM32_UART(m), 0x40004C00, 0x100);
        Add("usart5", new STM32_UART(m), 0x40005000, 0x100);
        Add("i2c1", new STM32F1_I2C(m), 0x40005400);
        Add("i2c2", new STM32F1_I2C(m), 0x40005800);
        Add("exti", new STM32F4_EXTI(m, numberOfOutputLines: 19), 0x40010400);
        var inverted = new Dictionary<string, List<List<int>>>
        {
            ["gpioPortA"] = [[7, 1]],
            ["gpioPortB"] = [[13, 1], [14, 1], [15, 1], [0, 1], [1, 1]],
            ["gpioPortE"] = [[8, 1], [10, 1], [12, 1]],
        };
        var names = new[] { "gpioPortA", "gpioPortB", "gpioPortC", "gpioPortD", "gpioPortE", "gpioPortF", "gpioPortG" };
        var ports = new STM32F1GPIOPort[names.Length];
        for (var i = 0; i < names.Length; i++)
        {
            ports[i] = Add(names[i], new STM32F1GPIOPort(m, inverted.GetValueOrDefault(names[i])), 0x40010800 + (ulong)(0x400 * i), 0x400);
        }

        // TIM1 to TIM4 at 72 MHz (the overlay), the rest at the platform's 10 MHz; all 16 bits
        var timers = new (ulong Address, ulong Frequency)[]
        {
            (0x40012c00, 72000000), (0x40000000, 72000000), (0x40000400, 72000000), (0x40000800, 72000000),
            (0x40000C00, 10000000), (0x40001000, 10000000), (0x40001400, 10000000), (0x40013400, 10000000),
            (0x40014c00, 10000000), (0x40015000, 10000000), (0x40015400, 10000000), (0x40001800, 10000000),
            (0x40001C00, 10000000), (0x40002000, 10000000),
        };
        for (var i = 0; i < timers.Length; i++)
        {
            Add($"timer{i + 1}", new STM32_Timer(m, timers[i].Frequency, 0xFFFF), timers[i].Address);
        }

        Add("dma1", new STM32G0DMA(m, numberOfChannels: 7), 0x40020000);
        Add("dma2", new STM32G0DMA(m, numberOfChannels: 5), 0x40020400);
        Add("afio", new STM32F1AFIO(m, ports), 0x40010000);
        foreach (var (address, tag) in BusTag.Stm32F103Rcc)
        {
            Add(tag.Name, tag, address);
        }
    }

    // platforms/cpus/stm32f412.repl over stm32f4.repl, with ChipSharp's overlay (machines/blackpill-f411.repl)
    private void BlackPill()
    {
        var m = _machine;
        Add("fsmcBank1", new SparseMemory(0x10000000), 0x60000000);
        Add("sram", new SparseMemory(0x20000), 0x20000000);
        var flash = Add("flash", new SparseMemory(0x80000), 0x08000000);
        var flashController = Add("flash_controller", new STM32F4_FlashController(m, flash), 0x40023C00);
        Add("flash_controller.optionBytes", new OptionBytes(flashController), 0x1FFFC000, 0x100);
        Add("usart1", new STM32_UART(m, 96000000), 0x40011000, 0x100);
        Add("usart2", new STM32_UART(m), 0x40004400, 0x100);
        Add("usart3", new STM32_UART(m), 0x40004800, 0x100);
        Add("uart4", new STM32_UART(m), 0x40004C00, 0x100);
        Add("uart5", new STM32_UART(m), 0x40005000, 0x100);
        Add("pwr", new STM32_PWR(m), 0x40007000);
        Add("exti", new STM32F4_EXTI(m, numberOfOutputLines: 24), 0x40013C00);
        var all = new[] { "gpioPortA", "gpioPortB", "gpioPortC", "gpioPortD", "gpioPortE", "gpioPortF", "gpioPortG",
            "gpioPortH", "gpioPortI", "gpioPortJ", "gpioPortK" };
        for (var i = 0; i < all.Length; i++)
        {
            var port = all[i] switch
            {
                "gpioPortA" => new STM32_GPIOPort(m, 0xA8000000, 0x0C000000, 0x64000000, 16, [[5, 3], [7, 1, 3]]),
                "gpioPortB" => new STM32_GPIOPort(m, 0x00000280, 0x000000C0, 0x00000100, 16,
                    [[0, 1, 3], [1, 1, 3], [13, 1], [14, 1, 3], [15, 1, 3]]),
                "gpioPortE" => new STM32_GPIOPort(m, numberOfAFs: 16, invertedAFPins: [[8, 1], [10, 1], [12, 1]]),
                "gpioPortH" => new STM32_GPIOPort(m, numberOfAFs: 16, invertedAFPins: [[13, 3], [14, 3], [15, 3]]),
                _ => new STM32_GPIOPort(m, numberOfAFs: 16),
            };
            Add(all[i], port, 0x40020000 + (ulong)(0x400 * i), 0x400);
        }

        Add("rom1", new SparseMemory(0xC000), 0x1FFF0000);
        Add("rom2", new SparseMemory(0x3C00), 0x1FFFC400);
        Add("spi1", new STM32SPI(m, STM32Series.F4), 0x40013000);
        Add("spi2", new STM32SPI(m, STM32Series.F4), 0x40003800);
        Add("spi3", new STM32SPI(m, STM32Series.F4), 0x40003C00);
        Add("i2c1", new STM32F1_I2C(m), 0x40005400);
        Add("i2c2", new STM32F1_I2C(m), 0x40005800);
        Add("i2c3", new STM32F1_I2C(m), 0x40005C00);
        Add("dma1", new STM32DMA(m), 0x40026000);
        Add("dma2", new STM32DMA(m), 0x40026400);
        Add("iwdg", new STM32_IndependentWatchdog(m, 32000, windowOption: false, defaultPrescaler: 0x4), 0x40003000);
        var rtc = Add("rtc", new STM32F4_RTC(m), 0x40002800);
        Add("rcc", new STM32F4_RCC(m, rtc), 0x40023800);
        // TIM1 to TIM5 at 96 MHz (the overlay); TIM6, TIM7 and TIM12 to TIM14 at the F412's 50 MHz; TIM8 to TIM11 at
        // the F4's 10 MHz; TIM2 and TIM5 32 bits
        var timers = new (ulong Address, ulong Frequency, uint Limit)[]
        {
            (0x40010000, 96000000, 0xFFFF), (0x40000000, 96000000, 0xFFFFFFFF), (0x40000400, 96000000, 0xFFFF),
            (0x40000800, 96000000, 0xFFFF), (0x40000C00, 96000000, 0xFFFFFFFF), (0x40001000, 50000000, 0xFFFF),
            (0x40001400, 50000000, 0xFFFF), (0x40010400, 10000000, 0xFFFF), (0x40014000, 10000000, 0xFFFF),
            (0x40014400, 10000000, 0xFFFF), (0x40014800, 10000000, 0xFFFF), (0x40001800, 50000000, 0xFFFF),
            (0x40001C00, 50000000, 0xFFFF), (0x40002000, 50000000, 0xFFFF),
        };
        for (var i = 0; i < timers.Length; i++)
        {
            Add($"timer{i + 1}", new STM32_Timer(m, timers[i].Frequency, timers[i].Limit), timers[i].Address);
        }

        Add("usart6", new STM32_UART(m), 0x40011400, 0x400);
        Add("spi5i2s5", new STM32SPI(m, STM32Series.F4), 0x40015000);
        Add("i2cfmp1", new STM32F7_I2C(m), 0x40006000);
        Add("syscfg", new SparseMemory(0x400), 0x40013800);
    }

    private static ulong Number(string text) => text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
        ? ulong.Parse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
        : ulong.Parse(text, CultureInfo.InvariantCulture);

    private void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            Emit($"err {e.GetType().Name}");
        }
    }

    private void Read(string kind, int digits, ulong address, Func<ulong, ulong> read)
    {
        ulong? value = null;
        Try(() => value = read(address));
        if (value is { } v)
        {
            Emit(string.Create(CultureInfo.InvariantCulture, $"{kind} 0x{address:x8} 0x{v.ToString("x" + digits, CultureInfo.InvariantCulture)}"));
        }
    }

    private void Step(string[] step)
    {
        var bus = _machine.Bus;
        switch (step[0])
        {
        case "run":
        {
            var ns = long.Parse(step[1], CultureInfo.InvariantCulture);
            (_runStart, _runEnd) = (Now, Now + ns);
            _chip.AdvanceBy(ns);
            _runEnd = null;
            Emit("at");
            break;
        }
        case "w":
        {
            var (address, value) = (Number(step[1]), (uint)Number(step[2]));
            Emit($"w 0x{address:x8} 0x{value:x8}");
            Try(() => bus.WriteDoubleWord(address, value));
            break;
        }
        case "ww":
        {
            var (address, value) = (Number(step[1]), (ushort)Number(step[2]));
            Emit($"ww 0x{address:x8} 0x{value:x4}");
            Try(() => bus.WriteWord(address, value));
            break;
        }
        case "wb":
        {
            var (address, value) = (Number(step[1]), (byte)Number(step[2]));
            Emit($"wb 0x{address:x8} 0x{value:x2}");
            Try(() => bus.WriteByte(address, value));
            break;
        }
        case "r":
            Read("r", 8, Number(step[1]), a => bus.ReadDoubleWord(a));
            break;
        case "rw":
            Read("rw", 4, Number(step[1]), a => bus.ReadWord(a));
            break;
        case "rb":
            Read("rb", 2, Number(step[1]), a => bus.ReadByte(a));
            break;
        case "pin":
            Emit($"pin {step[1]} {step[2]} {step[3]}");
            Try(() => ((IGPIOReceiver)_models[step[1]]).OnGPIO(int.Parse(step[2], CultureInfo.InvariantCulture), step[3] != "0"));
            break;
        case "af":
            Emit($"af {step[1]} {step[2]} {step[3]} {step[4]}");
            ((ILocalGPIOReceiver)_models[step[1]]).GetLocalReceiver(int.Parse(step[2], CultureInfo.InvariantCulture))
                .OnGPIO(int.Parse(step[3], CultureInfo.InvariantCulture), step[4] != "0");
            break;
        case "rx":
            Emit($"rx {step[1]} {step[2]}");
            ((IUART)_models[step[1]]).WriteChar((byte)Number(step[2]));
            break;
        case "reset":
            Emit($"reset {step[1]}");
            Try(() => ((IPeripheral)_models[step[1]]).Reset());
            break;
        case "en":
            Emit($"en {step[1]} {(_machine.Bus.IsPeripheralEnabled((IPeripheral)_models[step[1]]) ? 1 : 0)}");
            break;
        case "set":
        {
            Emit($"set {step[1]} {step[2]} {step[3]}");
            var model = _models[step[1]];
            var property = model.GetType().GetProperty(step[2], BindingFlags.Public | BindingFlags.Instance)!;
            var value = Number(step[3]);
            property.SetValue(model, property.PropertyType == typeof(bool)
                ? value != 0
                : Convert.ChangeType(value, property.PropertyType, CultureInfo.InvariantCulture));
            break;
        }
        case "device":
        {
            var (address, first) = DeviceArguments(step);
            var name = step[1];
            if (step[2] == "i2c")
            {
                var device = new TraceI2C { First = (int)first };
                ((IPeripheralContainer<II2CPeripheral, NumberRegistrationPoint<int>>)_models[step[3]])
                    .Register(device, new NumberRegistrationPoint<int>((int)address));
                device.Traced += t => Emit($"dev {name} {t}");
            }
            else
            {
                var device = new TraceSPI { First = (int)first };
                ((IPeripheralContainer<ISPIPeripheral, NullRegistrationPoint>)_models[step[3]])
                    .Register(device, NullRegistrationPoint.Instance);
                device.Traced += t => Emit($"dev {name} {t}");
            }

            Emit($"device {name} {step[2]} {step[3]} {address} {first}");
            break;
        }
        default:
            throw new InvalidDataException("unknown step " + step[0]);
        }
    }

    // The flash controller's option bytes, the second region of its BusMultiRegistration ("optionBytes", at
    // 0x1FFFC000): its region methods, with the controller's AllowedTranslations, as Renode's bus serves a region
    [AllowedTranslations(AllowedTranslation.ByteToDoubleWord | AllowedTranslation.WordToDoubleWord)]
    private sealed class OptionBytes(STM32F4_FlashController controller) : IDoubleWordPeripheral
    {
        public uint ReadDoubleWord(long offset) => controller.ReadDoubleWordFromOptionBytes(offset);

        public void WriteDoubleWord(long offset, uint value) => controller.WriteDoubleWordToOptionBytes(offset, value);

        public void Reset()
        {
        }
    }
}
