// Blinks an LED on the ESP32-S3-DevKitC-1: on for half a second, off for half a second, forever.
//
// Wiring (the board's labels): GPIO 4 ("4", the fourth pin of the header that starts with "3V3", "3V3", "RST") to the
// LED's anode (the long leg) through a resistor of 220 ohm, the LED's cathode to "GND" (the last pin of that header).
// The board's own LED is an addressable RGB LED (a WS2812 on GPIO 38, GPIO 48 on v1.0 of the board), which a program
// sends colors to: it is not a pin that turns an LED on, so this example uses an LED of its own. GPIO 4 is a plain pin:
// not a strapping pin (0, 3, 45, 46), not USB (19, 20), the console's UART0 (43, 44), the module's flash or PSRAM (26-37,
// which chipsharp check refuses), JTAG (39-42) or the RGB LED; change Led to use another. For a Pico, change Led (to 25
// for its own LED) and build with -t pico: nothing here is the ESP32-S3's.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\Esp32s3Blink.dll -t esp32s3-devkitc
// Flash:     chipsharp flash bin\Release\net10.0\Esp32s3Blink.dll -t esp32s3-devkitc (see README.md)
// Simulate:  chipsim esp32s3 chipsharp-output\esp32s3-devkitc\Esp32s3Blink.rom.bin --ms 1600

using ChipSharp.Hardware;

const int Led = 4;

Pin.Output(Led);
while (true)
{
    Pin.Toggle(Led);
    Timing.DelayMilliseconds(500);
}
