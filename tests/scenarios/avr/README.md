# The AVR simulator's scenarios

Every run of tools/avr-sim/run.mjs the tests made (354 runs: 319 on the ATmega328P, 20 on the ATtiny85, 15 on the
ATmega32U4), recorded once from the test suite on Linux (2026-12-22, ChipSharp at commit 9ba7abd) so that chipsim's AVR
chips can be compared with avr-sim run for run (docs/contributing/chipsim-avr.md). Every run was recorded again at
main's run.mjs as of commit f4ed275, and again as of commit 710767b (the same placeholders, CRLF kept): each time only
0266's standard error changed, the usage text with main's new parts (--serial; then pack E's and --tm1638).

Runs 0355 to 0366 were recorded later the same way (main's run.mjs as of commit 77c7c0a, each run twice and the same
both times): `--serial` with the devices of tools/rp2040-sim/devices/serial-devices.mjs (0355 passes only with the
interrupt delay run.mjs applies with --serial; the ESP-AT rows open no socket of the PC's, so they repeat). Their
programs are small ChipSharp programs written for these runs; each one's C# is in `sources/<name>/Program.cs`.

- `scenarios.jsonl`: one run a line: its `id`, the `chip`, the `program` (a file of `programs/`, named by its SHA-256),
  the `args` run.mjs got after the script (with `{program}`, `{usart0}`, `{usb-file}`, `{eeprom-file}` and
  `{input:<name>}` in place of the files the test made), the `inputs` (files of `inputs/`), the `expected` files and the
  `exit` code avr-sim gave.
- `expected/<id>.txt`: what avr-sim printed, with the same placeholders in place of those files' paths;
  `<id>.stderr.txt` what it wrote to standard error, when anything; `<id>.usart0.bin` (and `.usb-file.bin`,
  `.eeprom.bin`) the bytes it wrote to those files.

The tests themselves are not recorded: which test made a run is not kept, and a run's expected text is avr-sim's, not
the test's verdict.
