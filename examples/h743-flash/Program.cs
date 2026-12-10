// A log file on the WeAct H743's second flash chip: the W25Q64 (8 MB) on SPI1, as a FAT16 volume through W25qBlocks and
// Fat, which a PC reads as it is once the chip's bytes are copied off it.
//
// Each run appends a line to LOG.TXT ("boot 3: 12 ms after start-up"), puts it on the flash, then reads the whole file
// back and prints it on the console. The chip is the board's: SCK on PB3 (pin 19), MOSI on PD7 (55), MISO on PB4 (20),
// and its /CS on PD6 (54), a plain pin the program drives (through the board's solder bridge SB3). SPI1 runs at 25 MHz
// (its 100 MHz clock / 4), under the W25Q64's 50 MHz for a plain read.
//
// The volume must be there first: this program finds and uses one, it does not make one. Make it on a PC with mkfs.fat
// (mkfs.fat -C -F 16 -S 512 -s 1 -f 1 flash.img 8192, a FAT16 of 8 MB with one FAT) and write flash.img to the chip with
// a programmer, or from a program over W25q.Program or with Fat's Format (then blocks.Flush()). Without one, the program
// says so. The console is USART1 at 115200
// baud on PA9 (TX), through a USB-UART adapter (see README.md).
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\H743Flash.dll -t weact-h743
// Flash:     chipsharp flash bin\Release\net10.0\H743Flash.dll -t weact-h743 (see README.md)

using System;
using System.Diagnostics;
using ChipSharp.Components;
using ChipSharp.Hardware;

var watch = Stopwatch.StartNew();
Spi.Open(0, sck: 19, tx: 55, rx: 20, frequency: 25_000_000, mode: 0);   // SPI1: PB3, PD7, PB4
var flash = new W25q(bus: 0, cs: 54);                                   // /CS on PD6
if (!flash.Open())
{
    Console.WriteLine("No W25Q answers on SPI1 (PB3, PD7, PB4, /CS PD6)");
    return;
}

Console.WriteLine($"W25Q: JEDEC ID {flash.JedecId:X6}, {flash.Size / 1048576} MB");
var blocks = new W25qBlocks(flash);
var disk = new Fat<W25qBlocks>(blocks, stackalloc byte[512]);
if (!disk.Mount())
{
    Console.WriteLine($"No FAT volume on the flash ({disk.Error}): make one with mkfs.fat (see Program.cs)");
    return;
}

// how many lines the log has: the boots before this one
var boots = 1;
Span<byte> bytes = stackalloc byte[64];
if (disk.Open("LOG.TXT", out var old))
{
    for (var read = disk.Read(ref old, bytes); read > 0; read = disk.Read(ref old, bytes))
    {
        for (var i = 0; i < read; i++)
        {
            boots += bytes[i] == '\n' ? 1 : 0;
        }
    }

    disk.Close(ref old);
}

if (disk.Append("LOG.TXT", out var log))
{
    var line = $"boot {boots}: {watch.ElapsedMilliseconds} ms after start-up\r\n";
    for (var i = 0; i < line.Length; i++)
    {
        bytes[i] = (byte)line[i];   // ASCII: one byte a char
    }

    disk.Write(ref log, bytes[..line.Length]);
    disk.Close(ref log);
    blocks.Flush();   // the last sector, still in RAM, to the flash
}

Console.WriteLine("LOG.TXT:");
if (disk.Open("LOG.TXT", out var file))
{
    for (var read = disk.Read(ref file, bytes); read > 0; read = disk.Read(ref file, bytes))
    {
        for (var i = 0; i < read; i++)
        {
            Console.Write((char)bytes[i]);
        }
    }

    disk.Close(ref file);
}
