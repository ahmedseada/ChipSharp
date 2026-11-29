// Two potentiometers on the Arduino Nano's A6 and A7, read and printed on the console each time one is turned: what
// the Uno cannot do, as its chip (the DIP) has no A6 and A7.
//
// The Nano's ATmega328P is the 32-pin TQFP, which has two more analog inputs than the Uno's DIP, ADC6 and ADC7: A6 and
// A7 on the Nano's header, pins 20 and 21 (Arduino's numbers, after A5's 19). They are analog inputs and nothing else,
// in no port of the chip: Adc reads them, 0 to 1023 for 0 to 5 V, as A0 to A5, but they have no digital input or
// output, no pull-up and no pin change interrupt, and chipsharp check -t nano refuses them for Pin, Pin.Watch and
// Pwm. (-t uno refuses 20 and 21 for Adc too.) Over the serial port (USART0: D1 sends, 115200 baud) a line each time
// a knob moves by 8 or more (about 40 mV), the readings and the volts they are, in thousandths:
//   ChipSharp on an Arduino Nano: the knobs on A6 and A7
//   A6 204 (996 mV), A7 819 (3999 mV)
//
// Wire each potentiometer's ends to 5V and GND, and one's wiper to A6, the other's to A7. No heap: numbers, and text
// printed straight away. Build and flash it as examples/nano-blink says, with NanoAnalog.dll; simulate it with the
// knobs at 1 V and 4 V, then A6 turned to 2.5 V at 0.4 s and A7 to 0 V at 0.7 s:
//   node ..\..\tools\avr-sim\run.mjs chipsharp-output\nano\NanoAnalog.hex --ms 1000 --adc A6=1V --adc A7=4V --adc A6=2.5V@400ms --adc A7=0V@700ms

using ChipSharp.Hardware;

const int Knob6 = 20;    // A6, the first potentiometer's wiper: 0 to 5 V
const int Knob7 = 21;    // A7, the second's

Adc.Input(Knob6);
Adc.Input(Knob7);
Console.WriteLine("ChipSharp on an Arduino Nano: the knobs on A6 and A7");
var shown6 = -100;
var shown7 = -100;
while (true)
{
    var reading6 = Adc.Read(Knob6);                // 0 to 1023
    var reading7 = Adc.Read(Knob7);
    if (Moved(reading6, shown6) || Moved(reading7, shown7))
    {
        Console.WriteLine($"A6 {reading6} ({Millivolts(reading6)} mV), A7 {reading7} ({Millivolts(reading7)} mV)");
        shown6 = reading6;
        shown7 = reading7;
    }

    Timing.DelayMilliseconds(50);
}

// a change of 8 or more: a knob turned, not the last bit of a reading wavering
static bool Moved(int reading, int shown) => reading >= shown + 8 || reading <= shown - 8;

// the volts on the pin, in thousandths: the reading times 5 V over 1024, as Adc.Volts has them
static int Millivolts(int reading) => reading * 5000 / 1024;
