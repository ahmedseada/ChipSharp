// The Texas Instruments ADS1115 16-bit analog-to-digital converter on an I2C bus, at 0x48 to 0x4B (its ADDR pin to
// GND, VDD, SDA or SCL), as its datasheet (SBAS444D, section 9) describes it:
//
//   - four registers, chosen by the pointer register (the first byte of a write): the conversion register (0), the
//     config register (1), Lo_thresh (2) and Hi_thresh (3); 16 bits each, most significant byte first, a write's two
//     bytes after the pointer, a read's from the pointer last written (9.6.1)
//   - config (9.6.3), 0x8583 at reset: OS (bit 15; written 1 in power-down, starts a single-shot conversion; read 0
//     while converting, 1 when not), MUX (14-12: AIN0-AIN1, AIN0-AIN3, AIN1-AIN3, AIN2-AIN3, then AIN0 to AIN3 against
//     GND), PGA (11-9: +-6.144, 4.096, 2.048, 1.024, 0.512, 0.256 V, and 0.256 V for 6 and 7), MODE (8: 1 single-shot
//     and power-down, 0 continuous), DR (7-5: 8, 16, 32, 64, 128, 250, 475, 860 samples a second), and the comparator's
//     bits (4-0), kept but not modelled (the ALERT/RDY pin is not either)
//   - a conversion takes 1 / DR (the datasheet allows 10 % either way: 7.5); single-shot converts once, then powers down
//     (OS reads 1 again); continuous converts again every 1 / DR, the conversion register holding the latest, OS
//     reading 0 (always converting) (9.4.2)
//   - the result (9.3.3, table 3): the input's voltage over the range's full scale, times 32768, rounded down, from
//     -32768 to 32767 (0x8000 to 0x7FFF): one step is FS / 32768, 125 uV at +-4.096 V
//
// The inputs' voltages come from --adc options, as --adc gives a chip's pins, by the device's address and the channel:
// --adc 0x48:A0=1.25V, from the start or from a time on (--adc 0x48:A1=0.6V@100ms, printed as it changes); 0 V unless
// given. A device beside it can drive an input instead (a programmer's supply measured through a divider, the Padauk
// socket's vdd-sense=0x48:A0/6), and the voltage is then taken at each conversion's end.
//
// It prints a line of its own when a write changes what it converts, and when a conversion is started while one is
// under way (the datasheet: OS then has no effect):
//
//     ADS1115 0x48 AIN0 against GND, +-4.096 V, 860 a second, single-shot
//     ADS1115 0x48 a conversion started while one was under way: no effect

const RATES = [8, 16, 32, 64, 128, 250, 475, 860];
const RANGES = [6.144, 4.096, 2.048, 1.024, 0.512, 0.256, 0.256, 0.256];
const INPUTS = [[0, 1], [0, 3], [1, 3], [2, 3], [0, null], [1, null], [2, null], [3, null]];
const RESET_CONFIG = 0x8583;
const OS = 0x8000;
const SINGLE_SHOT = 0x0100;

// An --adc value naming an ADS1115's input, e.g. "0x48:A0=1.25V@10ms": { kind: 'analog', address, channel, volts, at };
// null when it does not name one (a pin's --adc), { error } when it does but is not valid.
export function parseDeviceAnalog(value) {
  if (!/^(0x[0-9a-fA-F]+|\d+):A/.test(value ?? '')) {
    return null;
  }

  const match = /^(0x[0-9a-fA-F]+|\d+):A([0-3])=(-?\d+(?:\.\d+)?)V(?:@(\d+(?:\.\d+)?)ms)?$/.exec(value);
  const address = match === null ? NaN : Number(match[1]);
  const volts = match === null ? NaN : Number(match[3]);
  if (match === null || !(address >= 0x48 && address <= 0x4b) || !(volts >= -0.3 && volts <= 5.5)) {
    return { error: `--adc takes an ADS1115's address (0x48 to 0x4b), an input (A0 to A3) and volts (-0.3 to 5.5) for ` +
      `it, and maybe a time, e.g. 0x48:A0=1.25V or 0x48:A1=0.6V@100ms, not '${value}'.` };
  }

  return { kind: 'analog', address, channel: Number(match[2]), volts, at: match[4] === undefined ? null : Number(match[4]) };
}

export class Ads1115 {
  // options: every --i2c, --spi and device --adc option ({ kind: 'analog' } for this device's inputs) and the inputs
  // other devices drive ({ kind: 'analog-source', address, channel, volts() }).
  constructor(address, clock, log, options = []) {
    this.name = 'ADS1115';
    this.address = address;
    this.clock = clock;
    this.log = log;
    this.inputs = [0, 0, 0, 0];
    this.sources = [null, null, null, null];
    this.registers = [0, RESET_CONFIG, 0x8000, 0x7fff];
    this.pointer = 0;
    this.bytes = [];       // this write's bytes after its pointer
    this.pointerTaken = false; // this write's pointer byte has come
    this.readHigh = true;  // the next byte read is a register's high byte
    this.converting = false;
    this.continuous = false;
    this.shown = null;
    // the conversions' alarm: not an input from outside, so it does not keep a program that has finished running
    this.alarm = clock.createAlarm(() => this.converted());
    this.alarm.signal = true;
    for (const option of options) {
      if (option.address !== address) {
        continue;
      }

      if (option.kind === 'analog-source') {
        this.sources[option.channel] = option.volts;
      } else if (option.kind === 'analog' && option.at === null) {
        this.inputs[option.channel] = option.volts;
      } else if (option.kind === 'analog') {
        clock.createAlarm(() => {
          log(`input: ADS1115 0x${address.toString(16)} A${option.channel} ${option.volts.toFixed(3)} V`);
          this.inputs[option.channel] = option.volts;
        }).schedule(option.at * 1e6);
      }
    }
  }

  // A start (or a repeated start) addressed to it: it always answers.
  start(read) {
    this.bytes = [];
    this.readHigh = true;
    if (!read) {
      this.pointerTaken = false; // a write's first byte is the pointer
    }

    return true;
  }

  write(value) {
    if (this.bytes.length === 0 && !this.pointerTaken) {
      this.pointer = value & 3;
      this.pointerTaken = true;
      return true;
    }

    this.bytes.push(value & 0xff);
    if (this.bytes.length === 2) {
      this.store(this.pointer, (this.bytes[0] << 8) | this.bytes[1]);
      this.bytes = [];
    }

    return true;
  }

  read() {
    const value = this.value(this.pointer);
    const byte = this.readHigh ? value >> 8 : value & 0xff;
    this.readHigh = !this.readHigh;
    return byte;
  }

  stop() {}

  value(register) {
    if (register !== 1) {
      return this.registers[register];
    }

    // OS reads 0 while a conversion is under way (always, in continuous mode)
    return (this.registers[1] & ~OS) | (this.converting ? 0 : OS);
  }

  store(register, value) {
    if (register !== 1) {
      if (register !== 0) {
        this.registers[register] = value; // the thresholds (the conversion register is read-only)
      }

      return;
    }

    this.registers[1] = value & ~OS;
    const mux = (value >> 12) & 7;
    const [positive, negative] = INPUTS[mux];
    const single = (value & SINGLE_SHOT) !== 0;
    const shown = `AIN${positive} against ${negative === null ? 'GND' : `AIN${negative}`}, ` +
      `+-${RANGES[(value >> 9) & 7]} V, ${RATES[(value >> 5) & 7]} a second, ${single ? 'single-shot' : 'continuous'}`;
    if (shown !== this.shown) {
      this.log(`ADS1115 0x${this.address.toString(16)} ${shown}`);
      this.shown = shown;
    }

    if (!single) {
      // continuous: converting from now on, a result each period
      this.continuous = true;
      this.converting = true;
      this.alarm.cancel();
      this.alarm.schedule(this.period());
    } else if (this.continuous) {
      // back to single-shot: the conversion under way ends, then it powers down
      this.continuous = false;
    } else if (value & OS) {
      if (this.converting) {
        this.log(`ADS1115 0x${this.address.toString(16)} a conversion started while one was under way: no effect`);
      } else {
        this.converting = true;
        this.alarm.schedule(this.period());
      }
    }
  }

  period() {
    return 1e9 / RATES[(this.registers[1] >> 5) & 7];
  }

  input(channel) {
    return this.sources[channel]?.() ?? this.inputs[channel];
  }

  // A conversion ends: the result of what config says now.
  converted() {
    const config = this.registers[1];
    const [positive, negative] = INPUTS[(config >> 12) & 7];
    const volts = this.input(positive) - (negative === null ? 0 : this.input(negative));
    const code = Math.floor((volts * 32768) / RANGES[(config >> 9) & 7] + 1e-9);
    this.registers[0] = Math.max(-32768, Math.min(32767, code)) & 0xffff;
    if (this.continuous) {
      this.alarm.schedule(this.period());
    } else {
      this.converting = false;
    }
  }
}
