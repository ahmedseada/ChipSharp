# Ethernet (W5500)

(The ESP32 boards with an Ethernet port of their own, the WT32-ETH01 and the Olimex ESP32-POE, have
`ChipSharp.Hardware.Ethernet` on the chip's MAC instead: [Ethernet](../hardware/ethernet.md). Its fixed-address
`Connect` takes `UseAddress`'s arguments in the same order.)

```csharp
Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 10_000_000, mode: 0);
var net = new W5500();
if (net.Open(bus: 0, cs: 17, mac: [2, 14, 71, 8, 190, 33]) && net.RequestAddress())   // your own five numbers after the 2
{
    Console.WriteLine(net.Address);                      // 192.168.1.42, from the router
    var http = new HttpClient<W5500>(net, "192.168.1.10", port: 8080);
    if (http.Get("/temperature"))
    {
        Console.WriteLine(http.Status);
    }

    http.Close();
}
```

`W5500` in `ChipSharp.Components` is a wired network for a chip that has none: WIZnet's W5500, on the small modules with a
network socket (WIZ850io, "W5500 Lite" and others), over SPI. The chip has a TCP/IP stack with eight sockets and 32 KB of
memory of its own, so pages and messages of any size pass through a program with a few bytes to spare.

It is an [`INetwork`](../hardware/net.md#any-network-part-inetwork), with the members of `Net`: TCP both ways, UDP and names.
`HttpClient`, `MqttClient` and `Sntp` ([HTTP, MQTT and SNTP](network-protocols.md)) run over it as they are.

**Not yet tried with a real module.** [How it is tested](#how-it-is-tested) says what the models show and what they cannot.

## Wiring

| Module | Goes to |
|---|---|
| SCLK, MOSI, MISO | the board's SPI pins (`sck`, `tx`, `rx` of `Spi.Open`), mode 0 |
| SCS (CS, NSS) | the pin of `cs` |
| RST | the pin of `reset` in `Open`, or nothing: the driver resets the chip over SPI too. With the pin it also gets a chip back that hangs |
| INT | nothing: the driver asks the chip |
| 3.3V, GND | a 3.3 V supply that gives 200 mA: the chip takes 132 mA with a 100 Mbit/s network |

- **3.3 V, never 5 V, on the 3.3V pin.** The signal pins take a 5 V board's levels, so an Uno needs no level shifter; its own
  3.3 V pin gives 50 mA, which is too little, so there the module needs a regulator of its own.
- **Speed**: 33.3 MHz is what WIZnet guarantees. Start with 10 MHz and wires of 10 cm; the Uno's bus has 8 MHz.
- **Cable**: to a router or a switch, any. The chip does not swap the pairs itself (no auto-MDIX), so straight to an old
  computer or another W5500 it takes a crossover cable.

## The hardware address

Every device of a network has a hardware address (MAC) of six bytes, which its maker gave it. The W5500 comes with none, so
the program gives one, and no other device of the network may have the same: with two, the switch sends each one's data now
here, now there, the router gives both one address, and neither works for long. It is easy to do by flashing one program
to two boards.

Addresses whose first byte is 2 (or 6, 10, 14, ...) are "locally administered": nobody's product, for you to give out. Take
`[2, ` and five numbers of your own at random, once for each device. Do not take a maker's prefix from the web: it is
someone's. A first byte that is odd means a group of devices, and `Open` refuses it.

## The members of its own

| Member | What it does |
|---|---|
| `Open(bus, cs, mac, reset = -1)` | Resets the chip and gives it the hardware address. `false` when no W5500 answers (`NoNetwork`) or the address is none (`Failed`). It forgets everything before it |
| `RequestAddress(timeoutMilliseconds = 30_000)` | An address from the network's router (DHCP): waits for the cable, the router, and a check that nobody else has the address. `false` when there is none yet: `NoNetwork` (no chip, no cable) or `Timeout` |
| `KeepAddress()` | Call it often: it has the address renewed, or gets another when that failed. `true` while the address is good. A call is short; 2 seconds when the router has gone |
| `UseAddress(address, subnetMask, gateway, nameServer = default)` | A fixed address instead, outside the range that the router gives out |
| `Address`, `SubnetMask`, `Gateway`, `NameServer` | What the chip has now; 0.0.0.0 for none |
| `IsLinked` | `true` while the cable is in and the other end is on. It takes a second or three after `Open` |
| `IsOpen` | `true` while the chip answers and has not restarted |
| `Stir(value)` | Chance for the numbers it draws: see [What it does not protect against](#what-it-does-not-protect-against) |

The others are [`Net`'s](../hardware/net.md#the-members), with these differences:

- Nothing stops the program. A socket that is not open or of the wrong kind is `Closed`; a port, timeout, length or host that is
  none is `Failed`.
- `Resolve` asks the name server again every 2 seconds. Without a name server it says `NotSupported`. It keeps nothing: ask once,
  not in a loop.
- A host of your network that is not there is a `Timeout` of `Connect` after 2 seconds, and `Unreachable` for `Send`, which waits
  until the chip has found the other end. An empty datagram cannot be sent.
- `MaxSockets` is 8. A listener takes one, and so do `Resolve` and the renewal of the address for a moment: leave one free.

**A server** calls `Accept` in its loop. When someone calls, the chip's listening socket becomes the connection; `Accept` gives it
a new number and has another of the chip's sockets listen, so the listener's number stays good. Between a call and the
`Accept` that takes it nothing listens, and a second caller is turned away (a browser asks again). Close each connection: the
chip does not notice a caller who vanished until something is sent to him.

```csharp
var listener = net.Listen(80);
while (net.KeepAddress())
{
    var client = net.Accept(listener, timeoutMilliseconds: 100);
    if (client < 0) continue;
    // read the request, up to its empty line and not for ever, then:
    net.Write(client, "HTTP/1.1 200 OK\r\nConnection: close\r\n\r\nhello"u8);
    net.Close(client);
}
```

The whole of it is [`pico-ethernet-page`](../../examples/pico-ethernet-page/README.md).

## When something goes wrong

| What happened | What the program sees |
|---|---|
| No module, a wrong wire | `Open` is `false`, `Error` is `NoNetwork` |
| The cable is out | `IsLinked` is `false`; `Connect`, `Send` and `Resolve` say `NoNetwork` at once. An open connection notices only when something is sent on it, and ends (`Closed`) after about 30 seconds without an answer. When the cable goes into another network, call `RequestAddress` again |
| The chip restarted (its supply dipped, its RST went low) | It has forgotten everything: `IsOpen` and `KeepAddress` are `false`, every connection has ended (`Closed`). Call `Open` and `RequestAddress` again, and `Listen` |
| The address could not be renewed until its time was over | `KeepAddress` is `false` and `Address` 0.0.0.0. Every connection and UDP socket has ended; a listener stays and works again with the next address, for which `KeepAddress` goes on asking |
| Another device has the address | `RequestAddress` tells the router and asks for another one 10 seconds later |

## What it does not protect against

Nothing here is encrypted, and nothing proves who is at the other end.

- **DNS and DHCP answers can be forged by anyone who sees the questions**: a device of the same network, or a router on the way.
  Any device can also play the router and hand out addresses with a name server of its own. Then a name leads this program
  wherever that device wants. Nothing in the two protocols prevents it, and nothing in this driver does.
- What the driver does: identifiers and local ports are drawn, not counted, so whoever saw the last ones does not know the next.
  An answer counts only from the address and port asked, with the identifier, and in DNS with the whole question repeated. So
  someone elsewhere, who sees nothing, has to guess a name's identifier and port together, about 32 bits, before the true
  answer comes.
- That is only as good as the chance the numbers are drawn from. A chip that has just started has little: its hardware address
  and the microseconds at which the network answered. Give `Stir` a number that others cannot know, if the chip has any: its
  random number generator's, or the last bits of an analog pin that is not connected.
- What comes is held to its length everywhere: no answer, however it is made, makes the driver read or write outside its place or
  wait without an end.

So let nothing that may do harm depend on a name, an address or a message from the network.

## Two chips

`new W5500()` is always the one chip that `Open` was called for last: its state is in the chip and in one static field, so the
struct may be copied, and the clients keep it by value. A second chip on the board is a `W5500Core<SpiDevice>`, which keeps its
state itself:

```csharp
var second = new W5500Core<SpiDevice>(new SpiDevice(bus: 0, cs: 13));
second.Open([2, 14, 71, 8, 190, 34]);
```

Keep it in one variable and pass it by `ref`. A client given one keeps a copy, and only that client may use the chip from then on.

## What it takes

The whole program, on the board's SPI, in KB (the programs are in
[tools/size-tables](../../tools/size-tables/measure.cs)):

| Program | Uno | Pico | nRF52840 | ESP32-S3 (IRAM + DRAM) |
|---|---|---|---|---|
| SPI and the console only | 5.0 | 5.3 | 5.9 | 6.8 + 8.4 |
| A server with a fixed address | 10.0 | 10.2 | 11.7 | 15.1 + 17.0 |
| The same, its address by DHCP | 17.7 | 21.8 | 23.5 | 22.7 + 24.6 |
| `HttpClient`, a GET by name, with a fixed address | 25.9 | 24.5 | 25.8 | 28.2 + 30.9 |
| The same, its address by DHCP | 34.3 | 35.5 | 37.6 | 37.0 + 39.7 |

RAM: about 70 bytes, and at most 230 of the stack while something is sent.

On the Uno (31.5 KB of flash, 2 KB of RAM):

- a server with a fixed address fits, with 21.5 KB to spare, and with DHCP with 13.8 KB;
- `HttpClient` with a fixed address fits, with 5.6 KB to spare;
- `HttpClient` with DHCP does not fit when the program also prints: it is 2.8 KB too big. Without the console it is 31.1 KB,
  which leaves half a KB: use a fixed address there.

## How it is tested

On the PC, not on a board yet.

- On .NET against a model of the chip's registers, with a clock of its own: both ends' closing, resets, a full buffer, sizes that
  change while they are read, a SEND that sends a part, a chip that is gone, restarted or never there; 300 callers one after
  another; DHCP over the whole life of an address and over 49.7 days, where the count of milliseconds starts again; 50,000 changed DNS
  answers and 20,000 exchanges with changed DHCP answers.
- In the simulated Pico, RP2350 and Uno, against a second model whose sockets are the PC's own
  ([Hardware in the simulators](../hardware/simulator.md#an-ethernet-chip-whose-sockets-are-the-pcs)): both ways, UDP, names, DHCP and a page of 7,000 bytes with
  `HttpClient`; in the Pico also `MqttClient` and `Sntp` against small servers on 127.0.0.1, the cable out, the chip restarted, and the
  address gone and back.

Both models were written from the datasheet by the same hand as the driver. They show that the driver does what the datasheet
was taken to say, not that the chip does. **Only a real module will show**: whether it answers at your speed and wires; when it says
that a SEND has ended, and what it does while the other end takes nothing; what a caller gets while no socket listens; whether what
was written before a close always goes out; whether it asks for an address (ARP) before it has one of its own, on which the check
for a taken address rests; and that a real router and name server are content with these messages.

## Sources

WIZnet, "W5500 Datasheet" version 1.1.0 and the application notes on TCP and UDP
([docs.wiznet.io](https://docs.wiznet.io/Product/Chip/Ethernet/W5500)); WIZnet lists no errata for the W5500 there. DHCP: RFC 2131 and
2132, RFC 1542. DNS: RFC 1035 and, against forged answers, RFC 5452. Local ports: RFC 6056.
