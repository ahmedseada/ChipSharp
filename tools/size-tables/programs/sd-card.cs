// page: docs/components/sd-card-fat.md
// counts: flash
// rows: SdCard over SpiCalls: pico uno ch32v003-evt esp32c5-devkitc esp32-devkitc esp32s3-devkitc
// rows: ExFat Fat over CardOnly: pico uno esp32s3-devkitc nrf52840-supermini ch32v003-evt
// rows: ExFat FatThenExFat: pico uno esp32s3-devkitc nrf52840-supermini ch32v003-evt
// held: SdCard pico: # KB of flash on the Pico, 2.6 KB of IRAM
// held: SdCard uno: on the ESP32 and the ESP32-S3, and # KB of flash on the Uno
//
// The SD card's driver by itself (the program of SdCardBuildTests), and a card's volume read with ExFat, with
// Fat, and with the one or the other, as the card has it.

#if SpiCalls
Pin.Output(Board.Cs);
Pin.Write(Board.Cs, true);
Spi.Open(Board.SpiBus, sck: Board.Sck, tx: Board.Mosi, rx: Board.Miso, frequency: 400_000, mode: 0);
Span<byte> block = stackalloc byte[512];
block.Fill(255);
Spi.Transfer(Board.SpiBus, block, block);
Spi.Write(Board.SpiBus, block);
Timing.DelayMicroseconds(10);
Timing.DelayMilliseconds(1);
Pin.Output(Board.Led);
Pin.Write(Board.Led, block[0] == 1);
#else
var card = new SdCard(Board.SpiBus, sck: Board.Sck, tx: Board.Mosi, rx: Board.Miso, chipSelect: Board.Cs);
Span<byte> sector = stackalloc byte[512];
#if SdCard
var done = card.Open() && card.ReadBlock(0, sector);
sector[0] ^= 1;
done = done && card.WriteBlock(card.BlockCount - 1, sector);
Pin.Output(Board.Led);
Pin.Write(Board.Led, done && card.HighCapacity && card.Error == SdError.None);
#else
if (!card.Open())
{
    Console.WriteLine("no card");
    return;
}

#if CardOnly
Console.WriteLine(card.ReadBlock(0, sector) ? sector[0] : -1);
#elif ExFat || Fat
#if ExFat
var disk = new ExFat<SdCard>(card, sector);
#else
var disk = new Fat<SdCard>(card, sector);
#endif
if (!disk.Mount())
{
    Console.WriteLine((int)disk.Error);
    return;
}

Span<byte> data = stackalloc byte[32];
if (disk.Open("README.TXT", out var file))
{
    int read;
    while ((read = disk.Read(ref file, data)) > 0) Show(data[..read]);
}

Span<char> name = stackalloc char[32];
if (disk.OpenDirectory("/", out var directory))
{
    while (disk.Next(ref directory, out var entry))
    {
#if ExFat
        var length = disk.Name(entry, name);
#else
        var length = entry.Name(name);
#endif
        for (var i = 0; i < length; i++) Console.Write(name[i]);
        Console.Write(' ');
        Console.WriteLine((int)entry.Size);
    }
}
#elif FatThenExFat
Span<byte> data = stackalloc byte[32];
var fat = new Fat<SdCard>(card, sector);
int read;
if (fat.Mount())
{
    if (fat.Open("README.TXT", out var file))
    {
        while ((read = fat.Read(ref file, data)) > 0) Show(data[..read]);
    }
}
else if (fat.Error == FatError.Unsupported)
{
    var disk = new ExFat<SdCard>(card, sector);
    if (disk.Mount() && disk.Open("README.TXT", out var file))
    {
        while ((read = disk.Read(ref file, data)) > 0) Show(data[..read]);
    }
}
#endif
Console.WriteLine("end");

#if !CardOnly
static void Show(ReadOnlySpan<byte> bytes)
{
    for (var i = 0; i < bytes.Length; i++) Console.Write((char)bytes[i]);
}
#endif
#endif
#endif
