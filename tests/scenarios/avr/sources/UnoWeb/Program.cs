// A GET through an ESP-AT modem on the Uno's one port at 115200 baud, from a server on the PC (web.test: 127.0.0.1).
using ChipSharp.Components;
using ChipSharp.Hardware;

Uart.Open(0, 1, 0, 115200);
if (!EspAt.Open(0))
{
    Console.WriteLine("no modem");
    return;
}

if (!EspAt.Connect("lab", "open"))
{
    Console.WriteLine($"not joined {EspAt.Reason}");
    return;
}

var net = new EspAtNet();
var http = new HttpClient<EspAtNet>(net, "web.test");
if (!http.Get("/"))
{
    Console.WriteLine($"no page {(int)http.Error}");
    return;
}

Bytes64 piece = default;
var total = 0;
int count;
while ((count = http.Read(piece)) > 0)
{
    total += count;
}

Console.WriteLine($"page {http.Status} {total}");
http.Close();
