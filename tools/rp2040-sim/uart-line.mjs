// What rp2040js's and rp2350js's PL011 UARTs leave out of a serial port's line control (ChipSharp.Hardware.Uart's frame
// formats, breaks, WaitSent and the driver-enable pin), for run.mjs of both chips. Their UART sends a byte the moment
// the program writes it (onByte), has no parity or stop bits, never says BUSY and has no BRK; this watches the
// registers and prints what the program does, and with --uart-timing times the sending as the PL011 would.
//
//   [    0.120 ms] UART1 format 8E1          LCR_H gave the port another frame format (data bits, parity N, E or O,
//                                            stop bits); printed when it changes, from 8N1, so a program at 8N1
//                                            prints nothing new
//   [    2.000 ms] UART1 break               LCR_H's BRK set: the TX line held low...
//   [    2.177 ms] UART1 break ended, 177.000 us low   ...and cleared: how long it was low
//   [    3.500 ms] UART1 sent 8 bytes: 01 03 00 00 00 02 c4 0b, the last stop bit at 3.500 ms
//                                            --uart-timing: a run of bytes sent back to back, once the last one's
//                                            stop bit has gone (the first 16 bytes, then how many more)
//
// --uart-timing: each byte the program writes takes its frame's bits (start, data, parity, stop: LCR_H's) at the
// port's speed (16 * the divisor clk_peri cycles a bit) after the one before; FR's BUSY is set from the first byte
// until the last one's stop bit has gone, TXFE only when no byte waits to start, TXFF when 32 do. Without it the
// UART is rp2040js's, as before (so programs that wait for BUSY, Uart.Open and ConsolePort.Flush among them, run as
// they always have).
//
// --break <uart>[@<ms>ms]: a break arrives on UART0's or UART1's RX, from the start or at a time: the PL011's
// receiver loads a 0 with BE (UARTDR bit 10) into its FIFO, which the program's receive interrupt takes as a break
// (Uart.BreakReceived). The line's levels are not modelled: neither the break's length, nor a byte's parity or
// stop bits on the way in.

export const UART_LINE_OPTIONS = new Set(['--uart-timing', '--break']);

export const UART_LINE_USAGE = '[--uart-timing] [--break <uart>[@<milliseconds>ms]]...';

const UARTDR = 0x00;
const UARTLCR_H = 0x2c;
const DR_BE = 1 << 10;
const LCR_BRK = 1 << 0;
const LCR_PEN = 1 << 1;
const LCR_EPS = 1 << 2;
const LCR_STP2 = 1 << 3;
const FR_BUSY = 1 << 3;
const FR_TXFF = 1 << 5;
const FR_TXFE = 1 << 7;
const FIFO_DEPTH = 32;

/** The options' place in run.mjs's options. */
export function uartLineOptions() {
  return { timing: false, breaks: [] };
}

/** Parses --uart-timing or one --break into options.uartLine; an error's text, or null. */
export function parseUartLineOption(arg, value, options) {
  if (arg === '--uart-timing') {
    options.uartLine.timing = true;
    return null;
  }

  const match = /^([01])(?:@(\d+(?:\.\d+)?)ms)?$/.exec(value ?? '');
  if (match === null) {
    return `--break takes a UART (0 or 1) and maybe a time, e.g. 1 or 1@10ms, not '${value}'.`;
  }

  options.uartLine.breaks.push({ port: Number(match[1]), at: match[2] === undefined ? 0 : Number(match[2]) });
  return null;
}

/** The frame format LCR_H says, e.g. "8E1". */
function formatOf(lcr) {
  const parity = (lcr & LCR_PEN) === 0 ? 'N' : (lcr & LCR_EPS) !== 0 ? 'E' : 'O';
  return `${5 + ((lcr >>> 5) & 3)}${parity}${(lcr & LCR_STP2) !== 0 ? 2 : 1}`;
}

/** The bits of a character in LCR_H's format: start, data, parity, stop. */
function bitsOf(lcr) {
  return 1 + 5 + ((lcr >>> 5) & 3) + ((lcr & LCR_PEN) !== 0 ? 1 : 0) + ((lcr & LCR_STP2) !== 0 ? 2 : 1);
}

/**
 * Watches the UARTs (uarts: rp2040js's or rp2350js's RPUART instances) for the line control, with the simulated clock
 * (clock.nanos, clock.createAlarm), printing with log(nanos, text). With options.onStart (uart-wire.mjs, for
 * two-chips.mjs) it is told each byte and when its start bit begins.
 */
export function attachUartLine(uarts, clock, options, log) {
  uarts.forEach((uart, port) => {
    const chip = uart.rp2040 ?? uart.rpchip;
    let shown = '8N1'; // the format last printed: 8N1 to begin with
    let breakSince = null;
    // --uart-timing: when each byte waiting starts (nanos), when the last one ends, and the bytes of the run
    const starts = [];
    let end = 0;
    let run = [];
    const idle = clock.createAlarm(() => {
      if (clock.nanos < end) {
        idle.schedule(end - clock.nanos);
        return;
      }

      const shownBytes = run.slice(0, 16).map((value) => value.toString(16).padStart(2, '0')).join(' ');
      const more = run.length > 16 ? ` and ${run.length - 16} more` : '';
      log(clock.nanos, `UART${port} sent ${run.length} byte${run.length === 1 ? '' : 's'}: ${shownBytes}${more}, ` +
        `the last stop bit at ${(end / 1e6).toFixed(3)} ms`);
      run = [];
    });

    const write = uart.writeUint32.bind(uart);
    uart.writeUint32 = (offset, value) => {
      if (offset === UARTLCR_H) {
        const format = formatOf(value);
        if (format !== shown) {
          shown = format;
          log(clock.nanos, `UART${port} format ${format}`);
        }

        if ((value & LCR_BRK) !== 0 && breakSince === null) {
          breakSince = clock.nanos;
          log(clock.nanos, `UART${port} break`);
        } else if ((value & LCR_BRK) === 0 && breakSince !== null) {
          log(clock.nanos, `UART${port} break ended, ${((clock.nanos - breakSince) / 1e3).toFixed(3)} us low`);
          breakSince = null;
        }
      } else if (offset === UARTDR && options.timing) {
        const bitNanos = (16 * uart.baudDivider * 1e9) / chip.clkPeri;
        const start = Math.max(clock.nanos, end);
        starts.push(start);
        options.onStart?.(value & 0xff, start);
        end = start + bitsOf(uart.lineCtrlRegister) * bitNanos;
        if (run.length === 0) {
          idle.schedule(end - clock.nanos);
        }

        run.push(value & 0xff);
      }

      write(offset, value);
    };

    if (options.timing) {
      // FR as the PL011 has it while it sends: an own property in place of the class's getter, which readUint32 reads
      const base = Object.getOwnPropertyDescriptor(Object.getPrototypeOf(uart), 'flags').get;
      Object.defineProperty(uart, 'flags', {
        get() {
          while (starts.length > 0 && starts[0] <= clock.nanos) {
            starts.shift();
          }

          const sending = clock.nanos < end;
          return (base.call(uart) & ~(FR_TXFE | FR_TXFF)) | (sending ? FR_BUSY : 0)
            | (starts.length === 0 ? FR_TXFE : 0) | (starts.length >= FIFO_DEPTH ? FR_TXFF : 0);
        },
      });
    }
  });

  for (const { port, at } of options.breaks) {
    clock.createAlarm(() => {
      log(clock.nanos, `input: UART${port} break`);
      uarts[port].feedByte(DR_BE);
    }).schedule(at * 1e6);
  }
}
