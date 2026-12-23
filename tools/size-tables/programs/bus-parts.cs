// page: docs/components/i2c-spi-parts.md
// counts: flash
// rows: Hc165 over SpiRead: pico uno ch32v003-evt esp32c5-devkitc esp32-devkitc esp32s3-devkitc stm8s103-board
// rows: Hc165OnPins over PinCalls: pico uno ch32v003-evt esp32c5-devkitc esp32-devkitc esp32s3-devkitc stm8s103-board
// rows: Mcp3008 over SpiTransfer: pico uno ch32v003-evt esp32c5-devkitc esp32-devkitc esp32s3-devkitc stm8s103-board
// rows: Pca9685 over I2cWrite: pico uno ch32v003-evt esp32c5-devkitc esp32-devkitc esp32s3-devkitc stm8s103-board
// held: Hc165OnPins pico: | on pins | #
// held: Hc165OnPins uno: | on pins | ... | #
//
// The 74HC165 over SPI and on pins, the MCP3008 and the PCA9685. The programs of BusPartSizeTests.

#if Hc165 || SpiRead || Mcp3008 || SpiTransfer
Spi.Open(Board.SpiBus, sck: Board.Sck, tx: Board.Mosi, rx: Board.Miso, frequency: 1_000_000, mode: 0);
#elif Pca9685 || I2cWrite
I2c.Open(Board.I2cBus, sda: Board.Sda, scl: Board.Scl, frequency: 100_000);
#endif
#if Hc165
var keys = new Hc165(Board.SpiBus, load: Board.Cs);
var ok = (keys.Read() ^ keys.ReadAll()) == 1;
#elif SpiRead
Pin.Output(Board.Cs);
Pin.Write(Board.Cs, true);
Span<byte> bytes = stackalloc byte[2];
Pin.Write(Board.Cs, false);
Timing.DelayMicroseconds(1);
Spi.Read(Board.SpiBus, bytes);
var ok = bytes[0] == 1;
#elif Hc165OnPins
var keys = Hc165.Pins(data: Board.F, clock: Board.G, load: Board.D);
var ok = (keys.Read() ^ keys.ReadAll()) == 1;
#elif PinCalls
Pin.Output(Board.D);
Pin.Write(Board.D, true);
Pin.Input(Board.F);
Pin.Output(Board.G);
Timing.DelayMicroseconds(1);
Pin.Write(Board.G, true);
var ok = Pin.Read(Board.F);
#elif Mcp3008
var adc = new Mcp3008(Board.SpiBus, cs: Board.Cs);
var ok = (adc.Read(0) ^ adc.ReadDifferential(1) ^ adc.Millivolts(2, 3300)) > 0;
#elif SpiTransfer
Pin.Output(Board.Cs);
Pin.Write(Board.Cs, true);
Span<byte> bytes = stackalloc byte[3];
Pin.Write(Board.Cs, false);
Spi.Transfer(Board.SpiBus, bytes, bytes);
Pin.Write(Board.Cs, true);
var ok = bytes[0] == 1;
#elif Pca9685
var servos = new Pca9685(Board.I2cBus);
var ok = servos.Open(50) && servos.Pulse(0, 1500) && servos.Duty(15, 1024) && servos.Off(1);
#elif I2cWrite
Span<byte> bytes = stackalloc byte[5];
var ok = I2c.Write(Board.I2cBus, 64, bytes);
Timing.DelayMicroseconds(500);
#endif
Pin.Output(Board.Led);
Pin.Write(Board.Led, ok);
