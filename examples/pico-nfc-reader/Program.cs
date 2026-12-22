// An NFC reader on the Raspberry Pi Pico: a PN532 on I2C0 prints the id of each card or tag held to it, and what a tag says to
// phones (a link, a text), over the serial port (GPIO 0, 115200 baud); the LED is lit while one is there. An id is no key: it
// can be read and copied by anybody, so it must never be the only thing that opens a door. Not yet tried on a real board.
//
//   04A1B2C3D4E5F6
//     link https://chipsharp.dev/a
//     text Hello
//
// README.md has the wiring and the module's two switches. Build it with ChipSharp for the target "pico", as README.md says.

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

const int Led = 25;                         // the Pico's LED, lit while high

I2c.Open(0, sda: 4, scl: 5, frequency: 100_000);
Pin.Output(Led);
var reader = new Pn532(bus: 0);
while (!reader.Open())
{
    Console.WriteLine("no PN532: look at its switches and wires");
    Timing.DelayMilliseconds(2000);
}

Bytes16 id = default;                                      // 4, 7 or 10 bytes come
Bytes256 message = default;
var there = false;
while (true)
{
    var found = reader.ReadUid(id, out var length);
    Pin.Write(Led, found);
    if (found && !there)
    {
        for (var i = 0; i < length; i++) Console.Write($"{id[i]:X2}");
        Console.WriteLine();

        // only a tag of the Ultralight and NTAG kind has pages to read here
        if (reader.Sak == 0 && reader.ReadNdef(message, out var size)) Show(((ReadOnlySpan<byte>)message)[..size]);
    }

    there = found;
    Timing.DelayMilliseconds(300);
}

// What the tag says. Anybody may have written it: it is shown, and nothing is done with it.
static void Show(ReadOnlySpan<byte> message)
{
    var at = 0;
    while (Ndef.Next(message, ref at, out var record))
    {
        if (record.Kind == NdefKind.Other)
        {
            Console.WriteLine($"  something else, {record.Length} bytes");
            continue;
        }

        Console.Write(record.Kind == NdefKind.Uri ? "  link " : "  text ");
        if (record.Kind == NdefKind.Uri) Console.Write(Ndef.UriPrefix(record.UriCode) ?? "?");
        for (var i = 0; i < record.Length; i++)
        {
            var letter = message[record.Start + i];
            Console.Write(letter is >= 32 and < 127 ? (char)letter : '.');
        }

        Console.WriteLine();
    }
}
