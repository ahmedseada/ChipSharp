// A web page from a Raspberry Pi Pico with a W5500 Ethernet module: it gets an address from the router (DHCP), prints it on
// the console, and answers a browser of the same network with a small page. It connects to nothing by itself.
//
// Wiring and more: README.md. Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\PicoEthernetPage.dll -t pico
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe flash bin\Release\net10.0\PicoEthernetPage.dll -t pico

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

const int ChipSelect = 17;
const int Reset = 20;

// The module has no hardware address (MAC) of its own, so it gets this one. No two devices of a network may have the same:
// keep the 2 in front, which says that no maker gave it out, and choose five other numbers of 0 to 255 for each device.
ReadOnlySpan<byte> mac = [2, 14, 71, 8, 190, 33];

Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 10_000_000, mode: 0);

var net = new W5500();
var listener = -1;
var online = false;
var visits = 0;

while (true)
{
    if (!net.IsOpen)
    {
        // the first time, and again when the module lost its supply for a moment and forgot everything
        online = false;
        if (!net.Open(bus: 0, ChipSelect, mac, Reset))
        {
            Console.WriteLine("No W5500 answers: check its supply and the wires");
            Timing.DelayMilliseconds(2_000);
            continue;
        }

        if (!net.RequestAddress())
        {
            Console.WriteLine(net.IsLinked ? "No address yet: is there a router?" : "No network: is the cable in?");
        }

        listener = net.Listen(80);
    }

    // often: it renews the address, and gets another one when that failed
    if (net.KeepAddress() != online)
    {
        online = !online;
        Console.WriteLine(online ? "Open this address in a browser:" : "The address is gone");
        Console.WriteLine(net.Address);
    }

    var client = net.Accept(listener, timeoutMilliseconds: 100);
    if (client >= 0)
    {
        if (TakeRequest(net, client, out var home))
        {
            visits += home ? 1 : 0;
            Answer(net, client, home, visits);
        }

        net.Close(client);
    }
}

// Reads a request up to the empty line that ends it, for 2 seconds at most: a caller who says nothing, or never ends, must
// not hold the page. What it asks for is untrusted; only whether it begins with "GET / " counts here.
static bool TakeRequest(W5500 net, int client, out bool home)
{
    home = true;
    var wanted = "GET / "u8;
    Span<byte> bytes = stackalloc byte[64];
    var start = Environment.TickCount;
    var total = 0;
    var line = 0;                                   // characters in this line so far
    while (Environment.TickCount - start < 2_000)
    {
        var count = net.Read(client, bytes, timeoutMilliseconds: 500);
        if (count < 0)
        {
            return false;                           // the caller has gone
        }

        for (var i = 0; i < count; i++)
        {
            var value = bytes[i];
            if (total < wanted.Length)
            {
                home &= value == wanted[total];
                total++;
            }

            if (value == '\n')
            {
                if (line == 0)
                {
                    return true;
                }

                line = 0;
            }
            else if (value != '\r')
            {
                line++;
            }
        }
    }

    return false;
}

static void Answer(W5500 net, int client, bool home, int visits)
{
    if (!home)
    {
        net.Write(client, "HTTP/1.1 404 Not Found\r\nConnection: close\r\nContent-Length: 0\r\n\r\n"u8, 2_000);
        return;
    }

    // the page in one piece: each Write is a segment of its own, which waits for the one before
    Span<byte> page = stackalloc byte[320];
    var length = 0;
    Add(page, ref length, "HTTP/1.1 200 OK\r\nConnection: close\r\nContent-Type: text/html; charset=utf-8\r\n\r\n"u8);
    Add(page, ref length, "<!doctype html><title>Pico</title><h1>Hello from a Pico</h1><p>Visit number "u8);
    AddNumber(page, ref length, visits);
    Add(page, ref length, ", "u8);
    AddNumber(page, ref length, (int)(Environment.TickCount64 / 1000));
    Add(page, ref length, " seconds after it started.</p>"u8);
    net.Write(client, page[..length], 2_000);
}

static void Add(Span<byte> page, ref int length, ReadOnlySpan<byte> text)
{
    text.CopyTo(page[length..]);
    length += text.Length;
}

static void AddNumber(Span<byte> page, ref int length, int number)
{
    var unit = 1;
    while (number / unit >= 10)
    {
        unit *= 10;
    }

    for (; unit > 0; unit /= 10)
    {
        page[length++] = (byte)('0' + number / unit % 10);
    }
}
