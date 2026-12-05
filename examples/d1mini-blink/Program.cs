// Blinks the WEMOS D1 Mini's own LED: on for half a second, off for half a second, forever.
//
// The D1 Mini's blue LED is on GPIO2 (the pin marked D4), lit when the pin is low: Pin.Toggle flips it either way, so
// the blinking is the same. GPIO2 is a strapping pin that must be high when the chip starts, which the board's pull-up
// sees to; the program only drives it once it runs. Nothing to wire. For a Pico, change Led (to 25 for its own LED) and
// build with -t pico: nothing here is the ESP8266's.
//
// Not yet tried on a real board: built and run in ChipSharp's simulator only (see README.md).
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\D1MiniBlink.dll -t d1-mini
// Flash:     chipsharp flash bin\Release\net10.0\D1MiniBlink.dll -t d1-mini (see README.md)
// Simulate:  chipsim esp8266 chipsharp-output\d1-mini\D1MiniBlink.bin --ms 1600

using ChipSharp.Hardware;

const int Led = 2;   // D4, the board's LED (lit when low)

Pin.Output(Led);
while (true)
{
    Pin.Toggle(Led);
    Timing.DelayMilliseconds(500);
}
