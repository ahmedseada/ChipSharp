// Blinks the AI-Thinker ESP32-CAM's own red LED: on for half a second, off for half a second, forever.
//
// The red LED is on GPIO 33, lit when the pin is low: Pin.Toggle flips it either way, so the blinking is the same.
// GPIO 33 is on no header and nothing else on the board uses it. Nothing to wire. The bright white flash LED is GPIO 4
// (lit when high, and the microSD slot's D1 too). For a Pico, change Led (to 25 for its own LED) and build with -t pico:
// nothing here is the ESP32's.
//
// Not yet tried on a real board: built and run in ChipSharp's simulator and Espressif's QEMU only (see README.md).
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\Esp32CamBlink.dll -t esp32-cam
// Flash:     chipsharp flash bin\Release\net10.0\Esp32CamBlink.dll -t esp32-cam (see README.md)
// Simulate:  chipsim esp32 chipsharp-output\esp32-cam\Esp32CamBlink.rom.bin --ms 1600

using ChipSharp.Hardware;

const int Led = 33;   // the board's red LED (lit when low)

Pin.Output(Led);
while (true)
{
    Pin.Toggle(Led);
    Timing.DelayMilliseconds(500);
}
