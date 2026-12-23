# TRIAL, NOT FOR MERGING: Thread on the nRF52840

This folder is a record of the trial build of December 2026, kept so that it can be looked up and run again. It is not
part of ChipSharp: nothing in the solution, setup, the tests or the docs uses it, and it must not be merged into `main`.

It answers one question: can ChipSharp build OpenThread for the nRF52840 without Nordic's binaries, and does it work?
It builds, links and runs in an emulator. **It has not run on a real board.**

## What is in it

| Path | What |
|---|---|
| `port/` | The chip's part: OpenThread's loop, the settings, and the small C library in `chipsharp_openthread_libc.c` and `libc/` |
| `programs/` | The C# programs that were measured and run |
| `renode/` | Three of Renode's models, extended, with the board and the scripts of the runs |
| `chipsharp.patch` | The edits to ChipSharp: the interrupts' priority, the link, the storage's end, the `thread` capability |
| `build.py`, `build.sh`, `run.sh` | Build everything; run two emulated boards |

## What it builds from

None of these is in the folder.

| What | Commit or version | Licence of the parts used |
|---|---|---|
| ChipSharp | `4c2ef25f` | MIT |
| [ot-nrf528xx](https://github.com/openthread/ot-nrf528xx) | `c102353f37488017c3095993142764a24f81a0e2` | BSD-3-Clause |
| its `openthread` submodule | `cbb66cc04bd31a7f5472cae748a2714cd4e594e8` | BSD-3-Clause |
| that one's `mbedtls` submodule | `82e69999f91126589a28b70dd75b69fbcabe2711` (3.6.8) | Apache-2.0 |
| LLVM and Renode | 23.1.6 and 1.17.1, as `chipsharp setup` pins them | |

ot-nrf528xx also has files under Nordic's own licence, for Nordic's chips only: `dependencies/`, `config/`,
`libraries/`, `softdevice/` and part of `drivers/`. The trial uses none of them. `port/` has its own versions of the
few headers that the other files ask for.

## Running it again

```bash
git clone https://github.com/openthread/ot-nrf528xx && cd ot-nrf528xx
git checkout c102353f37488017c3095993142764a24f81a0e2 && git submodule update --init --recursive
export OT_NRF528XX=$PWD CHIPSHARP_LLVM_BIN=<LLVM 23.1.6>/bin RENODE=<Renode 1.17.1>/renode
cd <this folder>
./build.sh            # about two minutes; the .NET 10 SDK is on PATH
./run.sh router       # or enddevice, or code
```

Everything goes to `work/`, which git ignores. Keep it that way: board A prints the emulated network's key.

## Results

Sizes of whole programs. The chip leaves 784 KB of flash for a program and has 256 KB of RAM; the RAM here is without the
heap and the 8 KB stack.

| Program | Flash | RAM |
|---|---|---|
| no Thread (`base`) | 4.9 KB | 140 bytes |
| router (`router`, `ftd`) | 186.0 KB | 22.0 KB |
| router that can also join by code (`ftdj`) | 227.2 KB | 28.8 KB |
| the same with 32 children and 160 buffers (`BIG=1`) | 227.4 KB | 47.9 KB |
| end device that can join by code (`end`, `mtdj`) | 177.4 KB | 23.9 KB |

Two emulated boards, the radio's driver unchanged:

| Run | Joined after | Messages answered |
|---|---|---|
| `router`: B has A's credentials | 1.27 s | 20 of 20 |
| `enddevice`: the same, as an end device | 1.44 s | 20 of 20 |
| `code`: B joins with a code, A lets it in | 11.7 s | 5 of 5 |

- At most 3.5 KB of the 8 KB stack was used.
- While joining by code, one run of OpenThread's loop took up to 1.85 s. The C# program stands still for that long.
- B asked to be a router in the first run and was still a child when it ended, so becoming a router was not seen.

## What the emulator does not show

- Renode's own radio model cannot send an 802.15.4 frame to its end, so the three models in `renode/` were extended until
  the driver could run. The runs prove the software's logic, not the radio's timing on the chip.
- Renode counts one instruction a cycle: the chip is slower.
- Erasing a flash page stops the chip for up to 85 ms. Renode does not model it.
- The driver waits for the 32.768 kHz crystal, for ever if it does not start.
