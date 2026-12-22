// The serial port of the two-chips scenarios that answers, on an Uno: its one port (D1 TX, D0 RX) at 115200 baud, which
// is its console's too, so it says what it does with its pins. Each byte that comes goes back plus one, and D13 changes
// with each; D12 goes high at a break.
using ChipSharp.Hardware;

Pin.Output(13);
Pin.Output(12);
Uart.Open(0, tx: 1, rx: 0, 115_200);
var count = 0;
while (true)
{
    if (Uart.BreakReceived(0))
    {
        Pin.Write(12, true);
    }

    var value = Uart.ReadByte(0);
    if (value >= 0)
    {
        Uart.WriteByte(0, (byte)(value + 1));
        count++;
        Pin.Write(13, (count & 1) != 0);
    }
}
