// page: docs/components/bluetooth-modules.md
// counts: flash
// rows: Hm10 Hc05 Hc06 over Echo: uno pico
// held: Hc05 uno: | `Hc05` | # KB |
// held: Hc05 pico: | `Hc05` | ... KB | # KB |
//
// The Bluetooth modules: opened, named (and for the HC-05 and HC-06 a password), and an echo of what the phone sends.

Uart.Open(Board.Port, tx: Board.Tx, rx: Board.Rx, baud: 9600);
#if Hm10
var module = new Hm10(Board.Port);
if (module.Open()) module.Name("ChipSharp");
#elif Hc05
var module = new Hc05(Board.Port, key: Board.A);
if (module.Open() && module.Name("ChipSharp")) module.Password("4321");
#elif Hc06
var module = new Hc06(Board.Port);
if (module.Open() && module.Name("ChipSharp")) module.Password("4321");
#elif Echo
var module = new UartPort(Board.Port);
#endif
while (true)
{
    var c = module.ReadByte();
    if (c >= 0) module.WriteByte((byte)c);
}
