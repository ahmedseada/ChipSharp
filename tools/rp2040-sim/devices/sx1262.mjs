// A Semtech SX1262 LoRa radio on an SPI bus, with its chip select, its BUSY pin and maybe its reset and DIO1 on pins of the
// program's, and a second radio in the air (--spi 0=sx1262@17,21,20=868100000), as its data sheet "SX1261/2"
// DS.SX1261-2.W.APP Rev. 1.2 (June 2019) describes it in LoRa mode:
//
//   - a transfer is a command, an opcode and its values (11); it takes one only while BUSY is low, and what comes while BUSY is
//     high is said and lost. After a command that writes, BUSY rises 600 ns later at most (8.3.1), which this model takes in
//     full, and stays high while the chip works; after one that reads it stays low
//   - how long it works: the data sheet gives typical times only (table 8-2, 13.1.12), so these are half as long again: 5.3 ms
//     from the start or from sleep, 5.3 ms for a calibration of everything, 190 us to sending and 125 us to receiving; and
//     where it gives none, 10 us for a setting and 3 ms for an image calibration. A TCXO's delay comes on top each time the
//     32 MHz clock starts
//   - NRESET high after low starts it; the chip select going low wakes it from sleep, where it has forgotten its settings
//     when it was put to sleep "cold" (13.1.1); for 500 us after SetSleep it hears nothing
//   - the clock: a module with a TCXO (tcxo1700 to tcxo3300 after the option's values: its millivolts) has none until
//     SetDIO3AsTcxoCtrl gives it its voltage (13.3.6): XOSC_START_ERR and failed calibrations (9.2.1), and no sending
//   - SetPacketType first, then the modulation, then the packet's form (14.4); sending takes the time of 6.1.4's formula, then
//     TxDone, and it stands by; SetTx's time-out ends it; receiving with the time-out ffffff goes on (13.1.5)
//   - a packet received goes behind the one before in the buffer of 256 bytes, which wraps; GetRxBufferStatus says where it
//     starts and how long it is; one longer than SetPacketParams' length is not taken (table 13-68)
//   - an IRQ is noted only when SetDioIrqParams' mask has it, and shows on DIO1 when DIO1's mask has it (13.3.2)
//   - said as well: an amplifier beyond the limits of 13.1.14 or never set, an image calibration that misses the frequency
//     (table 9-2, in steps of 4 MHz), and the remedies of chapter 15 left out
//
// The other radio is on the frequency given, at spreading factor 7 and 125 kHz unless said, sync word 18 (14 24 here). It
// hears a packet when all four agree and the settings are allowed, and 20 ms later sends the same bytes back at -57 dBm with an
// SNR of 9.5 dB. Some packets ask for something else, as with sx1276.mjs: "far" is answered at an SNR of -6 dB, "bad" with a
// wrong CRC, "bare" without a CRC, "two" twice, the second time with an "!" behind, and "quiet" not at all.
//
// Not modelled: the FSK modem, receiving once or with a time-out, CAD, the timer of its sleep, two radios at once in the air,
// the antenna switch (DIO2 is said to be set or not; pins of the board show in the pins' own lines).
//
//     --spi 0=sx1262@17,21,20=868100000                a radio at 868.1 MHz, with a crystal
//     --spi 0=sx1262@17,21,20,22=433500000,12,125,tcxo1800   DIO1 on pin 22; at spreading factor 12 and 125 kHz; a TCXO of 1.8 V
//
// It prints the settings when they change, and each packet:
//
//     SPI0 SX1262 868.100 MHz, SF7, 125 kHz, 4/5, sync 18, 2 dBm, CRC on, DIO2 the antenna switch
//     SPI0 SX1262 sent 5 bytes in 30.976 ms: 68 65 6c 6c 6f
//     SPI0 SX1262 received 5 bytes at 0: 68 65 6c 6c 6f

import { parseSx1276 } from './sx1276.mjs';

const KHZ = { 0: 7.8125, 8: 10.4166667, 1: 15.625, 9: 20.8333333, 2: 31.25, 10: 41.6666667, 3: 62.5, 4: 125, 5: 250, 6: 500 };
const MILLIVOLTS = [1600, 1700, 1800, 2200, 2400, 2700, 3000, 3300];
const RISE_NS = 600;
const SETTING_NS = 10e3;
const START_NS = 5.25e6;
const CALIBRATE_NS = 5.25e6;
const IMAGE_NS = 3e6;
const TO_XOSC_NS = 47e3;
const TO_RX_NS = 125e3;
const TO_TX_NS = 190e3;
const DEAF_NS = 500e3;
const [TX_DONE, RX_DONE, CRC_ERR, TIMEOUT] = [0x001, 0x002, 0x040, 0x200];
const [XOSC_START_ERR, CALIBRATION_ERRS] = [0x20, 0x1f];
const [IQ_POLARITY, SYNC, HEADER_CRC, TX_MODULATION, TX_CLAMP, OCP] = [0x736, 0x740, 0x76b, 0x889, 0x8d8, 0x8e7];
const RESETS = [[IQ_POLARITY, 0x0d], [SYNC, 0x14], [SYNC + 1, 0x24], [HEADER_CRC, 0], [TX_MODULATION, 0x01], [0x8ac, 0x94],
  [TX_CLAMP, 0xc8], [OCP, 0x18], [0x902, 0], [0x911, 0x05], [0x912, 0x05], [0x944, 0]];

// the commands that write: how many values each takes
const WRITES = { 0x02: 2, 0x07: 2, 0x08: 8, 0x80: 1, 0x82: 3, 0x83: 3, 0x84: 1, 0x86: 4, 0x89: 1, 0x8a: 1, 0x8b: 4, 0x8c: 6, 0x8e: 2, 0x8f: 2,
  0x93: 1, 0x95: 4, 0x96: 1, 0x97: 4, 0x98: 2, 0x9d: 1 };
const READS = [0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x17, 0x1d, 0x1e, 0xc0];

// The text after = of the option: the other radio's { frequency, spreading, khz } and the module's tcxo (0: a crystal); null
// when it is none.
export function parseSx1262(text) {
  const match = /^(.*?)(?:,tcxo(\d+))?$/.exec(text ?? '');
  const other = match === null ? null : parseSx1276(match[1]);
  const tcxo = Number(match?.[2] ?? 0);
  return other === null || (tcxo !== 0 && !MILLIVOLTS.includes(tcxo)) ? null : { ...other, tcxo };
}

const two = (value) => value.toString(16).padStart(2, '0');
const hex = (bytes) => `${bytes.slice(0, 16).map(two).join(' ')}${bytes.length > 16 ? ` and ${bytes.length - 16} more` : ''}`;

export class Sx1262 {
  constructor({ busy, reset, dio1 }, other, clock, report, sim) {
    this.other = other;
    this.clock = clock;
    this.report = (text) => report(`SX1262 ${text}`);
    this.pins = sim.pins;
    this.busyPin = busy;
    this.dio1 = dio1;
    this.said = new Set();
    this.bytes = [];
    this.shown = '';
    this.air = []; // what the other radio will send: { bytes, snr, rssi, crc }
    this.busyFrom = 0; // BUSY is high from, and until
    this.busyUntil = 0;
    this.edge = clock.createAlarm(() => this.showBusy());
    this.end = clock.createAlarm(() => this.showBusy());
    this.done = clock.createAlarm(() => this.gone());
    this.arrives = clock.createAlarm(() => this.arrived());
    this.buffer = new Uint8Array(256);
    this.start();
    if (reset !== null) {
      sim.watchLatch(reset, () => this.start());
    }
  }

  once(text) {
    if (!this.said.has(text)) {
      this.said.add(text);
      this.report(text);
    }
  }

  // From the power, the reset or a cold sleep: every setting as the data sheet's defaults, and a calibration of its own.
  start() {
    this.done.cancel();
    Object.assign(this, { mode: 'rc', status: 0, irq: 0, irqMask: 0, dio1Mask: 0, errors: 0, voltage: null, delay: 0, type: 0, steps: 0,
      modulation: null, form: null, pa: null, power: 14, bases: [0, 0], next: 0, last: { start: 0, length: 0, rssi: 0, snr: 0, signal: 0 },
      image: [0xe1, 0xe9], dio2: false, sleeping: false, order: 0 });
    this.registers = new Map(RESETS);
    this.calibrate(0x7f);
    this.showDio1();
    this.work(START_NS, 0);
  }

  get clocked() {
    return this.other.tcxo === 0 || (this.voltage !== null && this.voltage >= this.other.tcxo);
  }

  calibrate(what) {
    if (!this.clocked) {
      this.errors |= XOSC_START_ERR | (what & CALIBRATION_ERRS);
    }
  }

  get busy() {
    const now = this.clock.nanos;
    return this.sleeping || (now >= this.busyFrom && now < this.busyUntil);
  }

  showBusy() {
    this.pins.drive(this.busyPin, this.busy);
  }

  showDio1() {
    if (this.dio1 !== null) {
      this.pins.drive(this.dio1, (this.irq & this.dio1Mask) !== 0);
    }
  }

  work(nanos, rise = RISE_NS) {
    const now = this.clock.nanos;
    this.busyFrom = now + rise;
    this.busyUntil = now + rise + nanos;
    this.showBusy();
    this.edge.schedule(rise + 1);
    this.end.schedule(rise + nanos + 1);
  }

  transfer(value, mode, hertz) {
    if (mode !== 0) {
      this.once(`SPI mode ${mode}: the chip takes mode 0`);
    }

    if (hertz > 16e6) {
      this.once(`clock ${hertz} Hz, above its 16 MHz`);
    }

    if (this.bytes.length === 0) {
      // the chip select has gone low
      if (this.sleeping && this.clock.nanos >= this.deafUntil) {
        this.report('woken');
        this.start();
        this.lost = true;
      } else {
        this.lost = this.sleeping || this.clock.nanos < this.busyUntil;
        if (this.lost) {
          this.report(`command ${two(value)} ${this.sleeping ? 'while it goes to sleep' : 'before BUSY is low'}: lost`);
        }
      }
    }

    this.bytes.push(value);
    return this.lost ? 0 : this.answer(this.bytes.length - 1);
  }

  // What comes back with byte number at of a command (tables 13-24 to 13-86).
  answer(at) {
    const b = this.bytes;
    const status = ({ rc: 2, xosc: 3, fs: 4, rx: 5, tx: 6 }[this.mode] << 4) | (this.status << 1);
    const from = (values, first) => (at < first ? status : values[at - first] ?? 0);
    if (at === 0) {
      return 0;
    }

    switch (b[0]) {
      case 0x11:
        return from([this.type], 2);
      case 0x12:
        return from([this.irq >> 8, this.irq & 0xff], 2);
      case 0x13:
        return from([this.last.length, this.last.start], 2);
      case 0x14:
        return from([this.last.rssi, this.last.snr & 0xff, this.last.signal], 2);
      case 0x17:
        return from([this.errors >> 8, this.errors & 0xff], 2);
      case 0x1d:
        return at < 4 ? status : this.registers.get((b[1] << 8 | b[2]) + at - 4) ?? this.unknown((b[1] << 8 | b[2]) + at - 4);
      case 0x1e:
        return at < 3 ? status : this.buffer[(b[1] + at - 3) & 0xff];
      default:
        return status;
    }
  }

  unknown(register) {
    this.once(`register ${register.toString(16).padStart(4, '0')} is not one this model has`);
    return 0;
  }

  // NSS goes high: the command is carried out.
  deselect() {
    const [opcode, ...v] = this.bytes;
    this.bytes = [];
    if (opcode === undefined || this.lost || READS.includes(opcode)) {
      return;
    }

    if (opcode === 0x0d || opcode === 0x0e) {
      if (v.length < (opcode === 0x0d ? 3 : 2)) {
        this.fails(4, `command ${two(opcode)} with nothing to write`);
      } else if (opcode === 0x0d) {
        v.slice(2).forEach((value, i) => this.setRegister((v[0] << 8 | v[1]) + i, value));
      } else {
        v.slice(1).forEach((value, i) => { this.buffer[(v[0] + i) & 0xff] = value; });
      }

      this.work(SETTING_NS);
      return;
    }

    if (WRITES[opcode] === undefined) {
      this.fails(4, `opcode ${two(opcode)}, which this model does not know`);
    } else if (v.length !== WRITES[opcode]) {
      this.fails(4, `command ${two(opcode)} with ${v.length} values, not ${WRITES[opcode]}`);
    } else {
      this.work(this.run(opcode, v) ?? SETTING_NS);
      return;
    }

    this.work(SETTING_NS);
  }

  fails(status, text) {
    this.status = status;
    this.report(text);
  }

  setRegister(register, value) {
    if (!this.registers.has(register)) {
      this.unknown(register);
    }

    this.registers.set(register, value);
  }

  // Whether the 32 MHz clock starts for a mode that wants it; and the time a TCXO takes for it.
  get clockTime() {
    return this.mode === 'rc' && this.voltage !== null ? this.delay : 0;
  }

  enter(mode, nanos) {
    if (!this.clocked) {
      this.errors |= XOSC_START_ERR;
      this.fails(5, `no 32 MHz clock: the module's TCXO wants ${this.other.tcxo} mV of DIO3, which gives ${this.voltage ?? 'none'}`);
      this.mode = 'rc';
      return this.delay + SETTING_NS;
    }

    const time = nanos + this.clockTime;
    this.mode = mode;
    return time;
  }

  // Carries a command out; the time it keeps BUSY high, or undefined for a setting's.
  run(opcode, v) {
    if ([0x86, 0x8b, 0x8c, 0x8e, 0x8f, 0x95].includes(opcode) && this.type !== 1) {
      this.once(`command ${two(opcode)} before SetPacketType says LoRa (14.4)`);
    }

    if ([0x84, 0x89, 0x8a, 0x96, 0x97, 0x98].includes(opcode) && this.mode !== 'rc' && !(opcode === 0x84 && this.mode === 'xosc')) {
      this.report(`command ${two(opcode)} while it ${{ tx: 'sends', rx: 'receives' }[this.mode] ?? 'has its 32 MHz clock on'}: only standing by`);
    }

    switch (opcode) {
      case 0x02:
        this.irq &= ~(v[0] << 8 | v[1]);
        this.showDio1();
        return undefined;
      case 0x07:
        this.errors = 0;
        return undefined;
      case 0x08:
        [this.irqMask, this.dio1Mask] = [v[0] << 8 | v[1], v[2] << 8 | v[3]];
        this.showDio1();
        return undefined;
      case 0x80:
        this.stop();
        return v[0] === 1 ? this.enter('xosc', TO_XOSC_NS) : undefined;
      case 0x82:
        return this.listen(v[0] << 16 | v[1] << 8 | v[2]);
      case 0x83:
        return this.send(v[0] << 16 | v[1] << 8 | v[2]);
      case 0x84:
        this.report(`sleeps ${v[0] & 4 ? 'with' : 'without'} its settings`);
        if (v[0] & 4) {
          this.once('a warm start is not modelled: its settings are lost');
        }

        this.sleeping = true;
        this.deafUntil = this.clock.nanos + DEAF_NS;
        return undefined;
      case 0x86:
        this.steps = v[0] * 2 ** 24 + (v[1] << 16 | v[2] << 8 | v[3]);
        return undefined;
      case 0x89:
        this.calibrate(v[0]);
        return CALIBRATE_NS + this.clockTime;
      case 0x8a:
        this.type = v[0];
        return undefined;
      case 0x8b:
        this.modulation = { spreading: v[0], khz: KHZ[v[1]], coding: v[2], slow: v[3] };
        return undefined;
      case 0x8c:
        if (this.modulation === null) {
          this.once('the packet\'s form before the modulation (14.4)');
        }

        this.form = { preamble: v[0] << 8 | v[1], implicit: v[2], length: v[3], crc: v[4], inverted: v[5] };
        return undefined;
      case 0x8e:
        this.power = v[0] << 24 >> 24;
        return undefined;
      case 0x8f:
        this.bases = v;
        this.next = v[1];
        return undefined;
      case 0x95:
        this.pa = v;
        this.registers.set(OCP, v[2] === 0 ? 0x38 : 0x18); // table 5-2
        if (v[2] !== 0 || v[0] > 4 || v[1] > 7 || v[3] !== 1) {
          this.report(`the amplifier set to ${hex(v)}, beyond the limits of an SX1262 (13.1.14)`);
        }

        return undefined;
      case 0x97:
        [this.voltage, this.delay] = [MILLIVOLTS[v[0]], (v[1] << 16 | v[2] << 8 | v[3]) * 15625];
        if (this.other.tcxo === 0) {
          this.report('DIO3 supplies a TCXO, and this module has a crystal');
        } else if (this.voltage > this.other.tcxo) {
          this.report(`DIO3 gives ${this.voltage} mV to a TCXO for ${this.other.tcxo}`);
        }

        return undefined;
      case 0x98:
        this.image = v;
        return this.clocked ? IMAGE_NS + this.clockTime : undefined;
      case 0x9d:
        this.dio2 = v[0] === 1;
        return undefined;
      default:
        return undefined; // the regulator (96), the mode after a packet (93): nothing to show
    }
  }

  stop() {
    this.done.cancel();
    this.mode = 'rc';
  }

  raise(irq) {
    this.irq |= irq & this.irqMask;
    this.showDio1();
  }

  get frequency() {
    return this.steps * 32e6 / 2 ** 25;
  }

  get symbol() {
    return 2 ** this.modulation.spreading / this.modulation.khz; // ms
  }

  get syncWord() {
    const [high, low] = [this.registers.get(SYNC), this.registers.get(SYNC + 1)];
    return (high & 15) === 4 && (low & 15) === 4 ? (high & 0xf0) | (low >> 4) : null;
  }

  // What the radio would send or hear with, when it changed; and what is wrong with it. False when it cannot.
  show() {
    const m = this.modulation;
    if (this.type !== 1 || m === null || this.form === null || this.steps === 0 || m.khz === undefined || m.spreading < 5 || m.spreading > 12) {
      this.fails(5, 'not set up for LoRa');
      return false;
    }

    const word = this.syncWord ?? `${two(this.registers.get(SYNC))} ${two(this.registers.get(SYNC + 1))}`;
    const text = `${(this.frequency / 1e6).toFixed(3)} MHz, SF${m.spreading}, ${Number(m.khz.toFixed(1))} kHz, 4/${m.coding + 4}, ` +
      `sync ${word}, ${this.power} dBm, CRC ${this.form.crc ? 'on' : 'off'}${this.dio2 ? ', DIO2 the antenna switch' : ''}`;
    if (text !== this.shown) {
      this.shown = text;
      this.report(text);
      if (m.slow !== (this.symbol > 16 ? 1 : 0)) {
        this.report(`a symbol of ${this.symbol.toFixed(1)} ms with the low data rate setting ${m.slow ? 'on' : 'off'}`);
      }

      if (this.frequency < this.image[0] * 4e6 || this.frequency > this.image[1] * 4e6) {
        this.report(`its image calibration is for ${this.image[0] * 4} to ${this.image[1] * 4} MHz`);
      }

      if ((this.registers.get(IQ_POLARITY) & 4) !== (this.form.inverted ? 0 : 4)) {
        this.report('register 0736 without the remedy of 15.4');
      }
    }

    return true;
  }

  // 6.1.4: the time of a packet, in ms
  time(length) {
    const { spreading, coding, slow } = this.modulation;
    const { preamble, implicit, crc } = this.form;
    const bits = 8 * length + (crc ? 16 : 0) - 4 * spreading + (spreading > 6 ? 8 : 0) + (implicit ? 0 : 20);
    const blocks = Math.ceil(Math.max(bits, 0) / (4 * (spreading - (slow ? 2 : 0))));
    return (preamble + (spreading > 6 ? 4.25 : 6.25) + 8 + blocks * (coding + 4)) * this.symbol;
  }

  listen(timeout) {
    this.stop();
    if (!this.show()) {
      return undefined;
    }

    if (timeout !== 0xffffff) {
      this.once(`receiving with the time-out ${timeout.toString(16).padStart(6, '0')} is not modelled: it goes on`);
    }

    return this.enter('rx', TO_RX_NS);
  }

  send(timeout) {
    this.stop();
    if (!this.show()) {
      return undefined;
    }

    if (this.pa === null) {
      this.report('sends without SetPaConfig, as an SX1261');
    }

    if ((this.registers.get(TX_CLAMP) & 0x1e) !== 0x1e) {
      this.once('register 08d8 without the remedy of 15.2');
    }

    if ((this.registers.get(TX_MODULATION) & 4) !== (this.modulation.khz === 500 ? 0 : 4)) {
      this.once('register 0889 without the remedy of 15.1');
    }

    const before = this.enter('tx', TO_TX_NS);
    if (this.mode !== 'tx') {
      return before;
    }

    this.packet = Array.from({ length: this.form.length }, (_, i) => this.buffer[(this.bases[0] + i) & 0xff]);
    this.took = this.time(this.packet.length);
    const most = timeout * 15.625e-3; // ms
    this.late = timeout !== 0 && most < this.took;
    this.done.schedule(before + (this.late ? most : this.took) * 1e6);
    return before;
  }

  gone() {
    this.mode = 'rc';
    if (this.late) {
      this.raise(TIMEOUT);
      this.report(`did not send: its time-out came before the ${this.took.toFixed(3)} ms of ${this.packet.length} bytes`);
      return;
    }

    this.raise(TX_DONE);
    this.status = 6;
    this.report(`sent ${this.packet.length} bytes in ${this.took.toFixed(3)} ms: ${hex(this.packet)}`);
    const m = this.modulation;
    const heard = Math.abs(this.frequency - this.other.frequency) < m.khz * 250 && m.spreading === this.other.spreading &&
      Math.round(m.khz) === this.other.khz && this.syncWord === 0x12;
    if (!heard) {
      this.report('nobody hears it');
      return;
    }

    const text = Buffer.from(this.packet).toString('latin1');
    if (text === 'quiet') {
      return;
    }

    const answer = { bytes: this.packet, snr: text === 'far' ? -6 : 9.5, crc: text === 'bad' ? 'wrong' : text === 'bare' ? null : 'right' };
    this.air = text === 'two' ? [answer, { ...answer, bytes: [...this.packet, 0x21] }] : [answer];
    this.arrives.schedule((20 + this.time(answer.bytes.length)) * 1e6);
  }

  arrived() {
    const { bytes, snr, crc } = this.air.shift();
    if (this.air.length > 0) {
      this.arrives.schedule((5 + this.time(this.air[0].bytes.length)) * 1e6);
    }

    if (this.mode !== 'rx' || this.sleeping) {
      this.report(`does not listen: missed ${hex(bytes)}`);
      return;
    }

    if (bytes.length > this.form.length) {
      this.report(`takes at most ${this.form.length} bytes: missed ${hex(bytes)}`);
      return;
    }

    if (this.irq & RX_DONE) {
      this.report('the packet before was not read');
    }

    const start = this.next;
    bytes.forEach((byte, i) => { this.buffer[(start + i) & 0xff] = byte; });
    this.next = (start + bytes.length) & 0xff;
    // -57 dBm in the channel; under the noise the signal itself is weaker by its SNR
    this.last = { start, length: bytes.length, rssi: 114, snr: snr * 4, signal: snr < 0 ? 114 - 2 * snr : 114 };
    this.registers.set(HEADER_CRC, crc === null ? 0 : 0x10);
    this.raise(RX_DONE | (crc === 'wrong' ? CRC_ERR : 0));
    this.report(`received ${bytes.length} bytes at ${start}${crc === 'wrong' ? ' with a wrong CRC' : crc === null ? ' without a CRC' : ''}: ${hex(bytes)}`);
  }
}
