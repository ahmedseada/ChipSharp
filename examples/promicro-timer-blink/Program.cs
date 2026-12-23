// Blinks the Pro Micro's RX LED from a timer interrupt: on for half a second, off for half a second, forever, while
// Main does nothing at all. Not yet tried on a real board.
//
// Timing.EveryMilliseconds starts the timer event (Timer1's compare B, on the ATmega32U4); from then on the chip runs
// the [Interrupt(Event.Timer)] method every 500 ms, whatever Main is doing. The RX LED is on PB0 (pin 17), lit while
// the pin is low: Pin.Output(17) lights it, as its latch is low from start-up, and each tick toggles it. It is
// examples/nano-timer-blink's program with the Pro Micro's LED. Build and flash it as examples/promicro-blink says,
// with ProMicroTimerBlink.dll; simulate it:
//   node ..\..\tools\avr-sim\run.mjs chipsharp-output\promicro\ProMicroTimerBlink.hex --chip atmega32u4 --ms 1600

using ChipSharp.Hardware;

const int RxLed = 17;           // PB0: lit when low

Pin.Output(RxLed);
Timing.EveryMilliseconds(500);  // Toggle runs 500 ms from now, and every 500 ms after that
while (true)
{
    // nothing to do here: the timer interrupt blinks the LED
}

partial class Program
{
    // Nothing in the program calls it: the chip does, when the timer fires.
    [Interrupt(Event.Timer)]
    static void Toggle() => Pin.Toggle(17);
}
