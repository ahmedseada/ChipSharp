using System.Buffers.Binary;
using System.Globalization;

namespace ChipSharp.Live;

/// <summary>
/// The live loader's protocol: how <c>chipsharp run --live</c> uploads a program in ChipSharp's bytecode to the
/// interpreter firmware, over the board's console serial link (the Pico's UART0, the Uno's, STM8S103's and CH32V003's
/// USART, the ESP32-C5's USB Serial/JTAG), while the program before runs and writes its console text on the same link.
/// The chip's side is src/ChipSharp.Runtime.Shared/chipsharp_live.c, with the same constants (chipsharp_live.h).
/// </summary>
/// <remarks>
/// <para>
/// Every message is a frame, little-endian:
/// <code>
/// FF 43 53 4C   type   seq   length (u16)   payload (length bytes)   CRC-32 (u32) of type, seq, length and payload
/// </code>
/// The start, 0xFF then "CSL", cannot come from the program's console text by accident: Console.Write writes UTF-8,
/// which never has a 0xFF byte (nor does text typed at a terminal, the program's console input); a program that writes
/// raw bytes to the console's UART would have to write these four and a frame with a good CRC-32 (IEEE 802.3, zlib's).
/// So frames and text share the link: <see cref="LiveStreamParser"/> takes the frames out of what the chip sends, and
/// the rest is the program's console output; the chip passes the bytes that are not frames to the program's
/// Console.Read.
/// </para>
/// <para>
/// The host sends a command and waits for the answer with the same seq before it sends the next: so the chip never gets
/// more than one frame at a time, which its receive buffer holds while it writes flash (the RP2040 erases with
/// interrupts off). With no answer in time (<see cref="LiveUploader.AnswerTimeout"/>), or a nak that says the frame was
/// damaged, the host sends the command again. The commands (host to chip) and their answers:
/// <list type="table">
/// <item><term><see cref="Hello"/> 'H'</term><description><see cref="Info"/> 'i': what the loader is and has
/// (<see cref="LiveInfo"/>: the protocol version, the store, the largest write and image, the firmware's ABI, the
/// program that runs)</description></item>
/// <item><term><see cref="Begin"/> 'B', the image's length (u32)</term><description><see cref="Ack"/> 'a', or
/// <see cref="Nak"/> 'n' (the image is larger than the store's slots)</description></item>
/// <item><term><see cref="Write"/> 'W', its offset (u32) and bytes</term><description>ack with the bytes received so far
/// (u32). The writes go in order, from offset 0; the write before sent again (its answer lost) is taken, not
/// written twice</description></item>
/// <item><term><see cref="Verify"/> 'V'</term><description>ack once the image is whole, its CRC right and the firmware
/// can run it (its format, its ABI, every external and opcode it needs); else a nak that says which</description></item>
/// <item><term><see cref="Run"/> 'R'</term><description>ack, then the program verified starts in place of the one
/// before (with none verified, the one there is starts again)</description></item>
/// <item><term><see cref="Stop"/> 'S'</term><description>ack, then the program stops until a run</description></item>
/// </list>
/// A nak's payload is the reason (<see cref="LiveNak.Reason"/>, u8) and a number that goes with it (u32). The program
/// before runs on during an upload, and stays when anything fails: the chip keeps an upload in the slot of its store the
/// program is not in, writes the slot's first bytes last (once run commits it), and so never runs, nor starts after a
/// reset with, an image half written.
/// </para>
/// </remarks>
public static class LiveProtocol
{
    /// <summary>The protocol version this host speaks (<see cref="LiveInfo.Protocol"/>).</summary>
    public const byte Version = 1;

    /// <summary>A frame's first four bytes: 0xFF, 'C', 'S', 'L'.</summary>
    public static ReadOnlySpan<byte> Start => [0xFF, 0x43, 0x53, 0x4C];

    /// <summary>The bytes a frame has besides its payload: the start, type, seq, length and the CRC.</summary>
    public const int Overhead = 12;

    /// <summary>The longest payload this host takes in a frame from the chip (the chip's are 24 bytes at most).</summary>
    public const int MaxAnswerPayload = 1024;

    public const byte Hello = (byte)'H';
    public const byte Begin = (byte)'B';
    public const byte Write = (byte)'W';
    public const byte Verify = (byte)'V';
    public const byte Run = (byte)'R';
    public const byte Stop = (byte)'S';

    public const byte Ack = (byte)'a';
    public const byte Nak = (byte)'n';
    public const byte Info = (byte)'i';

    /// <summary>The frame of a message: the start, the type, seq, the payload's length, the payload and the CRC.</summary>
    public static byte[] Encode(byte type, byte seq, ReadOnlySpan<byte> payload)
    {
        if (payload.Length > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(payload), "A frame carries at most 65535 bytes.");
        }

        var frame = new byte[Overhead + payload.Length];
        Start.CopyTo(frame);
        frame[4] = type;
        frame[5] = seq;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(6), (ushort)payload.Length);
        payload.CopyTo(frame.AsSpan(8));
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(8 + payload.Length), Crc32.Of(frame.AsSpan(4, 4 + payload.Length)));
        return frame;
    }

    /// <summary>A write's payload: the offset in the image, then the bytes.</summary>
    public static byte[] WritePayload(uint offset, ReadOnlySpan<byte> bytes)
    {
        var payload = new byte[4 + bytes.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, offset);
        bytes.CopyTo(payload.AsSpan(4));
        return payload;
    }

    /// <summary>A u32's four bytes, little-endian: begin's payload.</summary>
    public static byte[] Number(uint value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        return bytes;
    }

    /// <summary>"hello", "write": a type's name, for messages.</summary>
    public static string Name(byte type) => type switch
    {
        Hello => "hello",
        Begin => "begin",
        Write => "write",
        Verify => "verify",
        Run => "run",
        Stop => "stop",
        Ack => "ack",
        Nak => "nak",
        Info => "info",
        _ => string.Create(CultureInfo.InvariantCulture, $"0x{type:x2}"),
    };
}

/// <summary>A frame: its type, seq and payload.</summary>
public sealed record LiveFrame(byte Type, byte Seq, byte[] Payload)
{
    /// <summary>The u32 at <paramref name="offset"/> of the payload (an ack's count, a nak's number).</summary>
    public uint Number(int offset = 0) =>
        Payload.Length >= offset + 4 ? BinaryPrimitives.ReadUInt32LittleEndian(Payload.AsSpan(offset)) : 0;

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{LiveProtocol.Name(Type)} #{Seq} ({Payload.Length} bytes)");
}

/// <summary>Where the chip keeps an uploaded program (<see cref="LiveInfo.Store"/>).</summary>
public enum LiveStoreKind
{
    Ram = 0,
    Flash = 1,
    Eeprom = 2,
}

/// <summary>What runs on the chip (<see cref="LiveInfo.State"/>).</summary>
public enum LiveState
{
    NoProgram = 0,
    Running = 1,
    Stopped = 2,
}

/// <summary>Where the program that runs came from (<see cref="LiveInfo.Source"/>).</summary>
public enum LiveProgramSource
{
    None = 0,
    Uploaded = 1,
    BuiltIn = 2,
}

/// <summary>
/// The answer to hello: the loader's protocol version, its store (kind; the most bytes a write carries; the largest
/// image), the ABI version the firmware's VM runs (0: any), and the program that runs (its state, where it came from,
/// its length and the CRC in its header).
/// </summary>
public sealed record LiveInfo(byte Protocol, LiveStoreKind Store, int MaxWrite, uint Capacity, uint Abi, LiveState State,
    LiveProgramSource Source, uint ProgramLength, uint ProgramCrc)
{
    /// <summary>The info's 24-byte payload as the chip sends it; null when it is too short.</summary>
    public static LiveInfo? Parse(ReadOnlySpan<byte> payload) => payload.Length < 24
        ? null
        : new LiveInfo(payload[0], (LiveStoreKind)payload[1], BinaryPrimitives.ReadUInt16LittleEndian(payload[2..]),
            BinaryPrimitives.ReadUInt32LittleEndian(payload[4..]), BinaryPrimitives.ReadUInt32LittleEndian(payload[8..]),
            (LiveState)payload[12], (LiveProgramSource)payload[13], BinaryPrimitives.ReadUInt32LittleEndian(payload[16..]),
            BinaryPrimitives.ReadUInt32LittleEndian(payload[20..]));

    /// <summary>"flash" / "EEPROM" / "RAM".</summary>
    public string StoreName => Store switch
    {
        LiveStoreKind.Flash => "flash",
        LiveStoreKind.Eeprom => "EEPROM",
        _ => "RAM",
    };
}

/// <summary>Why the chip refused a command: a nak's reason and number (chipsharp_live.h's CHIPSHARP_LIVE_NAK_...).</summary>
public sealed record LiveNak(byte Reason, uint Number)
{
    /// <summary>The frame's CRC was wrong: the command is sent again.</summary>
    public const byte Frame = 1;

    /// <summary>The frame carries more than the loader takes (number: the most a write carries).</summary>
    public const byte Size = 2;

    /// <summary>The loader has no such command.</summary>
    public const byte Command = 3;

    /// <summary>Not now: a write or verify without a begin, a verify with bytes missing (number: the bytes received).</summary>
    public const byte Order = 4;

    /// <summary>The image is larger than the store's slots (number: the largest it takes).</summary>
    public const byte TooBig = 5;

    /// <summary>A write that is not the next (number: the offset expected).</summary>
    public const byte Offset = 6;

    /// <summary>The store could not be written (number: the offset in the slot).</summary>
    public const byte Store = 7;

    /// <summary>Not a ChipSharp bytecode image: no "CSBC".</summary>
    public const byte Magic = 8;

    /// <summary>The image's header gives another length than begin did (number: the header's).</summary>
    public const byte Length = 9;

    /// <summary>The image's CRC is wrong (number: the CRC of what arrived).</summary>
    public const byte Crc = 10;

    /// <summary>The firmware cannot run the image (number: a refusal, <see cref="RefusedFormat"/> and the others, | detail &lt;&lt; 16).</summary>
    public const byte Refused = 11;

    /// <summary>Run, with no program to run.</summary>
    public const byte Nothing = 12;

    /// <summary>A refusal: a format version the loader does not read (detail: it), or an image without an info block.</summary>
    public const ushort RefusedFormat = 1;

    /// <summary>A refusal: compiled for a later ABI than the firmware's (detail: the image's ABI version).</summary>
    public const ushort RefusedAbi = 2;

    /// <summary>A refusal: an external not in the ABI's stable list (detail: its index in the image's table).</summary>
    public const ushort RefusedExternal = 3;

    /// <summary>A refusal: an external the firmware does not have (detail: its index in the ABI).</summary>
    public const ushort RefusedMissing = 4;

    /// <summary>A refusal: an opcode the firmware does not have (detail: the opcode).</summary>
    public const ushort RefusedOpcode = 5;

    /// <summary>A refusal: an external the firmware has with another signature (detail: its index in the ABI).</summary>
    public const ushort RefusedSignature = 6;

    /// <summary>A nak's payload; null when it is too short.</summary>
    public static LiveNak? Parse(ReadOnlySpan<byte> payload) =>
        payload.Length < 5 ? null : new LiveNak(payload[0], BinaryPrimitives.ReadUInt32LittleEndian(payload[1..]));

    /// <summary>True when the firmware cannot run the image: re-flashing the interpreter firmware is what helps.</summary>
    public bool IsRefusal => Reason == Refused;

    /// <summary>What the nak says, in words.</summary>
    public string Describe() => Reason switch
    {
        Frame => "the frame arrived damaged",
        Size => Text($"the frame carries more than the loader takes ({Number} bytes a write)"),
        Command => Text($"the loader has no command {LiveProtocol.Name((byte)Number)}"),
        Order => Text($"the loader did not expect it then ({Number} bytes received)"),
        TooBig => Text($"the program is larger than the board keeps: {Number} bytes at most"),
        Offset => Text($"the write is not the next one (the loader expected offset {Number})"),
        Store => Text($"the board's store could not be written (at byte {Number} of the slot)"),
        Magic => "it is not a ChipSharp bytecode image (no \"CSBC\" at its start)",
        Length => Text($"its header gives another length ({Number} bytes) than was sent"),
        Crc => Text($"its CRC is wrong (what arrived has 0x{Number:x8}): it arrived damaged"),
        Refused => Refusal(),
        Nothing => "there is no program on the board to run",
        _ => Text($"reason {Reason} ({Number})"),
    };

    private string Refusal()
    {
        var detail = Number >> 16;
        return (ushort)Number switch
        {
            RefusedFormat => Text($"the firmware does not read bytecode format version {detail}"),
            RefusedAbi => Text($"the program was compiled for ABI version {detail}, which the firmware does not run"),
            RefusedExternal => Text($"the program calls a runtime function that is not in the ABI (external {detail} of its table)"),
            RefusedMissing => Text($"the program calls a runtime function the firmware does not have (ABI index {detail})"),
            RefusedOpcode => Text($"the program has an opcode the firmware does not have (0x{detail:x2})"),
            RefusedSignature => Text($"the program calls a runtime function the firmware has with other parameters (ABI index {detail})"),
            _ => Text($"the firmware cannot run it (its VM says {Number})"),
        };
    }

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}

/// <summary>CRC-32 as IEEE 802.3 and zlib's crc32 have it: reflected, polynomial 0xEDB88320, from and to all ones.</summary>
public static class Crc32
{
    private static readonly uint[] Table = MakeTable();

    public static uint Of(ReadOnlySpan<byte> bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in bytes)
        {
            crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        return ~crc;
    }

    private static uint[] MakeTable()
    {
        var table = new uint[256];
        for (var n = 0u; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }
}
