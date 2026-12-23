using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace ChipSharp.Tests.Components;

/// <summary>
/// The pictures chipsim's displays write (src/ChipSharp.Simulators/Devices/Picture.cs: 8-bit RGB, every row unfiltered,
/// each pixel of the panel <c>zoom</c> pixels of the file a side), read back a pixel of the panel each, as 0xRRGGBB.
/// </summary>
internal static class PartPictures
{
    public static int[,] Read(string path, int zoom)
    {
        var png = File.ReadAllBytes(path);
        Assert.True(png.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }), $"{path} is no PNG");
        var at = 8;
        byte[] header = [];
        var data = new MemoryStream();
        while (at + 8 <= png.Length)
        {
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(at));
            var type = Encoding.ASCII.GetString(png, at + 4, 4);
            if (type == "IHDR")
            {
                header = png.AsSpan(at + 8, length).ToArray();
            }
            else if (type == "IDAT")
            {
                data.Write(png.AsSpan(at + 8, length));
            }

            at += 12 + length;
        }

        var width = (int)BinaryPrimitives.ReadUInt32BigEndian(header);
        var height = (int)BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(4));
        Assert.Equal((8, 2, 0), (header[8], header[9], header[12]));   // 8-bit RGB, not interlaced
        data.Position = 0;
        using var zlib = new ZLibStream(data, CompressionMode.Decompress);
        using var raw = new MemoryStream();
        zlib.CopyTo(raw);
        var bytes = raw.ToArray();
        var stride = 1 + 3 * width;
        Assert.Equal(stride * height, bytes.Length);
        var pixels = new int[width / zoom, height / zoom];
        for (var y = 0; y < height / zoom; y++)
        {
            var row = y * zoom * stride;
            Assert.Equal(0, bytes[row]);   // no filter
            for (var x = 0; x < width / zoom; x++)
            {
                var i = row + 1 + 3 * x * zoom;
                pixels[x, y] = bytes[i] << 16 | bytes[i + 1] << 8 | bytes[i + 2];
            }
        }

        return pixels;
    }

    /// <summary>The picture turned half round.</summary>
    public static int[,] Turned(int[,] picture)
    {
        var (width, height) = (picture.GetLength(0), picture.GetLength(1));
        var turned = new int[width, height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                turned[width - 1 - x, height - 1 - y] = picture[x, y];
            }
        }

        return turned;
    }

    /// <summary>Null when both hold the same pixels; else the first that differs.</summary>
    public static string? Difference(int[,] expected, int[,] actual)
    {
        if (expected.GetLength(0) != actual.GetLength(0) || expected.GetLength(1) != actual.GetLength(1))
        {
            return $"{actual.GetLength(0)}x{actual.GetLength(1)}, not {expected.GetLength(0)}x{expected.GetLength(1)}";
        }

        for (var y = 0; y < expected.GetLength(1); y++)
        {
            for (var x = 0; x < expected.GetLength(0); x++)
            {
                if (expected[x, y] != actual[x, y])
                {
                    return $"({x}, {y}) is {actual[x, y]:X6}, not {expected[x, y]:X6}";
                }
            }
        }

        return null;
    }
}
