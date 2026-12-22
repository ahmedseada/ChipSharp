// Text and shapes on the WeAct H743's own 0.96-inch LCD: an ST7735 of 80x160 on SPI4, drawn through Tft, turned to
// landscape (160x80), with a count that goes up once a second.
//
// The LCD is the board's (the H743-LCD variant): SCK on PE12 (pin 76), MOSI on PE14 (78), CS on PE11 (75), D/C on PE13
// (77), and its backlight on PE10 (74) through a P-MOSFET, so it is lit while PE10 is low. It has no reset pin of its own
// (the chip's reset resets it too), and SPI4 has no MISO here (PE13 is D/C). The panel is the IPS kind Adafruit calls the
// "mini plugin": BGR, inverted, 26 columns and 1 row in (TftPanel.St7735MiniPlugin), which in rotation 1 is what
// WeAct's own driver sets (MADCTL with MY, MV and BGR set; 1 column and 26 rows in). SPI4 runs at 12.5 MHz (its
// 100 MHz clock / 8), under the ST7735's 15 MHz for writes.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\H743Lcd.dll -t weact-h743
// Flash:     chipsharp flash bin\Release\net10.0\H743Lcd.dll -t weact-h743 (see README.md)

using ChipSharp.Components;
using ChipSharp.Hardware;

const int Backlight = 74;   // PE10: lit while low

Pin.Output(Backlight);
Pin.Write(Backlight, false);
Spi.Open(1, sck: 76, tx: 78, rx: -1, frequency: 12_500_000, mode: 0);   // SPI4: PE12, PE14
var tft = new Tft(bus: 1, cs: 75, dc: 77, panel: TftPanel.St7735MiniPlugin, rotation: 1);   // 160x80
tft.Open();
tft.Fill(Tft.Black);
tft.Write(4, 4, "ChipSharp", Tft.White, Tft.Black, scale: 2);
tft.Rect(4, 24, 152, 2, Tft.Blue);
tft.Write(4, 32, "STM32H743 400 MHz", Tft.Green, Tft.Black);
tft.Line(4, 76, 155, 44, Tft.Red);

var seconds = 0;
while (true)
{
    tft.Write(4, 48, "up", Tft.White, Tft.Black);
    tft.Write(22, 48, seconds, Tft.White, Tft.Black);
    tft.Write(70, 48, "s", Tft.White, Tft.Black);
    Timing.DelayMilliseconds(1000);
    seconds++;
}
