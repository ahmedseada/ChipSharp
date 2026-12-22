# The RP2040 simulator's scenarios

Every run of tools/rp2040-sim/run.mjs the tests made (720 runs, the Raspberry Pi Pico), recorded once from the test
suite on Linux (2026-12-22, ChipSharp at commit 00b09e3, rp2040js 1.4.1, Node.js 22.24.0; the test project built in
Release, then in Debug) so that another simulator of the RP2040 (chipsim's) can be compared with rp2040-sim run for run;
and in `docs.jsonl` the run.mjs commands of the examples' READMEs and of docs/ that need no hardware (35 runs). The
runs' expected files were made again on the simulators of commit b2337ae8 (2026-12-22): each run replayed from its
program, arguments and inputs as recorded, the tests not run again; `docs.jsonl` was run on b2337ae8.

Ids 0001 to 0581 are the Release build's runs; 0582 to 0720 the Debug build's that Release had not made (139: the same
tests, but their programs use ChipSharp.Hardware or ChipSharp.Components, whose IL is then the Debug build's, so the
program, or for the live loader the frames uploaded to it, differ). Within each, the runs are in the order the tests
made them, by namespace of tests/ChipSharp.Tests: Pico, Rp2350, Conformance, Catch, Measurements, then the others.

The run with --profile is the measurement harness's (MeasurementTests runs it, but only on Windows: it was run here as
the command, `ChipSharp.Tests.dll measure --chips pico --programs '^(samples/Square|examples/ch32v003-blink)$' --engines
native,hybrid`, the test's programs and engines on the Pico).

- `scenarios.jsonl`: one run a line: its `id`, the `chip`, the `program` (a file of `programs/`, named by its SHA-256),
  the `args` run.mjs got after the script (with `{program}`, `{uart0}`, `{usb-file}`, `{flash-file}`, `{profile}`,
  `{input:<name>}` and `{output:<name>}` in place of the files the test made), the `inputs` (files of `inputs/`), the
  `expected` files and the `exit` code rp2040-sim gave. `{input:<name>}` is a file run.mjs only reads (a --send-file's
  bytes, --profile-waits' list): `inputs/<id>.<name>.bin`. `{output:<name>}` is a file inside a device's option that the
  run wrote (a --spi flash's or memory's file, a display's picture, --usb-disk-read's disk): put in place from `inputs`
  first when it has one (the test had made the file), and compared with `expected` after. `{flash-file}` likewise: put
  in place from `inputs` first when it has one.
- A file of `inputs/` or `expected/` larger than 1 MB is kept compressed, as `<name>.gz` (gzip -9 -n: 8 files: three of
  16 MB, four of 4 MB, one of 1.1 MB; the --flash-file images and the --spi flashes are mostly erased flash): the lines
  that name it name its `.gz`, and its bytes are what `gzip -d` gives.
- `expected/<id>.txt`: what rp2040-sim printed, with the same placeholders in place of those files' paths;
  `<id>.stderr.txt` what it wrote to standard error, when anything (no run's has a line of rp2040js's ConsoleLogger,
  which starts with the time of day: it would be `{wall-clock}` there); `<id>.uart0.bin` (and `.usb-file.bin`,
  `.flash-file.bin`, `.profile.bin`, `.<name>.bin` for `{output:<name>}`) the bytes it wrote to those files. A file the
  run did not write has no expected file (and must not be written).
- `"fixedNow"`: the test gave a DS1307 with no date (`--i2c <bus>:<address>=ds1307`), which starts from the PC's time:
  the recorder passed the test's run through unchanged and recorded a second run of the same program, inputs and
  arguments but `ds1307@2026-12-22T12:00:00` (devices/ds1307.mjs: a date and time, running; the same start as the PC's
  time then), so that runs can be compared: 0206, 0619.
- `"pcSockets": true`: the run has a part whose sockets are the PC's real ones (`--serial <port>=espat`, `--spi
  <bus>=w5500@...`; devices/espat.mjs, w5500.mjs, pc-sockets.mjs): what the PC's network does, and when in simulated
  time, can differ from one run to the next, so these are compared without the times at the start of the lines. Recorded
  with no server or client of the PC's on the ports they name: d009, d010.
- No run crashed the Node.js harness itself (no JavaScript error in standard error): none has `"nodeCrash": true`.
- `docs.jsonl`: the same for the documented commands (ids d001 on), each example built on its own with `dotnet build -c
  Release` (so its libraries are Release builds) and `chipsharp build -t <target>`, the command run from a folder that
  stands in for the example's (`chipsharp-output\<target>\<Name>.uf2` is `{program}`; a picture or disk file named there
  is an `{output:<name>}`). A line with `"script": "two-chips.mjs"` is a run of tools/rp2040-sim/two-chips.mjs, two
  chips wired together (d007, d015): its `args` start with both programs (here the same one, `{program}` twice). From these lines as they were at commit b2337ae8,
  when docs.jsonl was run (W6e's P6 then put `chipsim` commands first on some of them, with run.mjs's kept as the
  reference; a re-record reads the lines of its own day, and `git show b2337ae8:<file>` shows the ones cited here):
  examples/pico-air-quality/README.md:59, examples/pico-apa102/README.md:37, examples/pico-battery-clock/README.md:46,
  examples/pico-compass/README.md:48, examples/pico-displays/README.md:49, examples/pico-distance-light/README.md:47,
  examples/pico-dmx-sender/README.md:52, examples/pico-environment/README.md:46, examples/pico-espat-web/README.md:40,
  examples/pico-ethernet-page/README.md:45, examples/pico-hc12-radio/README.md:48, examples/pico-large-tft/README.md:48,
  examples/pico-led-keys/README.md:42, examples/pico-light-heat/README.md:46, examples/pico-lin/README.md:74,
  examples/pico-lora-button/README.md:48, examples/pico-lora-sx1262/README.md:46, examples/pico-modbus-can/README.md:53,
  examples/pico-music-box/README.md:45, examples/pico-nfc-reader/README.md:48, examples/pico-oleds/README.md:44,
  examples/pico-orientation/README.md:51, examples/pico-pulse/README.md:49, examples/pico-sd-log/README.md:47,
  examples/pico-tft-3wire/README.md:44, examples/pico-thermocouple/README.md:49, examples/pico-touch-pads/README.md:46,
  examples/pico-touch-paint/README.md:56, examples/pico-usb-drive/README.md:32, examples/pico-usb-keyboard/README.md:38,
  examples/pico-usb-midi/README.md:34, examples/pico-usb-serial/README.md:45, examples/pico-ws2812/README.md:38,
  examples/rp2040-w25q128-blink/README.md:40, docs/hardware/simulator.md:211, docs/targets/pico.md:21,
  docs/targets/rp2040-w25q128.md:31 (a command two of them give is kept once). Not run, as they name no program the
  repository builds: docs/hardware/simulator.md:91 (two-chips.mjs with Controller.uf2 and Device.uf2: the reader's own
  controller and device programs, which no example builds); docs/hardware/simulator.md:92 (two-chips.mjs with
  Controller.uf2 and Device.hex: the reader's own programs, which no example builds); docs/hardware/simulator.md:93
  (two-chips.mjs with Sender.uf2 and Receiver.hex: the reader's own programs, which no example builds);
  docs/hardware/simulator.md:358 (PdkSharp.Pico.uf2 is PdkSharp's firmware, not in this repository, and the line ends in
  "..."); docs/hardware/simulator.md:359 (PdkSharp.Pico.uf2 is PdkSharp's firmware, not in this repository, and the line
  ends in "..."); docs/targets/pico.md:70 (<Name>.uf2 stands for the reader's program); docs/tools/setup.md:326 ("node
  tools\rp2040-sim\run.mjs ..." names no program).

The tests themselves are not recorded: which test made a run is not kept, and a run's expected text is rp2040-sim's, not
the test's verdict. A run made more than once (by several tests, or in both configurations) with the same program,
arguments and inputs is kept once.

