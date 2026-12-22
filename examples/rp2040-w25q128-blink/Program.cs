// Blinks an LED on a bare RP2040 board with a W25Q128 flash, built on Raspberry Pi's reference design (the target
// "rp2040-w25q128"): on for half a second, off for half a second, forever.
//
// That board has no LED ChipSharp knows of: its pins are your board's. Set Led below to the GPIO your board's LED is
// on, or wire one of your own there: the GPIO through a resistor (220 ohm to 1 kohm) to the LED's anode, its cathode to
// GND. The default, GPIO 25, is where the Raspberry Pi Pico has its LED, and many RP2040 boards copy it; on a board with
// nothing on GPIO 25 the program still runs, and lights nothing until the LED is there. It is examples\pico-blink with
// the pin as a setting. This runs on the RP2040, not on .NET: build it with ChipSharp for the target "rp2040-w25q128",
// hold BOOTSEL while plugging the board in, and copy the .uf2 to the drive RPI-RP2 (chipsharp flash does that; see
// README.md):
//
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\Rp2040W25q128Blink.dll -t rp2040-w25q128   # chipsharp-output\rp2040-w25q128\Rp2040W25q128Blink.uf2
//     chipsharp flash bin\Release\net10.0\Rp2040W25q128Blink.dll -t rp2040-w25q128   # builds it, then copies it to the drive
//
// and run it in the simulator (rp2040js runs any RP2040 image):
//
//     node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\rp2040-w25q128\Rp2040W25q128Blink.uf2 --ms 1200
//
// (Run on .NET, Pin.Output throws.)

using ChipSharp.Hardware;

const int Led = 25;     // the GPIO your LED is on: set it for your board (25 is the Pico's LED pin)

Pin.Output(Led);
while (true)
{
    Pin.Toggle(Led);
    Timing.DelayMilliseconds(500);
}
