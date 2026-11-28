using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using ChipSharp.Live;

namespace ChipSharp.Tests.Live;

/// <summary>
/// Bytecode images made for the live loader's tests (until the interpreter's emitter makes real ones), laid out as
/// src/ChipSharp.Bytecode's format has them: the 20-byte header, the 104-byte info block (its ABI version at 22, its
/// externals' count at 28, the constant data's offset and size at 44 and 48, the externals table's offset at 96, their
/// signatures' offset and size at 116 and 120), the externals table, the signatures, then the constant data: text, which
/// the stand-in VM (<see cref="LiveFirmware.StandInVm"/>) prints.
/// </summary>
internal static class LiveImages
{
    /// <summary>An image whose constant data is <paramref name="text"/>, calling <paramref name="externals"/> (ABI index, signature).</summary>
    public static byte[] Text(string text, ushort abi = 1, ushort version = 1, ushort flags = 0,
        (ushort Index, string Signature)[]? externals = null, int padding = 0)
    {
        externals ??= [];
        var constants = Encoding.UTF8.GetBytes(text);
        var signatures = externals.SelectMany(external => Encoding.ASCII.GetBytes(external.Signature + "\0")).ToArray();
        var table = BytecodeImage.InfoEnd;
        var signatureStart = table + 4 * externals.Length;
        var data = signatureStart + signatures.Length;
        var image = new byte[data + constants.Length + padding];
        "CSBC"u8.CopyTo(image);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(4), version);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(6), flags);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(8), (uint)image.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(20), 104);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(22), abi);
        image[24] = 4;
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(28), (ushort)externals.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(44), (uint)data);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(48), (uint)constants.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(96), (uint)table);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(116), (uint)signatureStart);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(120), (uint)signatures.Length);
        for (var i = 0; i < externals.Length; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(table + 4 * i), externals[i].Index);
        }

        signatures.CopyTo(image, signatureStart);
        constants.CopyTo(image, data);
        for (var i = 0; i < padding; i++)
        {
            image[data + constants.Length + i] = (byte)(i * 7 + 1);
        }

        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(12), Crc32.Of(image.AsSpan(BytecodeImage.HeaderSize)));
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
