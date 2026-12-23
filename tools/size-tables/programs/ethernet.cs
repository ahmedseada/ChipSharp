// page: docs/components/ethernet.md
// counts: flash
// rows: SpiAndConsole Server ServerDhcp HttpGet HttpGetDhcp: uno pico esp32s3-devkitc nrf52840-supermini
// rows: HttpGetDhcpNoConsole: uno
// held: Server uno: | A server with a fixed address ... | #
// held: Server pico: | A server with a fixed address ... | ... | #
//
// The W5500: a server that echoes, and an HTTP client, each with a fixed address and with one by DHCP.

#if UNO || NRF52840_SUPERMINI
const int Speed = 8_000_000;
#elif ESP32S3_DEVKITC
const int Speed = 20_000_000;
#else
const int Speed = 10_000_000;
#endif
Spi.Open(Board.SpiBus, sck: Board.Sck, tx: Board.Mosi, rx: Board.Miso, frequency: Speed, mode: 0);
#if SpiAndConsole
Span<byte> bytes = [1, 2];
new SpiDevice(Board.SpiBus, Board.Cs).Transfer(bytes);
Console.WriteLine(Environment.TickCount);
#else
var net = new W5500();
var open = net.Open(bus: Board.SpiBus, cs: Board.Cs, mac: [2, 0, 0, 10, 20, 30]) &&
#if ServerDhcp || HttpGetDhcp || HttpGetDhcpNoConsole
    net.RequestAddress();
#elif HttpGet
    net.UseAddress(new(192, 168, 1, 50), new(255, 255, 255, 0), new(192, 168, 1, 1), new(192, 168, 1, 1));
#else
    net.UseAddress(new(192, 168, 1, 50), new(255, 255, 255, 0), new(192, 168, 1, 1));
#endif
if (!open) return;
#if Server || ServerDhcp
var listener = net.Listen(80);
Span<byte> bytes = stackalloc byte[32];
while (true)
{
#if ServerDhcp
    net.KeepAddress();
#endif
    var client = net.Accept(listener, 1_000);
    if (client < 0) continue;
    var count = net.Read(client, bytes, 1_000);
    if (count > 0) net.Write(client, bytes[..count]);
    net.Close(client);
}
#else
#if HttpGetDhcp
Console.WriteLine(net.Address);
#endif
var http = new HttpClient<W5500>(net, "pc.test", 8080);
if (http.Get("/"))
{
    Span<byte> piece = stackalloc byte[32];
    int count;
#if HttpGetDhcpNoConsole
    while ((count = http.Read(piece)) > 0) Pin.Write(Board.Dc, piece[0] == 65);
#else
    Console.WriteLine(http.Status);
    var total = 0;
    while ((count = http.Read(piece)) > 0) total += count;
    Console.WriteLine(total);
#endif
}

http.Close();
#if HttpGetDhcp
Console.WriteLine((int)net.Error);
#endif
#endif
#endif
