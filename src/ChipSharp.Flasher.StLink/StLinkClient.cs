using System.Buffers.Binary;
using System.Globalization;
using ChipSharp.Flasher.Usb;

namespace ChipSharp.Flasher.StLink;

/// <summary>
/// ChipSharp's own client of an ST-LINK's USB protocol (V2, V2-1 and V3), for a chip on its SWD pins: each command is a
/// 16-byte command block written to the ST-LINK's bulk OUT endpoint, then, for a write, its data to the same endpoint,
/// then, when it has one, its reply read from the bulk IN endpoint. What it does here: read the ST-LINK's version and mode
/// and leave a mode it is in, read the target voltage, set the SWD clock, enter SWD and read the debug port's id, read and
/// write the chip's memory (32-bit, and 16-bit writes) and its debug registers, ask how the last memory transfer went, and
/// drive the reset pin (NRST). A command the ST-LINK answers with a status other than "OK" throws a
/// <see cref="StLinkException"/>; the USB layer's own failures (a timeout, the ST-LINK unplugged) come through as
/// <see cref="UsbException"/>. Its SWIM commands, for an STM8 on its SWIM pin, are in StLinkClient.Swim.cs.
/// <para>
/// The protocol is not documented by ST. Its facts here (command and status numbers, the layout of each command and reply,
/// the endpoints of each model, the firmware versions features need, the transfer limits) come from two permissively
/// licensed clients, read for the protocol only: stlink-org/stlink (BSD-3-Clause; src/stlink-lib/usb.c, stlink_hw.c and
/// inc/stlink_cmd.h, inc/stlink.h) and probe-rs (MIT or Apache-2.0; probe-rs/src/probe/stlink/mod.rs, constants.rs and
/// usb_interface.rs). The 1 KB split of every memory transfer is the MEM-AP's: Arm's Debug Interface Architecture
/// Specification (ADIv5, IHI 0031), "automatic address increment", guarantees only the bottom 10 bits of the TAR to
/// increment.
/// </para>
/// </summary>
internal sealed partial class StLinkClient : IDisposable
{
    /// <summary>The size of every command block (stlink-org's STLINK_CMD_SIZE, probe-rs's CMD_LEN).</summary>
    public const int CommandSize = 16;

    /// <summary>
    /// The oldest ST-LINK V2 (and V2-1) firmware this client works with, V2J26: the first with 16-bit memory accesses (which
    /// the STM32F1's flash takes, half-word by half-word); the status of the last transfer (V2J15) and the SWD clock
    /// setting (V2J22) are older (stlink_hw.c's STLINK_HW_V2_J_MEM_16BIT; probe-rs's MIN_JTAG_VERSION is 26 too). Every
    /// STLINK-V3 firmware has them all.
    /// </summary>
    public const int OldestV2Firmware = 26;

    /// <summary>
    /// The SWD clock asked for, in kHz: probe-rs's default, 1 MHz, which an ST-LINK V2 makes 950 kHz (the next slower of its
    /// divisors) and a V3 1 MHz (one of the frequencies it lists).
    /// </summary>
    public const int SwdKilohertz = 1000;

    /// <summary>
    /// The most bytes of one memory transfer, and the boundary none crosses: 1 KB, the span over which the MEM-AP's
    /// address increment is guaranteed (ADIv5). Below probe-rs's limits for one command (6144 bytes read, 65532 written).
    /// </summary>
    public const int MaxTransfer = 1024;

    /// <summary>
    /// The most bytes of one 16-bit write: 64 on an ST-LINK V2, the size of one of its full-speed USB packets (probe-rs
    /// keeps its 8-bit transfers to it, and 16-bit ones below it; stlink-org's 8-bit writes too).
    /// </summary>
    public const int MaxWrite16 = 64;

    /// <summary>How long one USB transfer may take (stlink-org waits 3 s for each; probe-rs 1 s).</summary>
    public const int TimeoutMilliseconds = 3000;

    // commands (stlink_cmd.h; constants.rs)
    internal const byte GetVersion = 0xF1, DebugCommand = 0xF2, DfuCommand = 0xF3, SwimCommand = 0xF4;
    internal const byte GetCurrentMode = 0xF5, GetTargetVoltage = 0xF7, GetVersionV3 = 0xFB;
    internal const byte DfuExit = 0x07, SwimExit = 0x01;

    // STLINK_DEBUG_COMMAND's sub-commands
    internal const byte ReadMem32 = 0x07, WriteMem32 = 0x08, DebugExit = 0x21, EnterV2 = 0x30, ReadIdCodes = 0x31;
    internal const byte WriteDebugReg = 0x35, ReadDebugReg = 0x36, DriveNrst = 0x3C, LastStatus2 = 0x3E;
    internal const byte SwdSetFrequency = 0x43, WriteMem16 = 0x48;
    internal const byte SetComFrequency = 0x61, GetComFrequency = 0x62, EnterSwd = 0xA3;

    /// <summary>A reply's first byte when the command went well (STLINK_DEBUG_ERR_OK, Status::JtagOk).</summary>
    internal const byte Ok = 0x80;

    // the ST-LINK's modes (GET_CURRENT_MODE's reply: stlink.h's STLINK_DEV_*_MODE, constants.rs's Mode)
    internal const int DfuMode = 0, MassStorageMode = 1, DebugMode = 2, SwimMode = 3;

    /// <summary>The ST-LINK V2's SWD clock divisors, by kHz (stlink.h's STLINK_SWDCLK_*_DIVISOR; constants.rs's).</summary>
    internal static readonly IReadOnlyList<(int Kilohertz, ushort Divisor)> V2Clocks =
    [
        (4000, 0), (1800, 1), (1200, 2), (950, 3), (480, 7), (240, 15), (125, 31), (100, 40), (50, 79), (25, 158), (15, 265),
        (5, 798),
    ];

    private readonly IUsbLink _link;
    private readonly Action<int> _sleep;
    private readonly int _out;
    private readonly int _in;

    /// <param name="link">The ST-LINK opened, its interface 0 claimed.</param>
    /// <param name="sleep">Waits so many milliseconds (between the retries of a command the chip asked to wait for).</param>
    public StLinkClient(IUsbLink link, Action<int> sleep)
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentNullException.ThrowIfNull(sleep);
        _link = link;
        _sleep = sleep;
        (_out, _in) = Endpoints(link.Device.Id.ProductId);
    }

    /// <summary>The ST-LINK's version, once <see cref="ReadVersion"/> has read it.</summary>
    public StLinkVersion Version { get; private set; } = new(0, 0, 0, 0);

    /// <summary>
    /// The bulk endpoints of an ST-LINK, by its product id: the V2 (0483:3748) takes commands on OUT 2 and answers on IN 1;
    /// the V2-1 and the V3 take them on OUT 1 and answer on IN 1 (stlink_hw.c's HW_V2, HW_V2_1 and HW_V3; probe-rs's
    /// USB_PID_EP_MAP).
    /// </summary>
    public static (int Out, int In) Endpoints(int productId) => productId == 0x3748 ? (2, 1) : (1, 1);

    /// <summary>
    /// GET_VERSION (0xF1, a 6-byte reply): bits 15-12 of its first two bytes (big-endian) the ST-LINK's generation, bits
    /// 11-6 its JTAG/SWD firmware version, bits 5-0 its SWIM (or mass storage) one, then its vendor and product ids. A V3
    /// gives its versions whole with GET_VERSION_APIV3 (0xFB, 12 bytes: generation, SWIM, JTAG/SWD, ..., the product id at
    /// 10), which follows (stlink_hw.c's stlink_hw_decode_version; probe-rs's get_version).
    /// </summary>
    public StLinkVersion ReadVersion()
    {
        Span<byte> reply = stackalloc byte[6];
        Command([GetVersion], reply);
        var bits = BinaryPrimitives.ReadUInt16BigEndian(reply);
        var version = new StLinkVersion(bits >> 12, (bits >> 6) & 0x3F, bits & 0x3F,
            BinaryPrimitives.ReadUInt16LittleEndian(reply[4..]));
        if (version.Hardware >= 3)
        {
            Span<byte> v3 = stackalloc byte[12];
            Command([GetVersionV3], v3);
            version = new StLinkVersion(v3[0], v3[2], v3[1], BinaryPrimitives.ReadUInt16LittleEndian(v3[10..]));
        }

        return Version = version;
    }

    /// <summary>GET_CURRENT_MODE (0xF5, a 2-byte reply): the ST-LINK's mode, <see cref="DfuMode"/> to <see cref="SwimMode"/>.</summary>
    public int Mode()
    {
        Span<byte> reply = stackalloc byte[2];
        Command([GetCurrentMode], reply);
        return reply[0];
    }

    /// <summary>
    /// Leaves the mode the ST-LINK is in, so that it can enter SWD: DFU (0xF3 0x07), SWIM (0xF4 0x01) or debug
    /// (0xF2 0x21), none of which has a reply; the mass storage mode is the idle one (probe-rs's enter_idle).
    /// </summary>
    public void Leave(int mode)
    {
        switch (mode)
        {
            case DfuMode:
                Command([DfuCommand, DfuExit], []);
                break;
            case SwimMode:
                Command([SwimCommand, SwimExit], []);
                break;
            case DebugMode:
                Command([DebugCommand, DebugExit], []);
                break;
        }
    }

    /// <summary>
    /// GET_TARGET_VOLTAGE (0xF7, 8 bytes: a reference reading and the target's, 32-bit each): the voltage on the
    /// ST-LINK's target voltage pin, 2.4 V times the target's reading over the reference (stlink-org's
    /// _stlink_usb_target_voltage); null when the ST-LINK cannot tell (a V2 before firmware J13, a zero reading).
    /// </summary>
    public double? TargetVoltage()
    {
        if (Version.Hardware < 3 && Version.Jtag < 13)
        {
            return null;
        }

        Span<byte> reply = stackalloc byte[8];
        Command([GetTargetVoltage], reply);
        var (reference, reading) = (BinaryPrimitives.ReadUInt32LittleEndian(reply), BinaryPrimitives.ReadUInt32LittleEndian(reply[4..]));
        return reference == 0 || reading == 0 ? null : 2.4 * reading / reference;
    }

    /// <summary>
    /// Sets the SWD clock, <paramref name="kilohertz"/> or the next slower one the ST-LINK has: on a V2 a divisor
    /// (SWD_SET_FREQ, 0xF2 0x43, the divisor in 2 bytes, from V2J22); on a V3 a frequency among those it lists
    /// (GET_COM_FREQ, 0xF2 0x62, its list at byte 12 of a 52-byte reply, how many at byte 8; then SET_COM_FREQ, 0xF2 0x61,
    /// the frequency in 4 bytes at byte 4). Returns the clock set, in kHz.
    /// </summary>
    public int Speed(int kilohertz)
    {
        if (Version.Hardware < 3)
        {
            var (khz, divisor) = V2Clocks.FirstOrDefault(clock => clock.Kilohertz <= kilohertz, V2Clocks[^1]);
            Span<byte> reply = stackalloc byte[2];
            Status(Command([DebugCommand, SwdSetFrequency, (byte)divisor, (byte)(divisor >> 8)], reply), "SWD_SET_FREQ");
            return khz;
        }

        Span<byte> list = stackalloc byte[52];
        Status(Command([DebugCommand, GetComFrequency, 0], list), "GET_COM_FREQ");
        var count = Math.Min((int)BinaryPrimitives.ReadUInt32LittleEndian(list[8..]), 10);
        var offered = new List<int>();
        for (var i = 0; i < count; i++)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(list[(12 + 4 * i)..]) is var khz and > 0)
            {
                offered.Add((int)khz);
            }
        }
        if (offered.Count == 0)
        {
            return 0;
        }

        var chosen = offered.Where(khz => khz <= kilohertz).DefaultIfEmpty(offered.Min()).Max();
        Span<byte> set = stackalloc byte[8];
        byte[] command = [DebugCommand, SetComFrequency, 0, 0, (byte)chosen, (byte)(chosen >> 8), (byte)(chosen >> 16), (byte)(chosen >> 24)];
        Status(Command(command, set), "SET_COM_FREQ");
        return chosen;
    }

    /// <summary>
    /// Enters SWD (STLINK_DEBUG_APIV2_ENTER, 0xF2 0x30, with 0xA3 for SWD; a 2-byte reply): the ST-LINK resets the wire and
    /// reads the debug port's id. Its status says when no chip answered (0x09: the id could not be read; 0x05: no device).
    /// </summary>
    public void Enter()
    {
        Span<byte> reply = stackalloc byte[2];
        Status(Command([DebugCommand, EnterV2, EnterSwd], reply), "ENTER_SWD");
    }

    /// <summary>READ_IDCODES (0xF2 0x31, a 12-byte reply): the SW-DP's IDCODE (at byte 4), e.g. 0x1BA01477 for a Cortex-M3's.</summary>
    public uint DebugPortId()
    {
        Span<byte> reply = stackalloc byte[12];
        Status(Command([DebugCommand, ReadIdCodes], reply), "READ_IDCODES");
        return BinaryPrimitives.ReadUInt32LittleEndian(reply[4..]);
    }

    /// <summary>
    /// A 32-bit word of the chip's memory (READDEBUGREG, 0xF2 0x36, the address in 4 bytes; an 8-byte reply, the word at
    /// byte 4): a debug, system or peripheral register. A wait the chip asks for is retried three times, after 1, 2 and
    /// 4 ms (stlink-org's CMD_CHECK_RETRY).
    /// </summary>
    public uint ReadWord(uint address)
    {
        Span<byte> command = stackalloc byte[6];
        command[0] = DebugCommand;
        command[1] = ReadDebugReg;
        BinaryPrimitives.WriteUInt32LittleEndian(command[2..], address);
        Span<byte> reply = stackalloc byte[8];
        Retrying(command, reply, "READDEBUGREG");
        return BinaryPrimitives.ReadUInt32LittleEndian(reply[4..]);
    }

    /// <summary>Writes a 32-bit word of the chip's memory (WRITEDEBUGREG, 0xF2 0x35, the address then the word; a 2-byte reply).</summary>
    public void WriteWord(uint address, uint value)
    {
        Span<byte> command = stackalloc byte[10];
        command[0] = DebugCommand;
        command[1] = WriteDebugReg;
        BinaryPrimitives.WriteUInt32LittleEndian(command[2..], address);
        BinaryPrimitives.WriteUInt32LittleEndian(command[6..], value);
        Span<byte> reply = stackalloc byte[2];
        Retrying(command, reply, "WRITEDEBUGREG");
    }

    /// <summary>
    /// Reads <paramref name="data"/>'s length of the chip's memory from <paramref name="address"/> (both multiples of 4),
    /// with 32-bit accesses: READMEM_32BIT (0xF2 0x07, the address in 4 bytes, the length in 2, the access port 0), whose
    /// reply is the bytes, then GETLASTRWSTATUS2 (0xF2 0x3E, 12 bytes) for how it went; in transfers of at most 1 KB that
    /// cross no 1 KB boundary. A wait is retried as for <see cref="ReadWord"/>.
    /// </summary>
    public void Read(uint address, Span<byte> data)
    {
        Aligned(address, data.Length, 4);
        foreach (var (offset, length) in Pieces(address, data.Length, MaxTransfer))
        {
            var piece = data.Slice(offset, length);
            var at = address + (uint)offset;
            for (var attempt = 0; ; attempt++)
            {
                Command(Memory(ReadMem32, at, length), piece);
                try
                {
                    LastStatus("READMEM_32BIT");
                    break;
                }
                catch (StLinkException e) when (e.IsWait && attempt < 3)
                {
                    _sleep(1 << attempt);
                }
            }
        }
    }

    /// <summary>
    /// Writes <paramref name="data"/> into the chip's memory at <paramref name="address"/> (both multiples of 4) with 32-bit
    /// accesses: WRITEMEM_32BIT (0xF2 0x08, laid out as READMEM_32BIT), the bytes, then GETLASTRWSTATUS2; in transfers of at
    /// most 1 KB that cross no 1 KB boundary. Not retried: a write into flash may not be made twice.
    /// </summary>
    public void Write32(uint address, ReadOnlySpan<byte> data)
    {
        Aligned(address, data.Length, 4);
        foreach (var (offset, length) in Pieces(address, data.Length, MaxTransfer))
        {
            Command(Memory(WriteMem32, address + (uint)offset, length), data.Slice(offset, length), []);
            LastStatus("WRITEMEM_32BIT");
        }
    }

    /// <summary>
    /// Writes <paramref name="data"/> into the chip's memory at <paramref name="address"/> (both multiples of 2) with 16-bit
    /// accesses, as the STM32F1's flash must be written: WRITEMEM_16BIT (0xF2 0x48, from V2J26), the bytes, then
    /// GETLASTRWSTATUS2; in transfers of at most 64 bytes. Not retried.
    /// </summary>
    public void Write16(uint address, ReadOnlySpan<byte> data)
    {
        Aligned(address, data.Length, 2);
        foreach (var (offset, length) in Pieces(address, data.Length, MaxWrite16))
        {
            Command(Memory(WriteMem16, address + (uint)offset, length), data.Slice(offset, length), []);
            LastStatus("WRITEMEM_16BIT");
        }
    }

    /// <summary>Drives the reset pin (DRIVE_NRST, 0xF2 0x3C: 0 low, which holds the chip in reset, 1 high, which lets it go).</summary>
    public void Reset(bool hold)
    {
        Span<byte> reply = stackalloc byte[2];
        Status(Command([DebugCommand, DriveNrst, hold ? (byte)0 : (byte)1], reply), "DRIVE_NRST");
    }

    /// <summary>Leaves SWD (0xF2 0x21, no reply): the ST-LINK lets go of the wires, and the chip runs on.</summary>
    public void Exit() => Command([DebugCommand, DebugExit], []);

    public void Dispose() => _link.Dispose();

    /// <summary>The pieces a transfer of <paramref name="length"/> bytes at <paramref name="address"/> is split into: at most <paramref name="most"/> bytes each, none across a 1 KB boundary.</summary>
    internal static IEnumerable<(int Offset, int Length)> Pieces(uint address, int length, int most)
    {
        for (var offset = 0; offset < length;)
        {
            var at = address + (uint)offset;
            var room = MaxTransfer - (int)(at % MaxTransfer);
            var piece = Math.Min(Math.Min(most, room), length - offset);
            yield return (offset, piece);
            offset += piece;
        }
    }

    /// <summary>A memory command: the sub-command, the address (4 bytes), the length (2 bytes) and the access port (0).</summary>
    private static byte[] Memory(byte command, uint address, int length)
    {
        var block = new byte[9];
        block[0] = DebugCommand;
        block[1] = command;
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(2), address);
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(6), (ushort)length);
        return block;
    }

    private static void Aligned(uint address, int length, int unit)
    {
        if (address % unit != 0 || length % unit != 0)
        {
            throw new ArgumentException(string.Create(CultureInfo.InvariantCulture,
                $"A {unit * 8}-bit transfer must start at, and be, a multiple of {unit} bytes ({length} at {address})."));
        }
    }

    /// <summary>A command whose reply starts with its status, retried when the chip asks the ST-LINK to wait.</summary>
    private void Retrying(ReadOnlySpan<byte> command, Span<byte> reply, string name)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                Status(Command(command, reply), name);
                return;
            }
            catch (StLinkException e) when (e.IsWait && attempt < 3)
            {
                _sleep(1 << attempt);
            }
        }
    }

    /// <summary>GETLASTRWSTATUS2 (0xF2 0x3E, a 12-byte reply): how the last memory transfer went.</summary>
    private void LastStatus(string transfer)
    {
        Span<byte> reply = stackalloc byte[12];
        Status(Command([DebugCommand, LastStatus2], reply), transfer);
    }

    private static void Status(ReadOnlySpan<byte> reply, string name)
    {
        if (reply[0] != Ok)
        {
            throw new StLinkException(reply[0], name);
        }
    }

    /// <summary>A command with no data to send: its block, then its reply (none for an empty span).</summary>
    private ReadOnlySpan<byte> Command(ReadOnlySpan<byte> command, Span<byte> reply) => Command(command, [], reply);

    /// <summary>The command block (zero-padded to 16 bytes), the data that follows it, then the reply, read whole.</summary>
    private ReadOnlySpan<byte> Command(ReadOnlySpan<byte> command, ReadOnlySpan<byte> data, Span<byte> reply)
    {
        Span<byte> block = stackalloc byte[CommandSize];
        command.CopyTo(block);
        _link.Write(_out, block, TimeoutMilliseconds);
        if (!data.IsEmpty)
        {
            _link.Write(_out, data, TimeoutMilliseconds);
        }

        for (var got = 0; got < reply.Length;)
        {
            var count = _link.Read(_in, reply[got..], TimeoutMilliseconds);
            if (count <= 0)
            {
                throw new UsbException(UsbFailure.Other, string.Create(CultureInfo.InvariantCulture,
                    $"the ST-LINK's reply was cut short ({got} of {reply.Length} bytes)"));
            }

            got += count;
        }

        return reply;
    }
}

/// <summary>An ST-LINK's version: its generation (2 for a V2 or V2-1, 3 for a V3), its JTAG/SWD and SWIM firmware versions, and its product id.</summary>
internal sealed record StLinkVersion(int Hardware, int Jtag, int Swim, int ProductId)
{
    /// <summary>As ST names a firmware: "V2J37S7" (a V2), "V3J7S1" (a V3; S its SWIM version there too).</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"V{Hardware}J{Jtag}S{Swim}");
}

/// <summary>
/// A command the ST-LINK answered with a status other than "OK": <see cref="Status"/> is its first byte (probe-rs's
/// constants.rs, Status; stlink-org's inc/stlink.h, STLINK_DEBUG_ERR_*), <see cref="Command"/> the command's name.
/// </summary>
internal sealed class StLinkException(byte status, string command)
    : IOException(string.Create(CultureInfo.InvariantCulture, $"the ST-LINK answered {command} with status {status} ({Describe(status)})"))
{
    public byte Status { get; } = status;

    public string Command { get; } = command;

    /// <summary>True when the chip asked the ST-LINK to wait (SWD_AP_WAIT 0x10, SWD_DP_WAIT 0x14; JTAG_CMD_WAIT 0x07).</summary>
    public bool IsWait => Status is 0x10 or 0x14 or 0x07;

    /// <summary>True when no chip answered on the wires (JTAG_GET_IDCODE_ERROR 0x09, JTAG_NO_DEVICE_CONNECTED 0x05, JTAG_UNKNOWN_JTAG_CHAIN 0x04).</summary>
    public bool NoTarget => Status is 0x09 or 0x05 or 0x04;

    /// <summary>True when the chip's bus refused the access (SWD_AP_FAULT 0x11, SWD_AP_ERROR 0x12, SWD_DP_FAULT 0x15, the FAULT 0x81).</summary>
    public bool Fault => Status is 0x11 or 0x12 or 0x15 or 0x81;

    /// <summary>True when the ST-LINK's firmware does not know the command (JTAG_UNKNOWN_CMD 0x42).</summary>
    public bool Unknown => Status == 0x42;

    /// <summary>What a status means, as probe-rs's Status names it.</summary>
    internal static string Describe(byte status) => status switch
    {
        0x01 => "unknown error",
        0x02 => "SPI error",
        0x03 => "DMA error",
        0x04 => "unknown JTAG chain",
        0x05 => "no device connected",
        0x06 => "internal error",
        0x07 => "wait",
        0x08 => "command error",
        0x09 => "the debug port's id could not be read",
        0x0A => "alignment error",
        0x0B => "debug power error",
        0x0C => "write error",
        0x0D => "write verify error",
        0x0E => "already opened in another mode",
        0x10 => "access port wait",
        0x11 => "access port fault",
        0x12 => "access port error",
        0x13 => "access port parity error",
        0x14 => "debug port wait",
        0x15 => "debug port fault",
        0x16 => "debug port error",
        0x17 => "debug port parity error",
        0x18 => "access port write data error",
        0x19 => "access port sticky error",
        0x1A => "access port sticky overrun error",
        0x1D => "bad access port",
        0x20 => "SWO not available",
        0x41 => "frequency not supported",
        0x42 => "unknown command",
        0x81 => "fault",
        _ => "unknown status",
    };
}
