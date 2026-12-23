// Counts the boots of an ESP32-C5 board in its own flash: each start reads the count Settings keeps, adds one, keeps it
// again and prints it on the console (the USB Serial/JTAG port: the DevKitC-1's USB-C port marked USB, the Mini's one
// port). Press RESET and the count goes up; it stays when the power goes, and when the board is flashed again with this
// program:
//
//   boot 1
//   boot 1
//   ...       (RESET pressed)
//   boot 2
//
// The line comes again every 2 seconds, so a terminal opened after the start (the USB port comes back after each
// reset) still shows it. Settings (ChipSharp.Components) keeps its values in the last two 4 KB sectors of the flash
// the program leaves free (ChipSharp.Hardware.Storage: the SPI flash after the image, to the end of the board's 8 MB,
// or the Mini's 4 MB), so a bigger program never reaches them. Nothing needs wiring. Not yet tried on a real board.
//
// Build it with ChipSharp for the target "esp32c5-devkitc" (or "esp32c5-mini"), then flash it (see the README):
//   dotnet build -c Release
//   chipsharp build bin\Release\net10.0\Esp32c5Storage.dll -t esp32c5-devkitc
//   chipsharp flash bin\Release\net10.0\Esp32c5Storage.dll -t esp32c5-devkitc
// and run it in chipsim twice with the same flash file: "boot 1", then "boot 2":
//   chipsim esp32c5 chipsharp-output\esp32c5-devkitc\Esp32c5Storage.rom.bin --ms 500 --flash-file boots.bin

using ChipSharp.Components;
using ChipSharp.Hardware;

const int Boots = 1;                        // the key Settings keeps the count under (any number of the program's)

var boots = Settings.GetInt(Boots) + 1;     // 0 the first time: nothing kept yet
Settings.SetInt(Boots, boots);
while (true)
{
    Console.WriteLine($"boot {boots}");
    Timing.DelayMilliseconds(2000);
}
