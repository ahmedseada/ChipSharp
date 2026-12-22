// The Raspberry Pi Pico as a small USB drive: press a button, and a disk of 32 KB with a file on it appears on the PC. Its
// blocks are in the Pico's RAM, so what the PC saves there lasts until the board loses its power. Not yet tried on a real
// board.
//
// Wire a push button between GPIO 15 and GND: the pad's pull-up (Pull.Up) holds the pin high, and pressing the button
// takes it low. Before the first press the PC sees a drive with no disk in it. Save a NOTE.TXT on the disk, eject it (the
// PC's "Eject"), and the program reads the file and writes it on the console, the serial port beside the drive; the next
// press gives the disk to the PC again.
//
// The PC can reach the 32 KB of Ram below and nothing else of the chip. Build and flash it with ChipSharp for the target
// "pico-usb", as README.md says.

using ChipSharp.Components;
using ChipSharp.Hardware;

const int Button = 15;

Pin.Input(Button, Pull.Up);          // the button: high until pressed
Timing.DelayMilliseconds(10);        // the pull-up takes a moment to raise the pin
var blocks = new MemoryBlocks<Ram>(default, compare: false);
Span<byte> sector = stackalloc byte[512];
var volume = new Fat<MemoryBlocks<Ram>>(blocks, sector);
if (volume.Format() && volume.Create("README.TXT", out var readme))
{
    volume.Write(ref readme, "Save a NOTE.TXT here, then eject the drive.\r\n"u8);
    volume.Close(ref readme);
}

var drive = new UsbDrive<MemoryBlocks<Ram>>(blocks, sector);
while (true)
{
    while (Pin.Read(Button))
    {
        // wait for the press
    }

    drive.Open(writable: true);
    Console.WriteLine("the PC has the disk");
    while (drive.Poll() != UsbDriveEvent.Ejected)
    {
        // each call serves one block; the RAM needs no flush
    }

    PrintNote(blocks, sector);
}

// The PC has let the disk go: a volume mounted now sees what it saved.
static void PrintNote(MemoryBlocks<Ram> blocks, Span<byte> sector)
{
    var volume = new Fat<MemoryBlocks<Ram>>(blocks, sector);
    if (!volume.Mount() || !volume.Open("NOTE.TXT", out var note))
    {
        Console.WriteLine("ejected, with no NOTE.TXT");
        return;
    }

    Span<byte> text = stackalloc byte[32];
    int count;
    while ((count = volume.Read(ref note, text)) > 0)
    {
        foreach (var letter in text[..count])
        {
            Console.Write((char)letter);
        }
    }

    Console.WriteLine();
}

// The disk's 64 blocks: a static array, which the program has from its start.
struct Ram : IByteMemory
{
    private static readonly byte[] Bytes = new byte[64 * 512];

    public readonly int Size => Bytes.Length;

    public readonly bool Read(int address, Span<byte> data) => Bytes.AsSpan(address, data.Length).TryCopyTo(data);

    public readonly bool Write(int address, params ReadOnlySpan<byte> data) => data.TryCopyTo(Bytes.AsSpan(address));
}
