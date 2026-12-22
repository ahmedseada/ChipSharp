// An NXP PN532 NFC reader on an I2C bus (at 0x24) or an SPI bus, as its user manual (UM0701-02, Rev. 02) and application note
// (AN10609_3, Rev. 1.2) describe it, with one card or none in its field:
//
//   - frames (6.2.1): 00 00 FF, a length and its complement, D4 or D5, the bytes, a checksum, 00. A frame with a wrong length
//     or checksum gets nothing back; one it takes gets 00 00 FF 00 FF 00 after 0.5 ms, then its answer; a wrong command the error
//     frame. That same frame from the program calls off what it does
//   - it starts asleep (LowVbat, the application note's 2.5.1): the first transfer wakes it, 2 ms later, and until then it
//     does not answer (on the wire it would hold the clock); SAMConfiguration first, before any other command
//   - over I2C a read begins with a status byte, bit 0 ready; its other bits are undefined, and read 0x5a here. A read that
//     found it ready takes the frame, and what it did not read of it is lost, as 6.2.4 says, which it prints. It does not answer
//     for 0.3 ms after an exchange
//   - over SPI each byte goes least significant bit first, and a transfer begins with 1 (a frame to it), 2 (its status) or 3 (a
//     frame from it) (6.2.5)
//   - InListPassiveTarget (0x4A) looks for a card as often as RFConfiguration's item 5 says, 5 ms each time without one (for
//     ever with its default); it adds the ATS of a card that has one unless SetParameters turned RATS off
//   - InDataExchange (0x40) with READ (0x30) gives 16 bytes of an NTAG213 (NXP's data sheet, Rev. 3.2), from page 0 again beyond
//     the last; a page beyond them, or a card that wants a key, gives the status 0x01 or 0x14 and lets the card go
//
//     --i2c 0:0x24=pn532           an NTAG213 with a link, https://chipsharp.dev/a, and a text, Hello
//     --i2c 0:0x24=pn532@none      no card; pn532@classic  a MIFARE Classic 1K; pn532@bank  one of ISO/IEC 14443-4;
//                                  pn532@long  an NTAG216 with a message of 300 bytes; pn532@blank  a new NTAG213
//     --i2c 0:0x24=pn532@evil      a tag whose message says it is longer than the tag; pn532@records  one whose record says it is
//                                  longer than its message
//     --i2c 0:0x24=pn532@badsum    each second answer has a wrong checksum; pn532@mute  it takes each command and never answers
//     --spi 0=pn532@17[=<one of these>]   the same on SPI, its SS on GPIO 17
//
// It prints what it is told: "PN532 awake", "PN532 looks for a card: id 04a1b2c3d4e5f6", "PN532 reads page 4".

const MS = 1e6;

export const PN532_OPTIONS = ['none', 'classic', 'bank', 'long', 'blank', 'evil', 'records', 'badsum', 'mute'];

const text = (value) => [...value].map((letter) => letter.charCodeAt(0));

// A tag's pages, from its data on: the serial number's pages, the capability container, the blocks.
function tag(sizeByte, pages, data) {
  const bytes = new Uint8Array(pages * 4);
  bytes.set([0x04, 0xa1, 0xb2, 0x9f, 0xc3, 0xd4, 0xe5, 0xf6, 0x04, 0x48, 0x00, 0x00, 0xe1, 0x10, sizeByte, 0x00]);
  bytes.set(data, 16);
  return bytes;
}

const LINK = [0x91, 0x01, 0x10, 0x55, 0x04, ...text('chipsharp.dev/a')];
const HELLO = [0x51, 0x01, 0x08, 0x54, 0x02, ...text('enHello')];
const NTAG = { atqa: [0x00, 0x44], sak: 0x00, id: [0x04, 0xa1, 0xb2, 0xc3, 0xd4, 0xe5, 0xf6] };
const LOCK = [0x01, 0x03, 0xa0, 0x0c, 0x34]; // the lock control block an NTAG213 has when it is new (table 5)
const long = [0xc1, 0x01, 0x00, 0x00, 0x01, 0x25, 0x54, 0x02, ...text('en'), ...Array.from({ length: 290 }, (_, i) => 0x61 + (i % 26))];
const CARDS = {
  ntag: { ...NTAG, memory: tag(0x12, 45, [...LOCK, 0x00, 0x03, LINK.length + HELLO.length, ...LINK, ...HELLO, 0xfe]) },
  blank: { ...NTAG, memory: tag(0x12, 45, [...LOCK, 0x03, 0x00, 0xfe]) },
  long: { ...NTAG, memory: tag(0x6d, 231, [0x03, 0xff, long.length >> 8, long.length & 0xff, ...long, 0xfe]) },
  evil: { ...NTAG, memory: tag(0x12, 45, [0x03, 0xff, 0x7f, 0xff, 0xd1, 0x01]) },
  records: { ...NTAG, memory: tag(0x12, 45, [0x03, 0x08, 0xc1, 0x01, 0xff, 0xff, 0xff, 0xf0, 0x54, 0x02, 0xfe]) },
  classic: { atqa: [0x00, 0x04], sak: 0x08, id: [0xde, 0xad, 0xbe, 0x01], memory: null },
  bank: { atqa: [0x03, 0x44], sak: 0x20, id: [0x04, 0x11, 0x22, 0x33, 0x44, 0x55, 0x66], ats: [0x06, 0x75, 0x77, 0x81, 0x02, 0x80], memory: null },
};

function frame(bytes, spoil) {
  const sum = bytes.reduce((total, byte) => total + byte, 0);
  return [0x00, 0x00, 0xff, bytes.length, -bytes.length & 0xff, ...bytes, (-sum & 0xff) ^ (spoil ? 0x01 : 0), 0x00];
}

const TAKEN = [0x00, 0x00, 0xff, 0x00, 0xff, 0x00];

// The chip behind its bus: whole frames in (receive), whole frames out (next, once there is one).
class Chip {
  constructor(clock, report, option) {
    this.clock = clock;
    this.report = (line) => report(`PN532 ${line}`);
    this.option = option;
    this.card = option === 'none' ? null : CARDS[option] ?? CARDS.ntag;
    this.awakeAt = null;        // when it is awake; null: asleep
    this.normal = false;        // SAMConfiguration has been sent
    this.retries = 0xff;
    this.rats = true;
    this.selected = false;
    this.frames = [];           // what it has to give: { at, bytes }
    this.answers = 0;
    this.quietUntil = 0;
  }

  // Whether it is awake; a first transfer wakes it.
  awake() {
    if (this.awakeAt === null) {
      this.awakeAt = this.clock.nanos + 2 * MS;
      this.report('wakes');
    }

    return this.clock.nanos >= this.awakeAt;
  }

  get ready() {
    return this.frames.length > 0 && this.clock.nanos >= this.frames[0].at;
  }

  // A frame from the program, as its bytes came.
  receive(bytes) {
    const start = bytes.findIndex((byte, i) => byte === 0x00 && bytes[i + 1] === 0xff);
    if (start < 0) {
      return;
    }

    const [length, complement] = bytes.slice(start + 2, start + 4);
    if (length === 0x00 && complement === 0xff) {
      this.frames = []; // called off
      return;
    }

    const data = bytes.slice(start + 4, start + 4 + length);
    if (((length + complement) & 0xff) !== 0 || data.length < length ||
        ((data.reduce((sum, byte) => sum + byte, 0) + bytes[start + 4 + length]) & 0xff) !== 0) {
      this.report('a frame with a wrong length or checksum');
      return;
    }

    this.frames = [{ at: this.clock.nanos + 0.5 * MS, bytes: TAKEN }]; // a new command ends the one before
    if (this.option === 'mute') {
      return;
    }

    const reply = this.command(data[1], data.slice(2));
    if (reply !== null) {
      this.answers++;
      const spoil = this.option === 'badsum' && this.answers > 5 && this.answers % 2 === 0;
      this.frames.push({ at: this.clock.nanos + (0.5 + reply.after) * MS,
        bytes: reply.bytes === null ? frame([0x7f]) : frame([0xd5, data[1] + 1, ...reply.bytes], spoil) });
    }
  }

  // What a command answers, and how many milliseconds later; no bytes: the error frame; null: nothing for ever.
  command(code, values) {
    if (!this.normal && code !== 0x14) {
      this.report(`does not take command ${code.toString(16)} before SAMConfiguration`);
      return { after: 0.2, bytes: null };
    }

    switch (code) {
      case 0x14:
        this.normal = values[0] === 1;
        this.report(this.normal ? 'awake' : `SAM mode ${values[0]}`);
        return { after: 0.5, bytes: [] };
      case 0x02:
        return { after: 0.5, bytes: [0x32, 0x01, 0x06, 0x07] };
      case 0x12:
        this.rats = (values[0] & 0x10) !== 0;
        return { after: 0.3, bytes: [] };
      case 0x32:
        if (values[0] === 5) {
          this.retries = values[3];
        }

        return { after: 0.3, bytes: [] };
      case 0x4a:
        return this.list(values);
      case 0x40:
        return this.exchange(values);
      case 0x52:
        this.selected = false;
        this.report('lets the card go');
        return { after: 1, bytes: [0x00] };
      default:
        this.report(`command ${code.toString(16)} is not modelled`);
        return { after: 0.2, bytes: null };
    }
  }

  list([count, kind]) {
    if (count < 1 || count > 2 || kind !== 0) {
      return { after: 0.2, bytes: null };
    }

    if (this.card === null) {
      this.report('looks for a card: none');
      return this.retries === 0xff ? null : { after: 5 * (this.retries + 1), bytes: [0x00] };
    }

    const { atqa, sak, id, ats } = this.card;
    this.selected = true;
    this.report(`looks for a card: id ${id.map((byte) => byte.toString(16).padStart(2, '0')).join('')}`);
    return { after: 8, bytes: [0x01, 0x01, ...atqa, sak, id.length, ...id, ...(this.rats && ats !== undefined ? ats : [])] };
  }

  exchange([number, command, page]) {
    if (number !== 1 || !this.selected) {
      return { after: 0.3, bytes: [0x27] };
    }

    const { memory } = this.card;
    if (command !== 0x30 || memory === null || page * 4 >= memory.length) {
      this.report(`the card refuses page ${page}`);
      this.selected = false;
      return { after: memory === null ? 2 : 51.2, bytes: [memory === null ? 0x14 : 0x01] };
    }

    this.report(`reads page ${page}`);
    return { after: 2, bytes: [0x00, ...Array.from({ length: 16 }, (_, i) => memory[(page * 4 + i) % memory.length])] };
  }

  taken() {
    this.frames.shift();
    this.quietUntil = this.clock.nanos + 0.3 * MS;
  }
}

export class Pn532OnI2c {
  constructor(clock, log, at) {
    this.name = 'PN532';
    this.clock = clock;
    this.chip = new Chip(clock, log, at);
    this.bytes = [];
    this.index = 0;
  }

  start(read) {
    if (!this.chip.awake() || this.clock.nanos < this.chip.quietUntil) {
      return false;
    }

    this.reading = read;
    this.bytes = [];
    this.index = 0;
    this.given = read && this.chip.ready ? this.chip.frames[0].bytes : null;
    return true;
  }

  write(value) {
    this.bytes.push(value);
    return true;
  }

  read() {
    const at = this.index++;
    return at === 0 ? (this.given === null ? 0x5a : 0x5b) : this.given?.[at - 1] ?? 0x00;
  }

  stop() {
    if (this.reading && this.given !== null) {
      if (this.index - 1 < this.given.length) {
        this.chip.report(`loses ${this.given.length - this.index + 1} bytes of a frame that was not read whole`);
      }

      this.chip.taken();
    } else if (!this.reading && this.bytes.length > 0) {
      this.chip.receive(this.bytes);
    }

    this.reading = false;
    this.bytes = [];
  }
}

const reversed = (value) => [...Array(8).keys()].reduce((result, bit) => result | (((value >> bit) & 1) << (7 - bit)), 0);

export class Pn532OnSpi {
  constructor(clock, report, option) {
    this.clock = clock;
    this.report = report;
    this.chip = new Chip(clock, report, option);
    this.bytes = [];
    this.warned = false;
  }

  // One byte each way while its SS is low, both least significant bit first.
  transfer(value, mode, hertz) {
    if (!this.warned && (mode !== 0 || hertz > 5e6)) {
      this.report(`PN532 mode ${mode} at ${hertz} Hz: it takes mode 0 at 5 MHz at most`);
      this.warned = true;
    }

    const byte = reversed(value);
    const at = this.bytes.length;
    this.bytes.push(byte);
    if (at === 0) {
      this.up = this.chip.awake();
      return 0x00;
    }

    if (!this.up) {
      return 0x00;
    }

    const kind = this.bytes[0] & 3;
    return kind === 2 ? reversed(this.chip.ready ? 0x51 : 0x50)
      : kind === 3 && this.chip.ready ? reversed(this.chip.frames[0].bytes[at - 1] ?? 0x00) : 0x00;
  }

  deselect() {
    if (this.bytes.length === 0) {
      this.chip.awake(); // a low SS alone wakes it
    } else if (this.up && (this.bytes[0] & 3) === 1) {
      this.chip.receive(this.bytes.slice(1));
    } else if (this.up && (this.bytes[0] & 3) === 3 && this.chip.ready) {
      this.chip.taken();
    }

    this.bytes = [];
  }
}
