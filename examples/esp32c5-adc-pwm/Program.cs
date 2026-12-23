// A potentiometer sets an LED's brightness on the ESP32-C5-DevKitC-1: the chip reads the knob's voltage on an analog
// input (ADC1) and drives the LED with PWM (the LEDC), high for as much of each millisecond as the knob is turned up.
// Each change of 0.1 V or more goes to the console (the USB Serial/JTAG port, the board's USB-C port marked USB):
//
//   knob 1.649 V, LED 50%
//
// Wiring (the board's labels): the potentiometer's ends to 3V3 and GND, its wiper to 1 (GPIO 1, ADC1's channel 0); an
// LED from 4 (GPIO 4) through a 220 ohm resistor to GND. GPIO 1 and GPIO 4 are plain pins (GPIO 2 and 3, two more analog
// inputs, are strapping pins), and both are on the ESP32-C5 Mini's header too: the same program builds for it with
// -t esp32c5-mini. Not yet tried on a real board.
//
// The C5's ADC reads 0 to 4095 on its nominal scale, 4.4 V at 4095 (12 dB, uncalibrated: docs/targets/esp32c5.md), so
// the knob's 3.3 V reads about 3071: the program works out millivolts on that scale and lights the LED fully at 3.3 V.
// It is examples\pico-adc-pwm with this chip's pins and scale. No heap: numbers, and text printed straight away.
//
// Build it with ChipSharp for the target "esp32c5-devkitc" (or "esp32c5-mini"), then flash it (see the README):
//   dotnet build -c Release
//   chipsharp build bin\Release\net10.0\Esp32c5AdcPwm.dll -t esp32c5-devkitc
//   chipsharp flash bin\Release\net10.0\Esp32c5AdcPwm.dll -t esp32c5-devkitc
// and run it in chipsim with the knob at 0 V, then 1.65 V, then 3.3 V:
//   chipsim esp32c5 chipsharp-output\esp32c5-devkitc\Esp32c5AdcPwm.rom.bin --ms 400 --adc GPIO1=0V --adc GPIO1=1.65V@100ms --adc GPIO1=3.3V@300ms

using ChipSharp.Hardware;

const int Knob = 1;                     // the potentiometer's wiper: 0 to 3.3 V
const int Lamp = 4;                     // the LED
const int FullScaleMillivolts = 4400;   // what a reading of 4095 is on the C5's nominal scale
const int TopMillivolts = 3300;         // the knob turned all the way up: the 3V3 pin

Adc.Input(Knob);
Pwm.Output(Lamp, 1000);                 // 1000 periods a second: too fast to see the LED blink
var shown = -1000;
while (true)
{
    var millivolts = Adc.Read(Knob) * FullScaleMillivolts / 4095;
    if (millivolts > TopMillivolts)
    {
        millivolts = TopMillivolts;     // an uncalibrated chip may read a little more
    }

    Pwm.Duty(Lamp, millivolts / (double)TopMillivolts);    // 0 (off) to 1 (fully on)
    if (millivolts >= shown + 100 || millivolts <= shown - 100)
    {
        var percent = (millivolts * 100 + TopMillivolts / 2) / TopMillivolts;   // rounded
        Console.WriteLine($"knob {millivolts / 1000}.{millivolts % 1000:D3} V, LED {percent}%");
        shown = millivolts;
    }

    Timing.DelayMilliseconds(20);
}
