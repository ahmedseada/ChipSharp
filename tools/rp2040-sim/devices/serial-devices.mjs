// The simulated devices on a UART's two wires (--serial <uart>=<device>[@<option>]), for run.mjs:
//
//     --serial 1=dfplayer[@boot|@nocard|@silent]   a DFPlayer Mini (dfplayer.mjs)
//     --serial 1=tmc2209[@1|@2|@3|@noisy|@deaf]    a TMC2209 stepper driver's one-wire port (tmc2209.mjs)
//     --serial 1=modbus[@8n1|@echo|@junk|...]      a Modbus RTU unit, number 17 (modbus-unit.mjs has the options);
//                                                  with --uart-timing, or Uart.WaitSent does not wait
//     --serial 1=pms5003[@settled|@asleep|@noise|@silent]   a PMS5003 dust sensor (air-serial.mjs)
//     --serial 1=mhz19[@settled|@noise|@silent]    an MH-Z19 CO2 sensor (air-serial.mjs)
//     --serial 1=espat[@3.3|@1.7|@example.com=127.0.0.1:8080|...]
//                                                  an ESP-AT Wi-Fi modem, its connections the PC's own sockets
//                                                  (espat.mjs has the options; several with commas)
//     --serial 1=hc12@<set pin>[c<channel>][none]  an HC-12 433 MHz radio module, its SET on a pin, and another one in the
//                                                  air on channel 1 (or the one given) that sends back what it hears
//                                                  (hc12.mjs); none: no other module
//
// rp2040js hands a byte on the moment the program writes it; a wire takes its frame's bits' time for it (ten at 8N1,
// eleven at 8E1). So a SerialWire gives each byte its time on the wire at the port's speed, one after another, and hands
// the device a byte when its stop bit has ended; what the device sends reaches the chip's RX the same way.

import { MhZ19, MHZ19_OPTIONS, Pms5003, PMS5003_OPTIONS } from './air-serial.mjs';
import { DfPlayer, DFPLAYER_OPTIONS } from './dfplayer.mjs';
import { ESPAT_USAGE, EspAtModem, parseEspAt } from './espat.mjs';
import { Hc12, parseHc12 } from './hc12.mjs';
import { MODBUS_OPTIONS, ModbusUnit } from './modbus-unit.mjs';
import { Tmc2209, TMC2209_OPTIONS } from './tmc2209.mjs';

const DEVICES = {
  dfplayer: { options: DFPLAYER_OPTIONS, make: (wire, clock, report, option) => new DfPlayer(wire, clock, report, option) },
  tmc2209: { options: TMC2209_OPTIONS, make: (wire, clock, report, option) => new Tmc2209(wire, clock, report, option) },
  modbus: { options: MODBUS_OPTIONS, make: (wire, clock, report, option) => new ModbusUnit(wire, clock, report, option) },
  pms5003: { options: PMS5003_OPTIONS, make: (wire, clock, report, option) => new Pms5003(wire, clock, report, option) },
  mhz19: { options: MHZ19_OPTIONS, make: (wire, clock, report, option) => new MhZ19(wire, clock, report, option) },
  espat: { options: ESPAT_USAGE, parse: parseEspAt, make: (wire, clock, report, option) => new EspAtModem(wire, clock, report, option) },
  hc12: {
    options: ['<set pin>[c<channel>][none]'], parse: parseHc12,
    make: (wire, clock, report, option, pins) => new Hc12(wire, clock, report, option, pins),
  },
};

export const SERIAL_USAGE = `[--serial <uart>=<${Object.keys(DEVICES).join('|')}>[@<option>]]...`;

// The device a --serial value names, e.g. "1=dfplayer@boot"; { error } when it is not valid. A device with options of a
// kind of its own reads them itself. uarts: the chip's (the Uno has 0 alone).
export function parseSerialOption(value, uarts = [0, 1]) {
  const match = /^([01])=([a-z0-9]+)(?:@(.+))?$/.exec(value ?? '');
  const device = match === null || !uarts.includes(Number(match[1])) ? undefined : DEVICES[match[2]];
  if (device?.parse !== undefined) {
    const { error, option } = device.parse(match[3]);
    return error !== undefined ? { error: `--serial ${value}: ${error}` } : { port: Number(match[1]), device: match[2], option };
  }

  if (device === undefined || (match[3] !== undefined && !device.options.includes(match[3]))) {
    return { error: `--serial takes a UART (${uarts.join(' or ')}), a device and maybe an option of its own: ` +
      `${Object.entries(DEVICES).map(([name, { options }]) => `${name}[@${options.join('|')}]`).join(', ')}, ` +
      `e.g. ${uarts.at(-1)}=dfplayer, not '${value}'.` };
  }

  return { port: Number(match[1]), device: match[2], option: match[3] ?? null };
}

// The two wires between the chip's UART and a device, each with its bytes in turn at the port's speed.
class SerialWire {
  constructor(uart, clock) {
    this.uart = uart;
    this.clock = clock;
    this.toDevice = { until: 0, queue: [], alarm: null };
    this.toChip = { until: 0, queue: [], alarm: null };
    this.device = null;
    this.toDevice.alarm = clock.createAlarm(() => this.arrived(this.toDevice, (value) => this.device.receive(value)));
    this.toChip.alarm = clock.createAlarm(() => this.arrived(this.toChip, (value) => this.uart.feedByte(value)));
  }

  // One bit's time in nanoseconds, at the speed the program opened the port with.
  get bit() {
    return 1e9 / (this.uart.baudRate || 115200);
  }

  // The bits of a byte on the wire in the port's format (the PL011's LCR_H: PEN, STP2): start, data, parity, stop.
  get frame() {
    const control = this.uart.lineCtrlRegister;
    return 10 + ((control >> 1) & 1) + ((control >> 3) & 1);
  }

  put(way, value, after) {
    const starts = Math.max(this.clock.nanos + after, way.until);
    way.until = starts + this.frame * this.bit;
    way.queue.push({ value, at: way.until });
    if (way.queue.length === 1) {
      way.alarm.schedule(way.until - this.clock.nanos);
    }
  }

  arrived(way, deliver) {
    const { value } = way.queue.shift();
    if (way.queue.length > 0) {
      way.alarm.schedule(Math.max(1, way.queue[0].at - this.clock.nanos));
    }

    deliver(value);
  }

  // What the device sends: the bytes in turn, the first one no sooner than `after` nanoseconds from now.
  send(bytes, after = 0) {
    for (const value of bytes) {
      this.put(this.toChip, value, after);
    }
  }
}

// Puts the devices of the options on their UARTs. The device takes the port's bytes; on UART0 the console's lines are
// still printed too. pins: how a device with a pin of its own reaches the chip's pins (the HC-12's SET), from the
// simulator that runs it: low(pin), whether a pin is low (driven low; let go, a module's pull-up holds it high), and
// watch(pin, changed), changed(low) at each change; null where the simulator gives none.
export function startSerialDevices(options, mcu, clock, log, pins = null) {
  for (const { port, device, option } of options) {
    const uart = mcu.uart[port];
    const wire = new SerialWire(uart, clock);
    wire.device = DEVICES[device].make(wire, clock, (text) => log(`UART${port} ${text}`), option, pins);
    const console = port === 0 ? uart.onByte : null;
    uart.onByte = (value) => {
      console?.(value);
      wire.put(wire.toDevice, value, 0);
    };
  }
}
