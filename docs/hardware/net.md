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

**What step 0 gives you today: the API and its check, on no target yet.** The members below are in
`ChipSharp.Hardware`, documented, and `chipsharp check` knows them: it refuses them on every target and says why. No
chip runs them yet, and neither does the PC. What comes next is in [What is coming](#what-is-coming).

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
`Interrupts.Off` and `Interrupts.Restore`, which no check can see, a call stops the program with a message once the
runtimes come.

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
check` where `Net` is. Coming behind the same interface: an ESP-AT modem on any serial port (`EspAtNet`, and
`EspAtCore` as an `INetwork`), and later the W5500 Ethernet chip. The HTTP, MQTT and SNTP clients that come in
`ChipSharp.Components` keep the network they are given by value, so they take a part whose state is not in its struct:
`NetStack`, `EspAtNet`, the W5500's.

## Where it runs

Nowhere yet: no target's file says `"net": true`, and `chipsharp check` refuses `Net` on each with what it lacks:

```
ChipSharp.Hardware.Net needs a network, and the target 'uno' has none: 1 place in the top-level statements (IL_0001). No target runs it yet. ChipSharp's Net is its API and these checks today: ...
ChipSharp.Hardware.Net needs a network, and the target 'esp32c3-supermini' has a radio (the chip's own 2.4 GHz radio, 802.11 b/g/n), which ChipSharp does not drive yet: ...
ChipSharp.Hardware.Net needs the network's sockets, and ChipSharp has Wifi on the target 'host' but not Net yet: ...
```

## What is coming

1. **The PC** (`-t host`): `Net` over Windows' own sockets (Winsock), with no Wi-Fi to join: the PC's network is always
   there, and a program's servers listen on the PC itself (127.0.0.1) unless `CHIPSHARP_NET_LISTEN=any`, because
   Windows' firewall asks the user, in a window, the first time a program listens for other machines.
2. **The ESP32-S3 and ESP32 boards**: `Net` over ESP-IDF's lwIP, in the same ESP-IDF build as `Wifi`
   ([ESP-IDF builds](../targets/esp-idf.md)); in QEMU over its emulated Ethernet, so programs are tested against
   servers on the PC.
3. **ESP-AT modems** on any board's serial port: `ChipSharp.Components.EspAt` gets `Net`'s members, so a program moves
   between the chip's own stack and a modem by a using alias (`using Net = ChipSharp.Components.EspAt;`), as it does for
   `Wifi`.
4. **HTTP/1.1, MQTT 3.1.1 and SNTP clients** in `ChipSharp.Components`, in plain C# over `INetwork`, so they run over
   every backend.
5. The Wi-Fi [access point](wifi-access-point.md) and [ESP-NOW](esp-now.md), whose API and check are in step 0 too.

Not in this round: TLS (HTTPS, MQTTS), which needs a certificate check, the time for it, and 25 to 32 KB of heap a
connection on an ESP32; IPv6; multicast.
