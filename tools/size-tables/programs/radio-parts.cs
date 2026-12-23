// page: docs/components/radio-parts.md
// counts: flash
// rows: Rc522 Nrf24 over SpiCalls: pico uno ch32v003-evt esp32c5-devkitc esp32-devkitc esp32s3-devkitc stm8s103-board
// rows: EspAt over UartCalls: pico uno ch32v003-evt esp32c5-devkitc esp32-devkitc esp32s3-devkitc stm8s103-board
// rows: EspAtTcp EspAtAll over EspAt: pico uno ch32v003-evt esp32c5-devkitc esp32-devkitc esp32s3-devkitc nrf52840-supermini
// held: Nrf24 pico: | `Nrf24` | #
// held: Nrf24 uno: | `Nrf24` | ... | #
//
// The RC522, the nRF24L01+ and the ESP-AT modem, which joins a network, then has a TCP connection too, then a server and UDP.
// Those that the *DriverSizeTests have are their programs (PartSizes).

using System.Diagnostics;

long total = Stopwatch.GetTimestamp() + Environment.TickCount;
Pin.Output(Board.A);
Pin.Write(Board.A, Pin.Read(Board.B));
Pin.Input(Board.B);
Pin.Input(Board.C, Pull.Up);
Timing.DelayMicroseconds(10);
Timing.DelayMilliseconds(1);
#if Rc522 || Nrf24 || SpiCalls
Pin.Output(Board.Cs);
Pin.Write(Board.Cs, true);
Pin.Output(Board.Reset);
Spi.Open(Board.SpiBus, Board.Sck, Board.Mosi, Board.Miso, 1_000_000, 0);
Span<byte> bytes = stackalloc byte[2];
Spi.Transfer(Board.SpiBus, bytes, bytes);
total += bytes[0];
#else
Uart.Open(Board.Port, Board.Tx, Board.Rx, 9600);
Uart.WriteByte(Board.Port, (byte)Uart.ReadByte(Board.Port));
#endif
#if Rc522
var reader = new Rc522(Board.SpiBus, Board.Cs, Board.Reset);
Span<byte> uid = stackalloc byte[10];
if (reader.Open() && reader.Present() && reader.ReadUid(uid, out var length))
{
    Span<byte> key = stackalloc byte[6];
    key.Fill(255);
    Span<byte> block = stackalloc byte[16];
    if (reader.Authenticate(4, key, uid[..length]) && reader.Read(4, block) && reader.Write(4, block)) total += block[0];
    reader.Halt();
    reader.StopCrypto();
}
#elif Nrf24
var radio = new Nrf24(Board.SpiBus, Board.Cs, Board.Reset);
if (radio.Open())
{
    radio.Address("1Node"u8);
    if (radio.Send("hello"u8)) total++;
    radio.Listen(1, "2Node"u8);
    radio.StartListening();
    Span<byte> packet = stackalloc byte[32];
    if (radio.Available(out var pipe)) total += radio.Receive(packet) + pipe;
}
#elif EspAt || EspAtTcp || EspAtAll
if (EspAt.Open(Board.Port) && EspAt.Connect("lab", "secret") && EspAt.IsConnected)
{
    total += EspAt.Reason;
}
#if EspAtTcp || EspAtAll
var net = new EspAtNet();
var socket = net.Connect("example.com", 80);
if (socket >= 0)
{
    net.Write(socket, "GET / HTTP/1.0\r\n\r\n"u8);
    Span<byte> page = stackalloc byte[64];
    total += net.Read(socket, page, 1000);
    net.Close(socket);
}
#endif
#if EspAtAll
var listener = net.Listen(80);
var client = net.Accept(listener, 1000);
total += net.Available(client) + net.Remote(client).Port;
if (net.IsConnected(client)) total++;
net.Close(listener);
var udp = net.OpenUdp(5000);
Span<byte> datagram = stackalloc byte[48];
net.Send(udp, new IpEndPoint(IpAddress.Broadcast, 9), datagram);
total += net.Receive(udp, datagram, out var from, 1000) + from.Port + (int)net.Error;
net.Close(udp);
#endif
EspAt.Disconnect();
#endif
Pin.Output(Board.Led);
Pin.Write(Board.Led, total > 5);
