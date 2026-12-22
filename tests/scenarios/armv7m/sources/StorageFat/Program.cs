using System;
using ChipSharp.Components;

var blocks = new StorageBlocks(blocks: 64);
Span<byte> sector = stackalloc byte[512];
var disk = new Fat<StorageBlocks>(blocks, sector);
Console.WriteLine($"blocks {blocks.BlockCount}");
Console.WriteLine($"format {disk.Format()} {disk.Type}");
if (disk.Create("LOG.TXT", out var log))
{
    disk.Write(ref log, "hello from flash\n"u8);
    disk.Close(ref log);
}

Console.WriteLine($"flush {blocks.Flush()}");
Console.WriteLine($"setting {Settings.SetInt(1, 42)}");
var again = new Fat<StorageBlocks>(new StorageBlocks(blocks: 64), sector);
Span<byte> text = stackalloc byte[32];
var count = again.Mount() && again.Open("LOG.TXT", out var file) ? again.Read(ref file, text) : -1;
Console.WriteLine($"read {count} {Settings.GetInt(1)}");