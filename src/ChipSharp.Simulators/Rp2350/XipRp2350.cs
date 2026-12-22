// Ported to C# from c1570/rp2350js src/peripherals/xip_rp2350.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954
// (the commit tools/rp2350-sim/setup.mjs pins), changed: C# names and types (see peripheral.ts's port for the values; the
// Uint8Arrays byte[]s; the parser's state ints, as the C build's int32s); the legacy RPXIP block (which nothing
// constructs) and transferState (the save state) are not ported. Hooks for tools/rp2350-sim's psram.mjs, which wraps
// the QMI: psramByte can be replaced (ReplacedPsramByte, which spiByte calls in its place, as JavaScript's this.psramByte
// finds the instance's own), and psramByte, pushRx and psramFrameByte, private in the TypeScript, are public (the
// wrapper reads and sets psramFrameByte, calls pushRx and the class's psramByte); its readUint32 and writeUint32 are
// replaced through BasePeripheral's hooks. Nothing else.
//
// The MIT License (MIT)
//
// Copyright (c) 2021-2025 Uri Shaked
// Copyright (c) 2023-2026 github.com/c1570
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in
// all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
// THE SOFTWARE.

namespace ChipSharp.Simulators.Rp2350;

/// <summary>
/// RP2350 QSPI Memory Interface (QMI).
/// Reference: RP2350 datasheet §12.14.
/// Models the direct-mode CSR/TX/RX FIFOs as always-empty/never-busy
/// so the bootrom's polling loops complete. The memory-mapped XIP
/// window (0x10000000+) is handled by the chip's flash array directly.
/// </summary>
public sealed class RPXIPQMI(IRPChip rpchip, string name) : BasePeripheral<IRPChip>(rpchip, name)
{
    private const uint QMI_DIRECT_CSR = 0x00;
    private const uint QMI_DIRECT_TX = 0x04;
    private const uint QMI_DIRECT_RX = 0x08;

    private const int DIRECT_CSR_RESET = 0x01800000;
    private const int DIRECT_CSR_BUSY = 1 << 1;
    private const int DIRECT_CSR_TXEMPTY = 1 << 11;
    private const int DIRECT_CSR_TXFULL = 1 << 10;
    private const int DIRECT_CSR_RXEMPTY = 1 << 16;
    private const int DIRECT_CSR_RXFULL = 1 << 17;
    private const int DIRECT_CSR_EN = 1 << 0;

    // Numeric rather than `number | null` / a string union, so the parser state is a plain
    // int32 in the C build and can go through SaveStateStream.
    private const int QMI_NO_COMMAND = -1;

    /// <summary>APS6404L JEDEC-style ID: KGD (known good die) 0x5D, EID density code 0x52 = 8MiB.</summary>
    private const int PSRAM_MFID = 0x0d; // AP Memory
    private const int PSRAM_KGD = 0x5d;
    private const int PSRAM_EID = 0x52;

    private const int QMI_CSR_RW_MASK = unchecked((int)(
        0xc0000000 | // RXDELAY
        0x3fc00000 | // CLKDIV
        0x80 | // AUTO_CS1N
        0x40 | // AUTO_CS0N
        0x08 | // ASSERT_CS1N
        0x04 | // ASSERT_CS0N
        0x01)); // EN

    private enum QmiReadKind
    {
        None,
        Status,
        ReadId,
    }

    private int _directCsr = DIRECT_CSR_RESET;
    private bool _directCsrEn;

    // --- Minimal SPI flash model for direct mode ---
    // Tracks chip-select and interprets each CS-framed byte stream as one SPI
    // transaction (WREN/WRDI/RDSR/SECTOR_ERASE/PAGE_PROGRAM/READ). Transfers
    // complete synchronously, so BUSY is never set. This is what makes the
    // bootrom's flash_range_erase/program actually program chip.flash instead
    // of silently doing nothing.
    private bool _csActive;

    private int _cmd = QMI_NO_COMMAND;
    private readonly byte[] _addrBytes = new byte[3];
    private int _addrBytesCount;
    private int _addr;
    private readonly byte[] _progBytes = new byte[256];
    private int _progBytesCount;
    private QmiReadKind _readKind = QmiReadKind.None;
    private int _rdidIdx;
    private int _readAddr;
    private int _dummySkip;
    private bool _wel;
    private readonly byte[] _rxFifo = new byte[32];
    private int _rxFifoHead;
    private int _rxFifoCount;

    // --- APS6404L-style PSRAM model (CS1, direct mode) ---
    // Only the ID read and the mode/reset commands the SDK-style init code
    // uses are modelled; array accesses go through the XIP window instead.
    private int _psramCmd;

    /// <summary>A frame is the span in which CS1 stays asserted; the PSRAM resets its command
    /// parser when CS1 deasserts. With ASSERT_CS1N that is assert edge to deassert
    /// edge. With AUTO_CS1N hardware drops CS when the TX FIFO drains, modelled as
    /// the CPU observing the drained FIFO (a DIRECT_CSR read), so a run of pushes
    /// is one frame.</summary>
    private bool _psramFrameOpen;

    private bool _cs1WasExplicit;

    /// <summary>Wired by RP2350 after construction; reads the SS pad override that the
    /// bootrom bitbangs for chip-select (cts2c: no dynamic peripheral lookup).</summary>
    public RPIOQSPI? IoQspi { get; set; }

    /// <summary>The byte of the current PSRAM frame (rp2350js's private psramFrameByte; psram.mjs reads and sets it).</summary>
    public int PsramFrameByte { get; set; }

    /// <summary>
    /// The harness's replacement of psramByte (psram.mjs wraps it: its PSRAM answers in place of the QMI's ID model):
    /// spiByte calls it in place of <see cref="PsramByte"/>, which a replacement calls for the class's own. Not
    /// rp2350js's: a hook.
    /// </summary>
    public Action<int, bool>? ReplacedPsramByte { get; set; }

    /// <summary>Chip-select is asserted via QMI ASSERT_CS0N or the IO_QSPI SS output
    /// override (OUTOVER=LOW), which is how the bootrom bitbangs CS.</summary>
    private bool CsNow()
    {
        if ((_directCsr & 0x04) != 0)
        {
            return true;
        }

        return IoQspi is not null && ((IoQspi.ReadReg(0x1c) >> 12) & 0x3) == 0x2;
    }

    private void SyncCs()
    {
        var cs = CsNow();
        if (cs && !_csActive)
        {
            BeginTransaction();
        }
        else if (!cs && _csActive)
        {
            EndTransaction();
        }
    }

    public override uint ReadUint32(uint offset)
    {
        if (offset == QMI_DIRECT_CSR)
        {
            // (kept from rp2350js: a transfer takes no time, so BUSY never reads set and the TX FIFO always empty; the
            // silicon's take SCK cycles)
            // BUSY is never set (we complete transfers synchronously); TX FIFO is
            // always empty (we consume pushes immediately). RX status is live.
            // Seeing the TX FIFO drained is what makes AUTO_CS1N drop chip-select.
            if (!Cs1Explicit())
            {
                _psramFrameOpen = false;
            }

            var rxEmpty = _rxFifoCount == 0;
            return unchecked((uint)(
                (_directCsr & QMI_CSR_RW_MASK) |
                (_directCsrEn ? DIRECT_CSR_EN : 0) |
                DIRECT_CSR_TXEMPTY |
                (rxEmpty ? DIRECT_CSR_RXEMPTY : 0) |
                ((_rxFifoCount & 0x7) << 18)));
        }

        if (offset == QMI_DIRECT_RX)
        {
            // RX FIFO pop; empty reads return 0 (undefined on real h/w).
            if (_rxFifoCount > 0)
            {
                var value = _rxFifo[_rxFifoHead];
                _rxFifoHead = (_rxFifoHead + 1) & 31;
                _rxFifoCount--;
                return value;
            }

            return 0;
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        if (offset == QMI_DIRECT_CSR)
        {
            _directCsr = unchecked((int)value) & QMI_CSR_RW_MASK;
            _directCsrEn = (value & DIRECT_CSR_EN) != 0;
            // A PSRAM frame follows the chip-select line: an ASSERT_CS1N edge (either
            // way) or leaving CS1 selection ends it, while a CSR write that keeps CS1
            // asserted (e.g. changing CLKDIV) continues it.
            var @explicit = Cs1Explicit();
            if (@explicit != _cs1WasExplicit || !(@explicit || Cs1Auto()))
            {
                _psramFrameOpen = false;
            }

            _cs1WasExplicit = @explicit;
            SyncCs();
            return;
        }

        if (offset == QMI_DIRECT_TX)
        {
            // DIRECT_TX record: NOPUSH/OE/DWIDTH/IWIDTH/DATA. Widths only affect
            // the pads; for flash contents only the clocked bytes matter.
            var wide = (value & 0x40000) != 0;
            var nopush = (value & 0x100000) != 0;
            var data = (int)(value & 0xffff);
            SpiByte(data & 0xff, nopush);
            if (wide)
            {
                SpiByte((data >> 8) & 0xff, nopush);
            }

            return;
        }

        base.WriteUint32(offset, value);
    }

    private void BeginTransaction()
    {
        // Chip-select assert edge: do NOT reset the parser here. The bootrom
        // clocks command bytes with CS deasserted and asserts CS only for the
        // data clocks that follow, so an assert-edge reset would wipe a just
        // received opcode (e.g. RDSR) before its status clocks arrive.
        _csActive = true;
    }

    // Fetch-decode caches key off flash contents but XIP writes bypass
    // writeUint*, so erase/program must invalidate explicitly or executing
    // newly programmed code runs stale decodes. RP2040's impl is a no-op.
    private void InvalidateFlash(int @base, int len)
    {
        Rpchip.InvalidateFlashDecode((uint)@base, len);
    }

    private void EndTransaction()
    {
        _csActive = false;
        if (_cmd == 0x20 && _addrBytesCount == 3)
        {
            // SECTOR_ERASE (4KiB, address-aligned)
            var @base = _addr & ~0xfff;
            for (var i = @base; i < @base + 0x1000; i++)
            {
                Rpchip.Flash[i] = 0xff;
            }

            InvalidateFlash(@base, 0x1000);
        }
        else if (_cmd == 0x02 && _addrBytesCount == 3)
        {
            // PAGE_PROGRAM: NOR flash clears bits only; wraps within the page.
            // (Full 256B pages already applied + invalidated incrementally in
            // spiByte; this covers the partial-page tail at CS deassert.)
            var pageBase = _addr & ~0xff;
            for (var i = 0; i < _progBytesCount; i++)
            {
                var at = pageBase + ((_addr + i) & 0xff);
                Rpchip.Flash[at] &= _progBytes[i];
            }

            InvalidateFlash(pageBase, 0x100);
        }

        _cmd = QMI_NO_COMMAND;
        _readKind = QmiReadKind.None;
    }

    /// <summary>A byte into the RX FIFO, unless it is full (rp2350js's private pushRx; psram.mjs calls it).</summary>
    public void PushRx(int value)
    {
        if (_rxFifoCount < 32)
        {
            _rxFifo[(_rxFifoHead + _rxFifoCount) & 31] = (byte)(value & 0xff);
            _rxFifoCount++;
        }
    }

    private int StatusByte()
    {
        // WIP=0 (synchronous), WEL tracked.
        return _wel ? 0x02 : 0x00;
    }

    /// <summary>CS1 held by ASSERT_CS1N. The flash path is bitbanged by the bootrom, so CS1 is
    /// only recognised from the QMI's own ASSERT_CS1N / AUTO_CS1N bits (and only
    /// when no CS0 bit is set).</summary>
    private bool Cs1Explicit()
    {
        var csr = _directCsr;
        return _directCsrEn && (csr & 0x44) == 0 && (csr & 0x08) != 0;
    }

    /// <summary>CS1 asserted automatically around TX pushes (AUTO_CS1N).</summary>
    private bool Cs1Auto()
    {
        var csr = _directCsr;
        return _directCsrEn && (csr & 0x44) == 0 && (csr & 0x80) != 0 && (csr & 0x08) == 0;
    }

    /// <summary>A byte of a CS1 frame: the PSRAM's ID model (rp2350js's private psramByte; psram.mjs wraps it).</summary>
    public void PsramByte(int value, bool nopush)
    {
        var idx = PsramFrameByte++;
        var reply = 0xff;
        if (idx == 0)
        {
            _psramCmd = value;
        }
        else if (_psramCmd == 0x9f)
        {
            // READ ID: opcode, 3 address bytes, then MFID, KGD, EID.
            if (idx == 4)
            {
                reply = PSRAM_MFID;
            }
            else if (idx == 5)
            {
                reply = PSRAM_KGD;
            }
            else if (idx == 6)
            {
                reply = PSRAM_EID;
            }
        }

        if (!nopush)
        {
            PushRx(reply);
        }
    }

    private void SpiByte(int value, bool nopush)
    {
        SyncCs();
        if (Cs1Explicit() || Cs1Auto())
        {
            if (!_psramFrameOpen)
            {
                PsramFrameByte = 0;
                _psramFrameOpen = true;
            }

            if (ReplacedPsramByte is { } replaced)
            {
                replaced(value, nopush);
            }
            else
            {
                PsramByte(value, nopush);
            }

            return;
        }

        _psramFrameOpen = false;
        // NOTE: bytes are parsed as a continuous stream regardless of
        // chip-select. The bootrom frames groups with CS edges (which reset the
        // parser via begin/endTransaction) but clocks command bytes outside of
        // them; gating on CS would drop every command. RX pushes still follow
        // the hardware rule (one push per non-NOPUSH record) so the bootrom's
        // count-exact drain loops terminate with the right depth.
        if (_cmd == QMI_NO_COMMAND)
        {
            _cmd = value;
            _addrBytesCount = 0;
            _progBytesCount = 0;
            _dummySkip = 0;
            switch (value)
            {
                case 0x06: // WREN
                    _wel = true;
                    _cmd = QMI_NO_COMMAND;
                    break;
                case 0x04: // WRDI
                    _wel = false;
                    _cmd = QMI_NO_COMMAND;
                    break;
                case 0x05: // RDSR
                    _readKind = QmiReadKind.Status;
                    break;
                case 0x9f: // RDID (W25Q128 JEDEC ID: EF 40 18, repeating)
                    _readKind = QmiReadKind.ReadId;
                    _rdidIdx = 0;
                    break;
                case 0x20: // SECTOR_ERASE
                case 0x02: // PAGE_PROGRAM
                case 0x03: // READ
                case 0x0b: // FAST_READ (one dummy byte after address)
                    if (value == 0x0b)
                    {
                        _dummySkip = 1;
                    }

                    _readKind = QmiReadKind.None;
                    break;
                default:
                    // Unknown single-byte opcode (or wire noise): ignore.
                    _cmd = QMI_NO_COMMAND;
                    break;
            }

            if (!nopush)
            {
                // A pushed command byte clocks undefined MISO on h/w; the bootrom's
                // count-exact pumps consume it, so push a dummy to keep depth exact.
                PushRx(0xff);
            }

            return;
        }

        if (_readKind == QmiReadKind.Status)
        {
            if (!nopush)
            {
                PushRx(StatusByte());
            }

            return;
        }

        if (_readKind == QmiReadKind.ReadId)
        {
            // W25Q128 JEDEC ID, repeating. Index advances on every clock (pushed
            // or not) so NOPUSH clocks stay in step, mirroring the READ path.
            var slot = _rdidIdx % 3;
            _rdidIdx++;
            if (!nopush)
            {
                PushRx(slot == 0 ? 0xef : slot == 1 ? 0x40 : 0x18);
            }

            return;
        }

        if (_cmd == 0x03 || _cmd == 0x0b)
        {
            if (_addrBytesCount < 3)
            {
                _addrBytes[_addrBytesCount++] = (byte)value;
                if (_addrBytesCount == 3)
                {
                    _readAddr = (_addrBytes[0] << 16) | (_addrBytes[1] << 8) | _addrBytes[2];
                }
            }
            else if (_dummySkip > 0)
            {
                _dummySkip--;
            }
            else if (!nopush)
            {
                PushRx(Rpchip.Flash[_readAddr]);
                _readAddr = (_readAddr + 1) & 0xffffff;
            }
            else
            {
                _readAddr = (_readAddr + 1) & 0xffffff;
            }

            return;
        }

        if (_cmd == 0x20 || _cmd == 0x02)
        {
            if (_addrBytesCount < 3)
            {
                _addrBytes[_addrBytesCount++] = (byte)value;
                if (_addrBytesCount == 3)
                {
                    _addr = (_addrBytes[0] << 16) | (_addrBytes[1] << 8) | _addrBytes[2];
                    if (_cmd == 0x20)
                    {
                        // SECTOR_ERASE (4KiB, address-aligned)
                        var @base = _addr & ~0xfff;
                        for (var i = @base; i < @base + 0x1000; i++)
                        {
                            Rpchip.Flash[i] = 0xff;
                        }

                        InvalidateFlash(@base, 0x1000);
                        _cmd = QMI_NO_COMMAND;
                    }
                }
            }
            else if (_cmd == 0x02)
            {
                // PAGE_PROGRAM: NOR flash clears bits only; wraps within the page.
                // Applied incrementally so partial pages still stick. The bootrom
                // issues page-sized PROGRAM commands (256B), after which the parser
                // returns to opcode mode for the next command.
                var pageBase = _addr & ~0xff;
                var at = pageBase + ((_addr + _progBytesCount) & 0xff);
                Rpchip.Flash[at] &= (byte)value;
                _progBytes[_progBytesCount++] = (byte)value;
                if (_progBytesCount >= 256)
                {
                    InvalidateFlash(pageBase, 0x100);
                    _cmd = QMI_NO_COMMAND;
                }
            }

            if (!nopush)
            {
                PushRx(0xff);
            }

            return;
        }

        if (!nopush)
        {
            PushRx(0xff);
        }
    }
}
