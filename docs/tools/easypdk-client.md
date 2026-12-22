# ChipSharp's own Padauk flasher: `easypdk-client`

`chipsharp flash` writes every Padauk board with its own client of the Easy PDK programmer's protocol 1.3, the flasher
`easypdk-client` (src/ChipSharp.Flasher.EasyPdkProg: EasyPdkClientFlasher.cs, EasyPdkSession.cs, PdkProgramming.cs): no
easypdkprog. easypdkprog stays, as the flasher `easypdkprog`: `chipsharp flash --flasher easypdkprog` (and `chipsharp
setup -t <board> --with-fallback` installs it). The programmer is the owner's PdkSharp (an ESP32, a Pico or an
RP2350-Zero), or free-pdk's Easy PDK with its firmware 1.3, which speaks the same protocol.

Each chip's facts are its target's `"programming"` (targets/chip/*.json), each from free-pdk's own table
(easy-pdk-programmer-software 1.3, fpdkicdata.c; the PMS150G's from its development branch): the programming
algorithm, the id, the bits of an address and of a word, the words, the words never written, the voltages of each
operation, the write block, a flash chip's erase, and the VDD the chip may run at (its datasheet's operating voltage).

## The boards

| Board | Chip | Kind | Written as |
|---|---|---|---|
| `pfs154-bare` | PFS154 | flash | erased, then written |
| `pfs172-bare` | PFS172 | flash | erased (VDD only, no VPP), then written |
| `pfs122-bare` | PFS122 | flash | as a PFS172 (easypdkprog 1.3 has no PFS122): not checked on a real chip yet |
| `pfs173-bare` | PFS173 | flash | erased, then written |
| `pms150c-bare` | PMS150C | one-time programmable | read first, then written once |
| `pms154c-bare` | PMS154C | one-time programmable | the same; word 0 (the system's) left out of the checks |
| `pms171b-bare` | PMS171B | one-time programmable | the same |
| `pms152-bare` | PMS152 | one-time programmable | the same |
| `pms150g-bare` | PMS150G | one-time programmable | the same, its words scrambled as the chip keeps them |

## What a flash does

1. **The programmer**: its version, which must speak protocol 1.3.
2. **The socket**: what answers there must be the target's chip (its kind and id, matched as easypdkprog matches them).
3. **A one-time programmable chip** is read whole and compared with the program: a blank chip is written; one that
   holds this program, calibrated, is left as it is; anything else is refused, and nothing is written. **A flash chip**
   is erased.
4. **Blank check**, by the programmer: every word but the factory's.
5. **Write and verify**: each calibration marker replaced by the calibration loop, the words written at the chip's
   write voltages and verified at its read voltages.
6. **Calibration**: the programmer runs the chip and tunes its oscillator's trim to the program's clock (within 10 %, as
   easypdkprog asks); the loop's words are then written again as the trim.
7. **Read back** whole: the chip must hold this program, calibrated.

## `chipsharp start`

`chipsharp start -t <padauk board> [--port <port>] [--vdd <volts>]` runs the chip in the socket, as easypdkprog's
`start` does: at 5.0 V unless `--vdd` says otherwise, never outside the chip's datasheet's operating voltage (1.8 or
2.0 V to 5.5 V; the PFS172 and PFS173, whose datasheets were not reachable, at most easypdkprog's own 5.0 V). Its serial
port is shown (the programmer finds the speed from the chip's first `U`), and what is typed goes to it. Ctrl+C stops it
and switches the supplies off; so does any failure.

## A TCP serial port

`--port socket://host:port` talks to a programmer over TCP: a simulated one.

## What has been tried

PdkSharp's real ESP32 firmware (built with this ChipSharp) ran in chipsim, with a Padauk chip in its simulated socket
(`--padauk`) and its serial port bridged to TCP by a test harness that drives chipsim's own simulation. chipsim's
`--loop` stood in for the chip running its calibration loop (the socket does not run the chip's program), its clock
climbing as the programmer's sweep goes, as PdkSharp's own emulator check has it.

| What | Result |
|---|---|
| All nine boards | written, verified, calibrated (the trim written as easypdkprog writes it) and read back |
| A written one-time programmable chip, flashed again | the same program: nothing written; another program: refused, the chip unchanged |
| `chipsharp start` | the chip runs; the programmer finds 9600 baud; the chip's text comes; typed text reaches the chip; Ctrl+C switches the supplies off |
| `--vdd` outside the chip's range, a board that is not Padauk | refused, nothing started |

Not tried: a real programmer and chip; free-pdk's own Easy PDK. easypdkprog itself could not be run against the simulated
programmer for comparison: it waits at most 50 ms for some answers, which a simulated programmer behind a TCP bridge
does not give.
