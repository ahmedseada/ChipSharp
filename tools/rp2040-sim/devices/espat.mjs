// An ESP-AT Wi-Fi modem on a UART (--serial 1=espat; the Uno's --serial 0=espat): an ESP8266 or ESP32 with Espressif's
// AT firmware, whose links are real sockets of the PC (espat-sockets.mjs), so a simulated program talks to a server
// that runs on it. From Espressif's documents:
//
//   - the ESP-AT user guide, releases 2.2.0.0 for the ESP8266 and 3.3.0.0 and later: "TCP/IP AT Commands", "Wi-Fi AT
//     Commands", "AT Command Set" (the messages; a line of at most 256 bytes; the escapes), its FAQ ("any serial port
//     input is considered a command input"; "busy p..." while a command runs)
//     https://docs.espressif.com/projects/esp-at/en/release-v2.2.0.0_esp8266/AT_Command_Set/index.html
//   - the ESP8266 Non-OS AT Instruction Set, version 3.0.5, for AT 1.7, whose +CIPRECVDATA has its two signs the other way
//     round than the document says (as the WiFiEspAT library's source notes)
//
// What it takes: AT, ATE0, ATE1, AT+CWMODE, AT+CWJAP, AT+CWQAP, AT+CIFSR, AT+CIPMUX, AT+CIPDINFO, AT+CIPRECVTYPE or
// AT+CIPRECVMODE, AT+CIPRECVDATA, AT+CIPRECVLEN?, AT+CIPDOMAIN, AT+CIPSTART (TCP, UDP), AT+CIPSEND, AT+CIPCLOSE,
// AT+CIPSERVER, AT+CIPSTATE? or AT+CIPSTATUS, AT+CIPSTO, AT+RST, AT+GMR; anything else is ERROR. Any network can be
// joined with any password, but for the network "none" (+CWJAP:3) and the password "wrong" (+CWJAP:2).
//
//     --serial 1=espat                       ESP-AT 2.2 (an ESP8266's): AT+CIPRECVMODE
//     --serial 1=espat@3.3                   ESP-AT 3.3 and later: AT+CIPRECVTYPE, no AT+CIPSTATUS
//     --serial 1=espat@1.7                   the ESP8266's AT 1.7: UDP not kept but sent on at once, CLOSED at once
//     --serial 1=espat@1.6                   an older one, which keeps nothing: no networking for EspAt
//     --serial 1=espat@example.com=127.0.0.1:8080
//                                            the name example.com, and its port 80 (any port) at 127.0.0.1:8080; without
//                                            a port, the port the program asks for. A name nobody gave is ERROR
//     --serial 1=espat@silent                a modem that never answers
//     --serial 1=espat@restart=1500          it starts again at 1500 ms: its connections, its network and its settings gone
//     --serial 1=espat@any                   other addresses than 127.0.0.1 too, and names the PC knows
//
// Several go together with commas: 1=espat@3.3,example.com=127.0.0.1:8080,time.test=127.0.0.1:12300.
//
// It connects, and sends datagrams, to 127.0.0.1 alone unless the option any is given, and its server (AT+CIPSERVER)
// listens on 127.0.0.1 whatever is given, on the program's port. A program reaches a server on the PC as 127.0.0.1, or
// by a name given here: that gets an address of its own (203.0.113.1 and up, which RFC 5737 keeps for documents).
//
// A command is answered a millisecond after its line; joining takes half a second; connecting, sending and names what
// they take on the PC. While a connection is open or a command waits for the PC, the simulated clock does not run
// ahead of the PC's, so that a program's timeout is as long as on a board.
//
// It prints what its network does:
//
//     UART1 ESP-AT joins lab
//     UART1 ESP-AT link 4: connected to 127.0.0.1:8080
//     UART1 ESP-AT link 4: not connected to 127.0.0.1:81 (ECONNREFUSED)
//     UART1 ESP-AT listens on 127.0.0.1:8080
//     UART1 ESP-AT link 0: a client from 127.0.0.1:50123
//     UART1 ESP-AT link 3: UDP on port 5353
//     UART1 ESP-AT link 3: UDP on port 49765, which is taken: the PC's 61234
//     UART1 ESP-AT link 4: ended by the other side, 1234 bytes received
//     UART1 ESP-AT starts again

import { MessageChannel, receiveMessageOnPort, Worker } from 'node:worker_threads';

const FIRMWARE = ['1.6', '1.7', '2.2', '3.3'];
const HERE = '127.0.0.1';
const MS = 1e6;
const LINKS = 5;
const MOST_LINE = 256;
const MOST_SEND = 2048;
const ROOM = 5760; // what a link keeps: a connection's other side waits when it is full, a datagram is lost
const OLD_ROOM = 2920; // and in AT 1.7

// The options of an --serial value, e.g. "3.3,example.com=127.0.0.1:8080"; { error } when one is not valid.
export function parseEspAt(text) {
  const option = { firmware: '2.2', silent: false, any: false, restart: null, names: [] };
  for (const part of text === undefined ? [] : text.split(',')) {
    const name = /^([a-z0-9.-]+)=(\d{1,3}(?:\.\d{1,3}){3})(?::(\d+))?$/i.exec(part);
    const restart = /^restart=(\d+)$/.exec(part);
    if (FIRMWARE.includes(part)) {
      option.firmware = part;
    } else if (part === 'silent' || part === 'any') {
      option[part] = true;
    } else if (restart !== null) {
      option.restart = Number(restart[1]);
    } else if (name !== null && name[2].split('.').every((n) => Number(n) < 256) && Number(name[3] ?? 1) > 0 && Number(name[3] ?? 1) < 65536) {
      option.names.push({ name: name[1].toLowerCase(), address: name[2], port: name[3] === undefined ? null : Number(name[3]) });
    } else {
      return { error: `espat takes a firmware (${FIRMWARE.join(', ')}), silent, any, restart=<milliseconds> and names ` +
        `(example.com=127.0.0.1:8080), with commas between them, not '${part}'.` };
    }
  }

  const other = option.names.find(({ address }) => address !== HERE);
  return other !== undefined && !option.any
    ? { error: `espat reaches ${HERE} alone, the PC itself, unless the option any is given: not ${other.address}.` } : { option };
}

export const ESPAT_USAGE = [...FIRMWARE, 'silent', 'any', 'restart=<ms>', '<name>=<address>[:<port>]'];

// The parts of a command after its "=": numbers and strings as text, the strings' quotes and backslashes taken off.
function parts(text) {
  const found = [''];
  let quoted = false;
  for (let i = 0; i < text.length; i++) {
    if (text[i] === '\\' && i + 1 < text.length) {
      found[found.length - 1] += text[++i];
    } else if (text[i] === '"') {
      quoted = !quoted;
    } else if (text[i] === ',' && !quoted) {
      found.push('');
    } else {
      found[found.length - 1] += text[i];
    }
  }

  return found;
}

const isPort = (text) => /^\d{1,5}$/.test(text ?? '') && Number(text) > 0 && Number(text) < 65536;
const isAddress = (text) => /^\d{1,3}(\.\d{1,3}){3}$/.test(text) && text.split('.').every((n) => Number(n) < 256);

// What the modem does for each command, by what stands after "AT" or "AT+", with "=" or "?" when the command has it.
const COMMANDS = new Map(Object.entries({
  '': (m) => m.ok(),
  E0: (m) => { m.echo = false; m.ok(); },
  E1: (m) => { m.echo = true; m.ok(); },
  RST: (m) => { m.ok(); m.restart(); },
  GMR: (m) => m.ok(`AT version:${m.option.firmware}.0.0 (the simulator's)\r\n`),
  'CWMODE=': (m, [mode]) => (/^[0-3]$/.test(mode) ? m.ok() : m.error()),
  'CIPSTO=': (m, [seconds]) => (Number(seconds) <= 7200 ? m.ok() : m.error()),
  CWQAP: (m) => { m.say(m.joined ? 'WIFI DISCONNECT\r\n' : ''); m.joined = false; m.ok(); },
  'CWJAP=': (m, [network, password]) => m.join(network, password),
  CIFSR: (m) => m.ok(`+CIFSR:STAIP,"${m.joined ? '192.168.4.77' : '0.0.0.0'}"\r\n+CIFSR:STAMAC,"de:ad:be:ef:00:01"\r\n`),
  'CIPMUX=': (m, [mode]) => {
    if (m.links.some((link) => link !== null)) {
      m.error('link is builded\r\n');
    } else {
      m.several = mode === '1';
      m.ok();
    }
  },
  'CIPDINFO=': (m, [mode]) => { m.informs = mode === '1'; m.ok(); },
  'CIPRECVMODE=': (m, [mode]) => (m.option.firmware === '1.7' || m.option.firmware === '2.2' ? m.keep(mode === '1') : m.error()),
  'CIPRECVTYPE=': (m, [link, mode]) => (m.option.firmware === '3.3' && link === '5' ? m.keep(mode === '1') : m.error()),
  'CIPRECVLEN?': (m) => m.ok(`+CIPRECVLEN:${m.links.map((link) => link?.bytes ?? (m.old ? '' : -1)).join(',')}\r\n`),
  'CIPRECVDATA=': (m, [link, count]) => m.fetch(Number(link), Number(count)),
  'CIPDOMAIN=': (m, [host]) => m.resolve(host, (address) => (address === null ? m.error(m.old ? 'DNS Fail\r\n' : '')
    : m.ok(m.old ? `+CIPDOMAIN:${address}\r\n` : `+CIPDOMAIN:"${address}"\r\n`))),
  'CIPSTART=': (m, args) => m.start(args),
  'CIPSEND=': (m, args) => m.prompt(args),
  'CIPCLOSE=': (m, [link]) => m.close(Number(link)),
  'CIPSERVER=': (m, [mode, port]) => m.serve(mode === '1', port),
  'CIPSTATE?': (m) => (m.old ? m.error() : m.ok(m.state('+CIPSTATE:'))),
  CIPSTATUS: (m) => (m.option.firmware === '3.3' ? m.error() : m.ok(`STATUS:3\r\n${m.state('+CIPSTATUS:')}`)),
}));

export class EspAtModem {
  constructor(wire, clock, report, option) {
    this.wire = wire;
    this.clock = clock;
    this.report = (text) => report(`ESP-AT ${text}`);
    this.option = option;
    this.old = option.firmware[0] === '1';
    this.line = [];
    this.alarm = clock.createAlarm(() => this.poll());
    this.answer = clock.createAlarm(() => this.now());
    this.now = null; // what the alarm of the command that runs does
    this.running = false;
    this.connections = 0;
    this.sockets = null;
    this.polling = false;
    this.names = new Map(option.names.map((entry, i) => [entry.name, { ...entry, own: `203.0.113.${i + 1}` }]));
    this.routes = new Map(); // where a datagram's answer comes from, as the program knows it
    this.fresh();
    if (option.restart !== null) {
      clock.createAlarm(() => this.restart()).schedule(option.restart * MS);
    }
  }

  // The settings after power-up.
  fresh() {
    this.echo = true;
    this.joined = false;
    this.several = false;
    this.informs = false;
    this.keeps = false;
    this.port = 0;
    this.links = Array.from({ length: LINKS }, () => null);
    this.sending = null;
  }

  restart() {
    this.report('starts again');
    this.links.forEach((link) => link !== null && this.post({ do: 'close', conn: link.conn }));
    if (this.port !== 0) {
      this.post({ do: 'unlisten' });
    }

    this.answer.cancel();
    this.running = false;
    this.line = [];
    this.fresh();
    this.say('\r\n ets Jan  8 2013,rst cause:2, boot mode:(3,6)\r\n\r\nready\r\n');
  }

  say(text) {
    if (!this.option.silent) {
      this.wire.send(typeof text === 'string' ? Buffer.from(text, 'latin1') : text);
    }
  }

  ok(text = '') {
    this.running = false;
    this.say(`${text}\r\nOK\r\n`);
  }

  error(text = '') {
    this.running = false;
    this.say(`${text}\r\nERROR\r\n`);
  }

  // The command that runs goes on after a time.
  after(milliseconds, action) {
    this.running = true;
    this.now = action;
    this.answer.schedule(milliseconds * MS);
  }

  // ---- What the program sends --------------------------------------------------------------------------------------

  receive(value) {
    if (this.sending !== null) {
      // the bytes after the prompt
      this.sending.data.push(value);
      if (this.sending.data.length === this.sending.count) {
        const { link, data, address, port } = this.sending;
        this.sending = null;
        this.running = true;
        this.say(`\r\nRecv ${data.length} bytes\r\n`);
        this.send(link, Buffer.from(data), address, port);
      }

      return;
    }

    this.line.push(value);
    const end = this.line.length;
    if (end < 2 || this.line[end - 2] !== 0x0d || this.line[end - 1] !== 0x0a) {
      return;
    }

    const line = Buffer.from(this.line.slice(0, -2)).toString('utf8');
    this.line = [];
    if (line === '') {
      return;
    }

    if (this.running) {
      this.say('busy p...\r\n');
      return;
    }

    if (this.echo) {
      this.say(`${line}\r\r\n`);
    }

    this.after(1, () => {
      if (end > MOST_LINE) {
        this.error();
      } else {
        this.command(line);
      }
    });
  }

  command(line) {
    // AT, ATE0, or AT+NAME, AT+NAME? and AT+NAME=<parts>: anything else is no command
    const match = /^AT(?:(E[01])|\+([A-Z]+)(=|\?|$)(.*))?$/s.exec(line);
    const action = match === null ? undefined : COMMANDS.get(match[1] ?? (match[2] === undefined ? '' : match[2] + match[3]));
    if (action === undefined) {
      this.error();
    } else {
      action(this, parts(match[4] ?? ''));
    }
  }

  join(network, password) {
    const reason = network === 'none' ? 3 : password === 'wrong' ? 2 : 0;
    this.after(300, () => {
      if (reason !== 0) {
        this.say(`+CWJAP:${reason}\r\n`);
        this.running = false;
        this.say(this.old ? '\r\nFAIL\r\n' : '\r\nERROR\r\n');
        return;
      }

      this.report(`joins ${network}`);
      this.joined = true;
      this.say('WIFI CONNECTED\r\n');
      this.after(200, () => this.ok('WIFI GOT IP\r\n'));
    });
  }

  keep(on) {
    this.keeps = on;
    this.ok();
  }

  state(word) {
    return this.links.map((link, i) => (link === null || !link.open ? ''
      : `${word}${i},"${link.udp ? 'UDP' : 'TCP'}","${link.address}",${link.port},${link.local},${link.client ? 1 : 0}\r\n`)).join('');
  }

  // A link's data, at most count bytes: of several datagrams together, as the firmware keeps no boundary between them.
  fetch(number, count) {
    const link = this.links[number] ?? null;
    if (!this.keeps || link === null || link.bytes === 0 || !(count > 0) || (this.old && count > MOST_SEND)) {
      this.error();
      return;
    }

    const { address, port } = link.kept[0];
    const taken = [];
    let left = count;
    while (left > 0 && link.kept.length > 0) {
      const first = link.kept[0];
      const piece = first.data.subarray(0, left);
      taken.push(piece);
      left -= piece.length;
      first.data = first.data.subarray(piece.length);
      if (first.data.length === 0) {
        link.kept.shift();
      }
    }

    const data = Buffer.concat(taken);
    link.bytes -= data.length;
    this.say(this.old ? `+CIPRECVDATA,${data.length}:`
      : `+CIPRECVDATA:${data.length},${this.informs ? `"${address}",${port},` : ''}`);
    this.say(data);
    this.ok();
    link.told = false;
    this.tell(number);
    this.settle(number);
  }

  // A name's address: one of the options', or the PC's with the option any; a dotted one is itself.
  resolve(host, then) {
    const own = this.names.get(host.toLowerCase());
    if (!this.joined) {
      then(null);
    } else if (own !== undefined || isAddress(host)) {
      then(own?.own ?? host);
    } else if (this.option.any) {
      this.running = true;
      this.names.asked = then;
      this.post({ do: 'resolve', name: host });
    } else {
      then(null);
    }
  }

  // Where an address the program knows is: a name's own address stands for what the option says.
  place(address, port) {
    const own = [...this.names.values()].find((entry) => entry.own === address);
    return own === undefined ? { address, port } : { address: own.address, port: own.port ?? port };
  }

  start([number, type, host, port, local]) {
    const id = Number(number);
    if (!this.joined || !this.several || !(id >= 0 && id < LINKS) || (type !== 'TCP' && type !== 'UDP') || !isPort(port)) {
      this.error();
      return;
    }

    if (this.links[id] !== null && !this.over(id)) {
      this.error('ALREADY CONNECTED\r\n');
      return;
    }

    this.resolve(host, (address) => {
      if (address === null) {
        this.error(this.old ? 'DNS Fail\r\n' : '');
        return;
      }

      const udp = type === 'UDP';
      const conn = ++this.connections;
      this.running = true;
      this.links[id] = {
        conn, udp, address, port: Number(port), local: Number(local ?? 0) || 49152 + (conn % 16384), client: false, open: false, kept: [],
        held: [], bytes: 0, total: 0, told: false, ended: false,
      };
      const there = this.place(address, Number(port));
      this.links[id].there = `${there.address}:${there.port}`;
      if (udp) {
        this.post({ do: 'udp', conn, port: this.links[id].local, open: there.address !== HERE && there.address !== '0.0.0.0' });
      } else {
        this.post({ do: 'connect', conn, address: there.address, port: there.port });
      }
    });
  }

  prompt([number, count, host, port]) {
    const link = this.links[Number(number)] ?? null;
    if (link === null || !link.open || !(Number(count) > 0 && Number(count) <= MOST_SEND) || (host !== undefined && !isPort(port))) {
      this.error('link is not valid\r\n');
      return;
    }

    this.sending = { link: Number(number), count: Number(count), data: [], address: host, port: Number(port) };
    this.ok(); // the prompt has no line end; 1.x has a space after it
    this.say(this.old ? '> ' : '\r\n>');
  }

  send(number, data, address, port) {
    const link = this.links[number];
    if (link === null) {
      this.running = false;
      this.say('\r\nSEND FAIL\r\n');
    } else if (link.udp) {
      const there = this.place(address ?? link.address, port || link.port);
      this.routes.set(`${there.address}:${there.port}`, { address: address ?? link.address, port: port || link.port });
      this.post({ do: 'send', conn: link.conn, data, address: there.address, port: there.port });
    } else {
      this.post({ do: 'send', conn: link.conn, data });
    }
  }

  close(number) {
    if (number === LINKS) {
      this.links.forEach((link, i) => link !== null && this.shut(i));
      if (this.several) {
        this.ok();
      } else {
        this.error();
      }
    } else if ((this.links[number] ?? null) === null || !this.links[number].open) {
      this.error('link is not valid\r\n');
    } else {
      this.shut(number);
      this.ok();
    }
  }

  shut(number) {
    this.post({ do: 'close', conn: this.links[number].conn });
    this.links[number] = null;
    this.say(`${number},CLOSED\r\n`);
  }

  serve(on, port) {
    if (!on) {
      if (this.port !== 0) {
        this.post({ do: 'unlisten' });
      }

      this.port = 0;
      this.ok();
    } else if (!this.several || this.port !== 0 || !isPort(port ?? '333')) {
      this.error();
    } else {
      this.running = true;
      this.port = Number(port ?? 333);
      this.post({ do: 'listen', port: this.port });
    }
  }

  // ---- What the network says ----------------------------------------------------------------------------------------

  // A link whose connection has ended, its last bytes not read: 1.x gives it again all the same, and they are lost.
  over(number) {
    return this.old && this.links[number].ended && !this.links[number].open;
  }

  // Data for a link: kept, and told of once until it is read; or sent on at once.
  arrive(number, data, address, port) {
    const link = this.links[number];
    link.total += data.length;
    if (!this.keeps || (link.udp && this.old)) {
      this.say(`\r\n+IPD,${number},${data.length}${this.informs ? `,"${address}",${port}` : ''}:`);
      this.say(data);
      return;
    }

    if (link.udp && link.bytes + data.length > ROOM) {
      this.report(`link ${number}: a datagram of ${data.length} bytes is lost, the modem is full`);
      return;
    }

    link.held.push({ data, address, port });
    this.tell(number);
  }

  // Moves what came into the room there is, and tells of it unless it has, and nothing was read since.
  tell(number) {
    const link = this.links[number];
    const room = this.old ? OLD_ROOM : ROOM;
    while (link.held.length > 0 && link.bytes < room) {
      const { data, address, port } = link.held[0];
      const piece = data.subarray(0, room - link.bytes);
      link.kept.push({ data: piece, address, port });
      link.bytes += piece.length;
      link.held[0].data = data.subarray(piece.length);
      if (link.held[0].data.length === 0) {
        link.held.shift();
      }
    }

    if (link.bytes > 0 && !link.told) {
      link.told = true;
      this.say(`\r\n+IPD,${number},${link.bytes}\r\n`);
    }
  }

  // A link after a read, or after the other side ended it: CLOSED once every byte was read (since 2.x), or at once (1.x,
  // which has the bytes still); and more from the PC once those it gave are read.
  settle(number) {
    const link = this.links[number];
    if (link.ended && (this.old || link.bytes === 0)) {
      if (link.open) {
        link.open = false;
        this.report(`link ${number}: ended by the other side, ${link.total} bytes received`);
        this.say(`${number},CLOSED\r\n`);
      }

      if (link.bytes === 0) {
        this.links[number] = null;
      }
    } else if (!link.udp && link.bytes === 0) {
      this.post({ do: 'more', conn: link.conn });
    }
  }

  // A message from the sockets' thread.
  take(message) {
    if ('listening' in message) {
      if (message.ok) {
        this.report(`listens on ${HERE}:${message.listening}`);
        this.ok();
      } else {
        this.report(`cannot listen on ${HERE}:${message.listening} (${message.why})`);
        this.port = 0;
        this.error();
      }

      return;
    }

    if ('resolved' in message) {
      this.names.asked(message.address);
      return;
    }

    if ('client' in message) {
      // the server's client: the lowest link that is free (1.x gives one again whose bytes were not read)
      const free = this.links.findIndex((link, i) => link === null || this.over(i));
      if (free < 0) {
        this.post({ do: 'close', conn: message.client });
        this.say(`Have ${LINKS} Connections\r\n`);
        return;
      }

      this.links[free] = {
        conn: message.client, udp: false, address: message.address, port: message.port, local: this.port, client: true, open: true,
        kept: [], held: [], bytes: 0, total: 0, told: false, ended: false,
      };
      this.report(`link ${free}: a client from ${message.address}:${message.port}`);
      this.say(`${free},CONNECT\r\n`);
      return;
    }

    const conn = message.conn ?? message.connected ?? message.failed ?? message.sent ?? message.ended;
    const number = this.links.findIndex((link) => link?.conn === conn);
    const link = number < 0 ? null : this.links[number];
    if ('sent' in message) {
      this.running = false;
      this.say(message.ok && link !== null ? '\r\nSEND OK\r\n' : '\r\nSEND FAIL\r\n');
    } else if (link === null) {
      return; // closed meanwhile
    } else if ('connected' in message) {
      link.open = true;
      this.report(!link.udp ? `link ${number}: connected to ${link.there}`
        : `link ${number}: UDP on port ${link.local}${message.port === link.local ? '' : `, which is taken: the PC's ${message.port}`}`);
      this.ok(`${number},CONNECT\r\n`);
    } else if ('failed' in message) {
      this.report(link.udp ? `link ${number}: no UDP on port ${link.local} (${message.why})`
        : `link ${number}: not connected to ${link.there} (${message.why})`);
      this.links[number] = null;
      this.error(this.old ? `${number},CLOSED\r\n` : '');
    } else if ('ended' in message) {
      link.ended = true;
      this.settle(number);
    } else {
      const from = this.routes.get(`${message.address}:${message.port}`) ?? message;
      this.arrive(number, Buffer.from(message.data), link.udp ? from.address : link.address, link.udp ? from.port : link.port);
    }
  }

  // ---- The sockets' thread --------------------------------------------------------------------------------------------

  post(message) {
    if (this.sockets === null) {
      const { port1, port2 } = new MessageChannel();
      this.signal = new Int32Array(new SharedArrayBuffer(4));
      this.sockets = port1;
      const worker = new Worker(new URL('./espat-sockets.mjs', import.meta.url), {
        workerData: { port: port2, signal: this.signal, any: this.option.any }, transferList: [port2],
      });
      worker.unref(); // the run ends when the program's does, whatever is still open
    }

    this.sockets.postMessage(message);
    if (!this.polling) {
      this.polling = true;
      this.simulated = this.clock.nanos;
      this.real = performance.now();
      this.alarm.schedule(MS);
    }
  }

  // Each simulated millisecond while something is open or a command waits for the PC: what came of the sockets, and the
  // simulated clock held back to the PC's (a simulator slower than the PC's clock is not made up for later).
  poll() {
    const seen = Atomics.load(this.signal, 0);
    for (let message = receiveMessageOnPort(this.sockets); message !== undefined; message = receiveMessageOnPort(this.sockets)) {
      this.take(message.message);
    }

    this.polling = this.port !== 0 || this.running || this.links.some((link) => link !== null);
    if (!this.polling) {
      return;
    }

    const ahead = (this.clock.nanos - this.simulated) / MS - (performance.now() - this.real);
    if (ahead > 0) {
      Atomics.wait(this.signal, 0, seen, ahead); // less, when the thread has something
    } else if (ahead < -50) {
      this.simulated = this.clock.nanos;
      this.real = performance.now();
    }

    this.alarm.schedule(MS);
  }
}
