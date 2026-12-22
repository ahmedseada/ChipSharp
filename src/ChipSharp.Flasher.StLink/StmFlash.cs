using System.Globalization;
using ChipSharp.Abstractions;

namespace ChipSharp.Flasher.StLink;

/// <summary>A unit of the flash that is erased whole: a page (STM32F1) or a sector (STM32F4, H7), in its bank.</summary>
/// <param name="Bank">Its bank, 0 or 1 (an STM32H7's bank 1 or 2); 0 for a chip with one.</param>
/// <param name="Number">Its number in its bank, as the flash controller's SNB field (or page count) takes it.</param>
/// <param name="Address">Its first byte's address.</param>
/// <param name="Size">Its size in bytes.</param>
internal sealed record FlashUnit(int Bank, int Number, uint Address, uint Size)
{
    public uint End => Address + Size;
}

/// <summary>A flash controller's refusal or a step that did not finish: <see cref="Exception.Message"/> says what, as part of a sentence.</summary>
internal sealed class FlashException(string message) : IOException(message);

/// <summary>
/// The flash controller of an STM32 family, driven through the debug probe (an ST-LINK, a CMSIS-DAP probe:
/// <see cref="IArmTarget"/>) from the computer (no code runs on the chip): its pages or sectors (<see cref="Layout"/>),
/// its read-out protection, the unlock, erase, program and lock sequences of its reference manual, the watchdogs frozen
/// while the core is stopped. A write while the flash is busy stalls the chip's bus (PM0075 2.3.3; RM0433 4.3.9, once
/// its write queue is full), and the probe waits for it; when it gives up waiting (a wait) the block is read back, and
/// what it did not write is written unit by unit.
/// </summary>
internal abstract class StmFlash(IArmTarget target, Action<int> sleep, MemoryRegion region)
{
    /// <summary>The keys that unlock a flash controller (PM0075 2.3.1, RM0383 3.5.1, RM0433 4.5.1).</summary>
    internal const uint Key1 = 0x45670123, Key2 = 0xCDEF89AB;

    /// <summary>The chip, through the probe.</summary>
    protected IArmTarget Target { get; } = target;

    /// <summary>The flash, as the target gives it.</summary>
    public MemoryRegion Region { get; } = region;

    /// <summary>What an erased unit is called: "page" or "sector".</summary>
    public abstract string UnitName { get; }

    /// <summary>The bytes a write is made of, its address and length multiples of it: 2 (F1), 4 (F4), 32 (H7's flash word).</summary>
    public abstract int WriteUnit { get; }

    /// <summary>True when a write unit that is all 0xFF is left out, the flash erased there already (the H7's flash words, each written once).</summary>
    public virtual bool SkipsErased => false;

    /// <summary>The most bytes written in one go, before the controller's status is checked.</summary>
    protected abstract int BlockSize { get; }

    /// <summary>How long the erase of one unit may take, in milliseconds.</summary>
    protected abstract int EraseTimeout { get; }

    /// <summary>Every page or sector of the flash, in address order.</summary>
    public abstract IReadOnlyList<FlashUnit> Layout();

    /// <summary>The read-out protection level: 0 none, 1 (no debugger may read or write the flash), 2 (debug off for good).</summary>
    public abstract int ProtectionLevel();

    /// <summary>Stops the watchdogs while the core is stopped, so that a long erase does not reset the chip under it.</summary>
    public abstract void FreezeWatchdogs();

    /// <summary>Erases <paramref name="unit"/> (the controller unlocked first when it is locked).</summary>
    public abstract void Erase(FlashUnit unit);

    /// <summary>Locks the flash controller again (every bank it unlocked).</summary>
    public abstract void Lock();

    /// <summary>Writes <paramref name="block"/> (at most <see cref="BlockSize"/>, in one bank) at <paramref name="address"/>, waits until it is written, and checks the controller's flags.</summary>
    protected abstract void WriteBlock(uint address, ReadOnlySpan<byte> block);

    /// <summary>After a block the probe gave up on: waits until the controller is idle (and, on an H7, writes out a flash word left half full).</summary>
    protected abstract void Settle(uint address);

    /// <summary>The flash controller for <paramref name="family"/> (<paramref name="device"/> the chip found, for an STM32F1's page size).</summary>
    public static StmFlash For(StmFamily family, IArmTarget target, Action<int> sleep, MemoryRegion region, StmDevice? device) =>
        family switch
        {
            StmFamily.Stm32F1 => new Stm32F1Flash(target, sleep, region,
                device is { PageSize: > 0 } known ? known.PageSize : region.Size <= 128 * 1024 ? 1024 : 2048),
            StmFamily.Stm32F4 => new Stm32F4Flash(target, sleep, region),
            _ => new Stm32H7Flash(target, sleep, region),
        };

    /// <summary>
    /// Writes <paramref name="data"/> (a multiple of <see cref="WriteUnit"/>) at <paramref name="address"/> (one too), into
    /// erased flash, block by block. A block the probe reports a wait for is read back after the controller settles: each
    /// unit it holds already is left, each still erased is written alone, and one that holds anything else is an error.
    /// </summary>
    public void Write(uint address, ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        for (var offset = 0; offset < data.Length; offset += BlockSize)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var at = address + (uint)offset;
            var block = data.Slice(offset, Math.Min(BlockSize, data.Length - offset));
            try
            {
                WriteBlock(at, block);
            }
            catch (Exception e) when (Target.Failure(e) == ArmFailure.Wait)
            {
                Recover(at, block);
            }
        }
    }

    /// <summary>"byte 1024 of the flash": where an address is, counted from the flash's start.</summary>
    public string Where(uint address) => string.Create(CultureInfo.InvariantCulture, $"byte {address - Region.Origin} of the flash");

    /// <summary>"sector 5 (128 KB from byte 131072 of the flash)".</summary>
    public string Describe(FlashUnit unit) => string.Create(CultureInfo.InvariantCulture,
        $"{UnitName} {unit.Number}{(unit.Bank > 0 ? " of bank 2" : "")} ({Size(unit.Size)} from {Where(unit.Address)})");

    /// <summary>"1 KB", "128 KB", "100 bytes".</summary>
    internal static string Size(uint bytes) => bytes % 1024 == 0
        ? string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024} KB")
        : string.Create(CultureInfo.InvariantCulture, $"{bytes} bytes");

    /// <summary>Unlocks a controller whose control register <paramref name="control"/> is locked (<paramref name="lockBit"/> set), with the keys written to <paramref name="keys"/>; a key written to an unlocked one would lock it until the next reset (RM0433 4.9.4).</summary>
    protected void Unlock(uint control, uint keys, uint lockBit)
    {
        if ((Target.ReadWord(control) & lockBit) == 0)
        {
            return;
        }

        Target.WriteWord(keys, Key1);
        Target.WriteWord(keys, Key2);
        if ((Target.ReadWord(control) & lockBit) != 0)
        {
            throw new FlashException("its flash controller stayed locked after its keys were written (a wrong key locks it until " +
                "the chip is reset)");
        }
    }

    /// <summary>Waits until <paramref name="status"/> has none of <paramref name="busy"/>'s bits, at most <paramref name="timeout"/> ms, reading it every <paramref name="poll"/> ms; returns the status read last.</summary>
    protected uint WaitIdle(uint status, uint busy, int timeout, int poll, string what)
    {
        for (var waited = 0; ; waited += Math.Max(poll, 1))
        {
            var value = Target.ReadWord(status);
            if ((value & busy) == 0)
            {
                return value;
            }

            if (waited >= timeout)
            {
                throw new FlashException(string.Create(CultureInfo.InvariantCulture,
                    $"{what} did not finish within {timeout} ms (the flash controller stayed busy)"));
            }

            sleep(poll);
        }
    }

    private void Recover(uint address, ReadOnlySpan<byte> block)
    {
        Settle(address);
        var start = address & ~3u;
        var end = (address + (uint)block.Length + 3) & ~3u;
        var read = new byte[end - start];
        Target.Read(start, read);
        var unit = WriteUnit;
        for (var offset = 0; offset < block.Length; offset += unit)
        {
            var wanted = block.Slice(offset, unit);
            var held = read.AsSpan((int)(address - start) + offset, unit);
            if (held.SequenceEqual(wanted))
            {
                continue;
            }

            if (held.IndexOfAnyExcept((byte)0xFF) >= 0)
            {
                throw new FlashException($"a write the chip's bus made the {Target.ProbeName} give up on was cut short at " +
                    $"{Where(address + (uint)offset)}, which holds neither the program's bytes nor erased ones");
            }

            WriteBlock(address + (uint)offset, wanted);
        }
    }
}

/// <summary>
/// The STM32F1's flash controller, the FPEC (ST's PM0075, "STM32F10xxx Flash memory microcontrollers", and RM0008 3.3.3):
/// registers at 0x40022000 (FLASH_KEYR +0x04, FLASH_SR +0x0C, FLASH_CR +0x10, FLASH_AR +0x14, FLASH_OBR +0x1C); pages of
/// 1 KB (2 KB on high and XL density, connectivity line); unlocked with KEY1 then KEY2 (2.3.2); a page erased with PER, its
/// address in FLASH_AR and STRT (2.3.4); written half-word by half-word with PG set (2.3.3: anything but a half-word is
/// a bus error, and a write while BSY stalls the bus until it is done); PGERR (a half-word not erased) and WRPRTERR
/// (write-protected) checked after each step (3.4); LOCK set at the end (3.5). Read-out protection is FLASH_OBR's RDPRT
/// (3.7). Bank 1 only, the first 512 KB (an XL-density part's bank 2 has registers of its own). A GD32F103 is written the
/// same way (OpenOCD's stm32f1x driver takes it for an STM32F1).
/// </summary>
internal sealed class Stm32F1Flash(IArmTarget target, Action<int> sleep, MemoryRegion region, int pageSize)
    : StmFlash(target, sleep, region)
{
    internal const uint Registers = 0x40022000;
    internal const uint Keyr = Registers + 0x04, Sr = Registers + 0x0C, Cr = Registers + 0x10, Ar = Registers + 0x14;
    internal const uint Obr = Registers + 0x1C;
    internal const uint Busy = 1u << 0, ProgrammingError = 1u << 2, WriteProtectionError = 1u << 4, EndOfOperation = 1u << 5;
    internal const uint Program = 1u << 0, PageErase = 1u << 1, Start = 1u << 6, LockBit = 1u << 7;
    internal const uint ReadProtected = 1u << 1;

    /// <summary>DBGMCU_CR (RM0008 31.16.3): DBG_IWDG_STOP (bit 8) and DBG_WWDG_STOP (bit 9) stop the watchdogs while the core is.</summary>
    internal const uint DbgmcuCr = 0xE0042004, WatchdogsStop = (1u << 8) | (1u << 9);

    /// <summary>The most flash bank 1 has (RM0008 3.3.3): an XL-density part's bank 2 is beyond it.</summary>
    internal const uint Bank1 = 512 * 1024;

    private bool _programming;

    public int PageSize { get; } = pageSize;

    public override string UnitName => "page";

    public override int WriteUnit => 2;

    /// <summary>32 half-words on an ST-LINK: one of its 16-bit transfers (<see cref="IArmTarget.MaxWrite16"/>).</summary>
    protected override int BlockSize => Target.MaxWrite16;

    /// <summary>A page erase takes 20 to 40 ms (STM32F103x8 datasheet, DS5319, tERASE); a generous half second.</summary>
    protected override int EraseTimeout => 500;

    public override IReadOnlyList<FlashUnit> Layout()
    {
        var size = (uint)Math.Min(Region.Size, Bank1);
        return [.. Enumerable.Range(0, (int)(size / (uint)PageSize))
            .Select(page => new FlashUnit(0, page, (uint)Region.Origin + (uint)(page * PageSize), (uint)PageSize))];
    }

    public override int ProtectionLevel() => (Target.ReadWord(Obr) & ReadProtected) != 0 ? 1 : 0;

    public override void FreezeWatchdogs() => Target.WriteWord(DbgmcuCr, Target.ReadWord(DbgmcuCr) | WatchdogsStop);

    public override void Erase(FlashUnit unit)
    {
        Ready();
        Target.WriteWord(Cr, PageErase);
        Target.WriteWord(Ar, unit.Address);
        Target.WriteWord(Cr, PageErase | Start);
        var status = WaitIdle(Sr, Busy, EraseTimeout, 2, $"The erase of {Describe(unit)}");
        Target.WriteWord(Cr, 0);
        Check(status, $"the erase of {Describe(unit)}");
    }

    public override void Lock()
    {
        Target.WriteWord(Cr, LockBit);
        _programming = false;
    }

    protected override void WriteBlock(uint address, ReadOnlySpan<byte> block)
    {
        if (!_programming)
        {
            Ready();
            Target.WriteWord(Cr, Program);
            _programming = true;
        }

        Target.Write16(address, block);
        Check(WaitIdle(Sr, Busy, 100, 0, $"The write at {Where(address)}"), $"the write at {Where(address)}");
    }

    protected override void Settle(uint address) => WaitIdle(Sr, Busy, 100, 0, $"The write at {Where(address)}");

    /// <summary>Unlocked, idle, and the flags of an earlier operation cleared (they clear when written with 1).</summary>
    private void Ready()
    {
        Unlock(Cr, Keyr, LockBit);
        WaitIdle(Sr, Busy, EraseTimeout, 2, "The operation the flash controller was busy with");
        Target.WriteWord(Sr, EndOfOperation | ProgrammingError | WriteProtectionError);
    }

    private void Check(uint status, string what)
    {
        if ((status & WriteProtectionError) != 0)
        {
            throw new FlashException($"{what} was refused: that part of the flash is write-protected (the option bytes' " +
                "write protection, WRP); take the protection off with ST's STM32CubeProgrammer (Option bytes, Write " +
                "protection), then flash again");
        }

        if ((status & ProgrammingError) != 0)
        {
            throw new FlashException($"{what} was refused: the flash there was not erased (PGERR)");
        }
    }
}

/// <summary>
/// The STM32F4's flash controller (ST's RM0383, the STM32F411's reference manual, chapter 3): registers at 0x40023C00
/// (FLASH_KEYR +0x04, FLASH_SR +0x0C, FLASH_CR +0x10, FLASH_OPTCR +0x14: 3.8); sectors of 16, 16, 16, 16, 64, then 128 KB
/// (3.3, Table 4: eight on the 512 KB STM32F411xE); unlocked with KEY1 then KEY2 (3.5.1); parallelism x32, PSIZE 10, for a
/// supply of 2.7 to 3.6 V (3.5.2, Table 6); a sector erased with SER, its number in SNB and STRT (3.5.3); written word by
/// word with PG set (3.5.4: a word never crosses a 128-bit row, and matches x32); BSY awaited and PGSERR, PGPERR, PGAERR,
/// WRPERR, OPERR and RDERR checked (3.8.4); LOCK set at the end (3.8.5). Read-out protection is FLASH_OPTCR's RDP byte
/// (3.6.3, 3.8.6: 0xAA level 0, 0xCC level 2, else level 1). The layout is that of every single-bank STM32F4 up to 1 MB.
/// </summary>
internal sealed class Stm32F4Flash(IArmTarget target, Action<int> sleep, MemoryRegion region) : StmFlash(target, sleep, region)
{
    internal const uint Registers = 0x40023C00;
    internal const uint Keyr = Registers + 0x04, Sr = Registers + 0x0C, Cr = Registers + 0x10, Optcr = Registers + 0x14;
    internal const uint EndOfOperation = 1u << 0, OperationError = 1u << 1, WriteProtectionError = 1u << 4;
    internal const uint AlignmentError = 1u << 5, ParallelismError = 1u << 6, SequenceError = 1u << 7, ReadError = 1u << 8;
    internal const uint Busy = 1u << 16;
    internal const uint Errors = OperationError | WriteProtectionError | AlignmentError | ParallelismError | SequenceError | ReadError;
    internal const uint Program = 1u << 0, SectorErase = 1u << 1, Word = 2u << 8, Start = 1u << 16, LockBit = 1u << 31;

    /// <summary>DBGMCU_APB1_FZ (RM0383 23.16.4): DBG_WWDG_STOP (bit 11) and DBG_IWDG_STOP (bit 12).</summary>
    internal const uint DbgmcuApb1Fz = 0xE0042008, WatchdogsStop = (1u << 11) | (1u << 12);

    private bool _programming;

    public override string UnitName => "sector";

    public override int WriteUnit => 4;

    protected override int BlockSize => Target.MaxTransfer;

    /// <summary>A 128 KB sector's erase takes seconds (the datasheet's tERASE128KB, longer the lower the parallelism); a generous 8 s.</summary>
    protected override int EraseTimeout => 8000;

    public override IReadOnlyList<FlashUnit> Layout()
    {
        var units = new List<FlashUnit>();
        var address = (uint)Region.Origin;
        for (var number = 0; address < Region.End && number < 12; number++)
        {
            var size = number < 4 ? 16u * 1024 : number == 4 ? 64u * 1024 : 128u * 1024;
            units.Add(new FlashUnit(0, number, address, size));
            address += size;
        }

        return units;
    }

    public override int ProtectionLevel() => ((Target.ReadWord(Optcr) >> 8) & 0xFF) switch
    {
        0xAA => 0,
        0xCC => 2,
        _ => 1,
    };

    public override void FreezeWatchdogs() => Target.WriteWord(DbgmcuApb1Fz, Target.ReadWord(DbgmcuApb1Fz) | WatchdogsStop);

    public override void Erase(FlashUnit unit)
    {
        Ready();
        var select = SectorErase | ((uint)unit.Number << 3) | Word;
        Target.WriteWord(Cr, select);
        Target.WriteWord(Cr, select | Start);
        var status = WaitIdle(Sr, Busy, EraseTimeout, 20, $"The erase of {Describe(unit)}");
        Check(status, $"the erase of {Describe(unit)}");
    }

    public override void Lock()
    {
        Target.WriteWord(Cr, LockBit);
        _programming = false;
    }

    protected override void WriteBlock(uint address, ReadOnlySpan<byte> block)
    {
        if (!_programming)
        {
            Ready();
            Target.WriteWord(Cr, Program | Word);
            _programming = true;
        }

        Target.Write32(address, block);
        Check(WaitIdle(Sr, Busy, 100, 0, $"The write at {Where(address)}"), $"the write at {Where(address)}");
    }

    protected override void Settle(uint address) => WaitIdle(Sr, Busy, 100, 0, $"The write at {Where(address)}");

    /// <summary>Unlocked, idle (FLASH_CR may not be written while BSY: 3.5.1), and the flags of an earlier operation cleared.</summary>
    private void Ready()
    {
        Unlock(Cr, Keyr, LockBit);
        WaitIdle(Sr, Busy, EraseTimeout, 20, "The operation the flash controller was busy with");
        Target.WriteWord(Sr, EndOfOperation | Errors);
    }

    private static void Check(uint status, string what)
    {
        if ((status & WriteProtectionError) != 0)
        {
            throw new FlashException($"{what} was refused: that part of the flash is write-protected (the option bytes' " +
                "nWRP bits); take the protection off with ST's STM32CubeProgrammer (Option bytes, Write protection), then " +
                "flash again");
        }

        if ((status & Errors) != 0)
        {
            throw new FlashException($"{what} was refused by the flash controller (" + string.Join(", ",
                new[] { (SequenceError, "PGSERR"), (ParallelismError, "PGPERR"), (AlignmentError, "PGAERR"), (OperationError, "OPERR"), (ReadError, "RDERR") }
                    .Where(flag => (status & flag.Item1) != 0).Select(flag => flag.Item2)) + ")");
        }
    }
}

/// <summary>
/// The STM32H742/H743/H750/H753's flash controller (ST's RM0433, chapter 4): registers at 0x52002000, each bank its own
/// (FLASH_KEYR1 +0x04, FLASH_CR1 +0x0C, FLASH_SR1 +0x10, FLASH_CCR1 +0x14; bank 2's at +0x104 to +0x114: 4.9) and
/// FLASH_OPTSR_CUR +0x1C; two banks of eight 128 KB sectors, bank 2 from 0x08100000 (4.3.4, Tables 15 and 16); a bank's
/// FLASH_CR unlocked with KEY1 then KEY2 only when it is locked (4.9.4: a second unlock locks it until the next reset); a
/// sector erased with SER, its number in SNB, then START, and QW awaited (4.3.10); written a flash word (32 bytes, 256 bits
/// and their ECC) at a time with PG set and parallelism x32, QW awaited (4.3.9: a flash word is written once between
/// erases, so the image's are padded with 0xFF, and one all 0xFF is left out); WBNE left set means a flash word half
/// written, which FW writes out; WRPERR, PGSERR, STRBERR, INCERR, OPERR and the read errors checked (4.9.5) and cleared
/// through FLASH_CCR (4.9.6); LOCK set at the end. Read-out protection is FLASH_OPTSR_CUR's RDP byte (4.9.8: 0xAA level 0,
/// 0xCC level 2, else level 1).
/// </summary>
internal sealed class Stm32H7Flash(IArmTarget target, Action<int> sleep, MemoryRegion region) : StmFlash(target, sleep, region)
{
    internal const uint Registers = 0x52002000, OptsrCur = Registers + 0x1C;
    internal const uint LockBit = 1u << 0, Program = 1u << 1, SectorErase = 1u << 2, Word = 2u << 4, ForceWrite = 1u << 6;
    internal const uint Start = 1u << 7;
    internal const uint Busy = 1u << 0, BufferNotEmpty = 1u << 1, Queued = 1u << 2, EndOfProgram = 1u << 16;
    internal const uint WriteProtectionError = 1u << 17, SequenceError = 1u << 18, StrobeError = 1u << 19;
    internal const uint InconsistencyError = 1u << 21, OperationError = 1u << 22;
    internal const uint Errors = 0x07EE0000;

    /// <summary>Bank 2's first address (RM0433 Tables 15 and 16), on every STM32H742/743/753 whatever its size.</summary>
    internal const uint Bank2 = 0x08100000;

    /// <summary>DBGMCU_APB4FZ1 (RM0433 60.5.8), at the core's 0x5C001000: DBG_IWDG1 (bit 18) stops the watchdog while the core is.</summary>
    internal const uint DbgmcuApb4Fz1 = 0x5C001054, WatchdogStop = 1u << 18;

    internal const uint SectorSize = 128 * 1024;

    private readonly bool[] _programming = new bool[2];
    private readonly bool[] _used = new bool[2];

    public override string UnitName => "sector";

    public override int WriteUnit => 32;

    public override bool SkipsErased => true;

    /// <summary>Two flash words, as stlink-org writes an H7 (flash_loader.c): the write queue takes them both.</summary>
    protected override int BlockSize => 64;

    /// <summary>A 128 KB sector's erase takes 1.1 s, 2.2 s at most (as stm32h743_storage.c has it, from the datasheet); a generous 8 s.</summary>
    protected override int EraseTimeout => 8000;

    internal static uint Keyr(int bank) => Registers + 0x04 + 0x100u * (uint)bank;

    internal static uint Cr(int bank) => Registers + 0x0C + 0x100u * (uint)bank;

    internal static uint Sr(int bank) => Registers + 0x10 + 0x100u * (uint)bank;

    internal static uint Ccr(int bank) => Registers + 0x14 + 0x100u * (uint)bank;

    public override IReadOnlyList<FlashUnit> Layout()
    {
        var units = new List<FlashUnit>();
        for (var address = (uint)Region.Origin; address < Region.End; address += SectorSize)
        {
            var bank = address >= Bank2 ? 1 : 0;
            var bankStart = bank == 1 ? Bank2 : (uint)Region.Origin;
            units.Add(new FlashUnit(bank, (int)((address - bankStart) / SectorSize), address, SectorSize));
        }

        return units;
    }

    public override int ProtectionLevel() => ((Target.ReadWord(OptsrCur) >> 8) & 0xFF) switch
    {
        0xAA => 0,
        0xCC => 2,
        _ => 1,
    };

    public override void FreezeWatchdogs() => Target.WriteWord(DbgmcuApb4Fz1, Target.ReadWord(DbgmcuApb4Fz1) | WatchdogStop);

    public override void Erase(FlashUnit unit)
    {
        var bank = unit.Bank;
        Ready(bank);
        var select = SectorErase | Word | ((uint)unit.Number << 8);
        Target.WriteWord(Cr(bank), select);
        Target.WriteWord(Cr(bank), select | Start);
        var status = WaitIdle(Sr(bank), Queued | Busy, EraseTimeout, 20, $"The erase of {Describe(unit)}");
        Target.WriteWord(Cr(bank), 0);
        _programming[bank] = false;
        Check(bank, status, $"the erase of {Describe(unit)}");
    }

    public override void Lock()
    {
        for (var bank = 0; bank < 2; bank++)
        {
            if (_used[bank])
            {
                Target.WriteWord(Cr(bank), LockBit);
                _programming[bank] = false;
            }
        }
    }

    protected override void WriteBlock(uint address, ReadOnlySpan<byte> block)
    {
        var bank = address >= Bank2 ? 1 : 0;
        if (!_programming[bank])
        {
            Ready(bank);
            Target.WriteWord(Cr(bank), Program | Word);
            _programming[bank] = true;
        }

        Target.Write32(address, block);
        var status = WaitIdle(Sr(bank), Queued | Busy, 100, 0, $"The write at {Where(address)}");
        if ((status & BufferNotEmpty) != 0)
        {
            Flush(bank, address);
            throw new FlashException($"the write at {Where(address)} left a flash word half written");
        }

        Check(bank, status, $"the write at {Where(address)}");
    }

    protected override void Settle(uint address)
    {
        var bank = address >= Bank2 ? 1 : 0;
        if ((WaitIdle(Sr(bank), Queued | Busy, 100, 0, $"The write at {Where(address)}") & BufferNotEmpty) != 0)
        {
            Flush(bank, address);
        }
    }

    /// <summary>A flash word left half full written out (FW: its missing bits stay 1), so that the bank does not wait for the rest.</summary>
    private void Flush(int bank, uint address)
    {
        Target.WriteWord(Cr(bank), Target.ReadWord(Cr(bank)) | ForceWrite);
        WaitIdle(Sr(bank), Queued | Busy, 100, 0, $"The write at {Where(address)}");
    }

    /// <summary>The bank's FLASH_CR unlocked, the bank idle and the flags of an earlier operation cleared (4.3.10, step 1).</summary>
    private void Ready(int bank)
    {
        Unlock(Cr(bank), Keyr(bank), LockBit);
        _used[bank] = true;
        WaitIdle(Sr(bank), Queued | Busy, EraseTimeout, 20, "The operation the flash controller was busy with");
        Target.WriteWord(Ccr(bank), EndOfProgram | Errors);
    }

    private void Check(int bank, uint status, string what)
    {
        if ((status & Errors) == 0)
        {
            return;
        }

        Target.WriteWord(Ccr(bank), Errors);
        if ((status & WriteProtectionError) != 0)
        {
            throw new FlashException($"{what} was refused: that part of the flash is write-protected (the option bytes' " +
                "WRPSN bits); take the protection off with ST's STM32CubeProgrammer (Option bytes, Write protection), then " +
                "flash again");
        }

        throw new FlashException($"{what} was refused by the flash controller (" + string.Join(", ",
            new[] { (SequenceError, "PGSERR"), (StrobeError, "STRBERR"), (InconsistencyError, "INCERR"), (OperationError, "OPERR") }
                .Where(flag => (status & flag.Item1) != 0).Select(flag => flag.Item2)
                .DefaultIfEmpty("a read error")) + ")");
    }
}
