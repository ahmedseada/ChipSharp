// page: docs/components/serial-bus-parts.md
// counts: flash
// rows: DfPlayer Tmc2209 Mcp2515 Sx1276 ModbusMaster: uno pico esp32s3-devkitc nrf52840-supermini
// rows: Sx1262 Sx1276LikeSx1262: uno pico esp32s3-devkitc nrf52840-supermini
// held: DfPlayer uno: | `DfPlayer` | # KB
// held: DfPlayer pico: | `DfPlayer` | ... | # KB
//
// The MP3 player, the stepper driver, CAN, the two LoRa radios and Modbus: opened, then a loop. (The two radios of the last
// two rows run one and the same program, so that they can be compared.)

#if UNO
const int SpiSpeed = 4_000_000;
#else
const int SpiSpeed = 8_000_000;
#endif
#if DfPlayer
Uart.Open(Board.Port, tx: Board.Tx, rx: Board.Rx, baud: 9600);
var player = new DfPlayer(Board.Port);
if (player.Open())
{
    player.Volume(15);
    player.PlayMp3(1);
}

while (true)
{
    if (player.Poll(out var track) == DfPlayerEvent.Finished) player.PlayMp3(track + 1);
}
#elif Tmc2209
Uart.Open(Board.Port, tx: Board.Tx, rx: Board.Rx, baud: 115200);
var driver = new Tmc2209(Board.Port);
if (driver.Open() && driver.Current(600) && driver.Microsteps(16) && driver.StallThreshold(50))
{
    var axis = new StepDir(step: Board.A, dir: Board.B, enable: Board.G);
    while (driver.StallGuard > 100) axis.Step(16, stepsPerSecond: 1600);
    axis.Enable(false);
}
#elif Mcp2515
Spi.Open(Board.SpiBus, sck: Board.Sck, tx: Board.Mosi, rx: Board.Miso, frequency: SpiSpeed, mode: 0);
var bus = new Mcp2515(Board.SpiBus, cs: Board.Cs);
if (bus.Open(bitrate: 500_000, crystal: 8_000_000))
{
    bus.Filter(0, 512, 2040);
    while (true)
    {
        if (bus.Receive(out var frame))
        {
            frame.Id++;
            bus.Send(frame);
        }
    }
}
#elif Sx1276
Spi.Open(Board.SpiBus, sck: Board.Sck, tx: Board.Mosi, rx: Board.Miso, frequency: SpiSpeed, mode: 0);
var radio = new Sx1276(Board.SpiBus, cs: Board.Cs, reset: Board.Reset);
if (radio.Open(868_100_000))
{
    Span<byte> packet = stackalloc byte[64];
    radio.StartListening();
    while (true)
    {
        var length = radio.Receive(packet);
        if (length > 0) radio.Send(packet[..length]);
    }
}
#elif Sx1262 || Sx1276LikeSx1262
Spi.Open(Board.SpiBus, sck: Board.Sck, tx: Board.Mosi, rx: Board.Miso, frequency: 8_000_000, mode: 0);
#if Sx1262
var radio = new Sx1262(Board.SpiBus, cs: Board.Cs, busy: Board.Busy, reset: Board.Reset);
#else
var radio = new Sx1276(Board.SpiBus, cs: Board.Cs, reset: Board.Reset);
#endif
if (!radio.Open(868_100_000)) return;
radio.StartListening();
Span<byte> packet = stackalloc byte[32];
while (true)
{
    var length = radio.Receive(packet);
    if (length > 0) radio.Send(packet[..length]);
}
#elif ModbusMaster
var bus = new ModbusMaster(Board.Port, tx: Board.Tx, rx: Board.Rx, baud: 19200, driverEnable: Board.DriverEnable);
Span<ushort> registers = stackalloc ushort[2];
while (true)
{
    if (bus.ReadRegisters(17, 107, registers)) bus.WriteCoil(17, 0, registers[0] > 500);
    Timing.DelayMilliseconds(100);
}
#endif
