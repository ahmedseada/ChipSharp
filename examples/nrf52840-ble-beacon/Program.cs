using System;
using ChipSharp.Hardware;

// A Bluetooth LE beacon: nRF Connect's scan lists "ChipSharp", with manufacturer data from BleCompany.Testing (the
// company identifier the Bluetooth SIG keeps for tests, which Ble.Advertise puts in front) and a count that goes up once
// a second; the LED (P0.15) toggles with each.
const int Led = 15;
Console.WriteLine("ChipSharp beacon: look for \"ChipSharp\" in nRF Connect's scan");
Pin.Output(Led);
Span<byte> count = stackalloc byte[1];
while (true)
{
    Ble.Advertise("ChipSharp", BleCompany.Testing, count);
    Pin.Toggle(Led);
    Timing.DelayMilliseconds(1000);
    count[0]++;
}
