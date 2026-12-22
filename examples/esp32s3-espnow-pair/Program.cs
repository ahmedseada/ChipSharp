// Two ESP32 boards, the same program on both: each calls out until it hears the other, then sends it a count every second
// and says whether it was acknowledged (docs/hardware/esp-now.md). No router and no network. The console is UART0 at
// 115200 baud: the ESP32-S3-DevKitC-1's Micro-USB port marked UART.
//
// The messages are not encrypted and anyone in reach can send one: this example only prints, and so should yours unless
// a forged message can do no harm.
//
// A program that uses EspNow is built as an ESP-IDF app by itself (docs/targets/esp-idf.md); ESP-IDF is installed once with
// chipsharp setup -t esp32s3-devkitc --with-wifi. The other board may be an ESP32 (-t esp32-devkitc, -t esp32-cam) or the
// S3 N16R8 (-t esp32s3-n16r8). The same program runs on the PC (-t host), where a script plays the other board.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\Esp32s3EspNowPair.dll -t esp32s3-devkitc
// Flash:     chipsharp flash bin\Release\net10.0\Esp32s3EspNowPair.dll -t esp32s3-devkitc --port COM7 (README.md is the checklist)

using System;
using ChipSharp.Hardware;

const int Channel = 1;                         // 1 to 11, the same on both boards

if (!EspNow.Start(Channel))
{
    Console.WriteLine("The radio did not start.");
    return;
}

Console.WriteLine($"This board is {EspNow.Address}");
Span<byte> message = stackalloc byte[250];     // any message fits
var other = MacAddress.Broadcast;              // nobody heard yet: call everybody
byte count = 0;
while (true)
{
    for (var i = 0; i < 100; i++)              // a second of listening
    {
        int length;
        while ((length = EspNow.Receive(message, out var from)) > 0)
        {
            if (length != 2 || message[0] != (byte)'C')
            {
                continue;                      // not one of ours
            }

            if (other == MacAddress.Broadcast)
            {
                other = from;
                Console.WriteLine($"Heard {from}");
            }

            Console.WriteLine($"{from} counts {message[1]}");
        }

        Timing.DelayMilliseconds(10);
    }

    count++;
    var sent = EspNow.Send(other, [(byte)'C', count]);
    if (other != MacAddress.Broadcast)
    {
        Console.WriteLine($"Sent {count}: {(sent ? "acknowledged" : "not acknowledged")}");
    }
}
