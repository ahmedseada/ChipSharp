// page: docs/components/serial-bus-parts.md
// counts: image
// rows: Pms5003 MhZ19 over Calls: pico uno esp32s3-devkitc nrf52840-supermini
// held: Pms5003 pico: | `Pms5003` | #
// held: Pms5003 uno: | `Pms5003` | ... | #
//
// The air sensors on a serial port: opened, then read in a loop and what they give printed.

Uart.Open(Board.Port, tx: Board.Tx, rx: Board.Rx, baud: 9600);
#if Calls
Uart.WriteByte(Board.Port, 1);
Timing.DelayMilliseconds(1);
Console.WriteLine(Uart.ReadByte(Board.Port));
#elif Pms5003
var sensor = new Pms5003(Board.Port);
sensor.Open();
while (true)
{
    if (sensor.Read()) Console.WriteLine(sensor.Pm1 + sensor.Pm25 + sensor.Pm10);
    Timing.DelayMilliseconds(100);
}
#elif MhZ19
var sensor = new MhZ19(Board.Port);
sensor.Open();
while (true)
{
    if (sensor.Read()) Console.WriteLine(sensor.Ppm);
    Timing.DelayMilliseconds(5000);
}
#endif
