// The ESP32-S3-DevKitC-1 makes a Wi-Fi network of its own and serves one page on it: join the network with a phone and
// open http://192.168.4.1/ (docs/hardware/wifi-access-point.md). No router and no internet. The console is UART0 at 115200
// baud: the board's Micro-USB port marked UART (its CP2102N bridge).
//
// A program that uses WifiAccessPoint or Net is built as an ESP-IDF app by itself (docs/targets/esp-idf.md); ESP-IDF is
// installed once with chipsharp setup -t esp32s3-devkitc --with-wifi. The same program runs on an ESP32 board
// (-t esp32-devkitc), and on the PC (-t host), where nobody can join: change Port to 8080 and open http://127.0.0.1:8080/.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\Esp32s3AccessPoint.dll -t esp32s3-devkitc
// Flash:     chipsharp flash bin\Release\net10.0\Esp32s3AccessPoint.dll -t esp32s3-devkitc --port COM7 (README.md is the checklist)

using System;
using System.Diagnostics;
using ChipSharp.Hardware;

// The network the board makes. Choose both yourself, on your own PC only, and NEVER commit them: whatever is committed here
// ends up on GitHub for anyone to read, and whoever knows the password can join. (git diff before each commit; git
// checkout -- Program.cs puts the placeholders back.) "" as the password makes a network anyone in reach may join.
const string Network = "your-network-name";    // 1 to 32 bytes
const string Password = "your-password";        // 8 to 63 characters, hard to guess: not this one

const int Port = 80;

if (!WifiAccessPoint.Start(Network, Password))
{
    Console.WriteLine("The access point did not start.");
    return;
}

var listener = Net.Listen(Port);
if (listener < 0)
{
    Console.WriteLine($"No server on port {Port}: {Net.Error}");
    return;
}

Console.WriteLine($"Join the network with a phone, then open http://{WifiAccessPoint.Address}:{Port}/");
var start = Stopwatch.GetTimestamp();
var pages = 0;
var stations = 0;
Span<byte> request = stackalloc byte[512];
Span<byte> number = stackalloc byte[10];
while (true)
{
    if (WifiAccessPoint.Stations != stations)
    {
        stations = WifiAccessPoint.Stations;
        Console.WriteLine($"{stations} joined");
    }

    var client = Net.Accept(listener, timeoutMilliseconds: 500);
    if (client < 0)
    {
        continue;                              // nobody asked in this half second
    }

    if (Net.Read(client, request, timeoutMilliseconds: 2_000) > 0)
    {
        pages++;
        var seconds = (int)Stopwatch.GetElapsedTime(start).TotalSeconds;
        Net.Write(client, "HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nConnection: close\r\n\r\n<h1>ChipSharp</h1><p>Up for "u8);
        Net.Write(client, Digits(seconds, number));
        Net.Write(client, " seconds; page "u8);
        Net.Write(client, Digits(pages, number));
        Net.Write(client, ".</p>"u8);
    }

    Net.Close(client);
}

// The number's digits at the end of the buffer (10 bytes hold any int above 0).
static ReadOnlySpan<byte> Digits(int value, Span<byte> buffer)
{
    var at = buffer.Length;
    do
    {
        buffer[--at] = (byte)('0' + value % 10);
        value /= 10;
    }
    while (value > 0);

    return buffer[at..];
}
