using System.Buffers.Binary;
using System.Globalization;

namespace ChipSharp.Flasher.WchLink;

/// <summary>
/// The CH32V003's flash, written through its debug module (<see cref="RiscvDebugModule"/>) with the core halted, by its
/// own flash controller, as WCH's CH32V003 Reference Manual (CH32V003RM, chapter 16, Flash memory and user option bytes)
/// describes it: 16 KB from 0x08000000, in pages of 64 bytes, its registers at 0x40022000 (FLASH_KEYR at 4, FLASH_STATR at
/// 12, FLASH_CTLR at 16, FLASH_ADDR at 20, FLASH_MODEKEYR at 36).
/// <list type="bullet">
/// <item>Unlock: FLASH_CTLR's LOCK (bit 7) is cleared by the keys 0x45670123 and 0xCDEF89AB written to FLASH_KEYR, then its
/// FLOCK (bit 15), the lock of the fast modes, by the same keys written to FLASH_MODEKEYR.</item>
/// <item>Fast page erase, 64 bytes: PAGE_ER (bit 17), the page's address in FLASH_ADDR, then PAGE_ER and STRT (bit 6);
/// FLASH_STATR's BSY (bit 0) is set until it is done.</item>
/// <item>Fast programming, 64 bytes: FTPG (bit 16, the manual's PAGE_PG), then FTPG and BUFRST (bit 19) to empty the page
/// buffer; for each of the 16 words, the word written at its address in the page, then FTPG and BUFLOAD (bit 18), BSY
/// waited for; then the page's address in FLASH_ADDR, FTPG and STRT, BSY waited for.</item>
/// <item>After each, FLASH_STATR's WRPRTERR (bit 4) set says the page is write-protected and was not changed.</item>
/// <item>Lock: LOCK and FLOCK set again.</item>
/// </list>
/// The same steps are in WCH's own library for the chip (openwch/ch32v003, EVT/EXAM/SRC/Peripheral/src/ch32v00x_flash.c:
/// FLASH_Unlock_Fast, FLASH_BufReset, FLASH_BufLoad, FLASH_ErasePage_Fast, FLASH_ProgramPage_Fast, FLASH_ROM_WRITE) and in
/// minichlink (ch32v003fun, MIT: minichlink/minichlink.c, InternalUnlockFlash, DefaultErase, DefaultWriteBinaryBlob, whose
/// program buffer loads a word and waits for BSY), from which the registers' use is taken; the code is ChipSharp's own.
/// </summary>
internal sealed class Ch32v003Flash(RiscvDebugModule dm, Action<int> delay)
{
    /// <summary>Where the flash starts, its size and its (fast) page's, in bytes.</summary>
    public const uint Origin = 0x08000000;

    /// <summary>The flash's size, 16 KB.</summary>
    public const int Size = 16 * 1024;

    /// <summary>A page, the fast modes' 64 bytes.</summary>
    public const int PageSize = 64;

    /// <summary>The flash controller's registers.</summary>
    public const uint Keyr = 0x40022004, Statr = 0x4002200c, Ctlr = 0x40022010, Addr = 0x40022014, ModeKeyr = 0x40022024;

    /// <summary>The keys that unlock FLASH_CTLR's LOCK (through FLASH_KEYR) and FLOCK (through FLASH_MODEKEYR).</summary>
    public const uint Key1 = 0x45670123, Key2 = 0xcdef89ab;

    /// <summary>FLASH_CTLR's bits.</summary>
    public const uint Strt = 1u << 6, Lock = 1u << 7, FastLock = 1u << 15, PagePg = 1u << 16, PageEr = 1u << 17,
        BufLoad = 1u << 18, BufRst = 1u << 19;

    /// <summary>FLASH_STATR's bits.</summary>
    public const uint Bsy = 1u << 0, WrPrtErr = 1u << 4, Eop = 1u << 5;

    /// <summary>The core's registers the page-buffer program needs: FLASH_STATR's address (x11), FTPG and BUFLOAD (x12).</summary>
    private const int StatrRegister = 11, LoadRegister = 12;

    /// <summary>
    /// Loads a word into the page buffer: the word from data0, written at the address in data1, the next address back into
    /// data1, then FTPG and BUFLOAD into FLASH_CTLR, and BSY waited for.
    /// </summary>
    public static readonly DebugProgram LoadProgram = new("load a word into the flash's page buffer",
        Rvc.Lw(8, RiscvDebugModule.DataRegister, 0), // x8 = the word (data0)
        Rvc.Lw(9, RiscvDebugModule.DataRegister, 4), // x9 = its address (data1)
        Rvc.Sw(8, 9, 0), // into the page buffer
        Rvc.Addi(9, 4),
        Rvc.Sw(9, RiscvDebugModule.DataRegister, 4), // the next word's address into data1
        Rvc.Sw(LoadRegister, StatrRegister, 4), // FLASH_CTLR = FTPG | BUFLOAD
        Rvc.Lw(8, StatrRegister, 0), // FLASH_STATR
        Rvc.Andi(8, (int)Bsy),
        Rvc.Bnez(8, -4), // until BSY is clear
        Rvc.Ebreak);

    /// <summary>How many times FLASH_STATR is read for BSY before an erase or write is taken as stuck.</summary>
    private const int Polls = 1000;

    /// <summary>Readies the debug module for the flash's programs (<see cref="RiscvDebugModule.Prepare"/>).</summary>
    public void Prepare() => dm.Prepare((StatrRegister, Statr), (LoadRegister, PagePg | BufLoad));

    /// <summary>Unlocks the flash controller and its fast modes, and clears an old WRPRTERR and EOP.</summary>
    public void Unlock()
    {
        var control = dm.Peek(Ctlr);
        if ((control & Lock) != 0)
        {
            dm.Poke(Keyr, Key1);
            dm.Poke(Keyr, Key2);
        }

        if ((control & FastLock) != 0)
        {
            dm.Poke(ModeKeyr, Key1);
            dm.Poke(ModeKeyr, Key2);
        }

        control = dm.Peek(Ctlr);
        dm.Check();
        if ((control & (Lock | FastLock)) != 0)
        {
            throw new WchLinkException(WchLinkFault.FlashLocked, string.Create(CultureInfo.InvariantCulture,
                $"FLASH_CTLR is {control} after the keys"));
        }

        dm.Poke(Statr, WrPrtErr | Eop);
        dm.Check();
    }

    /// <summary>Erases the 64-byte page at <paramref name="address"/> (fast page erase).</summary>
    public void Erase(uint address)
    {
        dm.Poke(Ctlr, PageEr);
        dm.Poke(Addr, address);
        dm.Poke(Ctlr, PageEr | Strt);
        Wait(address);
    }

    /// <summary>Writes the 64 bytes <paramref name="page"/> into the erased page at <paramref name="address"/> (fast programming).</summary>
    public void Write(uint address, ReadOnlySpan<byte> page)
    {
        if (page.Length != PageSize)
        {
            throw new ArgumentException("A page is 64 bytes.", nameof(page));
        }

        Span<uint> words = stackalloc uint[PageSize / 4];
        for (var i = 0; i < words.Length; i++)
        {
            words[i] = BinaryPrimitives.ReadUInt32LittleEndian(page[(4 * i)..]);
        }

        dm.Poke(Ctlr, PagePg);
        dm.Poke(Ctlr, PagePg | BufRst);
        Wait(address);
        dm.Feed(LoadProgram, address, words);
        dm.Check();
        dm.Poke(Addr, address);
        dm.Poke(Ctlr, PagePg | Strt);
        Wait(address);
    }

    /// <summary>Locks the flash controller and its fast modes again (LOCK and FLOCK).</summary>
    public void Relock()
    {
        dm.Poke(Ctlr, Lock | FastLock);
        dm.Check();
    }

    /// <summary>Reads <paramref name="bytes"/>' length of flash from <paramref name="address"/> (a multiple of 4 bytes).</summary>
    public void Read(uint address, Span<byte> bytes)
    {
        var words = new uint[bytes.Length / 4];
        dm.ReadWords(address, words);
        dm.Check();
        for (var i = 0; i < words.Length; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes[(4 * i)..], words[i]);
        }
    }

    /// <summary>
    /// Waits until FLASH_STATR's BSY is clear after an operation on the page at <paramref name="address"/>; throws when it
    /// stays set, or when WRPRTERR says the page is write-protected. The first read follows the write that started the
    /// operation, and each later one gives the word the read before it had the program read, after it too.
    /// </summary>
    private void Wait(uint address)
    {
        for (var poll = 0; ; poll++)
        {
            var status = dm.Peek(Statr);
            if ((status & Bsy) == 0)
            {
                dm.Check();
                if ((status & WrPrtErr) != 0)
                {
                    dm.Poke(Statr, WrPrtErr | Eop);
                    throw new WchLinkException(WchLinkFault.WriteProtected, string.Create(CultureInfo.InvariantCulture,
                        $"FLASH_STATR said WRPRTERR for the page at {address}"));
                }

                return;
            }

            if (poll == Polls)
            {
                // a failed command leaves data0 as it was: say that, rather than a stuck flash
                dm.Check();
                throw new WchLinkException(WchLinkFault.FlashTimeout, string.Create(CultureInfo.InvariantCulture,
                    $"FLASH_STATR still said BSY after {Polls} reads"));
            }

            if (poll >= 10)
            {
                delay(1);
            }
        }
    }
}
