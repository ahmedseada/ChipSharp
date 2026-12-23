// page: docs/components/sd-card-fat.md
// counts: flash
// rows: examples/pico-sd-log: pico
// rows: Logger LoggerWithoutConsole: pico uno ch32v003-evt
// held: examples/pico-sd-log pico: takes # KB on the Pico; the same program does not fit the Uno
// held: LoggerWithoutConsole uno: # KB without its console lines
//
// examples/pico-sd-log on any board's pins: a reading a second appended to LOG.TXT, with the example's console lines and without.

const int Knob =
#if UNO
    14;
#else
    26;
#endif

Pin.Output(Board.Led);
Adc.Input(Knob);

var card = new SdCard(Board.SpiBus, sck: Board.Sck, tx: Board.Mosi, rx: Board.Miso, chipSelect: Board.Cs);
if (!card.Open())
{
#if Logger
    Console.WriteLine($"No SD card to log on: {card.Error}");
#endif
    Failed();
}

Span<byte> sector = stackalloc byte[512];
var disk = new Fat<SdCard>(card, sector);
if (!disk.Mount())
{
#if Logger
    Console.WriteLine($"No FAT16 or FAT32 volume on the card: {disk.Error}");
#endif
    Failed();
}

#if Logger
Console.WriteLine($"Logging to LOG.TXT on the card's {disk.Type} volume, {card.BlockCount / 2048} MB");
#endif
Span<byte> line = stackalloc byte[32];
for (var count = 1; ; count++)
{
    var reading = Adc.Read(Knob);
    var millivolts = reading * 3300 / 4095;
    var length = Number(line, 0, count);
    length = Text(line, length, ": "u8);
    length = Number(line, length, reading);
    length = Text(line, length, " ("u8);
    length = Number(line, length, millivolts);
    length = Text(line, length, " mV)\r\n"u8);
    if (!(disk.Append("LOG.TXT", out var log) && disk.Write(ref log, line[..length]) == length && disk.Close(ref log)))
    {
#if Logger
        Console.WriteLine($"LOG.TXT not written: {disk.Error} (the card: {disk.Device.Error})");
#endif
        Failed();
    }

#if Logger
    Console.WriteLine($"{count}: {reading} ({millivolts} mV)");
#endif
    Pin.Toggle(Board.Led);
    Timing.DelayMilliseconds(1000);
}

static int Number(Span<byte> line, int at, int value)
{
    var end = at + 1;
    for (var rest = value; rest >= 10; rest /= 10) end++;
    for (var i = end - 1; i >= at; i--)
    {
        line[i] = (byte)('0' + value % 10);
        value /= 10;
    }

    return end;
}

static int Text(Span<byte> line, int at, ReadOnlySpan<byte> text)
{
    text.CopyTo(line[at..]);
    return at + text.Length;
}

static void Failed()
{
    while (true)
    {
        Pin.Toggle(Board.Led);
        Timing.DelayMilliseconds(100);
    }
}
