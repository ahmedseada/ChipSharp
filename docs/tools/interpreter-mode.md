# Interpreter mode (experimental)

`--engine interpreter` builds a program as **ChipSharp bytecode** run by a small VM in C (`src/ChipSharp.Runtime.Vm`,
see [Bytecode](../contributing/how-it-works.md#bytecode)), linked with the chip's own runtime: the same hardware contract, the same runtime functions,
the same layout of every object, so the program prints what its native build prints. The backend conformance suite
runs every corpus program through it on the PC (`host-vm`, and the reference VM: `host-bytecode`), the ESP32-C5
(`esp32c5-devkitc+vm`), the Uno (`uno+vm`) and the STM8S103 (`stm8s103-board+vm`), each with a list of what the chip
does not take and why; the Pico runs every sample through it.

**The verdict, measured: it does not make bigger programs fit, so it stays an experiment.** The measurement command
(see [Measurements](../contributing/tests.md#measurements); its summary is
[tests/ChipSharp.Tests/Measurements/baseline-interpreter.md](../../tests/ChipSharp.Tests/Measurements/baseline-interpreter.md))
built and ran every corpus program and example both ways on every chip:

| Chip | The VM's fixed cost (flash) | An interpreter build is the smaller | Slower (compute cycles, geometric mean) | Programs that fit natively and not with it |
|---|---:|---|---:|---:|
| Pico | 7.6 KB | never | 6.8× | 0 |
| ESP32-C5 | 7.4 KB | never | 15.2× | 0 |
| CH32V003 | 7.2 KB | never (from 85 KB of native program, five times its flash) | 7.6× | 17 |
| Uno | 9.7 KB | from 16 KB of native program (none such fits it natively) | 8.4× | 9 |
| STM8S103 | 5.2 KB | from 13 KB of native program (none such fits it natively) | 9.5× | 37 |

- **A fixed cost of 5 to 10 KB of flash**: the VM and its glue, with the handlers of the program's own opcodes only.
  The bytecode never pays it back on the Pico, the ESP32-C5 or the CH32V003: with the image's tables and constants it
  takes no less flash than the program's native code (on those chips the difference grows with the program, the
  summary's slope), so an interpreter build is never the smaller. On the Uno and the STM8S103 it would be, from
  programs of 16 and 13 KB of native code on, which do not fit those chips natively either.
- **6.8 to 15 times slower** (compute cycles, geometric means per chip), and more RAM: the VM's stack and the statics
  it keeps for the program. 63 programs that fit natively no longer fit with it; none that is too big natively fits.

**What it is for: live upload on the big chips.** A firmware for live upload (`--live-loader`) is flashed once: the
chip's live loader (`chipsharp_live.c`), a VM with every opcode, a thunk for every runtime function of the stable list
(`BytecodeAbi`, ABI 3) and the program built into it. From then on `chipsharp run --live` uploads each build of the
program over the console's serial line, a few seconds for a program of some KB, without flashing again: the loader
keeps it in flash (two slots, the one before kept until the new one is whole), checks it and runs it; the program
built in runs until the first upload. That is the Pico (2 MB of flash: the firmware takes some 140 KB of it), in
rp2040js, and the ESP32-C5, in chipsim (its firmware's heap is 96 KB, `"vm": { "liveHeap" }` in `esp32c5.json`, as
the whole runtime is in its SRAM): the tests build every example of both as such a firmware and upload the next one
into it while it runs. The CH32V003 and the STM8S103 have the loader, but a VM for any program does not fit their 16
and 8 KB of flash (108 and 69 KB); the Uno keeps an upload in RAM, where the AVR's VM cannot read its image, so it
has none.

```powershell
chipsharp flash --engine interpreter --live-loader -t pico Blink.dll   # once: the firmware, with Blink built in
chipsharp run --live -t pico Blink.dll                                 # then: upload, run, and again at each build
chipsharp build --emit bytecode -t pico Blink.dll                      # the bytecode alone (Blink.csbc), which run takes too
```

`chipsharp run` finds the board's port (or `--port COM5`), says hello to the loader (a clear message when the firmware
has none), uploads the program (not again when it is the one the board runs, unless `--always`) and shows its console;
with `--live` it uploads again each time the `.dll` or `.csbc` changes. A program that uses pin, timer or uart events
runs its handlers in the firmware too (the functions their interrupts' entries call first are ABI 3's); the program's
delays and `Console.Read` poll the loader, so an upload comes through whatever the program before is doing.

Limits:

- Slower and bigger than native code, above; on the Uno and the STM8S103 most programs that fit natively do not with
  the VM (`BackendSkips` lists each), and the STM8S103's VM refuses a program that computes with `double` (SDCC's is
  32-bit) where native code would too.
- An upload is refused, and the program before runs on, when the firmware cannot run it: a later ABI (re-flash the
  firmware), a runtime function its runtime has not, more statics (4 KB), constant data with addresses (4 KB) or static
  references (64) than it keeps room for. The stable list's 316 functions are append-only: an image says the lowest ABI
  whose list has all it calls, and a firmware runs that ABI and every earlier one; 226 have a signature
  (`BytecodeAbiSignatures`, from the corpora's and the examples' calls) and so a thunk in the firmware.
- The console is shared: the loader takes the frames out of it (they start with a byte UTF-8 text never has), the
  program reads the rest. A program that opens the console's UART as a `Uart` port itself takes the loader's line away.
- An event the program before started and the one now running does not handle is cleared when it comes (a timer is
  stopped); the pins it set stay as they are.
- Inline arrays are the native code's only: a collection expression as a span (`Span<byte> data = [1, 2, count];`),
  the arguments of a `params` span (`I2c.Write(bus, address, register, value)`), ChipSharp.Hardware's `Bytes16` and the
  other buffers, a struct marked `[InlineArray]`. `chipsharp check -t host-vm` names each place; `stackalloc` or an
  array does the same here ([Stack buffers](../language/what-compiles.md#stack-buffers)).
- A program that fails stops the chip, as natively (`try`/`catch` is not there yet): the loader is not heard until a
  reset, which starts the upload it keeps again, so one that fails at once needs the firmware flashed again.
