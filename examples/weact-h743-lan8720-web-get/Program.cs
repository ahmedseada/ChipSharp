// The networking example on the WeAct MiniSTM32H743 with a LAN8720 module: it starts the board's Ethernet port, gets an
// address from your router's DHCP server, then fetches a web page with Net's sockets: it resolves the server's name,
// connects to its port 80, sends an HTTP/1.1 GET and reads the answer until the server closes, printing the status
// line, the time each step took and how many bytes came. Then it watches the cable: pull it out and put it back.
// examples/weact-h743-lan8720-fixed-address does the same with a fixed address.
//
// A program that uses Ethernet is built with lwIP, which chipsharp setup -t weact-h743-lan8720 downloads once
// (docs/hardware/ethernet.md); lwIP runs only inside the program's calls of Ethernet and Net. The board's PHY and pins
// are its target file's (targets/board/weact-h743-lan8720.json), not this program's. The console is a USB-to-UART
// adapter on PA9 (TX) and PA10 (RX), at 115200 baud.
//
// The same program runs on the other STM32H743 Ethernet board (-t nucleo-h743zi2) and on the ESP32 Ethernet boards
// (examples/wt32-eth01-web-get). HTTP is written by hand here, a few lines of it.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\WeactH743Lan8720WebGet.dll -t weact-h743-lan8720
// Flash:     chipsharp flash bin\Release\net10.0\WeactH743Lan8720WebGet.dll -t weact-h743-lan8720 (README.md is the
// checklist)

using System;
using System.Diagnostics;
using ChipSharp.Hardware;

// The page: a server that still answers plain HTTP on port 80 (example.com does, with a page of about 1.3 KB)
const string Host = "example.com";
const int Port = 80;

Console.WriteLine("ChipSharp on the WeAct H743: a web page over Ethernet");
var start = Stopwatch.GetTimestamp();
var connected = Ethernet.Connect(30_000);
Console.WriteLine($"Ethernet.Connect: {connected} after {Milliseconds(start)} ms, address {Ethernet.Address}");
if (!connected)
{
    Console.WriteLine("No address: check the cable and that the router gives addresses (DHCP) (README.md)");
    return;
}

Fetch();
WatchTheCable();

// One GET: the name, the connection, the request, the answer until the server closes
static void Fetch()
{
    var start = Stopwatch.GetTimestamp();
    var address = Net.Resolve(Host);
    Console.WriteLine($"Net.Resolve(\"{Host}\"): {address} after {Milliseconds(start)} ms");
    if (address == IpAddress.None)
    {
        Console.WriteLine($"No address: {Net.Error}");
        return;
    }

    start = Stopwatch.GetTimestamp();
    var socket = Net.Connect(address, Port);
    if (socket < 0)
    {
        Console.WriteLine($"Net.Connect: {Net.Error} after {Milliseconds(start)} ms");
        return;
    }

    Console.WriteLine($"Net.Connect: socket {socket} to {Net.Remote(socket)} after {Milliseconds(start)} ms");

    // HTTP/1.1 (RFC 9112): the request line, Host (which HTTP/1.1 needs), and Connection: close, so the end of the
    // answer is the server's close
    Net.Write(socket, "GET / HTTP/1.1\r\nHost: example.com\r\nUser-Agent: ChipSharp\r\nConnection: close\r\n\r\n"u8);

    Span<byte> buffer = stackalloc byte[512];
    Span<char> status = stackalloc char[64];
    var statusLength = 0;
    var statusDone = false;
    var total = 0;
    start = Stopwatch.GetTimestamp();
    int count;
    while ((count = Net.Read(socket, buffer, 10_000)) > 0)
    {
        for (var i = 0; i < count && !statusDone; i++)
        {
            // the status line, "HTTP/1.1 200 OK", up to its CR LF
            if (buffer[i] == '\r' || buffer[i] == '\n' || statusLength == status.Length)
            {
                statusDone = true;
            }
            else
            {
                status[statusLength++] = (char)buffer[i];
            }
        }

        total += count;
    }

    Console.Write("Status: ");
    for (var i = 0; i < statusLength; i++)
    {
        Console.Write(status[i]);
    }

    Console.WriteLine();

    // -1: the server closed and every byte was read; 0: nothing came for 10 s
    Console.WriteLine($"Read {total} bytes in {Milliseconds(start)} ms; the last Read: {count} ({Net.Error})");
    Net.Close(socket);
}

// The cable: Ethernet.IsConnected goes false when it is pulled out and true again by itself when it is back (with
// DHCP once the router has given the address again), unlike Wifi.IsConnected. This says each change, for ever
static void WatchTheCable()
{
    var was = Ethernet.IsConnected;
    Console.WriteLine("Pull the cable out and put it back: each change is printed here");
    while (true)
    {
        var now = Ethernet.IsConnected;
        if (now != was)
        {
            Console.WriteLine(now ? $"The cable is back: address {Ethernet.Address}" : "The cable is out");
            was = now;
        }

        Timing.DelayMilliseconds(250);
    }
}

static long Milliseconds(long start) => (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds;
