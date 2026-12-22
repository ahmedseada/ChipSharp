# The two-chips simulator's scenarios

Runs of tools/rp2040-sim/two-chips.mjs, two simulated chips wired together, recorded once with the Node simulators on
Linux (2026-12-22: the programs built by ChipSharp at commit 507ecc28, the runs made by main's tools/ of commit
cdca9dd5; Node.js 22.24.0, rp2040js 1.4.1, rp2350js at the commit tools/rp2350-sim/setup.mjs pins with its six patches,
avr8js 0.21.1) so that chipsim two-chips (src/ChipSharp.Simulators/Rp2/TwoChips.cs) can be compared with two-chips.mjs
run for run. The tests made no runs of their own that could be kept (theirs build their programs each time), so these
are new programs, written for these runs: each end of an I2C bus (a controller, an `I2cTarget`), of an SPI bus (a
controller, an `SpiPeripheral`), of a serial line (one that asks, one that answers) and of a LIN bus (a `LinCommander`,
a `LinResponder`), for the boards they run on: the Raspberry Pi Pico (`pico`, an RP2040), the RP2350-Zero
(`rp2350-zero`, an RP2350) and the Uno (`uno`, an ATmega328P). The pairs are RP2040 and RP2040, RP2040 and RP2350 both
ways, RP2040 and Uno both ways, RP2350 and Uno, over I2C, SPI, `--uart` and `--lin`, with `--low`, `--show`, `--input`,
`--wire` and `--late` in some; the last runs are two-chips.mjs's refusals (exit code 2) and a run its main loop stops
(exit code 3). Each runs 10 to 70 ms of simulated time.

- `scenarios.jsonl`: one run a line: its `id`, `"script": "two-chips.mjs"`, the `chips` (rp2040, rp2350, atmega328p),
  the `programs` (files of `programs/`, named by their SHA-256: the controller's, then the device's), the `sources` they
  were built from (a folder of `src/` and the target), the `args` two-chips.mjs got after the script (with `{program:A}`
  and `{program:B}` in place of the two programs), the `inputs` (none), the `expected` files and the `exit` code it
  gave.
- `expected/<id>.txt`: what two-chips.mjs printed, with the same placeholders in place of the programs' paths;
  `<id>.stderr.txt` what it wrote to standard error, when anything (a line of rp2040js's or rp2350js's ConsoleLogger
  would start with `{wall-clock}` in place of the time of day; none does).
- `src/<name>/`: the programs' C# (`Program.cs`) and project, as an example's. They are not in ChipSharp.slnx, and
  nothing that looks at examples/ sees them.

## Building the programs again

With the chipsharp CLI built from the repository (`dotnet build src/ChipSharp.Cli -c Release`, which gives
`src/ChipSharp.Cli/bin/Release/net10.0/chipsharp`), LLVM's clang and tools named for it (`CHIPSHARP_CLANG` and
`CHIPSHARP_LLVM_BIN`, here `/root/llvm23/bin/clang` and `/root/llvm23/bin`) and zig in chipsharp setup's tools folder
(here `/root/.local/share/ChipSharp/tools/zig-0.17.1`), each program is built as an example is, from its folder:

```sh
cd tests/scenarios/two-chips/src/I2cController
dotnet build -c Release
chipsharp build -t pico           # chipsharp-output/pico/I2cController.uf2
chipsharp build -t rp2350-zero    # chipsharp-output/rp2350-zero/I2cController.uf2
```

The programs without "Uno" in their name are built for `pico` and `rp2350-zero`, the others for `uno` (a `.hex`). A
program built again is the same file only with the same ChipSharp; one that differs is a new program, under its own
SHA-256, and its runs are recorded again.

## Recording them again

With main's tools/rp2040-sim, tools/rp2350-sim and tools/avr-sim, each folder with its `npm ci` (rp2350-sim's runs its
setup.mjs, which builds `dist/rp2350js.mjs`), each line of `scenarios.jsonl` is run from any folder as

```sh
node tools/rp2040-sim/two-chips.mjs <program A> <program B> <the rest of args>
```

its standard output and standard error kept with the two paths replaced by `{program:A}` and `{program:B}`, and its exit
code.
