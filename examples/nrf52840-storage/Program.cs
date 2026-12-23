// Counts the nRF52840 SuperMini's starts in its own flash: each start reads the count kept there, adds one, keeps it
// again and prints it on the console (UARTE0, P0.06 at 115200 baud, through a USB-UART adapter), then ends:
//
//   boot 1
//
// and `boot 2` after a reset (RST to GND once: twice within half a second starts the bootloader instead), `boot 3` after
// the next, and so on. The count stays while the board has no power, and when the program is flashed again: the UF2
// bootloader writes only the program's blocks.
//
// Settings (ChipSharp.Components) keeps it under a number of the program's choice, in the last two 4 KB pages of
// Storage's area (the end of the data area the bootloader leaves an application, just below the bootloader itself:
// docs\hardware\storage.md), written through the NVMC: this program does not use Bluetooth LE, so no SoftDevice runs
// beside it. Each value it keeps is a record after the last one, so a page is erased only when it is full, not at every
// start. No heap.
//
// Wiring: only the USB-UART adapter of the console (see README.md).
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   chipsharp build bin\Release\net10.0\Nrf52840Storage.dll -t nrf52840-supermini
// Flash:     chipsharp flash bin\Release\net10.0\Nrf52840Storage.dll -t nrf52840-supermini (see README.md)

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
