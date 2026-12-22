// An HC-12 433 MHz radio module on a UART, with its SET pin on a pin of the chip, and a second HC-12 in the air that sends
// back what it hears (--serial <uart>=hc12@<set pin>[c<its channel>][none]), as HC Tech's "HC-12 Wireless RF UART
// Communication Module V2.4 User Manual" (2016-12-02) describes it:
//
//   - from the factory: 9600 baud 8N1, channel 001 (433.4 MHz, 400 kHz a channel), FU3, power 8 (20 dBm)
//   - SET low: command mode, at the speed the module has, the commands taken 40 ms after it fell ("need to wait for the
//     40ms to send AT command"); SET high (let go: the module's 10 kOhm pull-up): the settings changed take effect, the
//     transparent mode 80 ms after it rose, and command mode again only 200 ms after that ("at least wait for 200mS
//     before entering the AT command mode again")
//   - a command is the bytes that come with no pause of more than 3 byte times, with no line end (a CR LF after it is
//     taken too): AT, AT+Bxxxx, AT+Cxxx, AT+FUx, AT+Px, AT+Ry (B, C, F, P), AT+RX, AT+Udps, AT+V, AT+SLEEP, AT+DEFAULT,
//     each answered as the manual's examples are, with CR LF; anything else ERROR
//   - FU4 sets the speed to 1200, FU2 takes one above 4800 down to 4800; AT+SLEEP puts it to sleep once out of command
//     mode (no bytes either way) until it is in command mode again
//   - in transparent mode what the chip sends goes into the air, a packet at each line end or pause of 20 ms; the other
//     module, on channel 1 in FU3 at 9600 baud unless the option gives its channel (c21), hears a packet sent on its
//     channel in its mode at its speed, and sends it back 20 ms later (none: no other module)
//
// The chip's UART must be at the module's speed: a byte at another speed is said once and lost. What it prints:
//
//     UART1 HC-12 AT+C001: OK+C001              each command and its answer
//     UART1 HC-12 channel 1 (433.400 MHz), FU3, 9600 baud, 20 dBm    the settings, when they take effect
//     UART1 HC-12 sent "ChipSharp 1\n"          a packet into the air
//     UART1 HC-12 heard "ChipSharp 1\n"         the other module's packet, given to the chip
//     UART1 HC-12 nobody heard it: the other module is on channel 1, FU3, 9600 baud
//
// and once each: "a command 12 ms after SET fell: the manual asks for 40 ms", "command mode 120 ms after SET rose: the
// manual asks for 200 ms", "the UART at 19200 baud, the module at 9600: bytes lost". The model is written from the manual
// by the same hand as the driver: it shows that the program and the driver work together, not that the manual was read
// right. Only real modules show that.

const MS = 1e6;
const BAUDS = [1200, 2400, 4800, 9600, 19200, 38400, 57600, 115200];
const POWERS = [-1, 2, 5, 8, 11, 14, 17, 20];

export const HC12_OPTION = /^(\d{1,2})(?:c(\d{1,3}))?(none)?$/;

// What follows '@' for an hc12 (serial-devices.mjs's parse hook): { option } when it is a pin (0 to 29), maybe the other
// module's channel (1 to 127) and maybe none; { error } otherwise.
export function parseHc12(text) {
  const match = HC12_OPTION.exec(text ?? '');
  if (match === null || Number(match[1]) > 29 || Number(match[2] ?? 1) < 1 || Number(match[2] ?? 1) > 127) {
    return { error: 'an hc12 takes its SET pin after \'@\' (0 to 29), maybe c and the other module\'s channel (1 to 127), ' +
      'and maybe none for no other module: 1=hc12@6, 1=hc12@6c3, 1=hc12@6none' };
  }

  return { option: text };
}

function quoted(bytes) {
  return `"${bytes.map((b) => (b === 10 ? '\\n' : b === 13 ? '\\r' : b >= 32 && b < 127 ? String.fromCharCode(b)
    : `\\x${b.toString(16).padStart(2, '0')}`)).join('')}"`;
}

export class Hc12 {
  constructor(wire, clock, report, option, pins) {
    const match = HC12_OPTION.exec(option ?? '');
    this.wire = wire;
    this.clock = clock;
    this.report = (text) => report(`HC-12 ${text}`);
    this.set = Number(match[1]);
    this.partner = match[3] === undefined ? { channel: Number(match[2] ?? 1), fu: 3, baud: 9600 } : null;
    this.pins = pins;
    this.settings = { baud: 9600, channel: 1, fu: 3, power: 8 };
    this.next = { ...this.settings };   // what command mode has set, from SET's rise on
    this.sleepNext = false;
    this.asleep = false;
    this.command = false;               // in command mode
    this.commandFrom = 0;               // when the commands are taken
    this.transparentFrom = 0;           // when what comes is sent into the air
    this.again = -Infinity;             // when command mode may come again
    this.bytes = [];
    this.packet = [];
    this.said = new Set();
    this.alarm = clock.createAlarm(() => this.pause());
    this.printedSettings = null;
    if (pins === null) {
      this.report('no SET pin in this simulator: transparent mode only');
    } else {
      pins.watch(this.set, (low) => this.setPin(low));
    }

    if (pins !== null && pins.low(this.set)) {
      // SET low at power-up: command mode at 9600 8N1 (the second way)
      this.command = true;
      this.commandFrom = 0;
    }
  }

  once(text) {
    if (!this.said.has(text)) {
      this.said.add(text);
      this.report(text);
    }
  }

  setPin(low) {
    const now = this.clock.nanos;
    if (low && !this.command) {
      if (now < this.again) {
        this.once(`command mode ${((now - this.again + 200 * MS) / MS).toFixed(0)} ms after SET rose: the manual asks ` +
          'for 200 ms');
      }

      this.command = true;
      this.commandFrom = now + 40 * MS;
      this.next = { ...this.settings };
      this.sleepNext = false;
      this.asleep = false;               // command mode wakes it
      this.bytes = [];
    } else if (!low && this.command) {
      this.command = false;
      this.settings = { ...this.next };
      this.asleep = this.sleepNext;
      this.transparentFrom = now + 80 * MS;
      this.again = now + 200 * MS;       // reset, and command mode only 200 ms later
      this.bytes = [];
      this.printSettings();
    }
  }

  printSettings() {
    const { channel, fu, baud, power } = this.settings;
    const text = `channel ${channel} (${(433.4 + 0.4 * (channel - 1)).toFixed(3)} MHz), FU${fu}, ${baud} baud, ` +
      `${POWERS[power - 1]} dBm${this.asleep ? ', asleep' : ''}`;
    if (text !== this.printedSettings) {
      this.report(text);
      this.printedSettings = text;
    }
  }

  receive(value) {
    const now = this.clock.nanos;
    if (this.wire.uart.baudRate !== this.settings.baud && !(this.command && this.commandFrom === 0 && this.wire.uart.baudRate === 9600)) {
      this.once(`the UART at ${this.wire.uart.baudRate} baud, the module at ${this.settings.baud}: bytes lost`);
      return;
    }

    if (this.command) {
      if (now < this.commandFrom) {
        this.once(`a command ${((now - this.commandFrom + 40 * MS) / MS).toFixed(0)} ms after SET fell: the manual asks ` +
          'for 40 ms');
        return;
      }

      this.bytes.push(value);
      this.alarm.schedule(3 * this.byteTime());
      return;
    }

    if (this.asleep) {
      this.once('asleep: what the chip sends is lost');
      return;
    }

    if (now < this.transparentFrom) {
      this.once(`a byte ${((now - this.transparentFrom + 80 * MS) / MS).toFixed(0)} ms after SET rose: the manual asks ` +
        'for 80 ms');
    }

    this.packet.push(value);
    if (value === 10) {
      this.alarm.cancel();
      this.send();
    } else {
      this.alarm.schedule(20 * MS);
    }
  }

  byteTime() {
    return 10 * 1e9 / (this.wire.uart.baudRate || 9600);
  }

  // A pause: the end of a command in command mode, of a packet in transparent mode.
  pause() {
    if (this.command) {
      this.carry();
    } else if (this.packet.length > 0) {
      this.send();
    }
  }

  carry() {
    let text = String.fromCharCode(...this.bytes);
    this.bytes = [];
    text = text.replace(/\r?\n$|\r$/, '');
    const answer = this.answer(text);
    this.report(`${text}: ${answer.replace(/\r\n/g, ' ').trim()}`);
    this.wire.send([...Buffer.from(answer, 'latin1')], 2 * MS);
  }

  answer(text) {
    let m;
    if (text === 'AT') {
      return 'OK\r\n';
    }

    if ((m = /^AT\+B(\d+)$/.exec(text)) && BAUDS.includes(Number(m[1]))) {
      this.next.baud = this.next.fu === 4 ? 1200 : this.next.fu === 2 ? Math.min(4800, Number(m[1])) : Number(m[1]);
      return `OK+B${m[1]}\r\n`;
    }

    if ((m = /^AT\+C(\d{3})$/.exec(text)) && Number(m[1]) >= 1 && Number(m[1]) <= 127) {
      this.next.channel = Number(m[1]);
      return `OK+C${m[1]}\r\n`;
    }

    if ((m = /^AT\+FU([1-4])$/.exec(text))) {
      this.next.fu = Number(m[1]);
      if (this.next.fu === 4) {
        this.next.baud = 1200;
      } else if (this.next.fu === 2 && this.next.baud > 4800) {
        this.next.baud = 4800;
      }

      return `OK+FU${m[1]}\r\n`;
    }

    if ((m = /^AT\+P([1-8])$/.exec(text))) {
      this.next.power = Number(m[1]);
      return `OK+P${m[1]}\r\n`;
    }

    const { baud, channel, fu, power } = this.next;
    const rp = `OK+RP:${POWERS[power - 1] >= 0 ? '+' : ''}${POWERS[power - 1]}dBm`;
    const replies = {
      'AT+RB': `OK+B${baud}\r\n`,
      'AT+RC': `OK+RC${String(channel).padStart(3, '0')}\r\n`,
      'AT+RF': `OK+FU${fu}\r\n`,
      'AT+RP': `${rp}\r\n`,
      'AT+RX': `OK+FU${fu}\r\nOK+B${baud}\r\nOK+C${String(channel).padStart(3, '0')}\r\n${rp}\r\n`,
      'AT+V': 'www.hc01.com  HC-12_V2.4\r\n',
    };
    if (text in replies) {
      return replies[text];
    }

    if ((m = /^AT\+U([5-8])([NOE])([123])$/.exec(text))) {
      return `OK+U${m[1]}${m[2]}${m[3]}\r\n`;
    }

    if (text === 'AT+SLEEP') {
      this.sleepNext = true;
      return 'OK+SLEEP\r\n';
    }

    if (text === 'AT+DEFAULT') {
      this.next = { baud: 9600, channel: 1, fu: 3, power: 8 };
      return 'OK+DEFAULT\r\n';
    }

    return 'ERROR\r\n';
  }

  // A packet into the air; the other module hears it on its channel, in its mode, at its speed, and sends it back.
  send() {
    const bytes = this.packet;
    this.packet = [];
    this.report(`sent ${quoted(bytes)}`);
    const { channel, fu, baud } = this.settings;
    const partner = this.partner;
    if (partner === null) {
      return;
    }

    if (partner.channel !== channel || partner.fu !== fu || partner.baud !== baud) {
      this.report(`nobody heard it: the other module is on channel ${partner.channel}, FU${partner.fu}, ` +
        `${partner.baud} baud`);
      return;
    }

    // the other module sends it back 20 ms later, and this one gives it to the chip as it comes
    this.clock.createAlarm(() => {
      if (this.asleep || this.command) {
        return;
      }

      this.report(`heard ${quoted(bytes)}`);
      this.wire.send(bytes);
    }).schedule(20 * MS);
  }
}
