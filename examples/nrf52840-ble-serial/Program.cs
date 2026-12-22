using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

// The Nordic UART Service: a serial terminal on a phone (Serial Bluetooth Terminal on Android, nRF Toolbox's UART)
// connects to "ChipSharp serial", and each line it sends comes back with its number: "1: hello", "2: ...". The count is
// kept in the chip's flash (Settings), so it goes on after a reset.
const int Count = 1;                                                 // the count's key in Settings
const byte Return = (byte)'\r', NewLine = (byte)'\n', Colon = (byte)':', Space = (byte)' ';

Console.WriteLine("ChipSharp serial: connect to \"ChipSharp serial\" in Serial Bluetooth Terminal");
var count = Settings.GetInt(Count);                                  // 0 the first time
Console.WriteLine("lines so far: " + count);
BleSerial.Open("ChipSharp serial");                                  // advertises; again after each disconnect

Span<byte> line = stackalloc byte[64];                               // the line coming in
Span<byte> reply = stackalloc byte[80];                              // its number, ": ", the line, CR LF
var length = 0;
var open = false;
while (true)
{
    if (BleSerial.Connected() != open)                               // a phone with the port open (subscribed)
    {
        open = !open;
        Console.WriteLine(open ? "a phone opened the port" : "the port closed");
    }

    var next = BleSerial.ReadByte();                                 // -1: nothing came
    if (next < 0)
    {
        Timing.DelayMilliseconds(10);                                // the chip sleeps meanwhile
        continue;
    }

    if (next == Return)
    {
        continue;                                                    // CR LF or LF ends a line
    }

    if (next != NewLine)
    {
        if (length < line.Length)
        {
            line[length++] = (byte)next;                             // a longer line is cut at 64 bytes
        }

        continue;
    }

    count++;
    Settings.SetInt(Count, count);                                   // kept in the flash, through the SoftDevice
    var n = Digits(count, reply);
    reply[n++] = Colon;
    reply[n++] = Space;
    line[..length].CopyTo(reply[n..]);
    n += length;
    reply[n++] = Return;
    reply[n++] = NewLine;
    BleSerial.Write(reply[..n]);                                     // back to the phone, 20 bytes a notification
    Console.WriteLine("line " + count + ": " + length + " bytes");
    length = 0;
}

// The decimal digits of a number of 1 or more into the span: how many.
static int Digits(int number, Span<byte> into)
{
    var n = 0;
    for (var rest = number; rest > 0; rest /= 10)
    {
        n++;
    }

    for (var i = n - 1; i >= 0; i--, number /= 10)
    {
        into[i] = (byte)('0' + number % 10);
    }

    return n;
}
