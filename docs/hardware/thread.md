# Thread

```csharp
if (!ThreadNetwork.HasNetwork)
    ThreadNetwork.Create("Workshop");                       // the first board: makes the network and its keys, and keeps them
else
    ThreadNetwork.Join(ThreadRole.Router);                  // after a restart: the network it keeps

ThreadNetwork.Open(5683);                                   // the UDP port to listen on
ThreadNetwork.Send(Ipv6Address.AllNodes, 5683, "on"u8);

Span<byte> message = stackalloc byte[32];
var count = ThreadNetwork.Receive(message, out var from);   // the oldest message that came; -1 when none waits
```

Thread is a mesh of small devices over an IEEE 802.15.4 radio (the one Zigbee uses), with IPv6 and no Wi-Fi. Boards pass
messages on for each other, so the network reaches further than one radio does, and a board on a battery may sleep most of
the time.

**Where it runs**: the PC so far, `-t host` and `host-c`, on Windows and on Linux, as a stand-in: nothing is on the air, a
script plays the network, and a trace says what the program did and what came of it ([On the PC](#on-the-pc)). The
ESP32-C6's radio comes next. **Not yet tried on a real board.** On every other target `chipsharp check` refuses it:

```
ChipSharp.Hardware.ThreadNetwork needs an IEEE 802.15.4 radio that ChipSharp drives, and the target 'pico' has none: 2 places in Program.Main() (IL_0006 and IL_0012). Thread runs on the PC (-t host) so far, as a stand-in whose network a script plays; the ESP32-C6's radio comes next (docs/hardware/thread.md).
```

It is native code's only: a build for the interpreter (`host-vm`, or `--engine interpreter`) refuses it too.

## Keep the network's key out of your program

**Whoever has a network's credentials can join it, read every message in it and send any.** Treat them as a password. They
never belong in a program's source, so there are three ways to get them onto a board without writing them there:

- **`Create`** makes them on the board, from the chip's random generator.
- **`Import`** takes them as text that someone types or pastes in once, at the console say.
- **`JoinWithCode`** takes the joining code on a device's label, and the network hands over the rest.

The board keeps them, so each is needed once: `HasNetwork` is `true` after a restart, and `Join` is enough. While a board
keeps a network, all three do nothing and are `false` (`AlreadyHasNetwork`), so a restart never replaces a network by
accident: call `Forget` first to give the board another one.

`chipsharp check` warns where `Import` or `JoinWithCode` gets a text written in the program. The warning does not repeat the
text, and the program still builds:

```
warning: ThreadNetwork.Import gets a network's credentials written in the program: 1 place in Program.Main() (IL_000a). Whoever has the program, its source or a copy of the board's flash then has the network's key. Type or paste them in once at the console instead (the board keeps them: ThreadNetwork.HasNetwork), or make the network on the board with ThreadNetwork.Create.
```

**The flash is not encrypted.** Whoever holds a board can read the credentials out of it. `Forget` a network before you give
a board away. `Export` writes them as text: print it only for someone who may join.

```csharp
Span<char> credentials = stackalloc char[ThreadNetwork.MaxCredentials];
foreach (var digit in credentials[..ThreadNetwork.Export(credentials)])
{
    Console.Write(digit);
}
```

That span needs no heap: it is about 1 KB of the stack, whatever the network's length, and free again when the method
returns. So do this in a method of its own, not in the one that then loops forever.

Inside the network messages are encrypted from radio to radio. That keeps strangers out; it does not say which board of the
network sent a message. Check a message's length and contents before you use it.

## The members

| Member | What it does |
|---|---|
| `HasNetwork` | `true` when the board keeps a network's credentials, from this run or before a restart |
| `Create(name, timeoutMilliseconds = 30_000)` | Makes a network with a name of 1 to 16 bytes of UTF-8 and new keys, keeps it and leads it: `true` once it runs |
| `Join(role = EndDevice, timeoutMilliseconds = 60_000)` | Joins the network the board keeps: `true` once it is in. `false` at the end of the time, and then it goes on looking. Again with another role changes the role |
| `JoinWithCode(code, role = EndDevice, timeoutMilliseconds = 60_000)` | Joins a network that lets this board in by its code: 6 to 32 letters and digits, without I, O, Q and Z, in either case |
| `Import(credentials)` | Keeps the network whose credentials these are, the text of `Export` or of a border router (its active operational dataset in hex digits) |
| `Export(credentials)` | Writes them as text into a span with room for `MaxCredentials` characters: how many it took, 0 when the board keeps none |
| `Forget()` | Leaves the network and forgets its credentials for good |
| `Leave()` | Leaves the network and turns the radio off; the credentials stay, so `Join` comes back |
| `State` | `Off`, `Searching`, `Child`, `Router` or `Leader` (`ThreadNetworkState`) |
| `IsConnected` | `true` while the board is a child, a router or the leader |
| `Address` | This board's own address, which others send to; `Ipv6Address.None` while it is not connected |
| `Open(port)` | Opens the UDP port, 1 to 65535: messages to it are kept from then on, and `Send` sends from it. One at a time |
| `Close()` | Closes it and drops the messages waiting |
| `Send(to, port, data)` | Sends 0 to `MaxMessage` (1224) bytes to a board, or to all of them: `true` once it is on its way |
| `Receive(buffer, out from)` | The oldest message that came, cut to the buffer, and who sent it: its length, or -1 when none waits. With `out port` also the port it was sent from |
| `Error` | Why the last call was `false` (`ThreadError`) |

- **A role** is what the board does for the others. `SleepyEndDevice` has its radio off most of the time, for a battery:
  it asks its router every 3 seconds what came for it, so messages reach it that late. `EndDevice` listens always. `Router`
  passes messages on when the network wants another router, and leads the network when nobody else is there: for a board
  with a power supply.
- **`Ipv6Address.AllNodes`** reaches every board whose radio is always on, so **not a sleepy end device**: send to its own
  address. `Ipv6Address.AllRouters` reaches the routers.
- **`true` from `Send` is not "arrived".** UDP says nothing about that. Let the other board answer when it matters.
- **`State` is what the board last knew.** An end device whose router is gone still says `Child` until four of its messages
  got lost, or for about 4 minutes when it sends none. Then it looks for another router. The other routers wait about 2
  minutes for a leader that is gone; then one of them leads.
- **After a restart a network needs a moment.** A leader is back about 15 seconds after its power is, and the first
  messages to it may be lost. A `Create` after `Forget` takes as long; the very first one takes about 7 seconds.
- **More messages than there is memory for** are not lost without a word: `Send` is `false` with `Busy`. Wait a little, and
  send that one again.
- **Short messages are better.** A radio frame has 127 bytes, headers included. A longer message goes in pieces, and is lost
  when one of them is.
- **2 KB of messages wait** for `Receive`, each with 20 bytes besides its own. When there is no room the oldest go.
- **Two ports are Thread's own** (19788 and 61631): `Open` is `false` for them, with `InUse`.
- **No heap** is needed, and no interrupt handler can call any of it: `chipsharp check` says so.

**Mistakes that stop the program**, with the message .NET's exception would have: a name, role, timeout, port or message
outside its limits, a span too small for `Export`, `Ipv6Address.None` as the address to send to, and a `Send` with no port
open:

```
Unhandled exception. System.InvalidOperationException: ThreadNetwork.Send sends from the open port, and none is open: call ThreadNetwork.Open first.
```

What a person typed is no such mistake: a wrong code or wrong credentials give `false` and `BadCode` or `BadCredentials`.

## Ipv6Address

`Ipv6Address` is 16 bytes. A program seldom writes one out: it uses `ThreadNetwork.Address`, the sender `Receive` gives,
`AllNodes` and `AllRouters`. `Console.WriteLine(address)` and `$"{address}"` print it as .NET prints an IPv6 address, with no
heap; `Ipv6Address.TryParse` reads one that someone typed; `TryWriteBytes` and `new Ipv6Address(bytes)` take it to and from
`Storage`; `==` and `!=` compare two. It works on .NET too, and on any chip.

## Why it is not part of Net

[`Net`](net.md) and its `INetwork` speak IPv4: `IpAddress` is one number of 32 bits, and it is in the signature of every
member. An IPv6 address has four times as many. To make room for it there would make every program that uses `Net` bigger,
and Thread has no TCP here to fill the rest. So Thread has its own small set of members: one port, `Send` and `Receive`.

## On the PC

`-t host` and `host-c` have `ThreadNetwork` as a stand-in (`"thread": true` in `host.json`;
`src/ChipSharp.Runtime.Windows/chipsharp_thread_windows.c`, the same file on Windows and on Linux). What the program sees of
the network, the waits, the credentials' check and the queue are the code the chips will run
(`src/ChipSharp.Runtime.Shared/chipsharp_thread.c`). It shows that a program's own logic works. It shows nothing of a radio:
no range, no lost messages, no other traffic, and none of the times above.

- **Two environment variables**, read at the program's first call of a member: `CHIPSHARP_THREAD_SCRIPT` names the network's
  script, `CHIPSHARP_THREAD_TRACE` the trace file, made anew each run (what was in that file is gone). Without a script no
  network is in reach: `Create` works and the board leads alone, an end device's `Join` ends with its timeout. Without a
  trace nothing is written anywhere. The trace cannot be the script: the program stops before it touches the file.
- **The clock is the stand-in's own**, in milliseconds from 0. `State`, `IsConnected` and `Receive` each move it 1 ms on, and
  `Create`, `Join` and `JoinWithCode` move it on while they wait, so a wait of a minute is over at once. Nothing else moves
  it, not `Timing`'s delays either. So a program and its script give the same trace however busy the PC is.
- **The board starts with no network**, as a new one does, unless the script says `keep`: the PC remembers nothing from one
  run to the next.
- **The script** has one step a line, `<ms> <step> [arguments]`, the times from 0, each at least the one before; an empty
  line, or one that starts with `#`, is skipped:

  | Step | What happens |
  |---|---|
  | `keep` | only at 0: the board keeps a network from an earlier run, as after a restart |
  | `up` | the network is in reach: a board that looks for it finds it, and becomes a child |
  | `down` | it is not any more: an end device looks for it again, a router leads alone |
  | `accept <code>` | someone lets in the board with this joining code; another code is refused |
  | `become child`, `become router`, `become leader` | the network makes a connected `Router` that |
  | `message <board> <from port> <to port> [bytes]` | board number 2 to 254 sends this board a message: bytes as two hex digits each, or one text in double quotes |
  | `end` | the program ends there, exit code 0, as when its `Main` returns (programs that listen loop forever) |

- **The trace** has one line for each event, `<ms> <event>`, written as it happens: what the program did (`create "<name>"`,
  `join as a router`, `open 5683`, `send all nodes 5683 01`, `leave`, ...), what came of it (`state child`), and `network ...`
  for each step of the script. A message that did not get to the program says `dropped (not connected)` or `dropped (port not
  open)`. This board is board 1. **Credentials and codes never show in it**, only how long they are.
- **The credentials the PC makes have no key**, so a real board refuses them (`BadCredentials`): text from a run on the PC
  never becomes a real network that everyone could join.
- **When the script is wrong**, the program stops at its first call, before the trace is made, with the line's number, the
  line and the reason:

  ```
  Unhandled exception. System.FormatException: Line 1 of the Thread network's script (CHIPSHARP_THREAD_SCRIPT), "5 connect", is not a step: there is no step "connect" (the steps are keep, up, down, accept, become, message and end).
  ```

This program answers each message with the same bytes:

```csharp
const int Port = 5683;

if (!ThreadNetwork.HasNetwork)
{
    ThreadNetwork.Create("Workshop");
}

while (!ThreadNetwork.Join(ThreadRole.Router))
{
    Console.WriteLine($"no network yet: {ThreadNetwork.Error}");
}

Console.WriteLine($"{ThreadNetwork.State} at {ThreadNetwork.Address}");
ThreadNetwork.Open(Port);
ThreadNetwork.Send(Ipv6Address.AllNodes, Port, "hello"u8);

Span<byte> message = stackalloc byte[32];
while (true)
{
    var count = ThreadNetwork.Receive(message, out var from);
    if (count >= 0)
    {
        Console.WriteLine($"{count} bytes from {from}");
        ThreadNetwork.Send(from, Port, message[..count]);
    }
}
```

With this script, `network.txt`:

```
# a board that restarts: its network comes in reach, and two boards send
0 keep
10 up
20 message 2 5683 5683 "ping"
30 become router
40 message 3 5683 5683 01 FF
50 message 3 5683 9999 01
100 end
```

run on Windows as

```
set CHIPSHARP_THREAD_SCRIPT=network.txt
set CHIPSHARP_THREAD_TRACE=trace.txt
chipsharp build bin\Release\net10.0\Echo.dll -t host
chipsharp-output\host\Echo.exe
```

it prints

```
Leader at fd43:5348:4152:5000::1
4 bytes from fd43:5348:4152:5000::2
2 bytes from fd43:5348:4152:5000::3
```

and `trace.txt` holds

```
0 network keep
0 join as a router
0 state searching
1 state leader
2 open 5683
2 send all nodes 5683 68 65 6C 6C 6F
10 network up
20 network message board 2 5683 5683 70 69 6E 67
20 send board 2 5683 70 69 6E 67
30 network become router
30 state router
40 network message board 3 5683 5683 01 FF
40 send board 3 5683 01 FF
50 network message board 3 5683 9999 01 dropped (port not open)
100 end
```

A router that leads alone stays the leader when the network comes in reach, until the script says `become`: on a real board
the two networks find each other and settle that themselves.

## Where the facts come from

Thread's limits are OpenThread's, the open implementation of Thread that ESP-IDF 6.1.1 carries (BSD-3-Clause; commit
43cc05a): a name of at most 16 bytes and credentials of at most 254 (`include/openthread/dataset.h`), the code's letters
(`src/core/meshcop/meshcop.hpp`, `JoinerPskd`), an IPv6 message of at most 1280 bytes less 56 of headers (8 of them only in
one to every board, which OpenThread drops when it is longer), and its own ports (`src/core/thread/mle_types.hpp` and
`tmf.hpp`). The times above were measured on OpenThread's simulated radio, with OpenThread's own settings
([Tests](../contributing/tests.md#openthreads-simulated-radio-thread)). The groups' addresses are RFC 4291's and RFC 7346's,
the address's text is RFC 5952's. No code of OpenThread's is in ChipSharp yet.
