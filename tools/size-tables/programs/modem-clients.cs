// page: docs/components/radio-parts.md
// counts: flash
// rows: Sntp SntpPrintingTheDate HttpClient MqttClient: uno
// held: Sntp uno: (31.5 KB of flash, 2 KB of RAM): `Sntp.Sync` # KB,
//
// The clients over an ESP-AT modem on the Uno's one serial port, printing what they do.

Uart.Open(Board.Port, tx: Board.Tx, rx: Board.Rx, baud: 115200);
Console.WriteLine(EspAt.Open(Board.Port) && EspAt.Connect("lab", "secret") ? "joined" : "not joined");
#if Sntp || SntpPrintingTheDate
Console.WriteLine(Sntp.Sync(new EspAtNet(), "time.test"));
#if SntpPrintingTheDate
Console.WriteLine(DateTime.UtcNow);
#else
Console.WriteLine(DateTime.UtcNow.Hour);
#endif
#elif HttpClient
var http = new HttpClient<EspAtNet>(new EspAtNet(), "web.test");
Page(ref http, "/page");
Page(ref http, "/chunked");
Page(ref http, "/none");
if (http.Post("/readings", "{\"celsius\":21}"u8)) Console.WriteLine(http.Status);
http.Close();

static void Page(ref HttpClient<EspAtNet> http, string path)
{
    if (!http.Get(path))
    {
        Console.WriteLine(http.Error);
        return;
    }

    Bytes64 piece = default;
    int count;
    var total = 0;
    uint sum = 0;
    while ((count = http.Read(piece)) > 0)
    {
        total += count;
        for (var i = 0; i < count; i++) sum = sum * 31 + piece[i];
    }

    Console.WriteLine($"{http.Status} {count} {total} {sum}");
}
#elif MqttClient
Span<byte> room = stackalloc byte[128];
var mqtt = new MqttClient<EspAtNet>(new EspAtNet(), room);
Console.WriteLine(mqtt.Connect("mqtt.test", clientId: "probe1") && mqtt.Subscribe("lamp"));
Console.WriteLine(mqtt.Publish("lamp", "on"u8) && mqtt.Publish("lamp", "off, and with QoS 1"u8, MqttQos.AtLeastOnce));
var got = 0;
while (mqtt.IsConnected && got < 2)
{
    if (mqtt.Poll(out var message))
    {
        got++;
        Console.WriteLine(message.Payload.Length);
    }
}

mqtt.Disconnect();
Console.WriteLine(mqtt.Error);
#endif
