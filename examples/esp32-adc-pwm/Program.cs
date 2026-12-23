// A potentiometer sets an LED's brightness on an ESP32-DevKitC: the program reads the knob's voltage on an analog input
// and drives the LED with PWM, high for as much of each millisecond as the knob is turned up. Each change of 0.1 V or
// more goes to the console (UART0, the board's USB port, 115200 baud):
//
//   knob 1.650 V, LED 50%
//
// Wiring on the ESP32-DevKitC (pins labelled by their GPIO number):
//   the potentiometer's two outer legs to 3V3 and GND, its middle leg (the wiper) to 32
//   23 to an LED's anode (the long leg) through a 220 ohm resistor, the LED's cathode to GND
// GPIO 32 is ADC1's channel 4 (ADC1 is the converter a Wi-Fi program can still read), GPIO 23 a plain digital pad that
// the LEDC reaches through the GPIO matrix: neither is a strapping pin, the module's flash, the console's or JTAG's.
//
// It is examples\pico-adc-pwm with the ESP32's pins. The reading is 0 to 4095 (12 bits at 12 dB, about 3.3 V at the
// top); the volts come from Adc.Volts, which takes the chip's own calibration from its eFuses, as each chip's reference
// differs. No heap: numbers, and text printed straight away. The portable API alone: for a Pico, change the pin numbers
// and build with -t pico.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\Esp32AdcPwm.dll -t esp32-devkitc
// Flash:     chipsharp flash bin\Release\net10.0\Esp32AdcPwm.dll -t esp32-devkitc (see README.md)
// Simulate (the knob at 1.65 V, turned up to 3 V at 300 ms and down to 0.5 V at 600 ms):
//   chipsim esp32 chipsharp-output\esp32-devkitc\Esp32AdcPwm.rom.bin --ms 900 --adc GPIO32=1.65V --adc GPIO32=3V@300ms --adc GPIO32=0.5V@600ms

using System;
using ChipSharp.Hardware;

const int Knob = 32; // the potentiometer's wiper: 0 to 3.3 V (ADC1, channel 4)
const int Lamp = 23; // the LED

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
