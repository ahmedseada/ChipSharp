// Blinks the ESP32-C6 SuperMini's LED: on for half a second, off for half a second, forever.
//
// The board's status LED is on GPIO 15 (the board file's "LED"), so nothing needs wiring. It is probably lit when the pin
// is high (the board's sources say so only by example). Not yet tried on a real board. The board's other LED is a
// WS2812 RGB LED on GPIO 8, which a program sends colors to (examples\esp32c6-rgb-led, with Ws2812Pin): it is not a pin
// that turns an LED on. For a Pico, change Led (to 25 for its own LED) and build with -t pico: nothing here is the C6's.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\Esp32c6Blink.dll -t esp32c6-supermini
// Flash:     chipsharp flash bin\Release\net10.0\Esp32c6Blink.dll -t esp32c6-supermini (see README.md)

using ChipSharp.Hardware;

const int Led = 15;

Pin.Output(Led);
while (true)
{
    Pin.Toggle(Led);
    Timing.DelayMilliseconds(500);
}
