// MQTT on the ESP32-S3-DevKitC-1: it joins your Wi-Fi network and an MQTT server on it, switches an LED by the messages
// "on" and "off" to s3/lamp, and publishes how long it has run to s3/seconds every ten seconds. s3/state says "online",
// and "offline" once the server finds it gone (its will). A connection that ends is made again, after a longer wait each
// time.
//
// Wiring: GPIO 4 ("4") to an LED's anode through a resistor of 220 ohm, the LED's cathode to "GND". The console is UART0
// at 115200 baud (the port marked UART). A program that uses Wifi and Net is built as an ESP-IDF app by itself
// (docs/targets/esp-idf.md).
//
// Nothing here is encrypted: whoever is on the network can read the messages, and the user name and password if you give
// Connect some, and whoever may publish there switches the LED: do not put anything in its place that can do harm. Try it
// from a PC:  mosquitto_sub -h <server> -t "s3/#" -v    mosquitto_pub -h <server> -t s3/lamp -m on
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\Esp32s3Mqtt.dll -t esp32s3-devkitc
// Flash:     chipsharp flash bin\Release\net10.0\Esp32s3Mqtt.dll -t esp32s3-devkitc --port COM7 (README.md is the checklist)

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

// Your network. Fill in these two on your own PC only and NEVER commit them (git checkout -- Program.cs puts the
// placeholders back).
const string Network = "your-network-name";   // 2.4 GHz only, at most 32 bytes
const string Password = "your-password";

const string Server = "192.168.1.10";         // your MQTT server, on port 1883
const string ClientId = "s3lamp1";            // another for each board: a server cuts off the first of two that share one
const int Led = 4;

Pin.Output(Led);
Span<byte> room = stackalloc byte[256];       // for the messages that come
var mqtt = new MqttClient<NetStack>(new NetStack(), room);
var wait = 1_000;
while (true)
{
    if ((Wifi.IsConnected || Wifi.Connect(Network, Password))
        && mqtt.Connect(Server, 1883, ClientId, 60, null, null, "s3/state", "offline"u8, MqttQos.AtLeastOnce, willRetain: true)
        && mqtt.Subscribe("s3/lamp", MqttQos.AtLeastOnce)
        && mqtt.Publish("s3/state", "online"u8, MqttQos.AtLeastOnce, retain: true))
    {
        Console.WriteLine("Connected");
        wait = 1_000;
        Run(ref mqtt);
    }

    Console.WriteLine($"Not connected: {mqtt.Error} {mqtt.NetworkError}, again in {wait / 1000} s");
    mqtt.Disconnect();
    Timing.DelayMilliseconds(wait);
    wait = Math.Min(wait * 2, 60_000);
}

// Until the connection ends: the lamp, and the seconds every ten of them
static void Run(ref MqttClient<NetStack> mqtt)
{
    Bytes32 text = default;                   // a number's text; no stackalloc, which the client is taken to keep
    long next = 0;
    while (mqtt.IsConnected)
    {
        if (mqtt.Poll(out var message))
        {
            var on = message.Payload.SequenceEqual("on"u8);
            Pin.Write(Led, on);
            Console.WriteLine(on ? "Lamp on" : "Lamp off");
        }
        else if (mqtt.IsConnected && Environment.TickCount64 >= next)
        {
            next = Environment.TickCount64 + 10_000;
            mqtt.Publish("s3/seconds", text[..Digits(Environment.TickCount64 / 1000, text)]);
        }

        Timing.DelayMilliseconds(10);
    }
}

// A number's text, 0 or more, into text: how many bytes it took
static int Digits(long value, Span<byte> text)
{
    long unit = 1;
    while (value / unit > 9)
    {
        unit *= 10;
    }

    var count = 0;
    for (; unit > 0; unit /= 10)
    {
        text[count++] = (byte)('0' + value / unit % 10);
    }

    return count;
}
