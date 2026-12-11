// "Hello World!" on a Padauk chip's console every half second, forever: ChipSharp's own hello-world for the Easy PDK
// programmer and its run mode (easypdkprog start), as free-pdk's helloworld_pfs154 is, at the same 8 MHz.
//
// The chips have no UART: Console.WriteLine's text goes out bit by bit on PA7, 8N1, the programmer's line to its UART,
// at 115200 baud on the 8 MHz boards (-t pfs154-bare-8mhz, -t pms171b-bare-8mhz, ...; 57600 on the 2 MHz ones). Before
// the first line the console sends a 'U' by itself: easypdkprog's run mode times it to find the speed ("Connected
// @115200 baud"), then shows the lines. The pause comes first: the programmer starts listening once the chip's supply is
// up, a few milliseconds after the chip has started, and a 'U' sent before that would not be seen.
//
// Build, flash and run it as README.md says. chipsim reads the console too:
//   chipsim pfs154 chipsharp-output\pfs154-bare-8mhz\PadaukHello.hex --console PA7 --ms 1600

using ChipSharp.Hardware;

while (true)
{
    Timing.DelayMilliseconds(500);
    Console.WriteLine("Hello World!");
}
