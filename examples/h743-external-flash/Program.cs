// A table and a boot count kept in the WeAct H743's own flash chip: the W25Q64 (8 MB) on QUADSPI, which ExternalFlash
// maps into memory (at ExternalFlash.Address).
//
// The first run finds the flash erased: it writes a table of 256 sine steps (0-255, a byte each) after a "SINE" mark in
// its first 4 KB sector. Every run then reads the table back and draws a quarter of the wave on the console, and counts
// itself: one byte a boot in the second sector, written in the first place that still reads ExternalFlash.Erased (a
// write needs no erase there), so the count goes on across power cycles and new programs. The QUADSPI's pins are the
// board's: CLK PB2, NCS PB6, IO0-IO3 PD11, PD12, PE2, PD13. The console is USART1 at 115200 baud on PA9 (TX), through a
// USB-UART adapter (see README.md).
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\H743ExternalFlash.dll -t weact-h743
// Flash:     chipsharp flash bin\Release\net10.0\H743ExternalFlash.dll -t weact-h743 (see README.md)

using System;
using ChipSharp.Hardware;

if (ExternalFlash.Size == 0)
{
    Console.WriteLine("No flash answers on QUADSPI (CLK PB2, NCS PB6, IO0-IO3 PD11, PD12, PE2, PD13)");
    return;
}

Console.WriteLine("External flash: " + ExternalFlash.Size / 1048576 + " MB at 0x" + ExternalFlash.Address.ToString("X8"));

// the table: written once, after its mark
const int Steps = 256;
Span<byte> table = stackalloc byte[4 + Steps];
ExternalFlash.Read(0, table);
if (table[0] != 'S' || table[1] != 'I' || table[2] != 'N' || table[3] != 'E')
{
    table[0] = (byte)'S';
    table[1] = (byte)'I';
    table[2] = (byte)'N';
    table[3] = (byte)'E';
    for (var i = 0; i < Steps; i++)
    {
        table[4 + i] = (byte)Math.Round(127.5 + 127.5 * Math.Sin(2 * Math.PI * i / Steps));
    }

    var erased = ExternalFlash.Erase(0, ExternalFlash.EraseSize);
    Console.WriteLine("Table written: " + (erased && ExternalFlash.Write(0, table)));
}

// the table read back: a quarter of the wave, every 8th step as a bar
ExternalFlash.Read(4, table[..Steps]);
for (var i = 0; i <= Steps / 4; i += 8)
{
    Console.WriteLine(table[i].ToString().PadLeft(3) + " " + new string('#', table[i] / 8));
}

// the boot count: the first byte still erased in the second sector takes this boot
var counts = ExternalFlash.EraseSize;
Span<byte> mark = stackalloc byte[1];
var boots = 0;
for (; boots < ExternalFlash.EraseSize; boots++)
{
    ExternalFlash.Read(counts + boots, mark);
    if (mark[0] == ExternalFlash.Erased)
    {
        break;
    }
}

if (boots == ExternalFlash.EraseSize)
{
    // the sector is full: start it again
    ExternalFlash.Erase(counts, ExternalFlash.EraseSize);
    boots = 0;
}

mark[0] = 0;
ExternalFlash.Write(counts + boots, mark);
Console.WriteLine("Boot " + (boots + 1) + " of this sector");
