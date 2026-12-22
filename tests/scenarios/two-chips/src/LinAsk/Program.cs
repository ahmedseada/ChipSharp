// The LIN commander of the two-chips scenarios: UART1 (GPIO 4 TX, GPIO 5 RX) at 19200 baud. Six times, 4 ms apart: frame
// 16 with the lamp (1 while the button on GPIO 14 is down), then frame 17 asked for, two bytes (the responder's lamp and
// the frames 16 it has taken); each round printed with the two statuses (0 is Ok).
using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

Pin.Input(14, Pull.Up);
Uart.Open(1, tx: 4, rx: 5, Lin.Baud);
var commander = new LinCommander(1);
Span<byte> state = stackalloc byte[2];
Timing.DelayMilliseconds(2);
for (var round = 0; round < 6; round++)
{
    var lamp = Pin.Read(14) ? (byte)0 : (byte)1;
    var sent = commander.Send(16, lamp);
    var asked = commander.Request(17, state);
    Console.WriteLine($"{round}: sent {lamp} {(int)sent}, asked {(int)asked} {state[0]} {state[1]}");
    Timing.DelayMilliseconds(4);
}
