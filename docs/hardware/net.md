# Networking

```csharp
var socket = Net.Connect("example.com", 80);            // a name or "10.0.2.2"; waits at most 10 seconds
if (socket < 0)
{
    Console.WriteLine(Net.Error);                        // Timeout, NotFound, Refused, NoNetwork, ...
    return;
}

Net.Write(socket, "GET / HTTP/1.1\r\nHost: example.com\r\nConnection: close\r\n\r\n"u8);
Span<byte> buffer = stackalloc byte[256];
int count;
while ((count = Net.Read(socket, buffer, timeoutMilliseconds: 5_000)) > 0)
{
    // the page, a piece at a time; -1 ends it: the server closed and every byte was read
}

Net.Close(socket);
```

```csharp
// a UDP socket: a datagram out, and the answer with its sender
var udp = Net.OpenUdp();
Net.Send(udp, new IpEndPoint(new IpAddress(10, 0, 2, 2), 9000), "ping"u8);
var length = Net.Receive(udp, buffer, out var from, timeoutMilliseconds: 1_000);
Console.WriteLine(from);                                 // 10.0.2.2:9000
```

**Where it runs today: the PC** (`-t host`, `host-c` and `host-vm`, built on Windows), over Windows' own sockets ([On
the PC](#on-the-pc)), and **the ESP32 boards** (`esp32s3-devkitc`, `esp32s3-n16r8`, `esp32-devkitc`, `esp32-cam`, and
since Wi-Fi wave 2's D2 `esp32c3-supermini`, `esp32c6-supermini`, `esp32c5-devkitc`, `esp32c5-mini`), over ESP-IDF's lwIP
in the same ESP-IDF build as `Wifi` ([On the ESP32-S3 and ESP32](#on-the-esp32-s3-and-esp32)).
`chipsharp check` refuses `Net` on every other target and says why.

## The members

A socket is a number, 0 to `Net.MaxSockets - 1`, as a serial port is; -1 means none, and `Net.Error` says why. Every
wait has a timeout in milliseconds, and nothing allocates.

| Member | What it does |
|---|---|
| `Net.Resolve(host, timeoutMilliseconds = 10_000)` | The first IPv4 address of the name, waiting at most the timeout. A dotted address (`"10.0.2.2"`) is read with no network call. `IpAddress.None` when it has none: `NotFound` (no such name), `Timeout` or `NoNetwork` |
| `Net.Connect(host, port, timeoutMilliseconds = 10_000)` | `Resolve`, then `Connect(address, ...)` in what is left of the time; the error of the step that failed |
| `Net.Connect(address, port, timeoutMilliseconds = 10_000)` | A new socket once the TCP connection is made within the timeout; -1 with `Timeout`, `Refused` (nothing listens there), `Unreachable`, `NoNetwork` or `NoSocket` (all `MaxSockets` in use) |
| `Net.Listen(port)` | A listener for TCP connections on the port (every network on a chip; the PC itself, 127.0.0.1, on the PC): its socket. -1 with `InUse` or `NoSocket` |
| `Net.Accept(listener, timeoutMilliseconds = 0)` | The next connection that came, as a new socket, waiting at most the timeout (0: only one already waiting); -1 with `Timeout` (nothing came; the listener stays) or `NoSocket` (the connection waits until a socket is free) |
| `Net.Write(socket, data, timeoutMilliseconds = 10_000)` | Hands the bytes to the stack's send buffer, waiting while it is full, at most the timeout: how many it took, all of them unless the time ran out (`Timeout`) or the connection ended (`Closed`). Taken is not delivered: it does not wait for the other end's acknowledgement |
| `Net.Read(socket, buffer, timeoutMilliseconds = 0)` | The bytes that are there, at most the buffer's length, waiting at most the timeout for the first: how many (above 0); **0** when none came in time (`Timeout`, also for a timeout of 0); **-1** when nothing more will come: the other end closed and every byte it sent was read, or a reset (`Closed`) |
| `Net.Available(socket)` | How many bytes a `Read` returns now without waiting; for a UDP socket, those of every datagram waiting |
| `Net.IsConnected(socket)` | `false` once nothing more will come (the moment `Read` returns -1), after `Close`, and for a listener or a UDP socket. Bytes still waiting after the other end closed keep it `true` until they are read |
| `Net.Remote(socket)` | The other end of a TCP socket; a UDP socket's sender of the last datagram `Receive` returned; `0.0.0.0:0` for a listener |
| `Net.OpenUdp(localPort = 0)` | A UDP socket on that port (0: any free one); -1 with `InUse` or `NoSocket` |
| `Net.Send(socket, to, datagram)` | One datagram to `to`: `true` when the stack took it (UDP has no delivery). `false` with `NoNetwork` or `Failed` |
| `Net.Receive(socket, buffer, out from, timeoutMilliseconds = 0)` | The oldest datagram waiting, at most the timeout for one, cut to the buffer (the rest dropped); its sender in `from`; 0 with `Timeout` when none came, `from` then `0.0.0.0:0` |
| `Net.Close(socket)` | Closes it, and the number is free again: a TCP connection ends with a FIN (the bytes already taken are still sent). Nothing for -1, or a number already closed |
| `Net.Error` | Why the last `Resolve`, `Connect`, `Listen`, `Accept`, `Write`, `Read`, `OpenUdp`, `Send` or `Receive` did not do what it was asked; `NetError.None` after one that did |
| `Net.MaxSockets` | How many sockets may be open at once, listeners and UDP sockets too: 8 on the PC and on the ESP32s |

`NetError` is `None`, `Timeout`, `NotFound`, `Refused`, `Unreachable`, `Closed`, `NoNetwork`, `NoSocket`, `InUse`,
`NotSupported` and `Failed`, the same numbers (0 to 10) in every runtime and in a modem's driver.

**Mistakes that stop the program**, with the message .NET's exception would have: a host that is null
(`ArgumentNullException`), empty or longer than 253 bytes of UTF-8 (`ArgumentException`: RFC 1035 allows 255 octets in
the form a name server is sent, so 253 written with dots); a port outside 1 to 65535 (`OpenUdp`'s own port: 0 to 65535)
or a datagram's destination port 0 (`ArgumentOutOfRangeException`); a negative timeout, or one of 0 for `Connect` and
`Resolve`; a datagram of more than 1472 bytes (`ArgumentException`: an Ethernet frame's 1500, less 20 for IPv4's header
and 8 for UDP's, so no fragments); a socket number that is not open, or one of the wrong kind (`Read` of a UDP socket,
`Accept` of a connection: `InvalidOperationException`).

## IpEndPoint and IpAddress

`IpEndPoint` is an address and a port, 8 bytes: `new IpEndPoint(new IpAddress(10, 0, 2, 2), 8080)`, with `Address` and
`Port` (0 to 65535; another port is an `ArgumentOutOfRangeException`, as .NET's `IPEndPoint`). `Console.WriteLine(endPoint)`
and `$"{endPoint}"` print `10.0.2.2:8080` with no heap; `ToString()` makes it a string, `TryFormat` writes it into a
span; `==` and `!=` compare two.

`IpAddress` gains `IpAddress.Loopback` (127.0.0.1, the device itself), `IpAddress.Broadcast` (255.255.255.255, every
device of the local network, for a datagram) and `IpAddress.TryParse(text, out address)`, which reads four decimal
numbers of 0 to 255 between dots (`"192.168.1.42"`) and nothing else. All of them work on .NET too, and on any chip:
`chipsharp check` refuses none of them, so a modem's code may use them anywhere.

## Interrupt handlers

Every member of `Net` waits for the network's stack or reads its state under the stack's lock (on an ESP32, lwIP's
calls take a mutex and message its thread, which an interrupt may not). So `chipsharp check` refuses each in what a
handler runs:

```
an interrupt handler cannot use the network (ChipSharp.Hardware.Net): 1 place in Program.Tick() (IL_0001). Every member of Net waits for the network's stack or reads its state under the stack's lock, which a handler cannot do: set a static volatile field in the handler and call Net in Main.
```

The pattern: the handler sets a flag (a static volatile field), and Main calls `Net.Available` in its loop. Between
`Interrupts.Off` and `Interrupts.Restore`, which no check can see, a call stops the program on a chip whose stack cannot
be waited for then:

```
Unhandled exception. System.InvalidOperationException: Net.Read waits for the network, which it cannot do while Interrupts.Off holds the interrupts off: call it after Interrupts.Restore.
```

On the PC `Interrupts.Off` holds nothing off, so it never stops there.

## Any network part: INetwork

`ChipSharp.Components.INetwork` has `Net`'s members, signature for signature, as instance members, so that code written
once runs over any network part. Code takes it as a type argument (`where TNet : struct, INetwork`), and ChipSharp calls
the struct directly, with no heap and no boxing:

```csharp
static int Fetch<TNet>(TNet network, Span<byte> page) where TNet : struct, INetwork
{
    var socket = network.Connect("example.com", 80);
    if (socket < 0)
    {
        return -1;
    }

    network.Write(socket, "GET / HTTP/1.1\r\nHost: example.com\r\nConnection: close\r\n\r\n"u8);
    var total = 0;
    int count;
    while (total < page.Length && (count = network.Read(socket, page[total..], 5_000)) > 0)
    {
        total += count;
    }

    network.Close(socket);
    return total;
}

Fetch(new NetStack(), page);                             // the target's own IP stack
```

`NetStack` is the target's own stack: a readonly struct with no fields, each member `Net`'s, refused by `chipsharp
check` where `Net` is. Behind the same interface: an ESP-AT modem on a serial port, with AT firmware 1.7 or later (`EspAtNet`,
and `EspAtCore` as an `INetwork`), and the W5500 Ethernet module (`W5500`). The HTTP, MQTT and SNTP clients of
`ChipSharp.Components` keep the network they are given by value, so they take a part whose state is not in its struct:
`NetStack`, `EspAtNet`, the W5500's.

## On the PC

`-t host` (and `host-c`, `host-vm`), built on Windows, has `Net` (`"net": true` in `host.json`): Windows' own sockets
(Winsock 2, `ws2_32.dll`, which only a program that calls `Net` imports), under the core every IP stack shares
(`src/ChipSharp.Runtime.Shared/chipsharp_net.c`, over `src/ChipSharp.Runtime.Windows/chipsharp_net_windows.c`). So a
program that uses the network runs and is tested on the PC, against servers on the PC itself. What is the PC's own:

- **No network to join.** The PC's is always there, and its loopback (127.0.0.1) without one: `Net` works without
  `Wifi.Connect`, and never says `NoNetwork` for that.
- **Servers are on the PC itself.** A listener (`Net.Listen`), and a UDP socket on a port of its own
  (`Net.OpenUdp(port)`), are on 127.0.0.1 unless the environment variable `CHIPSHARP_NET_LISTEN` is `any`: Windows'
  firewall asks, in a window, the first time a program listens for other machines, and each build is a new program. To
  serve other machines, set `CHIPSHARP_NET_LISTEN=any` and allow the program when Windows asks. A UDP socket on port 0
  (a client's) is on every interface, so it sends anywhere.
- **Names are Windows'.** `Resolve` asks Windows (`getaddrinfo`), which has no timeout of its own: it waits as long as
  Windows does (a missing name took 71 ms on the PC this was written on; offline it may take seconds). Plain ASCII names.
  `localhost` is 127.0.0.1.
- **A refused connection takes about 2 seconds.** Windows sends the SYN again before it gives up on a closed port of
  127.0.0.1 (2,062 ms here), so give such a `Connect` 5 seconds or more.
- **UDP's leftovers.** A datagram sent to a closed port makes Windows report an error at the socket's next receive;
  `Receive` drops it, as a chip's stack does. A datagram longer than the buffer is cut to it, the rest dropped.
- `Net.MaxSockets` is 8.

A number that is not open, or a socket of the wrong kind, stops the program with what to call instead:

```
Unhandled exception. System.InvalidOperationException: Net.Receive: socket 5 is not open.
Unhandled exception. System.InvalidOperationException: Net.Read: socket 0 is a UDP socket: use Net.Receive.
Unhandled exception. System.InvalidOperationException: Net.Write: socket 1 is a listener: use the sockets Net.Accept gives.
Unhandled exception. System.InvalidOperationException: Net.Accept: socket 0 is not a listener.
Unhandled exception. System.InvalidOperationException: Net.Send: socket 1 is not a UDP socket: use Net.Write.
```

(`IsConnected` of a number that is not open is `false`, and `Close` of one does nothing.)

**On Linux** (`chipsharp` running there, whose `host` is a Linux program: [On Linux](../tools/setup.md#on-linux)), `Net` is not there
yet: its twin over the kernel's own sockets comes later, and `chipsharp check` says so:

```
ChipSharp.Hardware.Net runs on the PC under Windows so far, and this build of the target 'host' is a Linux program: ...
```

## On the ESP32-S3 and ESP32

On the ESP32-S3 boards (`esp32s3-devkitc`, `esp32s3-n16r8`) and the ESP32's (`esp32-devkitc`, `esp32-cam`), a program
that uses `Net` is built as an ESP-IDF app, as one that uses `Wifi` is ([ESP-IDF builds](../targets/esp-idf.md#the-networks-sockets-net)):
`Net` is ESP-IDF's lwIP, under the same core as the PC's (`chipsharp_net.c`, over `src/ChipSharp.Runtime.EspIdf/espidf_net.c`).
The example [esp32s3-web-get](../../examples/esp32s3-web-get/README.md) fetches a web page,
[esp32s3-access-point](../../examples/esp32s3-access-point/README.md) serves one on a network of the board's own, and
[esp32s3-clock-sync](../../examples/esp32s3-clock-sync/README.md) and [esp32s3-mqtt](../../examples/esp32s3-mqtt/README.md)
use the clients of `ChipSharp.Components`.

On the ESP32 boards with an Ethernet port (`wt32-eth01`, `olimex-esp32-poe`), `Net` runs over the cable too, after
`Ethernet.Connect` ([Ethernet](ethernet.md): native Ethernet A); with Wi-Fi connected as well, over Wi-Fi.

- **Join first**, or make a network: `Wifi.Connect`, or `WifiAccessPoint.Start` for the board's own ([Wi-Fi access
  point](wifi-access-point.md)), then `Net`. Before the first of either there is no network at all, and every member that
  needs one says `NoNetwork` (nothing stops). A server in the program listens on every network the chip is on.
- **Names are lwIP's**, asked of the DNS server the router's DHCP gave, waiting at most the call's timeout: no such
  name is `NotFound`, no answer in time `Timeout`.
- **A refused connection** is `Refused` at once, on a real network (the server's RST).
- `Net.MaxSockets` is 8 (lwIP has 10 for the whole program: `CONFIG_LWIP_MAX_SOCKETS`). Each busy connection takes up to
  about 11.5 KB of ESP-IDF's heap for lwIP's buffers (a 5,760-byte window and as much to send), an idle one about 0.5 KB.
- `Interrupts.Off` holds the program's core's interrupts off, and lwIP's calls need them: a `Net` call between
  `Interrupts.Off` and `Interrupts.Restore` stops the program (above).
- **The ESP32-C3, C6 and C5** (D2) have the same `Net`, the same files under it: the examples
  [esp32c3-web-get](../../examples/esp32c3-web-get/README.md), [esp32c6-web-get](../../examples/esp32c6-web-get/README.md)
  and [esp32c5-web-get](../../examples/esp32c5-web-get/README.md) are 831.2, 913.4 and 916.3 KB. On one core,
  `Interrupts.Off` holds off lwIP's and Wi-Fi's interrupts too, so a `Net` call there stops the program as above.
- **Size**: the web-get example is 784.8 KB on the S3 (the Wi-Fi example 764.4 KB), 782.0 KB on the ESP32; a program
  that uses `Net` has lwIP's options of its own (`CONFIG_LWIP_SO_RCVBUF`, which `Available` reads), so its first build
  configures ESP-IDF once more, and programs without `Net` stay exactly as they were.

**In QEMU**, a test board with its Ethernet card (`"espIdf": { "network": "openeth" }`) reaches the PC: the program is
`10.0.2.15`, the PC's 127.0.0.1 is `10.0.2.2` from it (a server on the PC at 127.0.0.1:P is `10.0.2.2:P`), and a server
in the program is reached through QEMU's `hostfwd` (`-nic user,model=open_eth,hostfwd=tcp:127.0.0.1:H-:8080`: the PC's
127.0.0.1:H). Names go to the gateway, the PC's 127.0.0.1:53, where a test's stand-in answers: slirp's own DNS server
resolved nothing. A closed port on the PC is a timeout there, not `Refused` (slirp answers nothing), and these runs use
QEMU's real time (no `-icount`), so a server on the PC answers within the program's timeouts. The RISC-V chips' runs
(`EspIdfRiscvQemuTests`: TCP, UDP and a port that a listener on the PC had just closed, under `-icount`) got `Refused`
for that port.

## Where it does not run yet

`chipsharp check` refuses `Net` on every target without `"net"` whose ESP-IDF build has none either, with what it lacks:

```
ChipSharp.Hardware.Net needs a network, and the target 'uno' has none: 1 place in the top-level statements (IL_0001). Build the program for a target that has one: the PC (-t host), whose Net is the PC's own sockets, or an ESP32 board (-t esp32s3-devkitc, -t esp32-devkitc, -t esp32c3-supermini, -t esp32c6-supermini, -t esp32c5-devkitc), where a program that uses Net is built with ESP-IDF. An ESP-AT modem on a serial port, with AT firmware 1.7 or later, has Net's members: ChipSharp.Components.EspAtNet (an INetwork) (docs/hardware/net.md).
ChipSharp.Hardware.Net needs a network, and the target 'pico-w' has a radio (the board's CYW43439, 802.11n at 2.4 GHz), which ChipSharp does not drive yet: ...
ChipSharp.Hardware.Net needs a network, and the target 'd1-mini' has a radio (the chip's own 2.4 GHz radio, 802.11 b/g/n), which ChipSharp does not drive: ...
```

HTTP/1.1, MQTT 3.1.1 and SNTP clients over `INetwork` are in `ChipSharp.Components`: [HTTP, MQTT and SNTP](../components/network-protocols.md).

A W5500 Ethernet module on any board's SPI bus is a network too: `W5500` ([Ethernet](../components/ethernet.md)), with its address from the router (`RequestAddress`, `KeepAddress`) or a fixed one; a second module is a `W5500Core`, passed by `ref`. An ESP-AT modem on any board's serial port is a network too: `EspAtNet` ([Networking over the modem](../components/radio-parts.md#networking-over-the-modem)); `EspAtCore` is one as well, passed by `ref`.

## What is coming

1. `Net` on the PC under Linux, over the kernel's own sockets.

Not in this round: TLS (HTTPS, MQTTS), which needs a certificate check, the time for it, and 25 to 32 KB of heap a
connection on an ESP32; IPv6; multicast.
