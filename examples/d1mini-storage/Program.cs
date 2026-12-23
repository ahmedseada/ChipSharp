// Counts the WEMOS D1 Mini's boots: each start reads a number kept in the module's flash, adds one, keeps it again and
// prints it on the console (UART0, the board's CH340, 115200 baud). Press RST (or unplug the board and plug it in
// again) and it says one more:
//
//   boot 1
//   boot 2
//   ...
//
// Settings (ChipSharp.Components) keeps numbered values in the last two 4 KB sectors of the flash's storage area (the
// flash after the program's code, to the end of the module's 4 MB: ChipSharp.Hardware.Storage). Each SetInt adds a
// record after the last one, so the same sector is not erased at every boot, and a power cut in the middle loses nothing
// that was kept before (docs/hardware/storage.md, "Settings and StorageBlocks"). The runtime writes the flash with the
// ROM's own functions, the interrupts held off meanwhile: a sector's erase takes about 45 ms. A new board, or one whose
// storage area held something else, starts at boot 1. Nothing to wire.
//
// The portable API alone: for a Pico, build with -t pico (Settings keeps its sectors at the end of the Pico's flash).
//
// Not yet tried on a real board: built and run in ChipSharp's simulator only (see README.md).
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\D1MiniStorage.dll -t d1-mini
// Flash:     chipsharp flash bin\Release\net10.0\D1MiniStorage.dll -t d1-mini (see README.md)
// Simulate, twice with the same flash file (boot 1, then boot 2; delete boots.bin to start again):
//   chipsim esp8266 chipsharp-output\d1-mini\D1MiniStorage.bin --ms 500 --flash-file boots.bin

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

const int Boots = 1;    // the number Settings keeps the count under: any number of the program's own

var boots = Settings.GetInt(Boots) + 1;   // 0 when nothing is kept yet: the first boot
Settings.SetInt(Boots, boots);
Console.WriteLine($"boot {boots}");
Console.WriteLine($"kept in the flash's storage area ({Storage.Size / 1024} KB): press RST to count again");
