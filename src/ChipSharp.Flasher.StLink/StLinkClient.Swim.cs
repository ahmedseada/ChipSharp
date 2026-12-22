using System.Buffers.Binary;
using System.Globalization;
using ChipSharp.Flasher.Usb;

namespace ChipSharp.Flasher.StLink;

/// <summary>
/// The ST-LINK's SWIM commands, for an STM8 on its SWIM pin (the STM8's single wire interface module, ST's UM0470). Each is
/// a command block that starts with 0xF4 (<see cref="SwimCommand"/>) and a second byte that says which: the ST-LINK into
/// and out of its SWIM mode; the SWIM entry sequence (UM0470 3.2); the SWIM's two bit formats (3.3); its system reset
/// SRST (3.5.1); its communication reset (3.6); the ST-LINK's RST pin held low or let go; and the memory accesses, which
/// the ST-LINK makes with the SWIM's ROTF and WOTF (3.5.2, 3.5.3). Every command but the mode changes and the fetch of
/// the bytes read is followed by a status request (4 bytes; the first 0 when it went well, 1 while the ST-LINK is still
/// busy), asked again while the ST-LINK is busy; another status throws a <see cref="SwimException"/>.
/// <para>
/// ST does not document these commands. Their facts here (the command numbers, the layout of each block, which commands
/// have a status, the 4-byte status and its values, that the first 8 bytes of a write go in its command block, the size of
/// the ST-LINK's buffer) come from two GPL clients, read for those facts only, none of their code: stm8flash (stlinkv2.c,
/// GPL-2.0, https://github.com/vdudouyt/stm8flash) and OpenOCD (src/jtag/drivers/stlink_usb.c, GPL-2.0-or-later). What
/// each command does on the SWIM is ST's UM0470 (STM8 SWIM communication protocol and debug module, DocID14024 Rev 4).
/// </para>
/// </summary>
internal sealed partial class StLinkClient
{
    // the SWIM command's second byte (SwimExit, 0x01, is above)
    internal const byte SwimEnterMode = 0x00, SwimSpeed = 0x03, SwimEntrySequence = 0x04, SwimSrst = 0x05;
    internal const byte SwimCommunicationReset = 0x06, SwimResetLow = 0x07, SwimResetHigh = 0x08, SwimStatus = 0x09;
    internal const byte SwimWotf = 0x0A, SwimRotf = 0x0B, SwimFetch = 0x0C;

    /// <summary>The first byte of a SWIM status when the command went well.</summary>
    internal const byte SwimOk = 0x00;

    /// <summary>The first byte of a SWIM status while the ST-LINK is still at the command (its SWIM transfer not done).</summary>
    internal const byte SwimBusy = 0x01;

    /// <summary>
    /// The most bytes of one SWIM memory command: 6144, the ST-LINK's buffer (OpenOCD's STLINK_DATA_SIZE; stm8flash's
    /// default read size). The ST-LINK splits it into ROTF or WOTF commands of at most 255 bytes (UM0470 3.5.2) itself.
    /// </summary>
    public const int MaxSwimTransfer = 6144;

    /// <summary>The bytes of a memory read asked for at once here: 1 KB, so that a read can be cancelled between pieces.</summary>
    public const int SwimReadPiece = 1024;

    /// <summary>
    /// How long a SWIM command may keep the ST-LINK busy, in milliseconds of waits between its status requests: the
    /// longest, a read of <see cref="SwimReadPiece"/> bytes at the low speed bit format (22 SWIM clocks a bit at 8 MHz,
    /// UM0470 3.3.2, 11 bits a byte), takes about 35 ms.
    /// </summary>
    public const int SwimPatienceMilliseconds = 500;

    /// <summary>
    /// The SWIM version of the ST-LINK's firmware (<see cref="Version"/>), 0 when it has no SWIM: a V2's (the "S" of
    /// V2J37S7: TN1235, Firmware naming rules; V2J27S0 is a build with no SWIM); a V3's own number (only the STLINK-V3SET
    /// has SWIM, through its adapter board MB1440: TN1235 2.7). An ST-LINK/V2-1 (0483:374b, 3752: the one on Nucleo and
    /// Discovery boards) has no SWIM (TN1235 2.3): its two 6-bit numbers are its JTAG/SWD and mass storage versions; except
    /// the V2-1 of the STM8 boards, whose two numbers are its mass storage and SWIM versions, told apart by their values: a
    /// mass storage version up to 22 with SWIM 7, or from 25 with SWIM 7 to 12 (the facts of OpenOCD's version decoding,
    /// stlink_usb.c, GPL-2.0-or-later).
    /// </summary>
    public int SwimVersion => Version switch
    {
        { Hardware: >= 3 } v3 => v3.Swim,
        { ProductId: 0x374B or 0x3752 } v21 => IsStm8V21(v21) ? v21.Swim : 0,
        var v2 => v2.Swim,
    };

    /// <summary>The firmware as ST names it ("V2J37S7", "V3J7S1"; a V2-1's "V2J37M26", or an STM8 board's "V2M25S7").</summary>
    public string SwimFirmwareName => Version switch
    {
        { Hardware: < 3, ProductId: 0x374B or 0x3752 } v21 => IsStm8V21(v21)
            ? string.Create(CultureInfo.InvariantCulture, $"V2M{v21.Jtag}S{v21.Swim}")
            : string.Create(CultureInfo.InvariantCulture, $"V2J{v21.Jtag}M{v21.Swim}"),
        var v => v.ToString(),
    };

    private static bool IsStm8V21(StLinkVersion version) =>
        (version.Jtag <= 22 && version.Swim == 7) || (version.Jtag >= 25 && version.Swim is >= 7 and <= 12);

    /// <summary>The ST-LINK into its SWIM mode (0xF4 0x00), from the idle mode; no reply and no status.</summary>
    public void EnterSwim() => Command([SwimCommand, SwimEnterMode], []);

    /// <summary>The ST-LINK out of its SWIM mode, back to idle (0xF4 0x01): it lets go of the SWIM pin; no reply.</summary>
    public void ExitSwim() => Command([SwimCommand, SwimExit], []);

    /// <summary>
    /// The ST-LINK's RST pin (wired to the chip's NRST) held low (0xF4 0x07) or let go (0xF4 0x08). When it is not wired,
    /// nothing happens on the chip, and the ST-LINK says it went well all the same.
    /// </summary>
    public void SwimReset(bool hold) => Swim([SwimCommand, hold ? SwimResetLow : SwimResetHigh], hold ? "RST low" : "RST high");

    /// <summary>
    /// The SWIM entry sequence on the SWIM pin (0xF4 0x04: UM0470 3.2, the pin low, then four pulses at about 1 kHz and four
    /// at 2 kHz), after which the chip's SWIM is active and sends its synchronization frame; with no chip, or one whose SWIM
    /// does not answer, the status is not "OK".
    /// </summary>
    public void SwimActivate() => Swim([SwimCommand, SwimEntrySequence], "entry sequence");

    /// <summary>
    /// The SWIM's bit format, on the ST-LINK's side (0xF4 0x03, then 0 for the low speed format, 1 for the high speed one:
    /// UM0470 3.3). The chip's side is the HS bit of its SWIM_CSR, which must be changed first.
    /// </summary>
    public void SwimHighSpeed(bool high) => Swim([SwimCommand, SwimSpeed, high ? (byte)1 : (byte)0], high ? "high speed" : "low speed");

    /// <summary>
    /// The SWIM's system reset command, SRST (0xF4 0x05: UM0470 3.5.1): the chip resets, when SWIM_CSR's SWIM_DM is set; its
    /// SWIM stays active, unless SWIM_CSR's RST bit is set too, which turns the SWIM off.
    /// </summary>
    public void SwimSystemReset() => Swim([SwimCommand, SwimSrst], "SRST");

    /// <summary>
    /// The SWIM's communication reset (0xF4 0x06: UM0470 3.6, the SWIM pin held low for 128 SWIM clocks): the chip's SWIM
    /// starts its communication over, at the low speed bit format, and answers with its synchronization frame, by which the
    /// ST-LINK measures the chip's clock again.
    /// </summary>
    public void CommunicationReset() => Swim([SwimCommand, SwimCommunicationReset], "communication reset");

    /// <summary>
    /// Writes <paramref name="data"/> into the chip's memory from <paramref name="address"/> with the SWIM's WOTF, byte after
    /// byte in address order (0xF4 0x0A, the length in 2 bytes and the address in 4, both big-endian, then the first 8 bytes
    /// in the command block itself; the rest follows as data), in pieces of at most <see cref="MaxSwimTransfer"/> bytes.
    /// </summary>
    public void SwimWrite(uint address, ReadOnlySpan<byte> data)
    {
        Span<byte> block = stackalloc byte[CommandSize];
        for (var offset = 0; offset < data.Length; offset += MaxSwimTransfer)
        {
            var piece = data.Slice(offset, Math.Min(MaxSwimTransfer, data.Length - offset));
            SwimMemory(block, SwimWotf, address + (uint)offset, piece.Length);
            var inBlock = Math.Min(piece.Length, CommandSize - 8);
            piece[..inBlock].CopyTo(block[8..]);
            Command(block, piece[inBlock..], []);
            AwaitSwim("WOTF");
        }
    }

    /// <summary>
    /// Reads <paramref name="data"/>'s length of the chip's memory from <paramref name="address"/> with the SWIM's ROTF:
    /// the read into the ST-LINK's buffer (0xF4 0x0B, the length and the address as for a write), its status, then the bytes
    /// (0xF4 0x0C, whose reply they are), in pieces of at most <see cref="SwimReadPiece"/> bytes.
    /// </summary>
    public void SwimRead(uint address, Span<byte> data)
    {
        Span<byte> block = stackalloc byte[CommandSize];
        for (var offset = 0; offset < data.Length; offset += SwimReadPiece)
        {
            var piece = data.Slice(offset, Math.Min(SwimReadPiece, data.Length - offset));
            SwimMemory(block, SwimRotf, address + (uint)offset, piece.Length);
            Command(block[..8], []);
            AwaitSwim("ROTF");
            Command([SwimCommand, SwimFetch], piece);
        }
    }

    /// <summary>A memory command's block: the SWIM command, which one, the length (2 bytes) and the address (4), big-endian.</summary>
    private static void SwimMemory(Span<byte> block, byte command, uint address, int length)
    {
        block.Clear();
        block[0] = SwimCommand;
        block[1] = command;
        BinaryPrimitives.WriteUInt16BigEndian(block[2..], (ushort)length);
        BinaryPrimitives.WriteUInt32BigEndian(block[4..], address);
    }

    /// <summary>A SWIM command with no reply, then its status.</summary>
    private void Swim(ReadOnlySpan<byte> command, string name)
    {
        Command(command, []);
        AwaitSwim(name);
    }

    /// <summary>
    /// The status of the last SWIM command (0xF4 0x09, a 4-byte reply, its first byte the status), asked again while the
    /// ST-LINK is busy: at first every millisecond, then less often, for <see cref="SwimPatienceMilliseconds"/> in all.
    /// </summary>
    private void AwaitSwim(string name)
    {
        Span<byte> status = stackalloc byte[4];
        var waited = 0;
        for (var poll = 0; ; poll++)
        {
            Command([SwimCommand, SwimStatus], status);
            if (status[0] == SwimOk)
            {
                return;
            }

            if (status[0] != SwimBusy || waited >= SwimPatienceMilliseconds)
            {
                throw new SwimException(status[0], name);
            }

            var pause = poll < 8 ? 1 : Math.Min(1 << (poll - 7), 64);
            _sleep(pause);
            waited += pause;
        }
    }
}

/// <summary>
/// A SWIM command the ST-LINK answered with a status other than "OK", or that kept it busy too long
/// (<see cref="StillBusy"/>): <see cref="Status"/> is the status's first byte, <see cref="Command"/> what the command was.
/// </summary>
internal sealed class SwimException(byte status, string command)
    : IOException(string.Create(CultureInfo.InvariantCulture, $"the ST-LINK's SWIM {command} {Describe(status)}"))
{
    public byte Status { get; } = status;

    public string Command { get; } = command;

    /// <summary>True when the ST-LINK was still busy at the command after <see cref="StLinkClient.SwimPatienceMilliseconds"/>.</summary>
    public bool StillBusy => Status == StLinkClient.SwimBusy;

    /// <summary>
    /// What a status says: still busy; 4, which stm8flash's stlinkv2.c (GPL-2.0) notes as the chip not answering; any other
    /// by its number.
    /// </summary>
    private static string Describe(byte status) => status switch
    {
        StLinkClient.SwimBusy => "was still busy after half a second: the chip did not answer",
        4 => "got no answer from the chip, status 4",
        _ => string.Create(CultureInfo.InvariantCulture, $"failed with status {status}"),
    };
}
