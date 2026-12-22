// A Modbus RTU unit on an RS485 bus on a UART (--serial 1=modbus), number 17, as the "MODBUS over Serial Line Specification
// and Implementation Guide" V1.02 and the "MODBUS Application Protocol Specification" V1.1b3 describe one:
//
//   - its port is 8E1 (serial line, 2.5.1), 8N1 with @8n1: bytes in another format are noise to it
//   - a frame ends with 3.5 characters of quiet (2.5.1.1; 1.75 ms above 19200 baud); more than 1.5 characters (0.75 ms)
//     between two bytes spoil it, and so does a wrong CRC (6.2.2): the unit says nothing
//   - functions 1 to 6, 15 and 16 (application protocol, chapter 6), refused with the function's top bit and 1 (no such
//     function), 2 (no such address) or 3 (a count out of range)
//   - unit 0 is every unit: it acts and says nothing (serial line, 2.2)
//
// It has 200 coils, 300 inputs, 200 holding registers and 20 input registers, 0 but for the ones of the application
// protocol's own examples: coils 19 to 37 CD 6B 05 (6.1), inputs 196 to 217 AC DB 35 (6.2), holding registers 107 to 109 555, 0
// and 100 (6.3), input register 8 10 (6.4). It answers 2 ms after the frame's end, or
//
//     --serial 1=modbus@echo      the board's receiver stays on while it sends (/RE to ground): it hears its own bytes
//     --serial 1=modbus@echoless  the same with no unit on the bus: it hears itself and nothing else
//     --serial 1=modbus@junk      a 00 comes before each answer, as when a transceiver turns round
//     --serial 1=modbus@wrong     each second answer has a bit wrong
//     --serial 1=modbus@cut       each second answer stops after three bytes
//     --serial 1=modbus@other     the late answer of unit 18 comes first
//     --serial 1=modbus@fast      it answers after 3.5 characters and nothing more
//     --serial 1=modbus@slow      it answers after 1.2 s
//     --serial 1=modbus@noise     someone else sends without a pause
//
// It prints each frame it takes and what it does, and a frame sent too soon after another:
//
//     UART1 Modbus 11 03 00 6b 00 03 76 87: registers 107 to 109
//     UART1 Modbus answers 11 03 06 02 2b 00 00 00 64 c8 ba

export const MODBUS_OPTIONS = ['8n1', 'echo', 'echoless', 'junk', 'wrong', 'cut', 'other', 'fast', 'slow', 'noise'];

const UNIT = 17;
const hex = (bytes) => bytes.map((byte) => byte.toString(16).padStart(2, '0')).join(' ');

// The specification's procedure, bit by bit (6.2.2).
function crcOf(bytes) {
  let crc = 0xffff;
  for (const byte of bytes) {
    crc ^= byte;
    for (let i = 0; i < 8; i++) {
      crc = crc & 1 ? (crc >> 1) ^ 0xa001 : crc >> 1;
    }
  }

  return [crc & 0xff, crc >> 8];
}

function bitsFrom(length, at, bytes, count) {
  const bits = new Array(length).fill(0);
  for (let i = 0; i < count; i++) {
    bits[at + i] = bytes[i >> 3] >> (i & 7) & 1;
  }

  return bits;
}

export class ModbusUnit {
  constructor(wire, clock, report, option) {
    this.wire = wire;
    this.clock = clock;
    this.report = (text) => report(`Modbus ${text}`);
    this.option = option;
    this.coils = bitsFrom(200, 19, [0xcd, 0x6b, 0x05], 19);
    this.inputs = bitsFrom(300, 196, [0xac, 0xdb, 0x35], 22);
    this.holding = new Array(200).fill(0);
    [this.holding[107], this.holding[108], this.holding[109]] = [555, 0, 100];
    this.input = new Array(20).fill(0);
    this.input[8] = 10;
    this.bytes = [];
    this.last = -Infinity;
    this.spoilt = false;
    this.answers = 0;
    this.end = clock.createAlarm(() => this.frame());
    if (option === 'noise') {
      this.noise = clock.createAlarm(() => { this.wire.send([0x55]); this.noise.schedule(this.wire.frame * this.wire.bit); });
      this.noise.schedule(1e6);
    }
  }

  // 3.5 characters of 11 bits, and 1.5; above 19200 baud 1750 and 750 us (2.5.1.1)
  quiet(characters) {
    return this.wire.bit < 1e9 / 19200 - 1 ? (characters === 3.5 ? 1750e3 : 750e3) : characters * 11 * this.wire.bit;
  }

  receive(value) {
    if (this.option?.startsWith('echo')) {
      this.wire.uart.feedByte(value);
    }

    const format = this.wire.uart.lineCtrlRegister & 0x6e; // WLEN, STP2, EPS, PEN
    if (format !== (this.option === '8n1' ? 0x60 : 0x66)) {
      this.once ??= this.report(`cannot read the port's format (it is ${this.option === '8n1' ? '8N1' : '8E1'})`) ?? true;
      return;
    }

    const now = this.clock.nanos;
    const gap = now - this.last - this.wire.frame * this.wire.bit;
    if (this.bytes.length > 0 && gap > this.quiet(1.5)) {
      this.report(`a gap of ${(gap / 1e3).toFixed(0)} us inside a frame`);
      this.spoilt = true;
    } else if (this.bytes.length === 0 && gap < this.quiet(3.5) - 1e3) {
      this.report(`a frame ${(gap / 1e3).toFixed(0)} us after the last byte, not ${(this.quiet(3.5) / 1e3).toFixed(0)}`);
    }

    this.bytes.push(value);
    this.last = now;
    this.end.schedule(this.quiet(3.5));
  }

  frame() {
    const bytes = this.bytes;
    const spoilt = this.spoilt;
    this.bytes = [];
    this.spoilt = false;
    if (spoilt || bytes.length < 4 || bytes.length > 256 || hex(crcOf(bytes.slice(0, -2))) !== hex(bytes.slice(-2))) {
      this.report(`not a frame: ${hex(bytes)}`);
      return;
    }

    if (this.option === 'echoless' || (bytes[0] !== UNIT && bytes[0] !== 0)) {
      this.report(`${hex(bytes)}: not for this unit`);
      return;
    }

    const answer = this.act(bytes.slice(1, -2), hex(bytes));
    if (bytes[0] === 0) {
      return;
    }

    const frame = [UNIT, ...answer];
    frame.push(...crcOf(frame));
    const odd = ++this.answers % 2 === 0;
    let sent = frame;
    if (this.option === 'wrong' && odd) {
      sent = frame.map((byte, i) => (i === 2 ? byte ^ 0x08 : byte));
    } else if (this.option === 'cut' && odd) {
      sent = frame.slice(0, 3);
    } else if (this.option === 'junk') {
      sent = [0, ...frame];
    } else if (this.option === 'other') {
      const other = [18, ...answer];
      sent = [...other, ...crcOf(other)];
    }

    this.report(`answers ${hex(sent)}`);
    this.wire.send(sent, this.option === 'fast' ? 0 : this.option === 'slow' ? 1200e6 : 2e6);
    this.last = this.wire.toChip.until;
    if (this.option === 'other') {
      this.wire.send(frame, 30e6);
      this.report(`answers ${hex(frame)}`);
      this.last = this.wire.toChip.until;
    }
  }

  act(request, shown) {
    const [code] = request;
    const refuse = (reason) => {
      this.report(`${shown}: refused, ${reason}`);
      return [code | 0x80, reason];
    };
    const word = (at) => request[at] << 8 | request[at + 1];
    const [address, second] = [word(1), word(3)];
    if (![1, 2, 3, 4, 5, 6, 15, 16].includes(code)) {
      return refuse(1);
    }

    const single = code === 5 || code === 6;
    const count = single ? 1 : second;
    const [store, most, name] = { 1: [this.coils, 2000, 'coils'], 2: [this.inputs, 2000, 'inputs'], 3: [this.holding, 125, 'registers'],
      4: [this.input, 125, 'input registers'], 5: [this.coils, 1, 'coils'], 6: [this.holding, 1, 'registers'],
      15: [this.coils, 1968, 'coils'], 16: [this.holding, 123, 'registers'] }[code];
    const bits = store === this.coils || store === this.inputs;
    const bytes = bits ? Math.ceil(count / 8) : 2 * count;
    if (count < 1 || count > most || (code >= 15 && (request[5] !== bytes || request.length !== 6 + bytes)) ||
        (code === 5 && second !== 0 && second !== 0xff00) || (code < 15 && request.length !== 5)) {
      return refuse(3);
    }

    if (address + count > store.length) {
      return refuse(2);
    }

    const range = `${name} ${address}${count > 1 ? ` to ${address + count - 1}` : ''}`;
    if (code <= 4) {
      this.report(`${shown}: ${range}`);
      const values = store.slice(address, address + count);
      return [code, bytes, ...(bits
        ? Array.from({ length: bytes }, (_, i) => values.slice(8 * i, 8 * i + 8).reduce((byte, bit, k) => byte | bit << k, 0))
        : values.flatMap((value) => [value >> 8, value & 0xff]))];
    }

    for (let i = 0; i < count; i++) {
      store[address + i] = code === 5 ? (second === 0 ? 0 : 1) : code === 6 ? second
        : code === 15 ? request[6 + (i >> 3)] >> (i & 7) & 1 : word(6 + 2 * i);
    }

    this.report(`${shown}: ${range} = ${store.slice(address, address + count).join(' ')}`);
    return request.slice(0, 5);
  }
}
