using System.Globalization;

namespace ChipSharp.Flasher.StLink;

/// <summary>
/// The STM8S's flash controller, driven through the SWIM (<see cref="Stm8Swim"/>) while the CPU is stalled, as PM0051
/// 4.6.1's first ICP method does: the program memory unlocked with its two MASS keys, each block written in standard block
/// programming (erased and written in one go), the end of each block waited for, the memory locked again; and the option
/// bytes that protect it read. Its registers are RM0016's (STM8S series reference manual, DocID14587 Rev 14: 4.5 the
/// protections, 4.6.4 block programming, 4.8 the flash registers), at the STM8S103F3's addresses (its datasheet DS6120
/// Rev 15, the general hardware register map: FLASH_CR1 at 0x505A); the option bytes are the datasheet's section 8.
/// <para>
/// Block programming, not word or byte programming: a block written by the SWIM's WOTF is one ST-LINK command (its 64
/// bytes in address order, as PM0051 4.2 asks: "starting with the very first address of the block"), after which the
/// controller erases and writes the whole block in one cycle of about 6 ms (DS6120 Table 37, tprog), where a word takes
/// as long for 4 bytes. PM0051 says block programming must run from RAM when the CPU does it; over the SWIM it is the CPU
/// that must keep away from the flash, which the debug module's stall does (PM0051 4.2).
/// </para>
/// </summary>
internal sealed class Stm8FlashController
{
    // the flash registers (DS6120's register map; RM0016 4.8.9's offsets from FLASH_CR1)
    public const uint FlashCr2 = 0x505B, FlashNcr2 = 0x505C, FlashIapsr = 0x505F, FlashPukr = 0x5062;

    /// <summary>FLASH_CR2's PRG, standard block programming; FLASH_NCR2 takes its complement, 0xFE (RM0016 4.8.2, 4.8.3; PM0051 4.2).</summary>
    public const byte Prg = 0x01;

    // FLASH_IAPSR's bits (RM0016 4.8.8): EOP and WR_PG_DIS are cleared by reading it; PUL and DUL by writing them 0
    public const byte Dul = 0x08, Eop = 0x04, Pul = 0x02, WrPgDis = 0x01;

    /// <summary>The program memory's MASS keys, written to FLASH_PUKR in this order (RM0016 4.5.2; PM0051 Table 7).</summary>
    public const byte FirstKey = 0x56, SecondKey = 0xAE;

    /// <summary>The option bytes (DS6120 Table 11): OPT0 the read-out protection ROP, OPT1 the user boot code area UBC, NOPT1 its complement.</summary>
    public const uint OptionBytes = 0x4800;

    /// <summary>The value of ROP that turns read-out protection on (DS6120 Table 12; PM0051 3.1).</summary>
    public const byte RopOn = 0xAA;

    /// <summary>
    /// How long a block may take before the controller is given up on, in milliseconds of waits: tprog is 6 ms, at most
    /// 6.6 (DS6120 Table 37).
    /// </summary>
    public const int BlockPatienceMilliseconds = 50;

    /// <summary>
    /// How long to wait after a block's bytes before FLASH_IAPSR is first read: 5 ms of the 6 a block takes (DS6120 Table
    /// 37), the reads that follow being 1 ms apart, so that the SWIM is not kept busy asking.
    /// </summary>
    public const int FirstLookMilliseconds = 5;

    private readonly Stm8Swim _swim;
    private readonly Action<int> _sleep;

    public Stm8FlashController(Stm8Swim swim, Action<int> sleep)
    {
        _swim = swim;
        _sleep = sleep;
    }

    /// <summary>
    /// The option bytes that protect the flash: ROP (OPT0), and UBC with its complement (OPT1, NOPT1). On a read-out
    /// protected chip the SWIM cannot read them (PM0051 Table 8), and what it reads is not them.
    /// </summary>
    public (byte Rop, byte Ubc, byte NotUbc) OptionProtection()
    {
        Span<byte> bytes = stackalloc byte[3];
        _swim.Read(OptionBytes, bytes);
        return (bytes[0], bytes[1], bytes[2]);
    }

    /// <summary>
    /// The program memory unlocked: when FLASH_IAPSR's PUL is not set yet, FLASH_PUKR written the two keys (RM0016 4.5.2);
    /// then PUL must be set ("Before starting programming, the application must verify that PUL bit is effectively set").
    /// </summary>
    public void Unlock()
    {
        if ((_swim.ReadByte(FlashIapsr) & Pul) != 0)
        {
            return;
        }

        _swim.WriteByte(FlashPukr, FirstKey);
        _swim.WriteByte(FlashPukr, SecondKey);
        if ((_swim.ReadByte(FlashIapsr) & Pul) == 0)
        {
            throw new Stm8FlashException(
                "the program memory did not unlock (FLASH_PUKR refused its two keys, and FLASH_IAPSR's PUL stays cleared)");
        }
    }

    /// <summary>
    /// One block written by standard block programming (PM0051 4.2, "Standard block programming"): FLASH_CR2 and FLASH_NCR2
    /// written PRG and its complement, one after the other in one WOTF (RM0016: "FLASH_CR2 and FLASH_NCR2 must be written
    /// consecutively"); the block's bytes in one WOTF from its first address, after which the controller erases and writes
    /// it; after <see cref="FirstLookMilliseconds"/>, FLASH_IAPSR read, one read at a time (reading clears its flags), until
    /// EOP says it is done or WR_PG_DIS that the block is write-protected (the option byte UBC, or read-out protection), for
    /// <see cref="BlockPatienceMilliseconds"/> in all. <paramref name="describe"/> names the block in the messages.
    /// </summary>
    public void WriteBlock(uint address, ReadOnlySpan<byte> block, Func<string> describe)
    {
        _swim.Write(FlashCr2, [Prg, unchecked((byte)~Prg)]);
        _swim.Write(address, block);
        _sleep(FirstLookMilliseconds);
        var waited = FirstLookMilliseconds;
        while (true)
        {
            var status = _swim.ReadByte(FlashIapsr);
            if ((status & WrPgDis) != 0)
            {
                throw new Stm8FlashException($"the flash refused to write {describe()} (FLASH_IAPSR's WR_PG_DIS: a write into a " +
                    "protected page)", refused: true);
            }

            if ((status & Eop) != 0)
            {
                return;
            }

            if (waited >= BlockPatienceMilliseconds)
            {
                throw new Stm8FlashException(string.Create(CultureInfo.InvariantCulture,
                    $"the flash controller did not finish writing {describe()} in {BlockPatienceMilliseconds} ms (a block takes 6)"));
            }

            _sleep(1);
            waited++;
        }
    }

    /// <summary>
    /// The program memory locked again: FLASH_IAPSR written 0, which clears PUL (and DUL, never set here), and read back
    /// (RM0016 4.8.8; PM0051 3.3: "the MASS must be activated again").
    /// </summary>
    public void Lock()
    {
        _swim.WriteByte(FlashIapsr, 0);
        if ((_swim.ReadByte(FlashIapsr) & (Pul | Dul)) != 0)
        {
            throw new Stm8FlashException("the program memory did not lock again (FLASH_IAPSR's PUL stays set)");
        }
    }
}

/// <summary>
/// The STM8's flash controller did not do what was asked (the message says what): <see cref="Refused"/> when it refused to
/// write a block (WR_PG_DIS).
/// </summary>
internal sealed class Stm8FlashException(string message, bool refused = false) : IOException(message)
{
    public bool Refused { get; } = refused;
}
