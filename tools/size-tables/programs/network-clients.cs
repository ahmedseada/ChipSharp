// page: docs/components/network-protocols.md
// counts: flash
// rows: NoClient Sntp HttpClient MqttPublisher MqttSubscriber All: uno pico esp32s3-devkitc nrf52840-supermini
// held: Sntp uno: | `Sntp.Sync` | # KB
// held: Sntp pico: | `Sntp.Sync` | ... | # KB
//
// The clients of the network protocols, over a network part that is only a serial port.

Uart.Open(Board.Port, tx: Board.Tx, rx: Board.Rx, baud: 115200);
Span<byte> room = stackalloc byte[128];
#if NoClient
// what every one has: the console, the wire's calls and the clock
var net = new Wire();
net.Write(net.Connect("example.com", 80), "GET"u8);
Console.WriteLine(net.Read(0, room, 1000));
#endif
#if HttpClient || All
var http = new HttpClient<Wire>(new Wire(), "192.168.1.10", 8080);
if (http.Get("/temperature"))
{
    Console.WriteLine(http.Status);
    int count;
    while ((count = http.Read(room)) > 0)
    {
        for (var i = 0; i < count; i++) Console.Write((char)room[i]);
    }
}
#endif
#if Sntp || All
if (Sntp.Sync(new Wire(), "192.168.1.1")) Console.WriteLine(DateTime.UtcNow.Year);
#endif
#if MqttSubscriber || All
var mqtt = new MqttClient<Wire>(new Wire(), room);
if (mqtt.Connect("192.168.1.10", clientId: "kitchen") && mqtt.Subscribe("kitchen/lamp"))
{
    mqtt.Publish("kitchen/state", "ready"u8);
    while (mqtt.IsConnected)
    {
        if (mqtt.Poll(out var message)) Console.WriteLine(message.Payload.SequenceEqual("on"u8));
    }
}
#elif MqttPublisher
var mqtt = new MqttClient<Wire>(new Wire(), default);
if (mqtt.Connect("192.168.1.10", clientId: "kitchen"))
{
    Console.WriteLine(mqtt.Publish("kitchen/state", "ready"u8));
    mqtt.Disconnect();
}
#endif

/// <summary>The least an INetwork can be, for the clients' sizes: one connection, which is the serial port itself.</summary>
readonly struct Wire : INetwork
{
    public IpAddress Resolve(string host, int timeoutMilliseconds = 10_000) => IpAddress.Loopback;
    public int Connect(string host, int port, int timeoutMilliseconds = 10_000) => 0;
    public int Connect(IpAddress address, int port, int timeoutMilliseconds = 10_000) => 0;
    public int Listen(int port) => -1;
    public int Accept(int listener, int timeoutMilliseconds = 0) => -1;

    public int Write(int socket, ReadOnlySpan<byte> data, int timeoutMilliseconds = 10_000)
    {
        for (var i = 0; i < data.Length; i++) Uart.WriteByte(Board.Port, data[i]);
        return data.Length;
    }

    public int Read(int socket, Span<byte> buffer, int timeoutMilliseconds = 0)
    {
        var start = Environment.TickCount;
        var count = 0;
        while (count < buffer.Length)
        {
            var c = Uart.ReadByte(Board.Port);
            if (c >= 0) buffer[count++] = (byte)c;
            else if (count > 0 || Environment.TickCount - start >= timeoutMilliseconds) break;
        }

        return count;
    }

    public int Available(int socket) => 0;
    public bool IsConnected(int socket) => true;
    public IpEndPoint Remote(int socket) => default;
    public int OpenUdp(int localPort = 0) => 0;
    public bool Send(int socket, IpEndPoint to, ReadOnlySpan<byte> datagram) => Write(socket, datagram) > 0;

    public int Receive(int socket, Span<byte> buffer, out IpEndPoint from, int timeoutMilliseconds = 0)
    {
        from = new IpEndPoint(IpAddress.Loopback, 123);
        return Read(socket, buffer, timeoutMilliseconds);
    }

    public void Close(int socket) { }
    public NetError Error => NetError.Timeout;
    public int MaxSockets => 1;
}
