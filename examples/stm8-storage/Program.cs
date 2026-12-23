// Counts the blue STM8S103F3P6 board's start-ups in its data EEPROM, and prints the count on UART1 (PD5, 115200 baud)
// at each one:
//
//   boot 1                 the first time, on a new or erased chip
//   boot 2                 after a reset, or the power off and on again
//   ...
//
// Storage is the STM8S103's 640-byte data EEPROM: the program is never in it, so flashing a new program leaves it as it
// was. An EEPROM needs no erase: Storage.Write writes any byte at any time (6 ms each, the CPU waiting meanwhile), and
// skips a byte that already holds its value. A new chip's EEPROM reads 0 (the STM8's factory state, as chipsim starts
// it), and bytes Storage.Erase has erased read Storage.Erased (255, every bit 1): from either, the count starts at 1.
// The count is two bytes, the lower first, at the end of the area, counted back from Storage.Size: the place Settings
// would use on a bigger chip. (Settings itself, with SDCC, is bigger than the chip's 8 KB of flash:
// docs/hardware/storage.md.)
//
// Wiring: a USB-UART adapter's RX on PD5 and its GND to GND, at 115200 baud; then press the board's reset button, or
// unplug it and plug it in again, and the count goes up by one.
//
// Build and flash it as examples/stm8-blink says, with Stm8Storage.dll:
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\Stm8Storage.dll -t stm8s103-board
//     chipsharp flash bin\Release\net10.0\Stm8Storage.dll -t stm8s103-board
// Without a board, chipsim keeps the EEPROM in a file from one run to the next: run it twice, and it prints boot 1,
// then boot 2 (delete the file to start again):
//     chipsim stm8s103 chipsharp-output\stm8s103-board\Stm8Storage.hex --ms 100 --flash-file eeprom.bin

using System;
using ChipSharp.Hardware;

const int CountLength = 2;          // the count's bytes, the lower first: up to 65534 start-ups

var at = Storage.Size - CountLength;
Span<byte> count = stackalloc byte[CountLength];
Storage.Read(at, count);
// Erased and Erased (an erased area) counts as none so far, as 0 and 0 (a new chip) does
var boots = count[0] == Storage.Erased && count[1] == Storage.Erased ? 1 : count[0] + (count[1] << 8) + 1;
count[0] = (byte)boots;
count[1] = (byte)(boots >> 8);
if (Storage.Write(at, count))
{
    Console.WriteLine($"boot {boots}");
}
else
{
    Console.WriteLine("the EEPROM did not keep the count");
}

while (true)
{
    Timing.DelayMilliseconds(1000);     // nothing more to do: the next start-up counts on
}
