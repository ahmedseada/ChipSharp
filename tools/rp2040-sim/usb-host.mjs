// A USB host on the RP2040's and the RP2350's USB controller (rp2040js's and rp2350js's RPUSBController, the same model),
// for the USB console of a board whose "consolePort" is "usb" (src/ChipSharp.Runtime.Shared/chipsharp_usb_cdc.c and
// chipsharp_rp2_usb.c): it enumerates the device as Windows does, opens its CDC serial port as a terminal does (115200
// baud, DTR and RTS on), prints what the console writes, types text into it, and does the 1200-baud touch. For
// tools/rp2040-sim/run.mjs and tools/rp2350-sim/run.mjs, whose options and lines are tools/avr-sim's for the ATmega32U4
// (usb32u4.mjs's host): the same host, on another controller.
//
// rp2040js's model runs the device's side far enough for a CDC function (its USBCDC helper, which Wokwi drives
// MicroPython's REPL with, is not used: it opens the port without SET_LINE_CODING, sends its class request to the device
// rather than the interface, and cannot wait to open the port, nor touch it): a SETUP is put in the DPRAM with SETUP_REC
// set; a buffer the program makes AVAILABLE is taken at once (BUFF_STATUS) and, for an IN, handed to the host 10
// microseconds later (onEndpointWrite); an OUT buffer made AVAILABLE asks the host for its bytes (onEndpointRead), which
// it gives when it has them (endpointReadDone); a bus reset is BUS_RESET 10 ms after the host asks for it. It does not
// look at the address, the data toggles, a STALL, nor at how a buffer is made AVAILABLE; this host checks those from
// the program's writes (the registers' and the DPRAM's) and reports what is wrong as "USB error: ..." (exit code 3):
//
//   - the controller connected to the PHY (USB_MUXING TO_PHY) with VBUS present (USB_PWR's VBUS_DETECT and its
//     override, as the boards wire no VBUS to the block), when the pull-up goes on
//   - a buffer control made AVAILABLE in a write of its own, after its other bits (RP2040 datasheet 4.1.2.5.1)
//   - endpoint 0's packets DATA1 from each SETUP on, alternating; the status stage DATA1; the bulk endpoints' toggles
//     from DATA0 after SET_CONFIGURATION, alternating
//   - SET_ADDRESS's address taken only after its status stage (USB 2.0 9.4.6), and answered at from then on
//   - the device qualifier STALLed (a full-speed device has none: USB 2.0 9.6.2), and no other request
//   - nothing on the console's bulk IN endpoint before the port is first opened
//
// The host: 100 ms after the pull-up goes on, a bus reset; 10 ms after it ends, the enumeration Windows does:
// GET_DESCRIPTOR of the device (64 bytes asked, at address 0), SET_ADDRESS 5, GET_DESCRIPTOR of the device (18), of the
// device qualifier (STALL expected), of the configuration (9, then its total), of strings 0, 2 and 1, SET_CONFIGURATION
// 1; the CDC ACM function found from the configuration (the interface association, the communications and data
// interfaces, the bulk IN and OUT endpoints); then the port opened (or at --usb-open's time): SET_LINE_CODING 115200 8N1,
// SET_CONTROL_LINE_STATE DTR and RTS. While it is open, what the bulk IN endpoint sends is the console's output, and
// text typed goes out over the bulk OUT endpoint, a packet at a time, when the device has a buffer ready for it. A
// transaction every 20 microseconds of simulated time at most.
//
// A program with other USB classes beside the console (UsbKeyboard and the others): usb-classes.mjs is their PC's side, on
// the same transfers; its options are in USB_OPTIONS too.
//
// Left out (the console does not need them): the bus's timing and electrical side, suspend and resume, remote wake-up,
// SOF, the interrupt endpoint's notifications (never read: the device sends none), more than one configuration.

import { CLASS_OPTIONS, CLASS_USAGE, parseClassOption, UsbClasses } from './usb-classes.mjs';

const ATTACH_MS = 100; // the host's wait after the attach (USB 2.0 7.1.7.3: at least 100 ms)
const RESET_RECOVERY_MS = 10; // after the bus reset (USB 2.0 7.1.7.5: TRSTRCY)
const ADDRESS_RECOVERY_MS = 2; // after SET_ADDRESS (USB 2.0 9.2.6.3)
const TRANSFER_LIMIT_MS = 500; // a control transfer that takes longer is an error
const STEP_US = 20;
const DEVICE_ADDRESS = 5;

// The registers (offsets in the block) and their bits
const ADDR_ENDP = 0x00;
const MAIN_CTRL = 0x40;
const SIE_CTRL = 0x4c;
const USB_MUXING = 0x74;
const USB_PWR = 0x78;
const CONTROLLER_EN = 1 << 0;
const HOST_NDEVICE = 1 << 1;
const PULLUP_EN = 1 << 16;
const TO_PHY = 1 << 0;
const VBUS_DETECT = 1 << 2;
const VBUS_DETECT_OVERRIDE_EN = 1 << 3;

// The DPRAM's buffer controls, 0x80 (EP0 IN) to 0xfc (EP15 OUT), buffer 0's bits
const BUFFER_CONTROLS = 0x80;
const AVAILABLE = 1 << 10;
const STALL = 1 << 11;
const DATA1 = 1 << 13;
const LENGTH = 0x3ff;

const REQUESTS = {
  0: 'GET_STATUS', 1: 'CLEAR_FEATURE', 3: 'SET_FEATURE', 5: 'SET_ADDRESS', 6: 'GET_DESCRIPTOR', 8: 'GET_CONFIGURATION',
  9: 'SET_CONFIGURATION', 0x20: 'SET_LINE_CODING', 0x21: 'GET_LINE_CODING', 0x22: 'SET_CONTROL_LINE_STATE',
};

export const USB_OPTIONS = new Set(['--usb-send', '--usb-file', '--usb-open', '--usb-port', '--usb-pause', '--usb-touch', '--no-usb-host',
  ...CLASS_OPTIONS]);

export const USB_USAGE = '[--usb-send <text>[@<milliseconds>ms]]... [--usb-file <file>] [--usb-open <milliseconds>] ' +
  '[--usb-port <baud>:<on|off>@<milliseconds>ms]... [--usb-pause <milliseconds>[-<milliseconds>]] ' +
  `[--usb-touch <milliseconds>] [--no-usb-host] ${CLASS_USAGE}`;

export function usbOptions() {
  return { host: true, open: null, sends: [], ports: [], pause: null, file: null, actions: [] };
}

// One of USB_OPTIONS into options.usb (value: the next argument; unescape and escaped: run.mjs's, as --send's): null, or
// why it is wrong.
export function parseUsbOption(arg, value, options, unescape, escaped) {
  const usb = options.usb;
  if (arg === '--no-usb-host') {
    usb.host = false;
    return null;
  }

  if (value === undefined) {
    return `${arg} needs a value.`;
  }

  if (CLASS_OPTIONS.includes(arg)) {
    return parseClassOption(arg, value, usb);
  }

  if (arg === '--usb-send') {
    const match = /^(.*?)(?:@(\d+(?:\.\d+)?)ms)?$/s.exec(value);
    const bytes = unescape(match[1]);
    usb.sends.push({ bytes, at: match[2] === undefined ? 0 : Number(match[2]), label: `"${escaped(bytes)}"` });
  } else if (arg === '--usb-file') {
    usb.file = value;
  } else if (arg === '--usb-pause') {
    const match = /^(\d+(?:\.\d+)?)(?:-(\d+(?:\.\d+)?))?$/.exec(value);
    if (match === null) {
      return `--usb-pause takes a time in milliseconds, or two, e.g. 300-900, not '${value}'.`;
    }

    usb.pause = { from: Number(match[1]), to: match[2] === undefined ? null : Number(match[2]) };
  } else if (arg === '--usb-open' || arg === '--usb-touch') {
    const at = Number(value.replace(/ms$/, ''));
    if (!Number.isFinite(at) || at < 0) {
      return `${arg} takes a time in milliseconds, not '${value}'.`;
    }

    if (arg === '--usb-open') {
      usb.open = at;
    } else {
      usb.ports.push({ baud: 1200, dtr: true, at }, { baud: 1200, dtr: false, at: at + 1 });
    }
  } else {
    const match = /^(\d+):(on|off)@(\d+(?:\.\d+)?)ms$/.exec(value);
    if (match === null) {
      return `--usb-port takes a speed, DTR on or off and a time, e.g. 1200:off@500ms, not '${value}'.`;
    }

    usb.ports.push({ baud: Number(match[1]), dtr: match[2] === 'on', at: Number(match[3]) });
  }

  return null;
}

const hex2 = (value) => value.toString(16).padStart(2, '0');
const hex4 = (value) => value.toString(16).padStart(4, '0');
const dump = (bytes) => [...bytes].map(hex2).join(' ');

export class UsbHost {
  // io: usb (the controller model), dpram (its DPRAM, a DataView), now() (simulated nanoseconds), alarm(callback) (an alarm of the simulated clock:
  // schedule(nanoseconds from now), cancel()), deliver(endpoint, bytes) (an OUT buffer's bytes, endpointReadDone), print
  // (a line, with its time). options: usbOptions()'s.
  constructor(io, options) {
    this.io = io;
    this.options = options;
    this.errors = 0;
    this.consoleBytes = [];
    this.line = [];
    this.registers = new Map();
    this.attached = false;
    this.state = 'detached';
    this.generation = 0;
    this.queue = [];
    this.transfer = null;
    this.address = 0;
    this.pauseUntil = 0;
    this.toggles = new Map(); // "3in": the data toggle of an endpoint and direction, each its own (USB 2.0 8.6)
    this.arms = new Map();
    this.written = new Map();
    this.outReady = new Map();
    this.open = false;
    this.opened = false;
    this.paused = false; // --usb-pause: the port is open, and the PC takes nothing
    this.sendQueue = [];
    this.strings = {};
    this.function = null;
    this.classes = new UsbClasses(this);
    this.next = io.alarm(() => this.startNext());

    const { usb } = io;
    const writeRegister = usb.writeUint32Atomic.bind(usb);
    usb.writeUint32Atomic = (offset, value, atomicType) => {
      writeRegister(offset, value, atomicType);
      this.register(offset & 0xfff, value >>> 0, atomicType);
    };
    const dpramUpdated = usb.DPRAMUpdated.bind(usb);
    this.dpramUpdated = dpramUpdated;
    usb.DPRAMUpdated = (offset, value) => {
      if (this.dpramWritten(offset, value >>> 0)) {
        dpramUpdated(offset, value);
      }
    };
    usb.onUSBEnabled = () => {};
    usb.onResetReceived = () => this.resetEnded();
    usb.onEndpointWrite = (endpoint, buffer, length) =>
      this.inPacket(endpoint, [...buffer.subarray(0, length ?? buffer.length)]);
    usb.onEndpointRead = (endpoint, size) => this.outArmed(endpoint, size);
  }

  error(text) {
    this.errors++;
    this.io.print(`USB error: ${text}`);
  }

  print(text) {
    this.io.print(text);
  }

  // ---- The device's writes ------------------------------------------------------------------------------------------

  register(offset, value, atomicType) {
    const before = this.registers.get(offset) ?? 0;
    const after = [value, before ^ value, before | value, before & ~value][atomicType] ?? value;
    this.registers.set(offset, after >>> 0);
    // (in the model the device sees its status stage's IN taken as soon as it makes it AVAILABLE)
    if (offset === ADDR_ENDP && this.transfer?.name === 'SET_ADDRESS' && !this.transfer.statusArmed) {
      this.error(`SET_ADDRESS: the device took address ${after & 0x7f} before its status stage (USB 2.0 9.4.6)`);
    }

    if (offset === MAIN_CTRL || offset === SIE_CTRL) {
      const main = this.registers.get(MAIN_CTRL) ?? 0;
      const attached = (main & CONTROLLER_EN) !== 0 && (main & HOST_NDEVICE) === 0
        && ((this.registers.get(SIE_CTRL) ?? 0) & PULLUP_EN) !== 0;
      if (attached !== this.attached) {
        this.attached = attached;
        this.attachChanged(attached);
      }
    }
  }

  // A write of the DPRAM: true when the model takes it now; false for a bulk IN buffer made AVAILABLE, which the host
  // reads later (readIn).
  dpramWritten(offset, value) {
    if (offset < BUFFER_CONTROLS || offset > 0xfc) {
      return true;
    }

    const endpoint = (offset - BUFFER_CONTROLS) >> 3;
    const direction = offset & 4 ? 'out' : 'in';
    const before = this.written.get(offset);
    this.written.set(offset, value);
    if (endpoint !== 0 && (value === 0 || (value & STALL))) {
      this.arms.set(`${endpoint}${direction}`, []); // the device took its buffer back
      this.outReady.delete(direction === 'out' ? endpoint : -1);
    }

    if (endpoint !== 0) {
      this.classes.stalled(endpoint, direction, (value & STALL) !== 0);
    }

    if (value & AVAILABLE) {
      if (before !== (value & ~AVAILABLE)) {
        this.error(`endpoint ${endpoint} ${direction.toUpperCase()}'s buffer control was made AVAILABLE in the same write ` +
          `as its other bits (0x${value.toString(16)}): the datasheet (4.1.2.5.1) has them written first`);
      }

      const key = `${endpoint}${direction}`;
      this.arms.set(key, [...(this.arms.get(key) ?? []), { data1: (value & DATA1) ? 1 : 0, length: value & LENGTH }]);
      if (endpoint === 0 && direction === 'in' && this.transfer?.stage === 'status-in') {
        this.transfer.statusArmed = true;
      }
    }

    if ((value & STALL) && endpoint === 0 && this.transfer !== null) {
      const transfer = this.transfer;
      if (transfer.expectStall) {
        this.done(transfer, 'STALL');
      } else {
        this.error(`${transfer.name} (${dump(transfer.setup)}) was stalled`);
        this.drop();
      }
    }

    if ((value & AVAILABLE) && endpoint !== 0 && direction === 'in' && this.options.host !== false) {
      this.readIn(offset, endpoint);
      return false;
    }

    return true;
  }

  // A bulk (or interrupt) IN buffer the device made AVAILABLE, read as a host reads it: while the port is open, one
  // transaction a STEP_US at most, so that the device sees its buffer busy until then and the bytes the program writes
  // meanwhile wait for the next packet, as on a bus (the model would take every buffer at once). The model takes it then
  // (BUFF_STATUS, the bytes to onEndpointWrite 10 microseconds later), unless the device took it back meanwhile.
  readIn(offset, endpoint) {
    if (endpoint === this.function?.in && !this.opened) {
      this.error(`the device made a packet AVAILABLE on its bulk IN endpoint before the port was opened: its output is ` +
        'dropped until then');
    }

    this.pendingIn ??= new Map();
    this.pendingIn.set(offset, endpoint);
    this.readNext ??= this.io.alarm(() => {
      const now = this.io.now();
      for (const [at, number] of [...this.pendingIn]) {
        if (this.state === 'detached') {
          this.pendingIn.delete(at);
        } else if (this.reads(number)) {
          this.pendingIn.delete(at);
          this.lastRead = now;
          const value = this.io.dpram.getUint32(at, true);
          if (value & AVAILABLE) {
            this.dpramUpdated(at, value);
          }

          break; // one transaction a step
        }
      }

      if ([...this.pendingIn.values()].some((number) => (this.open && !this.paused) || number !== this.function?.in)) {
        this.readNext.schedule(STEP_US * 1e3);
      }
    });
    this.readSoon();
  }

  // Whether the host reads endpoint now: the console's while the port is open, a class's when its driver does.
  reads(endpoint) {
    return endpoint === this.function?.in ? this.open && !this.paused : this.classes.reads(endpoint);
  }

  readSoon() {
    if (this.pendingIn?.size > 0) {
      this.readNext.schedule(Math.max(STEP_US * 1e3 - (this.io.now() - (this.lastRead ?? -Infinity)), 1e3));
    }
  }

  takeArm(endpoint, direction) {
    const key = `${endpoint}${direction}`;
    const list = this.arms.get(key) ?? [];
    const arm = list.shift();
    this.arms.set(key, list);
    return arm;
  }

  // ---- The bus ------------------------------------------------------------------------------------------------------

  attachChanged(attached) {
    if (this.options.host === false) {
      return;
    }

    this.generation++;
    if (!attached) {
      this.print('USB detached');
      this.state = 'detached';
      this.drop();
      this.queue = [];
      this.open = false;
      return;
    }

    const muxing = this.registers.get(USB_MUXING) ?? 0;
    const power = this.registers.get(USB_PWR) ?? 0;
    if (!(muxing & TO_PHY)) {
      this.error(`USB_MUXING is 0x${muxing.toString(16)}: the controller is not connected to the PHY (TO_PHY)`);
    }

    if ((power & (VBUS_DETECT | VBUS_DETECT_OVERRIDE_EN)) !== (VBUS_DETECT | VBUS_DETECT_OVERRIDE_EN)) {
      this.error(`USB_PWR is 0x${power.toString(16)}: VBUS is not forced present, and the board wires none to the block`);
    }

    this.print('USB attached, full speed');
    this.state = 'attached';
    const generation = this.generation;
    this.io.alarm(() => {
      if (this.generation === generation && this.attached) {
        this.print('USB bus reset');
        this.state = 'reset';
        this.io.usb.resetDevice();
      }
    }).schedule(ATTACH_MS * 1e6);
  }

  // The device cleared BUS_RESET: address 0, its endpoints but 0 off; the enumeration after the reset's recovery.
  resetEnded() {
    if (this.state !== 'reset') {
      return;
    }

    if (((this.registers.get(ADDR_ENDP) ?? 0) & 0x7f) !== 0) {
      this.error(`the device kept address ${this.registers.get(ADDR_ENDP) & 0x7f} through the bus reset`);
    }

    this.state = 'default';
    this.address = 0;
    this.toggles = new Map();
    this.arms = new Map();
    this.outReady = new Map();
    this.open = false;
    this.pauseUntil = this.io.now() + RESET_RECOVERY_MS * 1e6;
    this.enumerate();
  }

  // ---- Control transfers ------------------------------------------------------------------------------------------

  request(setup, data, then, expectStall = false) {
    this.queue.push({ setup, data, then, expectStall, name: REQUESTS[setup[1]] ?? `request 0x${hex2(setup[1])}` });
    this.later(0);
  }

  later(nanos) {
    this.next.schedule(Math.max(nanos, this.pauseUntil - this.io.now(), STEP_US * 1e3));
  }

  startNext() {
    if (this.transfer !== null || this.queue.length === 0 || !['default', 'configured'].includes(this.state)) {
      return;
    }

    if (this.io.now() < this.pauseUntil) {
      this.later(0);
      return;
    }

    const transfer = this.queue.shift();
    const { setup } = transfer;
    transfer.length = setup[6] | (setup[7] << 8);
    transfer.toHost = (setup[0] & 0x80) !== 0;
    transfer.received = [];
    transfer.sent = 0;
    transfer.data1 = 1;
    transfer.stage = transfer.length === 0 ? 'status-in' : transfer.toHost ? 'data-in' : 'data-out';
    const answersAt = (this.registers.get(ADDR_ENDP) ?? 0) & 0x7f;
    if (answersAt !== this.address) {
      this.error(`${transfer.name}: the device answers at address ${answersAt}, the host sends to ${this.address}`);
    }

    // a SETUP clears endpoint 0's buffers (the device aborts what it had armed: dcd_rp2040.c's reset_ep0)
    this.arms.set('0in', []);
    this.arms.set('0out', []);
    this.outReady.delete(0);
    this.transfer = transfer;
    const generation = this.generation;
    transfer.timer = this.io.alarm(() => {
      if (this.transfer === transfer && this.generation === generation) {
        this.error(`${transfer.name} (${dump(setup)}): the device did not finish it within ${TRANSFER_LIMIT_MS} ms ` +
          `(stage ${transfer.stage})`);
        this.drop();
      }
    });
    transfer.timer.schedule(TRANSFER_LIMIT_MS * 1e6);
    if (setup[1] === 0x22 && (setup[2] & 3) !== 0) {
      this.opened = true; // the port opens: the device may send from the end of its status stage on
    }

    this.io.usb.sendSetupPacket(Uint8Array.from(setup));
  }

  drop() {
    this.transfer?.timer?.cancel();
    this.transfer = null;
    this.later(0);
  }

  done(transfer, received) {
    transfer.timer?.cancel();
    transfer.stage = 'done';
    if (this.transfer === transfer) {
      this.transfer = null;
    }

    transfer.then?.(received);
    this.later(0);
  }

  inPacket(endpoint, bytes) {
    if (this.state === 'detached' || this.options.host === false) {
      return; // the device went (the touch's reboot) after it made the packet AVAILABLE
    }

    const arm = this.takeArm(endpoint, 'in');
    if (endpoint !== 0) {
      this.bulkIn(endpoint, bytes, arm);
      return;
    }

    const transfer = this.transfer;
    if (transfer === null) {
      this.error(`an IN packet of ${bytes.length} bytes on endpoint 0 with no transfer under way`);
      return;
    }

    const data1 = arm?.data1 ?? 1;
    if (transfer.stage === 'data-in') {
      if (data1 !== transfer.data1) {
        this.error(`${transfer.name}: an IN packet of its data stage with DATA${data1}, DATA${transfer.data1} expected`);
      }

      transfer.data1 ^= 1;
      transfer.received.push(...bytes);
      if (bytes.length > 64) {
        this.error(`${transfer.name}: an IN packet of ${bytes.length} bytes on endpoint 0`);
      }

      if (bytes.length < 64 || transfer.received.length >= transfer.length) {
        if (transfer.received.length > transfer.length) {
          this.error(`${transfer.name}: ${transfer.received.length} bytes sent, ${transfer.length} asked for`);
        }

        transfer.stage = 'status-out';
        this.statusOut();
      }
    } else if (transfer.stage === 'status-in') {
      if (bytes.length !== 0 || data1 !== 1) {
        this.error(`${transfer.name}: the status stage's IN had ${bytes.length} bytes and DATA${data1}, not 0 and DATA1`);
      }

      this.done(transfer, null);
    } else {
      this.error(`${transfer.name}: an IN packet on endpoint 0 in its ${transfer.stage} stage`);
    }
  }

  outArmed(endpoint, size) {
    if (this.state === 'detached' || this.options.host === false) {
      return;
    }

    this.outReady.set(endpoint, size);
    if (endpoint === 0) {
      if (this.transfer?.stage === 'status-out') {
        this.statusOut();
      } else if (this.transfer?.stage === 'data-out') {
        this.dataOut();
      }
    } else {
      this.sendConsole();
      this.classes.outArmed(endpoint);
    }
  }

  // The status stage after data to the host: the host's empty OUT, once the device has a buffer for it.
  statusOut() {
    const transfer = this.transfer;
    if (!this.outReady.has(0)) {
      return;
    }

    this.outReady.delete(0);
    const arm = this.takeArm(0, 'out');
    if (arm !== undefined && arm.data1 !== 1) {
      this.error(`${transfer.name}: the device takes the status stage's OUT as DATA0, not DATA1`);
    }

    transfer.stage = 'status-out-sent';
    this.io.deliver(0, []);
    this.io.alarm(() => this.done(transfer, transfer.received)).schedule(STEP_US * 1e3);
  }

  dataOut() {
    const transfer = this.transfer;
    this.outReady.delete(0);
    const arm = this.takeArm(0, 'out');
    if (arm !== undefined && arm.data1 !== transfer.data1) {
      this.error(`${transfer.name}: the device takes the data stage's OUT as DATA${arm.data1}, not DATA${transfer.data1}`);
    }

    transfer.data1 ^= 1;
    const chunk = transfer.data.slice(transfer.sent, transfer.sent + 64);
    transfer.sent += chunk.length;
    if (transfer.sent >= transfer.data.length) {
      transfer.stage = 'status-in';
    }

    this.io.deliver(0, chunk);
  }

  // ---- Enumeration ------------------------------------------------------------------------------------------------

  enumerate() {
    const get = (type, index, length, then, expectStall) =>
      this.request([0x80, 6, index, type, 0, 0, length & 0xff, length >> 8], null, then, expectStall);
    get(1, 0, 64, (bytes) => {
      if (bytes.length < 8 || bytes[1] !== 1) {
        this.error(`the device descriptor's first bytes are ${dump(bytes)}`);
      }
    });
    this.request([0x00, 5, DEVICE_ADDRESS, 0, 0, 0, 0, 0], null, () => {
      this.address = DEVICE_ADDRESS;
      this.pauseUntil = this.io.now() + ADDRESS_RECOVERY_MS * 1e6;
      this.print(`USB SET_ADDRESS ${DEVICE_ADDRESS}`);
    });
    get(1, 0, 18, (bytes) => this.deviceDescriptor(bytes));
    get(6, 0, 10, (answer) => {
      if (answer !== 'STALL') {
        this.error(`GET_DESCRIPTOR of the device qualifier was answered (${dump(answer)}), not STALLed: the device is ` +
          'full speed alone (USB 2.0 9.6.2)');
      }
    }, true);
    get(2, 0, 9, (bytes) => {
      if (bytes.length !== 9 || bytes[1] !== 2) {
        this.error(`the configuration descriptor's first 9 bytes are ${dump(bytes)}`);
        return;
      }

      const total = bytes[2] | (bytes[3] << 8);
      this.queue.unshift({
        setup: [0x80, 6, 0, 2, 0, 0, total & 0xff, total >> 8], data: null, name: 'GET_DESCRIPTOR',
        then: (all) => this.configurationDescriptor(all, total),
      });
    });
    get(3, 0, 255, (bytes) => {
      if (bytes.length < 4 || bytes[1] !== 3 || (bytes[2] | (bytes[3] << 8)) !== 0x0409) {
        this.error(`string descriptor 0 is ${dump(bytes)}: not US English (0409)`);
      }
    });
    for (const [index, what] of [[2, 'product'], [1, 'manufacturer']]) {
      get(3, index, 255, (bytes) => {
        this.strings[what] = this.text(bytes);
        if (what === 'manufacturer') {
          this.print(`USB strings: manufacturer "${this.strings.manufacturer}", product "${this.strings.product}"`);
        }
      });
    }

    this.request([0x00, 9, 1, 0, 0, 0, 0, 0], null, () => {
      this.state = 'configured';
      this.toggles = new Map();
      this.print('USB SET_CONFIGURATION 1');
      this.classes.configured();
      if (this.options.open === null) {
        this.openPort();
      }
    });

    const at = (milliseconds, then) =>
      this.io.alarm(then).schedule(Math.max(0, milliseconds * 1e6 - this.io.now()));
    if (this.options.open !== null) {
      at(this.options.open, () => this.openPort());
    }

    for (const { baud, dtr, at: time } of this.options.ports) {
      at(time, () => {
        this.print(`USB port: ${baud} baud, DTR ${dtr ? 'on' : 'off'}`);
        this.lineCoding(baud, dtr);
      });
    }

    if (this.options.pause !== null) {
      const { from, to } = this.options.pause;
      at(from, () => {
        this.print('USB port: the PC stops reading it, open as it is');
        this.paused = true;
      });
      if (to !== null) {
        at(to, () => {
          this.print('USB port: the PC reads it again');
          this.paused = false;
          this.readSoon();
        });
      }
    }

    for (const { bytes, at: time, label } of this.options.sends) {
      at(time, () => {
        this.print(`input: USB ${label}`);
        this.sendQueue.push(...bytes);
        this.sendConsole();
      });
    }
  }

  // SET_LINE_CODING (8N1 at baud) and SET_CONTROL_LINE_STATE (DTR and RTS on, or both off), to the ACM interface.
  lineCoding(baud, dtr) {
    const index = this.function?.acm ?? 0;
    this.request([0x21, 0x20, 0, 0, index, 0, 7, 0],
      [baud & 0xff, (baud >> 8) & 0xff, (baud >> 16) & 0xff, (baud >>> 24) & 0xff, 0, 0, 8]);
    this.request([0x21, 0x22, dtr ? 0x03 : 0x00, 0, index, 0, 0, 0], null, () => {
      this.open = dtr;
      this.sendConsole();
      this.readSoon();
    });
  }

  openPort() {
    if (this.state !== 'configured' || this.function === null) {
      this.error('the port cannot be opened: the device is not configured as a CDC ACM function');
      return;
    }

    this.print('USB port opened: 115200 baud, DTR on');
    this.lineCoding(115200, true);
  }

  deviceDescriptor(bytes) {
    if (bytes.length !== 18 || bytes[0] !== 18 || bytes[1] !== 1) {
      this.error(`the device descriptor is ${dump(bytes)}`);
      return;
    }

    const vendor = bytes[8] | (bytes[9] << 8);
    const product = bytes[10] | (bytes[11] << 8);
    this.print(`USB device ${hex4(vendor)}:${hex4(product)}, USB ${bytes[3]}.${hex2(bytes[2])}, class ` +
      `${hex2(bytes[4])}/${hex2(bytes[5])}/${hex2(bytes[6])}, endpoint 0 of ${bytes[7]} bytes`);
    if (bytes[7] !== 64) {
      this.error(`bMaxPacketSize0 is ${bytes[7]}; the controller's endpoint 0 has 64`);
    }
  }

  // The CDC ACM function: the interface association, the communications interface (class 02, subclass 02) with its
  // interrupt IN endpoint, the data interface (class 0A) with a bulk IN and OUT one.
  configurationDescriptor(bytes, total) {
    if (bytes.length !== total) {
      this.error(`the configuration descriptor has ${bytes.length} bytes, its wTotalLength says ${total}`);
    }

    let interfaceClass = null;
    const found = { association: false, acm: null, data: null, notification: null, in: null, out: null, functional: 0 };
    for (let at = 0; at < bytes.length;) {
      const length = bytes[at];
      const type = bytes[at + 1];
      if (length < 2 || at + length > bytes.length) {
        this.error(`a descriptor of ${length} bytes at ${at} of the configuration`);
        break;
      }

      if (type === 11 && bytes[at + 4] === 2 && bytes[at + 5] === 2) {
        found.association = true;
      } else if (type === 4) {
        interfaceClass = bytes[at + 5];
        if (interfaceClass === 2 && bytes[at + 6] === 2) {
          found.acm = bytes[at + 2];
        } else if (interfaceClass === 0x0a) {
          found.data = bytes[at + 2];
        }
      } else if (type === 0x24 && interfaceClass === 2) {
        found.functional++;
      } else if (type === 5) {
        const address = bytes[at + 2];
        const kind = bytes[at + 3] & 3;
        const size = bytes[at + 4] | (bytes[at + 5] << 8);
        if (interfaceClass === 2 && kind === 3 && (address & 0x80)) {
          found.notification = { address, size };
        } else if (interfaceClass === 0x0a && kind === 2) {
          found[address & 0x80 ? 'in' : 'out'] = { address, size };
        }
      }

      at += length;
    }

    if (found.acm === null || found.data === null || found.in === null || found.out === null || found.functional < 3) {
      this.error(`the configuration is not a CDC ACM function: ${JSON.stringify(found)}`);
      return;
    }

    this.function = { acm: found.acm, in: found.in.address & 0x0f, out: found.out.address & 0x0f, outSize: found.out.size };
    this.print(`USB configuration: ${bytes[4]} interfaces, CDC ACM (interface ${found.acm}, data ${found.data}` +
      `${found.association ? ', with an interface association' : ''}), notification IN 0x${hex2(found.notification?.address ?? 0)}, ` +
      `bulk IN 0x${hex2(found.in.address)} and OUT 0x${hex2(found.out.address)} of ${found.in.size} bytes, ${bytes[8] * 2} mA`);
    this.classes.configuration(bytes);
  }

  text(bytes) {
    if (!Array.isArray(bytes) || bytes.length < 2 || bytes[1] !== 3 || bytes[0] !== bytes.length) {
      this.error(`a string descriptor is ${Array.isArray(bytes) ? dump(bytes) : bytes}`);
      return '';
    }

    return Buffer.from(bytes.slice(2)).toString('utf16le');
  }

  // ---- The console ------------------------------------------------------------------------------------------------

  bulkIn(endpoint, bytes, arm) {
    const ofClass = this.classes.has(endpoint, 'in');
    if (endpoint !== this.function?.in && !ofClass) {
      this.error(`an IN packet of ${bytes.length} bytes on endpoint ${endpoint}, which the host does not read`);
      return;
    }

    const expected = this.toggles.get(`${endpoint}in`) ?? 0;
    if (arm !== undefined && arm.data1 !== expected) {
      this.error(`an IN packet from endpoint ${endpoint} with DATA${arm.data1}, the host expects DATA${expected}: dropped`);
      return;
    }

    this.toggles.set(`${endpoint}in`, expected ^ 1);
    if (ofClass) {
      this.classes.packet(endpoint, bytes);
      return;
    }

    if (!this.opened && bytes.length > 0) {
      this.error(`the device sent ${bytes.length} bytes on its bulk IN endpoint before the port was opened ` +
        `(${JSON.stringify(Buffer.from(bytes).toString('latin1'))}): its output is dropped until then`);
    }

    for (const byte of bytes) {
      this.consoleBytes.push(byte);
      if (byte === 0x0a) {
        this.print(`USB: ${Buffer.from(this.line).toString('latin1').replace(/\r$/, '')}`);
        this.line = [];
      } else {
        this.line.push(byte);
      }
    }
  }

  // The text typed, a packet at a time, while the port is open and the device has its OUT buffer ready.
  sendConsole() {
    const endpoint = this.function?.out;
    if (endpoint === undefined || !this.open || this.sendQueue.length === 0 || !this.outReady.has(endpoint)) {
      return;
    }

    this.sendTo(endpoint, this.sendQueue.splice(0, Math.min(this.outReady.get(endpoint), this.function.outSize)));
  }

  // A packet to endpoint, whose OUT buffer the device has ready.
  sendTo(endpoint, bytes) {
    this.outReady.delete(endpoint);
    const arm = this.takeArm(endpoint, 'out');
    const toggle = this.toggles.get(`${endpoint}out`) ?? 0;
    if (arm !== undefined && arm.data1 !== toggle) {
      this.error(`the device takes endpoint ${endpoint}'s OUT as DATA${arm.data1}, the host sends DATA${toggle}`);
    }

    this.toggles.set(`${endpoint}out`, toggle ^ 1);
    this.io.deliver(endpoint, bytes);
  }

  // What the console has not ended with a line ending.
  finish() {
    this.classes.finish();
    if (this.line.length > 0) {
      this.print(`USB: ${Buffer.from(this.line).toString('latin1')} (no line ending)`);
      this.line = [];
    }
  }
}
