// Reads the card in the AI-Thinker ESP32-CAM's own microSD slot over the chip's 4-bit SD bus, and says on the console
// (115200 baud) what it finds:
//
//   The card's clock: 40 kHz asked for, 40 kHz measured, right
//   The card: Sdhc, 15193 MB
//   Its files:
//     PHOTO1.JPG 48213 bytes
//   Type w and Enter to add a line to CAM.TXT on the card, or only Enter to look again.
//
// It only reads until you type w: then it adds one line to CAM.TXT, which it makes when it is not there, and reads the
// file back. Nothing to wire: the slot is on the board. The bright flash LED shares a pin with the slot, so it glows
// while the bus is open and flickers with the data.
//
// The first line needs no card. The bus's clock comes from the chip's PLL, which no ChipSharp program has started on a real
// board yet: the program times a command at the slowest clock, so it shows whether the clock runs, and how fast.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\Esp32CamSdCard.dll -t esp32-cam
// Flash:     chipsharp flash bin\Release\net10.0\Esp32CamSdCard.dll -t esp32-cam (see README.md)

using System.Diagnostics;
using ChipSharp.Components;
using ChipSharp.Hardware;

const int Clock = 14, Command = 15, Data0 = 2, Data1 = 4, Data2 = 12, Data3 = 13;   // the slot's lines

Span<byte> sector = stackalloc byte[512];   // the volume's one buffer
var add = false;
var last = 0;                              // the console's last character
while (true)
{
    if (ClockRuns())
    {
        Look(sector, add);
    }

    SdBus.Close();                          // the flash LED off while the program waits
    Console.WriteLine("Type w and Enter to add a line to CAM.TXT on the card, or only Enter to look again.");
    add = Asked(ref last);
}

// Waits for a line from the console: whether there was a w in it. A terminal may send two characters for Enter.
static bool Asked(ref int last)
{
    for (var asked = false; ; )
    {
        var before = last;
        last = Console.Read();
        if (last == '\r' || (last == '\n' && before != '\r'))
        {
            return asked;
        }

        asked |= last is 'w' or 'W';
    }
}

// Times the bus's first command at its slowest clock. It is 128 clocks long, with a card or without: the 80 that wake a
// card, and the command's own 48.
static bool ClockRuns()
{
    SdBus.Open(Clock, Command, Data0, Data1, Data2, Data3);
    var asked = SdBus.Clock(40_000);
    var start = Stopwatch.GetTimestamp();
    var result = SdBus.Command(0, 0, SdResponse.None);
    var microseconds = (int)(Stopwatch.GetElapsedTime(start).Ticks / 10);
    if (result != SdBusResult.Done)
    {
        Console.WriteLine($"The card's clock does not run ({result}): the chip's PLL did not start. Run esp32cam-i2s-probe.");
        return false;
    }

    var measured = 128_000 / Math.Max(microseconds, 1);     // kHz
    var right = measured > asked / 1300 && measured < asked / 800;
    Console.WriteLine($"The card's clock: {asked / 1000} kHz asked for, {measured} kHz measured, {(right ? "right" : "wrong")}");
    return true;
}

// Opens the card, lists the files of its first volume and, when asked, adds a line to CAM.TXT.
static void Look(Span<byte> sector, bool add)
{
    var card = new SdCardSdio(Clock, Command, Data0, Data1, Data2, Data3);
    if (!card.Open())
    {
        Console.WriteLine($"No card: {card.Error} (the bus says {card.Result})");
        return;
    }

    Console.WriteLine($"The card: {card.Type}, {card.BlockCount / 2048} MB");
    var disk = new Fat<SdCardSdio>(card, sector);
    if (!disk.Mount())
    {
        Console.WriteLine($"No FAT16 or FAT32 volume on it: {disk.Error}");
        return;
    }

    if (add)
    {
        if (disk.Append("CAM.TXT", out var file) && disk.Write(ref file, "Hello from the ESP32-CAM\r\n"u8) == 26
            && disk.Close(ref file))
        {
            Console.WriteLine("A line added to CAM.TXT");
        }
        else
        {
            Console.WriteLine($"CAM.TXT not written: {disk.Error} (the card: {disk.Device.Error})");
        }
    }

    Console.WriteLine("Its files:");
    Span<char> name = stackalloc char[12];
    if (disk.OpenDirectory("", out var root))
    {
        while (disk.Next(ref root, out var entry))
        {
            if (entry.IsDirectory)
            {
                continue;
            }

            Console.Write("  ");
            foreach (var letter in name[..entry.Name(name)])
            {
                Console.Write(letter);
            }

            Console.WriteLine($" {entry.Size} bytes");
        }
    }

    if (disk.Error != FatError.None)
    {
        Console.WriteLine($"The list stops here: {disk.Error} (the card: {disk.Device.Error})");
    }

    // the file as it is on the card now
    if (add && disk.Open("CAM.TXT", out var lines))
    {
        Console.WriteLine("CAM.TXT:");
        Span<byte> text = stackalloc byte[64];
        for (var count = disk.Read(ref lines, text); count > 0; count = disk.Read(ref lines, text))
        {
            foreach (var letter in text[..count])
            {
                Console.Write((char)letter);
            }
        }
    }
}
