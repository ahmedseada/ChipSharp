using System;
using ChipSharp.Hardware;

// A Bluetooth LE beacon: nRF Connect's scan lists "ChipSharp", with manufacturer data FF FF (the company id the
// Bluetooth SIG keeps for tests) and a count that goes up once a second; the LED (P0.15) toggles with each.
const int Led = 15;
Console.WriteLine("ChipSharp beacon: look for \"ChipSharp\" in nRF Connect's scan");
Pin.Output(Led);
Span<byte> data = stackalloc byte[] { 0xFF, 0xFF, 0 };
while (true)
{
    Ble.Advertise("ChipSharp", data);
    Pin.Toggle(Led);
    Timing.DelayMilliseconds(1000);
    data[2]++;
}
