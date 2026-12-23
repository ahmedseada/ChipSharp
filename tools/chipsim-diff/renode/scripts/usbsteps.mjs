// Writes the USB steps files (steps/replay/usb_*.steps): the Black Pill's USB core driven as ChipSharp's runtime drives
// it (renode/usbdriver.py), with Renode's USB host terminal on it. Rerun after changing them here:
//   node tools/chipsim-diff/renode/scripts/usbsteps.mjs
import { writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const steps = join(dirname(fileURLToPath(import.meta.url)), '..', 'steps', 'replay');
const B = 0x50000000;
const hex = (n) => '0x' + n.toString(16).padStart(8, '0');

// every register the core's model defines (and two it does not: 0x2C, host mode's, and 0x100), after reset
function dump() {
  const offs = [0x0, 0x4, 0x8, 0xC, 0x10, 0x14, 0x18, 0x1C, 0x20, 0x24, 0x28, 0x2C, 0x38, 0x3C, 0x40, 0x54, 0x100];
  for (let i = 0; i < 15; i++) offs.push(0x104 + 4 * i);
  offs.push(0x800, 0x804, 0x808, 0x810, 0x814, 0x818, 0x81C, 0x828, 0x82C, 0x830, 0x834, 0x838, 0x83C, 0x844, 0x884);
  for (let n = 0; n < 9; n++) for (const d of [0x0, 0x8, 0x10, 0x14, 0x18]) offs.push(0x900 + 0x20 * n + d);
  for (let n = 0; n < 9; n++) for (const d of [0x0, 0x8, 0x10, 0x14]) offs.push(0xB00 + 0x20 * n + d);
  offs.push(0xE00, 0x1000);
  return offs.map((o) => 'r ' + hex(B + o));
}

const write = (name, lines) => writeFileSync(join(steps, name + '.steps'), lines.join('\n') + '\n');

// the whole of a run: the host terminal from the start, the driver's start-up, the enumeration at 1 and 2 s, the port's
// opening, the bytes both ways, and the model's edges (a packet too long, the OUT endpoint NAKing, the FIFOs flushed,
// the status read without a pop, an empty FIFO read, a reset of the core)
write('usb_full', ['replay blackpill-usb', ...dump(),
  'register', 'startup',
  'run 25000000', 'connect',
  'run 975000000', 'isr', 'poll 3',
  'run 999700000',
  '# typed before the port is open: kept by the terminal until the host opens it',
  'rxs usb_uart ab',
  'isr', 'poll 12',
  'rxs usb_uart hello', 'poll 3',
  'say greeting', 'poll 3',
  'say line', 'poll 3',
  '# 70 bytes at once: a packet longer than the endpoint, dropped',
  'rxs usb_uart 0123456789012345678901234567890123456789012345678901234567890123456789', 'poll 3',
  '# the OUT endpoint NAKing: the packet dropped; then not, and the next one taken',
  'call nak_out', 'rxs usb_uart nak', 'poll 2', 'call cnak_out', 'rxs usb_uart ack', 'poll 2',
  '# a packet left in the receive FIFO, flushed',
  'rxs usb_uart xyz', 'run 100000', 'r 0x50000014', 'call flush_rx', 'r 0x50000014', 'r 0x5000001c', 'isr', 'poll 1',
  '# the status read without a pop, twice, then popped',
  'rxs usb_uart q', 'run 100000', 'r 0x5000001c', 'r 0x5000001c', 'r 0x50000014', 'isr', 'poll 1',
  '# the receive FIFO read empty',
  'r 0x50001000', 'r 0x50001000',
  '# an IN packet half given, the host waiting; its FIFO flushed, then a whole one',
  'call partial_tx', 'poll 1', 'call flush_tx3', 'r 0x50000978', 'r 0x50000960', 'poll 1',
  'call partial_tx', 'call finish_tx', 'poll 2',
  '# every transmit FIFO flushed',
  'call flush_tx_all', 'r 0x50000010', 'poll 1',
  '# the session request interrupt (VBDEN at bit 21 of GCCFG, where the F411 has NOVBUSSENS) unmasked, then cleared',
  'r 0x50000014', 'call unmask_srq', 'r 0x50000014', 'call clear_srq', 'r 0x50000014', 'poll 1',
  "# the core's interrupt line masked (GAHBCFG), a byte typed, then unmasked",
  'call mask_all', 'rxs usb_uart m', 'poll 1', 'r 0x50000014', 'call unmask_all', 'isr', 'poll 2',
  "# the core reset: its registers back to reset, its FIFOs empty; the host's next bytes find no endpoint",
  'rxs usb_uart r', 'run 100000', 'reset usb', 'r 0x50000014', 'r 0x50000b40', 'r 0x50000800',
  'rxs usb_uart after', 'poll 3',
  ...dump()]);

// the driver connects after the host's first try (1 s): the bus reset waits for the connection (SDIS cleared)
write('usb_late', ['replay blackpill-usb', 'register', 'startup',
  'run 25000000', 'run 975000000', 'isr', 'r 0x50000014', 'run 500000000',
  'connect', 'isr', 'r 0x50000014', 'run 499700000', 'isr', 'poll 12',
  'rxs usb_uart late', 'poll 3']);

// endpoint 0 is no control endpoint at the host's first try (2 s): it tries again 1 s later, three times in all
write('usb_retry', ['replay blackpill-usb', 'register', 'startup',
  'run 25000000', 'connect', 'run 975000000', 'isr', 'poll 2',
  'call ep0_bulk', 'run 999800000', 'isr', 'r 0x50000014', 'run 500000000',
  'call ep0_control', 'run 499900000', 'isr', 'poll 12', 'rxs usb_uart retried', 'poll 3']);

// endpoint 0 never a control endpoint: the three tries fail, and the host gives up
write('usb_giveup', ['replay blackpill-usb', 'register', 'startup',
  'run 25000000', 'connect', 'run 975000000', 'isr', 'poll 2',
  'call ep0_bulk', 'run 999800000', 'isr', 'run 1000000000', 'isr', 'run 1000000000', 'isr', 'run 1000000000', 'isr',
  'r 0x50000014', 'run 1000000000', 'isr']);

// the steps at times off the quantum's grid: the terminal's bytes and the host's packets wait for the next sync point,
// a quantum after the start of the RunFor that follows
write('usb_offgrid', ['replay blackpill-usb', 'register', 'startup',
  'run 25000000', 'connect', 'run 975000000', 'isr', 'run 1000000000', 'isr',
  'run 30000', 'isr', 'run 30000', 'isr', 'run 30000', 'isr', 'run 30000', 'isr', 'run 30000', 'isr',
  'run 70000', 'isr', 'run 70000', 'isr', 'run 70000', 'isr', 'run 70000', 'isr', 'run 70000', 'isr',
  'run 130000', 'isr', 'run 130000', 'isr', 'run 130000', 'isr', 'run 130000', 'isr', 'run 130000', 'isr',
  'run 250000', 'isr', 'run 250000', 'isr',
  'rxs usb_uart odd', 'run 50000', 'isr', 'run 50000', 'isr', 'run 150000', 'isr', 'run 33333', 'isr', 'poll 3']);
