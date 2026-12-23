// page: docs/components/radio-parts.md
// counts: image
// rows: Hc12 over Calls: uno pico esp32s3-devkitc nrf52840-supermini
// held: Hc12 uno: | `Open`, `Channel`, `Power` ... | #
// held: Hc12 pico: | `Open`, `Channel`, `Power` ... | ... | #
//
// The HC-12 radio: opened, its channel and power set, then an echo of what it hears.

Uart.Open(Board.Port, tx: Board.Tx, rx: Board.Rx, baud: 9600);
#if Hc12
var radio = new Hc12(Board.Port, set: Board.F);
if (radio.Open() && radio.Channel(21) && radio.Power(Hc12Power.Minus1Dbm))
{
    while (true)
    {
        var c = radio.ReadByte();
        if (c >= 0) radio.WriteByte((byte)c);
    }
}
#elif Calls
Pin.Low(Board.F);
Timing.DelayMilliseconds(40);
Pin.Release(Board.F);
while (true)
{
    var c = Uart.ReadByte(Board.Port);
    if (c >= 0) Uart.WriteByte(Board.Port, (byte)c);
}
#endif
