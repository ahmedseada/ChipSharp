// ChipSharp's own code, not avr8js's: a board's bootloader in chipsim (--boot; docs/contributing/chipsim-avr.md, phase
// 3). run.mjs, as avr8js, loads the program at 0 and starts it there, as with BOOTRST unprogrammed and no bootloader; a
// board has its bootloader in the boot section at the top of the flash, BOOTRST programmed, so that a reset starts
// there:
//  - the boot section's size is the high fuse's BOOTSZ: 256, 512, 1024 or 2048 words, from word 0x3F00, 0x3E00, 0x3C00
//    or 0x3800 on both chips (the "Boot Size Configuration" table of the datasheets' chapter "Boot Loader Support -
//    Read-While-Write Self-Programming": ATmega328P, Atmel-7810D; ATmega32U4, Atmel-7766J). The boards' fuses are their
//    boards.txt's: the Uno's high fuse 0xDE (512 bytes, Optiboot), the old Nano's 0xDA (2 KB, ATmegaBOOT), the Pro
//    Micro's 0xD8 (4 KB, Caterina; SparkFun's boards.txt); the default here is the smallest that holds the bootloader's
//    file, which gives those three;
//  - a reset starts at the boot section's first word (BOOTRST), MCUSR telling why (PORF at power-on, EXTRF for the
//    RESET pin, WDRF for the watchdog); every I/O register goes to its reset value; the SRAM, the EEPROM and the flash
//    keep what they hold (Caterina finds its key in the SRAM after the program's watchdog reset). The chip is held in
//    reset for its start-up time first, 14 clock cycles and 65 ms with the three boards' low fuse 0xFF (CKSEL 1111, SUT
//    11: the "Start-up Times for the Low Power Crystal Oscillator Clock Selection" table, "Additional Delay from
//    Reset"), after every reset, power-on too: the receiver is off meanwhile, so what a PC sends at once when it opens
//    an Uno's port is lost, as on the board;
//  - MCUCR's IVCE and IVSEL (the timed write: IVCE, then IVSEL within four cycles) move the interrupt vectors to the
//    boot section (the datasheets' "Moving Interrupts Between Application and Boot Space", in the Interrupts chapter,
//    MCUCR); AvrCpu's VectorBase is the marked block in its interrupt entry;
//  - the watchdog's reset goes on from the boot section, where run.mjs ends the run;
//  - the flash a .hex does not fill is erased (all ones), as on the chip: a bootloader looks at word 0 to know whether
//    a program is there. The chip runs an erased word as one that does nothing, so a program that runs into erased
//    flash goes on through it up to the bootloader, as a board with no program does (run.mjs stops there instead: a
//    --boot run says so once after each reset, and goes on). A page SPM writes is filled flash, so a bootloader that
//    starts the program it wrote is not taken for one.
// Where the run loop meets these, AtmegaChip calls in: the CPU's start, each instruction (SPM, AvrSpm.cs), after each
// Tick (the watchdog's reset), the external reset (--reset and the serial port on TCP, AvrSerialTcp.cs).

using System.Globalization;

namespace ChipSharp.Simulators.Avr;

/// <summary>
/// The boot section of a --boot run: the bootloader's file and its bytes, the section's first word and size in bytes,
/// and the fuse and lock bytes the board is burnt with.
/// </summary>
public sealed record AvrBootSection(string Path, int Bytes, int StartWord, int SizeBytes, AvrFuses Fuses);

/// <summary>
/// A board's bootloader and resets in a --boot run (ChipSharp's own): the boot section (<see cref="Load"/>), the start
/// at it (BOOTRST), IVSEL's moving of the vectors, the reset of every register at a watchdog or external reset, and the
/// once-a-reset line for erased flash.
/// </summary>
public sealed class AvrBoot
{
    /// <summary>MCUSR's data address, on both chips.</summary>
    public const int MCUSR = 0x54;

    /// <summary>MCUCR's data address, on both chips.</summary>
    public const int MCUCR = 0x55;

    /// <summary>MCUSR's power-on reset flag.</summary>
    public const int PORF = 0x01;

    /// <summary>MCUSR's external reset flag.</summary>
    public const int EXTRF = 0x02;

    /// <summary>MCUSR's watchdog reset flag.</summary>
    public const int WDRF = 0x08;

    private const int FlashWords = AtmegaChip.FlashBytes / 2;
    private const int IVCE = 0x01;
    private const int IVSEL = 0x02;
    private const int SMCR = 0x53;
    private const int SREG = 0x5f;
    private const int WDTCSR = 0x60;
    private const int CLKPR = 0x61;
    private const int WDCE = 0x10;
    private const int WDE = 0x08;
    private const int CLKPCE = 0x80;

    // the ATmega32U4's USB controller and PLL (Usb32u4.cs; DS 21.13, 6.11.5): their registers' reset values
    private const int PLLCSR = 0x49;
    private const int PLLFRQ = 0x52;
    private const int UHWCON = 0xd7;
    private const int USBCON = 0xd8;
    private const int USBINT = 0xda;

    private readonly AtmegaBoard _board;
    private readonly AvrCpu _cpu;
    private readonly AvrUsart _usart;
    private readonly AvrUsartFifo _fifo;
    private readonly AvrSpm _spm;
    private readonly Action<string> _print;
    private readonly long _startup;
    private long _ivceAt = long.MinValue;
    private bool _erasedSaid;

    /// <summary>
    /// The bootloader of <paramref name="section"/> on <paramref name="cpu"/>, whose board is <paramref name="board"/>:
    /// MCUCR's hook (IVSEL), and the CPU at the boot section with MCUSR's PORF, as after power-on, held in reset for the
    /// start-up time of the clock at <paramref name="clockHz"/>.
    /// </summary>
    public AvrBoot(AtmegaBoard board, AvrBootSection section, AvrCpu cpu, double clockHz, AvrUsart usart, AvrUsartFifo fifo,
        AvrSpm spm, Action<string> print)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(section);
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(usart);
        ArgumentNullException.ThrowIfNull(fifo);
        ArgumentNullException.ThrowIfNull(spm);
        ArgumentNullException.ThrowIfNull(print);
        _board = board;
        Section = section;
        _cpu = cpu;
        _usart = usart;
        _fifo = fifo;
        _spm = spm;
        _print = print;
        _startup = (long)Math.Round(65e-3 * clockHz) + 14;
        cpu.WriteHooks[MCUCR] = (value, oldValue, _, _) =>
        {
            // IVSEL changes only when written with IVCE 0 within four cycles of IVCE written 1; IVCE written 1 leaves
            // it as it is
            var ivsel = oldValue & IVSEL;
            var ivce = 0;
            if ((value & IVCE) != 0)
            {
                _ivceAt = cpu.Cycles;
                ivce = IVCE;
            }
            else if (cpu.Cycles - _ivceAt <= 4)
            {
                ivsel = value & IVSEL;
                _ivceAt = long.MinValue;
            }

            cpu.Data[MCUCR] = (byte)((value & ~(IVSEL | IVCE)) | ivsel | ivce);
            cpu.VectorBase = ivsel != 0 ? section.StartWord : 0;
            return true;
        };
        Start(PORF);
    }

    /// <summary>The boot section.</summary>
    public AvrBootSection Section { get; }

    /// <summary>The cycle up to which the chip is held in reset after the last reset (its start-up time): it runs no instruction till then.</summary>
    public long HeldUntil { get; private set; }

    /// <summary>
    /// Reads the bootloader's .hex (<paramref name="options"/>' --boot) into <paramref name="program"/> beside the
    /// program already there, its words marked in <paramref name="loaded"/>, every word neither fills erased (0xFFFF), and
    /// works out the boot section (--boot-size, or the smallest that holds the file). Throws <see cref="ImageException"/>
    /// for a file that is not valid and <see cref="UsageException"/> for one that does not fit.
    /// </summary>
    public static AvrBootSection Load(AtmegaBoard board, AtmegaOptions options, ushort[] program, bool[] loaded)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(loaded);
        var path = options.Boot!;
        var boot = AtmegaImage.Load(path, board.Name, erased: true);
        var lowest = Array.IndexOf(boot.Loaded, true);
        int words;
        if (options.BootSize is { } bytes)
        {
            words = bytes / 2;
            if (lowest < FlashWords - words)
            {
                throw new UsageException($"--boot: '{path}' starts at {Hex(lowest)}, below the boot section --boot-size {bytes} " +
                    $"gives (from {Hex(FlashWords - words)}).");
            }
        }
        else
        {
            words = new[] { 256, 512, 1024, 2048 }.FirstOrDefault(size => lowest >= FlashWords - size);
            if (words == 0)
            {
                throw new UsageException($"--boot: '{path}' starts at {Hex(lowest)}, below the largest boot section the " +
                    $"{board.Name} has (4096 bytes, from {Hex(FlashWords - 2048)}): is it a bootloader?");
            }
        }

        var start = FlashWords - words;
        var into = Array.FindIndex(loaded, start, word => word);
        if (into >= 0)
        {
            throw new UsageException($"--boot: '{options.Image}' fills flash at {Hex(into)}, in the boot section (from " +
                $"{Hex(start)}), which holds the bootloader.");
        }

        for (var word = 0; word < program.Length; word++)
        {
            if (boot.Loaded[word])
            {
                program[word] = boot.Program[word];
                loaded[word] = true;
            }
            else if (!loaded[word])
            {
                program[word] = 0xffff;
            }
        }

        // the high fuse: BOOTSZ (11 for 256 words ... 00 for 2048) in bits 2:1, BOOTRST (bit 0) programmed, the rest as
        // the three boards have them (0xD8 with BOOTSZ 00); the lock byte as boards.txt burns it (0x0F, 0x2F), its two
        // unused bits read as 1; the extended fuse as boards.txt burns it
        var bootsz = words switch { 256 => 3, 512 => 2, 1024 => 1, _ => 0 };
        var fuses = new AvrFuses(0xff, (byte)(0xd8 | (bootsz << 1)), board.U4 ? (byte)0xcb : (byte)0xfd,
            board.U4 ? (byte)0xef : (byte)0xcf);
        return new AvrBootSection(path, boot.Bytes, start, words * 2, fuses);
    }

    /// <summary>
    /// An external reset (the RESET pin: the board's button, or DTR when a port opens, through the board's capacitor):
    /// every register to its reset value, the CPU at the boot section, MCUSR's EXTRF. Called from a clock event, as
    /// avr8js's watchdog resets the CPU from one: AvrCpu.Reset drops the clock events, and Tick puts back those after the
    /// one running, so the peripherals' and the devices' events go on, as they do after the watchdog's reset.
    /// </summary>
    public void ExternalReset(string why)
    {
        _print($"reset: {why}; MCUSR EXTRF, the chip starts again at its bootloader ({Hex(Section.StartWord)})");
        ResetRegisters(watchdog: false);
        _cpu.Reset();
        Start(EXTRF);
    }

    /// <summary>
    /// After each Tick: when the watchdog has reset the CPU in it (avr8js's AVRWatchdog: the PC at 0, the stack at the
    /// end, nothing pending, WDRF set), the run goes on from the boot section, every register at its reset value.
    /// <paramref name="pcBefore"/> and <paramref name="wdrfBefore"/> are the PC and WDRF before the Tick.
    /// </summary>
    public void AfterTick(int pcBefore, bool wdrfBefore)
    {
        var data = _cpu.Data;
        if (_cpu.Pc != 0 || (data[MCUSR] & WDRF) == 0 || _cpu.SP != data.Length - 1 || (pcBefore == 0 && wdrfBefore))
        {
            return;
        }

        var key = _board.U4
            ? $", the bootloader's key {Word(0x800)} at 0x0800 and {Word(0xafe)} at 0x0afe (RAMEND - 1)"
            : "";
        _print($"watchdog reset: MCUSR WDRF set{key}; the chip starts again at its bootloader ({Hex(Section.StartWord)})");
        ResetRegisters(watchdog: true);
        Start(0);
    }

    /// <summary>The PC at <paramref name="pc"/>, a word no .hex filled and SPM has not written: said once after each reset.</summary>
    public void Erased(int pc)
    {
        if (!_erasedSaid)
        {
            _erasedSaid = true;
            _print($"the program ran into erased flash at pc {Hex(pc)}: the chip runs on through it (an erased word does " +
                $"nothing), up to the bootloader at {Hex(Section.StartWord)}");
        }
    }

    private void Start(int flag)
    {
        HeldUntil = _cpu.Cycles + _startup;
        _cpu.Pc = Section.StartWord;
        _cpu.Data[MCUSR] |= (byte)flag;
        _erasedSaid = false;
    }

    // Every register a reset sets, as the datasheets' register summaries give their reset values (0 but UCSRnA's UDRE,
    // UCSRnC's 8 data bits, PLLFRQ's 0x04 and USBCON's FRZCLK), written through the peripherals' own hooks where they
    // keep a state of their own, in an order that lets nothing be taken: the interrupt enables first, the pins last
    // (whose changes print, as run.mjs prints a pin's). After the watchdog's reset WDE stays set, as on the chip while
    // WDRF is.
    private void ResetRegisters(bool watchdog)
    {
        var cpu = _cpu;
        var data = cpu.Data;
        void Write(int address, int value)
        {
            if (address != 0)
            {
                cpu.WriteData(address, (byte)value);
            }
        }

        // the interrupt enables
        foreach (var timer in _board.Timers)
        {
            Write(timer.TIMSK, 0);
        }

        var externals = _board.Ports.SelectMany(port => port.Config.ExternalInterrupts).OfType<AvrExternalInterrupt>().ToList();
        Write(externals.FirstOrDefault()?.EIMSK ?? 0, 0);
        foreach (var pinChange in _board.Ports.Select(port => port.Config.PinChange).OfType<AvrPinChangeInterrupt>())
        {
            data[pinChange.PCICR] = 0;
            Write(pinChange.PCMSK, 0);
            data[pinChange.PCIFR] = 0;
        }

        Write(_board.UsartConfig.UCSRB, 0);
        Write(_board.Spi.SPCR, 0);
        Write(_board.Twi.TWCR, 0);
        Write(_board.Adc.ADCSRA, 0);
        Write(_board.Eeprom.EECR, 0);
        _spm.Reset();

        // the timers stopped, their counters and compare registers 0 (a 16-bit one's high byte first, through TEMP)
        foreach (var timer in _board.Timers)
        {
            Write(timer.TCCRA, 0);
            Write(timer.TCCRB, 0);
            Write(timer.TCCRC, 0);
            foreach (var register in new[] { timer.TCNT, timer.OCRA, timer.OCRB, timer.OCRC, timer.ICR })
            {
                if (register != 0)
                {
                    if (timer.Bits == 16)
                    {
                        Write(register + 1, 0);
                    }

                    Write(register, 0);
                }
            }

            data[timer.TIFR] = 0;
        }

        // the external interrupts' sense, and their flags
        foreach (var eicr in externals.Select(external => external.EICR).Distinct())
        {
            Write(eicr, 0);
        }

        if (externals.FirstOrDefault() is { } first)
        {
            data[first.EIFR] = 0;
        }

        // the USART as after a reset (its receive buffer too), the SPI's and the ADC's other registers
        _usart.Reset();
        Write(_board.UsartConfig.UBRRH, 0);
        Write(_board.UsartConfig.UBRRL, 0);
        _fifo.Reset();
        Write(_board.Spi.SPSR, 0);
        data[_board.Adc.ADMUX] = 0;
        data[_board.Adc.ADCSRB] = 0;

        // the watchdog off after an external reset; the clock prescaler 1 (CKDIV8 unprogrammed on these boards)
        if (!watchdog)
        {
            Write(WDTCSR, WDCE | WDE);
            Write(WDTCSR, 0);
        }

        Write(CLKPR, CLKPCE);
        Write(CLKPR, 0);

        // the ATmega32U4's USB controller off and frozen, the PLL off: the host sees the device go
        if (_board.U4)
        {
            Write(USBCON, 0x20);
            Write(UHWCON, 0);
            Write(PLLCSR, 0);
            Write(PLLFRQ, 0x04);
            Write(USBINT, 0);
        }

        // every pin an input with no pull-up, in one change (PORT cleared, then DDR written through the port's hook)
        foreach (var (_, config, _) in _board.Ports)
        {
            data[config.PORT] = 0;
            Write(config.DDR, 0);
        }

        data[MCUCR] = 0;
        cpu.VectorBase = 0;
        _ivceAt = long.MinValue;
        data[SMCR] = 0;
        data[SREG] = 0;
    }

    private string Word(int address) =>
        $"0x{(_cpu.Data[address] | (_cpu.Data[address + 1] << 8)).ToString("x4", CultureInfo.InvariantCulture)}";

    private static string Hex(int word) => $"0x{(word * 2).ToString("x4", CultureInfo.InvariantCulture)}";
}
