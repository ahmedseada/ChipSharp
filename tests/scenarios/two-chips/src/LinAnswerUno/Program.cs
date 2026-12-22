// The LIN responder of the two-chips scenarios on an Uno: its one port (D1 TX, D0 RX) at 19200 baud, which is its
// console's too, so it shows the lamp on D13; looked at from Main's loop. Frame 16 (one byte) is the lamp; frame 17 is
// answered with the lamp and the frames 16 taken.
using ChipSharp.Components;
using ChipSharp.Hardware;

class Program
{
    static LinResponder s_node = new LinResponder(0);
    static int s_lamp;
    static int s_commands;

    static void Main()
    {
        Pin.Output(13);
        Uart.Open(0, tx: 1, rx: 0, Lin.Baud);
        while (true)
        {
            while (s_node.Update() is var what && what != LinEvent.None)
            {
                if (what == LinEvent.Header && s_node.Id == 16)
                {
                    s_node.Receive(1);
                }
                else if (what == LinEvent.Header && s_node.Id == 17)
                {
                    s_node.Respond((byte)s_lamp, (byte)s_commands);
                }
                else if (what == LinEvent.Received)
                {
                    s_lamp = s_node[0] & 1;
                    s_commands++;
                    Pin.Write(13, s_lamp != 0);
                }
            }
        }
    }
}
