// The serial port of the two-chips scenarios that asks: UART1 (GPIO 4 TX, GPIO 5 RX) at 115200 baud. Five questions of
// a byte each, a millisecond apart (10, 20, ... while the button on GPIO 14 is up, 101, 102, ... while it is down), each
// answer printed; then five bytes at once and what came back; then a break of 100 us.
using System;
using ChipSharp.Hardware;

Pin.Input(14, Pull.Up);
Uart.Open(1, tx: 4, rx: 5, 115_200);
Timing.DelayMilliseconds(1);
for (var i = 1; i <= 5; i++)
{
    var question = Pin.Read(14) ? 10 * i : 100 + i;
    Uart.WriteByte(1, (byte)question);
    Timing.DelayMilliseconds(1);
    Console.WriteLine($"asked {question}, got {Uart.ReadByte(1)}");
}

Uart.Write(1, "hello"u8);
Timing.DelayMilliseconds(2);
Span<byte> back = stackalloc byte[8];
var count = Uart.Read(1, back);
Console.WriteLine($"{count} back: {back[0]} {back[1]} {back[2]} {back[3]} {back[4]}");
Uart.SendBreak(1, 100, 20);
Timing.DelayMilliseconds(1);
Console.WriteLine("done");
