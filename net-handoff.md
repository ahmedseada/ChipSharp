# Networking on ChipSharp: the handoff

Written 2026-12-22 by **net-preparer** for the coordinator and the implementers N1 to N5 (and the wave's test agent).
Main was **4e2ba1f** when the work started and is **5d7ce709** now (Wi-Fi E3 merged). Nothing was committed. A probe
worktree exists at `D:\Projects\Embedded\ChipSharp-worktrees\net-prep` (branch `net/prep`, no commits): its untracked
`probe-idf\` is a plain ESP-IDF app used only for the measurements below; the coordinator may remove it.

Sources are named like this: **[P]** = my probe (raw output in
`C:\Users\a.seada\AppData\Local\Temp\claude\s\126724014184\scratchpad\net-probe-results.txt`, app
`D:\Projects\Embedded\ChipSharp-worktrees\net-prep\probe-idf\main\main.c`, driver
`C:\Users\a.seada\AppData\Local\Temp\claude\s\126724014184\scratchpad\net-probes\scripts\net-qemu-driver.py`);
**[IDF]** = ESP-IDF v6.1.1 at `D:\Tools\esp-idf\esp-idf-v6.1.1` (paths below are under `components\`); **[AT]** =
Espressif's ESP-AT docs: "TCP/IP AT Commands" (latest, esp32:
https://docs.espressif.com/projects/esp-at/en/latest/esp32/AT_Command_Set/TCP-IP_AT_Commands.html), "AT Command Set"
(the "AT Messages" table: .../AT_Command_Set/index.html) and the ESP8266 release v2.2.0.0 page
(https://docs.espressif.com/projects/esp-at/en/release-v2.2.0.0_esp8266/AT_Command_Set/TCP-IP_AT_Commands.html);
**[MQTT]** = OASIS MQTT Version 3.1.1, OASIS Standard, 29 October 2014
(https://docs.oasis-open.org/mqtt/mqtt/v3.1.1/os/mqtt-v3.1.1-os.html); RFCs by number; `path:line` = the repo at main.
Read with the common brief (`wave-common-brief.md`); its rules bind everything here.

---

## 0. In one page

- **What**: TCP client and server, UDP, DNS on the chip's own IP stack (`ChipSharp.Hardware.Net`, socket numbers, spans,
  timeouts, no heap), one interface for every network part (`ChipSharp.Components.INetwork`, used through struct
  generics as `IWifi` is), three backends now (the PC's Winsock, ESP-IDF's lwIP on the ESP32-S3 and ESP32, an ESP-AT
  modem on any UART) and the W5500 later; HTTP/1.1, MQTT 3.1.1 and SNTP clients in Components, in plain C# over
  `INetwork`, so they run over every backend; Wi-Fi access point and ESP-NOW designed for the same round.
- **Proven today in QEMU** [P]: a program in Espressif's QEMU reaches servers on the PC at **10.0.2.2** (slirp's host
  alias: the PC's 127.0.0.1), TCP and UDP both ways, and the PC reaches the program's servers through **hostfwd**; DNS
  through a stand-in on the PC's 127.0.0.1:53 works once lwIP's server is 10.0.2.2, while slirp's own DNS (10.0.2.3)
  resolved nothing here. Sockets and DNS cost **+27.5 KB** of flash and +1.3 KB of static RAM on the S3; a TLS client
  costs **+159 KB** of flash and **25-32 KB of heap per connection**.
- **Recommendation on TLS**: not in this round. A round of its own (N6) after this one, for the three backends (§3).
- **The split** (§9): **N1 step 0** (one interface commit with the whole wave's contract surface, merged first), then
  **N1** (the shared C core, the PC's backend, the checks), **N2** (lwIP on ESP-IDF), **N3** (ESP-AT), **N4** (HTTP, MQTT,
  SNTP), **N5a** (access point and ESP-NOW: API, PC stand-ins, checks) all at once; **N5b** (their ESP-IDF glue) after N2.
  Then the test agent (§8).

### Decisions I need from the coordinator (my recommendation first)

1. **The class name**: one static class `ChipSharp.Hardware.Net` (recommended; one class means an ESP-AT alias
   `using Net = ChipSharp.Components.EspAt;` works as `using Wifi = ...` does), or `Network` (clashes with Wifi.Connect's
   `network` parameter, the Wi-Fi network's name), or `Sockets`.
2. **Socket handles are `int` numbers** (0 to `Net.MaxSockets - 1`, -1 for none), as `Uart` ports and `Ble`
   characteristics are (recommended), not handle structs: a struct with methods would bind to one backend.
3. **TLS later** (N6, own round), recommended (§3).
4. **The MQTT test broker**: MQTTnet as a pinned NuGet package of the test project, in-process, plus a tiny stand-in of
   our own for faults (recommended); or only our stand-in; or mosquitto, which ships for Windows only as an NSIS
   installer (the owner's rule forbids installers; 7-Zip could unpack it, but it is not a portable archive).
5. **On the PC a server listens on 127.0.0.1 only** unless `CHIPSHARP_NET_LISTEN=any` (recommended): listening on every
   interface makes Windows Defender Firewall pop its dialog for each new test program.
6. **`CONFIG_LWIP_SO_RCVBUF=y` in every Wi-Fi program of a board** (recommended: `Net.Available` is lwIP's FIONREAD,
   which needs it: [IDF] `lwip/lwip/src/api/sockets.c:3838-3889`; one configured ESP-IDF build for programs with and
   without Net). A Wi-Fi program without Net may then differ by lwIP's receive accounting: N2 measures it and says so,
   as E3 did for its partition table.
7. **ESP-AT needs passive receive mode** (`AT+CIPRECVTYPE=5,1`, else `AT+CIPRECVMODE=1`): a modem that has neither
   says `NetError.NotSupported` for networking (its Wi-Fi join still works). Passive mode is what keeps an Uno's 256-byte
   serial buffer from overflowing (§4.3).
8. **QEMU network tests run without `-icount`** (real time), as my probe did: with `-icount ... sleep=off` (the harness's
   default, `tests/ChipSharp.Tests/Qemu/EspQemu.cs:36,109`) an idle guest skips to its next timer, so a timeout can expire
   before a server in another thread of the test process answers.
9. **The `openeth` network (QEMU only) points DNS at the gateway** (10.0.2.2, the PC's 127.0.0.1:53) once it has its
   address, so tests resolve names hermetically (§4.2).
10. **The access point is its own class `WifiAccessPoint`** (not members of `Wifi`) with its own capability: an AP
    function named `ChipSharp_Runtime_Wifi...` would make `EspIdfRules.Lets(target, Wifi)` false on every ESP32 board
    until the AP glue exists (`src/ChipSharp.Frontend/Analysis/EspIdfRules.cs:99-112` requires every function of the
    prefix), and Wifi would be refused there.
11. **N5 in two halves** (N5a now, N5b after N2), and **step 0 carries N5's contract entries too**, so that N5 edits no
    shared contract file (§9).

---

## 1. What exists, and what the probe showed

### 1.1 In the repo

- `ChipSharp.Hardware.Wifi` (Connect, IsConnected, Address, Disconnect) and `IpAddress` (a uint, first byte highest,
  prints with no heap): `src/ChipSharp.Hardware/Wifi.cs`, `IpAddress.cs`; the Library's substitutes
  `src/ChipSharp.Library/Wifi.cs` (argument checks, UTF-8 on the stack, `ChipRuntime.WifiConnect(in name[0], ...)`) and
  `IpAddress.cs` (a `[Substitute]` struct: structs and enums are substituted as classes are, e.g. `BleAccess`).
- `IWifi` with `WifiRadio` (no fields, forwards to Wifi) and `EspAtCore<TPort> : IWifi` (stateful, taken by `ref`),
  `EspAt` (static, `private static EspAtCore<UartPort> _modem`): `src/ChipSharp.Components/IWifi.cs`, `EspAt.cs`.
  `EspAtParser` parses replies byte by byte from a word table, and its own remarks expect "a data connection's
  `SEND OK`, `CLOSED`, `+IPD,`" as more entries (`EspAtParser.cs`, remarks). `ISerialPort` is `src/ChipSharp.Components/UartPort.cs:11`.
- The contract: `HardwareContract.Functions` (`src/ChipSharp.Abstractions/HardwareContract.cs:150-389`): `Call` (a handler
  may call it) and `Wait` (it may not), a guard capability, `Interpreter = false` for everything since ABI 3. The
  Wi-Fi four are lines 310-317.
- The PC: target `host` (`targets/board/host.json`: `"wifi": true`, `"ble": true`, freestanding C with no C runtime;
  `"link.imports"` lists each DLL function, and "a program imports only the functions it calls"). `host-c` and
  `host-vm` inherit it. Runtime `src/ChipSharp.Runtime.Windows/WindowsX64Runtime.cs` adds `chipsharp_wifi.c` when the
  target has "wifi" (line 154) and the BLE core plus its stand-in when it has "ble" (155-157).
- **The model for a shared C core**: Bluetooth LE's `src/ChipSharp.Runtime.Shared/chipsharp_ble.c` (freestanding, no
  heap, static tables; "the port" is eleven functions each runtime defines: lines 46-112) and its PC stand-in
  `src/ChipSharp.Runtime.Windows/chipsharp_ble_windows.c` (a scripted phone, `CHIPSHARP_BLE_SCRIPT`, a trace,
  `CHIPSHARP_BLE_TRACE`).
- **The ESP-IDF build** (`src/ChipSharp.Abstractions/EspIdfBuild.cs`): a program that reaches a feature
  (`EspIdfFeature(Name, FunctionPrefix, HardwareClass, Components)`, `Features = [Wifi]`) is built as an ESP-IDF app;
  `UsedBy` looks at the TIR externals' prefix, the check (`EspIdfRules.Reached`) at the class called. The runtime
  (`src/ChipSharp.Runtime.EspIdf/EspIdfXtensaRuntime.cs`) adds each glue file **for every program of the target** whose
  variant has the capability, so programs with and without a part share one configured ESP-IDF build (`Glue`, `Components`
  and `Sdkconfig`, lines 210-306 at 5d7ce709). `espidf_wifi.c` starts the netif once (`start_once`), and `espidf_xtensa.c`
  already has `can_wait()` (line 158 at 5d7ce709: not in an ISR, interrupt level 0, scheduler running).
- **The checks**: `WifiRules` (refuses Wifi without "wifi" or an ESP-IDF block that lets it; names the radio a chip has;
  the modem hint), `EspIdfRules` (what an ESP-IDF build lacks), the handler rule (`Interrupts.Waits`,
  `src/ChipSharp.Frontend/Interrupts.cs:80-98`, and its messages, `WholeProgramPass.Interrupts.cs:142-160`), all wired in
  `WholeProgramPass.cs:103-109`.
- **The interpreter**: nothing to do. A Wifi program builds and runs on `host-vm` today ([P]: `chipsharp build -t
  host-vm` of a Wifi program, then `WifiVm.exe` printed `True` and the PC's address): an interpreter build gets a native
  thunk for each external it calls (`src/ChipSharp.Backend.Vm/VmGlue.cs`), and only a firmware for live upload refuses an
  external that is not in ABI 3's list (VmGlue.cs:102-104, its own message). Networking is the same: `Interpreter =
  false` on every new function, nothing else.
- **No simulator models an ESP-AT modem**: `tools/rp2040-sim/devices` has I2C, SPI and pin devices; UARTs only get
  scheduled bytes (`--send`, `tools/rp2040-sim/run.mjs:14`; avr-sim's `--send`, `tools/avr-sim/run.mjs:18`). Today's
  ESP-AT proof is a .NET model (`tests/ChipSharp.Tests/Components/EspAtModem.cs`) and scripted replies on the simulated
  Pico (`tests/ChipSharp.Tests/Pico/EspAtSimulatorTests.cs`).
- What else runs now: `w2/wifi-gaps` edits `targets/board/host.json` and `src/ChipSharp.Runtime.Windows/chipsharp_clock.c`
  (two-line conflicts with N1's `host.json`; merge it before N1's last commit, or resolve at merge).

### 1.2 The probe (ESP-IDF v6.1.1, QEMU esp32s3, open_eth, no -icount) [P]

| What | Result |
|---|---|
| TCP client to 10.0.2.2:P (a PC server on 127.0.0.1:P) | connected in 21 ms; the echo read back; FIONREAD 5; after the PC closed, readable and `recv` 0 |
| TCP to a PC port where nothing listens | **a timeout** (10 s), not a refusal: slirp never answers it |
| TCP to 10.0.2.99 (no host) | a timeout (3 s) |
| UDP to 10.0.2.2:P and back | works; the reply's source is 10.0.2.2:P; the PC sees 127.0.0.1 |
| A server in the program, the PC as client | `hostfwd=tcp:127.0.0.1:H-:8080` and `hostfwd=udp:127.0.0.1:H2-:8081` both work; the program sees the PC as 10.0.2.2 |
| DNS through slirp (10.0.2.3) | `example.com` failed after 7,022 ms (EAI_FAIL, 202) |
| DNS through a stand-in on the PC's 127.0.0.1:53 | after `dns_setserver(0, 10.0.2.2)`: a name in 14 ms; NXDOMAIN in 7 ms, **also EAI_FAIL (202)** |
| TLS 1.2 client (mbedTLS 4, P-256 certificate, verify on) | handshake 613 ms in QEMU; 25,512 B of heap at setup, peak 31,560 B; ESP-IDF's 3,584-byte main stack overflowed in the handshake, 16 KB was enough |

Two traps found on the way: port **17001 is held by a Windows service** on this PC (`mpdwsvc`, 0.0.0.0:17001), so the
guest's "connect" reached it; tests must use ports the OS gives (bind to port 0), never fixed ones. And a connect to a
closed **127.0.0.1** port on Windows is refused only after **2,062 ms** (Windows retries the SYN) [P].

---

## 2. The API

### 2.1 ChipSharp.Hardware: the chip's own IP stack

One static class, `Net`, the members below (all heap-free; on .NET each throws `PlatformNotSupportedException` through
`ChipOnly.Method`, as Wifi's do). Socket numbers are 0 to `MaxSockets - 1`; -1 means "none" and `Error` says why.

```csharp
public static class Net
{
    // names
    public static IpAddress Resolve(string host, int timeoutMilliseconds = 10_000);   // None when it failed
    // TCP
    public static int Connect(string host, int port, int timeoutMilliseconds = 10_000); // socket, or -1
    public static int Connect(IpAddress address, int port, int timeoutMilliseconds = 10_000);
    public static int Listen(int port);                                               // a listener, or -1
    public static int Accept(int listener, int timeoutMilliseconds = 0);              // a new socket, or -1
    public static int Write(int socket, ReadOnlySpan<byte> data, int timeoutMilliseconds = 10_000); // bytes taken
    public static int Read(int socket, Span<byte> buffer, int timeoutMilliseconds = 0); // >0 bytes, 0 none in time, -1 the end
    public static int Available(int socket);                                          // bytes a Read gives without waiting
    public static bool IsConnected(int socket);
    public static IpEndPoint Remote(int socket);                                      // the peer; a UDP socket's last sender
    // UDP
    public static int OpenUdp(int localPort = 0);                                     // 0: any free port
    public static bool Send(int socket, IpEndPoint to, ReadOnlySpan<byte> datagram);
    public static int Receive(int socket, Span<byte> buffer, out IpEndPoint from, int timeoutMilliseconds = 0);
    // both
    public static void Close(int socket);                                             // nothing for -1
    public static NetError Error { get; }                                             // why the last call failed
    public static int MaxSockets { get; }                                             // 8 on the PC and ESP-IDF
}
```

New types beside it (all in ChipSharp.Hardware, each with a Library `[Substitute]`, as `IpAddress` and `BleAccess`):

- `readonly struct IpEndPoint(IpAddress Address, int Port)`: 8 bytes; `Console.WriteLine(endPoint)` prints
  `10.0.2.2:8080` with no heap; `ToString`, `TryFormat` as IpAddress's.
- `enum NetError : byte { None, Timeout, NotFound, Refused, Unreachable, Closed, NoNetwork, NoSocket, InUse,
  NotSupported, Failed }` (the C core uses the same numbers, 0 to 10).
- `IpAddress` gains `Loopback` (127.0.0.1), `Broadcast` (255.255.255.255) and `TryParse(string text, out IpAddress
  address)` (four decimal numbers 0-255 between dots), in Hardware and in the Library's substitute.

What each member does, exactly (the doc page and the test agent use these words):

| Member | Behaviour |
|---|---|
| `Resolve` | A dotted address (`"10.0.2.2"`) is parsed with no network call. Otherwise the name's first IPv4 address, waiting at most the timeout. `IpAddress.None` with `NotFound` (no such name), `Timeout`, or `NoNetwork`. |
| `Connect(host, ...)` | `Resolve`, then `Connect(address, ...)` in what is left of the time; the error of the step that failed. |
| `Connect(address, ...)` | A new socket when the connection is made within the timeout; -1 with `Timeout`, `Refused`, `Unreachable`, `NoNetwork` or `NoSocket` (all `MaxSockets` in use). |
| `Listen` | A listener on the port (every interface on a chip; 127.0.0.1 on the PC, §2.4); -1 with `InUse` or `NoSocket`. It counts as one socket. |
| `Accept` | The next waiting connection as a new socket, waiting at most the timeout (0: only one already waiting); -1 with `Timeout` (nothing came; the listener stays) or `NoSocket` (the connection waits in the backlog until a socket is free). |
| `Write` | Hands the bytes to the stack's send buffer, waiting while it is full, at most the timeout: returns how many it took, all of them unless the time ran out (`Timeout`) or the connection ended (`Closed`). Taken is not delivered: the peer's acknowledgement is not awaited (as ESP-AT's `SEND OK`, [AT] AT+CIPSEND). |
| `Read` | The bytes that are there, at most the buffer's length, waiting at most the timeout for the first: the count (>0); **0** when none came in time (`Timeout`, also for a timeout of 0); **-1** when nothing more will come: the peer closed and every byte it sent was read (`Closed`), or a reset (`Closed`). |
| `Available` | Bytes a Read returns now without waiting; for UDP, the bytes of every datagram waiting (Winsock's and lwIP's FIONREAD both count them all). |
| `IsConnected` | False once nothing more will come (the same moment Read returns -1), after `Close`, or for a listener or UDP socket. Bytes still waiting after the peer closed keep it true until read. |
| `Remote` | The peer of a TCP socket; a UDP socket's sender of the last datagram `Receive` returned; `IpEndPoint` 0.0.0.0:0 for a listener. |
| `OpenUdp` | A UDP socket on that local port (0: any); -1 with `InUse` or `NoSocket`. |
| `Send` | One datagram to `to`, true when the stack took it (UDP has no delivery: RFC 768). False with `NoNetwork` or `Failed`. A datagram above 1,472 bytes is refused by the Library (an Ethernet frame's 1,500 less 20 of IPv4 and 8 of UDP: no fragments). |
| `Receive` | The oldest datagram waiting (at most the timeout for one), cut to the buffer (the rest dropped, as `recvfrom` does); its sender in `from`; 0 with `Timeout` when none came. |
| `Close` | A TCP socket ends with a FIN (graceful: bytes already taken are still sent); the number is free again. -1, or a number already closed: nothing. |

**Mistakes that stop the program** (the Library checks them; a heapless program halts with the message, as `Wifi.Connect`'s
`Runtime.Throw` does): `host` null (`ArgumentNullException`, parameter `host`); a host of more than 253 bytes of UTF-8
(RFC 1035 2.3.4: 255 octets in the wire form, so 253 in dotted text) (`ArgumentException`); a port outside 1-65535
(`OpenUdp`: 0-65535) (`ArgumentOutOfRangeException`); a negative timeout, or 0 for `Connect` and `Resolve`
(`ArgumentOutOfRangeException`); a datagram above 1,472 bytes (`ArgumentException`). The C core stops the program
(`chipsharp_fail`, as the BLE core does) for a socket number that is not open (`InvalidOperationException`: "Net: socket
3 is not open.") and for one of the wrong kind ("Net.Accept: socket 2 is not a listener.", "Net.Read: socket 4 is a UDP
socket: use Net.Receive.", and so on). N1 fixes the words and reports them.

### 2.2 The contract (step 0 writes it)

A section "Networking" in `HardwareContract.Functions`, guard **"net"**, every function `Wait` (not reentrant) and
`Interpreter = false`; the C names below, the C# side `ChipSharp.Library.ChipRuntime.Net...`:

| C function | Returns | Parameters |
|---|---|---|
| `ChipSharp_Runtime_NetResolve` | U32 (0: failed) | `host` Bytes, `host_count` I32, `timeout` I32 |
| `ChipSharp_Runtime_NetConnect` | I32 | `address` U32, `port` I32, `timeout` I32 |
| `ChipSharp_Runtime_NetListen` | I32 | `port` I32 |
| `ChipSharp_Runtime_NetAccept` | I32 | `listener` I32, `timeout` I32 |
| `ChipSharp_Runtime_NetWrite` | I32 | `socket` I32, `data` Bytes, `count` I32, `timeout` I32 |
| `ChipSharp_Runtime_NetRead` | I32 | `socket` I32, `data` WritableBytes, `count` I32, `timeout` I32 |
| `ChipSharp_Runtime_NetAvailable` | I32 | `socket` I32 |
| `ChipSharp_Runtime_NetConnected` | I32 | `socket` I32 |
| `ChipSharp_Runtime_NetRemoteAddress` | U32 | `socket` I32 |
| `ChipSharp_Runtime_NetRemotePort` | I32 | `socket` I32 |
| `ChipSharp_Runtime_NetOpenUdp` | I32 | `local_port` I32 |
| `ChipSharp_Runtime_NetSend` | I32 (1/0) | `socket` I32, `address` U32, `port` I32, `data` Bytes, `count` I32 |
| `ChipSharp_Runtime_NetReceive` | I32 | `socket` I32, `data` WritableBytes, `count` I32, `timeout` I32 |
| `ChipSharp_Runtime_NetClose` | Void | `socket` I32 |
| `ChipSharp_Runtime_NetError` | I32 | — |
| `ChipSharp_Runtime_NetSockets` | I32 | — |

`Receive`'s sender is read after it with `NetRemoteAddress`/`NetRemotePort` (the contract has no pointer to an int).
Every name starts `ChipSharp.Runtime.Net`, which no existing function does, so it can be an `EspIdfFeature` prefix (§4.2).

### 2.3 ChipSharp.Components: one interface for every network part

```csharp
public interface INetwork      // Net's members, signature for signature, as instance members (as IWifi is Wifi's)
{
    IpAddress Resolve(string host, int timeoutMilliseconds = 10_000);
    int Connect(string host, int port, int timeoutMilliseconds = 10_000);
    int Connect(IpAddress address, int port, int timeoutMilliseconds = 10_000);
    int Listen(int port);
    int Accept(int listener, int timeoutMilliseconds = 0);
    int Write(int socket, ReadOnlySpan<byte> data, int timeoutMilliseconds = 10_000);
    int Read(int socket, Span<byte> buffer, int timeoutMilliseconds = 0);
    int Available(int socket);
    bool IsConnected(int socket);
    IpEndPoint Remote(int socket);
    int OpenUdp(int localPort = 0);
    bool Send(int socket, IpEndPoint to, ReadOnlySpan<byte> datagram);
    int Receive(int socket, Span<byte> buffer, out IpEndPoint from, int timeoutMilliseconds = 0);
    void Close(int socket);
    NetError Error { get; }
    int MaxSockets { get; }
}
```

- `NetStack : INetwork`: a readonly struct with no fields; each member is `Net`'s (the pattern of `WifiRadio`).
- `EspAtNet : INetwork`: a readonly struct with no fields; each member is the static `EspAt`'s (N3).
- `EspAtCore<TPort> : INetwork` too (it is stateful: code passes it by `ref`, as for IWifi).
- Later: `W5500<TSpi> : INetwork` (§4.4).

**The rule for protocol clients** (N4): `HttpClient<TNet>`, `MqttClient<TNet>` and `Sntp` keep the network struct by
value, so they are given a **stateless** one (`NetStack`, `EspAtNet`, later the W5500's, whose state is in the chip):
the state lives in the runtime, in EspAt's static modem, or in the hardware. ChipSharp has no ref fields (check refuses
them: `src/ChipSharp.Frontend/Analysis/Unsupported.cs:73`, "For now, keep references in parameters and locals"), so a
client cannot hold a `ref` to a stateful struct. A test on .NET gives a client `EspAtCore<FakePort>` by value, joined
first, and then talks only through the client, which owns that copy: that works too, and the docs say so.

### 2.4 The PC's listeners

On the PC `Listen` binds 127.0.0.1, unless the environment variable `CHIPSHARP_NET_LISTEN` is `any` (then every
interface). Reason: Windows Defender Firewall asks the user, in a dialog, the first time a program listens on a
non-loopback interface; the tests build a new program each time. (`GetEnvironmentVariableW` is already among host.json's
imports.) The doc page says how to serve other machines.

### 2.5 Event handlers and Interrupts.Off

- **Handlers**: every Net function is in `Interrupts.Waits` (step 0), so `chipsharp check` refuses each call in what a
  handler runs, with one message for the class: "an interrupt handler cannot use the network (ChipSharp.Hardware.Net)";
  hint: "Every member of Net waits for the network's stack or reads its state under the stack's lock, which a handler
  cannot do: set a static volatile field in the handler and call Net in Main." Reason, on ESP-IDF: lwIP's socket calls
  take a mutex and message the tcpip thread ([IDF] `lwip/lwip/src/api/sockets.c`, `api_msg`), which an ISR may not; the
  program's `[Interrupt]` methods run in ISR context there (docs/targets/esp-idf.md, "Serial ports, I2C and SPI in a Wi-Fi
  program"). Even `Available` and `IsConnected` go through the stack, unlike `Wifi.IsConnected`, which reads a static.
- **Interrupts.Off**: no static check can see an Off region, so the C core asks its port before any wait; on ESP-IDF the
  port answers from `can_wait()`'s test (`espidf_xtensa.c`), and the core stops the program: "System.InvalidOperationException:
  Net.Read waits for the network, which it cannot do while Interrupts.Off holds the interrupts off: call it after
  Interrupts.Restore." On the PC `Interrupts.Off` does nothing (`chipsharp_runtime.c:113-121`), so the PC never stops.
- **The pattern** the docs show: a handler sets a flag; Main calls `Net.Available` / `mqtt.Poll` in its loop; a timer
  event may count seconds for the program, never call the network.

---

## 3. TLS (HTTPS, MQTTS): recommended for a later round

Measured [P] on the S3, ESP-IDF v6.1.1 with its mbedTLS 4 (`MBEDTLS_MAJOR_VERSION=4`; the RNG is PSA's,
`psa_crypto_init()`), a TLS 1.2 client verifying a P-256 certificate:

| Cost | Value |
|---|---|
| Flash | **+159,312 B** over sockets alone (code +132.4 KB, constants +25.5 KB), openeth build. A Wi-Fi build already links part of PSA crypto for WPA (the study, 2.7: "PSA crypto 104 KB"), so less there: N6 measures |
| Heap per connection | 25,512 B at setup (ESP-IDF's defaults: `MBEDTLS_SSL_IN_CONTENT_LEN` 16384, `OUT` 4096: [IDF] `mbedtls/Kconfig:244-258`), peak 31,560 B in the handshake |
| Stack | the handshake overflowed 3,584 B (ESP-IDF's main task default, `esp_system/Kconfig:233-235`); the program's 16 KB was enough |
| Time | 613 ms in QEMU (not the chip's) |
| Roots of trust | ESP-IDF's certificate bundle (`CONFIG_MBEDTLS_CERTIFICATE_BUNDLE`, default y, `mbedtls/Kconfig:477-479`) is off in ChipSharp's builds because ESP-IDF makes it with the Python package `cryptography`, which setup does not install (docs/targets/esp-idf.md, "What the build does") |

Why later: (1) three different implementations for parity: mbedTLS on ESP-IDF, Windows' Schannel (SSPI in
`secur32.dll`, a large freestanding port with no headers) on the PC, and ESP-AT's `"SSL"` link type ([AT] AT+CIPSTART,
"SSL"), whose certificate check needs certificates flashed into the module (AT+CIPSSLCCONF auth modes 0-3); (2) a
certificate check needs the time, so SNTP comes first (this round); (3) setup gains `cryptography` for the bundle;
(4) 25-32 KB of heap per connection is a third of the S3's managed heap budget without PSRAM. Without verification TLS
is encryption without knowing who is at the other end, which ChipSharp should not offer as "secure". This round reserves
nothing in the interface: N6 adds members (e.g. `ConnectSecure(host, port, ...)`) to `Net` and `INetwork`, and every
implementer is ChipSharp's own.

---

## 4. The backends

### 4.1 The shared C core and the PC (N1)

**The core**: `src/ChipSharp.Runtime.Shared/chipsharp_net.c`, freestanding, no headers, no heap, as `chipsharp_ble.c`:

- the socket table: `CHIPSHARP_NET_SOCKETS` slots (8 unless the port defines it), each its kind (free, TCP, listener,
  UDP), its end seen, the port's handle (`__UINTPTR_TYPE__`: a Winsock SOCKET is 64 bits), the remote address and port;
- every member of §2.1/§2.2: the numbers checked (stops for a bad number or kind), the last error, deadlines on the
  port's millisecond clock, the dotted-address parse before any DNS, `Read`'s 0/-1/count rule, `IsConnected`'s rule,
  the backlog left alone when no slot is free, the interrupts-off stop;
- compiled by clang on the PC and by ESP-IDF's GCC 15.2 in the ESP-IDF build (it is glue there), so it must be clean
  under `-Wall -Wextra -Werror`.

**The port** (each runtime defines these; each returns 0 or more, or a negative `NetError` number; non-blocking always):

| Port function | What it does |
|---|---|
| `chipsharp_net_port_begin()` | the first use: WSAStartup on the PC; on ESP-IDF, `NoNetwork` until the Wi-Fi glue has started the network |
| `chipsharp_net_port_now()` | milliseconds, for the deadlines |
| `chipsharp_net_port_can_wait()` | 0 when called with the program's interrupts off (the core stops then) |
| `chipsharp_net_port_resolve(name, count, &address, timeout)` | a name's first IPv4 address, at most the timeout |
| `chipsharp_net_port_open(udp)` | a non-blocking socket |
| `chipsharp_net_port_connect(h, address, port)` | starts a connect: 0 done, 1 in progress |
| `chipsharp_net_port_wait(h, what, timeout)` | select on one socket for read, write or error: 1 ready, 0 time out |
| `chipsharp_net_port_result(h)` | SO_ERROR of a connect, as a NetError |
| `chipsharp_net_port_listen(h, port, loopback)` | bind and listen |
| `chipsharp_net_port_accept(h, &address, &port)` | a waiting connection's handle, non-blocking |
| `chipsharp_net_port_send(h, data, count)` | bytes taken now (0: the buffer is full) |
| `chipsharp_net_port_recv(h, data, count, peek)` | bytes, 0 at the peer's end, `-Timeout` for "none now" |
| `chipsharp_net_port_available(h)` | FIONREAD |
| `chipsharp_net_port_bind(h, port)`, `_sendto(...)`, `_recvfrom(..., &address, &port)` | UDP |
| `chipsharp_net_port_close(h)` | closesocket / close |

**The PC's port**: `src/ChipSharp.Runtime.Windows/chipsharp_net_windows.c` over Winsock 2, freestanding as
`chipsharp_wifi.c` is (its own declarations with `_Static_assert`s of the x64 offsets: `fd_set` is `{ u_int fd_count;
SOCKET fd_array[64]; }` (winsock2.h, FD_SETSIZE 64), `ADDRINFOA` (ws2def.h) with `ai_addr` at offset 32 on x64,
`sockaddr_in` as chipsharp_wifi.c's). host.json gains `"net": true` and `"ws2_32.dll": ["WSAStartup", "WSAGetLastError",
"socket", "closesocket", "connect", "bind", "listen", "accept", "send", "recv", "sendto", "recvfrom", "select",
"ioctlsocket", "getsockopt", "setsockopt", "getpeername", "getaddrinfo", "freeaddrinfo"]`; `WindowsX64Runtime.Startup`
adds `chipsharp_net.c` and `chipsharp_net_windows.c` when the target has "net". Facts for it:

- Winsock's errors map: WSAEWOULDBLOCK 10035 (in progress / none now), WSAECONNREFUSED 10061 → Refused, WSAETIMEDOUT
  10060 → Timeout, WSAENETUNREACH 10051 / WSAEHOSTUNREACH 10065 → Unreachable, WSAECONNRESET 10054 → Closed,
  WSAEADDRINUSE 10048 → InUse, WSAHOST_NOT_FOUND 11001 / WSANO_DATA 11004 → NotFound, WSATRY_AGAIN 11002 → Timeout
  (winerror.h; N1 cites the SDK header it reads).
- `getaddrinfo` has no timeout: on the PC `Resolve` waits as long as Windows does, and the doc says so ([P]: a missing
  name in 71 ms, `localhost` in 73 ms, offline it may take seconds).
- A refused connect to 127.0.0.1 takes about 2 s on Windows [P]: tests give `Connect` 5 s or more.
- On the PC `Net` works without `Wifi.Connect` (the loopback is always there): tests on an offline PC still pass.
- `MaxSockets` = 8.

### 4.2 ESP-IDF's lwIP on the ESP32-S3 and the ESP32 (N2)

Files: `src/ChipSharp.Runtime.EspIdf/espidf_net.c` (the port over lwIP), `sdkconfig.net`; edits to
`EspIdfXtensaRuntime.cs`, `espidf_wifi.c`, `espidf_xtensa.c`, `EspIdfBuild.cs`, `targets/chip/esp32s3.json`,
`targets/chip/esp32.json`, `NetRules.cs`.

- **The feature**: `EspIdfBuild.Net = new("net", "ChipSharp.Runtime.Net", "ChipSharp.Hardware.Net", [the same four
  components as Wifi])`, added to `Features`. A program that uses Net (with or without Wifi) is then built with ESP-IDF;
  the same components keep one configured build for Wifi-only and Wifi+Net programs (a REQUIRES that differs would make
  CMake configure again at each switch: 34-56 s, docs/targets/esp-idf.md, E1's measurement). The Wi-Fi glue file and
  `sdkconfig.wifi` go in when the features contain Wifi **or** Net (Net needs the network).
- **The capability**: `"net": true` in both chips' `"espIdf"."capabilities"`, so `EspIdfRules.Lets(target, Net)` is
  true; nothing changes in EspIdfRules (it is written over `Features`).
- **The glue**: `chipsharp_net.c` and `espidf_net.c` for every program of a target whose variant has "net" (as E1-E3's
  files), `"lwip"` in `IEspIdfRuntime.Components` for such a target, `sdkconfig.net` (`CONFIG_LWIP_SO_RCVBUF=y`) in
  `Sdkconfig` for such a target (decision 6).
- **lwIP facts** ([IDF] `lwip/Kconfig`, `lwip/port/include/lwipopts.h`): `CONFIG_LWIP_MAX_SOCKETS` default 10
  (Kconfig:137-140), so the core's 8 leave two; socket descriptors start at `LWIP_SOCKET_OFFSET = FD_SETSIZE - 10`
  (lwipopts.h:996; the probe's first socket was 54); TCP MSS 1440 (Kconfig:648-650), send buffer and receive window
  5,760 each (Kconfig:680-699); 16 active and 16 listening TCP PCBs, 16 UDP PCBs (Kconfig:599-617, 849-852);
  `SO_REUSEADDR` available (Kconfig:173-175; set it on listeners); `FIONREAD` only with `LWIP_SO_RCVBUF`
  (sockets.c:3838-3889). Non-blocking connect (`fcntl O_NONBLOCK`, `EINPROGRESS`, `select` for write, `SO_ERROR`),
  `select` on sockets and FIONREAD all ran in the probe [P].
- **DNS**: lwIP's `getaddrinfo` ignores any timeout (lwIP's own ~7 s with one server: `DNS_MAX_RETRIES` 4, timer 1 s,
  `lwip/src/include/lwip/opt.h:1171`, `dns.c:471,1184`; 7,022 ms in [P]) and gives the same `EAI_FAIL` (202) for "no
  such name" and "no answer" (`netdb.c:431`; [P]: 7 ms and 7,022 ms). So the port calls `dns_gethostbyname` under the
  tcpip core lock with a callback that sets an event-group bit, waits the caller's timeout, and calls a null answer
  before the time ran out `NotFound`; the callback writes only static state tagged with a query number (a late answer to
  an abandoned query is dropped).
- **The network must be up**: `espidf_wifi.c` exports `chipsharp_espidf_network_started()` (its `state > 0`), and the
  port's `begin` says `NoNetwork` before it, never calling lwIP before `esp_netif_init`. After that lwIP's own errors
  (EHOSTUNREACH when not joined) map to `Unreachable`/`NoNetwork`.
- **Interrupts**: `espidf_xtensa.c` exports `can_wait()` as `chipsharp_espidf_can_wait()` for the port.
- **openeth (QEMU only)**: after `IP_EVENT_ETH_GOT_IP` the glue sets the main DNS server to the gateway
  (`esp_netif_set_dns_info(..., ESP_NETIF_DNS_MAIN, gw)`: 10.0.2.2) (decision 9). The `wifi` network, the users' only
  one, takes DNS from the router's DHCP as now.
- **Threads and heap**: the program's task (core 1) calls lwIP's thread-safe socket API; lwIP runs on core 0 and takes
  ESP-IDF's heap; spans are lent for one call (send copies into pbufs, recv copies out), so no managed reference reaches
  ESP-IDF (the study's rule 2.4). `[Interrupt]` handlers and the timer event still run while a socket call waits
  (they are interrupts; the wait is a FreeRTOS block).
- **Limits**: 8 sockets; per busy connection up to ~11.5 KB of ESP-IDF heap in pbufs (the 5,760-byte window plus the
  5,760-byte send buffer) besides ~0.5 KB of PCB, netconn and socket.
- **QEMU** (`esp32s3` and `esp32` machines, a test board with `"espIdf": { "network": "openeth" }`): how a test talks to
  the PC is §8.2. The C3/C5/C6 (wave 2 D2) take the same files (no Xtensa code in them).

### 4.3 ESP-AT modems on any UART (N3)

Files: `src/ChipSharp.Components/EspAt.cs` (static networking members and `EspAtCore<TPort> : INetwork`),
`EspAtParser.cs` (new words), new `EspAtNet.cs`; `tools/rp2040-sim/devices/espat.mjs` and the `--uart` option in
`tools/rp2040-sim/run.mjs` and `tools/avr-sim/run.mjs` (§8.3).

Commands ([AT] unless said; each line ends in CR LF; a quoted string escapes `"`, `,` and `\` with a backslash, as
`EspAtCore.Quoted` already does; a command is at most 256 bytes, [AT] "AT Command Set"):

| INetwork | ESP-AT |
|---|---|
| `Open` (EspAt's, extended) | after `AT+CWQAP`: `AT+CIPMUX=1` (multiple connections; "can only be changed after all connections are disconnected"), `AT+CIPDINFO=1` (the sender in `+CIPRECVDATA`), passive receive: `AT+CIPRECVTYPE=5,1` ("5" = all links, the latest docs' example), else `AT+CIPRECVMODE=1` (ESP-AT v2.x for the ESP8266); neither → networking says `NotSupported` |
| `Resolve` | `AT+CIPDOMAIN="host"` → `+CIPDOMAIN:"1.2.3.4"`, `OK` (quotes optional: the parser's dotted tail already takes both) |
| `Connect` | a free link 0-4 ("ID of network connection (0~4)"), `AT+CIPSTART=<id>,"TCP","host",<port>` → `<id>,CONNECT`, `OK`; `ERROR` (and maybe `<id>,CLOSED`) → `Failed` (the modem does not say why unless `AT+SYSLOG=1`'s `+ERRNO:<n>`, which the parser may read). A start that ran out of the program's time leaves the modem busy: the existing `busy p...` handling and a `_starting` mark, as for joins (`JoinLimit`) |
| `Write` | `AT+CIPSEND=<id>,<n>` with n ≤ 2048 (the ESP8266 release's maximum; the ESP32's is 8192), `OK` then the prompt `>`, the n bytes, then `SEND OK` (taken by the modem's stack, "not ... sent to the opposite end"), `SEND FAIL` or `ERROR`; some versions say `Recv <n> bytes` first. Longer writes in pieces |
| `Read` | the modem keeps a link's data ("If the buffer is full, the socket transmission will be blocked for TCP/SSL connections"; 5,760 B by default) and says `+IPD,<id>,<len>` (total buffered; the next only after a read); `AT+CIPRECVDATA=<id>,<count>` → `+CIPRECVDATA:<actual_len>,"<ip>",<port>,<data>` (with CIPDINFO=1) then `OK`. The data's bytes go straight from the UART into the program's span: no buffer in RAM |
| `Available` | the last `+IPD` total less what was read since; `AT+CIPRECVLEN?` → `+CIPRECVLEN:<l0>,<l1>,<l2>,<l3>,<l4>` when unsure |
| `IsConnected` | `<id>,CONNECT` to `<id>,CLOSED`, and true while bytes still wait ("In case of disconnection, the buffered socket data will still be there ... until you send AT+CIPCLOSE") |
| `Close` | `AT+CIPCLOSE=<id>` → `<id>,CLOSED`, `OK` (an `ERROR` for a link already gone counts as closed) |
| `Listen` | `AT+CIPSERVERMAXCONN=<n>` (1-5, "before creating the server"), `AT+CIPSERVER=1,<port>`; ESP-AT has one server only ("Only one server can exist"), so its listener is socket number 5 and a second `Listen` is -1 with `NotSupported` |
| `Accept` | a `<id>,CONNECT` the program did not start is a client of the server: queued, handed out as socket `<id>`. Idle clients are closed after `AT+CIPSTO` (default 180 s; 0-7200) |
| `OpenUdp`/`Send`/`Receive` | `AT+CIPSTART=<id>,"UDP","<remote>",<remote port>,<local port>,2` (mode 2: the remote follows each datagram), started at the first `Send` with its destination; `AT+CIPSEND=<id>,<n>,"<host>",<port>` to a given peer; receive as `Read`, the sender from `+CIPRECVDATA`'s `"<ip>",<port>`. A UDP socket that receives before it ever sends needs a remote at CIPSTART: N3 tries `"0.0.0.0",0` on the model and the owner's module and documents what each firmware takes |

Parser words to add (one `EspAtReply` each, as its remarks foresee): `>` at a line's start with no line end;
`SEND OK`; `SEND FAIL`; `Recv ` + number; `+IPD,` + link, length (and, in active mode, `:` + data); `+CIPRECVDATA` with
`:` or `,` after it, a length, optional `"ip",port`, then a `,` or `:` after which **length raw bytes** follow (the core
reads them without the parser: they may hold CR and LF); `+CIPRECVLEN:` + five numbers; `+CIPDOMAIN:`; a digit and
`,CONNECT` / `,CLOSED` / `,CONNECT FAIL`; `ALREADY CONNECTED`; `+ERRNO:` + number; `link is not valid`; `DNS Fail`.

The old ESP8266 AT 1.x of many ESP-01s: its document (Espressif's "ESP8266 Non-OS AT Instruction Set", now behind
https://documentation.espressif.com/4a-esp8266_at_instruction_set_en.pdf, which did not load for me) has AT+CIPRECVMODE
and AT+CIPRECVDATA for TCP, reportedly answering `+CIPRECVDATA,<len>:<data>`; the parser takes both shapes, and the
owner's ESP-01S is the check (§9, real-board list). The owner's ESP-01S is on the buy list as "the ESP-AT modem driver"
(`D:\Projects\Embedded\buy-list.md:46`).

Limits: 5 connections (links 0-4) and one server; 2,048 bytes per CIPSEND piece; the modem's 5,760-byte buffer per
link; the UART's speed (115200 baud: ~11 KB/s for everything). RAM on the Uno: per link a state byte and a 16-bit count
(15 B), the server's port, the parser's few more fields: about +30 B over EspAt's 91 B today
(`docs/components/radio-parts.md:35`).

### 4.4 Later: the W5500 and native Ethernet (interface only)

- **W5500** (WIZnet, SPI): 8 hardware sockets with TCP/UDP in the chip, 16 KB of TX and 16 KB of RX buffer shared among
  them (2 KB each by default), `Sn_RX_RSR` (bytes received) and `Sn_SR` (status) per socket (W5500 datasheet v1.0.x,
  "Socket Registers"; the implementer cites the exact pages). It fits `INetwork` as `W5500<TSpi> : INetwork` over
  `ISpiDevice` (as `Rc522Core<TDevice>`): `Available` = Sn_RX_RSR, `IsConnected` = Sn_SR ESTABLISHED or bytes left,
  `Read`/`Write` through the socket buffers; `Listen`/`Accept`: a listening hardware socket becomes the accepted
  connection, so the driver opens another free socket in LISTEN on the same port and keeps the listener's number
  pointing at it (socket numbers are the driver's own). The chip has **no DNS and no DHCP**: the driver needs a DHCP
  client (RFC 2131) and a DNS client (RFC 1035, §5.4 here gives the message format) in C# over its own UDP sockets.
  Everything above (HTTP, MQTT, SNTP) runs over it unchanged. Its state is in the chip, so it is stateless as a struct.
- **Native Ethernet MACs**: the ESP32's EMAC (RMII PHYs such as the LAN8720 on WT32-ETH01 boards) runs under ESP-IDF's
  `esp_eth` + lwIP: a new `"espIdf.network"` kind beside `openeth`, an `Ethernet` class in Hardware (Connect = link up +
  DHCP, as `openeth` already does for Wifi), and **Net unchanged**: the probe's sockets ran over an Ethernet MAC [P]. The
  STM32H743's ETH would need lwIP without ESP-IDF: not planned.

---

## 5. Protocols in ChipSharp.Components (N4)

All three are plain C# over `TNet : struct, INetwork` (held by value, §2.3), no heap, nothing that stops the program
(errors in an `Error` property, as `Fat`), compiled only into programs that call them.

### 5.1 HttpClient<TNet>: HTTP/1.1

```csharp
public struct HttpClient<TNet> where TNet : struct, INetwork
{
    public HttpClient(TNet network);
    public bool Get(string url, int timeoutMilliseconds = 10_000, ReadOnlySpan<byte> headers = default);
    public bool Post(string url, ReadOnlySpan<byte> body, string contentType = "application/json",
        int timeoutMilliseconds = 10_000, ReadOnlySpan<byte> headers = default);
    public bool Send(string method, string url, ReadOnlySpan<byte> body, string? contentType,
        int timeoutMilliseconds = 10_000, ReadOnlySpan<byte> headers = default);      // PUT, DELETE, HEAD, ...
    public readonly int Status { get; }                  // 200; 0 before a response
    public readonly long ContentLength { get; }          // -1 when not given (chunked, or until the server closes)
    public bool Header(Span<byte> line, out int length); // the next header line, raw ("Content-Type: text/html"); false after the last
    public int Read(Span<byte> buffer, int timeoutMilliseconds = 10_000); // the body, decoded; 0 at its end, -1 failed
    public void Close();
    public readonly HttpError Error { get; }             // None, BadUrl, Unsupported, Network, BadResponse, Timeout
    public readonly NetError NetworkError { get; }       // the network's, after Network
}
```

- **URL**: `http://host[:port][/path[?query]]`; port 80 by default, path `/`; `https://` → `Unsupported` until N6; a
  host of 1-253 bytes, no IPv6 literal; the path is sent as given (no encoding).
- **Request** (RFC 9112 §3 request line; §3.2: "A client MUST send a Host header field in all HTTP/1.1 request
  messages"; RFC 9110 §8.6 Content-Length): `METHOD path HTTP/1.1`, `Host: host` (with `:port` when not 80),
  `User-Agent: ChipSharp`, `Connection: close` (RFC 9112 §9.6: one request per connection, so a body without a length
  ends at the close), then `Content-Type`/`Content-Length` when there is a body, the caller's raw `headers` lines
  (each ending CR LF), an empty line, the body. No `Accept-Encoding` (no gzip).
- **Response** (RFC 9112 §4 status line `HTTP-version SP status-code SP [reason-phrase]`; §5 field lines `name ":" OWS
  value OWS`, names case-insensitive (RFC 9110 §5.1); RFC 9110 §15.2: a client must accept 1xx interim responses before
  the final one, so they are skipped): parsed byte by byte as EspAtParser does, so no line buffer; Content-Length,
  Transfer-Encoding and Connection are noted from each line as it passes, whether or not the program reads it with
  `Header`. `Read` skips the header lines the program did not read.
- **Body length** (RFC 9112 §6.3, in its order): no body for a HEAD request's response and for 1xx, 204 and 304;
  `Transfer-Encoding` whose last coding is `chunked` → chunked; else `Content-Length`; else until the server closes.
- **Chunked** (RFC 9112 §7.1): `chunk-size` in hex digits, optional `;extension` ignored, CRLF, the data, CRLF; the
  last chunk `0`, then trailer lines until an empty line (ignored). A small state machine in the struct, no buffer.
- Redirects are not followed: the program reads `Status` 301/302 and the `Location` line with `Header`.
- Older names of the same rules (the owner named RFC 7230): request line 3.1.1, status line 3.1.2, header fields 3.2,
  Transfer-Encoding 3.3.1, Content-Length 3.3.2, body length 3.3.3, chunked 4.1, Host 5.4, Connection 6.1, tear-down
  6.6. RFC 9112 (June 2022) obsoletes RFC 7230 with the same rules; cite both.

### 5.2 MqttClient<TNet>: MQTT 3.1.1, QoS 0 and 1

```csharp
public ref struct MqttClient<TNet> where TNet : struct, INetwork
{
    public MqttClient(TNet network, Span<byte> buffer);    // the incoming messages' room: the program's stackalloc or static array
    public bool Connect(string host, int port = 1883, string clientId = "chipsharp", int keepAliveSeconds = 60,
        string? userName = null, string? password = null, int timeoutMilliseconds = 10_000);
    public bool Connect(string host, int port, string clientId, int keepAliveSeconds, string? userName, string? password,
        string willTopic, ReadOnlySpan<byte> willMessage, MqttQos willQos = MqttQos.AtMostOnce, bool willRetain = false,
        int timeoutMilliseconds = 10_000);
    public bool Publish(string topic, ReadOnlySpan<byte> payload, MqttQos qos = MqttQos.AtMostOnce, bool retain = false,
        int timeoutMilliseconds = 5_000);                   // QoS 1: true once its PUBACK came
    public bool Subscribe(string topicFilter, MqttQos qos = MqttQos.AtMostOnce, int timeoutMilliseconds = 5_000);
    public bool Unsubscribe(string topicFilter, int timeoutMilliseconds = 5_000);
    public bool Poll(out MqttMessage message);              // keep-alive, acknowledgements; true with the oldest message waiting
    public readonly bool IsConnected { get; }
    public void Disconnect();
    public readonly MqttError Error { get; }    // None, Network, Refused, Timeout, TooLong, Protocol, NotConnected
    public readonly int ReturnCode { get; }     // CONNACK's 0-5; 128 when a SUBACK refused the subscription
}
public ref struct MqttMessage { ReadOnlySpan<byte> Topic; ReadOnlySpan<byte> Payload; MqttQos Qos; bool Retain; bool Duplicate; }
public enum MqttQos : byte { AtMostOnce = 0, AtLeastOnce = 1 }
```

The formats, from [MQTT]:

- Fixed header: type in the high 4 bits (CONNECT 1, CONNACK 2, PUBLISH 3, PUBACK 4, SUBSCRIBE 8, SUBACK 9, UNSUBSCRIBE
  10, UNSUBACK 11, PINGREQ 12, PINGRESP 13, DISCONNECT 14; 2.2.1), flags in the low 4 (PUBLISH's DUP, QoS, RETAIN;
  SUBSCRIBE and UNSUBSCRIBE "0010"; 2.2.2), then the Remaining Length in 1-4 bytes of 7 bits each, the top bit "more"
  (maximum 268,435,455; 2.2.3).
- Strings: a 2-byte big-endian length, then UTF-8, at most 65,535 bytes, no U+0000 (1.5.3). Topics as `string`
  parameters are encoded on the fly (as `EspAtCore.Quoted` does); 4.7.3: topics are 1-65,535 bytes, case-sensitive.
- CONNECT (3.1): protocol name `MQTT`, level 4, connect flags (bit 1 CleanSession, 2 Will, 3-4 Will QoS, 5 Will Retain,
  6 Password, 7 User Name; bit 0 reserved 0; a password needs a user name, 3.1.2.9), keep alive in seconds (16 bits;
  3.1.2.10), then client id, will topic, will message, user name, password. The client always sends **CleanSession = 1**
  (3.1.2.4: no session kept), so no redelivery is owed (4.4: redelivery only on a reconnect with CleanSession 0). The
  client id: the program's; the server must accept 1-23 bytes of `0-9a-zA-Z` (3.1.3.1); the Library-like check here
  says false (`Error = Protocol`) for an empty one or one over 23 bytes.
- CONNACK (3.2): return code 0 accepted, 1 protocol version, 2 identifier rejected, 3 server unavailable, 4 bad user name
  or password, 5 not authorized (3.2.2.3) → `ReturnCode`; non-zero → false with `Refused`.
- PUBLISH (3.3): topic (no wildcards, 3.3.2.1), a packet identifier only when QoS > 0, non-zero (2.3.1), the payload. QoS
  1 → PUBACK with the same identifier (3.3.4, 3.4: remaining length 2). Incoming QoS 1 PUBLISH: the client sends the
  PUBACK when it stores the message (4.3.2: "once it has accepted ownership"). QoS 2 is not offered (`MqttQos` has no 2;
  a server sends at most the QoS granted, 3.9).
- SUBSCRIBE (3.8: first byte 0x82, an identifier, filter + QoS byte); SUBACK (3.9: 0, 1, 2 granted, 128 failure);
  UNSUBSCRIBE/UNSUBACK (3.10, 3.11); PINGREQ `C0 00`, PINGRESP `D0 00`, DISCONNECT `E0 00` (3.12-3.14) (the bytes are the
  spec's; in code they are named constants).
- Keep alive: the client sends PINGREQ when it sent nothing for the keep-alive period (MQTT-3.1.2-23); the server drops a
  client silent for 1.5 periods (MQTT-3.1.2-24). If no PINGRESP (or any packet) comes within one period after a PINGREQ,
  the client closes the socket: `IsConnected` false, `Error` Timeout (the spec sets no client deadline: this is ours).
  Every member runs this bookkeeping; the program calls `Poll` at least every half period.
- Ports 1883 and, for TLS, 8883 are IANA's (4.2). TCP gives the ordered byte stream MQTT requires (4.2).
- **The buffer**: incoming PUBLISHes are stored back to back (topic length, payload length, topic, payload) while
  `Subscribe`, `Unsubscribe` or a QoS 1 `Publish` waits for its acknowledgement (a server may already be sending messages
  of earlier subscriptions, retained ones among them); `Poll` hands out the oldest, which stays valid until the next call
  of the client. Control packets (CONNACK, PUBACK, SUBACK, UNSUBACK, PINGRESP: 2-5 bytes) are read into the struct's
  fields, not the buffer. A message longer than the buffer is read past and dropped (`Error = TooLong`, its QoS 1
  PUBACK still sent); a full buffer stops reading (TCP holds the rest) and the wait ends with `Timeout`.
- One QoS 1 publish in flight at a time (4.6 non-normative: a window of one keeps the order).

### 5.3 Sntp: the clock from a time server

```csharp
public static class Sntp
{
    public static bool Query<TNet>(TNet network, string server, out DateTime utc, int timeoutMilliseconds = 5_000)
        where TNet : struct, INetwork;
    public static bool Sync<TNet>(TNet network, string server = "pool.ntp.org", int timeoutMilliseconds = 5_000)
        where TNet : struct, INetwork;                  // Query, then Clock.Start(utc)
}
```

- UDP to port 123 (RFC 5905, 9.1 and Figure 6). The request: 48 bytes (7.3, Figure 8: LI, VN, Mode; Stratum, Poll,
  Precision; Root Delay; Root Dispersion; Reference ID; Reference, Origin, Receive and Transmit Timestamps), all zero but
  LI 0, VN 4, Mode 3 (client; Figure 10) and the Transmit Timestamp T1 (a value of the client's, which the reply's
  Origin Timestamp must repeat: RFC 4330, section 5, SNTP client operations).
- The reply is used only when: Mode 4 (server), LI not 3 ("unknown (clock unsynchronized)", Figure 9), Stratum 1-15
  (Stratum 0 is a Kiss-o'-Death: 7.4, RATE/DENY/RSTR → false), its Origin Timestamp equals T1, its Transmit Timestamp
  not 0.
- Timestamps are 32 bits of seconds since 1900 and 32 of fraction (section 6); era 0 ends in 2036 (Figure 4: 8 Feb 2036
  starts era 1), so seconds with the top bit set are 1968-2036 and without it 2036-2104 (RFC 4330, section 3).
- The time at the reply's arrival: T3 + half the round trip, the round trip δ = (T4 − T1) − (T3 − T2) (RFC 5905,
  section 8), T1 and T4 from `Stopwatch` (the client's own elapsed time; ChipSharp's clock may be unset).
- `DateTime` ticks = 599,266,080,000,000,000 (1 January 1900) + seconds × 10,000,000 + fraction × 10,000,000 / 2^32;
  `Clock.Start` takes it (`src/ChipSharp.Hardware/Clock.cs`: Kind does not matter; on a chip Now is UTC).
- RFC 4330, section 10: a client must not poll more often than every 15 seconds: the docs say it; `Sync` is a call the
  program makes, not a loop.
- Over ESP-AT this is UDP too (`EspAtNet`), so one implementation serves every backend; ESP-AT's own AT+CIPSNTPCFG and
  AT+CIPSNTPTIME? are not used.

### 5.4 DNS's message format (for the tests' stand-in now, the W5500's resolver later)

RFC 1035: a 12-byte header (4.1.1: ID, flags with QR, RD, RCODE, then QDCOUNT, ANCOUNT, NSCOUNT, ARCOUNT); the question
(4.1.2: the name as labels, each a length byte then up to 63 bytes, ending in a zero byte; QTYPE, QCLASS); answers
(4.1.3: NAME, TYPE, CLASS, TTL, RDLENGTH, RDATA), the name often a pointer (4.1.4: two top bits set, then an offset);
A is TYPE 1 (3.2.2), IN is CLASS 1 (3.2.4); RCODE 3 is a name that does not exist; names at most 255 octets and UDP
messages at most 512 (2.3.4); UDP port 53 (4.2.1). My probe's stand-in (`net-qemu-driver.py`, `dns()`) answers in
exactly this form.

---

## 6. The checks (N1 writes them; N2 and N5 change one message each)

- **`NetRules`** (`src/ChipSharp.Frontend/Analysis/NetRules.cs`, `Unsupported.Net.cs`, wired in `WholeProgramPass.cs` next
  to `WifiRules`), modelled on `WifiRules`: a call of `ChipSharp.Hardware.Net` on a target without `"net"` whose
  ESP-IDF build does not let it (`EspIdfRules.Lets(target, EspIdfBuild.Net)`; before N2 there is no such feature, so
  the rule refuses there too) is a problem at each place, one message per kind:
  - no radio and no ESP-IDF build: "ChipSharp.Hardware.Net needs a network, and the target 'uno' has none"; hint: "Build
    the program for a target that has one: the PC (-t host), whose Net is the PC's own sockets, or an ESP32-S3 or ESP32
    board (-t esp32s3-devkitc, -t esp32-devkitc), where a program that uses Net is built with ESP-IDF. On this board, an
    ESP-AT modem on a serial port has Net's members: ChipSharp.Components.EspAt (or EspAtNet, an INetwork)." (Until N2:
    "... or, next, the ESP32-S3 and ESP32 boards ..." — N1 writes the pre-N2 words, N2 the final ones.)
  - a radio ChipSharp does not drive (`"wifi": { "radio": ... }`: the C3, C5, C6, the Pico W): "ChipSharp.Hardware.Net
    needs a network, and the target 'esp32c3-supermini' has a radio (the chip's own 2.4 GHz radio, 802.11 b/g/n), which
    ChipSharp does not drive yet", then the same plan text as `Unsupported.WifiRadioNotSupported` and the modem hint.
  - `IpEndPoint`, `NetError`, `IpAddress` alone are no problem anywhere (a modem's values).
- **Handlers**: the 16 Net functions in `Interrupts.Waits` with the message of §2.5 (one problem per place).
- **Constants** (optional, as BleRules checks constant names): a constant port outside 1-65535 in `Connect`/`Listen`
  (0-65535 in `OpenUdp`) is a problem: "Net.Connect's port 70000 is not a port: a port is 1 to 65535". N1 decides; the
  Library checks the same at run time anyway.
- **The interpreter**: nothing (§1.1). Not in `ConsolePortRules`/`BleRules`' "native code's only" list: that machinery is
  for parts the VM's glue cannot thunk; Net thunks as Wifi does.
- **The ESP-IDF build**: no change to `EspIdfRules` (written over `Features`); N2's feature makes Net pass on the ESP32
  boards and brings Net under "what a program that uses Wifi and Net lacks" automatically.

---

## 7. Wi-Fi access point and ESP-NOW (N5a now, N5b after N2)

Both need the radio, which QEMU cannot run (the study, 2.8: "esp_wifi_start never returns"): on ESP-IDF they are
build-only plus the owner's board; on the PC they are stand-ins, as Bluetooth LE's is.

### 7.1 WifiAccessPoint (Hardware) and IWifiAccessPoint (Components)

```csharp
public static class WifiAccessPoint
{
    public static bool Start(string network, string password, int channel = 1, int maxStations = 4);
    public static void Stop();
    public static bool IsStarted { get; }
    public static IpAddress Address { get; }   // 192.168.4.1 on ESP-IDF while started; None when not
    public static int Stations { get; }        // stations joined now
}
```

- `Start`: the name 1-32 bytes of UTF-8; the password `""` (open) or 8-63 characters (WPA2-PSK, WPA2/WPA3 where the
  build has SAE: `CONFIG_ESP_WIFI_SOFTAP_SAE_SUPPORT` default y, [IDF] `esp_wifi/Kconfig:324-327`); channel 1-13;
  stations 1-15 (`ESP_WIFI_MAX_CONN_NUM` 15, [IDF] `esp_wifi/include/esp_wifi_ap_get_sta_list.h:21`; the field's own
  comment says ESP-NOW's encrypted peers share the keys, `esp_wifi_types_generic.h:545`). Other values stop the program
  with `ArgumentException`s (the Library), as Wifi.Connect's do.
- ESP-IDF: `esp_netif_create_default_wifi_ap()`, `wifi_config_t.ap` (ssid, ssid_len, password, channel, authmode,
  max_connection), mode `WIFI_MODE_AP`, or `WIFI_MODE_APSTA` when the station is in use too; the AP's DHCP server
  gives addresses after 192.168.4.1 (ESP-IDF's default AP address, [IDF] `esp_netif/esp_netif_defaults.c:23-24`);
  `WIFI_EVENT_AP_STACONNECTED`/`_STADISCONNECTED` count `Stations`; `IP_EVENT_ASSIGNED_IP_TO_CLIENT` is the event's v6
  name (`IP_EVENT_AP_STAIPASSIGNED` is deprecated: [IDF] `esp_netif/include/esp_netif_types.h:101-103`). The example is
  ESP-IDF's `examples/wifi/getting_started/softAP`. With the station joined, the radio has one channel: N5b documents
  what ESP-IDF does with the AP's channel then (it follows the station's; N5b cites ESP-IDF's Wi-Fi guide).
- `Net` works over the AP unchanged (lwIP's sockets bind every interface): a web page served to a phone that joined the
  board's own network is the example (`examples/esp32s3-access-point`).
- The PC's stand-in: `Start` checks its arguments and is true, `Address` 127.0.0.1 (the program's servers are reachable
  on the PC itself), `Stations` 0.
- `IWifiAccessPoint` (Components): the five members as instance members; `WifiRadio` implements it; `EspAtCore` later
  (ESP-AT's `AT+CWMODE=2/3`, `AT+CWSAP="ssid","pwd",<chl>,<ecn>[,<max conn>]`, `+STA_CONNECTED`, `+DIST_STA_IP` notices:
  [AT] "AT Messages"), not in this round.
- Contract: section "Wi-Fi access point", guard **"wifiAccessPoint"**, names `ChipSharp_Runtime_AccessPoint{Start,Stop,
  Started,Address,Stations}` (Start: name Bytes + count, password Bytes + count, channel, max stations → I32; Start and
  Stop `Wait`; the three reads `Call`, static reads). Decision 10 says why the prefix is not `Wifi`. ESP-IDF feature
  `EspIdfBuild.AccessPoint = new("accessPoint", "ChipSharp.Runtime.AccessPoint", "ChipSharp.Hardware.WifiAccessPoint",
  [Wifi's four])` (N5b), capability `"wifiAccessPoint": true` in the blocks (N5b) and in host.json (N5a).

### 7.2 EspNow (Hardware) and MacAddress

```csharp
public readonly struct MacAddress      // 6 bytes; prints "24:0a:c4:12:34:56" (lower case, as ESP-IDF's MACSTR in esp_mac.h)
{
    public static MacAddress Broadcast { get; }                  // ff:ff:ff:ff:ff:ff
    public static bool TryParse(string text, out MacAddress mac); // "24:0A:C4:12:34:56" or with '-'
    // ToString, TryFormat, ==, !=, as IpAddress
}

public static class EspNow
{
    public static bool Start(int channel = 0);     // the radio up for ESP-NOW; 0: the station's channel (1 when not joined)
    public static void Stop();
    public static bool Send(MacAddress peer, ReadOnlySpan<byte> data, int timeoutMilliseconds = 100); // true when acknowledged
    public static int Receive(Span<byte> buffer, out MacAddress from);   // the oldest message; 0 when none
    public static int Available { get; }           // messages waiting
    public static MacAddress Address { get; }      // this chip's station MAC
}
```

- ESP-IDF ([IDF] `esp_wifi/include/esp_now.h`): `esp_now_init`, `esp_now_register_recv_cb` (`esp_now_recv_cb_t`, line
  120: runs in the Wi-Fi task: the glue copies each message into a static queue, 8 messages of up to 250 bytes),
  `esp_now_register_send_cb` (line 127: the acknowledgement status, waited for by `Send` up to its timeout),
  `esp_now_add_peer` on the first `Send` to a peer (unencrypted; at most 20 peers, `ESP_NOW_MAX_TOTAL_PEER_NUM`, line 32),
  `esp_now_send` (line 226). Data at most **250 bytes** (`ESP_NOW_MAX_DATA_LEN`, v1.0, line 36; v2.0's 1,470 only
  between v2 devices, lines 37 and 150-151: not used, so any ESP32 hears it). A broadcast `Send` is true when sent (no
  acknowledgement exists). Encryption (`esp_now_set_pmk`, line 348) is a later step. A message beyond the queue is
  dropped. The station's channel binds ESP-NOW's while joined.
- Feature `EspIdfBuild.EspNow = new("espnow", "ChipSharp.Runtime.EspNow", "ChipSharp.Hardware.EspNow", [Wifi's four])`,
  capability `"espNow"`, glue `src/ChipSharp.Runtime.EspIdf/espidf_espnow.c` (N5b).
- The PC's stand-in, as Bluetooth LE's (`chipsharp_ble_windows.c`): `src/ChipSharp.Runtime.Windows/chipsharp_espnow_windows.c`,
  a peer a script plays (`CHIPSHARP_ESPNOW_SCRIPT`: at a time, a message from a MAC; which sends it acknowledges) and a
  trace of what the program sent (`CHIPSHARP_ESPNOW_TRACE`); `Address` a fixed locally administered MAC
  (02:00:00:00:00:01).
- Contract: section "ESP-NOW", guard **"espNow"**: `ChipSharp_Runtime_EspNow{Start,Stop,Send,Receive,Available,Address}`
  (Send: peer as two numbers, high 16 and low 32 bits, data Bytes + count, timeout → I32; Receive: data WritableBytes +
  count → I32, the sender read after it with `EspNowSender{High,Low}`; Address likewise as two). Start, Stop, Send
  `Wait`; Receive, Available, the reads `Call` (they read the glue's static queue under a spinlock, which a handler
  may take on ESP-IDF; N5 confirms, else all `Wait`).
- Checks: `EspNowRules` and the access point's rule, as `WifiRules` (no radio / a radio not driven / the modem hint
  only for the AP, ESP-AT having no ESP-NOW); the members that wait in `Interrupts.Waits`.

---

## 8. The testing plan (for the wave's test agent)

### 8.1 Servers on the PC (in the test project, C#)

All bind **127.0.0.1 port 0** and hand their port to the test (never a fixed port: [P] found a Windows service on
17001), and each test writes the port into its program's source:

- `TcpEchoServer`: echoes; options: close after the echo, send N bytes then close, reset (linger 0), accept late,
  never read (fills the window).
- `HttpStandIn` (raw TCP, so faults are easy): scripted replies: `Content-Length`, chunked (with an extension and a
  trailer), until-close, a 100 Continue before the final status, 204, a HEAD reply, a redirect with `Location`, headers
  split across TCP segments, a slow reply; it records the request bytes for the test to compare.
- MQTT: **MQTTnet** (in-process broker, pinned NuGet version, test project only; decision 4) for interop: CONNECT with
  and without user/password, SUBSCRIBE, retained messages, QoS 0/1 both ways, PINGREQ, will on a dropped socket; plus a
  `MqttStandIn` of ~200 lines for faults (a refused CONNACK with each code 1-5, no PINGRESP, a malformed remaining length,
  a PUBLISH before the SUBACK, a message longer than the client's buffer).
- `NtpStandIn` (UDP): a fixed time in era 0 and one in era 1 (after 2036-02-07), Kiss-o'-Death (stratum 0 "RATE"), a
  wrong Origin Timestamp, LI 3, mode 3 instead of 4.
- `UdpEchoServer`.
- `DnsStandIn` on 127.0.0.1:**53** (for QEMU only; the test skips when port 53 is taken: on this PC only 5353 was in
  use): A records for a few test names, RCODE 3 for others, a name it never answers.

### 8.2 QEMU: exactly how a program reaches the PC (S3 and ESP32 machines)

1. The test starts its server on 127.0.0.1 port 0 → port P.
2. The program connects to **10.0.2.2:P** (slirp's host address, "the 2nd IP in the guest network", QEMU's invocation
   docs, `-netdev user`'s `host=`), which reaches the PC's 127.0.0.1:P [P].
3. A server in the program: the test picks a free host port H (bind 0, close) and boots QEMU with
   `-nic user,model=open_eth,hostfwd=tcp:127.0.0.1:H-:G` (UDP: `hostfwd=udp:...`; syntax
   `hostfwd=[tcp|udp]:[hostaddr]:hostport-[guestaddr]:guestport`, guestaddr defaulting to x.x.x.15, QEMU's invocation
   docs), waits for the program's "listening" line on UART0, then connects to 127.0.0.1:H [P]. The harness's `Nic` option
   (`EspQemu.Session.cs:310-313`) grows a list of forwards.
4. Names: the test's `DnsStandIn` on the PC's 127.0.0.1:53, which the guest reaches as 10.0.2.2:53 once N2's openeth
   glue makes the gateway its DNS server (decision 9; [P]: 14 ms). Slirp's own DNS at 10.0.2.3 did not resolve
   `example.com` in 7 s here [P]: no test relies on it, nor on the internet.
5. Real time: these runs set `IcountShift = null` (decision 8) and give `WallClock` room.
6. What QEMU cannot show: a refused connection (slirp answers nothing: the guest times out, 10 s in [P]); test `Refused`
   on the PC. An unreachable host is a timeout (3 s in [P]).

Each scenario on the S3 (`esp32s3` machine) and the ESP32 (`esp32`): resolve a test name, a missing name (NotFound), a
dotted address (no DNS query at the stand-in); TCP connect, write, read the echo, `Available` exact, the peer's close →
`Read` -1 and `IsConnected` false only after the last byte; a server in the program served through hostfwd, `Remote`
10.0.2.2; UDP both ways with the sender's endpoint; 8 sockets open and the 9th `NoSocket`; `Close` then reuse;
`Net` before `Wifi.Connect` → `NoNetwork` with no crash; `Net.Read` inside `Interrupts.Off` stopping the program with the
message; HTTP GET and POST against `HttpStandIn`, MQTT against the broker, `Sntp.Sync` against `NtpStandIn` then
`DateTime.UtcNow` printed (QEMU's elapsed time on top).

### 8.3 ESP-AT

- **.NET** (`EspAtModem` extended): CIPMUX/CIPDINFO/CIPRECVTYPE at Open, the CIPRECVMODE fallback, a modem with neither
  (`NotSupported`); CIPSTART OK/ERROR/a late answer and `busy p...` after it; CIPSEND's prompt, `Recv n bytes`, SEND OK,
  SEND FAIL, writes above 2,048 bytes in pieces; `+IPD` then CIPRECVDATA with bytes that include CR LF, both
  `+CIPRECVDATA:` and `+CIPRECVDATA,` shapes; CLOSED with data still buffered; the server's `<id>,CONNECT` → Accept; a
  second Listen; CIPDOMAIN with and without quotes; UDP send to a peer and receive with the sender; the parser's new
  words split at every byte boundary.
- **Simulators, end to end**: a UART device `tools/rp2040-sim/devices/espat.mjs` (N3), attached with
  `--uart <port>=espat` (new in `run.mjs` of rp2040-sim and avr-sim): a model of ESP-AT v2.x answering the Wi-Fi commands
  EspAt sends today and the CIP* commands of §4.3, whose links are **real sockets of Node's `net` and `dgram`** to the
  test's own servers on 127.0.0.1, and whose CIPDOMAIN resolves names from a table the test passes (and dotted
  addresses). Scenarios: the simulated Pico (UART1, GPIO 4/5, as `EspAtSimulatorTests`) doing an HTTP GET, an MQTT
  publish/subscribe and an SNTP sync over `EspAtNet`; the Uno (avr-sim, USART0 shared with the console: the model
  ignores what is not a command, as a real modem does) doing an HTTP GET, which answers the RAM question by running.
- Real-board only: the owner's ESP-01S (ESP-AT 2.x or 1.x?) and an ESP32 flashed with ESP-AT; §9's list.

### 8.4 The PC (host, host-c, host-vm)

Every `Net` behaviour of §2.1 against the servers (refused after ~2 s: give 5 s), `localhost` resolving to 127.0.0.1,
`missing.invalid` → NotFound (RFC 6761 reserves `.invalid`; offline it may be `Timeout`: accept either), the listener on
127.0.0.1 and, with `CHIPSHARP_NET_LISTEN=any`, on every interface (by hand only: the firewall); the protocols over
`NetStack`; `host-c` the same (the C backend); `host-vm` runs a Net program as it runs Wifi's (thunks), and a
`--live-loader` build refuses it with VmGlue's existing message. The access point's stand-in; ESP-NOW's scripted peer
and trace (as the BLE stand-in's tests).

### 8.5 Checks (word for word from N1's and N5's reports)

NetRules' messages on `uno`, `esp32c3-supermini`, `pico-w`, and on `esp32s3-devkitc` before/after N2; a Net call in a
handler; `IpEndPoint`/`NetError` alone pass everywhere; a program with Wifi and Net on `esp32s3-devkitc` refused for a
part the ESP-IDF build lacks says "uses Wifi and Net"; the access point and ESP-NOW rules.

### 8.6 Sizes and byte-identical sets

- Byte-identical: every existing program on every target, a Wifi-only program on the four ESP-IDF boards (or "the same
  but for lwIP's SO_RCVBUF accounting", decision 6, measured by N2), host programs without Net (no `ws2_32` import).
- Budgets: §10.
- Tests that break: `HardwareContract` tests that list sections or count functions, `Runner/TestMapTests.cs` for the new
  files, `HostTargetTests` if it pins host.json's imports, `PartSizes`/`*DriverSizeTests` for `EspAt` (its size grows
  only in programs that call networking: the Wi-Fi-only measurements must not move). Each implementer names the ones it
  sees.

---

## 9. The split, file ownership, order

Worktrees from origin/main (5d7ce709 or later), one branch each, absolute paths:
`D:\Projects\Embedded\ChipSharp-worktrees\net-n1` (branch `net/n1-core-host`), `net-n2` (`net/n2-lwip`), `net-n3`
(`net/n3-espat`), `net-n4` (`net/n4-protocols`), `net-n5` (`net/n5a-ap-espnow`, later `net/n5b-ap-espnow-idf`).

### Step 0 (N1's first commit, merged before the others start)

The whole wave's contract surface, compiling, refusing everything, byte-identical for every existing program:

- `src/ChipSharp.Hardware/`: `Net.cs`, `IpEndPoint.cs`, `NetError.cs`, `MacAddress.cs`, `EspNow.cs`, `WifiAccessPoint.cs`
  (new; members throw `ChipOnly.Method`), `IpAddress.cs` (Loopback, Broadcast, TryParse).
- `src/ChipSharp.Library/`: their substitutes with every argument check (`Net.cs`, `IpEndPoint.cs`, `NetError` and
  `MacAddress` substitutes, `EspNow.cs`, `WifiAccessPoint.cs`, `IpAddress.cs`), `ChipRuntime.cs` (all the externs of
  §2.2, §7.1, §7.2).
- `src/ChipSharp.Abstractions/HardwareContract.cs` (three sections, guards "net", "wifiAccessPoint", "espNow"),
  `src/ChipSharp.Runtime.Shared/chipsharp_hardware.h` (their declarations).
- `src/ChipSharp.Frontend/Interrupts.cs` (the waits), `Analysis/WholeProgramPass.Interrupts.cs` (three handler messages),
  `Analysis/NetRules.cs`, `Unsupported.Net.cs`, `Analysis/EspNowRules.cs`, `AccessPointRules.cs` with their
  `Unsupported.*.cs`, wired in `WholeProgramPass.cs`.
- `src/ChipSharp.Components/INetwork.cs` (`INetwork`, `NetStack`), `IWifiAccessPoint.cs` (interface; `WifiRadio : IWifi,
  IWifiAccessPoint` in `IWifi.cs`).
- No target gets a capability yet. Build-only checks: `dotnet build` of Hardware, Library, Abstractions, Frontend,
  Components, Cli; `chipsharp check` of a Net program on `host`, `uno`, `esp32s3-devkitc`, `esp32c3-supermini` (all
  refused, with the pre-N2 words); the byte-identical script on a sample (§8.6).

### N1: the shared core, the PC, the docs (after step 0, on)

Owns: `src/ChipSharp.Runtime.Shared/chipsharp_net.c` (new), `src/ChipSharp.Runtime.Windows/chipsharp_net_windows.c`
(new), `WindowsX64Runtime.cs`, `targets/board/host.json` (`"net": true`, ws2_32), `docs/hardware/net.md` (new), its
CHANGELOG lines; still the step-0 files above while the others build on them (anyone needing a change there asks N1
through the coordinator).
Build-only: the CLI; `chipsharp build -t host`, `-t host-c`, `-t host-vm` of small Net programs; byte-identical host
programs without Net. By hand: run them against servers on the PC (a PowerShell or Python echo server): connect, echo,
refused (~2 s), localhost, UDP, a listener on 127.0.0.1.

### N2: lwIP on ESP-IDF (after step 0; E3 is merged)

Owns: `src/ChipSharp.Runtime.EspIdf/espidf_net.c`, `sdkconfig.net` (new), `EspIdfXtensaRuntime.cs`, `espidf_wifi.c`
(network-started export, openeth DNS), `espidf_xtensa.c` (`can_wait` export), `src/ChipSharp.Abstractions/EspIdfBuild.cs`
(the Net feature), `targets/chip/esp32s3.json`, `targets/chip/esp32.json` (`"net": true` in the blocks),
`NetRules.cs`/`Unsupported.Net.cs` (the final words; after N1's step 0 merged, nobody else edits them then),
`docs/targets/esp-idf.md` (its section), a section in `docs/hardware/net.md` (after N1 merges; or hand N1 the text),
an example `examples/esp32s3-web-get` (a GET of a page, the network's name and password as two constants, not committed
filled in).
Build-only: Wifi+Net and Wifi-only programs for `esp32s3-devkitc`, `esp32s3-n16r8`, `esp32-devkitc`, `esp32-cam`
(the radio network) and an openeth test board; a switch between them only relinks (≤ 10 s); sizes. By hand: QEMU with my
recipe (§8.2; `net-qemu-driver.py` shows the servers and the QEMU line).

### N3: ESP-AT (after step 0)

Owns: `src/ChipSharp.Components/EspAt.cs`, `EspAtParser.cs`, `EspAtNet.cs` (new), `tools/rp2040-sim/devices/espat.mjs`
(new), `tools/rp2040-sim/run.mjs`, `tools/avr-sim/run.mjs` (the `--uart` option), the ESP-AT section of
`docs/components/radio-parts.md`, an example `examples/pico-espat-web` (Pico + ESP-01S on UART1).
Build-only: Pico, Uno, CH32V003 builds of a networking program (sizes against §10). By hand: the simulators with the
model against a server on the PC.

### N4: HTTP, MQTT, SNTP (after step 0)

Owns: `src/ChipSharp.Components/HttpClient.cs`, `MqttClient.cs` (with `MqttMessage`, `MqttQos`, `MqttError`),
`Sntp.cs`, `HttpError` (new files), `docs/components/network-protocols.md` (new), examples `examples/esp32s3-mqtt` and
`examples/esp32s3-clock-sync` (after N2 merges, or hand them to N2).
Build-only: host and S3 and Pico builds of programs using each. By hand: on the PC once N1 merges (against a local
HTTP server, a broker, an NTP stand-in); before that, a throwaway .NET console probe in the scratchpad with a fake
`INetwork` (not a test).

### N5a: the access point and ESP-NOW, API side (after N1 merges: it edits host.json and WindowsX64Runtime.cs after N1)

Owns: `src/ChipSharp.Runtime.Windows/chipsharp_espnow_windows.c` (new), the access point's stand-in (a new
`chipsharp_access_point_windows.c`), `WindowsX64Runtime.cs` and `host.json` (`"wifiAccessPoint": true`, `"espNow": true`;
after N1's commits), `docs/hardware/esp-now.md`, `docs/hardware/wifi-access-point.md`; the rules' final words.
Build-only and by hand: host programs with the script and trace.

### N5b: their ESP-IDF glue (after N2 merges)

Owns: `espidf_wifi.c` (AP and APSTA), `src/ChipSharp.Runtime.EspIdf/espidf_espnow.c` (new), `EspIdfXtensaRuntime.cs`,
`EspIdfBuild.cs` (AccessPoint and EspNow features), the chip blocks' capabilities, examples
`examples/esp32s3-access-point`, `examples/esp32s3-espnow-pair`.
Build-only (QEMU cannot run the radio); everything else is the owner's board.

### Shared files: who alone edits each, in which order

| File | Order |
|---|---|
| `HardwareContract.cs`, `chipsharp_hardware.h`, `ChipRuntime.cs`, `Interrupts.cs`, `WholeProgramPass*.cs` | step 0 only |
| `targets/board/host.json`, `WindowsX64Runtime.cs` | N1, then N5a (after `w2/wifi-gaps` merges: it edits host.json too) |
| `EspIdfBuild.cs`, `EspIdfXtensaRuntime.cs`, `espidf_wifi.c`, chip JSONs | N2, then N5b |
| `NetRules.cs`, `Unsupported.Net.cs` | step 0, then N2 |
| `EspAt.cs`, `EspAtParser.cs` | N3 |
| `CHANGELOG.md` | everyone, own lines only, under "## 0.3.0 (unreleased)" |
| README, docs indexes | the coordinator, from the reports |

### Setup (`chipsharp setup -t <target>`)

Nothing new to download: Winsock is Windows'; ESP-IDF, esp-qemu and the simulators' Node packages are covered already.
MQTTnet is a NuGet package of the test project (restored by `dotnet`, not setup). If the coordinator picks mosquitto
instead, it needs a setup entry, and Windows has only its installer (decision 4). TLS (N6) will add `cryptography` to
setup's ESP-IDF Python packages.

### Real-board-only items (the owner's checklist)

The S3 and the ESP32 on a real network: a GET of a real page, MQTT to a broker on the LAN, `Sntp.Sync` from
`pool.ntp.org`, a server in the program reached from a phone; RAM free with two connections open; the access point with
a phone joining and loading the page; two boards exchanging ESP-NOW messages, with and without the station joined;
the ESP-01S: its firmware version (`AT+GMR`), whether it takes `AT+CIPRECVTYPE` or `AT+CIPRECVMODE`, which
`+CIPRECVDATA` shape it answers, whether a UDP link opens with remote `"0.0.0.0",0`; the Uno with the ESP-01S doing a
GET.

---

## 10. Sizes and budgets

| Backend | Measured or estimated | Budget for the tests |
|---|---|---|
| S3, ESP-IDF, sockets + DNS (lwIP's part) | +27,488 B flash (+24.9 KB code, +2.6 KB constants), +1,280 B static RAM [P, openeth] | — |
| S3, ChipSharp's core + lwIP port + Library | estimate 4-6 KB | a Wifi+Net program ≤ 820 KB (Wifi-only is 778 KB: docs/targets/esp-idf.md) in the 1.5 MB app partition (E3) |
| S3, + HttpClient + MqttClient + Sntp (C#) | estimate 10-15 KB | ≤ 850 KB (the Wi-Fi wave's budget) |
| S3, RAM | +1.3 KB static; ESP-IDF heap ~0.5 KB per idle connection, up to ~12 KB per busy one (§4.2) | free ESP-IDF heap after a join and two connections ≥ 150 KB (board measurement) |
| TLS (N6) | +159,312 B flash (openeth), 25.5-31.6 KB heap per connection [P] | N6's |
| PC | a Net program's exe a few KB larger, ws2_32 imported only then | none |
| Uno + ESP-AT | EspAt today 7,240 B flash, 91 B RAM (radio-parts.md:35); networking estimate +4-6 KB, +30 B; HttpClient ~3-4 KB; MqttClient ~4-5 KB + the program's buffer | EspAt with networking ≤ 13 KB flash and ≤ 130 B RAM on the Uno; an HTTP GET program fits the Uno's 32 KB with the console; an MQTT program with a 128-byte buffer leaves ≥ 512 B of RAM for the stack |
| Pico + ESP-AT | EspAt 3,212 B today; estimate +2-3 KB | ≤ 6.5 KB |

N2, N3 and N4 measure theirs and the test agent turns them into size tests with the measured value in each message.

---

## 11. Risks

- `-icount sleep=off` against servers in another thread (decision 8): a timeout may fire before the reply; run network
  QEMU tests in real time and give them wall-clock room.
- Ports: never fixed (a Windows service held 17001 here; Hyper-V excludes ranges: 50000-50059 on this PC).
- Windows' firewall dialog if a test listens on every interface (decision 5).
- lwIP's DNS cannot tell "no such name" from "no answer" through getaddrinfo (§4.2): the raw-API path must not let a late
  callback write freed memory.
- ESP-AT firmware variety (1.x vs 2.x vs 3.x+ command names and reply shapes): the parser accepts both shapes; the owner's
  module decides what the docs promise.
- ESP-AT keeps one server and 5 links; a program written for 8 sockets on the S3 gets `NoSocket` sooner on a modem.
- The Uno's single serial port carries the console and the modem: text the program prints goes to the modem too (it
  ignores non-commands, `docs/components/radio-parts.md`), so a networking program on the Uno should print little.
- The access point and ESP-NOW have no proof before the board (QEMU cannot run the radio).
- `CONFIG_LWIP_SO_RCVBUF=y` changes the configured build of every Wi-Fi program once (one reconfigure per board key).

---

## 12. Sources

- The repo at main 4e2ba1f / 5d7ce709, files and lines as named.
- ESP-IDF v6.1.1 (local tree): `lwip/Kconfig`, `lwip/port/include/lwipopts.h`, `lwip/lwip/src/api/sockets.c`,
  `lwip/lwip/src/api/netdb.c`, `lwip/lwip/src/core/dns.c`, `lwip/lwip/src/include/lwip/opt.h`, `lwip/lwip/src/include/lwip/netdb.h`,
  `mbedtls/Kconfig`, `esp_system/Kconfig`, `esp_wifi/include/esp_now.h`, `esp_wifi/include/esp_wifi_ap_get_sta_list.h`,
  `esp_wifi/include/esp_wifi_types_generic.h`, `esp_wifi/Kconfig`, `esp_netif/include/esp_netif_types.h`,
  `esp_netif/esp_netif_defaults.c`, `examples/wifi/getting_started/softAP`.
- Espressif ESP-AT: TCP/IP AT Commands (latest esp32; release-v2.2.0.0 esp8266), AT Command Set ("AT Messages",
  command format and escapes), URLs at the top.
- OASIS MQTT 3.1.1 (2014-10-29), sections as cited.
- RFC 768 (UDP), RFC 793 and RFC 9293 (TCP; 9293 obsoletes 793), RFC 1035 (DNS), RFC 7230 and RFC 9110/9112 (HTTP/1.1;
  9112 obsoletes 7230), RFC 5905 (NTPv4; sections 6, 7.3, 7.4, 8, 9.1, Figures 4, 8-10), RFC 4330 (SNTPv4; sections 3,
  5, 10), RFC 6761 (`.invalid`).
- QEMU's invocation docs, `-netdev user` (net, host, dhcpstart, dns, restrict, hostfwd, guestfwd):
  https://www.qemu.org/docs/master/system/invocation.html
- The Wi-Fi study (`D:\Projects\Embedded\ChipSharp-research\wifi-study-2026-11-29.md`, 2.4, 2.7, 2.8) and the Wi-Fi
  handoff (`wifi-handoff.md` in the scratchpad).
- My probe [P], 2026-12-22, and its raw results file.
