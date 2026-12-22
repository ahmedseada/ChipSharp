using System.Runtime.InteropServices;

namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.SpiFrames"/>: the same packing, whose mistakes stop the program with
/// messages that need no heap.
/// </summary>
/// <remarks>
/// Frames of 8 and 16 bits are stored as they are. Another is a whole byte, or none below 8 bits, and the 1 to 7 bits above it.
/// Each of the two goes after the bits held, to the place in their byte that a power of two says (256 its first bit, 2 its
/// last), by a product with it, whose upper byte ends that byte and whose lower one begins the next: an AVR multiplies two bytes
/// in two cycles, and shifts by a number of bits known only at run time one bit at a time. The place times align, 2 to the 8
/// less those 1 to 7 bits, has the next place in its upper byte, or, below 2 there, is in the next byte the place itself.
/// </remarks>
[Substitute(typeof(ChipSharp.Hardware.SpiFrames))]
internal ref struct SpiFrames
{
    private readonly Span<byte> _buffer;
    private readonly int _bus;
    private readonly int _bits;
    private int _at;                           // the whole bytes in the buffer
    private int _left;                         // the frames still to come; -1: not counted
    private byte _held;                        // the bits after those bytes, at the top of a byte
    private ushort _place;                     // where in that byte the next bit goes: 256 (its first: none held) to 2

    public SpiFrames(int bus, int bits, Span<byte> buffer)
        : this(bus, bits, buffer, SpareBits.Last, 0) => _left = -1;

    public SpiFrames(int bus, int bits, Span<byte> buffer, SpareBits spare, int frames)
    {
        CheckBits(bits);
        if (buffer.Length < 3)
        {
            Runtime.Throw("System.ArgumentException", "SpiFrames needs a buffer of 3 bytes or more.", "buffer");
        }

        if (frames < 0)
        {
            Runtime.ThrowValue("The number of SPI frames is 0 or more.", "frames", frames);
        }

        _buffer = buffer;
        _bus = bus;
        _bits = bits;
        _at = 0;
        _left = frames;
        _held = 0;
        _place = (ushort)(256 >> (spare == SpareBits.First ? -(frames * bits) & 7 : 0));
    }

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
    /// The other way round: fills <paramref name="frames"/> with the frames that lie in <paramref name="bytes"/> where
    /// <see cref="Pack"/> puts as many, the spare bits skipped. <paramref name="bytes"/> has a byte more than they take, when
    /// they are not 8 or 16 bits.
    /// </summary>
    internal static void Unpack(int bits, ReadOnlySpan<byte> bytes, Span<ushort> frames, SpareBits spare)
    {
        var at = 0;
        if ((bits & 7) == 0)
        {
            for (var i = 0; i < frames.Length; i++)
            {
                var value = (ushort)bytes[at++];
                if (bits == 16)
                {
                    value = (ushort)((value << 8) | bytes[at++]);
                }

                frames[i] = value;
            }

            return;
        }

        // products again: past is 2 to the number of bits already taken from the byte at at, and lead 2 to the number of a
        // frame's bits above its whole byte. Two bytes times past have the next 8 bits in their upper byte
        var past = (ushort)(1 << (spare == SpareBits.First ? -(frames.Length * bits) & 7 : 0));
        var lead = (byte)(1 << (bits & 7));
        for (var i = 0; i < frames.Length; i++)
        {
            var next = (ushort)(((bytes[at] << 8) | bytes[at + 1]) * past);
            var value = (ushort)((next >> 8) * lead);
            value >>= 8;
            past = (ushort)(past * lead);
            if (past >= 256)
            {
                past >>= 8;
                at++;
            }

            if (bits > 8)
            {
                next = (ushort)(((bytes[at] << 8) | bytes[at + 1]) * past);
                value = (ushort)((value << 8) | (next >> 8));
                at++;
            }

            frames[i] = value;
        }
    }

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

    public void Write(scoped ReadOnlySpan<ushort> frames)
    {
        if (_left >= 0)
        {
            Count(frames.Length);
        }

        Put(frames);
    }

    public void End()
    {
        if (_left > 0)
        {
            Runtime.Throw("System.InvalidOperationException",
                "Fewer SPI frames were written than the number given: the last were not sent.", null);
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
            Runtime.ThrowValue("An SPI frame has 1 to 16 bits.", "bits", bits);
        }
    }

    private void Count(int frames)
    {
        if (frames > _left)
        {
            Runtime.Throw("System.InvalidOperationException",
                "More SPI frames were written than the number given: this Write sent none.", null);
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

/// <summary><see cref="ChipSharp.Hardware.SpareBits"/>, with its values.</summary>
[Substitute(typeof(ChipSharp.Hardware.SpareBits))]
internal enum SpareBits
{
    Last = 0,
    First = 1,
}
