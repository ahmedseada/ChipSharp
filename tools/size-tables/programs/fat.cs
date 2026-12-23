// page: docs/components/sd-card-fat.md
// counts: flash
// rows: Reader Logger Everything over Baseline: pico uno ch32v003-evt esp32c5-devkitc esp32-devkitc esp32s3-devkitc
// held: Reader pico: | `pico` | # KB of flash | ... | ... | | `uno` (and the Nano, the same chip) |
// held: Reader uno: | `uno` (and the Nano, the same chip) | # KB of flash
//
// Fat over a disk of the program's own, which works its blocks out, so that the sizes are Fat's: a program that reads, one that
// appends to a log, one that calls every member. The programs of FatBuildTests (FatPrograms).

using System.Buffers.Binary;

#if Baseline
Span<byte> sector = stackalloc byte[512];
var device = new RamDisk();
uint sum = 0;
int count = 0;
if (device.ReadBlock(97, sector))
{
    for (int i = 0; i < 512; i++)
    {
        sum = sum * 31 + sector[i];
        count++;
    }
}

Console.WriteLine(device.WriteBlock(97, sector) ? sum : 0u);
Console.WriteLine(count);
Console.WriteLine(0);
#elif Reader
Span<byte> sector = stackalloc byte[512];
var disk = new Fat<RamDisk>(new RamDisk(), sector);
uint sum = 0;
int count = 0;
if (disk.Mount() && disk.Open("HELLO.TXT", out var file))
{
    Span<byte> data = stackalloc byte[100];
    int read;
    while ((read = disk.Read(ref file, data)) > 0)
    {
        for (int i = 0; i < read; i++)
        {
            sum = sum * 31 + data[i];
            count++;
        }
    }
}

if (disk.OpenDirectory("", out var root))
{
    while (disk.Next(ref root, out var entry))
    {
        count += (int)entry.Size;
    }
}

Console.WriteLine(sum);
Console.WriteLine(count);
Console.WriteLine((int)disk.Error);
#elif Logger
Span<byte> sector = stackalloc byte[512];
var disk = new Fat<RamDisk>(new RamDisk(), sector);
uint sum = 0;
if (disk.Mount() && disk.Append("LOG.TXT", out var log))
{
    sum = (uint)disk.Write(ref log, "hello\r\n"u8);
    disk.Close(ref log);
}

Console.WriteLine(sum);
Console.WriteLine(disk.Device.Writes);
Console.WriteLine((int)disk.Error);
#elif Everything
Span<byte> sector = stackalloc byte[512];
var disk = new Fat<RamDisk>(new RamDisk(), sector);
uint sum = 0;
if (disk.Mount())
{
    disk.Time = Fat.Stamp(2026, 11, 29, 12, 0, 0);
    Span<byte> data = stackalloc byte[64];
    Span<char> name = stackalloc char[12];
    if (disk.Open("HELLO.TXT", out var file) && disk.Seek(ref file, 100))
    {
        sum += (uint)disk.Read(ref file, data);
    }

    if (disk.Create("NEW.TXT", out var made))
    {
        sum += (uint)disk.Write(ref made, data);
        disk.Flush(ref made);
        disk.Close(ref made);
    }

    if (disk.Append("LOG.TXT", out var log))
    {
        sum += (uint)disk.Write(ref log, "hello\r\n"u8);
        disk.Close(ref log);
    }

    if (disk.CreateDirectory("DIR") && disk.Find("DIR", out var found))
    {
        sum += (uint)found.Name(name) + found.FirstCluster + found.Modified + found.Attributes;
    }

    if (disk.OpenDirectory("/", out var root))
    {
        while (disk.Next(ref root, out var entry))
        {
            sum += entry.Size + (entry.IsDirectory ? 1u : 0u);
        }
    }

    disk.Delete("DIR");
    sum += disk.FreeClusters() + disk.Clusters + disk.ClusterBytes + (uint)disk.Type;
    disk.Flush();
}

Console.WriteLine(sum);
Console.WriteLine(disk.Device.Writes);
Console.WriteLine((int)disk.Error);
#endif

/// <summary>A FAT16 volume of 8192 blocks with HELLO.TXT in it, nothing of it in RAM; writes are counted and dropped.</summary>
public struct RamDisk : IBlockDevice
{
    public uint Writes;

    public uint BlockCount => 8192;

    public bool ReadBlock(uint block, Span<byte> data)
    {
        if (data.Length != 512 || block >= 8192)
        {
            return false;
        }

        data.Clear();
        if (block == 0)
        {
            data[0] = 235;
            data[1] = 60;
            data[2] = 144;
            BinaryPrimitives.WriteUInt16LittleEndian(data.Slice(11), 512);
            data[13] = 1;
            BinaryPrimitives.WriteUInt16LittleEndian(data.Slice(14), 1);
            data[16] = 2;
            BinaryPrimitives.WriteUInt16LittleEndian(data.Slice(17), 512);
            BinaryPrimitives.WriteUInt16LittleEndian(data.Slice(19), 8192);
            data[21] = 248;
            BinaryPrimitives.WriteUInt16LittleEndian(data.Slice(22), 32);
            data[510] = 85;
            data[511] = 170;
        }
        else if (block == 1 || block == 33)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(data, 4_294_967_288);
            BinaryPrimitives.WriteUInt32LittleEndian(data.Slice(4), 4_294_901_763);
        }
        else if (block == 65)
        {
            Hello.CopyTo(data);
            data[11] = 32;
            data[26] = 2;
            BinaryPrimitives.WriteUInt32LittleEndian(data.Slice(28), 600);
        }
        else if (block >= 97)
        {
            for (int i = 0; i < 512; i++)
            {
                data[i] = (byte)(((block - 97) * 512 + (uint)i) % 251);
            }
        }

        return true;
    }

    public bool WriteBlock(uint block, ReadOnlySpan<byte> data)
    {
        Writes++;
        return data.Length == 512 && block < 8192;
    }

    private static ReadOnlySpan<byte> Hello => "HELLO   TXT"u8;
}
