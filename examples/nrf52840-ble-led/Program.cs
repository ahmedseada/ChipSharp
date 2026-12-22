using System;
using ChipSharp.Hardware;

// A Bluetooth LE peripheral: Nordic's LED Button Service, which nRF Connect knows. A phone connects to "ChipSharp LED",
// writes the LED's characteristic (01 on, 00 off) and subscribes to the button's, which the chip notifies at each press
// and release. The LED is the board's (P0.15); the button is a push button from P0.22 to GND.
const int Led = 15, Button = 22;                                     // P0.15, P0.22
const string Service = "00001523-1212-EFDE-1523-785FEABCD123";       // Nordic's LED Button Service
const string ButtonState = "00001524-1212-EFDE-1523-785FEABCD123";   // its button: 1 pressed, 0 released
const string LedState = "00001525-1212-EFDE-1523-785FEABCD123";      // its LED: 1 on, 0 off

Console.WriteLine("ChipSharp LED: connect to \"ChipSharp LED\" in nRF Connect");
Pin.Output(Led);
Pin.Input(Button, Pull.Up);                                          // high until pressed
var button = Ble.Characteristic(Service, ButtonState, BleAccess.Read | BleAccess.Notify, maxLength: 1);
var led = Ble.Characteristic(Service, LedState, BleAccess.Read | BleAccess.Write, maxLength: 1);
Span<byte> value = stackalloc byte[1];                               // 0: released, off
Ble.Write(button, value);                                            // what a phone reads first
Ble.Write(led, value);
Ble.Start("ChipSharp LED");                                          // advertises; again after each disconnect

var connected = false;
var pressed = false;
while (true)
{
    if (Ble.IsConnected != connected)
    {
        connected = !connected;
        Console.WriteLine(connected ? "a phone connected" : "the phone went: advertising again");
    }

    if (Ble.Read(led, value) == 1)                                   // what the phone wrote, the oldest first
    {
        Pin.Write(Led, value[0] != 0);
        Console.WriteLine(value[0] != 0 ? "LED on" : "LED off");
    }

    if (!Pin.Read(Button) != pressed)                                // pressed: the pin is low
    {
        pressed = !pressed;
        value[0] = (byte)(pressed ? 1 : 0);
        Ble.Write(button, value);                                    // a notification when the phone subscribed
    }

    Timing.DelayMilliseconds(10);                                    // the button's bounce settles; the chip sleeps
}
