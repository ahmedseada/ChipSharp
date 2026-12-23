// A potentiometer sets an LED's brightness on an ESP32-S3-DevKitC-1: the program reads the knob's voltage on an analog
// input and drives the LED with PWM, high for as much of each millisecond as the knob is turned up. Each change of 0.1 V
// or more goes to the console (both Micro-USB ports: "USB", the chip's USB Serial/JTAG, and "UART", UART0 at 115200
// baud):
//
//   knob 1.650 V, LED 53%
//
// Wiring on the ESP32-S3-DevKitC-1 (pins labelled by their GPIO number):
//   the potentiometer's two outer legs to 3V3 and GND, its middle leg (the wiper) to 2
//   4 to an LED's anode (the long leg) through a 220 ohm resistor, the LED's cathode to GND
// GPIO 2 is ADC1's channel 1 (ADC1 is the converter a Wi-Fi program can still read), GPIO 4 the LED pin of the other
// ESP32-S3 examples, which the LEDC reaches through the GPIO matrix: neither is a strapping pin, USB, UART0, the module's
// flash or PSRAM, JTAG or the RGB LED.
//
// It is examples\pico-adc-pwm with the S3's pins. The reading is 0 to 4095 (12 bits at 12 dB: 4095 is about 3.1 V on the
// S3), so the LED is fully on a little before the knob's end; the volts come from Adc.Volts, which takes the chip's own
// calibration, as each chip's reference differs. No heap: numbers, and text printed straight away. The portable API
// alone: for a Pico, change the pin numbers and build with -t pico.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\Esp32s3AdcPwm.dll -t esp32s3-devkitc
// Flash:     chipsharp flash bin\Release\net10.0\Esp32s3AdcPwm.dll -t esp32s3-devkitc (see README.md)
// Simulate (the knob at 1.65 V, turned up to 3 V at 300 ms and down to 0.5 V at 600 ms):
//   chipsim esp32s3 chipsharp-output\esp32s3-devkitc\Esp32s3AdcPwm.rom.bin --ms 900 --adc GPIO2=1.65V --adc GPIO2=3V@300ms --adc GPIO2=0.5V@600ms

using System;
using ChipSharp.Hardware;

const int Knob = 2;  // the potentiometer's wiper: 0 to 3.3 V (ADC1, channel 1)
const int Lamp = 4;  // the LED

Adc.Input(Knob);
Pwm.Output(Lamp, 1000); // 1000 periods a second: too fast to see the LED blink
var shown = -1000;
while (true)
{
    var reading = Adc.Read(Knob);                     // 0 to 4095
    Pwm.Duty(Lamp, reading / 4095.0);                 // 0 (off) to 1 (fully on)
    var millivolts = (int)(Adc.Volts(Knob) * 1000);   // the chip's own calibration
    if (millivolts >= shown + 100 || millivolts <= shown - 100)
    {
        Console.WriteLine($"knob {millivolts / 1000}.{millivolts % 1000:D3} V, LED {reading * 100 / 4095}%");
        shown = millivolts;
    }

    Timing.DelayMilliseconds(20);
}
