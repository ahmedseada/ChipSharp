// Blinks the ESP32-C5 Mini's own red LED: on for half a second, off for half a second, forever. Nothing needs wiring.
//
// The LED is wired from 3V3 through 1K to GPIO 23 (the board's schematic; targets/board/esp32c5-mini.json), so it is lit
// when the pin is low; a toggle does not mind. GPIO 23 is not on the Mini's headers, and nothing else is on it. The
// ESP32-C5-DevKitC-1 has no such LED (its one LED is a WS2812 on GPIO 27): examples\esp32c5-blink blinks an LED of
// your own on GPIO 4 there, and on the Mini too. Not yet tried on a real board.
//
// Build it with ChipSharp for the target "esp32c5-mini", then flash it through the USB-C port (see the README):
//   dotnet build -c Release
//   chipsharp build bin\Release\net10.0\Esp32c5MiniBlink.dll -t esp32c5-mini
//   chipsharp flash bin\Release\net10.0\Esp32c5MiniBlink.dll -t esp32c5-mini
// and run it in chipsim:
//   chipsim esp32c5 chipsharp-output\esp32c5-mini\Esp32c5MiniBlink.rom.bin --ms 1600

using ChipSharp.Hardware;

const int Led = 23;     // the Mini's red LED, lit when the pin is low

Pin.Output(Led);
while (true)
{
    Pin.Toggle(Led);
    Timing.DelayMilliseconds(500);
}
