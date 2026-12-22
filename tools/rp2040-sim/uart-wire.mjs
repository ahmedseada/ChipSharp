// The serial line between two simulated chips, for two-chips.mjs (--uart and --lin): a wire with levels and times, which
// the chips' UARTs drive bit by bit and sample in the middle of each bit, as real ones do. So a break is a line that is
// low for longer than a character, whoever holds it low; two ends that send at once disturb each other; and a byte that
// something pulls at arrives changed. The chips' own simulators send and receive whole bytes, with no line.
//
// The UARTs' own sides, from their manuals, where rp2040js, rp2350js and avr8js leave them out:
//   the PL011 (RP2040 datasheet 4.2.6 and 4.2.8, RP2350 datasheet 12.1.6 and 12.1.8): 32 bytes each way, BUSY, TXFE and
//     TXFF as they are sent (uart-line.mjs), BRK holding TX low; the receive interrupt only at 16 bytes, or the receive
//     timeout once the line has brought nothing for 32 bits; a break as a 0 with BE and its interrupt at once
//   the ATmega328P's USART (DS40002061B 20.6, 20.7 and 20.11): a data register before the shift register, TXEN off gives
//     D1 back to its port; two bytes held on the way in, FE for a byte without its stop bit, and DOR: a third byte is lost
//     here once it has come, on the chip only when the next one's start bit follows it
// They are models by the reader who wrote the drivers they are used with, not measured on a chip.
//
// Lines printed, with the time the line's event happened:
//   line: break 176.6 us, mark 17.3 us: 513 bytes, 0 1 2 3 ... (at most 44.1 us apart)
//                               a frame, once the next break begins or nothing has come for 3 ms: its break and the mark
//                               after it as they were on the wire, its bytes in decimal (the first 12) as a UART at the
//                               sender's speed reads them, and the longest time from one start bit to the next; "3 bytes
//                               without a break" for bytes that came before any
//   A: ! its UART lost a byte   the receiver was full (the PL011's OE, the USART's DOR)

import { attachUartLine } from './uart-line.mjs';

const UARTDR = 0x00, UARTICR = 0x44;
const DR_BE = 1 << 10;
const RXIM = 1 << 4, RTIM = 1 << 6, BEIM = 1 << 9;
const LCR_BRK = 1, UARTLCR_H = 0x2c;
const FRAME_ENDS = 3e6; // ns without a byte

// What happens at which time, in order; run(until) as far as both chips have come.
class Timeline {
  constructor() {
    this.events = [];
    this.now = 0;
    this.order = 0;
  }

  at(time, run) {
    const event = { time: Math.max(time, this.now), order: this.order++, run };
    let low = 0;
    let high = this.events.length;
    while (low < high) {
      const middle = (low + high) >> 1;
      if (this.events[middle].time <= event.time) {
        low = middle + 1;
      } else {
        high = middle;
      }
    }

    this.events.splice(low, 0, event);
  }

  run(until) {
    while (this.events.length > 0 && this.events[0].time <= until) {
      const event = this.events.shift();
      this.now = event.time;
      event.run();
    }

    this.now = Math.max(this.now, until);
  }
}

// A wire: low while any of its drivers holds it low (LIN's one wire; with one driver, a plain line).
class Wire {
  constructor(timeline) {
    this.timeline = timeline;
    this.holding = new Set();
    this.listeners = [];
  }

  get high() {
    return this.holding.size === 0;
  }

  drive(driver, high) {
    const before = this.high;
    if (high) {
      this.holding.delete(driver);
    } else {
      this.holding.add(driver);
    }

    if (this.high !== before) {
      this.listeners.forEach((listener) => listener(this.high));
    }
  }

  // A character: its start bit, data (lowest bit first), parity and stop bits, from start on
  send(driver, value, start, bitNanos, { dataBits, parity }) {
    const bits = [0];
    let ones = 0;
    for (let bit = 0; bit < dataBits; bit++) {
      bits.push((value >> bit) & 1);
      ones += (value >> bit) & 1;
    }

    if (parity !== 'N') {
      bits.push(parity === 'E' ? ones & 1 : 1 - (ones & 1));
    }

    bits.push(1);
    bits.forEach((bit, i) => this.timeline.at(start + i * bitNanos, () => this.drive(driver, bit === 1)));
  }
}

// A UART's receiver on a wire: from a falling edge, a sample in the middle of each bit; received(value, framed), framed
// false when the first stop bit was low. After such a character it waits for the line to be high before the next one.
function receiver(wire, format, received) {
  let state = 'idle';
  wire.listeners.push((high) => {
    if (high) {
      state = state === 'held' ? 'idle' : state;
      return;
    }

    const { bitNanos, dataBits, parity } = format();
    if (state !== 'idle' || !(bitNanos > 0)) {
      return;
    }

    state = 'busy';
    const start = wire.timeline.now;
    const last = dataBits + (parity === 'N' ? 0 : 1);
    let value = 0;
    const sample = (bit) => wire.timeline.at(start + (bit + 0.5) * bitNanos, () => {
      if (bit === 0 && wire.high) {
        state = 'idle'; // a spike, no start bit
      } else if (bit <= last) {
        value |= bit > 0 && bit <= dataBits && wire.high ? 1 << (bit - 1) : 0;
        sample(bit + 1);
      } else {
        state = wire.high ? 'idle' : 'held';
        received(value, wire.high);
      }
    });
    sample(0);
  });
}

// The PL011 of the RP2040 and the RP2350: uart is rp2040js's or rp2350js's. Sends on the wire out, hears the wire heard.
function pl011(uart, clock, out, heard, driver, log) {
  const { timeline } = out;
  const chip = uart.rp2040 ?? uart.rpchip;
  const format = () => {
    const lcr = uart.lineCtrlRegister;
    return {
      bitNanos: (16 * uart.baudDivider * 1e9) / chip.clkPeri,
      dataBits: 5 + ((lcr >>> 5) & 3),
      parity: (lcr & 2) === 0 ? 'N' : (lcr & 4) !== 0 ? 'E' : 'O',
    };
  };

  // sending: uart-line.mjs times each byte (its start), and gives FR its flags
  attachUartLine([uart], clock, { timing: true, breaks: [], onStart: (value, start) =>
    out.send(driver, value, start, format().bitNanos, format()) }, () => {});
  const write = uart.writeUint32.bind(uart);
  uart.writeUint32 = (offset, value) => {
    if (offset === UARTLCR_H) {
      timeline.at(clock.nanos, () => out.drive(driver, (value & LCR_BRK) === 0));
    }

    write(offset, value);
    if (offset === UARTICR) {
      interrupts();
    }
  };

  // receiving: the FIFO and its three interrupts
  let raised = 0; // RT and BE, until ICR clears them
  let last = 0;
  const fifo = uart.rxFIFO;
  const interrupts = () => {
    uart.interruptStatus = (uart.interruptStatus & ~(RXIM | RTIM | BEIM)) | (fifo.itemCount >= 16 ? RXIM : 0) | raised;
    uart.checkInterrupts();
  };
  const read = uart.readUint32.bind(uart);
  uart.readUint32 = (offset) => {
    if (offset !== UARTDR) {
      return read(offset);
    }

    const value = fifo.pull();
    raised &= fifo.empty ? ~RTIM : ~0;
    interrupts();
    return value;
  };
  const clear = uart.writeUint32;
  uart.writeUint32 = (offset, value) => {
    raised &= offset === UARTICR ? ~value : ~0;
    clear(offset, value);
  };
  receiver(heard, format, (value, framed) => {
    if (!uart.enabled || !uart.rxEnabled) {
      return;
    }

    if (fifo.full) {
      log('! its UART lost a byte');
    }

    const broken = !framed && value === 0;
    fifo.push(value | (broken ? DR_BE : 0));
    raised |= broken ? BEIM : 0;
    const mine = ++last;
    timeline.at(timeline.now + 32 * format().bitNanos, () => {
      if (mine === last && !fifo.empty) {
        raised |= RTIM;
        interrupts();
      }
    });
    interrupts();
  });
}

// The ATmega328P's USART0: usart is avr8js's, d1 tells the level port D gives D1. Sends on the wire out, hears heard.
function usart0(usart, d1, out, heard, driver, log) {
  const { cpu, config } = usart;
  const { timeline } = out;
  const nanos = () => (cpu.cycles * 1e9) / usart.freqHz;
  const format = () => ({
    bitNanos: ((usart.UBRR + 1) * usart.multiplier * 1e9) / usart.freqHz,
    dataBits: usart.bitsPerChar,
    parity: !usart.parityEnabled ? 'N' : usart.parityOdd ? 'O' : 'E',
  });
  const RXC = 0x80, TXC = 0x40, UDRE = 0x20, FE = 0x10, DOR = 0x08;

  // sending: UDR in front of the shift register
  let shifting = false;
  let waiting = null;
  const shift = (value) => {
    shifting = true;
    out.send(driver, value, nanos(), format().bitNanos, format());
    cpu.addClockEvent(() => {
      shifting = false;
      if (waiting === null) {
        cpu.setInterruptFlag(usart.TXC);
      } else {
        const next = waiting;
        waiting = null;
        shift(next);
        cpu.setInterruptFlag(usart.UDRE);
      }
    }, usart.cyclesPerChar);
  };
  cpu.writeHooks[config.UDR] = (value) => {
    cpu.clearInterrupt(usart.TXC);
    if (shifting) {
      waiting = value;
      cpu.clearInterrupt(usart.UDRE);
    } else {
      shift(value);
    }
  };

  // with the transmitter off D1 is the port's
  const pin = () => timeline.at(nanos(), () => out.drive(`${driver}'s pin`, usart.txEnable || d1()));
  const control = cpu.writeHooks[config.UCSRB];
  cpu.writeHooks[config.UCSRB] = (...args) => {
    const done = control(...args);
    pin();
    return done;
  };

  // receiving: two bytes, FE with the one it belongs to
  const held = [];
  let overrun = 0;
  cpu.readHooks[config.UCSRA] = () => (cpu.data[config.UCSRA] & 0x03) | (held.length > 0 ? RXC | held[0].fe | overrun : 0)
    | (waiting === null ? UDRE : 0) | (cpu.data[config.UCSRA] & TXC);
  cpu.readHooks[config.UDR] = () => {
    const { value } = held.shift() ?? { value: 0 };
    overrun = 0;
    if (held.length === 0) {
      cpu.clearInterrupt(usart.RXC);
    }

    return value;
  };
  receiver(heard, format, (value, framed) => {
    if (!usart.rxEnable) {
      return;
    }

    if (held.length === 2) {
      overrun = DOR;
      log('! its UART lost a byte');
      return;
    }

    held.push({ value, fe: framed ? 0 : FE });
    cpu.setInterruptFlag(usart.RXC);
  });
  return pin;
}

// Prints the frames on a wire, as the comment at the top says, reading it at the speed format() gives.
function watch(wire, format, print) {
  const { timeline } = wire;
  let fell = 0;
  let rose = 0;
  let frame = null; // { low, rose, mark, bytes, last, gap }
  let last = 0;
  const end = () => {
    if (frame !== null && (frame.low !== null || frame.bytes.length > 0)) {
      const { low, mark, bytes, gap } = frame;
      const shown = bytes.slice(0, 12).join(' ') + (bytes.length > 12 ? ' ...' : '');
      const count = `${bytes.length} byte${bytes.length === 1 ? '' : 's'}`;
      const apart = gap > 0 ? ` (at most ${(gap / 1e3).toFixed(1)} us apart)` : '';
      print(low === null ? `${count} without a break, ${shown}${apart}`
        : `break ${(low / 1e3).toFixed(1)} us, mark ${mark === null ? 'without end' : `${(mark / 1e3).toFixed(1)} us`}: ${count}` +
          `${bytes.length > 0 ? `, ${shown}${apart}` : ''}`);
    }

    frame = null;
  };
  let started = 0;
  receiver(wire, format, (value, framed) => {
    if (!framed) {
      return; // a break is told by its length, below
    }

    frame ??= { low: null, rose: null, mark: null, bytes: [], last: null, gap: 0 };
    if (frame.bytes.length === 0) {
      frame.mark = frame.rose === null ? null : started - frame.rose;
    } else {
      frame.gap = Math.max(frame.gap, started - frame.last);
    }

    frame.last = started;
    frame.bytes.push(value);
    const mine = ++last;
    timeline.at(timeline.now + FRAME_ENDS, () => {
      if (mine === last) {
        end();
      }
    });
  });
  let free = 0; // when the character under way is over
  wire.listeners.push((high) => {
    const { bitNanos } = format();
    if (!high) {
      fell = timeline.now;
      if (fell >= free) {
        started = fell; // a start bit
        free = fell + 9.5 * bitNanos;
      }

      return;
    }

    rose = timeline.now;
    if (rose - fell > 9.6 * bitNanos) {
      end();
      frame = { low: rose - fell, rose, mark: null, bytes: [], last: null, gap: 0 };
      free = rose;
    }
  });
  return end;
}

/**
 * Wires a serial port of chip a to one of chip b. Each end is { name, connect(out, heard, log), format() }: what the
 * chips of two-chips.mjs give. oneWire: both on one wire, each hearing itself too (LIN); otherwise each one's TX to the
 * other's RX. lows: { at, long } in ns, times something else holds the wire (a's TX, when there are two) low. Returns
 * advance(nanos), for the time both chips have reached, and end(), to print the frame under way.
 */
export function wireUarts(a, b, oneWire, lows, print) {
  const timeline = new Timeline();
  const wire = new Wire(timeline);
  const back = oneWire ? wire : new Wire(timeline);
  a.connect(wire, back, a.name);
  b.connect(back, wire, b.name);
  const say = (name) => (text) => print(timeline.now, `${name}: ${text}`);
  const ends = [watch(wire, a.format, say('line'))];
  if (!oneWire) {
    ends.push(watch(back, b.format, say('line back')));
  }

  for (const { at, long } of lows) {
    timeline.at(at, () => {
      print(at, `line: something holds it low for ${long / 1e3} us`);
      wire.drive('something', false);
    });
    timeline.at(at + long, () => wire.drive('something', true));
  }

  return { advance: (nanos) => timeline.run(nanos), end: () => ends.forEach((end) => end()) };
}

/** An end of the line on a PL011 (rp2040js's or rp2350js's). */
export const pl011End = (name, uart, clock, log) => ({
  name,
  connect: (out, heard, driver) => pl011(uart, clock, out, heard, driver, log),
  format: () => ({ bitNanos: (16 * uart.baudDivider * 1e9) / (uart.rp2040 ?? uart.rpchip).clkPeri, dataBits: 8, parity: 'N' }),
});

/** An end of the line on an ATmega328P's USART0 (avr8js's); d1() is the level its port gives D1, changed(call) follows it. */
export const usart0End = (name, usart, d1, changed, log) => ({
  name,
  connect: (out, heard, driver) => changed(usart0(usart, d1, out, heard, driver, log)),
  format: () => ({ bitNanos: ((usart.UBRR + 1) * usart.multiplier * 1e9) / usart.freqHz, dataBits: 8, parity: 'N' }),
});
