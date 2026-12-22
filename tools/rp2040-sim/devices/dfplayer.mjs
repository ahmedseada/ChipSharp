// A DFPlayer Mini on a UART (--serial 1=dfplayer), as Flyron's "FN-M16P Embedded MP3 Audio Module Datasheet" V1.0
// describes it:
//
//   - every message is ten bytes: 7E, FF, 06, a command, whether an answer is wanted, a 16-bit parameter (high byte
//     first), a 16-bit checksum that makes FF to the parameter add up to 0, EF (3.1, 3.2)
//   - it answers 41 to a command that asked for an answer (3.5.3), 40 with a number when something is wrong (3.5.4), and
//     a question with the same number and the value (3.7)
//   - after power-up it reads its card, then says what it can play from (3F, 3.5.1); commands before that are ignored
//     (it says 40 1: busy) and disturb it: here each one starts the reading over
//   - a track's end is 3D and its number (3.5.2)
//
// What the datasheet leaves open is a choice made here: it answers 15 ms after a message; a file that is not there is 41
// first, then 40 6 (or 40 5 above the last of the top folder) 40 ms later. Its card has five tracks of 300 ms in its top
// folder, the same five in the folder MP3, three in 01 and none in the others; two folders in all.
//
//     --serial 1=dfplayer          on for long: it says nothing until it is asked
//     --serial 1=dfplayer@boot     its power comes with the board's: ready 900 ms later
//     --serial 1=dfplayer@nocard   without a card
//     --serial 1=dfplayer@silent   a board whose chip never answers
//
// It prints each message it takes and what it plays:
//
//     UART1 DFPlayer ready, sources 2
//     UART1 DFPlayer command 6, 15 (answer wanted)
//     UART1 DFPlayer plays track 1 (folder MP3)
//     UART1 DFPlayer track 1 ended
//     UART1 DFPlayer a message with a wrong checksum: 7e ff 06 06 01 00 0f fe e0 ef

export const DFPLAYER_OPTIONS = ['boot', 'nocard', 'silent'];

const MS = 1e6;
const ANSWER = 15 * MS;
const TRACK = 300 * MS;
const TRACKS = 5;
const ERRORS = { busy: 1, asleep: 2, cut: 3, checksum: 4, range: 5, missing: 6, insertion: 7 };

export class DfPlayer {
  constructor(wire, clock, report, option) {
    this.wire = wire;
    this.clock = clock;
    this.report = (text) => report(`DFPlayer ${text}`);
    this.silent = option === 'silent';
    this.sources = option === 'nocard' ? 0 : 2;
    this.bytes = [];
    this.volume = 30;
    this.equalizer = 0;
    this.playing = 0; // 0 stopped, 1 playing, 2 paused
    this.asleep = false;
    this.track = 1;
    this.repeat = false;
    this.left = 0;
    this.ends = clock.createAlarm(() => this.ended());
    this.booted = clock.createAlarm(() => this.started());
    this.ready = option !== 'boot';
    if (!this.ready) {
      this.booted.schedule(900 * MS);
    }
  }

  started() {
    this.ready = true;
    this.asleep = false;
    this.report(`ready, sources ${this.sources}`);
    this.say(0x3f, this.sources, 0);
  }

  say(command, value, after = ANSWER) {
    if (this.silent) {
      return;
    }

    const body = [0xff, 6, command, 0, (value >> 8) & 0xff, value & 0xff];
    const check = -body.reduce((sum, byte) => sum + byte, 0) & 0xffff;
    this.wire.send([0x7e, ...body, check >> 8, check & 0xff, 0xef], after);
  }

  receive(value) {
    if (this.bytes.length === 0 && value !== 0x7e) {
      this.report(`a stray byte ${value.toString(16).padStart(2, '0')}`);
      return;
    }

    this.bytes.push(value);
    if (this.bytes.length === 10) {
      const bytes = this.bytes;
      this.bytes = [];
      this.message(bytes);
    }
  }

  message(bytes) {
    const shown = bytes.map((byte) => byte.toString(16).padStart(2, '0')).join(' ');
    if (bytes[1] !== 0xff || bytes[2] !== 6 || bytes[9] !== 0xef) {
      this.report(`not a message: ${shown}`);
      this.say(0x40, ERRORS.cut);
      return;
    }

    if ((bytes.slice(1, 7).reduce((sum, byte) => sum + byte, 0) + (bytes[7] << 8) + bytes[8]) % 65536 !== 0) {
      this.report(`a message with a wrong checksum: ${shown}`);
      this.say(0x40, ERRORS.checksum);
      return;
    }

    const command = bytes[3];
    const value = (bytes[5] << 8) | bytes[6];
    this.report(`command ${command}, ${value}${bytes[4] === 1 ? ' (answer wanted)' : ''}`);
    if (!this.ready) {
      this.report('is still starting, and starts over');
      this.booted.schedule(900 * MS);
      this.say(0x40, ERRORS.busy);
      return;
    }

    if (command >= 0x3f) {
      this.question(command, value);
      return;
    }

    if (this.asleep && command !== 0x09 && command !== 0x0c) {
      this.say(0x40, ERRORS.asleep);
      return;
    }

    if (command === 0x13 && this.playing !== 1) {
      this.say(0x40, ERRORS.insertion);
      return;
    }

    if (bytes[4] === 1) {
      this.say(0x41, 0);
    }

    this.command(command, value);
  }

  command(command, value) {
    switch (command) {
      case 0x01:
        this.play((this.track % TRACKS) + 1, 'the top folder');
        break;
      case 0x02:
        this.play(((this.track + TRACKS - 2) % TRACKS) + 1, 'the top folder');
        break;
      case 0x03:
      case 0x08:
        this.repeat = command === 0x08;
        this.play(value, 'the top folder', value > TRACKS ? ERRORS.range : 0);
        break;
      case 0x06:
        this.volume = Math.min(value, 30);
        break;
      case 0x07:
        this.equalizer = value;
        break;
      case 0x09:
        this.asleep = false;
        this.stop();
        break;
      case 0x0a:
        this.stop();
        this.asleep = true;
        this.say(0x40, 0x0a);
        break;
      case 0x0c:
        this.stop();
        this.ready = false;
        this.booted.schedule(900 * MS);
        break;
      case 0x0d:
        if (this.playing === 2) {
          this.playing = 1;
          this.from = this.clock.nanos;
          this.ends.schedule(this.left);
        }

        break;
      case 0x0e:
        if (this.playing === 1) {
          this.playing = 2;
          this.ends.cancel();
          this.left -= this.clock.nanos - this.from;
        }

        break;
      case 0x0f:
        this.play(value & 0xff, `folder ${value >> 8}`, value >> 8 === 1 && (value & 0xff) <= 3 ? 0 : ERRORS.missing);
        break;
      case 0x12:
        this.play(value, 'folder MP3', value > TRACKS ? ERRORS.missing : 0);
        break;
      case 0x14:
        this.play(value & 0xfff, `folder ${value >> 12}`, value >> 12 === 1 && (value & 0xfff) <= 3 ? 0 : ERRORS.missing);
        break;
      case 0x13:
        this.report(`announces track ${value} (folder ADVERT)`);
        break;
      case 0x15:
        this.report('ends the announcement');
        break;
      case 0x16:
        this.stop();
        break;
      case 0x19:
        this.repeat = value === 0;
        break;
      default:
        this.report(`command ${command} is not modelled`);
        break;
    }
  }

  question(command, value) {
    const status = this.asleep ? 0x1000 : 0x200 | this.playing;
    const files = value === 1 ? 3 : 0;
    const answers = { 0x3f: this.sources, 0x42: status, 0x43: this.volume, 0x44: this.equalizer, 0x47: 0, 0x48: TRACKS,
      0x4b: 0, 0x4c: this.track, 0x4e: files, 0x4f: 2 };
    if (command === 0x4e && files === 0) {
      this.say(0x40, ERRORS.missing); // an empty folder (3.7.3)
    } else if (answers[command] !== undefined) {
      this.say(command, answers[command]);
    }
  }

  play(track, where, error = 0) {
    if (error !== 0 || this.sources === 0 || track === 0) {
      this.say(0x40, error || ERRORS.missing, ANSWER + 40 * MS);
      return;
    }

    this.track = track;
    this.playing = 1;
    this.from = this.clock.nanos;
    this.left = TRACK;
    this.report(`plays track ${track} (${where}) at volume ${this.volume}`);
    this.ends.schedule(TRACK);
  }

  stop() {
    this.playing = 0;
    this.ends.cancel();
  }

  ended() {
    this.report(`track ${this.track} ended`);
    if (this.repeat) {
      this.play(this.track, 'again');
      return;
    }

    this.playing = 0;
    this.say(0x3d, this.track, 0);
  }
}
