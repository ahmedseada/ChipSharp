// page: docs/components/displays.md
// counts: flash
// rows: Tft over SpiWrite: pico uno ch32v003-evt esp32c5-devkitc esp32-devkitc esp32s3-devkitc
// held: Tft pico: | flash | #
// held: Tft uno: | flash | ... | #
//
// The ILI9341 TFT: filled, a rectangle, a line, text at two scales, a number. The program of DisplaySizeTests.

Spi.Open(Board.SpiBus, sck: Board.Sck, tx: Board.Mosi, rx: Board.Miso, frequency: 1_000_000, mode: 0);
#if SpiWrite
Pin.Output(Board.Cs);
Pin.Write(Board.Cs, true);
Pin.Output(Board.Dc);
Pin.Write(Board.Dc, true);
Pin.Output(Board.Reset);
Pin.Write(Board.Reset, true);
Span<byte> bytes = stackalloc byte[64];
Spi.Write(Board.SpiBus, bytes);
Timing.DelayMilliseconds(bytes[0]);
var ok = bytes[1] == 1;
#else
var tft = new Tft(Board.SpiBus, cs: Board.Cs, dc: Board.Dc, reset: Board.Reset, panel: TftPanel.Ili9341, rotation: 1);
tft.Open();
tft.Fill(Tft.Black);
tft.Rect(10, 10, 100, 50, Tft.Rgb565(255, 128, 0));
tft.Line(0, 0, 50, 30, Tft.Green);
tft.Write(10, 80, "Hello", Tft.White, Tft.Black, scale: 2);
tft.Write(10, 100, 42, Tft.White, Tft.Black);
var ok = tft.Width == 320;
#endif
Pin.Output(Board.Led);
Pin.Write(Board.Led, ok);
