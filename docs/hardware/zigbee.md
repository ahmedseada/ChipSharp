# Zigbee

```csharp
var lamp = Zigbee.AddDevice(ZigbeeDevice.OnOffLight);           // what this board is
while (!Zigbee.Join())                                          // the network it keeps, or one open to new devices
    Console.WriteLine($"no network yet: {Zigbee.Error}");

while (true)
{
    if (Zigbee.TryReadChange(out var change))                   // someone switched the lamp
        Pin.Write(LedPin, change.Value != 0);
}
```

Zigbee is the radio network of many homes' lamps, sockets and sensors, over an IEEE 802.15.4 radio (the one Thread uses). A
board becomes one or more of its standard devices, so the home's app shows and switches it as it does a bought one.

**A board cannot make a Zigbee network, only join one.** Something else runs it: a USB coordinator on a computer, or a smart
home's hub that speaks Zigbee.

**Where it runs**: the PC so far, `-t host` and `host-c`, on Windows and on Linux, as a stand-in: nothing is on the air, a
script plays the network, and a trace says what the program did and what came of it ([On the PC](#on-the-pc)). The ESP32-C6's
radio comes later. **Not yet tried on a real board.** On every other target `chipsharp check` refuses it:

```
ChipSharp.Hardware.Zigbee needs an IEEE 802.15.4 radio that ChipSharp drives, and the target 'pico' has none: 2 places in Program.Main() (IL_0001 and IL_000d). Zigbee runs on the PC (-t host) so far, as a stand-in whose network a script plays; the ESP32-C6's radio comes later (docs/hardware/zigbee.md).
```

It is native code's only: a build for the interpreter (`host-vm`, or `--engine interpreter`) refuses it too.

## Join with a code when you can

A Zigbee network has one key, and sends it to each new device. There are two ways in:

- **`JoinWithCode`** uses an *install code*: a random number that only this board and whoever runs the network know. The key
  travels encrypted with it. **Prefer this one.**
- **`Join`** needs no code: the network must be open to new devices just then ("permit join" in most apps). **The key then
  travels under a key that everyone knows, so whoever listens at that moment has it**, and can read and switch everything in
  the network from then on. Keep the network open only as long as you need.

The code never belongs in a program's source. Make one on the board, print it once with the board's address, and enter both
where the network is run:

```csharp
static void JoinNew()
{
    Span<char> code = stackalloc char[Zigbee.CodeLength];
    Zigbee.CreateCode(code);
    Console.Write($"address {Zigbee.Address}, code ");
    foreach (var digit in code)
    {
        Console.Write(digit);
    }

    Console.WriteLine();
    while (!Zigbee.JoinWithCode(code))
    {
        Console.WriteLine($"no network yet: {Zigbee.Error}");
    }
}
```

The code is needed once: the board keeps the network, `HasNetwork` is `true` after a restart, and `Join` is enough.
`JoinWithCode` is `false` while the board keeps a network (`AlreadyHasNetwork`): call `Forget` first to give it another one.

`chipsharp check` warns where `JoinWithCode` gets a text written in the program. The warning does not repeat the code, and the
program still builds:

```
warning: Zigbee.JoinWithCode gets an install code written in the program: 1 place in Program.Main() (IL_0017). Every board with this program then has the same code, and whoever has the program knows it and can read the network's key when the board joins. Make each board its own with Zigbee.CreateCode, or type its label's in once at the console (after that the board keeps the network: Zigbee.HasNetwork).
```

**The flash is not encrypted.** Whoever holds a board can read the network's key out of it. `Forget` the network before you
give a board away.

## The members

| Member | What it does |
|---|---|
| `AddDevice(kind)` | Gives the board one more device, before the first `Join`: its number, from 1. At most 8 (`MaxDevices`) |
| `HasNetwork` | `true` when the board keeps a network, from this run or before a restart |
| `Join(role = EndDevice, timeoutMilliseconds = 60_000)` | Joins the network the board keeps: `true` once it is in. When it keeps none: one that is open to new devices, and keeps it. Again with another role changes the role |
| `JoinWithCode(code, role = EndDevice, timeoutMilliseconds = 60_000)` | Joins a network that knows this install code, and keeps it |
| `CreateCode(code)` | Writes a new install code into a span with room for `CodeLength` (36) characters |
| `Address` | This board's own address, from the factory: whoever runs the network enters it with the code |
| `Forget()` | Leaves the network and forgets it for good |
| `Leave()` | Turns the radio off; the board keeps the network, so `Join` comes back |
| `State` | `Off`, `Searching` or `Connected` (`ZigbeeState`) |
| `IsConnected` | `true` while the board is in its network |
| `Report(device, attribute, value)` | Says what a value of a device is now: `true` once the news is on its way |
| `TryReadChange(out change)` | The next value the network changed: its `Device`, `Attribute` and `Value`. It does not wait |
| `Error` | Why the last call was `false` (`ZigbeeError`) |

The devices and their values, each a whole number:

| `ZigbeeDevice` | `OnOff`: 0 or 1 | `Level`: 0 to 254 | `Temperature`: hundredths of a degree Celsius |
|---|---|---|---|
| `OnOffLight` | yes | | |
| `DimmableLight` | yes | yes | |
| `Outlet` | yes | | |
| `TemperatureSensor` | | | yes: 2150 is 21.5 °C |

- **When `Join` is `false`** the time ran out (`Timeout`). A board that keeps a network goes on looking for it, and
  `IsConnected` says when it is in. One that keeps none stops looking, and its radio is off.
- **A board that loses its network looks for it by itself.** When the network removes the board, it keeps none any more:
  `HasNetwork` is `false` and `State` is `Off`.
- **A role** is what the board does for the others. `SleepyEndDevice` has its radio off most of the time, for a battery, so
  changes reach it late. `EndDevice` listens always. `Router` passes messages on too: for a board with a power supply. A
  router counts itself in the network it keeps, even when nobody else is in reach.
- **Only the newest value counts**, whoever changed it. There is no queue to run full: when someone switches a lamp on and off
  before the program looks, it reads one change, to 0. `Report` drops an older change of the same value that still waits.
  Several values changed at once come one after the other, in no order that means something.
- **The program makes a change real.** `TryReadChange` says that the lamp should be on; the network knows already, so no
  `Report` is needed for it. `Report` is for what happens at the board: a button, a measurement.
- **`true` from `Report` is not "arrived".** `false` with `NotConnected` still sets the value: the network can read it once the
  board is in. `false` with `Busy` means there was no memory for the message: report the value again a little later.
- **Values start** as off, a level of 254, and a temperature that is not known yet. The board forgets them at a restart.
- **An install code** has 16, 20, 28 or 36 hex digits; `CreateCode` makes the longest. Spaces, hyphens and colons in it are
  skipped, and either case is fine. Its last four digits check the others, so a typing mistake is `BadCode` before the radio is
  on. `CodeRefused` means that a network answered and has another code for this board, or none.
- **Add the devices in the same order** after each restart, and keep their kinds: a network asks a board what it is when it
  joins, and does not ask again. After a change, `Forget` the network and join it anew.
- **No heap** is needed, and no interrupt handler can call any of it: `chipsharp check` says so.

**Mistakes that stop the program**, with the message .NET's exception would have: a role, timeout or value outside its
limits, a span too small for `CreateCode`, a device or a value of it that is not there, a device added after the first `Join`,
a ninth one, and a `Join` with none:

```
Unhandled exception. System.InvalidOperationException: A board joins a Zigbee network as a device, and this one has none: call Zigbee.AddDevice first.
```

What a person typed is no such mistake: a wrong code gives `false` and `BadCode` or `CodeRefused`.

`ZigbeeAddress` is 8 bytes. `Console.WriteLine(address)` and `$"{address}"` print it as eight pairs of hex digits between
colons, with no heap; `==` and `!=` compare two. It works on .NET too, and on any chip.

## On the PC

`-t host` and `host-c` have `Zigbee` as a stand-in (`"zigbee": true` in `host.json`;
`src/ChipSharp.Runtime.Windows/chipsharp_zigbee_windows.c`, the same file on Windows and on Linux). What the program sees of
the network, the waits, the values and the codes' check are the code the chips will run
(`src/ChipSharp.Runtime.Shared/chipsharp_zigbee.c`). It shows that a program's own logic works. It shows nothing of a radio:
no range, no lost messages, and no real times.

- **Two environment variables**, read at the program's first call of a member other than `AddDevice` and `Error`:
  `CHIPSHARP_ZIGBEE_SCRIPT` names the network's script, `CHIPSHARP_ZIGBEE_TRACE` the trace file, made anew each run (what was
  in that file is gone). Without a script no network is in reach, and `Join` ends with its timeout. Without a trace nothing is
  written anywhere. The trace cannot be the script: the program stops before it touches the file.
- **The clock is the stand-in's own**, in milliseconds from 0. `State`, `IsConnected` and `TryReadChange` each move it 1 ms
  on, and `Join` and `JoinWithCode` move it on while they wait, so a wait of a minute is over at once. Nothing else moves it,
  not `Timing`'s delays either. So a program and its script give the same trace however busy the PC is.
- **The board starts with no network**, as a new one does, unless the script says `keep`: the PC remembers nothing from one
  run to the next. `CreateCode` makes the same code in every run, and `Address` is always the same one.
- **The script** has one step a line, `<ms> <step> [arguments]`, the times from 0, each at least the one before; an empty
  line, or one that starts with `#`, is skipped:

  | Step | What happens |
  |---|---|
  | `keep` | only at 0: the board keeps a network from an earlier run, as after a restart |
  | `up` | the network is in reach |
  | `down` | it is not any more: an end device looks for it again |
  | `open`, `close` | it lets in new devices without a code; it does not any more |
  | `accept <code>` | it knows this install code, and lets in the board that has it; another code is refused |
  | `set <device> onoff <0 or 1>`, `set <device> level <0 to 254>` | someone switches or dims a device of this board |
  | `read <device> onoff`, `level` or `temperature` | the network reads a value: the trace shows it |
  | `remove` | the network removes the board |
  | `end` | the program ends there, exit code 0, as when its `Main` returns (programs that listen loop forever) |

- **The trace** has one line for each event, `<ms> <event>`, written as it happens: the board's devices, what the program did
  (`join as an end device`, `report 2 temperature 2150`, `leave`, ...), what came of it (`state connected`), and `network ...`
  for each step of the script. A step that did not reach the board says `dropped (not connected)`; one for a value the device
  does not have says `refused`. **Codes never show in it**, only how long they are.
- **When the script is wrong**, the program stops before the trace is made, with the line's number, the line and the reason:

  ```
  Unhandled exception. System.FormatException: Line 1 of the Zigbee network's script (CHIPSHARP_ZIGBEE_SCRIPT), "5 connect", is not a step: there is no step "connect" (the steps are keep, up, down, open, close, accept, set, read, remove and end).
  ```

This program is a lamp with a thermometer; `JoinNew` is the method above:

```csharp
var lamp = Zigbee.AddDevice(ZigbeeDevice.DimmableLight);
var sensor = Zigbee.AddDevice(ZigbeeDevice.TemperatureSensor);
if (Zigbee.HasNetwork)
{
    Zigbee.Join();
}
else
{
    JoinNew();
}

Console.WriteLine($"in the network: {Zigbee.IsConnected}");
Zigbee.Report(sensor, ZigbeeAttribute.Temperature, 2150);       // 21.5 degrees, a real board's measured
while (true)
{
    if (Zigbee.TryReadChange(out var change) && change.Device == lamp)
    {
        Console.WriteLine($"{change.Attribute} is {change.Value}");     // a real board drives its lamp's pin here
    }
}
```

With this script, `network.txt`:

```
# someone enters the board's code, and the network lets the board in
0 up
50 accept 436869705368617270277320636F6465776D
60 set 1 onoff 1
60 set 1 level 40
70 read 2 temperature
80 down
90 up
100 end
```

run on Windows as

```
set CHIPSHARP_ZIGBEE_SCRIPT=network.txt
set CHIPSHARP_ZIGBEE_TRACE=trace.txt
chipsharp build bin\Release\net10.0\Lamp.dll -t host
chipsharp-output\host\Lamp.exe
```

it prints

```
address 02:43:53:48:41:52:50:01, code 436869705368617270277320636F6465776D
in the network: True
OnOff is 1
Level is 40
```

and `trace.txt` holds

```
0 network up
0 device 1 dimmable light
0 device 2 temperature sensor
0 join as an end device with a code of 36 digits
0 state searching
50 network accept a code of 36 digits
50 network took the code
50 state connected
51 report 2 temperature 2150
60 network set 1 onoff 1
60 network set 1 level 40
70 network read 2 temperature is 2150
80 network down
80 state searching
90 network up
90 state connected
100 end
```

## Where the facts come from

The devices are the ones of Zigbee's Home Automation profile, and the values are the Zigbee Cluster Library's: `OnOff`,
`CurrentLevel` (255 is no level there) and `MeasuredValue` (hundredths of a degree, -27315 to 32767). An install code's
lengths and its checksum are the Base Device Behavior specification's; its four example codes are among the tests. The way
the radio's software behaves was read from the headers and examples of Espressif's esp-zigbee-lib 2.1.1 (Apache-2.0), which
the ESP32-C6 will use. None of its code is in ChipSharp yet.
