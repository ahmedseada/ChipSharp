// The Microchip MCP2515 CAN controller on an SPI bus, with its chip select on a pin of the program's, and a second node on
// its CAN bus (--spi 0=mcp2515@17=8,500000), as its data sheet DS20001801J describes it:
//
//   - the instructions of table 12-1, each from chip select low to high, in SPI mode 0 or 3 up to 10 MHz
//   - the registers of table 11-1 with their reset values; CNF1 to CNF3, the filters and the masks change in configuration
//     mode only (10.1), where alone the filters and masks read back
//   - the mode changes once no frame waits to be sent (10.); configuration mode clears the error counters
//   - of the transmit buffers that wait, the one of the highest priority goes first, then the highest-numbered (3.2)
//   - a frame received goes to RXB0 or RXB1 by the masks and filters (4.2, 4.5), which hold a standard frame's first two
//     data bytes to the extended bits; RXB0's goes to RXB1 when RXB0 is full and BUKT set (4.2.1); a full buffer loses it
//     and sets RX0OVR or RX1OVR
//   - a frame no one acknowledges is sent again, TEC up 8 to 128; one that fails on the bus likewise, until bus-off above
//     255, and back once the bus was idle for 128 times 11 bits (6.7)
//
// The bit timing the program sets, with the crystal given, makes the bitrate; a node at another bitrate hears nothing.
// The length of a frame on the bus is counted without its stuff bits. Not modelled: sleep, one-shot, the RTS and buffer
// pins, INT (its pin is nobody's here), receive errors.
//
//     --spi 0=mcp2515@17=8,500000          an 8 MHz crystal, a bus with another node at 500 kbit/s
//     --spi 0=mcp2515@17=16,125000,alone   no other node: nothing is acknowledged
//     --spi 0=mcp2515@17=8,500000,short    CAN_H and CAN_L shorted: every frame fails
//
// The other node answers a data frame with the same data and kind under the next id, and a remote frame with a data
// frame of that id and length, its bytes 1, 2, 3, ...; the standard id 1000 with one byte, n, asks it for n frames back to
// back, ids 1100 and up, standard and extended in turn.
//
// It prints the bus's setting and each frame:
//
//     SPI0 MCP2515 500000 bit/s, sample point 75.0%, mode normal
//     SPI0 MCP2515 sent TXB2 std 291 [3] 01 02 03
//     SPI0 MCP2515 received std 292 [3] 01 02 03 into RXB0
//     SPI0 MCP2515 lost std 1102 [1] 02: both buffers full

const MODES = { 0: 'normal', 1: 'sleep', 2: 'loopback', 3: 'listen-only', 4: 'configuration' };
const TXB = [0x30, 0x40, 0x50];
const RXB = [0x60, 0x70];
const FILTER = [0x00, 0x04, 0x08, 0x10, 0x14, 0x18];
const [CANSTAT, CANCTRL, TEC, REC, CNF3, CNF2, CNF1, CANINTF, EFLG] = [0x0e, 0x0f, 0x1c, 0x1d, 0x28, 0x29, 0x2a, 0x2c, 0x2d];
// the registers BIT MODIFY changes (table 11-1, the shaded ones); on another it writes the whole byte (12.10)
const BIT_MODIFY = new Set([0x0c, 0x0d, 0x0f, 0x28, 0x29, 0x2a, 0x2b, 0x2c, 0x2d, 0x30, 0x40, 0x50, 0x60, 0x70]);

// The text after = of the option: { crystal, bitrate, fault }, or null when it is none.
export function parseMcp2515(text) {
  const match = /^(8|16),(\d+)(?:,(alone|short))?$/.exec(text ?? '');
  return match === null ? null : { crystal: Number(match[1]) * 1e6, bitrate: Number(match[2]), fault: match[3] ?? null };
}

const hex = (bytes) => bytes.map((byte) => byte.toString(16).padStart(2, '0')).join(' ');

function shown(frame) {
  return `${frame.extended ? 'ext' : 'std'} ${frame.id} [${frame.dlc}]${frame.remote ? ' remote' : ''}` +
    `${frame.data.length > 0 ? ` ${hex(frame.data)}` : ''}`;
}

export class Mcp2515 {
  constructor(options, clock, report) {
    this.name = 'MCP2515';
    this.options = options;
    this.clock = clock;
    this.report = (text) => report(`MCP2515 ${text}`);
    this.said = new Set();
    this.registers = new Uint8Array(128);
    this.wire = []; // what the bus still has to carry: { frame, from (a transmit buffer, or null: the other node) }
    this.busy = false;
    this.bytes = 0;
    this.alarm = clock.createAlarm(() => this.frameEnded());
    this.back = clock.createAlarm(() => this.recovered());
    this.readyAt = 0;
    this.reset();
  }

  once(text) {
    if (!this.said.has(text)) {
      this.said.add(text);
      this.report(text);
    }
  }

  reset() {
    this.registers.fill(0);
    this.registers[CANSTAT] = 0x80;
    this.registers[CANCTRL] = 0x87;
    this.wire = [];
    this.busy = false;
    this.alarm.cancel();
    this.back.cancel();
    this.readyAt = this.clock.nanos + 128e9 / this.options.crystal;
  }

  get mode() {
    return this.registers[CANSTAT] >> 5;
  }

  // ---- SPI ----

  transfer(value, mode, hertz) {
    if (mode === 1 || mode === 2) {
      this.once(`SPI mode ${mode}: the chip takes mode 0 or 3`);
    }

    if (hertz > 10e6) {
      this.once(`clock ${hertz} Hz, above its 10 MHz`);
    }

    const at = this.bytes++;
    if (at === 0) {
      if (this.clock.nanos < this.readyAt) {
        this.once('an instruction within 128 clocks of its reset');
      }

      this.instruction = value;
      this.after = null;
      if (value === 0xc0) {
        this.reset();
      } else if ((value & 0xf8) === 0x80) {
        for (let i = 0; i < 3; i++) {
          if (value >> i & 1) {
            this.write(TXB[i], this.registers[TXB[i]] | 0x08);
          }
        }
      } else if ((value & 0xf9) === 0x90) {
        this.address = RXB[value >> 2 & 1] + ((value >> 1 & 1) === 0 ? 1 : 6);
        this.after = () => { this.registers[CANINTF] &= ~(1 << (value >> 2 & 1)); };
      } else if ((value & 0xf8) === 0x40 && (value & 7) < 6) {
        this.address = TXB[value >> 1 & 3] + ((value & 1) === 0 ? 1 : 6);
      } else if (![0x02, 0x03, 0x05, 0xa0, 0xb0].includes(value)) {
        this.report(`no instruction: ${hex([value])}`);
      }

      return 0;
    }

    switch (this.instruction) {
      case 0x03:
        if (at === 1) {
          this.address = value & 0x7f;
          return 0;
        }

        return this.read(this.address++ & 0x7f);
      case 0x02:
        if (at === 1) {
          this.address = value & 0x7f;
        } else {
          this.write(this.address++ & 0x7f, value);
        }

        return 0;
      case 0x05:
        if (at === 1) {
          this.address = value & 0x7f;
        } else if (at === 2) {
          this.mask = BIT_MODIFY.has(this.address) ? value : 0xff;
        } else if (at === 3) {
          this.write(this.address, (this.registers[this.address] & ~this.mask) | (value & this.mask));
        }

        return 0;
      case 0xa0: {
        const flags = this.registers[CANINTF];
        const waits = (i) => this.registers[TXB[i]] >> 3 & 1;
        return (flags & 3) | waits(0) << 2 | (flags >> 2 & 1) << 3 | waits(1) << 4 | (flags >> 3 & 1) << 5 |
          waits(2) << 6 | (flags >> 4 & 1) << 7;
      }
      default:
        if ((this.instruction & 0xf9) === 0x90) {
          return this.registers[this.address++ & 0x7f];
        }

        if ((this.instruction & 0xf8) === 0x40) {
          this.write(this.address++ & 0x7f, value);
        }

        return 0;
    }
  }

  deselect() {
    this.bytes = 0;
    this.after?.();
    this.after = null;
  }

  read(register) {
    if ((register & 0x0f) === 0x0e || (register & 0x0f) === 0x0f) {
      return this.registers[register & 0x0f]; // CANSTAT and CANCTRL are in every row
    }

    const filter = (register < 0x1c && register % 16 < 12) || (register >= 0x20 && register < 0x28);
    return filter && this.mode !== 4 ? 0 : this.registers[register];
  }

  write(register, value) {
    if ((register & 0x0f) === 0x0f) {
      register = CANCTRL;
    }

    const filter = (register < 0x1c && register % 16 < 12) || (register >= 0x20 && register < 0x28);
    if ((filter || (register >= CNF3 && register <= CNF1)) && this.mode !== 4) {
      this.report(`register ${hex([register])} written outside configuration mode: it keeps its value`);
      return;
    }

    if (register === CANSTAT || register === TEC || register === REC || register > 0x60 && register !== 0x70) {
      return;
    }

    if (TXB.some((base) => register > base && register < base + 14 && this.registers[base] & 0x08)) {
      this.report(`register ${hex([register])} of a buffer that waits to be sent: it keeps its value`);
      return;
    }

    const flags = register === EFLG ? (this.registers[EFLG] & 0x3f) | (value & 0xc0) : value;
    this.registers[register] = flags;
    if (register === CANCTRL && value & 0x10) {
      TXB.forEach((base, i) => {
        if (this.registers[base] & 0x08 && this.sending !== i) {
          this.registers[base] = (this.registers[base] & ~0x08) | 0x40;
          this.report(`dropped TXB${i}`);
        }
      });
      if (this.failing) {
        this.dropped = true; // the one on the bus goes when it fails next
      }
    }

    this.pump();
  }

  // ---- The bus ----

  get bit() {
    const [cnf1, cnf2, cnf3] = [this.registers[CNF1], this.registers[CNF2], this.registers[CNF3]];
    const quantum = 2 * ((cnf1 & 0x3f) + 1) / this.options.crystal;
    const [propagation, phase1] = [(cnf2 & 7) + 1, (cnf2 >> 3 & 7) + 1];
    const phase2 = cnf2 & 0x80 ? (cnf3 & 7) + 1 : Math.max(phase1, 2);
    const quanta = 1 + propagation + phase1 + phase2;
    const jump = (cnf1 >> 6) + 1;
    if (phase2 < 2 || propagation + phase1 < phase2 || phase2 <= jump) {
      this.once(`a bit timing its rules (5.5) do not allow: ${propagation} + ${phase1} + ${phase2}, jump ${jump}`);
    }

    return { rate: 1 / (quantum * quanta), sample: (quanta - phase2) / quanta };
  }

  // Whatever can happen next: a change of mode, the next frame on the bus.
  pump() {
    if (this.busy) {
      return;
    }

    const wanted = this.registers[CANCTRL] >> 5;
    const waiting = TXB.map((base, i) => ({ i, priority: this.registers[base] & 3 })).filter(({ i }) => this.registers[TXB[i]] & 0x08);
    if (wanted !== this.mode && (waiting.length === 0 || this.mode === 3 || this.mode === 4)) {
      this.registers[CANSTAT] = wanted << 5;
      if (wanted === 4) {
        this.registers[TEC] = this.registers[REC] = 0;
        this.registers[EFLG] &= 0xc0;
        this.back.cancel();
      } else {
        const { rate, sample } = this.bit;
        this.report(`${Math.round(rate)} bit/s, sample point ${(100 * sample).toFixed(1)}%, mode ${MODES[wanted] ?? wanted}`);
        this.heard = Math.abs(rate / this.options.bitrate - 1) < 0.005;
      }
    }

    if ((this.mode !== 0 && this.mode !== 2) || this.registers[EFLG] & 0x20) {
      return;
    }

    const next = waiting.sort((a, b) => b.priority - a.priority || b.i - a.i)[0];
    if (this.wire.length === 0 && next !== undefined) {
      this.wire.push({ frame: this.frameOf(TXB[next.i]), from: next.i });
    }

    if (this.wire.length > 0) {
      this.busy = true;
      this.sending = this.wire[0].from;
      const { frame } = this.wire[0];
      const bits = (frame.extended ? 67 : 47) + (frame.remote ? 0 : 8 * frame.data.length);
      this.alarm.schedule(bits / this.bit.rate * 1e9);
    }
  }

  frameOf(base) {
    const r = this.registers;
    const extended = (r[base + 2] & 0x08) !== 0;
    const standard = r[base + 1] << 3 | r[base + 2] >> 5;
    const remote = (r[base + 5] & 0x40) !== 0;
    const dlc = r[base + 5] & 0x0f;
    return { extended, remote, dlc, id: extended ? standard * 0x40000 + ((r[base + 2] & 3) << 16 | r[base + 3] << 8 | r[base + 4]) : standard,
      data: remote ? [] : [...r.slice(base + 6, base + 6 + Math.min(dlc, 8))] };
  }

  frameEnded() {
    const { frame, from } = this.wire.shift();
    this.busy = false;
    this.sending = undefined;
    if (from === null) {
      this.receive(frame);
    } else if (this.mode === 2) {
      this.sent(from, frame);
      this.receive(frame);
    } else if (this.options.fault !== null || !this.heard) {
      this.failed(from, frame);
    } else {
      this.sent(from, frame);
      this.answer(frame);
    }

    this.pump();
  }

  sent(from, frame) {
    this.failing = false;
    this.registers[TXB[from]] &= ~0x08;
    this.registers[CANINTF] |= 4 << from;
    this.registers[TEC] = Math.max(0, this.registers[TEC] - 1);
    this.errorFlags();
    this.report(`sent TXB${from} ${shown(frame)}`);
  }

  // A frame that failed: no acknowledgement (TEC stays at 128, 6.7's figure and CAN's own exception), or an error.
  failed(from, frame) {
    this.failing = true;
    const short = this.options.fault === 'short';
    const errors = this.registers[TEC] + 8;
    if (this.registers[TEC] === 0) {
      this.report(`${short ? 'an error in' : 'no acknowledgement of'} ${shown(frame)}: sent again and again`);
    }

    if (this.dropped) {
      this.dropped = false;
      this.failing = false;
      this.registers[TXB[from]] = (this.registers[TXB[from]] & ~0x08) | 0x40;
      this.report(`dropped TXB${from}`);
    }

    if (short && errors > 255) {
      this.registers[TEC] = 255;
      this.registers[EFLG] |= 0x20;
      this.report('bus-off');
      this.back.schedule(128 * 11 / this.bit.rate * 1e9);
    } else {
      this.registers[TEC] = short ? errors : Math.min(errors, 128);
    }

    this.errorFlags();
  }

  recovered() {
    this.registers[TEC] = this.registers[REC] = 0;
    this.registers[EFLG] &= ~0x20;
    this.errorFlags();
    this.report('back on the bus');
    this.pump();
  }

  errorFlags() {
    const tec = this.registers[TEC];
    this.registers[EFLG] = (this.registers[EFLG] & 0xe0) | (tec >= 128 ? 0x10 : 0) | (tec >= 96 ? 0x05 : 0);
  }

  // The other node's part.
  answer(frame) {
    const say = (answer) => this.wire.push({ frame: answer, from: null });
    if (frame.remote) {
      say({ ...frame, remote: false, data: Array.from({ length: Math.min(frame.dlc, 8) }, (_, i) => i + 1) });
    } else if (!frame.extended && frame.id === 1000 && frame.data.length === 1) {
      for (let i = 0; i < frame.data[0]; i++) {
        say({ id: 1100 + i, extended: i % 2 === 1, remote: false, dlc: 1, data: [i] });
      }
    } else {
      say({ ...frame, id: (frame.id + 1) % (frame.extended ? 0x20000000 : 0x800) });
    }
  }

  // ---- Receiving ----

  passes(frame, buffer) {
    if ((this.registers[RXB[buffer]] & 0x60) === 0x60) {
      return true;
    }

    const four = (base) => (this.registers[base] << 24 | this.registers[base + 1] << 16 | this.registers[base + 2] << 8 | this.registers[base + 3]) >>> 0;
    // the frame as a filter's four registers would have it: the standard bits, then the extended ones or two data bytes
    const standard = frame.extended ? Math.floor(frame.id / 0x40000) : frame.id;
    const rest = frame.extended ? frame.id % 0x40000 : (frame.data[0] ?? 0) << 8 | (frame.data[1] ?? 0);
    const held = standard * 0x200000 + rest;
    const strip = (value) => Math.floor(value / 0x200000) * 0x200000 + value % 0x40000;
    const mask = strip(four(0x20 + 4 * buffer));
    return FILTER.slice(buffer === 0 ? 0 : 2, buffer === 0 ? 2 : 6).some((base) =>
      (this.registers[base + 1] & 0x08) !== 0 === frame.extended && ((strip(four(base)) ^ held) & mask) === 0);
  }

  receive(frame) {
    const full = this.registers[CANINTF] & 3;
    let into = this.passes(frame, 0) ? 0 : this.passes(frame, 1) ? 1 : -1;
    if (into === -1) {
      this.report(`filtered out ${shown(frame)}`);
      return;
    }

    if (into === 0 && full & 1 && this.registers[RXB[0]] & 0x04) {
      into = 1;
    }

    if (full >> into & 1) {
      this.registers[EFLG] |= into === 0 ? 0x40 : 0x80;
      this.report(`lost ${shown(frame)}: ${full === 3 ? 'both buffers' : `RXB${into}`} full`);
      return;
    }

    const base = RXB[into];
    const standard = frame.extended ? Math.floor(frame.id / 0x40000) : frame.id;
    const rest = frame.extended ? frame.id % 0x40000 : 0;
    const bytes = [standard >> 3, (standard & 7) << 5 | (frame.extended ? 0x08 : frame.remote ? 0x10 : 0) | rest >> 16,
      rest >> 8 & 0xff, rest & 0xff, frame.dlc | (frame.extended && frame.remote ? 0x40 : 0), ...frame.data];
    // the bytes past the frame's are what was there before (4.1.2): here, all ones
    this.registers.set([...bytes, ...Array(13 - bytes.length).fill(0xff)], base + 1);
    this.registers[CANINTF] |= 1 << into;
    this.report(`received ${shown(frame)} into RXB${into}`);
  }
}
