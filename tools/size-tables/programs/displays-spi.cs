// page: docs/components/displays.md
// counts: image
// rows: Pcd8544Text Pcd8544Picture Ssd1680 Gc9a01 NoDisplay: uno pico esp32s3-devkitc nrf52840-supermini
// held: Pcd8544Text uno: | `Pcd8544`: text ... | #
// held: Pcd8544Text pico: | `Pcd8544`: text ... | ... | #
//
// "What these three take": the Nokia 5110's LCD, an e-paper and the round TFT, each set up and drawn on, and an LED.

Spi.Open(Board.SpiBus, sck: Board.Sck, tx: Board.Mosi, rx: -1, frequency: 1_000_000, mode: 0);
#if NoDisplay
Pin.Write(Board.Cs, true);
Pin.Output(Board.Cs);
Pin.Write(Board.Dc, true);
Pin.Output(Board.Dc);
Pin.Write(Board.Reset, true);
Pin.Output(Board.Reset);
Pin.Input(Board.Busy, Pull.Up);
Span<byte> bytes = stackalloc byte[8];
Spi.Write(Board.SpiBus, bytes);
Spi.WriteByte(Board.SpiBus, bytes[1]);
Timing.DelayMilliseconds(bytes[0]);
var ok = Pin.Read(Board.Busy);
#elif Pcd8544Text
var lcd = new Pcd8544(Board.SpiBus, cs: Board.Cs, dc: Board.Dc, reset: Board.Reset);
lcd.Open();
lcd.Line(0, "Hello");
lcd.Write(0, 2, "count");
lcd.Write(6, 2, 42);
lcd.Contrast(60);
lcd.Invert(false);
lcd.On(true);
lcd.Clear();
var ok = true;
#elif Pcd8544Picture
var lcd = new Pcd8544(Board.SpiBus, cs: Board.Cs, dc: Board.Dc, reset: Board.Reset);
lcd.Open();
Span<byte> frame = stackalloc byte[Pcd8544.FrameLength];
Frame.Clear(frame);
Frame.Line(frame, Pcd8544.Width, 0, 0, 83, 47, on: true);
Frame.Rect(frame, Pcd8544.Width, 10, 5, 40, 20, fill: false, on: true);
Frame.Text(frame, Pcd8544.Width, 10, 12, "Hello");
lcd.Show(frame);
var ok = true;
#elif Ssd1680
var paper = new Ssd1680(Board.SpiBus, cs: Board.Cs, dc: Board.Dc, reset: Board.Reset, busy: Board.Busy, Ssd1680Panel.Size122x250, rotation: 1);
var ok = paper.Open();
Span<byte> band = stackalloc byte[250];
for (var top = paper.FirstBand; top < paper.Height; top += 8)
{
    Frame.Clear(band);
    Frame.Rect(band, 250, 0, -top, 250, 122, fill: false, on: true);
    Frame.Text(band, 250, 10, 12 - top, "Hello");
    paper.Write(top, band);
}

ok = paper.Refresh() && ok;
paper.Sleep();
#elif Gc9a01
var round = new Gc9a01(Board.SpiBus, cs: Board.Cs, dc: Board.Dc, reset: Board.Reset);
round.Open();
round.Fill(Tft.Black);
round.Rect(10, 10, 100, 50, Tft.Rgb565(255, 128, 0));
round.Line(0, 0, 50, 30, Tft.Green);
round.Write(10, 80, "Hello", Tft.White, Tft.Black, scale: 2);
round.Write(10, 100, 42, Tft.White, Tft.Black);
var ok = true;
#endif
Pin.Output(Board.Led);
Pin.Write(Board.Led, ok);
