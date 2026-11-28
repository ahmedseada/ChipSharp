using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using ChipSharp.Live;

namespace ChipSharp.Tests.Live;

/// <summary>
/// Bytecode images made for the live loader's tests, laid out as src/ChipSharp.Bytecode's format 2 has them: the 20-byte
/// header, the info block (15 fields, u16s in a SMALL image, else u32s: the ABI version first, the methods' count third,
/// the externals' fourth), no methods, the externals (6 bytes each: the ABI index, the packed signature), then text,
/// which the stand-in VM (<see cref="LiveFirmware.StandInVm"/>) prints: right after the externals, as long as the 12th
/// field (the constant data's size) says.
/// </summary>
internal static class LiveImages
{
    /// <summary>The signatures of void (int) and void (int, int), as an image packs them: 3 bits a value, the result's first.</summary>
    public const uint VoidInt = 1 << 3, VoidIntInt = (1 << 3) | (1 << 6);

    /// <summary>An image whose text is <paramref name="text"/>, calling <paramref name="externals"/> (ABI index, packed signature).</summary>
    public static byte[] Text(string text, ushort abi = 2, ushort version = 2, ushort flags = LiveImage.SmallFlag,
        (ushort Index, uint Signature)[]? externals = null, int padding = 0)
    {
        externals ??= [];
        var constants = Encoding.UTF8.GetBytes(text);
        var small = (flags & LiveImage.SmallFlag) != 0;
        var field = small ? 2 : 4;
        var table = LiveImage.HeaderSize + LiveImage.InfoFields * field;
        var data = table + 6 * externals.Length;
        var image = new byte[data + constants.Length + padding];
        "CSBC"u8.CopyTo(image);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(4), version);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(6), flags);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(8), (uint)image.Length);
        void Field(int index, uint value)
        {
            var at = image.AsSpan(LiveImage.HeaderSize + index * field);
            if (small)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(at, (ushort)value);
            }
            else
            {
                BinaryPrimitives.WriteUInt32LittleEndian(at, value);
            }
        }

        Field(0, abi);
        Field(3, (uint)externals.Length);
        Field(11, (uint)constants.Length);
        for (var i = 0; i < externals.Length; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(table + 6 * i), externals[i].Index);
            BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(table + 6 * i + 2), externals[i].Signature);
        }

        constants.CopyTo(image, data);
        for (var i = 0; i < padding; i++)
        {
            image[data + constants.Length + i] = (byte)(i * 7 + 1);
        }

        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(12), Crc32.Of(image.AsSpan(LiveImage.HeaderSize)));
        return image;
    }

    /// <summary>The image as C's initializer: "0x43, 0x53, ...".</summary>
    public static string CArray(byte[] image) =>
        string.Join(", ", image.Select(b => string.Create(CultureInfo.InvariantCulture, $"0x{b:x2}")));

    /// <summary>
    /// The frames of an upload of <paramref name="image"/> as the host sends them, seq from 1: hello, begin, the writes
    /// (<paramref name="chunk"/> bytes each), verify, run (unless <paramref name="run"/> is false). <paramref name="damage"/>
    /// damages the frames whose index it gives (a bit of their CRC flipped), as a noisy line would.
    /// </summary>
    public static List<byte[]> Upload(byte[] image, int chunk, bool run = true, Func<int, bool>? damage = null)
    {
        var frames = new List<(byte Type, byte[] Payload)> { (LiveProtocol.Hello, []), (LiveProtocol.Begin, LiveProtocol.Number((uint)image.Length)) };
        for (var offset = 0; offset < image.Length; offset += chunk)
        {
            frames.Add((LiveProtocol.Write, LiveProtocol.WritePayload((uint)offset, image.AsSpan(offset, Math.Min(chunk, image.Length - offset)))));
        }

        frames.Add((LiveProtocol.Verify, []));
        if (run)
        {
            frames.Add((LiveProtocol.Run, []));
        }

        return [.. frames.Select((frame, i) =>
        {
            var bytes = LiveProtocol.Encode(frame.Type, (byte)(i + 1), frame.Payload);
            if (damage?.Invoke(i) == true)
            {
                bytes[^1] ^= 0x40;
            }

            return bytes;
        })];
    }

    /// <summary>One frame, seq <paramref name="seq"/>.</summary>
    public static byte[] Frame(byte type, byte seq, byte[]? payload = null) => LiveProtocol.Encode(type, seq, payload ?? []);

    /// <summary>The frames and the console text in what the chip sent.</summary>
    public static (List<LiveFrame> Frames, string Text) Split(byte[] sent)
    {
        var frames = new List<LiveFrame>();
        var text = new List<byte>();
        new LiveStreamParser().Feed(sent, bytes => text.AddRange(bytes.ToArray()), frames.Add);
        return (frames, Encoding.UTF8.GetString([.. text]));
    }

    /// <summary>"a#1 i#2 n#3(6)": the answers' types, seqs and naks' reasons, for asserts.</summary>
    public static string Answers(IEnumerable<LiveFrame> frames) => string.Join(" ", frames.Select(frame =>
        string.Create(CultureInfo.InvariantCulture, $"{(char)frame.Type}#{frame.Seq}") +
        (frame.Type == LiveProtocol.Nak ? string.Create(CultureInfo.InvariantCulture, $"({frame.Payload[0]})") : "")));
}
