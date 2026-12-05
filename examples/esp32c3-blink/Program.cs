// Blinks the ESP32-C3 SuperMini's LED: on for half a second, off for half a second, forever.
//
// The board's blue LED is on GPIO 8 (the board file's "LED"), so nothing needs wiring. It is lit when the pin is low
// (the LED is between 3V3 and the pin), which a toggle does not mind. Not yet tried on a real board. GPIO 8 is a
// strapping pin too; the program drives it only once it runs. For a Pico, change Led (to 25 for its own LED) and build
// with -t pico: nothing here is the C3's.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\Esp32c3Blink.dll -t esp32c3-supermini
// Flash:     chipsharp flash bin\Release\net10.0\Esp32c3Blink.dll -t esp32c3-supermini (see README.md)

using ChipSharp.Hardware;

const int Led = 8;

Pin.Output(Led);
while (true)
{
    Pin.Toggle(Led);
    Timing.DelayMilliseconds(500);
}
