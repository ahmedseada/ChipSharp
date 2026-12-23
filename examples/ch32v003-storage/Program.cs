// Counts the CH32V003's start-ups with Settings, which keeps them in the chip's own flash, and prints the count on
// USART1 (PD5, 115200 baud) at each one:
//
//   boot 1                 the first time, on a new chip or one whose flash after the program was erased
//   boot 2                 after a reset, or the power off and on again
//   ...
//
// Settings (ChipSharp.Components) keeps numbered values in Storage's area, the CH32V003's 16 KB of flash after the
// program: in its last two units of 256 bytes (four of the chip's 64-byte pages each), which a bigger program never
// reaches, so a new build of this program, flashed over it, keeps the count. Each SetInt adds a record after the last
// one, so the same flash is not erased again and again; GetInt finds the key's last one, the fallback (0) when there
// is none. While the flash writes, the chip waits, its interrupts too: 2.4 ms for each half-word.
//
// Wiring: a WCH-LinkE's RX on PD5 shows the text on the LinkE's own serial port, at 115200 baud; then press the
// board's reset button, or unplug it and plug it in again, and the count goes up by one.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   chipsharp build bin\Release\net10.0\Ch32v003Storage.dll -t ch32v003-evt
// Flash:     chipsharp flash bin\Release\net10.0\Ch32v003Storage.dll -t ch32v003-evt (see README.md)
// Simulate twice, with the flash kept in a file from one run to the next: boot 1, then boot 2
//            chipsim ch32v003 chipsharp-output\ch32v003-evt\Ch32v003Storage.bin --ms 100 --flash-file flash.bin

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
