// Counts the Black Pill's starts in its own flash: each start reads the count kept there, adds one, keeps it again and
// prints it on the console (USART1, PA9 at 115200 baud, through a USB-UART adapter), then ends:
//
//   boot 1
//
// and `boot 2` after a press of the board's NRST button, `boot 3` after the next, and so on. The count stays while the
// board has no power, and when the program is flashed again: ChipSharp's ST-LINK client erases only the sectors the
// program takes.
//
// Settings (ChipSharp.Components) keeps it under a number of the program's choice, in the flash's last two 128 KB
// sectors (6 and 7, the end of Storage's area: docs\hardware\storage.md). Each value it keeps is a record after the last
// one, so a sector is erased only when it is full, not at every start. The very first start erases one, which takes
// the chip about a second. No heap.
//
// Wiring: only the USB-UART adapter of the console (see README.md).
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\BlackPillStorage.dll -t blackpill-f411
// Flash:     chipsharp flash bin\Release\net10.0\BlackPillStorage.dll -t blackpill-f411 (see README.md)

using System;
using ChipSharp.Components;

const int Boots = 1;                    // the count's key in Settings: any number will do

var boots = Settings.GetInt(Boots) + 1; // 0 the first time: nothing kept yet
if (Settings.SetInt(Boots, boots))
{
    Console.WriteLine($"boot {boots}");
}
else
{
    Console.WriteLine($"boot {boots}, but the flash did not keep it");
}
