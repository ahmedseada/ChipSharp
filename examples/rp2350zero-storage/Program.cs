// Counts the Waveshare RP2350-Zero's start-ups with Settings, which keeps them in the board's own flash, and prints the
// count over the serial port (GPIO 0, 115200 baud) at each one:
//
//   boot 1                 the first time, on a new board or one whose flash after the program was erased
//   boot 2                 after a reset, or the power off and on again
//   ...
//
// Settings (ChipSharp.Components) keeps numbered values in Storage's area, the board's 4 MB of flash after the program:
// in its last two 4 KB sectors, which a bigger program never reaches, so a new build of this program, copied over it,
// keeps the count. A UF2 copy writes only the program's own blocks, never the rest of the flash. Each SetInt adds a
// record after the last one, so the same sector is not erased again and again; GetInt finds the key's last one, the
// fallback (0) when there is none. While the flash erases or writes, the RP2350 holds its interrupts off, and runs the
// bootrom's flash functions: docs/hardware/storage.md. It is examples\pico-storage, the same C#.
//
// Wiring: a USB-UART adapter's RX on GPIO 0 and its GND to GND, at 115200 baud (or build for "rp2350-zero-usb", and
// the count comes on the board's own USB port); then unplug the board and plug it in again, and the count goes up by
// one. Build it with ChipSharp for the target "rp2350-zero":
//
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\Rp2350ZeroStorage.dll -t rp2350-zero
//     chipsharp flash bin\Release\net10.0\Rp2350ZeroStorage.dll -t rp2350-zero   # BOOT held while plugging in
//
// and run it twice in the simulator, the flash kept in a file from one run to the next: boot 1, then boot 2
//     chipsim rp2350 chipsharp-output\rp2350-zero\Rp2350ZeroStorage.uf2 --ms 300 --flash-file flash.bin

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

const int Boots = 1;                // the key the count is kept under: any number of the program's choice

var boots = Settings.GetInt(Boots) + 1;     // 0 the first time
if (Settings.SetInt(Boots, boots))
{
    Console.WriteLine($"boot {boots}");
}
else
{
    Console.WriteLine("the flash did not keep the count");
}

while (true)
{
    Timing.DelayMilliseconds(1000);     // nothing more to do: the next start-up counts on
}
