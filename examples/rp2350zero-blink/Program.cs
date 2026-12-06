// Blinks an LED on the Waveshare RP2350-Zero: on for half a second, off for half a second, forever.
//
// The board's only LED is a WS2812 RGB LED on GPIO 16, which a plain pin cannot light (it takes a stream of timed
// pulses, which examples\rp2350zero-rgb-led makes with PIO). So the LED here is your own: GPIO 15 through a resistor
// (220 to 1k ohm) to the LED's anode, its cathode to GND. It is examples\pico-blink with the board's pin. This runs on the RP2350, not on .NET:
// build it with ChipSharp for the target "rp2350-zero", hold BOOT while plugging the board in, and copy the .uf2 to the
// drive RP2350 (chipsharp flash does that; see README.md):
//
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\Rp2350ZeroBlink.dll -t rp2350-zero   # chipsharp-output\rp2350-zero\Rp2350ZeroBlink.uf2
//     chipsharp flash bin\Release\net10.0\Rp2350ZeroBlink.dll -t rp2350-zero   # builds it, then copies it to the drive
//
// (Run on .NET, Pin.Output throws.)

using ChipSharp.Hardware;

const int Led = 15;     // your LED, through its resistor

Pin.Output(Led);
while (true)
{
    Pin.Toggle(Led);
    Timing.DelayMilliseconds(500);
}
