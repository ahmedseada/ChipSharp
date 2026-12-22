using System.Globalization;

namespace ChipSharp.Flasher.StLink;

/// <summary>
/// An STM8 reached through the SWIM of an ST-LINK (<see cref="StLinkClient"/>'s SWIM commands): its SWIM made active and
/// given the whole memory, its CPU stopped by its debug module, its memory read and written byte by byte, and at the end
/// the chip reset with its SWIM off, so that it runs. The steps and the registers are ST's: UM0470 (STM8 SWIM communication
/// protocol and debug module, DocID14024 Rev 4: 3.2 the SWIM entry sequence and what follows it, 3.3 the bit formats, 3.6
/// the communication reset, 3.10.1 SWIM_CSR, 4.3 and 4.12.10 the debug module's stall, DM_CSR2) and PM0051 (How to program
/// STM8S and STM8A Flash program memory and data EEPROM, Doc ID 14614 Rev 3: 4.6.1, the first ICP method).
/// </summary>
internal sealed class Stm8Swim
{
    /// <summary>SWIM_CSR, the SWIM's control and status register (UM0470 3.10.1; DS6120's register map: 0x7F80).</summary>
    public const uint SwimCsr = 0x7F80;

    /// <summary>DM_CSR2, the debug module's control and status register 2 (UM0470 4.12.10: 0x7F99).</summary>
    public const uint DmCsr2 = 0x7F99;

    // SWIM_CSR's bits (UM0470 3.10.1)
    public const byte SafeMask = 0x80, NoAccess = 0x40, SwimDm = 0x20, Hs = 0x10, Rst = 0x04, Hsit = 0x02;

    /// <summary>DM_CSR2's STALL (UM0470 4.12.10): set, the CPU is stalled; cleared, it runs.</summary>
    public const byte Stall = 0x08;

    /// <summary>
    /// How long to wait after the chip's reset before the SWIM goes on: 1 ms, in which the chip loads its option bytes
    /// (UM0470 3.2, step 7, "Wait 1 ms for stabilization").
    /// </summary>
    public const int StabilizationMilliseconds = 1;

    /// <summary>How many times SWIM_CSR is read, 1 ms apart, for HSIT (the internal clock trimmed: UM0470 3.3) before going on at the low speed.</summary>
    public const int HsitPolls = 10;

    private readonly StLinkClient _stLink;
    private readonly Action<int> _sleep;

    public Stm8Swim(StLinkClient stLink, Action<int> sleep)
    {
        _stLink = stLink;
        _sleep = sleep;
    }

    /// <summary>What SWIM_CSR holds as this side last wrote it (<see cref="SafeMask"/>, <see cref="SwimDm"/>, <see cref="Hs"/>).</summary>
    public byte Csr { get; private set; }

    /// <summary>True once the SWIM runs at the high speed bit format, on the chip's side and the ST-LINK's.</summary>
    public bool HighSpeed { get; private set; }

    /// <summary>True while the ST-LINK holds the chip's reset pin low (for the cleanup after a failure).</summary>
    public bool ResetHeld { get; private set; }

    /// <summary>True once the chip's SWIM is active with SWIM_DM set: from then on <see cref="Restart"/> can reset it to run.</summary>
    public bool Active { get; private set; }

    /// <summary>
    /// The SWIM made active and the chip stopped, as PM0051 4.6.1 and UM0470 3.2 order it:
    /// <list type="number">
    /// <item>the chip's reset pin held low (the ST-LINK's RST, when it is wired to NRST);</item>
    /// <item>the SWIM entry sequence: the SWIM active (a <see cref="SwimException"/> when no chip answers);</item>
    /// <item>SWIM_CSR written 0xA0 (UM0470 3.2, step 6): SWIM_DM, so that the SWIM reaches the whole memory and its SRST
    /// resets the chip, and SAFE_MASK, which masks the chip's own reset sources (its watchdogs) while it is programmed;</item>
    /// <item>the reset pin let go, and 1 ms for the option bytes to load (step 7);</item>
    /// <item>the SWIM's SRST (PM0051 4.6.1, step 7): the chip resets, and its debug module stalls it at its first instruction
    /// (UM0470 4.3.1), so that a program already running (when the reset pin is not wired) stops; 1 ms again;</item>
    /// <item>SWIM_CSR read back, until its HSIT says the clock is trimmed (UM0470 3.3); SWIM_DM must be set, else what
    /// answered is not an STM8's SWIM; NO_ACCESS must be clear: it is set "if the device is in HALT, WFI or readout
    /// protection mode" (3.10.1), and the chip, just reset and stalled, is in neither of the first two (a
    /// <see cref="Stm8SwimException"/> with <see cref="Stm8SwimException.NoAccess"/>);</item>
    /// <item>a SWIM communication reset (UM0470 3.2, step 9, and 3.6), by which the ST-LINK measures the trimmed clock;</item>
    /// <item>the CPU stalled with DM_CSR2's STALL (UM0470 4.3.3), read back;</item>
    /// <item>with <paramref name="highSpeed"/>, once HSIT is set, the high speed bit format: SWIM_CSR's HS first, then the
    /// ST-LINK's; SWIM_CSR read back at it. When that read fails, a communication reset puts the chip back at the low speed
    /// (UM0470 3.6), and the ST-LINK follows.</item>
    /// </list>
    /// </summary>
    public void Connect(bool highSpeed)
    {
        _stLink.SwimReset(hold: true);
        ResetHeld = true;
        _stLink.SwimActivate();
        Csr = SafeMask | SwimDm;
        WriteByte(SwimCsr, Csr);
        Active = true;
        _stLink.SwimReset(hold: false);
        ResetHeld = false;
        _sleep(StabilizationMilliseconds);
        _stLink.SwimSystemReset();
        _sleep(StabilizationMilliseconds);

        var csr = ReadByte(SwimCsr);
        for (var poll = 1; (csr & Hsit) == 0 && poll < HsitPolls; poll++)
        {
            _sleep(1);
            csr = ReadByte(SwimCsr);
        }

        if ((csr & SwimDm) == 0)
        {
            throw new Stm8SwimException(string.Create(CultureInfo.InvariantCulture,
                $"its SWIM_CSR does not keep SWIM_DM set (it reads {csr})"));
        }

        if ((csr & NoAccess) != 0)
        {
            throw new Stm8SwimException("its SWIM_CSR says the memory may not be accessed (NO_ACCESS)", noAccess: true);
        }

        _stLink.CommunicationReset();
        StallCpu();
        if (highSpeed && (csr & Hsit) != 0)
        {
            Faster();
        }
    }

    /// <summary>
    /// The CPU stalled: DM_CSR2's STALL set (UM0470 4.3.3, "Abort"), and read back; the bit "is kept cleared if the device
    /// is not in SWIM mode" (4.12.10), when it is not set the CPU runs on.
    /// </summary>
    public void StallCpu()
    {
        var csr2 = ReadByte(DmCsr2);
        WriteByte(DmCsr2, (byte)(csr2 | Stall));
        if ((ReadByte(DmCsr2) & Stall) == 0)
        {
            throw new Stm8SwimException("its debug module did not stall the CPU (DM_CSR2's STALL stays cleared)");
        }
    }

    /// <summary>
    /// The chip reset to run its program: SWIM_CSR's RST set, then the SWIM's SRST, which resets the chip and turns its SWIM
    /// off (UM0470 3.10.1, RST: "The SWIM will re-enter OFF mode"); with the SWIM off, the debug module does not stall the
    /// CPU (4.3.5), which runs from its reset vector.
    /// </summary>
    public void Restart()
    {
        WriteByte(SwimCsr, (byte)(Csr | Rst));
        _stLink.SwimSystemReset();
        (Active, HighSpeed) = (false, false);
    }

    public byte ReadByte(uint address)
    {
        Span<byte> value = stackalloc byte[1];
        _stLink.SwimRead(address, value);
        return value[0];
    }

    public void WriteByte(uint address, byte value) => _stLink.SwimWrite(address, [value]);

    public void Read(uint address, Span<byte> data) => _stLink.SwimRead(address, data);

    public void Write(uint address, ReadOnlySpan<byte> data) => _stLink.SwimWrite(address, data);

    /// <summary>
    /// The high speed bit format (UM0470 3.3): HS set in SWIM_CSR (the chip changes when its SWIM is idle), then the
    /// ST-LINK's, then SWIM_CSR read back at it; when that read fails, both sides go back to the low speed.
    /// </summary>
    private void Faster()
    {
        WriteByte(SwimCsr, (byte)(Csr | Hs));
        try
        {
            _stLink.SwimHighSpeed(true);
            if ((ReadByte(SwimCsr) & Hs) != 0)
            {
                Csr |= Hs;
                HighSpeed = true;
                return;
            }
        }
        catch (SwimException)
        {
            // the chip and the ST-LINK do not agree at the high speed: back to the low one below
        }

        _stLink.CommunicationReset();
        _stLink.SwimHighSpeed(false);
    }
}

/// <summary>
/// An STM8 whose SWIM or debug module did not do what the SWIM asked (the message says what); <see cref="NoAccess"/> when
/// its SWIM_CSR's NO_ACCESS says its memory may not be accessed.
/// </summary>
internal sealed class Stm8SwimException(string message, bool noAccess = false) : IOException(message)
{
    public bool NoAccess { get; } = noAccess;
}
