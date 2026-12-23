// page: docs/components/displays.md
// counts: flash
// rows: St7796 Ili9488: uno pico esp32s3-devkitc nrf52840-supermini
// held: St7796 uno: | `St7796` | # KB
// held: St7796 pico: | `St7796` | ... | # KB
//
// The 320x480 TFTs: filled, a rectangle, a line, text at two scales, a number.

Spi.Open(Board.SpiBus, sck: Board.Sck, tx: Board.Mosi, rx: Board.Miso, frequency: 8_000_000, mode: 0);
#if St7796
var tft = new St7796(Board.SpiBus, cs: Board.Cs, dc: Board.Dc, reset: Board.Reset);
#else
var tft = new Ili9488(Board.SpiBus, cs: Board.Cs, dc: Board.Dc, reset: Board.Reset);
#endif
tft.Open();
tft.Fill(Color.Navy);
tft.Rect(300, 100, 100, 40, Color.Orange);
tft.Line(0, 0, 100, 60, Color.Red);
tft.Write(10, 10, "Hello", Color.White, Color.Navy);
tft.Write(10, 40, "Big", Color.White, Color.Navy, scale: 3);
tft.Write(10, 80, -1234, Color.White, Color.Navy);
