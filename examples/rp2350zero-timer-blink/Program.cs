// Blinks an LED on the Waveshare RP2350-Zero from a timer interrupt: on for half a second, off for half a second,
// forever, while Main does nothing at all.
//
// Timing.EveryMilliseconds starts the timer; from then on the chip runs the [Interrupt(Event.Timer)] method every
// 500 ms, whatever Main is doing (the RP2350's TIMER0 alarm, numbered past the chip's 52 interrupts as the timer event).
// The LED is your own, on GPIO 15 through a resistor, as examples\rp2350zero-blink says. Build it with ChipSharp for the
// target "rp2350-zero":
//
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\Rp2350ZeroTimerBlink.dll -t rp2350-zero
//     chipsharp flash bin\Release\net10.0\Rp2350ZeroTimerBlink.dll -t rp2350-zero   # BOOT held while plugging in

using ChipSharp.Hardware;

Pin.Output(15);                 // your LED, through its resistor
Timing.EveryMilliseconds(500);  // Toggle runs 500 ms from now, and every 500 ms after that
while (true)
{
    // nothing to do here: the timer interrupt blinks the LED
}

partial class Program
{
    // Nothing in the program calls it: the chip does, when the timer fires.
    [Interrupt(Event.Timer)]
    static void Toggle() => Pin.Toggle(15);
}
