// Sends DMX512 from a Raspberry Pi Pico through an RS485 transceiver: 24 slots, 40 times a second, all 0 until somebody
// presses the button. Each press of it (GPIO 15 to GND) takes slot 1 a step up: 64, 128, 192, 255, and 0 again. The
// other button (GPIO 14 to GND) takes it to 0 at once. The Pico's LED is on while slot 1 is above 0.
//
// UART1 sends the frames on GPIO 4 to the transceiver's DI. GPIO 6 drives its DE and /RE, and keeps the transceiver on
// the line from the first frame on. DmxSender.Update sends a piece of the frame at each turn of the loop, so nothing in
// the loop waits. README.md has the wiring and the parts. DMX512 has no error check: it must not control anything that
// could hurt somebody.

using ChipSharp.Components;
using ChipSharp.Hardware;

const int Led = 25;

Pin.Output(Led);
var up = new Button(pin: 15);
var off = new Button(pin: 14);

Uart.Open(1, tx: 4, rx: 5, Dmx.Baud, UartParity.None, dataBits: 8, UartStopBits.Two);
var dmx = new DmxSender(port: 1, driverEnable: 6);
Bytes32 slots = default;                      // slot 1 is slots[0]; all of them 0
var step = 0;
Console.WriteLine("DMX512: 24 slots, all 0. The button on GPIO 15 raises slot 1.");
while (true)
{
    up.Update();
    off.Update();
    if (up.Pressed || off.Pressed)
    {
        step = off.Pressed ? 0 : (step + 1) % 5;
        slots[0] = (byte)Math.Min(step * 64, 255);
        Pin.Write(Led, step > 0);
        Console.WriteLine($"slot 1: {slots[0]}");
    }

    dmx.Update(slots[..24]);
}
