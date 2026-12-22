// The first Wi-Fi example: the ESP32-S3-DevKitC-1 joins your Wi-Fi network, prints whether it joined, the address the
// network gave it and how long that took, then prints every 10 seconds that it is still connected. A key typed on the
// console tries the rest:
//
//     c   connects again (a Connect while connected leaves the network first: "Connect twice")
//     d   disconnects
//     s   prints the status now
//
// A program that uses Wifi is built as an ESP-IDF app by itself (docs/targets/esp-idf.md); ESP-IDF is installed once
// with chipsharp setup -t esp32s3-devkitc --with-wifi. The console is UART0 at 115200 baud: the board's Micro-USB port
// marked UART (its CP2102N bridge). What the program prints and the keys it reads are there. The port marked USB shows
// the program's own lines too, but not the status lines (they come from the timer event, which writes to UART0 only)
// and it takes no keys.
//
// Wiring (optional): GPIO 4 ("4") to an LED's anode through a resistor of 220 ohm, the LED's cathode to "GND": the
// heartbeat, which toggles every half second while the program runs.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\Esp32s3Wifi.dll -t esp32s3-devkitc
// Flash:     chipsharp flash bin\Release\net10.0\Esp32s3Wifi.dll -t esp32s3-devkitc --port COM7 (README.md is the checklist)

using System;
using System.Diagnostics;
using ChipSharp.Hardware;

// Your network. Fill in these two on your own PC only and NEVER commit them: whatever is committed here ends up on
// GitHub for anyone to read. (git diff before each commit; git checkout -- Program.cs puts the placeholders back.)
const string Network = "your-network-name";   // the network's name (SSID): 2.4 GHz only, at most 32 bytes
const string Password = "your-password";       // WPA2 or WPA3: 8 to 63 characters; "" for an open network

const int ConnectTimeoutMilliseconds = 30_000;
const string Keys = "Keys: c connects again, d disconnects, s prints the status";

Pin.Output(Heartbeat.Led);
Heartbeat.Quiet = true;
Timing.EveryMilliseconds(500);   // the heartbeat, and the status line every 10 s (Heartbeat.Tick)

Console.WriteLine("ChipSharp on an ESP32-S3: Wi-Fi");
Console.WriteLine(Keys);
Join();
Heartbeat.Quiet = false;

while (true)
{
    var key = Console.Read();   // waits for the next key typed on UART0
    Heartbeat.Quiet = true;     // no status line in the middle of this one's
    if (key is 'c' or 'C')
    {
        Join();
    }
    else if (key is 'd' or 'D')
    {
        Leave();
    }
    else if (key is 's' or 'S')
    {
        Console.WriteLine($"IsConnected {Wifi.IsConnected}, Address {Wifi.Address}");
    }
    else if (key is not ('\r' or '\n' or ' '))
    {
        Console.WriteLine(Keys);
    }

    Heartbeat.Quiet = false;
}

// Connect, at most 30 s, and what came of it
static void Join()
{
    Console.WriteLine($"Wifi.Connect: joining, at most {ConnectTimeoutMilliseconds / 1000} s");
    var start = Stopwatch.GetTimestamp();
    var joined = Wifi.Connect(Network, Password, ConnectTimeoutMilliseconds);
    var took = (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    Console.WriteLine($"Wifi.Connect: {joined} after {took} ms");
    Console.WriteLine($"Wifi.Address: {Wifi.Address}");   // 192.168.1.42; 0.0.0.0 when not connected
    if (!joined)
    {
        // the network's name, the password and the band are the usual reasons (README.md, "If something goes wrong")
        Console.WriteLine("Not connected: check the name, the password and that the network is 2.4 GHz; c tries again");
    }
}

static void Leave()
{
    var start = Stopwatch.GetTimestamp();
    Wifi.Disconnect();
    var took = (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    Console.WriteLine($"Wifi.Disconnect: after {took} ms, IsConnected {Wifi.IsConnected}, Address {Wifi.Address}");
}

// The timer event, every half second: the LED toggles, and every 10 s the status line; none while Main prints or waits
// for Wi-Fi (Quiet). A handler makes no object (docs/language/interrupts.md): no text of its own, and no box, so the
// line is written piece by piece and the address number by number (Console.WriteLine(Wifi.Address) would box it).
static class Heartbeat
{
    public const int Led = 4;

    public static volatile bool Quiet;

    private static volatile int halfSeconds;

    [Interrupt(Event.Timer)]
    private static void Tick()
    {
        Pin.Toggle(Led);
        halfSeconds++;
        if (halfSeconds % 20 == 0 && !Quiet)
        {
            Console.Write("[");
            Console.Write(halfSeconds / 2);
            Console.Write(" s] IsConnected ");
            Console.Write(Wifi.IsConnected);
            Console.Write(", Address ");
            var address = Wifi.Address.Value;   // 192.168.1.42: byte 3 is 192, byte 0 is 42
            Console.Write(Bits.ByteAt(address, 3));
            Console.Write('.');
            Console.Write(Bits.ByteAt(address, 2));
            Console.Write('.');
            Console.Write(Bits.ByteAt(address, 1));
            Console.Write('.');
            Console.WriteLine(Bits.ByteAt(address, 0));
        }
    }
}
