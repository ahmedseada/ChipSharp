// A Semtech SX1276 LoRa radio on an SPI bus, with its chip select on a pin of the program's, and a second radio in the air
// (--spi 0=sx1276@17=868100000), as its data sheet "SX1276/77/78/79" Rev. 4 (March 2015) describes it in LoRa mode:
//
//   - a transfer is an address, its top bit set for a write, and bytes from that register on; the FIFO register stays
//     where it is and moves RegFifoAddrPtr instead (4.3, 4.1.2.3); SPI mode 0 up to 10 MHz
//   - LoRa mode is taken in sleep only (6.4, RegOpMode); the LoRa registers are not there before it
//   - sending: the FIFO's bytes from RegFifoTxBaseAddr, as many as RegPayloadLength says, are on the air for the time of
//     4.1.1.7's formula; then TxDone, and it stands by
//   - receiving (RXCONTINUOUS): each packet goes behind the one before in the FIFO, which wraps; RegFifoRxCurrentAddr is
//     where it starts, RegRxNbBytes how long it is, then RxDone, with PayloadCrcError when its CRC is wrong; a packet the
//     program did not take is overwritten in the registers by the next
//   - RegIrqFlags' bits go when a 1 is written; sleep empties the FIFO
//
// The other radio is on the frequency given, at spreading factor 7 and 125 kHz unless said, sync word 18. It hears a
// packet when all four agree and the settings are allowed, and 20 ms later sends the same bytes back at -57 dBm with an
// SNR of 9.5 dB. Some packets ask for something else: "far" is answered at an SNR of -6 dB, "bad" with a wrong CRC,
// "bare" without a CRC, "two" twice, the second time with an "!" behind, and "quiet" not at all.
//
// Not modelled: the FSK modem, RXSINGLE and CAD, frequency hopping, two radios at once in the air.
//
//     --spi 0=sx1276@17=868100000           a radio at 868.1 MHz
//     --spi 0=sx1276@17=433500000,12,125    at spreading factor 12 and 125 kHz
//
// It prints the settings when they change, and each packet:
//
//     SPI0 SX1276 868.100 MHz, SF7, 125 kHz, 4/5, sync 18, 2 dBm, CRC on
//     SPI0 SX1276 sent 5 bytes in 30.976 ms: 68 65 6c 6c 6f
//     SPI0 SX1276 received 5 bytes at 0: 68 65 6c 6c 6f

const KHZ = [7.8125, 10.4166667, 15.625, 20.8333333, 31.25, 41.6666667, 62.5, 125, 250, 500];
const [FIFO, OPMODE, PACONFIG, ADDR_PTR, TX_BASE, RX_BASE, RX_CURRENT, IRQ, RX_BYTES, SNR, RSSI, HOP, CONFIG1, CONFIG2, PREAMBLE,
  LENGTH, RX_BYTE_ADDR, CONFIG3, SYNC, VERSION] = [0x00, 0x01, 0x09, 0x0d, 0x0e, 0x0f, 0x10, 0x12, 0x13, 0x19, 0x1a, 0x1c, 0x1d, 0x1e, 0x20,
  0x22, 0x25, 0x26, 0x39, 0x42];
const READ_ONLY = new Set([RX_CURRENT, RX_BYTES, SNR, RSSI, HOP, RX_BYTE_ADDR, VERSION, 0x14, 0x15, 0x16, 0x17, 0x18, 0x1b]);

// The text after = of the option: the other radio's { frequency, spreading, khz }, or null when it is none.
export function parseSx1276(text) {
  const match = /^(\d{9,10})(?:,(\d+),(\d+))?$/.exec(text ?? '');
  const khz = Number(match?.[3] ?? 125);
  return match === null || !KHZ.some((width) => Math.round(width) === khz) ? null
    : { frequency: Number(match[1]), spreading: Number(match[2] ?? 7), khz };
}

const hex = (bytes) => `${bytes.slice(0, 16).map((byte) => byte.toString(16).padStart(2, '0')).join(' ')}` +
  `${bytes.length > 16 ? ` and ${bytes.length - 16} more` : ''}`;

export class Sx1276 {
  constructor(other, clock, report) {
    this.name = 'SX1276';
    this.other = other;
    this.clock = clock;
    this.report = (text) => report(`SX1276 ${text}`);
    this.said = new Set();
    this.registers = new Uint8Array(128);
    for (const [register, value] of [[OPMODE, 0x09], [6, 0x6c], [7, 0x80], [PACONFIG, 0x4f], [0x0b, 0x2b], [0x0c, 0x20],
      [TX_BASE, 0x80], [CONFIG1, 0x72], [CONFIG2, 0x70], [0x1f, 0x64], [PREAMBLE + 1, 8], [LENGTH, 1], [0x23, 0xff],
      [0x31, 0xc3], [0x37, 0x0a], [SYNC, 0x12], [VERSION, 0x12], [0x4d, 0x84]]) {
      this.registers[register] = value;
    }

    this.fifo = new Uint8Array(256);
    this.bytes = 0;
    this.shown = '';
    this.air = []; // what the other radio will send: { bytes, snr, rssi, crc }
    this.done = clock.createAlarm(() => this.gone());
    this.arrives = clock.createAlarm(() => this.arrived());
  }

  once(text) {
    if (!this.said.has(text)) {
      this.said.add(text);
      this.report(text);
    }
  }

  get mode() {
    return this.registers[OPMODE] & 7;
  }

  transfer(value, mode, hertz) {
    if (mode !== 0) {
      this.once(`SPI mode ${mode}: the chip takes mode 0`);
    }

    if (hertz > 10e6) {
      this.once(`clock ${hertz} Hz, above its 10 MHz`);
    }

    if (this.bytes++ === 0) {
      this.address = value & 0x7f;
      this.writes = (value & 0x80) !== 0;
      return 0;
    }

    const register = this.address;
    if (register !== FIFO) {
      this.address = (this.address + 1) & 0x7f;
    }

    if (register >= 0x0d && register < 0x40 && (this.registers[OPMODE] & 0x80) === 0) {
      this.once(`register ${hex([register])} in FSK mode: not the LoRa register`);
      return 0;
    }

    if (register === FIFO) {
      if (this.mode === 0) {
        this.once('the FIFO in sleep: not there');
        return 0;
      }

      const at = this.registers[ADDR_PTR];
      this.registers[ADDR_PTR] = at + 1;
      if (this.writes) {
        this.fifo[at] = value;
      }

      return this.fifo[at];
    }

    if (!this.writes) {
      return this.registers[register];
    }

    this.write(register, value);
    return 0;
  }

  deselect() {
    this.bytes = 0;
  }

  write(register, value) {
    if (READ_ONLY.has(register)) {
      return;
    }

    if (register === IRQ) {
      this.registers[IRQ] &= ~value;
      return;
    }

    if (register !== OPMODE) {
      if ([6, 7, 8, CONFIG1, CONFIG2, CONFIG3, SYNC].includes(register) && this.mode > 1) {
        this.report(`register ${hex([register])} written while it ${this.mode === 3 ? 'sends' : 'receives'}`);
      }

      this.registers[register] = value;
      return;
    }

    const before = this.mode;
    if (before !== 0) {
      value = (value & 0x7f) | (this.registers[OPMODE] & 0x80);
    }

    this.registers[OPMODE] = value;
    if (this.mode === before) {
      return;
    }

    this.done.cancel();
    if (this.mode === 0) {
      this.fifo.fill(0);
    } else if (this.mode === 3) {
      this.send();
    } else if (this.mode === 5) {
      this.show();
      this.registers[RX_BYTE_ADDR] = this.registers[RX_BASE];
    } else if (this.mode !== 1) {
      this.report(`mode ${this.mode} is not modelled`);
    }
  }

  get settings() {
    const r = this.registers;
    const spreading = r[CONFIG2] >> 4;
    const khz = KHZ[r[CONFIG1] >> 4];
    const symbol = 2 ** spreading / khz; // ms
    return { frequency: (r[6] * 65536 + r[7] * 256 + r[8]) * 32e6 / 2 ** 19, spreading, khz, symbol, coding: r[CONFIG1] >> 1 & 7,
      implicit: r[CONFIG1] & 1, crc: r[CONFIG2] >> 2 & 1, slow: r[CONFIG3] >> 3 & 1, preamble: r[PREAMBLE] * 256 + r[PREAMBLE + 1] };
  }

  show() {
    const s = this.settings;
    const pa = this.registers[PACONFIG];
    const text = `${(s.frequency / 1e6).toFixed(3)} MHz, SF${s.spreading}, ${Number(s.khz.toFixed(1))} kHz, 4/${s.coding + 4}, ` +
      `sync ${this.registers[SYNC]}, ${pa & 0x80 ? `${2 + (pa & 15)} dBm` : 'the RFO pin'}, CRC ${s.crc ? 'on' : 'off'}`;
    if (text !== this.shown) {
      this.shown = text;
      this.report(text);
      if (s.slow !== (s.symbol > 16 ? 1 : 0)) {
        this.report(`a symbol of ${s.symbol.toFixed(1)} ms with the low data rate setting ${s.slow ? 'on' : 'off'}`);
      }

      if ((s.frequency < 525e6) !== ((this.registers[OPMODE] & 8) !== 0)) {
        this.report('the wrong band\'s registers (RegOpMode, LowFrequencyModeOn)');
      }
    }
  }

  // 4.1.1.7: the time of a packet, in ms
  time(length) {
    const s = this.settings;
    const symbols = 8 + Math.max(Math.ceil((8 * length - 4 * s.spreading + 28 + 16 * s.crc - 20 * s.implicit) /
      (4 * (s.spreading - 2 * s.slow))) * (s.coding + 4), 0);
    return (s.preamble + 4.25 + symbols) * s.symbol;
  }

  send() {
    this.show();
    const length = this.registers[LENGTH];
    const from = this.registers[TX_BASE];
    this.packet = Array.from({ length }, (_, i) => this.fifo[(from + i) & 0xff]);
    this.took = this.time(length);
    this.done.schedule(this.took * 1e6);
  }

  gone() {
    this.registers[OPMODE] = (this.registers[OPMODE] & ~7) | 1;
    this.registers[IRQ] |= 0x08;
    this.report(`sent ${this.packet.length} bytes in ${this.took.toFixed(3)} ms: ${hex(this.packet)}`);
    const s = this.settings;
    const heard = Math.abs(s.frequency - this.other.frequency) < s.khz * 250 && s.spreading === this.other.spreading &&
      Math.round(s.khz) === this.other.khz && this.registers[SYNC] === 0x12;
    if (!heard) {
      this.report('nobody hears it');
      return;
    }

    const text = Buffer.from(this.packet).toString('latin1');
    if (text === 'quiet') {
      return;
    }

    const answer = { bytes: this.packet, snr: text === 'far' ? -6 : 9.5, rssi: 100, crc: text === 'bad' ? 'wrong' : text === 'bare' ? null : 'right' };
    this.air = text === 'two' ? [answer, { ...answer, bytes: [...this.packet, 0x21] }] : [answer];
    this.arrives.schedule((20 + this.time(answer.bytes.length)) * 1e6);
  }

  arrived() {
    const { bytes, snr, rssi, crc } = this.air.shift();
    if (this.air.length > 0) {
      this.arrives.schedule((5 + this.time(this.air[0].bytes.length)) * 1e6);
    }

    const r = this.registers;
    if (this.mode !== 5) {
      this.report(`does not listen: missed ${hex(bytes)}`);
      return;
    }

    const at = r[RX_BYTE_ADDR];
    bytes.forEach((byte, i) => { this.fifo[(at + i) & 0xff] = byte; });
    if (r[IRQ] & 0x40) {
      this.report('the packet before was not read');
    }

    r[RX_CURRENT] = at;
    r[RX_BYTE_ADDR] = at + bytes.length;
    r[RX_BYTES] = bytes.length;
    r[SNR] = snr * 4;
    r[RSSI] = rssi;
    r[HOP] = crc === null ? 0 : 0x40;
    r[IRQ] |= 0x50 | (crc === 'wrong' ? 0x20 : 0);
    this.report(`received ${bytes.length} bytes at ${at}${crc === 'wrong' ? ' with a wrong CRC' : crc === null ? ' without a CRC' : ''}: ${hex(bytes)}`);
  }
}
