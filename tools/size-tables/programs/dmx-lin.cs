// page: docs/components/dmx-lin.md
// counts: flash
// rows: DmxSender DmxReceiver LinCommander LinResponder: uno pico esp32s3-devkitc nrf52840-supermini
// rows: DmxSendOnly: stm8s103-board
// held: DmxSender uno: | `DmxSender` | # KB
// held: DmxSender pico: | `DmxSender` | ... | # KB
//
// DMX512 and LIN: a sender of 256 slots, a lamp of 8, a commander that sends and asks, a responder that answers and takes.

#if DmxSendOnly
Uart.Open(Board.Port, Board.Tx, Board.Rx, Dmx.Baud, UartParity.None, 8, UartStopBits.Two);
var dmx = new DmxSender(Board.Port, Board.DriverEnable);
Bytes32 slots = default;
while (true) dmx.Send(slots);
#elif DmxSender
Uart.Open(Board.Port, Board.Tx, Board.Rx, Dmx.Baud, UartParity.None, 8, UartStopBits.Two);
var dmx = new DmxSender(Board.Port, Board.DriverEnable);
Bytes256 slots = default;
for (var i = 0; i < 256; i++) slots[i] = (byte)(i + 1);
dmx.Send(slots[..24]);
dmx.Send(slots);
while (true) dmx.Update(slots);
#elif DmxReceiver
Uart.Open(Board.Port, Board.Tx, Board.Rx, Dmx.Baud, UartParity.None, 8, UartStopBits.Two);
Pin.Output(Board.Led);
var dmx = new DmxReceiver(Board.Port, firstSlot: 17);
Bytes8 slots = default;
while (true)
{
    switch (dmx.Update(slots))
    {
        case DmxEvent.Frame: Pin.Write(Board.Led, slots[0] >= 128); break;
        case DmxEvent.SignalLost: Pin.Write(Board.Led, false); break;
    }
}
#elif LinCommander
Uart.Open(Board.Port, Board.Tx, Board.Rx, Lin.Baud);
Pin.Output(Board.Led);
var bus = new LinCommander(Board.Port);
Bytes8 state = default;
while (true)
{
    bus.Send(16, 1, 128);
    if (bus.Request(17, state[..2]) == LinStatus.Ok) Pin.Write(Board.Led, state[0] != 0);
    Timing.DelayMilliseconds(20);
}
#elif LinResponder
Uart.Open(Board.Port, Board.Tx, Board.Rx, Lin.Baud);
Pin.Output(Board.Led);
var node = new LinResponder(Board.Port);
byte count = 0;
while (true)
{
    switch (node.Update())
    {
        case LinEvent.Header when node.Id == 17: node.Respond(count++, 7); break;
        case LinEvent.Header when node.Id == 16: node.Receive(2); break;
        case LinEvent.Received: Pin.Write(Board.Led, node[0] != 0); break;
    }
}
#endif
