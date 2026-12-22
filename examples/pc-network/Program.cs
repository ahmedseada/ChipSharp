// The network clients of ChipSharp.Components on the PC: the date and time from a time server (Sntp), a page from a web
// server (HttpClient), and messages through an MQTT server (MqttClient). The same C# is for a board with a network: there
// it joins one first (Wifi.Connect), or gives the clients a modem in place of NetStack.
//
// It asks only the servers you name below, and nothing is encrypted: use servers of your own PC or network, and no
// password that is used anywhere else. README.md says how to start one of each on the PC.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\PcNetwork.dll
// Run:       chipsharp-output\host\PcNetwork.exe

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

// Your servers: a name or an address such as "192.168.1.10"; "" leaves one out.
const string TimeServer = "";               // SNTP: your router, often "192.168.1.1", or your provider's
const string WebServer = "127.0.0.1";
const int WebPort = 8080;
const string Page = "/";
const string MqttServer = "127.0.0.1";
const int MqttPort = 1883;
const string ClientId = "pcnetwork1";       // another for each device: a server cuts off the first of two that share one

var network = new NetStack();               // the PC's own network

if (TimeServer.Length > 0)
{
    // once at the start is enough: ask no server more often than every 15 seconds, a public one every half hour at most
    Console.WriteLine(Sntp.Sync(network, TimeServer) ? $"The time: {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC" : "No time");
}

if (WebServer.Length > 0)
{
    Fetch(network);
}

if (MqttServer.Length > 0)
{
    Talk(network);
}

// A page: its status, its header lines, and the first bytes of its body
static void Fetch(NetStack network)
{
    var http = new HttpClient<NetStack>(network, WebServer, WebPort);
    if (!http.Get(Page, timeoutMilliseconds: 5_000))
    {
        Console.WriteLine($"No answer from http://{WebServer}:{WebPort}: {http.Error} {http.NetworkError}");
        return;
    }

    Console.WriteLine($"http://{WebServer}:{WebPort}{Page}: {http.Status}");
    Span<byte> piece = stackalloc byte[100];
    while (http.Header(piece, out var length))
    {
        Console.Write("  ");
        Print(piece[..length]);
        Console.WriteLine();
    }

    var bytes = 0;
    int count;
    while ((count = http.Read(piece)) > 0)
    {
        if (bytes == 0)
        {
            Print(piece[..count]);
            Console.WriteLine();
        }

        bytes += count;
    }

    // 0 is the body's end; -1 a body that is not whole
    Console.WriteLine(count == 0 ? $"{bytes} bytes" : $"{bytes} bytes, then {http.Error} {http.NetworkError}");
}

// Ten seconds of MQTT: what comes under chipsharp/, and a message there every two seconds
static void Talk(NetStack network)
{
    Span<byte> room = stackalloc byte[256];   // for the messages that come
    var mqtt = new MqttClient<NetStack>(network, room);
    if (!mqtt.Connect(MqttServer, MqttPort, ClientId) || !mqtt.Subscribe("chipsharp/#"))
    {
        Console.WriteLine($"No MQTT server at {MqttServer}:{MqttPort}: {mqtt.Error} {mqtt.NetworkError}");
        return;
    }

    Console.WriteLine("Ten seconds of MQTT: publish to chipsharp/ from elsewhere to see it here");
    Span<byte> number = stackalloc byte[1];
    var start = Environment.TickCount;
    var sent = 0;
    while (mqtt.IsConnected && Environment.TickCount - start < 10_000)
    {
        if (Environment.TickCount - start >= sent * 2_000)
        {
            number[0] = (byte)('0' + sent++);
            mqtt.Publish("chipsharp/count", number, MqttQos.AtLeastOnce);
        }

        // often, whatever else the loop does: Poll reads what came and keeps the connection alive
        if (mqtt.Poll(out var message))
        {
            Console.Write("  ");
            Print(message.Topic);
            Console.Write(": ");
            Print(message.Payload);
            Console.WriteLine();
        }

        Timing.DelayMilliseconds(10);
    }

    Console.WriteLine(mqtt.IsConnected ? "Goodbye" : $"The connection ended: {mqtt.Error} {mqtt.NetworkError}");
    mqtt.Disconnect();
}

// Bytes from the network as text: only what a console shows safely
static void Print(ReadOnlySpan<byte> text)
{
    foreach (var c in text)
    {
        Console.Write(c is >= 32 and < 127 ? (char)c : '.');
    }
}
