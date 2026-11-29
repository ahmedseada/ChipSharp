// Blinks an LED on the ESP32-DevKitC: on for half a second, off for half a second, forever.
//
// Wiring (the board's labels): GPIO 23 ("23", next to "GND" at the end of the header that has "TX" and "RX") to the
// LED's anode (the long leg) through a resistor of 220 ohm, the LED's cathode to that "GND". The DevKitC has no LED a
// program can switch (its one LED is the power LED), so this example uses an LED of its own. GPIO 23 is a plain digital
// pad: not a strapping pin (0, 2, 5, 12, 15), not the module's flash (6-11, which chipsharp check refuses), not the
// console's UART0 (1 and 3), not an input-only pin (34-39) and not an RTC pad; change Led to use another. For a Pico,
// change Led (to 25 for its own LED) and build with -t pico: nothing here is the ESP32's.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\Esp32Blink.dll -t esp32-devkitc
// Flash:     chipsharp flash bin\Release\net10.0\Esp32Blink.dll -t esp32-devkitc (see README.md)
// Simulate:  chipsim esp32 chipsharp-output\esp32-devkitc\Esp32Blink.rom.bin --ms 1600

using ChipSharp.Hardware;

const int Led = 23;

Pin.Output(Led);
while (true)
{
    Pin.Toggle(Led);
    Timing.DelayMilliseconds(500);
}
