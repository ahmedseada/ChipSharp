// The first networking example: the ESP32-S3-DevKitC-1 joins your Wi-Fi network, then fetches a web page with Net's
// sockets: it resolves the server's name, connects to its port 80, sends an HTTP/1.1 GET and reads the answer until the
// server closes, printing the status line, the time each step took and how many bytes came.
//
// A program that uses Wifi or Net is built as an ESP-IDF app by itself (docs/targets/esp-idf.md); ESP-IDF is installed
// once with chipsharp setup -t esp32s3-devkitc --with-wifi. The console is UART0 at 115200 baud: the board's Micro-USB
// port marked UART (its CP2102N bridge).
//
// The same program runs on the PC (-t host: Windows' own sockets, Wifi the PC's own connection) and on an ESP32 board
// (-t esp32-devkitc). HTTP is written by hand here, a few lines of it; ChipSharp.Components' HttpClient comes later.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\Esp32s3WebGet.dll -t esp32s3-devkitc
// Flash:     chipsharp flash bin\Release\net10.0\Esp32s3WebGet.dll -t esp32s3-devkitc --port COM7 (README.md is the checklist)

using System;
using System.Diagnostics;
using ChipSharp.Hardware;

// Your network. Fill in these two on your own PC only and NEVER commit them: whatever is committed here ends up on
// GitHub for anyone to read. (git diff before each commit; git checkout -- Program.cs puts the placeholders back.)
const string Network = "your-network-name";   // the network's name (SSID): 2.4 GHz only, at most 32 bytes
const string Password = "your-password";       // WPA2 or WPA3: 8 to 63 characters; "" for an open network

// The page: a server that still answers plain HTTP on port 80 (example.com does, with a page of about 1.3 KB)
const string Host = "example.com";
const int Port = 80;

Console.WriteLine("ChipSharp on an ESP32-S3: a web page over Wi-Fi");
var start = Stopwatch.GetTimestamp();
var joined = Wifi.Connect(Network, Password, 30_000);
Console.WriteLine($"Wifi.Connect: {joined} after {Milliseconds(start)} ms, address {Wifi.Address}");
if (!joined)
{
    Console.WriteLine("Not connected: check the name, the password and that the network is 2.4 GHz (README.md)");
    return;
}

Fetch();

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

static long Milliseconds(long start) => (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds;
