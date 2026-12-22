// A simulated WIZnet W5500 Ethernet chip on an SPI bus, on a small network whose other end is this PC: the sockets of the
// program under test are real sockets of Node's (pc-sockets.mjs), so it talks to servers and clients that run on the PC.
//
//     --spi <bus>=w5500@<cs>[,<reset>][=<word>[@<ms>ms],...]
//
// The network, the same numbers as in Espressif's QEMU: the chip is 10.0.2.15, its router and the PC are 10.0.2.2, the
// name server is 10.0.2.3. What the program sends to 10.0.2.2 goes to 127.0.0.1 on the PC, on the same port, TCP and UDP;
// a caller of the program comes from 10.0.2.2. A port the program listens on, and each of its UDP sockets once it has
// talked to the PC, gets a free port of 127.0.0.1, which is printed. Nothing else of the PC or its network can be reached,
// nor reaches the program. DHCP (10.0.2.2) and DNS (10.0.2.3) are the model's own, below: pc.test is 10.0.2.2, www.pc.test
// an alias of it, and no other name exists. The words, separated by commas:
//
//     80:8080              port 80 of the program is port 8080 of the PC, not a free one (UDP too)
//     lease:20             an address is lent for 20 seconds, not an hour
//     nodhcp, dhcp         the DHCP server is silent, or answers (it does unless a word says otherwise)
//     taken                another device has 10.0.2.15: the server offers 10.0.2.16 after a DHCPDECLINE
//     unplug, plug         the cable out and in (in at the start)
//     restart              the chip loses its supply for a moment: all its registers as after power-up
//     any                  the person who runs it asks for more: any address is reached as it is, from the PC's own network,
//                          and what the program listens on is open to it (Windows' firewall may ask)
//
// nodhcp, dhcp, unplug, plug and restart may have a time: unplug@2000ms.
//
// The chip is written from WIZnet's W5500 datasheet 1.1.0 and its application notes on TCP and UDP (2.2: the SPI frame; 4.1
// and 4.2: the registers, the commands and the states), by the same hand as ChipSharp's driver: a run shows that the two
// agree, not that either is what the chip does. Where the datasheet is silent the model says nothing about the chip: how
// long a command takes, what a socket does with a caller while none listens (here he is turned away), when a SEND's end is
// said (here when the PC's stack has the bytes), and whether it goes on when the other end's window is shut.
//
// What the datasheet forbids is printed as "W5500 misuse: ...", once each: a SEND before the last has ended, a command in a
// state that has none, memory written that is not free or read that is not filled, a read-only or a reserved register, a
// clock above 33.3 MHz (5.5.4), a mode other than 0 and 3.
//
// Time: the program's milliseconds are the simulator's, the PC's servers live in real ones. While a socket is open the
// model does not let the simulated time run ahead of the real time: it waits, inside an SPI transfer, for what the PC has to
// say. A simulator slower than the chip only makes the PC look fast.

import { PcSockets } from './pc-sockets.mjs';

const CHIP = ip('10.0.2.15'), PC = ip('10.0.2.2'), NAMES = ip('10.0.2.3'), MASK = ip('255.255.255.0');
const BROADCAST = 0xffffffff;
const HOSTS = { 'pc.test': { address: PC }, 'www.pc.test': { alias: 'pc.test' } };

const COMMON_SIZE = 0x3a, SOCKET_SIZE = 0x30, BUFFER = 2048;
const SHAR = 0x09, SIPR = 0x0f, SUBR = 0x05, GAR = 0x01, RTR = 0x19, RCR = 0x1b, PHYCFGR = 0x2e, VERSIONR = 0x39;
const OPEN = 0x01, LISTEN = 0x02, CONNECT = 0x04, DISCON = 0x08, CLOSE = 0x10, SEND = 0x20, RECV = 0x40;
const CON = 0x01, DISCONNECTED = 0x02, RECEIVED = 0x04, TIMEOUT = 0x08, SENDOK = 0x10;
const S = { closed: 0x00, init: 0x13, listen: 0x14, synSent: 0x15, synReceived: 0x16, established: 0x17, finWait: 0x18,
  closeWait: 0x1c, lastAck: 0x1d, udp: 0x22 };
const COMMAND_NANOS = 2000; // until a command is carried out: a guess, the datasheet has no number

function ip(text) {
  return text.split('.').reduce((value, part) => value * 256 + Number(part), 0);
}

function dotted(address) {
  return [24, 16, 8, 0].map((shift) => (address >>> shift) & 0xff).join('.');
}

function mac(bytes) {
  return [...bytes].map((byte) => byte.toString(16).padStart(2, '0')).join(':');
}

// The option's words: { maps, lease, taken, any, events: [{ at (ns), what }] }; null when one is not valid.
export function parseW5500(text) {
  const settings = { maps: new Map(), lease: 3600, taken: false, any: false, events: [] };
  for (const word of text === null || text === undefined || text === '' ? [] : text.split(',')) {
    const timed = /^(nodhcp|dhcp|unplug|plug|restart)(?:@(\d+(?:\.\d+)?)ms)?$/.exec(word);
    const map = /^(\d+):(\d+)$/.exec(word);
    const lease = /^lease:(\d+)$/.exec(word);
    if (timed !== null) {
      settings.events.push({ what: timed[1], at: timed[2] === undefined ? 0 : Number(timed[2]) * 1e6 });
    } else if (map !== null && [map[1], map[2]].every((port) => Number(port) >= 1 && Number(port) <= 65535)) {
      settings.maps.set(Number(map[1]), Number(map[2]));
    } else if (lease !== null && Number(lease[1]) >= 1 && Number(lease[1]) <= 0xffffffff) {
      settings.lease = Number(lease[1]);
    } else if (word === 'taken' || word === 'any') {
      settings[word] = true;
    } else {
      return null;
    }
  }

  return settings;
}

// One of the chip's eight sockets: its registers, its memory, and the PC's socket behind it (id).
class Socket {
  constructor(number) {
    this.number = number;
    this.powerOn();
  }

  powerOn() {
    this.registers = new Uint8Array(SOCKET_SIZE);
    this.registers.fill(0xff, 0x06, 0x0c); // Sn_DHAR
    this.registers[0x16] = 0x80; // Sn_TTL
    this.registers[0x1e] = this.registers[0x1f] = 2; // Sn_RXBUF_SIZE, Sn_TXBUF_SIZE
    this.registers[0x2c] = 0xff; // Sn_IMR
    this.registers[0x2d] = 0x40; // Sn_FRAG
    this.tx = new Uint8Array(BUFFER);
    this.rx = new Uint8Array(BUFFER);
    this.command = 0; // what Sn_CR shows
    this.interrupts = 0;
    this.status = S.closed;
    this.clear();
  }

  clear() {
    Object.assign(this, { sent: 0, written: 0, acknowledged: 0, filled: 0, read: 0, taken: 0 }); // the pointers, 16 bits
    Object.assign(this, { sending: false, id: null, waiting: [], ended: false, epoch: (this.epoch ?? 0) + 1 });
  }

  word(at) {
    return (this.registers[at] << 8) | this.registers[at + 1];
  }

  get port() {
    return this.word(0x04);
  }

  get peer() {
    return ((this.word(0x0c) << 16) | this.word(0x0e)) >>> 0;
  }

  get peerPort() {
    return this.word(0x10);
  }

  setPeer(address, port) {
    this.registers.set([24, 16, 8, 0].map((shift) => (address >>> shift) & 0xff), 0x0c);
    this.registers.set([port >> 8, port & 0xff], 0x10);
  }

  get size() {
    return (this.filled - this.taken) & 0xffff; // Sn_RX_RSR
  }

  get room() {
    return BUFFER - ((this.written - this.acknowledged) & 0xffff); // Sn_TX_FSR
  }

  put(bytes) {
    for (const byte of bytes) {
      this.rx[this.filled % BUFFER] = byte;
      this.filled = (this.filled + 1) & 0xffff;
    }

    this.interrupts |= RECEIVED;
  }

  // the bytes between what was sent and what was written
  outgoing() {
    const bytes = Buffer.alloc((this.written - this.sent) & 0xffff);
    for (let i = 0; i < bytes.length; i++) {
      bytes[i] = this.tx[(this.sent + i) % BUFFER];
    }

    return bytes;
  }
}

export class W5500 {
  constructor(settings, pins, clock, report, sim) {
    Object.assign(this, { settings, pins, clock, sim, log: (text) => report(`W5500 ${text}`) });
    this.sockets = Array.from({ length: 8 }, (_, number) => new Socket(number));
    this.common = new Uint8Array(COMMON_SIZE);
    this.link = true;
    this.dhcp = true;
    this.offer = CHIP;
    this.said = new Set();
    this.pc = null; // the PC's sockets, once the program needs one
    this.ids = 0;
    this.servers = new Map(); // the program's TCP ports: port -> { id }
    this.udp = new Map(); // and its UDP ports that talked to the PC: port -> { id, bound, before }
    this.owners = new Map(); // the PC's socket -> the chip's
    this.callers = new Map(); // a caller nobody has taken yet
    this.lead = null; // where simulated and real time were last the same
    this.powerOn();
    this.deselect();
    for (const { what, at } of settings.events) {
      if (at === 0) {
        this.happen(what);
      } else {
        clock.createAlarm(() => {
          this.log(`event: ${what}`);
          this.happen(what);
        }).schedule(at);
      }
    }
  }

  // ---- the chip's supply, its cable and its reset ---------------------------------------------------------------------

  powerOn() {
    for (const socket of this.sockets) {
      this.release(socket);
      socket.powerOn();
    }

    this.common.fill(0);
    this.common.set([0x07, 0xd0, 0x08, 0x28], RTR); // RTR, RCR, PTIMER
    this.common.fill(0xff, 0x26, 0x28); // PMRU
    this.common[VERSIONR] = 4;
    this.shown = '';
  }

  happen(what) {
    switch (what) {
      case 'unplug': this.link = false; break;
      case 'plug': this.link = true; break;
      case 'nodhcp': this.dhcp = false; break;
      case 'dhcp': this.dhcp = true; break;
      default: this.powerOn(); break;
    }
  }

  misuse(what) {
    if (!this.said.has(what)) {
      this.said.add(what);
      this.log(`misuse: ${what}`);
    }
  }

  number(at) {
    return ((this.common[at] << 24) | (this.common[at + 1] << 16) | (this.common[at + 2] << 8) | this.common[at + 3]) >>> 0;
  }

  get address() {
    return this.number(SIPR);
  }

  // ---- SPI: a 16-bit address, a control byte, the data, until chip select rises (2.2, 2.3) ------------------------------

  transfer(value, mode, hertz) {
    if (this.pins.reset !== null && !this.sim.pins.level(this.pins.reset)) {
      return 0; // held in reset
    }

    if (this.at === 0) {
      this.listenToPc();
      if (mode !== 0 && mode !== 3) {
        this.misuse(`SPI mode ${mode}`);
      }

      if (hertz > 33_400_000) {
        this.misuse(`an SPI clock of ${hertz} Hz: 33.3 MHz is the fastest that is guaranteed`);
      }
    }

    this.at++;
    if (this.at <= 2) {
      this.pointer = ((this.pointer << 8) | value) & 0xffff;
      return this.at;
    }

    if (this.at === 3) {
      this.control = value;
      if ((value & 3) !== 0) {
        this.misuse(`the fixed length mode ${value & 3}, with chip select wired`);
      }

      return 3;
    }

    const answer = this.access(this.control >> 3, this.pointer, (this.control & 4) !== 0, value);
    this.pointer = (this.pointer + 1) & 0xffff;
    return answer;
  }

  deselect() {
    if (this.at > 0 && this.at < 4) {
      this.misuse(`a frame of ${this.at} bytes`);
    }

    this.at = 0;
    this.pointer = 0;
    this.showAddress();
  }

  access(block, at, write, value) {
    if (block === 0) {
      return this.commonRegister(at, write, value);
    }

    const socket = this.sockets[block >> 2];
    switch (block & 3) {
      case 1: return this.socketRegister(socket, at, write, value);
      case 2: {
        if (!write) {
          return socket.tx[at % BUFFER];
        }

        if (((at - socket.written) & 0xffff) >= socket.room) {
          this.misuse(`socket ${socket.number}: transmit memory written that is not free`);
        }

        socket.tx[at % BUFFER] = value;
        return 0;
      }
      case 3: {
        if (write || ((at - socket.taken) & 0xffff) >= socket.size) {
          this.misuse(`socket ${socket.number}: receive memory ${write ? 'written' : 'read past what has come'}`);
        }

        return socket.rx[at % BUFFER];
      }
      default:
        this.misuse(`the reserved block ${block}`);
        return 0;
    }
  }

  commonRegister(at, write, value) {
    if (at >= COMMON_SIZE) {
      this.misuse(`the common register ${at}`);
      return 0;
    }

    if (!write) {
      return at === PHYCFGR ? 0xb8 | (this.link ? 7 : 0) : this.common[at];
    }

    if (at === 0 && (value & 0x80) !== 0) {
      this.powerOn();
      this.log('reset');
    } else if (at === VERSIONR || (at >= 0x28 && at < 0x2e)) {
      this.misuse(`the read-only common register ${at} written`);
    } else {
      this.common[at] = value;
    }

    return 0;
  }

  // the chip's addresses, a line when they have changed (a frame at a time, so that no half of one is shown)
  showAddress() {
    const hardware = this.common.subarray(SHAR, SHAR + 6);
    const text = `${mac(hardware)} is ${dotted(this.address)}, mask ${dotted(this.number(SUBR))}, router ${dotted(this.number(GAR))}`;
    if (text !== this.shown) {
      if (hardware.some((byte) => byte !== 0)) {
        this.log(text);
      }

      this.shown = text;
    }
  }

  socketRegister(socket, at, write, value) {
    if (at >= SOCKET_SIZE) {
      this.misuse(`the socket register ${at}`);
      return 0;
    }

    const halves = { 0x20: socket.room, 0x22: socket.sent, 0x24: socket.written, 0x26: socket.size, 0x28: socket.read, 0x2a: socket.filled };
    if (!write) {
      const half = halves[at & ~1];
      return at === 1 ? socket.command : at === 2 ? socket.interrupts : at === 3 ? socket.status
        : half !== undefined ? (at & 1 ? half & 0xff : half >> 8) : socket.registers[at];
    }

    const merge = (old) => (at & 1 ? (old & 0xff00) | value : (old & 0xff) | (value << 8));
    if (at === 1) {
      if (socket.command !== 0) {
        this.misuse(`socket ${socket.number}: a command before the last was taken`);
      }

      socket.command = value;
      const alarm = this.clock.createAlarm(() => {
        socket.command = 0;
        this.execute(socket, value);
      });
      alarm.schedule(COMMAND_NANOS);
    } else if (at === 2) {
      socket.interrupts &= ~value;
    } else if (at === 0x24 || at === 0x25) {
      if (socket.sending) {
        this.misuse(`socket ${socket.number}: Sn_TX_WR written while it sends`);
      }

      socket.written = merge(socket.written);
    } else if (at === 0x28 || at === 0x29) {
      socket.read = merge(socket.read);
    } else if (at === 3 || (at >= 0x20 && at < 0x2c)) {
      this.misuse(`socket ${socket.number}: the read-only register ${at} written`);
    } else {
      if ((at === 0 || at === 4 || at === 5) && socket.status !== S.closed) {
        this.misuse(`socket ${socket.number}: its mode or port written while it is open`);
      }

      if (at >= 0x0c && at < 0x12 && socket.sending) {
        this.misuse(`socket ${socket.number}: its destination written while it sends`);
      }

      socket.registers[at] = value;
    }

    return 0;
  }

  // ---- the commands (4.2, Sn_CR) ---------------------------------------------------------------------------------------

  execute(socket, command) {
    const wrong = () => this.misuse(`socket ${socket.number}: command ${command} in state ${socket.status}`);
    const connected = socket.status === S.established || socket.status === S.closeWait;
    switch (command) {
      case OPEN: {
        if (socket.status !== S.closed) {
          wrong();
        }

        this.release(socket);
        const protocol = socket.registers[0] & 0x0f;
        socket.status = protocol === 1 ? S.init : protocol === 2 ? S.udp : S.closed;
        break;
      }
      case LISTEN:
        if (socket.status !== S.init) {
          wrong();
          break;
        }

        socket.status = S.listen;
        this.serve(socket.port);
        break;
      case CONNECT:
        if (socket.status !== S.init) {
          wrong();
          break;
        }

        this.connect(socket);
        break;
      case DISCON:
        if (!connected) {
          wrong();
          break;
        }

        if (socket.sending || socket.sent !== socket.written) {
          this.misuse(`socket ${socket.number}: DISCON with bytes that are not sent`);
        }

        socket.status = socket.status === S.closeWait ? S.lastAck : S.finWait;
        this.pc.end(socket.id);
        break;
      case CLOSE:
        this.release(socket);
        socket.status = S.closed;
        break;
      case SEND:
        if (socket.sending) {
          this.misuse(`socket ${socket.number}: SEND before the last has ended`);
        } else if (socket.status === S.udp) {
          this.sendDatagram(socket);
        } else if (connected) {
          const bytes = socket.outgoing();
          socket.sending = true;
          this.log(`socket ${socket.number} sends ${bytes.length} bytes`);
          this.pc.write(socket.id, bytes);
        } else {
          wrong();
        }

        break;
      case RECV:
        if (((socket.read - socket.taken) & 0xffff) > socket.size) {
          this.misuse(`socket ${socket.number}: RECV past what has come`);
        }

        socket.taken = socket.read;
        this.fill(socket);
        break;
      default:
        wrong();
        break;
    }
  }

  // ends what is behind a socket, at once
  release(socket) {
    if (socket.id !== null) {
      this.owners.delete(socket.id);
      this.pc.drop(socket.id);
    }

    socket.clear();
  }

  // after a time of the chip's, unless the socket has become another's
  later(socket, nanos, action) {
    const { epoch } = socket;
    this.clock.createAlarm(() => (socket.epoch === epoch ? action() : undefined)).schedule(nanos);
  }

  // Who answers for an address (ARP), or for the router's when it is outside the network: 'pc', 'names', 'outside' (with
  // the word any), or null for nobody.
  whoHas(address) {
    const inside = ((address ^ this.address) & this.number(SUBR)) === 0;
    if (!this.link || (!inside && this.number(GAR) !== PC)) {
      return null;
    }

    return address === PC ? 'pc' : address === NAMES ? 'names' : !inside ? (this.settings.any ? 'outside' : 'nobody')
      : this.settings.taken && address === CHIP && this.address !== CHIP ? 'another' : null;
  }

  // nobody answered: RCR + 1 requests, RTR apart (4.1, ARPTO); or, for TCP, segments sent again and again (TCPTO)
  get arpNanos() {
    return ((this.common[RTR] << 8) | this.common[RTR + 1]) * 1e5 * (this.common[RCR] + 1);
  }

  get tcpNanos() {
    let total = 0;
    for (let n = 0, time = (this.common[RTR] << 8) | this.common[RTR + 1]; n <= this.common[RCR]; n++) {
      total += time;
      time = time * 2 > 65535 ? time : time * 2;
    }

    return total * 1e5;
  }

  timeOut(socket, nanos, what) {
    this.later(socket, nanos, () => {
      this.log(`socket ${socket.number}: nobody answered for ${what}`);
      socket.interrupts |= TIMEOUT;
      socket.sending = false;
      if (socket.status !== S.udp) {
        this.release(socket);
        socket.status = S.closed;
      }
    });
  }

  // ---- TCP -------------------------------------------------------------------------------------------------------------

  // the PC's sockets, from the first time the program needs them
  reachPc() {
    this.pc ??= new PcSockets({ any: this.settings.any });
    return this.pc;
  }

  own(socket, id) {
    socket.id = id;
    this.owners.set(id, socket);
  }

  connect(socket) {
    const { peer, peerPort, number } = socket;
    const who = this.whoHas(peer);
    socket.status = S.synSent;
    this.log(`socket ${number} connects to ${dotted(peer)}:${peerPort} from port ${socket.port}`);
    if (who === 'pc' || who === 'outside') {
      this.own(socket, `connection${++this.ids}`);
      this.reachPc().connect(socket.id, who === 'pc' ? '127.0.0.1' : dotted(peer), peerPort);
    } else {
      this.timeOut(socket, who === null ? this.arpNanos : this.tcpNanos, dotted(peer));
    }
  }

  // a port of the program's: one of the PC's for as long as the simulation runs
  serve(port) {
    if (!this.servers.has(port)) {
      const id = `server${port}`;
      this.servers.set(port, { id });
      this.reachPc().listen(id, this.settings.maps.get(port) ?? 0);
    }
  }

  establish(socket) {
    // the pointers start again with the connection (4.2, Sn_TX_RD, Sn_TX_WR)
    Object.assign(socket, { sent: 0, written: 0, acknowledged: 0, filled: 0, read: 0, taken: 0 });
    socket.status = S.established;
    socket.interrupts |= CON;
  }

  // what waits for a socket goes into its memory, as far as there is room; the end comes after it
  fill(socket) {
    while (socket.waiting.length > 0 && socket.size < BUFFER && this.link) {
      const bytes = socket.waiting[0];
      const room = BUFFER - socket.size;
      socket.put(bytes.subarray(0, room));
      if (bytes.length > room) {
        socket.waiting[0] = bytes.subarray(room);
      } else {
        socket.waiting.shift();
        this.pc.more(socket.id);
      }
    }

    if (socket.ended && socket.waiting.length === 0 && socket.status === S.established) {
      socket.status = S.closeWait;
      socket.interrupts |= DISCONNECTED;
    }
  }

  // ---- what the PC's sockets say ---------------------------------------------------------------------------------------

  listenToPc() {
    if (this.pc === null) {
      return;
    }

    // the simulated time may not be ahead of the real one: what is ahead is waited for, or until a message comes
    const simulated = this.clock.nanos / 1e6;
    const real = performance.now();
    this.lead ??= { simulated, real };
    let ahead = simulated - this.lead.simulated - (real - this.lead.real);
    if (ahead < 0) {
      this.lead = { simulated, real };
      ahead = 0;
    }

    for (let message = this.pc.take(ahead > 1 ? ahead : 0); message !== null; message = this.pc.take()) {
      this.told(message);
    }
  }

  told({ id, kind, ...message }) {
    const socket = this.owners.get(id);
    if (id?.startsWith('server')) {
      this.toldOfServer(Number(id.slice(6)), kind, message);
    } else if (id?.startsWith('udp')) {
      this.toldOfUdp(Number(id.slice(3)), kind, message);
    } else if (socket !== undefined) {
      this.toldOf(socket, kind, message);
    }
  }

  toldOf(socket, kind, { bytes }) {
    const { number } = socket;
    switch (kind) {
      case 'connected':
        this.log(`socket ${number} connected`);
        this.establish(socket);
        break;
      case 'refused':
      case 'failed':
        this.log(`socket ${number} ${kind}`);
        this.owners.delete(socket.id);
        socket.clear();
        socket.status = S.closed;
        break;
      case 'written':
        socket.sent = socket.acknowledged = socket.written;
        socket.sending = false;
        socket.interrupts |= SENDOK;
        break;
      case 'data':
        this.log(`socket ${number} receives ${bytes.length} bytes`);
        socket.waiting.push(bytes);
        this.fill(socket);
        break;
      case 'ended':
        socket.ended = true;
        this.fill(socket);
        break;
      default:
        // over: both ends said so, or the other one broke it off
        this.log(`socket ${number} ${kind === 'reset' ? 'is broken off' : 'is closed'}`);
        this.owners.delete(socket.id);
        socket.id = null;
        socket.sending = false;
        if (kind === 'reset' || socket.status === S.finWait || socket.status === S.lastAck) {
          socket.status = S.closed;
          socket.interrupts |= DISCONNECTED;
        }

        break;
    }
  }

  toldOfServer(port, kind, { caller, address, port: from, why }) {
    if (kind === 'listening') {
      this.log(`port ${port} is ${this.settings.any ? 'port' : '127.0.0.1:'}${this.settings.any ? ' ' : ''}${from} on the PC`);
      return;
    }

    if (kind !== 'caller') {
      this.log(`port ${port}: the PC gives no port for it (${why})`);
      return;
    }

    const socket = this.link ? this.sockets.find((one) => one.status === S.listen && one.port === port) : undefined;
    if (socket === undefined) {
      this.log(`port ${port}: a caller turned away, nobody listens`);
      this.pc.drop(caller);
      return;
    }

    const seen = address === '127.0.0.1' ? PC : ip(address);
    this.own(socket, caller);
    socket.setPeer(seen, from);
    this.log(`socket ${socket.number} takes a caller on port ${port}: ${dotted(seen)}:${from}`);
    this.establish(socket);
  }

  toldOfUdp(port, kind, { bytes, address, port: from }) {
    const own = this.udp.get(port);
    if (kind === 'bound') {
      own.bound = true;
      this.log(`UDP port ${port} is 127.0.0.1:${from} on the PC`);
    } else {
      this.arrive(address === '127.0.0.1' ? PC : ip(address), from, port, bytes);
    }
  }

  // ---- UDP -------------------------------------------------------------------------------------------------------------

  // a datagram for the program: into the memory of the socket that has the port, with 8 bytes in front (its sender, its
  // length: WIZnet's application note on UDP, "Receiving process"), or lost when there is no room
  arrive(from, port, to, bytes) {
    const socket = this.link ? this.sockets.find((one) => one.status === S.udp && one.port === to) : undefined;
    if (socket === undefined || socket.size + 8 + bytes.length > BUFFER) {
      this.log(`UDP port ${to}: ${bytes.length} bytes from ${dotted(from)}:${port} lost, ${socket === undefined ? 'nobody has it' : 'no room'}`);
      return;
    }

    socket.put([from >>> 24, (from >>> 16) & 0xff, (from >>> 8) & 0xff, from & 0xff, port >> 8, port & 0xff, bytes.length >> 8, bytes.length & 0xff]);
    socket.put(bytes);
  }

  sendDatagram(socket) {
    const { peer, peerPort, port } = socket;
    const bytes = socket.outgoing();
    if (bytes.length === 0 || bytes.length > 1472) {
      this.misuse(`socket ${socket.number}: a datagram of ${bytes.length} bytes`);
    }

    socket.sending = true;
    const who = peer === BROADCAST ? (this.link ? 'everyone' : null) : this.whoHas(peer);
    if (who === null) {
      this.timeOut(socket, peer === BROADCAST ? 1e5 : this.arpNanos, dotted(peer));
      return;
    }

    // the wire's time at 100 Mbit/s, 0.08 us a byte, and a guess at the chip's
    this.later(socket, 2e4 + bytes.length * 200, () => {
      socket.sent = socket.acknowledged = socket.written;
      socket.sending = false;
      socket.interrupts |= SENDOK;
      if (peerPort === 67 && (who === 'everyone' || who === 'pc')) {
        this.askedForAddress(bytes, peer);
      } else if (peerPort === 53 && who === 'names') {
        this.askedForName(bytes, port);
      } else if (who === 'pc' || who === 'outside') {
        this.toPc(port, who === 'pc' ? '127.0.0.1' : dotted(peer), peerPort, bytes);
      }
    });
  }

  toPc(port, address, to, bytes) {
    if (!this.udp.has(port)) {
      this.udp.set(port, { bound: false });
      this.reachPc().openUdp(`udp${port}`);
    }

    this.log(`UDP port ${port} sends ${bytes.length} bytes to ${address}:${to} on the PC`);
    this.pc.send(`udp${port}`, address, to, bytes);
  }

  // ---- the router's DHCP server (RFC 2131, RFC 2132) and the name server (RFC 1035) --------------------------------------

  answer(from, port, to, bytes) {
    this.clock.createAlarm(() => this.arrive(from, port, to, bytes)).schedule(1e6);
  }

  askedForAddress(message, to) {
    if (message.length < 240 || message[0] !== 1 || message.readUInt32BE(236) !== 0x63825363) {
      this.log(`DHCP: ${message.length} bytes that are no message`);
      return;
    }

    const options = new Map();
    for (let at = 240; at < message.length && message[at] !== 255;) {
      if (message[at] === 0) {
        at++;
      } else {
        options.set(message[at], message.subarray(at + 2, at + 2 + message[at + 1]));
        at += 2 + message[at + 1];
      }
    }

    const kind = options.get(53)?.[0];
    const wanted = options.has(50) ? options.get(50).readUInt32BE(0) : message.readUInt32BE(12);
    const names = { 1: 'DISCOVER', 3: 'REQUEST', 4: 'DECLINE', 7: 'RELEASE' };
    this.log(`DHCP ${names[kind] ?? kind}${kind === 1 ? '' : ` ${dotted(wanted)}`} from ${mac(message.subarray(28, 34))}` +
      `${to === BROADCAST ? '' : `, to ${dotted(to)}`}${this.dhcp ? '' : ': no answer'}`);
    if (kind === 4) {
      this.offer = CHIP + 1;
    }

    if (!this.dhcp || (kind !== 1 && kind !== 3)) {
      return;
    }

    const good = kind === 1 || wanted === this.offer;
    const reply = Buffer.alloc(300);
    reply.set([2, 1, 6, 0]);
    message.copy(reply, 4, 4, 8);
    message.copy(reply, 10, 10, 16);
    reply.writeUInt32BE(good ? this.offer : 0, 16);
    message.copy(reply, 28, 28, 44);
    reply.writeUInt32BE(0x63825363, 236);
    const number = (value) => [24, 16, 8, 0].map((shift) => (value >>> shift) & 0xff);
    reply.set([53, 1, kind === 1 ? 2 : good ? 5 : 6, 54, 4, ...number(PC),
      ...(good ? [51, 4, ...number(this.settings.lease), 1, 4, ...number(MASK), 3, 4, ...number(PC), 6, 4, ...number(NAMES)] : []), 255], 240);
    this.log(`DHCP ${kind === 1 ? 'OFFER' : good ? 'ACK' : 'NAK'} ${good ? `${dotted(this.offer)} for ${this.settings.lease} s` : ''}`.trimEnd());
    this.answer(PC, 67, 68, reply);
  }

  askedForName(message, port) {
    const labels = [];
    let at = 12;
    while (message[at] > 0) {
      labels.push(message.toString('latin1', at + 1, at + 1 + message[at]));
      at += 1 + message[at];
    }

    const name = labels.join('.').toLowerCase();
    const end = at + 5;
    const records = [];
    let owner = name;
    for (; HOSTS[owner]?.alias !== undefined; owner = HOSTS[owner].alias) {
      const data = Buffer.concat([...HOSTS[owner].alias.split('.').map((label) => Buffer.from([label.length, ...Buffer.from(label)])), Buffer.from([0])]);
      records.push(Buffer.concat([Buffer.from([0xc0, 12, 0, 5, 0, 1, 0, 0, 0, 60, 0, data.length]), data]));
    }

    const found = HOSTS[owner]?.address;
    if (found !== undefined) {
      // the record's name: the question's, or the alias's data, which starts 12 bytes into the record before
      const pointer = records.length === 0 ? 12 : end + 12;
      records.push(Buffer.from([0xc0 | (pointer >> 8), pointer & 0xff, 0, 1, 0, 1, 0, 0, 0, 60, 0, 4, found >>> 24, (found >>> 16) & 0xff, (found >>> 8) & 0xff, found & 0xff]));
    }

    const reply = Buffer.concat([message.subarray(0, end), ...records]);
    reply.writeUInt16BE(found === undefined ? 0x8183 : 0x8180, 2);
    reply.writeUInt16BE(records.length, 6);
    this.log(`DNS ${name}: ${found === undefined ? 'no such name' : dotted(found)}`);
    this.answer(NAMES, 53, port, reply);
  }

  finish() {
    this.pc?.finish();
  }
}
