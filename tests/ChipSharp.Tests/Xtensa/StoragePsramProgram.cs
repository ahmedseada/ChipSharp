namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// The program the PSRAM boards' Storage cases run (<see cref="Esp32CamTests"/>, <see cref="Esp32s3N16r8Tests"/>): two
/// objects' arrays on the heap, which is in the board's PSRAM; the area's last sector erased, 600 bytes written from one
/// array at an odd offset (each of the ROM's calls with the cache stopped: espressif_storage.c), read back into the
/// other, compared.
/// </summary>
internal static class StoragePsramProgram
{
    public const string Source = """
        using System;
        using ChipSharp.Hardware;

        var from = new Box();
        var to = new Box();
        for (var i = 0; i < from.Bytes.Length; i++)
        {
            from.Bytes[i] = (byte)(i * 7 + 3);
        }

        var last = Storage.Size - Storage.EraseSize;
        Console.WriteLine($"erase {Storage.Erase(last, Storage.EraseSize)}");
        Console.WriteLine($"write {Storage.Write(last + 1, from.Bytes)}");
        Console.WriteLine($"read {Storage.Read(last + 1, to.Bytes)}");
        var same = 0;
        for (var i = 0; i < to.Bytes.Length; i++)
        {
            if (to.Bytes[i] == from.Bytes[i])
            {
                same++;
            }
        }

        Console.WriteLine($"same {same} of {to.Bytes.Length}");

        sealed class Box
        {
            public byte[] Bytes = new byte[600];
        }
        """;

    /// <summary>What it prints when each step held.</summary>
    public const string Expected = "erase True\nwrite True\nread True\nsame 600 of 600";
}
