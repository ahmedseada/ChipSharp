// page: docs/components/displays.md
// counts: flash
// rows: Tft Tft3Wire: uno pico esp32s3-devkitc nrf52840-supermini
// held: Tft uno: | Flash of a program that fills, draws ...: `uno` | # KB
// held: Tft pico: | `pico` | # KB | ... KB | | `nrf52840-supermini` |
//
// The ILI9341 on four wires and on three: filled, a rectangle, a line, text at two scales, a number.

#if NRF52840_SUPERMINI || UNO
const int Speed = 8_000_000;
#else
const int Speed = 10_000_000;
#endif
Spi.Open(Board.SpiBus, Board.Sck, Board.Mosi, -1, Speed, 0);
#if Tft
var tft = new Tft(Board.SpiBus, cs: Board.Cs, dc: Board.Dc, reset: Board.Reset, panel: TftPanel.Ili9341, rotation: 1);
#else
var tft = new Tft3Wire(Board.SpiBus, cs: Board.Cs, reset: Board.Reset, panel: TftPanel.Ili9341, rotation: 1);
#endif
Pin.Output(Board.Led);
tft.Open();
Pin.Write(Board.Led, true);
tft.Fill(Color.Black);
Pin.Write(Board.Led, false);
tft.Rect(10, 10, 100, 50, Color.Orange);
tft.Line(0, 0, 100, 60, Color.Red);
Pin.Write(Board.Led, true);
tft.Write(10, 80, "Hello 123", Color.White, Color.Black, scale: 2);
Pin.Write(Board.Led, false);
tft.Write(10, 100, "Hello", Color.White, Color.Black);
tft.Write(10, 120, 42, Color.White, Color.Black);
while (true) { }
