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

**Where it runs**: on the ESP32-C6 (`-t esp32c6-supermini`), on the chip's own radio through ESP-IDF's OpenThread ([On the
ESP32-C6](#on-the-esp32-c6)): built, and run in an emulator without the radio. On the nRF52840 SuperMini (`-t
nrf52840-supermini` and `nrf52840-supermini-usb`), on the chip's own radio through OpenThread that ChipSharp builds in ([On the
nRF52840](#on-the-nrf52840)): built, and run in an emulator, two boards on one air. **Neither has been tried on a real board
yet.** And on the PC, `-t host` and `host-c`, on Windows and on Linux, as a stand-in: nothing is on the air, a script plays the network, and a trace
says what the program did and what came of it ([On the PC](#on-the-pc)). On every other target `chipsharp check` refuses it:

```
ChipSharp.Hardware.ThreadNetwork needs an IEEE 802.15.4 radio that ChipSharp drives, and the target 'pico' has none: 2 places in Program.Main() (IL_0006 and IL_0011). Thread runs on the ESP32-C6 (-t esp32c6-supermini), on the nRF52840 SuperMini (-t nrf52840-supermini), and on the PC (-t host) as a stand-in whose network a script plays (docs/hardware/thread.md).
```

It is native code's only: a build for the interpreter (`host-vm`, or `--engine interpreter`) refuses it too.

## Keep the network's key out of your program

**Whoever has a network's credentials can join it, read every message in it and send any.** Treat them as a password. They
never belong in a program's source, so there are three ways to get them onto a board without writing them there:

- **`Create`** makes them on the board, from the chip's random generator.
- **`Import`** takes them as text that someone types or pastes in once, at the console say.
- **`JoinWithCode`** takes the joining code on a device's label, and the network hands over the rest, when someone gave it
  the same code: a border router's app, or another board with **`AddWithCode`** ([Two boards, one code](#two-boards-one-code)).

The board keeps them, so each is needed once: `HasNetwork` is `true` after a restart, and `Join` is enough. While a board
keeps a network, `Create`, `Import` and `JoinWithCode` do nothing and are `false` (`AlreadyHasNetwork`), so a restart never
replaces a network by accident: call `Forget` first to give the board another one.

`chipsharp check` warns where `Import`, `JoinWithCode` or `AddWithCode` gets a text written in the program. The warning does
not repeat the text, and the program still builds:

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

## Two boards, one code

One board is in the network. The other is new, and the two have nothing in common but a code of 6 to 32 letters and digits that
someone types into both. This program is for both boards:

```csharp
Console.Write("N makes a new network, or type the code of a network to join: ");
Span<char> code = stackalloc char[32];
var typed = ReadLine(code);
var inside = ThreadNetwork.HasNetwork ? ThreadNetwork.Join(ThreadRole.Router)
    : typed is 1 && code[0] is 'N' or 'n' ? ThreadNetwork.Create("Workshop")
    : ThreadNetwork.JoinWithCode(code[..typed], ThreadRole.Router);
Console.WriteLine(inside ? $"in the network: {ThreadNetwork.State}" : $"not in it: {ThreadNetwork.Error}");

while (inside)
{
    Console.Write("the code of a board to add: ");
    typed = ReadLine(code);
    Console.WriteLine(ThreadNetwork.AddWithCode(code[..typed]) ? "it has the network now" : $"no board added: {ThreadNetwork.Error}");
}

static int ReadLine(Span<char> text)
{
    var count = 0;
    while (true)
    {
        var key = Console.Read();
        if (key is '\r' or '\n')
        {
            if (count > 0)                                      // an empty line is no code
            {
                return count;
            }
        }
        else if (key > ' ' && count < text.Length)
        {
            text[count++] = (char)key;
        }
    }
}
```

- **Both calls run at the same time.** Start `AddWithCode` first: it waits two minutes for the other board, unless the call
  says another time. `JoinWithCode` looks for one minute.
- **Each call adds one board**, and nobody gets in before it or after it. Call it again for the next one.
- **`true`** means that the new board has the network's credentials, and keeps them. Whether it then got into the network, its
  own `JoinWithCode` says.
- **Any member can add a board**, an end device too, not only the one that made the network.
- **The code never goes over the air.** The two boards prove to each other that they have the same one, and only then the
  credentials are sent, encrypted. Make up a new code for each board: a short one that everybody knows lets anybody in while a
  call runs.
- **Why it was `false`**, in `Error`: `Timeout`, no board came. `CodeRefused`, one came with another code, or was lost halfway;
  the call goes on until its time is over, as the right one may still come. `Busy`, another board or an app is adding boards
  now, and a network has one at a time do that: try again a little later. A board that lost its power while it was adding one
  keeps the others `Busy` for up to 50 seconds. `NoNetwork` and `NotConnected`, this board is in no network itself.
- **Your program waits in the call.** Messages that come meanwhile wait for `Receive`.

## The members

| Member | What it does |
|---|---|
| `HasNetwork` | `true` when the board keeps a network's credentials, from this run or before a restart |
| `Create(name, timeoutMilliseconds = 30_000)` | Makes a network with a name of 1 to 16 bytes of UTF-8 and new keys, keeps it and leads it: `true` once it runs |
| `Join(role = EndDevice, timeoutMilliseconds = 60_000)` | Joins the network the board keeps: `true` once it is in. `false` at the end of the time, and then it goes on looking. Again with another role changes the role |
| `JoinWithCode(code, role = EndDevice, timeoutMilliseconds = 60_000)` | Joins a network that lets this board in by its code: 6 to 32 letters and digits, without I, O, Q and Z, in either case |
| `AddWithCode(code, timeoutMilliseconds = 120_000)` | Lets one board that calls `JoinWithCode` with the same code into the network this board is in: `true` once it has the credentials ([Two boards, one code](#two-boards-one-code)) |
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

## On the ESP32-C6

A program that uses `ThreadNetwork` is built as an [ESP-IDF app](../targets/esp-idf.md) by itself, as one that uses `Wifi` is;
every other program is built as before, byte for byte. ESP-IDF comes with `chipsharp setup -t esp32c6-supermini --with-wifi`:
OpenThread is in it, so there is nothing more to install. The example, with the checklist for two boards, is
[esp32c6-thread-button](../../examples/esp32c6-thread-button/README.md): each board's button switches the LED of all of them.

- **The build takes only what the program can ask for.** A program that only joins as an end device gets OpenThread's smaller
  build. `Create`, or a role that is or may be `Router`, brings the one that can lead and pass messages on; `JoinWithCode`
  brings the codes' part, and `AddWithCode` its own, with the build that can lead whatever the board's role. So give `Join`
  its role as a constant: a role the program works out may be a router's.
- **The same program gives the same image**, on another day and in another folder.
- **One core.** Thread's own software runs above the program, so a loop that never waits does not hold the network up. A call
  of `ThreadNetwork` between `Interrupts.Off` and `Interrupts.Restore` would wait for ever, so it stops the program with a
  message. Keep the interrupts off for a moment only: the radio's messages wait too, and some are lost.
- **The credentials are in the flash's settings area** (`nvs`), not encrypted. They stay when you flash another program built
  with ESP-IDF, so the next program finds the network. A program built without ESP-IDF may write over them. `Forget` is the
  way to be sure they are gone.
- **The keys `Create` makes** come from the chip's random number generator, which the radio feeds: ESP-IDF turns the radio on
  before any key is made. No program starts with the sample key ESP-IDF's examples have, which everybody knows.

What it takes, measured on 2026-12-22 with ESP-IDF 6.1.1 (the internal RAM has the program's 16 KB stack in it, and the 64 KB
heap where the program makes objects):

| Program | App, of 1536 KB | Internal RAM, of 441.5 KB |
|---|---|---|
| An end device | 482.0 KB | 109.2 KB |
| The example: a router, no codes | 575.1 KB | 115.1 KB |
| Every member but `AddWithCode`, a router with codes, making objects | 685.8 KB | 180.3 KB |
| The example with `AddWithCode` | 688.9 KB | 116.4 KB |
| A router with `JoinWithCode` and `AddWithCode` | 688.2 KB | 116.5 KB |
| An end device and `BleSerial` | 816.0 KB | 141.5 KB |
| A router and `BleSerial` | 900.7 KB | 147.4 KB |
| An end device and `Wifi` | 1054.2 KB | 179.8 KB |
| An end device, `Wifi` and `BleSerial` | 1381.3 KB | 213.8 KB |
| The same with `Net`, making objects | 1416.6 KB | 279.4 KB |
| The same with `JoinWithCode` | 1502.8 KB | 280.5 KB |

The last one is nearly full: 33 KB are left for the program. A router with codes beside `Wifi`, `Net` and `BleSerial` is 48 KB
too big, and its build stops and says so. `AddWithCode` needs a router's OpenThread, so it does not fit beside those three either:

```
error: The program's ESP-IDF app is 1584.5 KB, 48.5 KB more than its 1536.0 KB partition on 'esp32c6-supermini'. Most of it is what the program uses of ESP-IDF: Wi-Fi's driver and its WPA supplicant (Wifi), Bluetooth LE's NimBLE and its controller (Ble, BleSerial), OpenThread and the 802.15.4 radio's driver (ThreadNetwork) and lwIP, the TCP/IP stack (Net). Leave out what the program does not need, or make its own code and constants smaller. (...)
```

Leave one of them out: an end device with `Wifi`, `Net` and `AddWithCode`, say, and no Bluetooth LE.

### Beside Wi-Fi and Bluetooth

The chip has one 2.4 GHz radio, which Thread, Wi-Fi and Bluetooth LE use in turn. ChipSharp turns ESP-IDF's sharing on in a
program that uses more than one of them. What works beside what is ESP-IDF's own table:

| Thread | Beside `Wifi` | Beside `Ble` and `BleSerial` |
|---|---|---|
| An end device | works well | works well |
| A router, or the board that made the network | loses messages: `chipsharp check` warns | works well |

A router must hear its neighbors at any time, and it is deaf while Wi-Fi has the radio. So let a board without Wi-Fi make and
carry the network, and join the one with Wi-Fi as an end device:

```
warning: this board is a router of its Thread network in a program that uses Wi-Fi too, and loses the network's messages while Wi-Fi has the one radio they share: 3 places in Program.Main() (IL_0023, IL_0034 and IL_0040). A router must hear its neighbors at any time. Join as an end device beside Wi-Fi (ThreadRole.EndDevice, which ThreadNetwork.Join is without a role), and let a board without Wi-Fi make and carry the network.
```

ESP-IDF does not support a router beside a Bluetooth scan either. ChipSharp's `Ble` advertises and connects but never
scans, so no program can do that.

## On the nRF52840

A program that uses `ThreadNetwork` on an nRF52840 SuperMini is built with OpenThread by itself, on Nordic's open driver for
the chip's IEEE 802.15.4 radio. There is no SDK and no SoftDevice in it. Every other program is built as before, byte for
byte. The sources, 18.6 MB, come with `chipsharp setup -t nrf52840-supermini`: OpenThread, mbedTLS for its cryptography, and
OpenThread's own files for this chip. The example, with the checklist for two boards, is
[nrf52840-thread-button](../../examples/nrf52840-thread-button/README.md). It can share a network with the ESP32-C6's.

What it takes, measured on 2026-12-23 (the RAM without the 8 KB stack):

| Program | Flash, of 784 KB | RAM, of 256 KB |
|---|---|---|
| An end device | 127.2 KB | 17.1 KB |
| An end device that joins by a code | 169.2 KB | 23.8 KB |
| The example: a router, no codes | 190.4 KB | 22.1 KB |
| A router that joins by a code too | 224.9 KB | 28.8 KB |
| The example with `AddWithCode` | 236.2 KB | 29.1 KB |
| A router with `JoinWithCode` and `AddWithCode` | 233.7 KB | 29.2 KB |

- **The build takes only what the program can ask for**, as on the ESP32-C6: give `Join` its role as a constant. A program
  that makes objects has a heap of 192 KB, not 224.
- **`JoinWithCode` stops your program for up to 2 seconds at a time** while it works out its keys: 1.85 seconds in the
  emulator, and a real chip is somewhat slower. Interrupt handlers and the clock go on. The other members have no such stop,
  so join by a code before you start something that must not wait.
- **`AddWithCode` works out keys too, for up to 1.8 seconds at a time** (1.78 in the emulator, somewhat more on a real chip).
  Your program waits in the call anyway; it may come back that much after its time. Interrupt handlers and the clock go on: a
  timer's handler every 10 ms missed none. Messages this board passes on for others wait that long.
- **The memory for that is set aside in the build.** OpenThread has a heap of its own of 6.3 KB in a program with either of
  the two, in the table's RAM. While one board adds another it uses at most 5.8 KB of it, and the new board 5.3 KB. Your
  program's heap has no part in it, and a program without them has 0.4 KB there.
- **The board's 32.768 kHz crystal must work.** The radio's times are counted on it, and no other ChipSharp program without
  `Ble` uses it. When it does not start within 3 seconds, the program stops and says so. A board of your own that has one says
  it in its target file, `"thread": { "clock": "crystal" }`; without that `chipsharp check` refuses the program.
- **Erasing flash loses messages.** `Storage.Erase` stops the whole chip for up to 85 ms for each 4 KB, and what is on the air
  then is lost. OpenThread erases a page itself now and then, when it writes the network down. Write rarely, and let the other
  board answer when a message matters.
- **The credentials are in the flash**, in the four pages below the bootloader, not encrypted. They stay when you flash another
  program, so the next one that uses `ThreadNetwork` finds the network. `Storage` ends below them in such a program: it is
  16 KB smaller, so what an earlier program kept at the end of its `Storage` is lost, and a program without `ThreadNetwork` may
  write over the network. `Forget` is the way to be sure the credentials are gone.
- **The keys `Create` makes** come from the chip's random number generator, which takes them from thermal noise.
- **One core.** OpenThread runs in an interrupt of the lowest level, above the program and below every handler of yours. So a
  loop that never waits does not hold the network up, and a long handler does. A call of `ThreadNetwork` between
  `Interrupts.Off` and `Interrupts.Restore` stops the program with a message, as on the ESP32-C6.
- **Not beside Bluetooth LE.** `Ble` and `BleSerial` need Nordic's SoftDevice, which keeps the one radio to itself.
  `chipsharp check` refuses both in one program:

  ```
  ChipSharp.Hardware.ThreadNetwork and Bluetooth LE (Ble, BleSerial) cannot be in one program on the target 'nrf52840-supermini': 1 place in Program.Main() (IL_0006). The chip has one radio, and what runs Bluetooth LE there (Nordic's SoftDevice) keeps it to itself. Use one of the two in a program, or the ESP32-C6 (-t esp32c6-supermini), where both share the radio (docs/hardware/thread.md).
  ```

- **It takes some of the chip**: TIMER0, TIMER3, TIMER4, RTC2, RNG, ECB, SWI0, SWI3 and PPI channels 6 to 14. ChipSharp uses
  none of them; a program that does so through `Registers` must leave them alone.

**What has been shown, and what has not.** In Renode two emulated boards talk to each other: a router and an end device that
joined with the first board's credentials get every answer, and after a restart a board is back in its network by itself.
So do two boards that have nothing but a code in common: one adds the other with `AddWithCode`, in about 15 seconds.
Renode has none of the radio's or the crystal's real times and loses nothing on the air, and it has no USB for this chip: so
range, lost messages, a real crystal, the USB console beside Thread and a battery's life are for a real board to show.

### Whose code is in it

Such a program contains OpenThread, Nordic's radio driver and nrfx, and Arm's CMSIS (BSD-3-Clause), and mbedTLS (Apache-2.0).
Whoever gives its firmware to others must give their notices along: `THIRD-PARTY-NOTICES.txt`, entries 30 to 32.

OpenThread's repository for this chip also has files of Nordic's SDK, whose license allows them on Nordic's chips only.
**None of them is used.** `chipsharp setup` does not unpack them, ChipSharp has small headers of its own in their places
(`src/ChipSharp.Runtime.Nrf52840/thread`), and a build that finds a file with that license stops and names it.

One word of the sources is changed for clang: CMSIS's `cmsis_gcc.h` names a register only GCC knows (`"vfpcc"`, in
`__set_FPSCR`, which nothing here calls). The build writes its own copy of the five CMSIS headers without that word
(`Nrf52840Thread.ForClang`). Everything else is compiled as it was downloaded.

## On the PC

`-t host` and `host-c` have `ThreadNetwork` as a stand-in (`"thread": true` in `host.json`;
`src/ChipSharp.Runtime.Windows/chipsharp_thread_windows.c`, the same file on Windows and on Linux). What the program sees of
the network, the waits, the credentials' check and the queue are the code the chips run
(`src/ChipSharp.Runtime.Shared/chipsharp_thread.c`). It shows that a program's own logic works. It shows nothing of a radio:
no range, no lost messages, no other traffic, and none of the times above.

- **Two environment variables**, read at the program's first call of a member: `CHIPSHARP_THREAD_SCRIPT` names the network's
  script, `CHIPSHARP_THREAD_TRACE` the trace file, made anew each run (what was in that file is gone). Without a script no
  network is in reach: `Create` works and the board leads alone, an end device's `Join` ends with its timeout. Without a
  trace nothing is written anywhere. The trace cannot be the script: the program stops before it touches the file.
- **The clock is the stand-in's own**, in milliseconds from 0. `State`, `IsConnected` and `Receive` each move it 1 ms on, and
  `Create`, `Join`, `JoinWithCode` and `AddWithCode` move it on while they wait, so a wait of a minute is over at once.
  Nothing else moves it, not `Timing`'s delays either. So a program and its script give the same trace however busy the PC is.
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
  | `joiner <code>` | a board with this joining code comes, and waits until `AddWithCode` lets it in or refuses it |
  | `become child`, `become router`, `become leader` | the network makes a connected `Router` that |
  | `message <board> <from port> <to port> [bytes]` | board number 2 to 254 sends this board a message: bytes as two hex digits each, or one text in double quotes |
  | `end` | the program ends there, exit code 0, as when its `Main` returns (programs that listen loop forever) |

- **The trace** has one line for each event, `<ms> <event>`, written as it happens: what the program did (`create "<name>"`,
  `join as a router`, `open 5683`, `send all nodes 5683 01`, `leave`, ...), what came of it (`state child`), and `network ...`
  for each step of the script. A message that did not get to the program says `dropped (not connected)` or `dropped (port not
  open)`. This board is board 1. **Credentials and codes never show in it**, only how long they are.
- **The credentials the PC makes have no key**, so a real board refuses them (`BadCredentials`): text from a run on the PC
  never becomes a real network that everyone could join.
- **`Busy` from `AddWithCode` never comes on the PC**: no other board there adds one.
- **When the script is wrong**, the program stops at its first call, before the trace is made, with the line's number, the
  line and the reason:

  ```
  Unhandled exception. System.FormatException: Line 1 of the Thread network's script (CHIPSHARP_THREAD_SCRIPT), "5 connect", is not a step: there is no step "connect" (the steps are keep, up, down, accept, joiner, become, message and end).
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

What the nRF52840's radio driver uses of the chip is in its own `nrf_802154_peripherals.h` and `nrf_802154_config.h`
(github.com/openthread/ot-nrf528xx, commit c102353f). The crystal's start, the flash's erase time and the random number
generator's source are Nordic's nRF52840 Product Specification's ("CLOCK", "NVMC", "RNG").

Thread's limits are OpenThread's, the open implementation of Thread that ESP-IDF 6.1.1 carries (BSD-3-Clause; commit
43cc05a): a name of at most 16 bytes and credentials of at most 254 (`include/openthread/dataset.h`), the code's letters
(`src/core/meshcop/meshcop.hpp`, `JoinerPskd`), one board at a time that adds others and its 50 seconds
(`src/core/meshcop/meshcop_leader.cpp`), an IPv6 message of at most 1280 bytes less 56 of headers (8 of them only in
one to every board, which OpenThread drops when it is longer), and its own ports (`src/core/thread/mle_types.hpp` and
`tmf.hpp`). The times above were measured on OpenThread's simulated radio, with OpenThread's own settings
([Tests](../contributing/tests.md#openthreads-simulated-radio-thread)). The groups' addresses are RFC 4291's and RFC 7346's,
the address's text is RFC 5952's. What works beside Wi-Fi and Bluetooth LE is ESP-IDF 6.1.1's
`docs/en/api-guides/coexist.rst`.

ChipSharp's repository has no code of OpenThread's in it. A program that uses Thread has. On the nRF52840: [Whose code is in
it](#whose-code-is-in-it). On the ESP32-C6: ESP-IDF's copy is built into its image,
and its licence asks whoever gives the image to others to give its notice along (`components/openthread/openthread/LICENSE`).
