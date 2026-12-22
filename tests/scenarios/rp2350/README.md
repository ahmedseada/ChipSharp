# The RP2350 simulator's scenarios

Every run of tools/rp2350-sim/run.mjs the tests made (98 runs, the RP2350-Zero, and the Pico Plus 2 with --psram),
recorded once from the test suite on Linux (2026-12-22, ChipSharp at commit 00b09e3, rp2350js at b0d4cd4
(tools/rp2350-sim/setup.mjs), Node.js 22.24.0; the test project built in Release, then in Debug) so that another
simulator of the RP2350 (chipsim's) can be compared with rp2350-sim run for run; and in `docs.jsonl` the run.mjs
commands of the examples' READMEs and of docs/ that need no hardware (17 runs). The runs' expected files were made again
on the simulators of commit b2337ae8 (2026-12-22): each run replayed from its program, arguments and inputs as recorded,
the tests not run again; `docs.jsonl` was run on b2337ae8.

Ids 0001 to 0083 are the Release build's runs; 0084 to 0098 the Debug build's that Release had not made (15: the same
tests, but their programs use ChipSharp.Hardware or ChipSharp.Components, whose IL is then the Debug build's, so the
program differs). Within each, the runs are in the order the tests made them, by namespace of tests/ChipSharp.Tests:
Pico, Rp2350, Conformance, Catch, Measurements, then the others.

- `scenarios.jsonl`: one run a line: its `id`, the `chip`, the `program` (a file of `programs/`, named by its SHA-256),
  the `args` run.mjs got after the script (with `{program}`, `{uart0}` and `{usb-file}` in place of the files the test
  made), the `inputs` (files of `inputs/`), the `expected` files and the `exit` code rp2350-sim gave.
- `expected/<id>.txt`: what rp2350-sim printed, with the same placeholders in place of those files' paths;
  `<id>.stderr.txt` what it wrote to standard error, when anything (no run's has a line of rp2350js's ConsoleLogger,
  which starts with the time of day: it would be `{wall-clock}` there); `<id>.uart0.bin` (and `.usb-file.bin`) the bytes
  it wrote to those files. A file the run did not write has no expected file (and must not be written).
- No run has a DS1307 without a date (which would read the PC's clock).
- No run has a part with the PC's real sockets (an espat modem, a W5500): none has `"pcSockets": true`.
- No run crashed the Node.js harness itself (no JavaScript error in standard error): none has `"nodeCrash": true`.
- `docs.jsonl`: the same for the documented commands (ids d001 on), each example built on its own with `dotnet build -c
  Release` (so its libraries are Release builds) and `chipsharp build -t <target>`, the command run from a folder that
  stands in for the example's (`chipsharp-output\<target>\<Name>.uf2` is `{program}`). From these lines as they were at commit b2337ae8,
  when docs.jsonl was run (W6e's P6 then put `chipsim` commands first on some of them, with run.mjs's kept as the
  reference; a re-record reads the lines of its own day, and `git show b2337ae8:<file>` shows the ones cited here):
  examples/rp2350zero-adc-pwm/README.md:26, examples/rp2350zero-blink/README.md:26,
  examples/rp2350zero-button/README.md:28, examples/rp2350zero-clock/README.md:26,
  examples/rp2350zero-i2c-lcd1602/README.md:26, examples/rp2350zero-i2c-mpu6050/README.md:26,
  examples/rp2350zero-rgb-led/README.md:39, examples/rp2350zero-sd-log/README.md:36,
  examples/rp2350zero-servo/README.md:26, examples/rp2350zero-seven-segment/README.md:26,
  examples/rp2350zero-spi-shift-register/README.md:26, examples/rp2350zero-timer-blink/README.md:26,
  examples/rp2350zero-traffic-light-m3/README.md:26, examples/rp2350zero-traffic-light/README.md:34,
  examples/rp2350zero-uart-echo/README.md:28, examples/rp2350zero-usb-serial/README.md:48,
  docs/targets/pico-plus2.md:29, docs/targets/rp2350.md:31 (a command two of them give is kept once). Not run, as they
  name no program the repository builds: docs/targets/rp2350.md:79 (Name.uf2 stands for the reader's program).

The tests themselves are not recorded: which test made a run is not kept, and a run's expected text is rp2350-sim's, not
the test's verdict. A run made more than once (by several tests, or in both configurations) with the same program,
arguments and inputs is kept once.

