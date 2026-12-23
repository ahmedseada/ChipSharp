# HTTP, MQTT and SNTP

```csharp
var http = new HttpClient<NetStack>(new NetStack(), "192.168.1.10", port: 8080);
if (http.Get("/temperature") && http.Status == 200)
{
    Span<byte> piece = stackalloc byte[64];
    int count;
    while ((count = http.Read(piece)) > 0)
    {
        // the page, a piece at a time; 0 ends it, -1 is a failure (http.Error)
    }
}

http.Close();
```

Three clients in `ChipSharp.Components`, in plain C# over any network part
([`INetwork`](../hardware/net.md#any-network-part-inetwork)), so the same code runs over the target's own network (`NetStack`) and, once it is there, over an ESP-AT modem:

| Class | What it does | The standard |
|---|---|---|
| `HttpClient<TNet>` | Asks a web server for a page, or sends it one: GET, POST and the others | HTTP/1.1: RFC 9110 and RFC 9112 (they replace RFC 7230 and 7231) |
| `MqttClient<TNet>` | Publishes messages and gets those it subscribes to, with QoS 0 and 1 | MQTT 3.1.1 (OASIS, 29 October 2014) |
| `Sntp` | The date and time from a time server, into the clock | SNTP version 4: RFC 4330, RFC 5905 |

They make nothing on a heap and nothing in them stops the program: a call that fails returns `false` (or -1), and
`Error` says why. Each call has one timeout in milliseconds for all it does, from the look-up of the name on: a server
that sends a byte now and then does not start it again.

## Not encrypted, not authenticated

**All three are plain text on the network.** Whoever is on the way, in the same Wi-Fi or at any router between, can
read what is sent, change it, or answer in the server's place.

- **A password sent over MQTT can be read on the network**, the user name too, and so can a key in an HTTP header. Use
  them in a network of your own only, with a password that is used nowhere else.
- **The time can be wrong on purpose**: do not hang a lock or a certificate's dates on `Sntp`.
- Do not let a message that came decide anything it should not: whoever reaches the server can send it.

HTTPS and MQTT over TLS come later: they need a certificate check, the right time for it, and 25 to 32 KB of heap for a
connection on an ESP32.

## Where they run

| Over | Where | State |
|---|---|---|
| `NetStack` | The PC (`-t host`, `host-c`) | Now, against servers on the PC or anywhere. The example is [`examples/pc-network`](../../examples/pc-network) |
| `NetStack` | The ESP32-S3 and ESP32 boards, after `Wifi.Connect` | When [`Net`](../hardware/net.md#what-is-coming) is there |
| `EspAtNet` | An ESP-AT modem on any board's serial port, after `EspAt.Connect` | Now, on the simulated Pico and Uno; not yet with a module |
| `W5500` | A [W5500 Ethernet module](ethernet.md) on any board's SPI bus, after `Open` and `RequestAddress` | Now, in simulators; not yet tried with a real module |
| Your own `struct : INetwork` | Any chip with a clock | Now |

`chipsharp check` refuses `NetStack` where `Net` is refused, and says why. The interpreter build (`host-vm`) runs `Sntp`
and refuses the other two, whose buffers (`Bytes32`, `Bytes128`) are the native code's only.

A client keeps the network part by value, so give it one whose state is not in the struct, as those above. A client is a
struct itself: keep it in one variable and pass it by `ref`, since a copy does not know that the other has closed the
connection.

**Not yet tried on a real board.**

## HttpClient

```csharp
// a reading sent as JSON, and the answer's header lines
var http = new HttpClient<NetStack>(new NetStack(), "192.168.1.10", port: 8080);
if (http.Post("/readings", "{\"celsius\":21}"u8, headers: "X-Room: kitchen\r\n"u8))
{
    Console.WriteLine(http.Status);                      // 201
    Span<byte> line = stackalloc byte[80];
    while (http.Header(line, out var length))
    {
        if (line[..length].StartsWith("Location: "u8))
        {
            // where the server put it
        }
    }
}
else
{
    Console.WriteLine(http.Error);                       // Timeout, Network, ...
}

http.Close();
```

| Member | What it does |
|---|---|
| `new HttpClient<TNet>(network, host, port = 80)` | A client for one server, a name or a dotted address. Nothing is sent yet |
| `Get(path, timeoutMilliseconds = 10_000, headers = default)` | Asks for a page: `true` once the status line has come, whatever it says |
| `Post(path, body, contentType = "application/json", timeoutMilliseconds = 10_000, headers = default)` | Sends the bytes, the same way |
| `Send(method, path, body, contentType, timeoutMilliseconds = 10_000, headers = default)` | Any other: `"PUT"`, `"DELETE"`, `"HEAD"`, ... (not `"CONNECT"`); no body and a `contentType` of `null` when there is none |
| `Status` | 200, 404, ...; 0 before a response and after a request that failed |
| `Header(line, out length, timeoutMilliseconds = 10_000)` | The next header line, as the server wrote it, cut to the span; `false` after the last. The program need not read them |
| `ContentLength` | The body's length when the server gave one, once its line has been read (by `Header`, or by the first `Read`); else -1 |
| `Read(buffer, timeoutMilliseconds = 10_000)` | The next bytes of the body, as soon as there are any: how many; 0 at its end; -1 when it failed, and the body is not whole |
| `Close()` | Closes the connection. The body's end and a failure close it too |
| `Error`, `NetworkError` | Why the last call failed, and, for `HttpError.Network`, what the network said |

**A host and a path, not a URL.** Cutting a host out of `"http://192.168.1.10:8080/temperature"` makes a new string, which
needs a heap, and the Uno has none. Split it by hand: that URL is
`new HttpClient<NetStack>(new NetStack(), "192.168.1.10", 8080)` and then `http.Get("/temperature")`. The path goes from the
first `/` after the host, with the query, and is sent as it is: a space must be written `%20`.

**What is sent**: the request line, `Host`, `Connection: close` (each request has a connection of its own), `User-Agent:
ChipSharp` unless your lines have one, `Content-Type` and `Content-Length` when there is a body, your header lines, the body.
`headers` holds whole lines, each with its `\r\n`. Nothing in what you pass can turn one request into two: a line end, a
NUL, a space in the path, or a line for `Host`, `Connection`, `Content-Length` or `Transfer-Encoding` is a
`HttpError.BadArgument`, and nothing is sent. (Lines you build from text of others are yours to check: a line end in it
starts another header line.)

**What it reads**:

- `Content-Length` bodies, chunked ones (`Transfer-Encoding: chunked`, its extensions and trailer lines passed over), and
  bodies that end when the server closes the connection. In that last case a connection cut short looks like the end.
- When a response has both, chunked counts (RFC 9112, 6.3). The same length twice is taken; two different ones, one that
  is no number or has more than 18 digits, and a chunk of 2 GB or more are a `BadResponse`.
- No body after `HEAD`, 204 and 304, whatever the header lines say. Interim answers (100, 103) are passed over; 101 is
  `Unsupported`.
- Lines that end in LF alone, and lines folded over several, which come as one.
- Not a compressed transfer (`Unsupported`), and no redirects: read `Status` and the `Location` line. A header's name may
  come in any case: `content-type` is `Content-Type`.

**Limits**: a header section has at most 65,535 bytes. A body has no limit but the server's, and a server may send one
that never ends, each piece in time: a program that must be done by some time counts it over its calls of `Read`.

## MqttClient

```csharp
Span<byte> room = stackalloc byte[256];                  // for the messages that come
var mqtt = new MqttClient<NetStack>(new NetStack(), room);
if (mqtt.Connect("192.168.1.10", clientId: "kitchen1") && mqtt.Subscribe("kitchen/lamp"))
{
    mqtt.Publish("kitchen/state", "ready"u8, MqttQos.AtLeastOnce);
    while (mqtt.IsConnected)
    {
        if (mqtt.Poll(out var message))                  // often: it keeps the connection alive too
        {
            Console.WriteLine(message.Payload.SequenceEqual("on"u8) ? "lamp on" : "lamp off");
        }
    }
}

Console.WriteLine(mqtt.Error);                           // why it failed, or ended
```

| Member | What it does |
|---|---|
| `new MqttClient<TNet>(network, buffer)` | A client that keeps the messages it gets in the buffer. One that only publishes needs none: `default` |
| `Connect(host, port = 1883, clientId = "chipsharp", keepAliveSeconds = 60, userName = null, password = null, timeoutMilliseconds = 10_000)` | `true` once the server has accepted; `false` with `Refused` when it did not (`ReturnCode`) |
| `Connect(host, port, clientId, keepAliveSeconds, userName, password, willTopic, willMessage, willQos, willRetain, timeoutMilliseconds)` | The same, with a will: a message the server publishes for the client when the connection ends without `Disconnect` |
| `Publish(topic, payload, qos = AtMostOnce, retain = false, timeoutMilliseconds = 5_000)` | QoS 0: `true` once the network has the message. QoS 1: once the server has acknowledged it |
| `Subscribe(topicFilter, qos = AtMostOnce, timeoutMilliseconds = 5_000)` | `true` once the server has agreed; `false` with `Refused` when it refused. `home/+/lamp` and `home/#` are for many topics |
| `Unsubscribe(topicFilter, timeoutMilliseconds = 5_000)` | Ends it, with the same text |
| `Poll(out message)` | The oldest message that came, without waiting for one; it reads what the server sent and keeps the connection alive |
| `Disconnect()` | Says goodbye, so that no will is published, and closes the connection |
| `IsConnected`, `Error`, `NetworkError`, `ReturnCode` | The connection as the last call found it, why that call failed, and the server's number: 0 to 5 for `Connect`; for `Subscribe` the QoS it gives, or 128 |

A message has `Topic` and `Payload` (both bytes in the client's buffer), `Qos`, `Retain` and `Duplicate`. It stays until
the next `Poll` or `Connect`: `mqtt.Publish("copy", message.Payload)` is fine, and what must last longer is copied.

**Give each device its own `clientId`.** A server that gets a second client of the same name cuts the first one off, so
two boards with the default name throw each other out for ever. Letters and digits, 1 to 23 of them, every server takes;
`""` asks the server for a name.

**Call `Poll` often**, at least every half of the keep-alive time. It sends a PINGREQ when the client has sent nothing for
half of that time, so that the server, which waits one and a half, never finds it silent. When a PINGREQ gets no answer
for one keep-alive time, the connection is closed: `IsConnected` is `false` and `Error` is `Timeout`. With `keepAliveSeconds:
0` neither end has to look, and a server that is gone is not noticed.

**When the connection ends**, connect and subscribe again: the server remembers nothing of a client that was away. Wait
longer after each attempt that fails.

**The buffer** holds each message whole, and 7 bytes with it.

- A message longer than the buffer is dropped, and a `Poll` with no other message says `MqttError.TooLong`, once. The
  connection goes on. With QoS 1 the server gets its acknowledgement all the same.
- While `Subscribe`, `Unsubscribe` or a `Publish` with QoS 1 waits for its answer, messages that come first are kept. When
  there is no room for the next, the answer behind it cannot be read, and the call ends with `MqttError.Full`: take the
  messages with `Poll`, then call again.

**QoS 1 is "at least once".** A `Publish` that ended with `Timeout` or `Full` may have arrived, and one repeated arrives
twice. A message can come twice too. QoS 2 is not offered.

**What the server sends is checked.** Anything MQTT does not allow (a topic longer than its packet, text that is no UTF-8,
a QoS that was not asked for) closes the connection: `MqttError.Protocol`. That is also what another kind of server gives,
one for MQTT 5 only, or a web server. A topic or another text of yours with a line end, a NUL or another control
character, or a wildcard in a topic to publish to, is a `BadArgument`, and nothing is sent.

A number as text, with no heap, for a payload. The buffer is a `Bytes16`, not a `stackalloc`: in a method that gets the
client by `ref`, `chipsharp check` refuses to pass the client a `stackalloc` or an array of the method's own, since it
cannot see that the client does not keep it ("a span of an array that leaves the method that creates the array"). It
takes a `Bytes16` everywhere.

```csharp
Bytes16 text = default;
mqtt.Publish("kitchen/celsius", text[..Digits(-21, text)]);

static int Digits(int value, Span<byte> text)            // how many bytes of text it took
{
    var count = 0;
    if (value < 0)
    {
        text[count++] = (byte)'-';
        value = -value;
    }

    var unit = 1;
    while (value / unit > 9)
    {
        unit *= 10;
    }

    for (; unit > 0; unit /= 10)
    {
        text[count++] = (byte)('0' + value / unit % 10);
    }

    return count;
}
```

## Sntp

```csharp
if (Sntp.Sync(new NetStack(), "192.168.1.1"))            // your router, if it serves the time
{
    Console.WriteLine(DateTime.UtcNow);                  // the clock goes on from it
}
```

| Member | What it does |
|---|---|
| `Sntp.Sync(network, server, timeoutMilliseconds = 5_000, port = 123)` | Asks the server for the time and sets the clock to it (`Clock.Start`): `true` when it did |
| `Sntp.Query(network, server, out utc, timeoutMilliseconds = 5_000, port = 123)` | The time in `utc`, the clock as it was |

The time is UTC, right to some milliseconds on most networks. A chip has no time zones: add your own offset.

`false` when no answer came in time, when the server says that its own clock is not set, and when it asks not to be asked
(a "Kiss-o'-Death"). An answer that does not repeat the number the request had, or that comes from another address, is
passed over. Dates after 7 February 2036, when the 32-bit seconds of NTP start again, are right until 2104.

**Be considerate with public time servers.** They are run by volunteers.

- Ask once at the start and then every day or so: a crystal that is off by 50 parts in a million loses 4 seconds a day.
- After a `false`, wait a minute, then longer each time. RFC 4330 allows no more than one request in 15 seconds, and the
  [NTP pool's terms](https://www.ntppool.org/tos.html) one in 30 minutes.
- Use a server of your own network or your provider when there is one.
- **You choose the server**: ChipSharp knows none by itself. Take your router if it serves the time, your provider's
  server, or, for a device of your own, the [pool's zone of your country](https://www.ntppool.org/en/use.html), such as
  `de.pool.ntp.org`. The pool's names must not be the default of an application or a device you give to others: its maker
  [asks the pool for a name of its own](https://www.ntppool.org/en/vendors.html).

## Errors

| `HttpError` | `MqttError` | What happened |
|---|---|---|
| `BadArgument` | `BadArgument` | What the program passed cannot be sent, and nothing was |
| `Network` | `Network` | No such name, a refused connection, no network yet, or the server closed the connection: `NetworkError` says which |
| `Timeout` | `Timeout` | The time ran out first; for `Poll`, the server answers no more |
| `BadResponse` | `Protocol` | What came is not HTTP/1, or not MQTT 3.1.1 |
| `Unsupported` | | A compressed transfer, or a switch to another protocol |
| | `Refused` | The server refused the connection or the subscription: `ReturnCode` |
| | `TooLong` | A message longer than the buffer was dropped, or one longer than MQTT takes was to be sent |
| | `Full` | Take the messages in the buffer with `Poll` first |
| | `NotConnected` | Before `Connect`, or after the connection ended |

After any `HttpError` the connection is closed. After an `MqttError` look at `IsConnected`: `BadArgument`, `Refused` for a
subscription, `Full`, `TooLong` and a `Timeout` while waiting for an answer leave it open.

## What they take

A small program with each, over a network part that is only a serial port, and the same program without the client
([tools/size-tables](../../tools/size-tables/measure.cs)):

| Program | Uno | Pico | nRF52840 | ESP32-S3 (IRAM + DRAM) |
|---|---|---|---|---|
| None of them | 3.7 KB | 5.6 KB | 5.7 KB | 7.3 + 9.5 KB |
| `Sntp.Sync` | 8.5 KB | 8.9 KB | 8.8 KB | 10.4 + 12.8 KB |
| `HttpClient`, a GET | 13.6 KB | 11.7 KB | 11.8 KB | 13.7 + 16.8 KB |
| `MqttClient`, publishing only | 12.1 KB | 11.4 KB | 11.3 KB | 13.6 + 16.5 KB |
| `MqttClient`, subscribing too | 15.1 KB | 12.8 KB | 12.5 KB | 15.4 + 18.3 KB |
| All three | 28.1 KB | 21.0 KB | 20.7 KB | 25.3 + 28.9 KB |

On the Uno (31.5 KB of flash, 2 KB of RAM) each alone leaves 16 KB or more for the rest, a modem's driver among it; all
three together leave 3.4 KB, too little for one. An `HttpClient` is a struct of about 90 bytes, an `MqttClient` of about
80 and your buffer; sending takes 128 bytes of the stack more while it lasts.

## How they are tested

On the PC, not on a board yet:

- On .NET over a scripted network with a clock of its own: each answer whole, a byte at a time and cut in two at every
  place; silence and a byte now and then at every stage; the keep-alive over 49.7 days, where the count of milliseconds
  starts again; 65,540 publishes, to see the packet identifiers go round; and 60,000 answers with random damage, none of
  which hung a client or made it write outside a buffer.
- Natively (`host`, `host-c`) over Windows' sockets, against an HTTP server, NTP stand-ins, MQTTnet's server and a faulty
  MQTT server on the PC.
- In the simulated Uno and Pico with the server inside the program: the same output as on .NET.
