using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace ChipSharp.Simulators.Devices;

/// <summary>
/// What a simulated display shows, as a PNG file (SpiParts: --spi 0=pcd8544@PB2,PB1,PB0=screen.png), to look at or to
/// compare: 8 bits each of red, green and blue, no filter (PNG, W3C Recommendation, 2nd edition, 10 November 2003,
/// sections 5 and 11): tools/rp2040-sim/devices/picture.mjs in C#. Its pixels are the same as the Node.js simulators';
/// its compressed bytes may differ (another zlib), which a PNG reader does not see.
/// </summary>
public static class Picture
{
    private static readonly uint[] Crcs = MakeCrcs();

    /// <summary>Writes a picture of width by height pixels, each as pixel(x, y) gives it, 0xRRGGBB, zoom pixels a side in the file.</summary>
    public static void WritePng(string path, int width, int height, Func<int, int, int> pixel, int zoom = 1)
    {
        ArgumentNullException.ThrowIfNull(pixel);
        using var raw = new MemoryStream();
        for (var y = 0; y < height; y++)
        {
            var row = new byte[1 + (3 * width * zoom)];
            for (var x = 0; x < width; x++)
            {
                var color = pixel(x, y);
                for (var i = 0; i < zoom; i++)
                {
                    var at = 1 + (3 * ((x * zoom) + i));
                    row[at] = (byte)(color >> 16);
                    row[at + 1] = (byte)(color >> 8);
                    row[at + 2] = (byte)color;
                }
            }

            for (var i = 0; i < zoom; i++)
            {
                raw.Write(row);
            }
        }

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            raw.Position = 0;
            raw.CopyTo(zlib);
        }

        var header = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(header, (uint)(width * zoom));
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), (uint)(height * zoom));
        header[8] = 8; // bit depth
        header[9] = 2; // truecolour
        using var file = File.Create(path);
        file.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Chunk(file, "IHDR", header);
        Chunk(file, "IDAT", compressed.ToArray());
        Chunk(file, "IEND", []);
    }

    private static void Chunk(Stream file, string type, byte[] data)
    {
        var bytes = Encoding.Latin1.GetBytes(type).Concat(data).ToArray();
        var crc = 0xFFFFFFFFu;
        foreach (var value in bytes)
        {
            crc = Crcs[(crc ^ value) & 0xFF] ^ (crc >> 8);
        }

        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(word, (uint)data.Length);
        file.Write(word);
        file.Write(bytes);
        BinaryPrimitives.WriteUInt32BigEndian(word, crc ^ 0xFFFFFFFFu);
        file.Write(word);
    }

    private static uint[] MakeCrcs()
    {
        var crcs = new uint[256];
        for (var n = 0u; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            }

            crcs[n] = c;
        }

        return crcs;
    }
}
