// The web on a Raspberry Pi Pico, which has no Wi-Fi: an ESP-01S (or any ESP8266 or ESP32 with Espressif's AT firmware) on
// UART1 joins your network. The program reads a page from the web, then serves one of its own: open the address it prints
// in a browser on the same network, and the page says how often it was asked for and switches the Pico's LED.
// Not yet tried on a real board.
//
// EspAt finds the modem and joins, EspAtNet is its network: the TCP connections run in the modem, and the program reads
// and writes them as Net's on a chip that has a network. HttpClient is the same one a chip with Wi-Fi uses. No heap.
//
// README.md has the wiring (the module needs a 3.3 V supply of its own) and how to run it in the simulator.

using ChipSharp.Components;
using ChipSharp.Hardware;

// Your network. Fill in these two on your own PC only and NEVER commit them: whatever is committed here ends up on GitHub
// for anyone to read. (git diff before each commit; git checkout -- Program.cs empties them again.)
const string Network = "";           // the network's name (SSID): 2.4 GHz only, at most 32 bytes
const string Password = "";          // "" for an open network

const string Site = "example.com";   // whose first page is read: plain http, no https
const int WebPort = 80;              // where the program serves its own page
const int Led = 25;

if (Network.Length == 0)
{
    Console.WriteLine("Fill in your network's name and password: Network and Password in Program.cs");
    return;
}

Pin.Output(Led);
Uart.Open(1, tx: 4, rx: 5, baud: 115200);
if (!EspAt.Open(1))
{
    Console.WriteLine("No answer from the modem: check its supply, EN, and that TX and RX are crossed");
    return;
}

Console.WriteLine("Joining the network");
if (!EspAt.Connect(Network, Password))
{
    // 1 a timeout, 2 a wrong password, 3 no such network, 4 another reason, 0 when the modem gave none
    Console.WriteLine($"Not joined, reason {EspAt.Reason}");
    return;
}

Console.WriteLine($"Joined as {EspAt.Address}");
var net = new EspAtNet();
ReadPage(net);
Serve(net);

// The site's first page: its status, how long it is, and its first line of text
static void ReadPage(EspAtNet net)
{
    var http = new HttpClient<EspAtNet>(net, Site);
    if (!http.Get("/"))
    {
        Console.WriteLine($"No page from {Site}: {http.Error} {net.Error}");
        return;
    }

    Bytes64 piece = default;
    var total = 0;
    int count;
    while ((count = http.Read(piece)) > 0)
    {
        total += count;
    }

    Console.WriteLine($"{Site}: status {http.Status}, {total} bytes");
    http.Close();
}

// A page of the program's own, a browser at a time: GET /led switches the LED
static void Serve(EspAtNet net)
{
    var listener = net.Listen(WebPort);
    if (listener < 0)
    {
        Console.WriteLine($"Cannot serve: {net.Error}");
        return;
    }

    Console.WriteLine($"Open http://{EspAt.Address}/ in a browser on this network");
    var visits = 0;
    while (EspAt.IsConnected)
    {
        var browser = net.Accept(listener, timeoutMilliseconds: 1_000);
        if (browser < 0)
        {
            continue;
        }

        // the request's first bytes are enough: "GET / " or "GET /led ". A browser that opens a connection to have one
        // ready says nothing on it, so there is no long wait
        Bytes16 request = default;
        var count = net.Read(browser, request, timeoutMilliseconds: 500);
        if (count > 0)
        {
            visits++;
            Span<byte> start = request;
            if (start.StartsWith("GET /led "u8))
            {
                Pin.Toggle(Led);
            }

            Answer(net, browser, visits);
        }

        net.Close(browser);
    }

    Console.WriteLine("The network is gone");
}

// The page, and the end of the connection says that it is whole
static void Answer(EspAtNet net, int browser, int visits)
{
    net.Write(browser, "HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nConnection: close\r\n\r\n<h1>ChipSharp on a Pico</h1><p>Asked for "u8);
    Bytes16 digits = default;
    net.Write(browser, digits[..Digits(visits, digits)]);
    net.Write(browser, " times. <a href=/led>Switch the LED</a>"u8);
}

// A number above 0 as text: how many bytes it took
static int Digits(int value, Span<byte> text)
{
    var unit = 1;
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
