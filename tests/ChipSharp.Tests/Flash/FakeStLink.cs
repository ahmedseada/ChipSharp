using System.Buffers.Binary;
using ChipSharp.Flasher.Usb;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// An ST-LINK with an STM32F103 on its SWD wires, as ChipSharp's own client talks to it (src/ChipSharp.Flasher.StLink): a
/// behavioural model behind <see cref="IUsbLink"/>, no USB. Each command is a 16-byte block written to the bulk OUT endpoint
/// (2 on a V2, 1 on a V2-1 or V3), a write's data after it, then its reply read from IN 1, as stlink-org and probe-rs
/// describe the protocol; it answers GET_VERSION (and GET_VERSION_APIV3 on a V3), GET_CURRENT_MODE and the mode exits,
/// GET_TARGET_VOLTAGE, the SWD clock (a V2's divisor, a V3's list), ENTER_SWD, READ_IDCODES, READDEBUGREG and
/// WRITEDEBUGREG, READMEM_32BIT, WRITEMEM_32BIT and WRITEMEM_16BIT with GETLASTRWSTATUS2, DRIVE_NRST and the debug exit.
/// The chip behind it has the Cortex-M3's CPUID, DHCSR (halting), DEMCR (the reset's vector catch) and AIRCR (SYSRESETREQ),
/// DBGMCU_IDCODE and DBGMCU_CR, and the FPEC of PM0075: KEYR's two keys, CR's LOCK, PG, PER and STRT, AR, SR's flags
/// (cleared by writing 1), OBR's RDPRT; 64 KB of flash in 1 KB pages, which a half-word write programs only where erased
/// (else PGERR). It keeps every command's name, and can stop answering at a given command.
/// </summary>
internal sealed class FakeStLink : IUsbLink
{
    public const uint FlashBase = 0x08000000;
    private const uint Keyr = 0x40022004, Sr = 0x4002200C, Cr = 0x40022010, Ar = 0x40022014, Obr = 0x4002201C;
    private const uint Dhcsr = 0xE000EDF0, Demcr = 0xE000EDFC, Aircr = 0xE000ED0C, Cpuid = 0xE000ED00;
    private const uint IdCode = 0xE0042000, DbgmcuCr = 0xE0042004;

    private readonly Queue<byte> _reply = new();
    private byte[]? _pending;      // a write command waiting for its data
    private int _keys;
    private uint _cr = 1u << 7;    // locked after reset
    private uint _sr;
    private uint _ar;
    private bool _halted;
    private bool _debug;
    private uint _demcr;
    private uint _dbgmcu;
    private byte _lastStatus = 0x80;

    public FakeStLink(UsbFound device, int hardware = 2, int jtag = 37)
    {
        Device = device;
        (Hardware, Jtag) = (hardware, jtag);
        Out = device.Id.ProductId == 0x3748 ? 2 : 1;
    }

    public UsbFound Device { get; }

    public int Interface => 0;

    public int Hardware { get; }

    public int Jtag { get; }

    public int Out { get; }

    /// <summary>The mode GET_CURRENT_MODE gives: 1 mass storage (idle), 0 DFU, 2 debug, 3 SWIM.</summary>
    public int Mode { get; set; } = 1;

    /// <summary>The chip's flash, 64 KB.</summary>
    public byte[] Flash { get; } = Enumerable.Repeat((byte)0xFF, 64 * 1024).ToArray();

    /// <summary>DBGMCU_IDCODE: 0x410 (medium density STM32F10x), revision 0x2003.</summary>
    public uint DeviceIdCode { get; set; } = 0x20036410;

    /// <summary>CPUID: a Cortex-M3 r1p1.</summary>
    public uint CoreId { get; set; } = 0x411FC231;

    /// <summary>The SW-DP's IDCODE.</summary>
    public uint DebugPortIdCode { get; set; } = 0x1BA01477;

    /// <summary>ENTER_SWD's status: 0x80, or 0x09 when no chip answers.</summary>
    public byte EnterStatus { get; set; } = 0x80;

    /// <summary>The target voltage's readings: 2.4 V times reading over reference (1650 / 1200: 3.3 V).</summary>
    public (uint Reference, uint Reading) Voltage { get; set; } = (1200, 1650);

    /// <summary>True when the flash is read-protected (OBR's RDPRT).</summary>
    public bool ReadProtected { get; set; }

    /// <summary>True when the flash is write-protected (an erase or write sets WRPRTERR).</summary>
    public bool WriteProtected { get; set; }

    /// <summary>A flash byte that reads back other than it was written (a worn cell); -1 for none.</summary>
    public int StuckByte { get; set; } = -1;

    /// <summary>The command (counted from 1) whose transfer times out; 0 for none.</summary>
    public int TimeoutAt { get; set; }

    /// <summary>A status the given command's reply has instead of 0x80 (by its name: "ENTER_SWD").</summary>
    public Dictionary<string, byte> Statuses { get; } = [];

    /// <summary>Every command, by name, in order.</summary>
    public List<string> Commands { get; } = [];

    /// <summary>Every DRIVE_NRST, true for held low.</summary>
    public List<bool> Resets { get; } = [];

    /// <summary>The frequency set: a V2's divisor, or a V3's kHz.</summary>
    public int Clock { get; private set; } = -1;

    public bool Closed { get; private set; }

    public bool Halted => _halted;

    public bool FlashLocked => (_cr & (1u << 7)) != 0;

    public int ControlIn(UsbRequest request, Span<byte> data, int timeoutMilliseconds) =>
        throw new UsbException(UsbFailure.Stall, "an ST-LINK takes no control request");

    public void ControlOut(UsbRequest request, ReadOnlySpan<byte> data, int timeoutMilliseconds) =>
        throw new UsbException(UsbFailure.Stall, "an ST-LINK takes no control request");

    public void Write(int endpoint, ReadOnlySpan<byte> data, int timeoutMilliseconds)
    {
        if (endpoint != Out)
        {
            throw new UsbException(UsbFailure.Stall, $"endpoint {endpoint} is not this ST-LINK's OUT endpoint");
        }

        if (_pending is { } command)
        {
            _pending = null;
            Memory(command, data);
            return;
        }

        if (data.Length != 16)
        {
            throw new InvalidOperationException($"a command block of {data.Length} bytes, not 16");
        }

        Command(data.ToArray());
    }

    public int Read(int endpoint, Span<byte> data, int timeoutMilliseconds)
    {
        if (endpoint != 1)
        {
            throw new UsbException(UsbFailure.Stall, $"endpoint {endpoint} is not this ST-LINK's IN endpoint");
        }

        var count = 0;
        while (count < data.Length && _reply.Count > 0)
        {
            data[count++] = _reply.Dequeue();
        }

        return count;
    }

    public void Dispose() => Closed = true;

    private void Command(byte[] block)
    {
        var name = Name(block);
        Commands.Add(name);
        if (TimeoutAt == Commands.Count)
        {
            throw new UsbException(UsbFailure.Timeout, "the ST-LINK did not answer in 3000 ms");
        }

        byte Status(byte ok = 0x80) => Statuses.TryGetValue(name, out var status) ? status : ok;
        uint Word(int at) => BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(at));
        switch (block[0])
        {
            case 0xF1:
                var bits = (ushort)((Math.Min(Hardware, 2 + (Hardware >= 3 ? 1 : 0)) << 12) | (Jtag << 6) | 7);
                Reply([(byte)(bits >> 8), (byte)bits, 0x83, 0x04, (byte)Device.Id.ProductId, (byte)(Device.Id.ProductId >> 8)]);
                break;
            case 0xFB:
                Reply([(byte)Hardware, 1, (byte)Jtag, 0, 0, 0, 0, 0, 0x83, 0x04, (byte)Device.Id.ProductId, (byte)(Device.Id.ProductId >> 8)]);
                break;
            case 0xF5:
                Reply([(byte)Mode, 0]);
                break;
            case 0xF3 or 0xF4:
                Mode = 1;   // DFU and SWIM exits: no reply
                break;
            case 0xF7:
                Reply([.. BitConverter.GetBytes(Voltage.Reference), .. BitConverter.GetBytes(Voltage.Reading)]);
                break;
            case 0xF2:
                Debug(block, name, Status, Word);
                break;
            default:
                throw new InvalidOperationException($"command {block[0]:X2} is not one ChipSharp sends");
        }
    }

    private void Debug(byte[] block, string name, Func<byte, byte> status, Func<int, uint> word)
    {
        switch (block[1])
        {
            case 0x21:
                Mode = 1;   // the debug exit: no reply
                break;
            case 0x43:
                Clock = block[2] | block[3] << 8;
                Reply([status(0x80), 0]);
                break;
            case 0x62:
                var list = new byte[52];
                list[0] = status(0x80);
                BinaryPrimitives.WriteUInt32LittleEndian(list.AsSpan(8), 3);
                BinaryPrimitives.WriteUInt32LittleEndian(list.AsSpan(12), 24000);
                BinaryPrimitives.WriteUInt32LittleEndian(list.AsSpan(16), 8000);
                BinaryPrimitives.WriteUInt32LittleEndian(list.AsSpan(20), 1000);
                Reply(list);
                break;
            case 0x61:
                Clock = (int)word(4);
                Reply([status(0x80), 0, 0, 0, 0, 0, 0, 0]);
                break;
            case 0x30:
                Mode = 2;
                Reply([Statuses.TryGetValue(name, out var enter) ? enter : EnterStatus, 0]);
                break;
            case 0x31:
                Reply([status(0x80), 0, 0, 0, .. BitConverter.GetBytes(DebugPortIdCode), 0, 0, 0, 0]);
                break;
            case 0x36:
                var (ok, value) = ReadRegister(word(2));
                Reply([status(ok ? (byte)0x80 : (byte)0x12), 0, 0, 0, .. BitConverter.GetBytes(value)]);
                break;
            case 0x35:
                WriteRegister(word(2), word(6));
                Reply([status(0x80), 0]);
                break;
            case 0x07:
                var address = word(2);
                var length = block[6] | block[7] << 8;
                var bytes = new byte[length];
                for (var i = 0; i < length; i += 4)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i), ReadRegister(address + (uint)i).Value);
                }

                _lastStatus = 0x80;
                Reply(bytes);
                break;
            case 0x08 or 0x48:
                _pending = block;
                break;
            case 0x3E:
                Reply([status(_lastStatus), 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
                break;
            case 0x3C:
                Resets.Add(block[2] == 0);
                if (block[2] != 0 && _debug && (_demcr & 1) != 0)
                {
                    _halted = true;   // let out of reset with the vector catch on: stopped at the first instruction
                }

                Reply([status(0x80), 0]);
                break;
            default:
                throw new InvalidOperationException($"debug command {block[1]:X2} is not one ChipSharp sends");
        }
    }

    /// <summary>A WRITEMEM's data: 32-bit words, or the flash's half-words (PM0075 2.3.3).</summary>
    private void Memory(byte[] command, ReadOnlySpan<byte> data)
    {
        var address = BinaryPrimitives.ReadUInt32LittleEndian(command.AsSpan(2));
        _lastStatus = 0x80;
        if (command[1] == 0x48)
        {
            for (var i = 0; i < data.Length; i += 2)
            {
                var at = address + (uint)i;
                if (!InFlash(at) || (_cr & 1) == 0 || FlashLocked)
                {
                    _lastStatus = 0x11;   // a bus fault: not a flash write the FPEC takes
                    return;
                }

                var offset = (int)(at - FlashBase);
                var value = BinaryPrimitives.ReadUInt16LittleEndian(data[i..]);
                if (WriteProtected)
                {
                    _sr |= 1u << 4;
                    continue;
                }

                if (BinaryPrimitives.ReadUInt16LittleEndian(Flash.AsSpan(offset)) != 0xFFFF && value != 0)
                {
                    _sr |= 1u << 2;   // PGERR: not erased
                    continue;
                }

                BinaryPrimitives.WriteUInt16LittleEndian(Flash.AsSpan(offset), value);
                _sr |= 1u << 5;
            }

            return;
        }

        for (var i = 0; i < data.Length; i += 4)
        {
            WriteRegister(address + (uint)i, BinaryPrimitives.ReadUInt32LittleEndian(data[i..]));
        }
    }

    private (bool Ok, uint Value) ReadRegister(uint address)
    {
        if (InFlash(address))
        {
            var offset = (int)(address - FlashBase);
            var value = BinaryPrimitives.ReadUInt32LittleEndian(Flash.AsSpan(offset));
            if (StuckByte >= offset && StuckByte < offset + 4)
            {
                value ^= 1u << (8 * (StuckByte - offset));
            }

            return (true, value);
        }

        return address switch
        {
            Cpuid => (true, CoreId),
            Dhcsr => (true, (_debug ? 1u : 0) | (_halted ? 1u << 17 : 0)),
            Demcr => (true, _demcr),
            IdCode => (DeviceIdCode != 0, DeviceIdCode),
            DbgmcuCr => (true, _dbgmcu),
            Cr => (true, _cr),
            Sr => (true, _sr),
            Ar => (true, _ar),
            Obr => (true, ReadProtected ? 1u << 1 : 0),
            _ => (true, 0),
        };
    }

    private void WriteRegister(uint address, uint value)
    {
        switch (address)
        {
            case Dhcsr when (value & 0xFFFF0000) == 0xA05F0000:
                _debug = (value & 1) != 0;
                _halted = _debug && (value & 2) != 0;
                break;
            case Demcr:
                _demcr = value;
                break;
            case Aircr when value == (0x05FA0000 | 1u << 2):
                _halted = _debug && (_demcr & 1) != 0;   // SYSRESETREQ: caught at the first instruction, or running
                _cr = 1u << 7;
                _keys = 0;
                break;
            case DbgmcuCr:
                _dbgmcu = value;
                break;
            case Keyr:
                _keys = (_keys, value) switch
                {
                    (0, 0x45670123) => 1,
                    (1, 0xCDEF89AB) => 2,
                    _ => -1,
                };
                if (_keys == 2)
                {
                    _cr &= ~(1u << 7);
                }

                break;
            case Ar:
                _ar = value;
                break;
            case Sr:
                _sr &= ~(value & ((1u << 2) | (1u << 4) | (1u << 5)));
                break;
            case Cr:
                _cr = FlashLocked && (value & (1u << 7)) == 0 ? _cr : value;
                if (!FlashLocked && (value & 0b100_0010) == 0b100_0010)
                {
                    // PER and STRT: the page at AR erased
                    if (WriteProtected)
                    {
                        _sr |= 1u << 4;
                    }
                    else
                    {
                        var page = (int)((_ar - FlashBase) / 1024 * 1024);
                        Array.Fill(Flash, (byte)0xFF, page, 1024);
                        _sr |= 1u << 5;
                    }

                    _cr &= ~(1u << 6);
                }

                break;
        }
    }

    private bool InFlash(uint address) => address >= FlashBase && address < FlashBase + Flash.Length;

    private void Reply(byte[] bytes)
    {
        foreach (var b in bytes)
        {
            _reply.Enqueue(b);
        }
    }

    /// <summary>A command block's name, as stlink-org's headers name it.</summary>
    public static string Name(byte[] block) => block[0] switch
    {
        0xF1 => "GET_VERSION",
        0xFB => "GET_VERSION_APIV3",
        0xF5 => "GET_CURRENT_MODE",
        0xF3 => "DFU_EXIT",
        0xF4 => "SWIM_EXIT",
        0xF7 => "GET_TARGET_VOLTAGE",
        0xF2 => block[1] switch
        {
            0x21 => "DEBUG_EXIT",
            0x43 => "SWD_SET_FREQ",
            0x62 => "GET_COM_FREQ",
            0x61 => "SET_COM_FREQ",
            0x30 => "ENTER_SWD",
            0x31 => "READ_IDCODES",
            0x36 => "READDEBUGREG",
            0x35 => "WRITEDEBUGREG",
            0x07 => "READMEM_32BIT",
            0x08 => "WRITEMEM_32BIT",
            0x48 => "WRITEMEM_16BIT",
            0x3E => "GETLASTRWSTATUS2",
            0x3C => "DRIVE_NRST",
            _ => $"DEBUG_{block[1]:X2}",
        },
        _ => $"{block[0]:X2}",
    };
}
