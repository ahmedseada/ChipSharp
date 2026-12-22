// The LIN responder of the two-chips scenarios: UART1 (GPIO 4 TX, GPIO 5 RX) at 19200 baud, looked at in the timer event
// every 200 us. Frame 16 (one byte) is the lamp, on GPIO 15; frame 17 is answered with the lamp and the frames 16 taken.
using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

Pin.Output(15);
Uart.Open(1, tx: 4, rx: 5, Lin.Baud);
Console.WriteLine("LIN responder");
Timing.EveryMicroseconds(200);
var lit = -1;
while (true)
{
    var lamp = Node.Lamp;
    if (lamp != lit)
    {
        lit = lamp;
        Pin.Write(15, lamp != 0);
        Console.WriteLine($"lamp {lamp}, {Node.Commands} commands");
    }
}

static class Node
{
    private static LinResponder _node = new LinResponder(port: 1);
    public static volatile int Lamp;
    public static volatile int Commands;

    [Interrupt(Event.Timer)]
    private static void Poll()
    {
        while (true)
        {
            switch (_node.Update(true))
            {
                case LinEvent.None:
                    return;
                case LinEvent.Header when _node.Id == 16:
                    _node.Receive(length: 1);
                    break;
                case LinEvent.Header when _node.Id == 17:
                    _node.Respond((byte)Lamp, (byte)Commands);
                    break;
                case LinEvent.Received:
                    Lamp = _node[0] & 1;
                    Commands++;
                    break;
            }
        }
    }
}
