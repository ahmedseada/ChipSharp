// The serial port of the two-chips scenarios that asks, on an Uno: its one port (D1 TX, D0 RX) at 115200 baud, which is
// its console's too, so it says what it found with its pins. Five questions of a byte each, a millisecond apart (10, 20,
// ...); D13 high once every answer was the question plus one, D12 high at the first one that was not; then a break of
// 100 us.
using ChipSharp.Hardware;

Pin.Output(13);
Pin.Output(12);
Uart.Open(0, tx: 1, rx: 0, 115_200);
Timing.DelayMilliseconds(1);
var right = 0;
for (var i = 1; i <= 5; i++)
{
    Uart.WriteByte(0, (byte)(10 * i));
    Timing.DelayMilliseconds(1);
    if (Uart.ReadByte(0) == 10 * i + 1)
    {
        right++;
    }
    else
    {
        Pin.Write(12, true);
    }
}

Pin.Write(13, right == 5);
Uart.SendBreak(0, 100, 20);
