using System.IO.Compression;
using ChipSharp.Components;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// A disk image as a block device, for <see cref="Fat{TDevice}"/> on .NET: the image's bytes, read and written in
/// 512-byte blocks, as an SD card's are. The images are the ones in FatImages (made by mkfs.fat, mformat and mtools:
/// FatImages/make-images.sh), decompressed into memory. <see cref="Counts"/> (shared by every copy, as the volume holds
/// one) counts the reads and writes and can make them fail from the Nth on, as a card that stops answering does.
/// </summary>
internal readonly struct FatImageDevice : IBlockDevice
{
    public FatImageDevice(byte[] image)
    {
        Image = image;
        Counts = new FatDeviceCounts();
    }

    /// <summary>The image's bytes, which the volume's writes change.</summary>
    public byte[] Image { get; }

    /// <summary>The reads and writes so far, and the failures to make.</summary>
    public FatDeviceCounts Counts { get; }

    public uint BlockCount => (uint)(Image.Length / 512);

    public bool ReadBlock(uint block, Span<byte> data)
    {
        Counts.Reads++;
        if (data.Length != 512 || block >= BlockCount || (Counts.FailRead != 0 && Counts.Reads >= Counts.FailRead))
        {
            return false;
        }

        Image.AsSpan((int)block * 512, 512).CopyTo(data);
        return true;
    }

    public bool WriteBlock(uint block, ReadOnlySpan<byte> data)
    {
        Counts.Writes++;
        if (data.Length != 512 || block >= BlockCount || (Counts.FailWrite != 0 && Counts.Writes >= Counts.FailWrite))
        {
            return false;
        }

        Counts.Written.Add(block);
        data.CopyTo(Image.AsSpan((int)block * 512, 512));
        return true;
    }

    /// <summary>The folder of the images, their manifest and the scripts that made them.</summary>
    public static string Folder => Path.Combine(Repository.Root, "tests", "ChipSharp.Tests", "Pico", "FatImages");

    /// <summary>The bytes of the image <paramref name="name"/> (e.g. "fat16-super.img"), from its .gz.</summary>
    public static byte[] Load(string name)
    {
        using var file = File.OpenRead(Path.Combine(Folder, name + ".gz"));
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var bytes = new MemoryStream();
        gzip.CopyTo(bytes);
        return bytes.ToArray();
    }

    /// <summary>A device over a fresh copy of the image <paramref name="name"/>.</summary>
    public static FatImageDevice Of(string name) => new(Load(name));
}

/// <summary>
/// The reads and writes of a <see cref="FatImageDevice"/>, and the first that fails, with every one after it (1: all
/// of them; 0: none).
/// </summary>
internal sealed class FatDeviceCounts
{
    public int Reads { get; set; }

    public int Writes { get; set; }

    public int FailRead { get; set; }

    public int FailWrite { get; set; }

    /// <summary>The blocks written, in order.</summary>
    public List<uint> Written { get; } = [];
}
