// Ported to C# from tools/rp2350-sim/psram.mjs (ChipSharp's own), W6e P5: the PSRAM on the RP2350's QMI chip select 1,
// as a board like the Pimoroni Pico Plus 2 has it (an 8 MB APS6404L, CS1 on GPIO47), checked: run.mjs's --psram and
// --no-psram. Where psram.mjs replaces methods of rp2350js's objects, this uses the port's hooks for them: the QMI's
// readUint32 and writeUint32 (BasePeripheral's ReplacedReadUint32 and ReplacedWriteUint32), its psramByte
// (RPXIPQMI.ReplacedPsramByte, with its PsramFrameByte, PushRx and PsramByte), the chip's six bus methods
// (RP2350.BusAccess) and the peripheral map (RP2350.Peripherals, for XIP_CTRL). The same checks, in the same order, and
// the same messages; an Error it throws is an exception with its message, which stops the run as run.mjs's catch does.
//
// psram.mjs says what it checks and why: rp2350js has the PSRAM already (8 MB at 0x11000000 and its mirrors, and the
// APS6404L's read ID in the QMI's direct mode), but answers whatever the program did to set it up, and models neither
// window 1's registers nor the XIP cache. This adds the PSRAM's mode (SPI or QPI, from the commands of each CS1 frame:
// APS6404L datasheet 8.5), window 1's registers kept from their reset values (RP2350 datasheet 12.14.6, Tables
// 1411-1415) and XIP_CTRL's WRITABLE_M1, a check of every access to the PSRAM's window (the pin, the mode, the formats,
// the APS6404L's timing: its Table 10), the QMI's direct mode (12.14.5) and the XIP cache's dirty lines (4.4.1.1,
// 4.4.1.2, erratum RP2350-E11).

using System.Globalization;
using ChipSharp.Simulators.Devices;
using IPeripheral = ChipSharp.Simulators.Rp2350.IPeripheral;
using RP2350 = ChipSharp.Simulators.Rp2350.RP2350;
using RPXIPQMI = ChipSharp.Simulators.Rp2350.RPXIPQMI;

namespace ChipSharp.Simulators.Rp2;

/// <summary>
/// psram.mjs's QmiPsram: the APS6404L on the QMI's chip select 1 (--psram), or nothing there (--no-psram), checked at each
/// access of its window; the first access that passes prints its settings (and again when they change).
/// </summary>
public sealed class QmiPsram
{
    private const int QMI = 0x400d0;
    private const int XIP_CTRL = 0x400c8;
    private const uint DIRECT_CSR = 0x00;
    private const uint DIRECT_TX = 0x04;
    // M1_TIMING, M1_RFMT, M1_RCMD, M1_WFMT, M1_WCMD at 0x20 to 0x30, and their reset values (datasheet Tables 1411-1415;
    // pico-sdk 2.2.0's qmi.h, xip.h)
    private const int TIMING = 0;
    private const int RFMT = 1;
    private const int RCMD = 2;
    private const int WFMT = 3;
    private const int WCMD = 4;
    private static readonly uint[] M1_RESET = [0x40000004, 0x00001000, 0x0000a003, 0x00001000, 0x0000a002];
    private const uint XIP_CTRL_RESET = 0x00000083;
    private const uint WRITABLE_M1 = 1 << 11;
    private const int CS_PIN = 47;
    private const int FUNCTION_QMI_CS1 = 9;
    private const uint PAD_ISOLATION = 1 << 8;
    private const uint PAD_OUTPUT_DISABLE = 1 << 7;
    private const uint QUAD = 2;
    private const int CACHE_LINES = 2048;
    private const uint QMI_SPACE = 0x2000000; // the QMI's two 16 MB windows, of the cache's 26-bit address space

    /// <summary>psram.mjs's PSRAM_USAGE, run.mjs's usage's part.</summary>
    public const string PSRAM_USAGE = "[--psram | --no-psram]";

    private readonly RP2350 _mcu;
    private readonly bool _present;
    private readonly Action<string> _log;
    private readonly uint[] _m1 = [.. M1_RESET];
    private bool _direct;
    private uint _txWidth;
    private bool _qpi;
    private bool _understood = true; // the current frame's command is one the PSRAM takes in its mode
    private bool _resetEnabled;
    private bool _dirty;
    private readonly byte[] _cleaned = new byte[CACHE_LINES];
    private int _cleanedCount;
    private (uint, uint, uint, bool, double)? _printed;
    private RegisterBlock _xipCtrl = null!;

    /// <summary>
    /// The PSRAM of <paramref name="mcu"/>: an APS6404L answers on CS1 when <paramref name="present"/> (--psram), else
    /// nothing does (--no-psram); <paramref name="log"/> takes a line of the run's output.
    /// </summary>
    public QmiPsram(RP2350 mcu, bool present, Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(mcu);
        ArgumentNullException.ThrowIfNull(log);
        _mcu = mcu;
        _present = present;
        _log = log;
    }

    /// <summary>Puts the PSRAM on the chip: XIP_CTRL, the QMI's window 1 registers and CS1 frames, the XIP space's accesses.</summary>
    public void Install()
    {
        var mcu = _mcu;
        if (mcu.Peripherals.GetValueOrDefault(QMI) is not RPXIPQMI qmi)
        {
            throw new InvalidOperationException("psram.mjs: rp2350js has no QMI model with a PSRAM on CS1 (psramByte) at this commit");
        }

        _xipCtrl = new RegisterBlock(new() { [0] = XIP_CTRL_RESET });
        mcu.Peripherals[XIP_CTRL] = _xipCtrl;

        // window 1's registers kept; DIRECT_CSR's EN and DIRECT_TX's width watched
        qmi.ReplacedReadUint32 = offset => M1Index(offset & 0xfff) is var index and >= 0 ? _m1[index] : qmi.ReadUint32(offset);
        qmi.ReplacedWriteUint32 = (offset, value) =>
        {
            var register = offset & 0xfff;
            if (M1Index(register) is var index and >= 0)
            {
                _m1[index] = unchecked((uint)value);
                return;
            }

            if (register == DIRECT_CSR)
            {
                _direct = (value & 1) != 0;
            }
            else if (register == DIRECT_TX)
            {
                _txWidth = (unchecked((uint)value) >> 16) & 3;
            }

            qmi.WriteUint32(offset, value);
        };

        // each byte of a CS1 frame: its first is the command
        qmi.ReplacedPsramByte = (value, nopush) =>
        {
            if (qmi.PsramFrameByte == 0)
            {
                Command(value);
            }

            if (_present && _understood)
            {
                qmi.PsramByte(value, nopush);
                return;
            }

            qmi.PsramFrameByte++;
            if (!nopush)
            {
                qmi.PushRx(0xff);
            }
        };

        // the XIP space's accesses
        mcu.BusAccess = (address, writes) =>
        {
            var top = address >> 24;
            if (top >= 0x10 && top < 0x20)
            {
                Access(address, writes);
            }
        };
    }

    // The index of one of window 1's registers (M1_TIMING to M1_WCMD) in _m1, or -1 (psram.mjs's M1[register] undefined)
    private static int M1Index(uint register) => register is >= 0x20 and <= 0x30 && (register & 3) == 0 ? (int)(register - 0x20) / 4 : -1;

    // A command at the start of a CS1 frame, sent at the width DIRECT_TX said
    private void Command(int value)
    {
        var quad = _txWidth == QUAD;
        _understood = _present && quad == _qpi;
        var resetEnabled = _resetEnabled;
        _resetEnabled = false;
        if (!_present)
        {
            return;
        }

        if (value == 0xf5 && quad && _qpi)
        {
            _qpi = false; // exit QPI
        }
        else if (value == 0x35 && _understood && !_qpi)
        {
            _qpi = true; // enter QPI
        }
        else if (value == 0x66 && _understood)
        {
            _resetEnabled = true;
        }
        else if (value == 0x99 && _understood && resetEnabled)
        {
            _qpi = false; // reset: SPI mode (APS6404L 12)
        }
    }

    private static uint Field(uint value, int at, int bits) => (value >> at) & ((1u << bits) - 1);

    // What keeps window 1 from reading (and, for a write, writing) the PSRAM as it is set up: true when anything does, each
    // put in problems when it is given (the check runs at every access, so it first runs without, and makes no text)
    private bool Problems(bool write, List<string>? problems)
    {
        var any = false;
        var mcu = _mcu;
        var pin = mcu.Gpio[CS_PIN];
        if (pin.FunctionSelect != FUNCTION_QMI_CS1)
        {
            any = true;
            problems?.Add($"GPIO47 is at function {pin.FunctionSelect.ToString(CultureInfo.InvariantCulture)}, not 9 (QMI CS1n)");
        }

        if ((pin.PadValue & (PAD_ISOLATION | PAD_OUTPUT_DISABLE)) != 0)
        {
            any = true;
            problems?.Add($"GPIO47's pad {Hex(pin.PadValue)} has its output disabled or is isolated");
        }

        if (!_present)
        {
            any = true;
            problems?.Add("no PSRAM answers on CS1 (--no-psram)");
        }
        else if (!_qpi)
        {
            any = true;
            problems?.Add("the PSRAM is not in QPI mode (0x35 in SPI mode)");
        }

        var timing = _m1[TIMING];
        var rfmt = _m1[RFMT];
        var rcmd = _m1[RCMD];
        var wfmt = _m1[WFMT];
        var wcmd = _m1[WCMD];
        // each of the prefix, address, dummy and data phases on four lines (bits 0, 2, 6, 8), an 8-bit prefix, no suffix,
        // DTR off
        static bool QuadPhases(uint format) => Field(format, 0, 2) == QUAD && Field(format, 2, 2) == QUAD && Field(format, 6, 2) == QUAD
            && Field(format, 8, 2) == QUAD && Field(format, 12, 1) == 1 && Field(format, 14, 2) == 0 && Field(format, 28, 1) == 0;
        if ((rcmd & 0xff) != 0xeb || !QuadPhases(rfmt) || Field(rfmt, 16, 3) != 6)
        {
            any = true;
            problems?.Add($"reads are not 0xEB on four lines with 24 dummy bits (M1_RFMT {Hex(rfmt)}, M1_RCMD {Hex(rcmd)})");
        }

        if (write && ((wcmd & 0xff) != 0x38 || !QuadPhases(wfmt) || Field(wfmt, 16, 3) != 0))
        {
            any = true;
            problems?.Add($"writes are not 0x38 on four lines (M1_WFMT {Hex(wfmt)}, M1_WCMD {Hex(wcmd)})");
        }

        var clock = mcu.ClkSys;
        var divisor = Field(timing, 0, 8) is var clkdiv and not 0 ? (double)clkdiv : 256;
        var pagebreak = Field(timing, 28, 2);
        var sckLimit = pagebreak is 1 or 2 ? 109e6 : 84e6;
        if (clock / divisor > sckLimit)
        {
            any = true;
            problems?.Add($"SCK {JsText.Fixed(clock / divisor / 1e6, 2)} MHz is over the APS6404L's {JsText.Number(sckLimit / 1e6)} MHz");
        }

        // the longest transfer MAX_SELECT may have to finish: a cache line's 0xEB read, 2 + 6 + 6 + 16 SCK
        double maxSelect = Field(timing, 17, 6);
        var longest = 30 * divisor;
        if (maxSelect == 0 || maxSelect * 64 + longest > 8e-6 * clock)
        {
            any = true;
            problems?.Add($"MAX_SELECT {JsText.Number(maxSelect)} keeps CS1 low past tCEM, 8 us");
        }

        double minDeselect = Field(timing, 12, 5);
        if ((Math.Ceiling(divisor / 2) + minDeselect) / clock < 18e-9)
        {
            any = true;
            problems?.Add($"MIN_DESELECT {JsText.Number(minDeselect)} keeps CS1 high less than tCPH, 18 ns");
        }

        if (pagebreak != 1 && pagebreak != 2)
        {
            any = true;
            problems?.Add($"PAGEBREAK {pagebreak.ToString(CultureInfo.InvariantCulture)} lets a burst cross the PSRAM's 1 KB page");
        }

        if (write && (_xipCtrl.ReadUint32(0) & WRITABLE_M1) == 0)
        {
            any = true;
            problems?.Add("XIP_CTRL.WRITABLE_M1 is clear: a write is a bus fault");
        }

        return any;
    }

    // An access at address in the XIP space (0x10000000-0x1fffffff)
    private void Access(uint address, bool write)
    {
        if (_direct)
        {
            throw new InvalidOperationException($"XIP {(write ? "write" : "read")} at {Hex(address)} while the QMI is in direct mode " +
                "(DIRECT_CSR.EN): a bus fault on the chip (datasheet 12.14.5)");
        }

        var mirror = (address >> 26) & 3; // 0 cached, 1 uncached, 2 maintenance, 3 uncached and untranslated
        if (mirror == 2)
        {
            if (write)
            {
                Maintain(address);
            }

            return;
        }

        if ((address & 0x03000000) != 0x01000000)
        {
            return; // window 0, the flash
        }

        if (Problems(write, null))
        {
            var problems = new List<string>();
            Problems(write, problems);
            throw new InvalidOperationException($"PSRAM {(write ? "write" : "read")} at {Hex(address)}, but {string.Join("; ", problems)}");
        }

        if (write && mirror == 0)
        {
            _dirty = true;
            if (_cleanedCount > 0)
            {
                Array.Clear(_cleaned);
                _cleanedCount = 0;
            }
        }

        Report();
    }

    // A write to the cache maintenance mirror: the 3 low bits are the operation (datasheet 4.4.1.1)
    private void Maintain(uint address)
    {
        var offset = address & 0x03ffffff;
        var operation = offset & 7;
        var line = (offset >> 3) & (CACHE_LINES - 1);
        if (operation == 1)
        {
            if (offset < QMI_SPACE && _dirty)
            {
                throw new InvalidOperationException($"clean by set/way at {Hex(address)}, inside the QMI's addresses, while the cache holds PSRAM " +
                    "writes: the cleaned line would take that address as its tag (erratum RP2350-E11)");
            }

            if (_cleaned[line] == 0)
            {
                _cleaned[line] = 1;
                if (++_cleanedCount == CACHE_LINES)
                {
                    _dirty = false;
                }
            }
        }
        else if (_dirty && (operation == 0 || (operation == 2 && (offset & 0x03000000) == 0x01000000)))
        {
            throw new InvalidOperationException($"the XIP cache was invalidated ({(operation == 0 ? "by set/way" : "by address")}, {Hex(address)}) " +
                "while it held PSRAM writes not cleaned out: they would be lost");
        }
    }

    // The settings, printed at the first access that passes and whenever they change
    private void Report()
    {
        var timing = _m1[TIMING];
        var rcmd = _m1[RCMD];
        var wcmd = _m1[WCMD];
        var writable = (_xipCtrl.ReadUint32(0) & WRITABLE_M1) != 0;
        var clock = _mcu.ClkSys;
        // psram.mjs's key, `${timing}/${rcmd}/${wcmd}/${writable}/${clkSys}`: the same parts, compared as they are
        var key = (timing, rcmd, wcmd, writable, clock);
        if (_printed is { } printed && printed.Equals(key))
        {
            return;
        }

        _printed = key;
        double Timing(int at, int bits) => Field(timing, at, bits);
        var divisor = Timing(0, 8) is var clkdiv and not 0 ? clkdiv : 256;
        var pagebreak = new[] { 0, 256, 1024, 4096 }[(int)Field(timing, 28, 2)];
        _log($"PSRAM: QPI, window 1 reads 0x{(rcmd & 0xff).ToString("x", CultureInfo.InvariantCulture)} and writes " +
            $"0x{(wcmd & 0xff).ToString("x", CultureInfo.InvariantCulture)} on four lines, SCK {JsText.Fixed(clock / divisor / 1e6, 2)} MHz " +
            $"(CLKDIV {JsText.Number(divisor)}, RXDELAY {JsText.Number(Timing(8, 3))}), CS1 low at most " +
            $"{JsText.Fixed((Timing(17, 6) * 64) / clock * 1e6, 2)} us (MAX_SELECT {JsText.Number(Timing(17, 6))}) and high at least " +
            $"{JsText.Fixed((Math.Ceiling(divisor / 2) + Timing(12, 5)) / clock * 1e9, 1)} ns (MIN_DESELECT {JsText.Number(Timing(12, 5))}), page " +
            $"break {pagebreak.ToString(CultureInfo.InvariantCulture)}, cooldown {JsText.Number(Timing(30, 2))}, {(writable ? "writable" : "read-only")}");
    }

    // psram.mjs's hex: "0x" and eight lowercase digits
    private static string Hex(uint value) => $"0x{value.ToString("x8", CultureInfo.InvariantCulture)}";

    /// <summary>psram.mjs's RegisterBlock: a block of registers that keeps what is written (its atomic aliases too), from reset values.</summary>
    private sealed class RegisterBlock(Dictionary<uint, uint> reset) : IPeripheral
    {
        private readonly Dictionary<uint, uint> _registers = reset;

        public bool ByteAddressable() => false;

        public uint ReadUint32(uint offset) => _registers.GetValueOrDefault(offset & 0xfff);

        public uint ReadUint32ViaCore(uint offset, int core) => ReadUint32(offset);

        public void WriteUint32(uint offset, long value) => _registers[offset & 0xfff] = unchecked((uint)value);

        public void WriteUint32ViaCore(uint offset, long value, int core) => WriteUint32(offset, value);

        public void WriteUint32Atomic(uint offset, long value, uint atomicType)
        {
            // [value, before ^ value, before | value, before & ~value][atomicType] ?? value, as int32s
            var before = unchecked((int)ReadUint32(offset));
            var written = unchecked((int)value);
            long after = atomicType switch
            {
                1 => before ^ written,
                2 => before | written,
                3 => before & ~written,
                _ => value,
            };
            WriteUint32(offset, after);
        }
    }
}
