using ChipSharp.Abstractions;
using ChipSharp.Image.Uf2;
using ChipSharp.Simulators.CortexM;
using ChipSharp.Simulators.Renode.Core;
using ChipSharp.Simulators.Renode.Core.USB;
using ChipSharp.Simulators.Renode.Peripherals;
using ChipSharp.Simulators.Renode.Peripherals.Bus;
using ChipSharp.Simulators.Renode.Peripherals.IRQControllers;
using ChipSharp.Simulators.Renode.Peripherals.UART;
using ChipSharp.Simulators.Renode.Time;
using ILogger = ChipSharp.Simulators.Rp2040.ILogger;

namespace ChipSharp.Simulators.Stm32;

/// <summary>
/// An STM32 chip as ChipSharp's Renode machines run it (tests/ChipSharp.Tests/Renode, the runs of tests/scenarios/armv7m):
/// the shared Cortex-M core with an ARMv7-M profile on Renode's NVIC, and Renode's models, ported
/// (src/ChipSharp.Simulators/Renode), on Renode's system bus, placed and wired by the chip as Renode's platform and
/// ChipSharp's overlay place and wire them (docs/contributing/chipsim-arm.md). This base is what both chips share; a chip
/// builds its platform in its constructor, in the platform file's order: its memories (<see cref="AddMemory"/>), its
/// models (<see cref="Add{T}(string, T, ulong)"/>), the NVIC (<see cref="Nvic"/>, made here) and then the CPU
/// (<see cref="AddCpu"/>), its connections (<see cref="Wire"/>) and its serial ports (<see cref="AddSerialPort"/>);
/// it names the watches of its machine's script (<see cref="AttachWatches"/>). A run then loads a program
/// (<see cref="Load"/>), drives pins and sends bytes between steps of time, as Renode's monitor does between its
/// <c>emulation RunFor</c> commands (<see cref="Drive"/>, <see cref="Send"/>, <see cref="RunFor"/>), and says where the
/// core stopped (<see cref="StoppedIn"/>).
/// <para>
/// The time is Renode's (renode-infrastructure at commit 137582ff0564c25f0bf3ea24870018c87a66f88c, Renode 1.17.1's:
/// BaseCPU.CpuThreadBodyInner and InstructionsToNearestLimit, TranslationCPU.ExecuteInstructions, SyncTime and its pause
/// guard, TimeHandle and the time sources), measured in Renode and the reason this is not SimulatedChip's own loop:
/// </para>
/// <list type="bullet">
/// <item>The core runs at 100 MIPS, 10 ns an instruction whatever the clock (Renode's PerformanceInMips of 100).</item>
/// <item>A <see cref="RunFor"/> is cut into quanta of 100 microseconds (Renode's default quantum), counted from its start;
/// each quantum ends with a sync point (<see cref="USBTimeSources.SyncPoint"/>: the actions Renode runs in a synced
/// state, such as a reset a model asked for), and so does the run.</item>
/// <item>In a quantum the core runs in chunks of instructions: as many as reach the nearest limit of the machine's clock
/// source (the next timer event) without passing it, at least one, at most what is left of the quantum. The time the
/// machine sees (<see cref="Now"/>, what its models and the watches read) moves only at the end of a chunk, by the chunk's
/// instructions, and the clock source's events due by then run there; an instruction's accesses all see the time its
/// chunk started at.</item>
/// <item>A core that sleeps (WFI, WFE, after a branch to itself, Lockup) ends its chunk, and the time then skips to the
/// nearest limit, or the end of the quantum, without instructions.</item>
/// <item>The core runs its instructions in translation blocks (Renode's CPU, tlib, translates them so): a block ends
/// after a branch, taken or not, and the instructions listed at Translate; it never crosses a 1 KB page; it is at most
/// what is left of the chunk; Renode keeps the blocks it made, and a block is the longest kept one at that address that
/// fits in what is left, else a new one. An interrupt is taken only as a block starts, and one taken after the chunk
/// has run instructions ends the chunk first.</item>
/// <item>A read of SysTick's or a timer's counter makes the core report the instructions of the blocks its chunk has
/// finished (Renode's SyncTime, which the NVIC and STM32_Timer call), and the time moves by them.</item>
/// <item>A model that changes a clock entry (a timer enabled, its divider or value written: Renode's
/// RequestReturnOnCurrentCpu) ends the chunk at the end of the running block.</item>
/// <item>A CPU write at a watched address runs the watch with the time the chunk started at, before the write; the
/// chunk ends before the instruction, its instructions reported, and the instruction starts the next chunk, in a block
/// of its own.</item>
/// </list>
/// The blocks, the chunk ends and the reports were measured in Renode 1.17.1 with its block hooks and probe programs
/// (W8's and W9's), not taken from tlib's source.
/// A reset a model asks for (the machine's: the NVIC's SYSRESETREQ, the IWDG) waits for the next sync point, as
/// Renode's Machine.RequestReset waits for the nearest synced state, and resets the models in the order the chip added
/// them, the core among them.
/// </summary>
public abstract class Stm32Chip : SimulatedChip, ICortexMChip
{
    /// <summary>The NVIC's window: the System Control Space, 4 KB from E000E000 (hexadecimal), Renode's <c>nvic @ sysbus 0xE000E000</c>.</summary>
    public const uint NvicAddress = 0xE000E000;

    /// <summary>The time an instruction takes, in nanoseconds: Renode's 100 MIPS.</summary>
    public const long InstructionNanoseconds = 10;

    /// <summary>Renode's quantum, in nanoseconds: 100 microseconds (USBTimeSources.Quantum).</summary>
    public const long QuantumNanoseconds = 100_000;

    // TimeInterval.ToCPUCycles at 100 MIPS: a time from which on the instructions are ulong.MaxValue
    private const ulong NoLimitTicks = ulong.MaxValue / 1000 * 10;

    private readonly Dictionary<string, object> _models = new(StringComparer.Ordinal);
    private readonly List<IPeripheral> _resetOrder = [];
    private readonly List<(uint Start, uint Size, Stm32Memory Memory)> _memoryList = [];
    private readonly ChipClockSource _clock;
    private readonly PriorityQueue<Action, (long Due, long Order)> _alarms = new();
    private readonly SortedDictionary<int, IUART> _uarts = [];
    private readonly Dictionary<int, List<byte>> _sent = [];
    private (uint Start, uint Size, Stm32Memory Memory)[] _memories = [];
    private readonly BlockNvic _coreNvic;
    private CortexM33Core? _core;
    private Stm32Symbols? _symbols;
    private Stm32Watches? _watches;
    private long _alarmOrder;
    private long _reported;
    private int _imageBytes;

    // the core's round and chunk (BaseCPU.CpuThreadBodyInner): the instructions left in the quantum, those the chunk has
    // run, and of those the ones already reported (SyncTime); whether a step runs, and whether a watch cut its chunk
    private long _left;
    private long _chunkDone;
    private long _chunkReported;
    private bool _inStep;
    private bool _cut;

    // the translation block the core is in (Renode's CPU, tlib, checks for interrupts and for a model's request to
    // return only between blocks): where it started, how many instructions it has run; whether a return is requested
    private readonly Dictionary<(uint Pc, uint It), List<int>> _blocks = [];
    private uint _blockStart;
    private int _blockLength;
    private int _blockSize;
    private readonly Dictionary<(uint Pc, uint It), int> _natural = [];
    private long _syncPending;
    private bool _tail;
    private bool _blockCounted;
    private bool _returnRequested;

    /// <summary>
    /// The chip's machine and its NVIC (Renode's, with SysTick at <paramref name="systickFrequency"/> hertz and the
    /// profile's priority bits); the core comes once the memory is in place (<see cref="AddCpu"/>), its vector table at
    /// <paramref name="vectorTable"/> (the run's <c>cpu VectorTableOffset</c>).
    /// </summary>
    protected Stm32Chip(CortexMProfile profile, ulong systickFrequency, uint vectorTable)
    {
        ArgumentNullException.ThrowIfNull(profile);
        Profile = profile;
        VectorTable = vectorTable;
        Machine = new Machine(this);
        _clock = (ChipClockSource)Machine.ClockSource;
        Machine.ResetRequested += () => USBTimeSources.Of(Machine).Master.ExecuteInNearestSyncedState(_ => ResetMachine());
        // a model's request that the running CPU leave its block (Renode's RequestReturnOnCurrentCpu of LimitTimer and
        // ComparingTimer, and Machine.ScheduleAction): honoured during the core's step only, at its block's end
        _clock.ReturnRequested += () => _returnRequested |= _inStep;
        Nvic = new NVIC(Machine, systickFrequency, profile.PriorityMask);
        _coreNvic = new BlockNvic(Nvic);
    }

    /// <summary>The core's profile (<see cref="CortexMProfile.CortexM3"/>, <see cref="CortexMProfile.CortexM4F"/>).</summary>
    public CortexMProfile Profile { get; }

    /// <summary>Where the core's vector table is at the start: the run's <c>cpu VectorTableOffset</c>.</summary>
    public uint VectorTable { get; }

    /// <summary>The machine: its clock source runs on the chip's time, its bus has the chip's models.</summary>
    public Machine Machine { get; }

    /// <summary>The NVIC with SysTick, Renode's; the chip places it on the bus at <see cref="NvicAddress"/>.</summary>
    public NVIC Nvic { get; }

    /// <summary>The core (made by <see cref="AddCpu"/>).</summary>
    public CortexM33Core Core => _core ?? throw new InvalidOperationException("The chip has no CPU yet (AddCpu).");

    /// <summary>The models, by their names in the platform (usart1, gpioPortA, timer2, nvicInput23).</summary>
    public IReadOnlyDictionary<string, object> Models => _models;

    /// <summary>The run's watches, once a program is loaded.</summary>
    public Stm32Watches Watches => _watches ?? throw new InvalidOperationException("No program is loaded yet.");

    /// <summary>The machine's time, in nanoseconds: what the core has reported (Renode's machine ElapsedVirtualTime).</summary>
    public long Now => _reported;

    /// <summary>The serial ports, by ChipSharp's number (0: the console's).</summary>
    public IReadOnlyCollection<int> SerialPortNumbers => _uarts.Keys;

    public override double Nanoseconds => _reported;

    public override double EventNanoseconds => _reported;

    public override IReadOnlyList<GpioPort> Ports => [];

    public override int ImageBytes => _imageBytes;

    public override byte[] Ram => [];

    public override int ProgramCounter => unchecked((int)Core.PC);

    public ILogger Logger { get; } = new SilentLogger();


    protected override bool RunsTickEvents => false;

    // ---- the platform ----

    /// <summary>Places <paramref name="model"/> on the bus at <paramref name="address"/>, <paramref name="size"/> bytes long, named <paramref name="name"/>.</summary>
    protected T Add<T>(string name, T model, ulong address, ulong size) where T : IBusPeripheral
    {
        Machine.Bus.Register(model, address, size);
        return Add(name, model);
    }

    /// <summary>Places <paramref name="model"/> on the bus at <paramref name="address"/>, as long as it says it is.</summary>
    protected T Add<T>(string name, T model, ulong address) where T : IBusPeripheral, IKnownSize =>
        Add(name, model, address, (ulong)model.Size);

    /// <summary>Names a model the bus does not have (a CombinedInput, the USB host terminal), for the connections and the reset.</summary>
    protected T Add<T>(string name, T model) where T : notnull
    {
        _models.Add(name, model);
        if (model is IPeripheral peripheral)
        {
            _resetOrder.Add(peripheral);
        }

        return model;
    }

    /// <summary>A memory of <paramref name="size"/> bytes at <paramref name="address"/> (Renode's Memory.MappedMemory).</summary>
    protected Stm32Memory AddMemory(string name, uint address, uint size)
    {
        var memory = Add(name, new Stm32Memory(size), address);
        _memoryList.Add((address, size, memory));
        _memories = [.. _memoryList];
        return memory;
    }

    /// <summary>
    /// The CPU (Renode's <c>cpu: CPU.CortexM</c>): the shared core with the chip's profile on the NVIC, which must be on
    /// the bus, as the memory its vector table is read from (the core reads it as it is made).
    /// </summary>
    protected void AddCpu(string name)
    {
        if (!_models.ContainsValue(Nvic))
        {
            throw new InvalidOperationException("The NVIC goes on the bus before the CPU.");
        }

        _core = new CortexM33Core(this, name, 0, Profile, _coreNvic);
        Machine.Bus.RegisterCPU(_core);
        Add(name, (IPeripheral)_core);
    }

    /// <summary>Connects the models as <paramref name="platform"/>'s connection lines say (<see cref="Stm32Wiring"/>).</summary>
    protected void Wire(string platform) => Stm32Wiring.Wire(Stm32Wiring.Read(platform), _models);

    /// <summary>Serial port <paramref name="port"/> (ChipSharp's number): what it sends is recorded, and a run's bytes go to it.</summary>
    protected void AddSerialPort(int port, IUART uart)
    {
        ArgumentNullException.ThrowIfNull(uart);
        _uarts.Add(port, uart);
    }

    /// <summary>
    /// Sets up the watches of the chip's machine (its .py file: the GPIO ports and the console's speed register), once
    /// the program is loaded and before it runs, as the run's <c>include</c> of the script.
    /// </summary>
    protected abstract void AttachWatches(Stm32Watches watches);

    // ---- the run ----

    /// <summary>
    /// Loads the ELF file <paramref name="elf"/> (<paramref name="name"/> names it in messages) as <c>sysbus LoadELF</c>
    /// does: each loadable segment's bytes at its physical address, through the bus; its symbols for
    /// <see cref="StoppedIn"/>. Then the core starts from <see cref="VectorTable"/> (<c>cpu VectorTableOffset</c>), the
    /// watches are set up (writing <paramref name="events"/>, or nothing) and the serial ports recorded.
    /// </summary>
    public void Load(byte[] elf, string name, TextWriter? events = null)
    {
        ArgumentNullException.ThrowIfNull(elf);
        ElfFile file;
        try
        {
            file = ElfFile.Parse(elf, name);
        }
        catch (ChipSharpException e)
        {
            throw new ImageException(e.Message);
        }

        if (file.Machine != 40)
        {
            throw new ImageException($"'{name}' is not an ELF file for Arm (e_machine {file.Machine}).");
        }

        foreach (var segment in file.Segments.Where(segment => segment.Data.Length > 0))
        {
            var at = segment.PhysicalAddress;
            if (Memory(at, (uint)segment.Data.Length) is null)
            {
                throw new ImageException(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"'{name}' loads {segment.Data.Length} bytes at {at:X8} (hexadecimal), where the {Name} has no memory."));
            }

            Machine.Bus.WriteBytes(segment.Data, at);
            _imageBytes += segment.Data.Length;
        }

        _symbols = Stm32Symbols.Read(elf);
        Core.InitVectorTableOffset = VectorTable;
        Core.Reset();
        _watches = new Stm32Watches(this, events);
        AttachWatches(_watches);
        foreach (var (port, uart) in _uarts)
        {
            var sent = _sent[port] = [];
            uart.CharReceived += sent.Add;
        }
    }

    /// <summary>Drives pin <paramref name="pin"/> (port times 16 plus bit) from outside, as the run's <c>chipsharp_drive</c>.</summary>
    public void Drive(int pin, bool high)
    {
        if (!Watches.Drive(pin, high))
        {
            throw new ArgumentOutOfRangeException(nameof(pin), pin, $"The {Name}'s watches have no pin {pin}.");
        }
    }

    /// <summary>
    /// Resets the core as the board's reset button does in ChipSharp's Renode runs (RenodeRun's resets): a line
    /// <c>reset 0 cpu</c> in the events, then <c>cpu Reset</c> and <c>cpu VectorTableOffset</c>: the core starts again from
    /// <see cref="VectorTable"/>; the memories keep what they hold, and the models are not reset.
    /// </summary>
    public void ResetCore()
    {
        Watches.Emit("reset 0 cpu");
        Core.InitVectorTableOffset = VectorTable;
        Core.Reset();
    }

    /// <summary>A byte for serial port <paramref name="port"/> to receive, as the run's <c>WriteChar</c>.</summary>
    public void Send(int port, byte value) => _uarts[port].WriteChar(value);

    /// <summary>What serial port <paramref name="port"/> has sent.</summary>
    public byte[] Sent(int port) => _sent.TryGetValue(port, out var bytes) ? [.. bytes] : [];

    /// <summary>Where the core is, as <c>sysbus FindSymbolAt `cpu PC`</c> answers.</summary>
    public string StoppedIn => _symbols?.Find(Core.PC) ?? "";

    /// <summary>
    /// Runs <paramref name="nanoseconds"/> of the machine's time, as Renode's <c>emulation RunFor</c>: quanta of 100
    /// microseconds from now, each ending in a sync point, the last one shorter.
    /// </summary>
    public void RunFor(long nanoseconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(nanoseconds);
        var core = Core;
        Machine.Bus.CurrentCPU = core;
        try
        {
            for (var remaining = nanoseconds; remaining > 0;)
            {
                var quantum = Math.Min(QuantumNanoseconds, remaining);
                RunRound(core, quantum / InstructionNanoseconds);
                remaining -= quantum;
                USBTimeSources.Of(Machine).SyncPoint();
            }
        }
        finally
        {
            Machine.Bus.CurrentCPU = null;
        }
    }

    // BaseCPU.CpuThreadBodyInner over a quantum: chunks up to the clock source's nearest limit (TranslationCPU's
    // ExecuteInstructions, tlib's run of translation blocks); a chunk that leaves the core asleep (tlib's
    // WaitingForInterrupt) reported, then the time skipped to the nearest limit; a chunk a model asked to return from
    // (RequestReturn) ends with its translation block
    private void RunRound(CortexM33Core core, long instructions)
    {
        _left = instructions;
        while (_left > 0)
        {
            var budget = Math.Min(InstructionsToNearestLimit(), _left);
            _chunkDone = 0;
            _chunkReported = 0;
            _syncPending = 0;
            _tail = false;
            _returnRequested = false;
            var boundary = true;
            var asleep = false;
            while (_chunkDone < budget)
            {
                var pc = core.PC;
                if (boundary && _chunkDone > 0 && Nvic.IRQ.IsSet)
                {
                    // an interrupt taken as a block starts ends the chunk first (seen in Renode: its handler's
                    // instructions see the time reported up to there)
                    break;
                }

                if (boundary)
                {
                    _blockStart = pc;
                    _blockLength = 0;
                    _blockSize = BlockSize(core, pc, budget - _chunkDone);
                }

                // tlib takes an interrupt only as a block starts
                _coreNvic.Gate.Set(boundary && Nvic.IRQ.IsSet);
                boundary = false;
                var before = core.ExecutedInstructions;
                _inStep = true;
                try
                {
                    core.ExecuteInstruction();
                }
                finally
                {
                    _inStep = false;
                }

                var ran = (long)(core.ExecutedInstructions - before);
                if (_cut)
                {
                    // a watch cut the chunk before this instruction (reported, see Watchpoint): the instruction, run again
                    // in Renode in a block of its own, is the first of the next chunk, whose budget counts from the cut
                    _cut = false;
                    budget = Math.Min(InstructionsToNearestLimit(), _left);
                    _chunkDone = ran;
                    _chunkReported = 0;
                    _syncPending = 0;
                    _tail = false;
                    _blockStart = core.CurrentInstrAddr;
                    _blockLength = 0;
                    _blockSize = BlockSize(core, _blockStart, budget);
                }
                else if (ran == 0)
                {
                    asleep = true;
                    break;
                }
                else
                {
                    _chunkDone += ran;
                }

                if (core.CurrentInstrAddr != pc)
                {
                    // an exception was taken before the instruction: its handler starts a block
                    _blockStart = core.CurrentInstrAddr;
                    _blockLength = 0;
                    _blockSize = BlockSize(core, _blockStart, budget - (_chunkDone - ran));
                }

                _blockLength++;
                if (EndsBlock(core))
                {
                    if (_blockCounted)
                    {
                        _syncPending += _blockLength;
                    }

                    boundary = true;
                    if (_returnRequested)
                    {
                        _returnRequested = false;
                        break;
                    }
                }
            }

            Report(_chunkDone - _chunkReported);
            if (asleep)
            {
                Report(Math.Min(InstructionsToNearestLimit(), _left));
            }
        }
    }

    // Whether the instruction the core has just run ends its translation block: the block's last instruction, or the PC
    // goes elsewhere (an exception, a fault)
    private bool EndsBlock(CortexM33Core core)
    {
        var at = core.CurrentInstrAddr;
        return _blockLength >= _blockSize || core.PC != at + (ReadUint16(at) >= 0xE800 ? 4u : 2u);
    }

    // The instructions of the translation block that starts at pc with left instructions left in the chunk, as Renode's
    // CPU forms and keeps them (seen in Renode's block hooks, not taken from tlib's source): of the blocks made before at
    // that address (in the same IT state and mode) the longest that fits in what is left; else a new one, no longer
    // than what is left, kept for later
    private int BlockSize(CortexM33Core core, uint pc, long left)
    {
        var key = (pc, core.Regs.ItState);
        if (!_natural.TryGetValue(key, out var natural))
        {
            natural = _natural[key] = Translate(pc, 0x7FF);
        }

        // the chunk's tail: a block shorter than its own, cut to what is left; SyncTime then counts only the tail's
        // blocks after its first (see SyncTime)
        var first = natural > left && !_tail;
        _tail |= natural > left;
        if (first)
        {
            _syncPending = 0;
        }

        _blockCounted = !first;
        if (!_blocks.TryGetValue(key, out var sizes))
        {
            sizes = _blocks[key] = [];
        }

        var best = 0;
        foreach (var size in sizes)
        {
            if (size <= left && size > best)
            {
                best = size;
            }
        }

        if (best > 0)
        {
            return best;
        }

        var made = Translate(pc, (int)Math.Min(left, 0x7FF));
        sizes.Add(made);
        return made;
    }

    // A new block from pc: the instructions up to the first that ends a block, the last one before the next 1 KB page, or
    // limit instructions (at most TranslationCPU's DefaultMaximumBlockSize, 2047). A block ends after a branch, taken or
    // not (B, BL, BLX, BX, TBB, TBH, CBZ, CBNZ, a load or POP or MOV or ADD to the PC, conditional or not); SVC, BKPT,
    // UDF; WFI, WFE, YIELD, CPS, MSR, DSB, DMB and ISB
    private int Translate(uint pc, int limit)
    {
        var count = 0;
        var at = pc;
        while (true)
        {
            var op = (ushort)ReadUint16(at);
            var wide = op >= 0xE800;
            count++;
            if (EndsBlock(op, wide ? (ushort)ReadUint16(at + 2) : (ushort)0, wide))
            {
                return count;
            }

            at += wide ? 4u : 2u;
            if (count >= limit || (at >> 10) != (pc >> 10))
            {
                return count;
            }
        }
    }

    private static bool EndsBlock(ushort op, ushort op2, bool wide)
    {
        if (!wide)
        {
            return (op & 0xF000) == 0xD000 // B<cond>, UDF, SVC
                || (op & 0xF800) == 0xE000 // B
                || (op & 0xFF00) == 0x4700 // BX, BLX
                || (op & 0xF500) == 0xB100 // CBZ, CBNZ
                || (op & 0xFF00) == 0xBD00 // POP with the PC
                || (op & 0xFF00) == 0xBE00 // BKPT
                || (op & 0xFFE8) == 0xB660 // CPS
                || op is 0xBF10 or 0xBF20 or 0xBF30 // YIELD, WFE, WFI
                || (op & 0xFF87) == 0x4687 // MOV PC, Rm
                || (op & 0xFF87) == 0x4487; // ADD PC, Rm
        }

        if ((op & 0xF800) == 0xF000 && (op2 & 0x8000) != 0)
        {
            if ((op2 & 0x5000) != 0 || (op & 0x0380) != 0x0380)
            {
                return true; // B.W, BL, BLX, B<cond>.W
            }

            return (op & 0xFFE0) == 0xF380 // MSR
                || ((op & 0xFFF0) == 0xF3A0 && (op2 & 0xFF) is 1 or 2 or 3) // YIELD.W, WFE.W, WFI.W
                || ((op & 0xFFF0) == 0xF3B0 && (op2 & 0xF0) is 0x40 or 0x50 or 0x60) // DSB, DMB, ISB
                || (op & 0xFFF0) == 0xF7F0; // UDF.W
        }

        return ((op & 0xFE50) == 0xE810 && (op2 & 0x8000) != 0) // LDM, POP.W with the PC
            || ((op & 0xFF70) == 0xF850 && (op2 & 0xF000) == 0xF000) // LDR.W to the PC
            || ((op & 0xFFF0) == 0xE8D0 && (op2 & 0xFFE0) == 0xF000); // TBB, TBH
    }

    // BaseCPU.InstructionsToNearestLimit at 100 MIPS: the instructions that reach the nearest limit without passing it,
    // at least one
    private long InstructionsToNearestLimit()
    {
        var ticks = _clock.NearestLimitIn.Ticks;
        if (ticks >= NoLimitTicks)
        {
            return long.MaxValue;
        }

        var instructions = ticks * 100 / 1000;
        return instructions == 0 ? 1 : (long)Math.Min(instructions, long.MaxValue);
    }

    // BaseCPU.ReportProgress: the machine's time moves by the instructions, and the clock source with it (its events due)
    private void Report(long instructions)
    {
        if (instructions <= 0)
        {
            return;
        }

        _left -= instructions;
        _reported += instructions * InstructionNanoseconds;
        _clock.Synchronize();
        while (_alarms.TryPeek(out _, out var key) && key.Due <= _reported)
        {
            _alarms.Dequeue()();
        }
    }

    /// <summary>
    /// Renode's CPU's SyncTime, which the NVIC calls before it reads SysTick's counter and STM32_Timer before it reads a
    /// counter: the instructions of the translation blocks the chunk has finished are reported (Renode counts a block's
    /// instructions as it ends: not those of the block running now). Kept from Renode (seen in its block hooks and the
    /// counters it read): once the chunk's tail begins (a block cut short to fit what is left of the chunk), the blocks
    /// finished before and the tail's first block are not counted; they are reported with the chunk's end.
    /// </summary>
    public void SyncTime()
    {
        if (!_inStep)
        {
            return;
        }

        var count = _syncPending;
        _syncPending = 0;
        Report(count);
        _chunkReported += count;
    }

    // TranslationCPU's pause guard (ExecuteWatchpoints) for a CPU write at a watched address: the actions of the watches
    // of the write's width, at the time the chunk started; then the instruction is abandoned and run again, so the chunk's
    // instructions before it are reported now and it starts the next chunk (RunRound)
    private void Watchpoint(uint address, uint value, int width)
    {
        _watches!.Written(address, value, width);

        if (_inStep && !_cut)
        {
            // the CPU leaves its run here: a return a model asked for is done with it
            Report(_chunkDone - _chunkReported);
            _syncPending = 0;
            _returnRequested = false;
            _cut = true;
        }
    }

    // Machine.Reset: every model, in the order the chip added them (the core reads its vector table again, Renode's
    // FirstNotNullSectionAddress: nothing sets it after a reset)
    private void ResetMachine()
    {
        Core.InitVectorTableOffset = (uint)(_symbols?.FirstSectionAddress ?? VectorTable);
        foreach (var model in _resetOrder)
        {
            model.Reset();
        }
    }

    // ---- SimulatedChip ----

    public override void Schedule(double nanoseconds, Action action, bool signal = false) =>
        _alarms.Enqueue(action, (_reported + (long)Math.Ceiling(Math.Max(0, nanoseconds)), _alarmOrder++));

    public override void RunSoon(Action action) => Schedule(0, action);

    public override void Unschedule(Action action)
    {
        // DeviceAlarm's version check makes a cancelled alarm run as nothing
    }

    protected override void Step(long limit) =>
        throw new NotSupportedException($"The {Name} runs in Renode's steps of time: RunFor.");

    // ---- ICortexMChip: the core's memory ----

    public uint ReadUint32(uint address) =>
        Memory(address, 4) is (var memory, var offset) ? memory.ReadDoubleWord(offset) : Machine.Bus.ReadDoubleWord(address);

    public uint ReadUint16(uint address) =>
        Memory(address, 2) is (var memory, var offset) ? memory.ReadWord(offset) : Machine.Bus.ReadWord(address);

    public uint ReadUint8(uint address) =>
        Memory(address, 1) is (var memory, var offset) ? memory.ReadByte(offset) : Machine.Bus.ReadByte(address);

    public void WriteUint32(uint address, uint value)
    {
        if (Memory(address, 4) is (var memory, var offset))
        {
            memory.WriteDoubleWord(offset, value);
            return;
        }

        if (_watches?.IsWatched(address) == true)
        {
            Watchpoint(address, value, 4);
        }

        Machine.Bus.WriteDoubleWord(address, value);
    }

    public void WriteUint16(uint address, uint value)
    {
        if (Memory(address, 2) is (var memory, var offset))
        {
            memory.WriteWord(offset, (ushort)value);
            return;
        }

        if (_watches?.IsWatched(address) == true)
        {
            Watchpoint(address, value, 2);
        }

        Machine.Bus.WriteWord(address, (ushort)value);
    }

    public void WriteUint8(uint address, uint value)
    {
        if (Memory(address, 1) is (var memory, var offset))
        {
            memory.WriteByte(offset, (byte)value);
            return;
        }

        if (_watches?.IsWatched(address) == true)
        {
            Watchpoint(address, value, 1);
        }

        Machine.Bus.WriteByte(address, (byte)value);
    }

    public void OnTrace(int coreNumber, uint pc, string tag)
    {
    }

    public CortexMCoreState CoreState(int coreIndex) =>
        throw new InvalidOperationException("An ARMv7-M core keeps its own exception state, on Renode's NVIC.");

    public bool HasCoprocessor(uint coproc) => false;

    public int ExecuteCoprocessor(CortexM33Core core, uint hw0, uint hw1) => -1;

    // the memory an access of size bytes at address falls in, whole, and its offset there; null for none (the bus then)
    private (Stm32Memory Memory, long Offset)? Memory(uint address, uint size)
    {
        foreach (var (start, length, memory) in _memories)
        {
            var offset = address - start;
            if (offset < length && length - offset >= size)
            {
                return (memory, offset);
            }
        }

        return null;
    }

    // The NVIC as the core sees it: its IRQ line is the chip's gate, which is the NVIC's only as a translation block
    // starts (tlib checks for an interrupt there alone), and an interrupt is entered only while the NVIC's own line is
    // up; the rest is the NVIC's
    private sealed class BlockNvic(NVIC nvic) : INVIC
    {
        public GPIO Gate { get; } = new();

        public GPIO IRQ => Gate;

        public bool MaskedInterruptPresent => nvic.MaskedInterruptPresent;

        public byte BASEPRI_NS
        {
            get => nvic.BASEPRI_NS;
            set => nvic.BASEPRI_NS = value;
        }

        public byte BASEPRI_S
        {
            get => nvic.BASEPRI_S;
            set => nvic.BASEPRI_S = value;
        }

        public int? FindPendingInterrupt() => nvic.FindPendingInterrupt();

        public int? AcknowledgeIRQ() => nvic.IRQ.IsSet ? nvic.AcknowledgeIRQ() : null;

        public bool CompleteIRQ(int number) => nvic.CompleteIRQ(number);

        public void AttachCPU(Renode.Peripherals.CPU.ICortexM cpu) => nvic.AttachCPU(cpu);

        public void SetPendingIRQ(int number) => nvic.SetPendingIRQ(number);

        public NVIC.SynchronousFaultResult SetPendingSynchronousFault(int number) => nvic.SetPendingSynchronousFault(number);

        public uint GetFpccrReadyBits(int originalException, bool secure) => nvic.GetFpccrReadyBits(originalException, secure);

        public void SetLockupState(bool value) => nvic.SetLockupState(value);
    }

    private sealed class SilentLogger : ILogger
    {
        public void Debug(string componentName, string message)
        {
        }

        public void Info(string componentName, string message)
        {
        }

        public void Warn(string componentName, string message)
        {
        }

        public void Error(string componentName, string message)
        {
        }
    }
}
