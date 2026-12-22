using System.Runtime.InteropServices;

namespace ChipSharp.Hardware;

/// <summary>
/// Frames of 1 to 16 bits on an SPI bus, for parts whose frames are not bytes: a display with a data/command bit before each
/// byte (9 bits), a converter (10, 12), a chain of shift registers. SPI marks no frames on the wire, so they go out one after
/// another, each the most significant bit first, as the bits of <see cref="Spi.Write"/>'s bytes, on every chip with
/// <see cref="Spi"/>. Open the bus, make one over a small buffer, and drive the part's chip select around the frames: low
/// before the first, high after <see cref="End"/>.
/// <code>
/// Span&lt;byte&gt; buffer = stackalloc byte[16];                     // on the stack
/// var frames = new SpiFrames(bus: 0, bits: 9, buffer);          // a display's: a command is 0 and a byte, data 1 and a byte
/// Pin.Write(17, false);
/// frames.Write(command);
/// frames.Write(256 + value);                                    // 256: the ninth bit
/// frames.End();
/// Pin.Write(17, true);
///
/// // a 10-bit DAC whose register has 16 bits: one frame of 12, and the 4 spare bits before it
/// var word = new SpiFrames(bus: 0, bits: 12, buffer, SpareBits.First, frames: 1);
/// </code>
/// Frames that are all there already go in one call: <see cref="Spi.WriteFrames(int, int, ReadOnlySpan{ushort})"/>, or
/// <see cref="Spi.TransferFrames"/> for a part that answers. This is for frames that come one by one.
/// </summary>
/// <remarks>
/// <para>
/// <b>Spare bits.</b> The bus sends whole bytes, so when the frames do not fill the last one, 1 to 7 zeros go out too, before
/// the first frame or after the last (<see cref="SpareBits"/>): the part must not mind them there. 8 frames of any size have
/// none, nor have frames of 8 or 16 bits.
/// </para>
/// <para>
/// <b>Before the first</b> they are sent before anything else, so the number of frames is given at the start. Writing more is a
/// mistake that stops the program at that <see cref="Write(int)"/>, none of whose frames is sent; writing fewer, at
/// <see cref="End"/>, which sends no more: an InvalidOperationException, as the frames would come shifted. Frames already gone
/// (a full buffer is sent) stay gone.
/// </para>
/// <para>
/// <b>Never forget <see cref="End"/></b>: frames wait in the buffer until it is full, and what still waits is lost without
/// it. Nothing can notice that.
/// </para>
/// <para>
/// A ref struct, no heap. One made with <c>default</c> takes no frames: the first Write stops the program as one too
/// many does. What comes back from the part is dropped. On .NET <see cref="Pack"/> works, and sending throws
/// <see cref="PlatformNotSupportedException"/>.
/// </para>
/// </remarks>
public ref struct SpiFrames
{
    // ChipSharp.Library's SpiFrames is what a chip runs: keep the two the same (its remarks say how the bits are placed)

    private readonly Span<byte> _buffer;
    private readonly int _bus;
    private readonly int _bits;
    private int _at;                           // the whole bytes in the buffer
    private int _left;                         // the frames still to come; -1: not counted
    private byte _held;                        // the bits after those bytes, at the top of a byte
    private ushort _place;                     // where in that byte the next bit goes: 256 (its first: none held) to 2

    /// <summary>
    /// Frames of <paramref name="bits"/> bits (1 to 16) for the part on <paramref name="bus"/>, which <see cref="Spi.Open"/>
    /// sets up, as many as are written, their spare bits after the last. They wait in <paramref name="buffer"/>, 3 bytes or
    /// more of the caller's own (16 suit; more make fewer and longer transfers), until it is full or <see cref="End"/>.
    /// Sends nothing yet.
    /// </summary>
    public SpiFrames(int bus, int bits, Span<byte> buffer)
        : this(bus, bits, buffer, SpareBits.Last, 0) => _left = -1;

    /// <summary>
    /// The same for exactly <paramref name="frames"/> frames (0 or more), their spare bits where <paramref name="spare"/>
    /// says. When all are sent, make another for the next ones.
    /// </summary>
    public SpiFrames(int bus, int bits, Span<byte> buffer, SpareBits spare, int frames)
    {
        CheckBits(bits);
        if (buffer.Length < 3)
        {
            throw new ArgumentException("SpiFrames needs a buffer of 3 bytes or more.", nameof(buffer));
        }

        if (frames < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(frames), frames, "The number of SPI frames is 0 or more.");
        }

        _buffer = buffer;
        _bus = bus;
        _bits = bits;
        _at = 0;
        _left = frames;
        _held = 0;
        _place = (ushort)(256 >> (spare == SpareBits.First ? -(frames * bits) & 7 : 0));
    }

    /// <summary>
    /// Only packs: puts <paramref name="frames"/>, of <paramref name="bits"/> bits each (1 to 16), into
    /// <paramref name="bytes"/> as the bus sends them, the spare bits where <paramref name="spare"/> says, and returns how
    /// many bytes that is: 9 for 8 frames of 9 bits. For frames that are sent more than once: pack them, then
    /// <see cref="Spi.Write"/> the bytes. <paramref name="bytes"/> may be the frames' own memory
    /// (<c>MemoryMarshal.AsBytes(frames)</c>); one too short stops the program with an IndexOutOfRangeException. It runs on
    /// .NET too.
    /// </summary>
    public static int Pack(int bits, ReadOnlySpan<ushort> frames, Span<byte> bytes, SpareBits spare = SpareBits.Last)
    {
        CheckBits(bits);
        byte held = 0;
        var place = (ushort)(256 >> (spare == SpareBits.First ? -(frames.Length * bits) & 7 : 0));
        var count = Append(bits, frames, bytes, 0, ref held, ref place);
        if (place != 256)
        {
            bytes[count++] = held;
        }

        return count;
    }

    /// <summary>
    /// One frame: the lowest bits of <paramref name="frame"/>, as many as a frame has, the most significant first. The bits
    /// above them are ignored.
    /// </summary>
    public void Write(int frame)
    {
        if (_left >= 0)
        {
            Count(1);
        }

        if (_at + 3 > _buffer.Length)
        {
            Send();
        }

        var one = (ushort)frame;
        _at = Append(_bits, MemoryMarshal.CreateReadOnlySpan(in one, 1), _buffer, _at, ref _held, ref _place);
    }

    /// <summary>A frame for each of <paramref name="frames"/>, as <see cref="Write(int)"/> takes it.</summary>
    public void Write(params ReadOnlySpan<ushort> frames)
    {
        if (_left >= 0)
        {
            Count(frames.Length);
        }

        Put(frames);
    }

    /// <summary>
    /// Sends what still waits, and the spare bits when they come last. The last bit is out when it returns, so the chip select
    /// may go high right after. One made for any number of frames can then begin again.
    /// </summary>
    public void End()
    {
        if (_left > 0)
        {
            throw new InvalidOperationException("Fewer SPI frames were written than the number given: the last were not sent.");
        }

        if (_place != 256)
        {
            _buffer[_at++] = _held;                                    // Put leaves room for it
            _held = 0;
            _place = 256;
        }

        Send();
    }

    private static void CheckBits(int bits)
    {
        if (bits < 1 || bits > 16)
        {
            throw new ArgumentOutOfRangeException(nameof(bits), bits, "An SPI frame has 1 to 16 bits.");
        }
    }

    private void Count(int frames)
    {
        if (frames > _left)
        {
            throw new InvalidOperationException("More SPI frames were written than the number given: this Write sent none.");
        }

        _left -= frames;
    }

    /// <summary>Frames into the buffer, which is sent each time it has no room for one more and the bits held.</summary>
    private void Put(scoped ReadOnlySpan<ushort> frames)
    {
        while (frames.Length != 0)
        {
            var room = (_buffer.Length - _at - 1) >> 1;                // a frame takes 2 bytes at most
            if (room <= 0)
            {
                Send();
                continue;
            }

            var now = frames.Length < room ? frames.Length : room;
            _at = Append(_bits, frames[..now], _buffer, _at, ref _held, ref _place);
            frames = frames[now..];
        }
    }

    private void Send()
    {
        if (_at != 0)
        {
            Spi.Write(_bus, _buffer[.._at]);
            _at = 0;
        }
    }

    /// <summary>
    /// Puts <paramref name="frames"/> into <paramref name="bytes"/> from <paramref name="at"/> on, after the bits held, and
    /// returns where the next whole byte goes. Writes only bytes that are full, so at most 2 for each frame, after reading it.
    /// </summary>
    private static int Append(int bits, scoped ReadOnlySpan<ushort> frames, scoped Span<byte> bytes, int at, ref byte heldBits,
        ref ushort nextPlace)
    {
        var align = (byte)(256 >> (bits & 7));
        if (align == 0)
        {
            for (var i = 0; i < frames.Length; i++)
            {
                var frame = frames[i];
                if (bits == 16)
                {
                    bytes[at++] = (byte)(frame >> 8);
                }

                bytes[at++] = (byte)frame;
            }

            return at;
        }

        var held = heldBits;
        var place = nextPlace;
        for (var i = 0; i < frames.Length; i++)
        {
            // the 1 to 7 bits above the frame's whole byte, or all it has; the bits above its size fall out
            var frame = frames[i];
            var split = (ushort)((byte)((bits > 8 ? frame >> 8 : frame) * align) * place);
            var next = (ushort)(place * align);
            held |= (byte)(split >> 8);
            place = (ushort)(next >> 8);
            if (place < 2)
            {
                bytes[at++] = held;
                held = (byte)split;
                place = next;
            }

            if (bits > 8)
            {
                split = (ushort)((byte)frame * place);
                bytes[at++] = (byte)(held | (split >> 8));
                held = (byte)split;
            }
        }

        heldBits = held;
        nextPlace = place;
        return at;
    }
}

/// <summary>
/// Where the 1 to 7 spare bits go when an SPI bus's frames do not fill whole bytes (<see cref="SpiFrames"/>). The part's
/// datasheet says which it takes; one that counts the clocks takes neither, and needs frames that fill whole bytes.
/// </summary>
public enum SpareBits
{
    /// <summary>
    /// After the last frame, as zeros: for a part that drops an unfinished frame when its chip select goes high, as display
    /// controllers do (ILI9341 datasheet V1.11, 7.1.11; ST7789VW V1.0, 8.5), or that takes the first bits and ignores the
    /// rest (MCP4822, DS20002249B, 5.2: "Any clocks after the first 16th clock will be ignored").
    /// </summary>
    Last = 0,

    /// <summary>
    /// Before the first frame, as zeros: for a part that shifts every bit in and keeps the last ones when its latch or chip
    /// select goes high: a chain of 74HC595 (SN74HC595, SCLS041J, 8.1 and table 8-1), a converter whose shift register is
    /// longer than its frame (TLC5615, SLAS142E, figure 11: 4 dummy bits, then the 12 of a frame). Not for a part that takes
    /// the first bits after its select (the display controllers, the MCP4822).
    /// </summary>
    First = 1,
}
