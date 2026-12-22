// Blinks the Pro Micro's RX LED: on for half a second, off for half a second, forever. Not yet tried on a real board.
//
// This runs on the Pro Micro (5 V, 16 MHz, an ATmega32U4), not on .NET: build it with ChipSharp for the target
// "promicro", then flash the .hex through the board's USB port with chipsharp flash (avr-serial, through its Caterina
// bootloader), see README.md:
//
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\ProMicroBlink.dll -t promicro       # chipsharp-output\promicro\ProMicroBlink.hex
//     chipsharp flash bin\Release\net10.0\ProMicroBlink.dll -t promicro       # builds it, resets the board into Caterina, writes it
//     node ..\..\tools\avr-sim\run.mjs chipsharp-output\promicro\ProMicroBlink.hex --chip atmega32u4 --ms 1600
//
// The Pro Micro has no LED on D13 (the Leonardo's "L"): its two LEDs are the RX LED on PB0 (pin 17, the Leonardo's
// LED_BUILTIN_RX) and the TX LED on PD5 (pin 30), each lit while its pin is low. Pin.Output(17) makes the pin drive
// what its latch holds, low from start-up, so the LED lights at once; each Toggle turns it off or on. (Run on .NET,
// Pin.Output throws.)

using ChipSharp.Hardware;

const int RxLed = 17;       // PB0: lit when low

Pin.Output(RxLed);
while (true)
{
    Pin.Toggle(RxLed);
    Timing.DelayMilliseconds(500);
}
