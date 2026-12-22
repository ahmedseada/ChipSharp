// Two air sensors on a UART (--serial 1=pms5003, 1=mhz19), each as its maker's manual describes it:
//
//   pms5003   Plantower's PMS5003 (V2.3, 2016-06-01): 9600 baud; by itself a frame of 32 bytes (42 4D, the length 28, 13 words,
//             the sum) every 800 ms, from 1 s after it wakes on; 0xE4 sleeps (0) and wakes (1), 0xE1 1 sends by itself. The
//             fan needs 30 s: until then the numbers are a tenth of what they are after (a choice made here). After:
//             standard 12, 25, 31, in the air 11, 23, 30 ug/m3 for PM1, PM2.5, PM10, and 1980, 612, 98, 11, 3, 1 grains.
//                pms5003@settled   running for long: its numbers are right from the start
//                pms5003@asleep    asleep, as a program before left it
//                pms5003@noise     settled; a bit of every second frame changes on its way, and stray bytes, a false start among
//                                  them, come between the frames
//                pms5003@silent    it sends nothing
//   mhz19     Winsen's MH-Z19B (Version 1.2): 9600 baud; nine bytes each way with their checksum. 0x86 gets the CO2 20 ms later:
//             410 ppm in the 3 minutes after its power came on (a choice), then the manual's example, 544 ppm. 0x79 and 0x87 get
//             nothing back, as the manual has it.
//                mhz19@settled     on for long: 544 ppm from the start
//                mhz19@noise       settled; every second answer has a wrong checksum, and stray bytes come before each
//                mhz19@silent      it answers nothing
//
//     UART1 PMS5003 sleeps
//     UART1 MH-Z19 self-calibration off
//     UART1 MH-Z19 a request with a wrong checksum: ff 01 86 00 00 00 00 00 78

export const PMS5003_OPTIONS = ['settled', 'asleep', 'noise', 'silent'];
export const MHZ19_OPTIONS = ['settled', 'noise', 'silent'];

const MS = 1e6;
const hex = (bytes) => bytes.map((byte) => byte.toString(16).padStart(2, '0')).join(' ');

export class Pms5003 {
  constructor(wire, clock, report, option) {
    this.wire = wire;
    this.clock = clock;
    this.report = (text) => report(`PMS5003 ${text}`);
    this.option = option;
    this.bytes = [];
    this.frames = 0;
    this.awakeSince = option === 'settled' || option === 'noise' ? -60e9 : 0;
    this.alarm = clock.createAlarm(() => this.frame());
    if (option !== 'asleep' && option !== 'silent') {
      this.alarm.schedule(option === null ? 1000 * MS : 300 * MS);
    }
  }

  frame() {
    const settled = this.clock.nanos - this.awakeSince >= 30e9;
    const words = [12, 25, 31, 11, 23, 30, 1980, 612, 98, 11, 3, 1, 0x9700].map((word, i) => (settled || i === 12 ? word : Math.floor(word / 10)));
    const bytes = [0x42, 0x4d, 0x00, 28, ...words.flatMap((word) => [word >> 8, word & 0xff])];
    const sum = bytes.reduce((total, byte) => total + byte, 0);
    bytes.push(sum >> 8, sum & 0xff);
    this.frames++;
    if (this.option === 'noise') {
      this.wire.send([0x00, 0x42, 0x42, 0x4d, 0x07]); // a start of a frame that is none
      if (this.frames % 2 === 0) {
        bytes[13] ^= 0x04;
      }
    }

    this.wire.send(bytes);
    this.alarm.schedule(800 * MS);
  }

  receive(value) {
    this.bytes.push(value);
    if ((this.bytes.length === 1 && value !== 0x42) || (this.bytes.length === 2 && value !== 0x4d)) {
      this.bytes = [];
    } else if (this.bytes.length === 7) {
      const bytes = this.bytes;
      this.bytes = [];
      const sum = bytes.slice(0, 5).reduce((total, byte) => total + byte, 0);
      if (sum !== ((bytes[5] << 8) | bytes[6])) {
        this.report(`a command with a wrong sum: ${hex(bytes)}`);
      } else if (bytes[2] === 0xe4 && this.option !== 'silent') {
        const awake = this.awakeSince !== null && this.option !== 'asleep';
        if (bytes[4] === 0) {
          this.report('sleeps');
          this.awakeSince = null;
          this.alarm.cancel();
        } else if (!awake) {
          this.report('wakes');
          this.option = null;
          this.awakeSince = this.clock.nanos;
          this.alarm.schedule(1000 * MS);
        }
      }
    }
  }
}

export class MhZ19 {
  constructor(wire, clock, report, option) {
    this.wire = wire;
    this.clock = clock;
    this.report = (text) => report(`MH-Z19 ${text}`);
    this.option = option;
    this.bytes = [];
    this.answers = 0;
  }

  receive(value) {
    this.bytes.push(value);
    if (this.bytes[0] !== 0xff) {
      this.bytes = []; // the console's text, on a board with one serial port
      return;
    }

    if (this.bytes.length < 9) {
      return;
    }

    const bytes = this.bytes;
    this.bytes = [];
    if ((bytes.slice(1).reduce((sum, byte) => sum + byte, 0) & 0xff) !== 0) {
      this.report(`a request with a wrong checksum: ${hex(bytes)}`);
    } else if (bytes[2] === 0x79) {
      this.report(`self-calibration ${bytes[3] === 0xa0 ? 'on' : 'off'}`);
    } else if (bytes[2] === 0x87) {
      this.report('sets its zero: what it measures now is 400 ppm');
    } else if (bytes[2] !== 0x86) {
      this.report(`command ${bytes[2].toString(16)} is not modelled`);
    } else if (this.option !== 'silent') {
      const ppm = this.option === null && this.clock.nanos < 180e9 ? 410 : 544;
      const body = [0x86, ppm >> 8, ppm & 0xff, 0x00, 0x00, 0x00, 0x00];
      const check = -body.reduce((sum, byte) => sum + byte, 0) & 0xff;
      this.answers++;
      const noise = this.option === 'noise';
      this.wire.send([...(noise ? [0x12, 0xff, 0xff] : [0xff]), ...body, check ^ (noise && this.answers % 2 === 0 ? 0x01 : 0)], 20 * MS);
    }
  }
}
