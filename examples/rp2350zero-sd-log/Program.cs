// Logs a reading to an SD card: once a second the Waveshare RP2350-Zero reads a potentiometer on GPIO 26 and appends a
// line to LOG.TXT on the card, which a PC formatted (FAT16 or FAT32) and then opens as it is:
//
//   1: 2048 (1650 mV)
//   2: 2051 (1652 mV)
//
// the reading's number, the ADC's reading (0 to 4095) and its millivolts. Each line goes to the console too (UART0,
// GPIO 0, 115200 baud), and the LED toggles for each line written. The file is closed after each line, so taking the
// card out (or the power away) between two lines loses none. When there is no card, the card holds no FAT volume or a
// line cannot be written, the console says why and the LED blinks fast, for good.
//
// Wiring (README.md has the table): the card on SPI1, its SCK to GPIO 10, DI to GPIO 11 (SPI1's TX), DO to GPIO 12
// (SPI1's RX), CS to GPIO 13, VCC to 3V3, GND to GND; the potentiometer's ends to 3V3 and GND, its wiper to GPIO 26; an
// LED on GPIO 15 through a resistor. It is examples\pico-sd-log on SPI1 (the Pico's SPI0 pins, GPIO 16-19, are the
// WS2812's and pads under the RP2350-Zero). No heap: the volume's buffer and the line are on the stack, and the
// console's text is printed straight away.
//
// SdCard and Fat come from ChipSharp.Components: SdCard talks to the card in its SPI mode (400 kHz to wake it, then
// 4 MHz) and reads and writes its blocks of 512 bytes; Fat finds the volume on it and appends to the file, through the
// 512 bytes the program gives it. Build it with ChipSharp for the target "rp2350-zero", as README.md says:
//
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\Rp2350ZeroSdLog.dll -t rp2350-zero
//     chipsharp flash bin\Release\net10.0\Rp2350ZeroSdLog.dll -t rp2350-zero   # BOOT held while plugging in

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

const int Knob = 26; // the potentiometer's wiper: 0 to 3.3 V
const int Led = 15;  // your LED, through its resistor

Pin.Output(Led);
Adc.Input(Knob);

var card = new SdCard(bus: 1, sck: 10, tx: 11, rx: 12, chipSelect: 13);
if (!card.Open())
{
    Console.WriteLine($"No SD card to log on: {card.Error}");
    Failed(Led);
}

Span<byte> sector = stackalloc byte[512]; // the volume's one buffer
var disk = new Fat<SdCard>(card, sector);
if (!disk.Mount())
{
    Console.WriteLine($"No FAT16 or FAT32 volume on the card: {disk.Error}");
    Failed(Led);
}

Console.WriteLine($"Logging to LOG.TXT on the card's {disk.Type} volume, {card.BlockCount / 2048} MB");
Span<byte> line = stackalloc byte[32];
for (var count = 1; ; count++)
{
    var reading = Adc.Read(Knob);              // 0 to 4095
    var millivolts = reading * 3300 / 4095;

    // "1: 2048 (1650 mV)" and the line's end, as bytes: what the file holds
    var length = Number(line, 0, count);
    length = Text(line, length, ": "u8);
    length = Number(line, length, reading);
    length = Text(line, length, " ("u8);
    length = Number(line, length, millivolts);
    length = Text(line, length, " mV)\r\n"u8);

    // made, empty, the first time; the line at its end; the file's size and the FAT on the card
    if (!(disk.Append("LOG.TXT", out var log) && disk.Write(ref log, line[..length]) == length && disk.Close(ref log)))
    {
        Console.WriteLine($"LOG.TXT not written: {disk.Error} (the card: {disk.Device.Error})");
        Failed(Led);
    }

    Console.WriteLine($"{count}: {reading} ({millivolts} mV)");
    Pin.Toggle(Led);
    Timing.DelayMilliseconds(1000);
}

// Writes the digits of a number of 0 or more into the line from at on; where they end.
static int Number(Span<byte> line, int at, int value)
{
    var end = at + 1;
    for (var rest = value; rest >= 10; rest /= 10)
    {
        end++;
    }

    for (var i = end - 1; i >= at; i--)
    {
        line[i] = (byte)('0' + value % 10);
        value /= 10;
    }

    return end;
}

// Copies text into the line from at on; where it ends.
static int Text(Span<byte> line, int at, ReadOnlySpan<byte> text)
{
    text.CopyTo(line[at..]);
    return at + text.Length;
}

// Blinks the LED fast, for good: the card failed, and the console said why.
static void Failed(int led)
{
    while (true)
    {
        Pin.Toggle(led);
        Timing.DelayMilliseconds(100);
    }
}
