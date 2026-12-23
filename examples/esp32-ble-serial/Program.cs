// Bluetooth LE on the ESP32-DevKitC, through ESP-IDF's NimBLE host: the board advertises "ChipSharp ESP32"; a serial
// terminal on a phone (Serial Bluetooth Terminal on Android, nRF Toolbox's UART) gets back every byte it sends, and a
// characteristic of the board's own, which nRF Connect reads and subscribes to, counts the lines that came. It prints
// ESP-IDF's free memory before and after the radio starts, which is what Bluetooth LE takes of it on this chip. The LED
// on GPIO 23 is on while a phone is connected.
//
// A program that uses Ble or BleSerial is built as an ESP-IDF app by itself (docs/hardware/ble.md, "The ESP32-S3 and the
// ESP32"); ESP-IDF is installed once with chipsharp setup -t esp32-devkitc --with-wifi. The console is UART0 at 115200
// baud: the board's one USB port, its USB-to-UART bridge.
//
// Wiring (optional): GPIO 23 ("23") to an LED's anode through a resistor of 220 ohm, the LED's cathode to "GND".
//
// It is examples\esp32s3-ble-serial with the ESP32's LED pin and the two memory lines of the RISC-V boards' versions
// (examples\esp32c3-ble-serial). Not yet tried on a real board: Espressif's QEMU has no Bluetooth, so it is built, not
// run (see README.md).
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   chipsharp build bin\Release\net10.0\Esp32BleSerial.dll -t esp32-devkitc
// Flash:     chipsharp flash bin\Release\net10.0\Esp32BleSerial.dll -t esp32-devkitc (README.md is the checklist)

using System;
using ChipSharp.Hardware;

const int Led = 23;
const string Name = "ChipSharp ESP32";                                // what a phone's scan lists
const string Service = "6E7C0101-2B5E-4C1A-9C33-5E1D0B7A0001";        // a service of this example's own
const string LinesSoFar = "6E7C0102-2B5E-4C1A-9C33-5E1D0B7A0001";     // its characteristic: the lines so far, one byte
const byte NewLine = (byte)'\n';

Pin.Output(Led);
var lines = Ble.Characteristic(Service, LinesSoFar, BleAccess.Read | BleAccess.Notify, maxLength: 1);
Span<byte> count = stackalloc byte[1];
Ble.Write(lines, count);                                              // its first value: 0

Console.WriteLine("ChipSharp on an ESP32: Bluetooth LE");
Console.WriteLine("connect to \"" + Name + "\" in Serial Bluetooth Terminal, or read its count in nRF Connect");
Console.WriteLine("ESP-IDF's free memory: " + Memory.SystemFree + " bytes");
BleSerial.Open(Name);                                                 // the table, then advertising; again after each disconnect
Console.WriteLine("with Bluetooth LE on: " + Memory.SystemFree + " bytes");

Span<byte> bytes = stackalloc byte[20];
var connected = false;
var open = false;
while (true)
{
    if (Ble.IsConnected != connected)
    {
        connected = !connected;
        Pin.Write(Led, connected);
        Console.WriteLine(connected ? "a phone connected" : "the phone went: advertising again");
    }

    if (BleSerial.Connected() != open)                                // the phone's terminal has the port open
    {
        open = !open;
        Console.WriteLine(open ? "the port opened" : "the port closed");
    }

    var n = BleSerial.Read(bytes);                                    // what the phone sent, at once; 0 when nothing came
    if (n == 0)
    {
        Timing.DelayMilliseconds(10);
        continue;
    }

    BleSerial.Write(bytes[..n]);                                      // back as it came
    for (var i = 0; i < n; i++)
    {
        if (bytes[i] == NewLine)
        {
            count[0]++;
            Ble.Write(lines, count);                                  // what nRF Connect reads; a notification when subscribed
            Console.WriteLine("lines so far: " + count[0]);
        }
    }
}
