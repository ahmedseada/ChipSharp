// The date and time on the ESP32-S3-DevKitC-1, from a time server: it joins your Wi-Fi network, sets its clock once
// (Sntp), prints the time every second, and asks again a day later. A server that does not answer is asked again after a
// minute, then two, four, ... up to an hour: time servers are shared, and no program should ask one more often.
//
// The console is UART0 at 115200 baud (the port marked UART). A program that uses Wifi and Net is built as an ESP-IDF app
// by itself (docs/targets/esp-idf.md); ESP-IDF is installed once with chipsharp setup -t esp32s3-devkitc --with-wifi. The
// time is not proven to be right: plain SNTP is not authenticated, so nothing that must be safe may hang on it.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\Esp32s3ClockSync.dll -t esp32s3-devkitc
// Flash:     chipsharp flash bin\Release\net10.0\Esp32s3ClockSync.dll -t esp32s3-devkitc --port COM7 (README.md is the checklist)

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

// Your network. Fill in these two on your own PC only and NEVER commit them (git checkout -- Program.cs puts the
// placeholders back).
const string Network = "your-network-name";   // 2.4 GHz only, at most 32 bytes
const string Password = "your-password";

const string TimeServer = "192.168.1.1";      // the name or address of a server you may ask: your router, if it serves the
                                              // time, your provider's, or a public one whose rules you have read
const int HoursFromUtc = 1;                   // a chip has no time zones: your own, and one more in summer

const long Minute = 60_000;
var stack = new NetStack();
long next = 0;                                // when to ask, in milliseconds since the start
var wait = Minute;
var second = -1;
var known = false;
while (true)
{
    var now = Environment.TickCount64;
    if (now >= next)
    {
        if ((Wifi.IsConnected || Wifi.Connect(Network, Password)) && Sntp.Sync(stack, TimeServer))
        {
            known = true;
            wait = Minute;
            next = now + 24 * 60 * Minute;
        }
        else
        {
            Console.WriteLine($"No time from {TimeServer}: again in {wait / Minute} min");
            next = now + wait;
            wait = Math.Min(wait * 2, 60 * Minute);
        }
    }

    var time = DateTime.UtcNow.AddHours(HoursFromUtc);
    if (known && time.Second != second)
    {
        second = time.Second;
        Console.WriteLine($"{time:yyyy-MM-dd HH:mm:ss}");
    }

    Timing.DelayMilliseconds(50);
}
