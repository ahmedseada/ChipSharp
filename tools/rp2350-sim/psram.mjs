// The PSRAM on the RP2350's QMI chip select 1, as a board like the Pimoroni Pico Plus 2 has it (an 8 MB APS6404L, CS1 on
// GPIO47), checked: run.mjs's --psram and --no-psram. rp2350js has the PSRAM already (8 MB at 0x11000000 and its
// uncached mirrors, and the APS6404L's read ID in the QMI's direct mode), but it answers whatever the program did to set
// it up, and it models neither the QMI's window 1 registers nor the XIP cache. This adds what a program's bring-up and its
// flash writes must get right, and stops the run, saying what, when it does not:
//
//   - The PSRAM's mode: the commands of each CS1 frame in direct mode (APS6404L datasheet 8.5): 0x35 in SPI mode enters
//     QPI, 0xF5 on four lines leaves it, 0x66 then 0x99 reset it (to SPI). In QPI a command sent on one line is not
//     understood (its answer is 0xFF), so the read ID works only in SPI mode, as on the chip. With --no-psram nothing
//     answers on CS1 (every byte read back 0xFF) and the PSRAM never leaves SPI mode.
//   - Window 1's registers (QMI M1_TIMING, RFMT, RCMD, WFMT, WCMD: datasheet 12.14.6, Tables 1411-1415), kept and read
//     back from their reset values (rp2350js reads them as 0xFFFFFFFF and drops writes), so a program that saves and
//     restores them (around a flash write: the bootrom's flash_exit_xip sets them to a 03h read) gets what it saved; and
//     XIP_CTRL (rp2350js leaves it out), its WRITABLE_M1 bit.
//   - Every access to the PSRAM's window (0x11000000, 0x15000000 uncached, 0x1d000000 untranslated) is checked first:
//     GPIO47 at function 9 (QMI CS1n) with its pad's output on and not isolated, the PSRAM in QPI, reads 0xEB with an
//     8-bit prefix, address, 24 dummy bits and data on four lines, writes 0x38 the same without dummy, the timing within
//     the APS6404L's (Table 10: SCK at most 109 MHz at 3.3 V with bursts kept inside its 1 KB page, else 84 MHz; CS1 low
//     at most 8 us, tCEM, counting the longest transfer MAX_SELECT may have to finish; high at least 18 ns, tCPH; a page
//     break of 256 or 1024 bytes), and for a write WRITABLE_M1. While the QMI is in direct mode any XIP access is a bus
//     fault (datasheet 12.14.5), the flash's too: also checked. The first access that passes prints the settings, once,
//     and again if they change.
//   - The XIP cache, as far as the PSRAM's writes go (datasheet 4.4.1.1, 4.4.1.2): a write through the cached window may
//     leave a dirty line, so the cache holds PSRAM writes from then on until every line has been cleaned by set/way
//     (operation 0x1, 2048 lines); invalidating a line before that (the bootrom's flash_flush_cache, set/way 0x0 on each,
//     or by address 0x2 in window 1) would lose them, and stops the run. A clean by set/way written at a maintenance
//     address inside the QMI's 32 MB stops it too (erratum RP2350-E11, datasheet D.10.1: the cleaned line takes that
//     address as its tag).

const QMI = 0x400d0;
const XIP_CTRL = 0x400c8;
const DIRECT_CSR = 0x00;
const DIRECT_TX = 0x04;
const M1 = { 0x20: 'timing', 0x24: 'rfmt', 0x28: 'rcmd', 0x2c: 'wfmt', 0x30: 'wcmd' };
// the reset values (datasheet Tables 1411-1415; pico-sdk 2.2.0's qmi.h, xip.h)
const M1_RESET = { timing: 0x40000004, rfmt: 0x00001000, rcmd: 0x0000a003, wfmt: 0x00001000, wcmd: 0x0000a002 };
const XIP_CTRL_RESET = 0x00000083;
const WRITABLE_M1 = 1 << 11;
const CS_PIN = 47;
const FUNCTION_QMI_CS1 = 9;
const PAD_ISOLATION = 1 << 8;
const PAD_OUTPUT_DISABLE = 1 << 7;
const QUAD = 2;
const CACHE_LINES = 2048;
const QMI_SPACE = 0x2000000; // the QMI's two 16 MB windows, of the cache's 26-bit address space

export const PSRAM_USAGE = '[--psram | --no-psram]';

function hex(value) {
  return `0x${(value >>> 0).toString(16).padStart(8, '0')}`;
}

// A block of registers that keeps what is written (its atomic aliases too), from reset values.
class RegisterBlock {
  constructor(reset) {
    this.registers = new Map(Object.entries(reset).map(([offset, value]) => [Number(offset), value]));
  }

  byteAddressable() {
    return false;
  }

  readUint32(offset) {
    return (this.registers.get(offset & 0xfff) ?? 0) >>> 0;
  }

  readUint32ViaCore(offset) {
    return this.readUint32(offset);
  }

  writeUint32(offset, value) {
    this.registers.set(offset & 0xfff, value >>> 0);
  }

  writeUint32ViaCore(offset, value) {
    this.writeUint32(offset, value);
  }

  writeUint32Atomic(offset, value, atomicType) {
    const before = this.readUint32(offset);
    this.writeUint32(offset, [value, before ^ value, before | value, before & ~value][atomicType] ?? value);
  }
}

export class QmiPsram {
  // present: an APS6404L answers on CS1 (--psram), or nothing does (--no-psram); log(text): a line of the run's output
  constructor(mcu, present, log) {
    this.mcu = mcu;
    this.present = present;
    this.log = log;
    this.m1 = { ...M1_RESET };
    this.direct = false;
    this.txWidth = 0;
    this.qpi = false;
    this.understood = true; // the current frame's command is one the PSRAM takes in its mode
    this.resetEnabled = false;
    this.dirty = false;
    this.cleaned = new Uint8Array(CACHE_LINES);
    this.cleanedCount = 0;
    this.printed = null;
  }

  install() {
    const mcu = this.mcu;
    const qmi = mcu.peripherals[QMI];
    if (qmi === undefined || typeof qmi.psramByte !== 'function' || typeof qmi.pushRx !== 'function'
      || !('psramFrameByte' in qmi)) {
      throw new Error('psram.mjs: rp2350js has no QMI model with a PSRAM on CS1 (psramByte) at this commit');
    }

    this.xipCtrl = new RegisterBlock({ 0: XIP_CTRL_RESET });
    mcu.peripherals[XIP_CTRL] = this.xipCtrl;

    // window 1's registers kept; DIRECT_CSR's EN and DIRECT_TX's width watched
    const read = qmi.readUint32.bind(qmi);
    const write = qmi.writeUint32.bind(qmi);
    qmi.readUint32 = (offset) => (M1[offset & 0xfff] !== undefined ? this.m1[M1[offset & 0xfff]] >>> 0 : read(offset));
    qmi.writeUint32 = (offset, value) => {
      const register = offset & 0xfff;
      if (M1[register] !== undefined) {
        this.m1[M1[register]] = value >>> 0;
        return;
      }

      if (register === DIRECT_CSR) {
        this.direct = (value & 1) !== 0;
      } else if (register === DIRECT_TX) {
        this.txWidth = (value >>> 16) & 3;
      }

      write(offset, value);
    };

    // each byte of a CS1 frame: its first is the command
    const byte = qmi.psramByte.bind(qmi);
    qmi.psramByte = (value, nopush) => {
      if (qmi.psramFrameByte === 0) {
        this.command(value);
      }

      if (this.present && this.understood) {
        byte(value, nopush);
        return;
      }

      qmi.psramFrameByte++;
      if (!nopush) {
        qmi.pushRx(0xff);
      }
    };

    // the XIP space's accesses
    for (const [name, writes] of [['readUint8', false], ['readUint16', false], ['readUint32', false],
      ['writeUint8', true], ['writeUint16', true], ['writeUint32', true]]) {
      const original = mcu[name].bind(mcu);
      mcu[name] = (address, value) => {
        const top = address >>> 24;
        if (top >= 0x10 && top < 0x20) {
          this.access(address >>> 0, writes);
        }

        return original(address, value);
      };
    }
  }

  // A command at the start of a CS1 frame, sent at the width DIRECT_TX said
  command(value) {
    const quad = this.txWidth === QUAD;
    this.understood = this.present && quad === this.qpi;
    const resetEnabled = this.resetEnabled;
    this.resetEnabled = false;
    if (!this.present) {
      return;
    }

    if (value === 0xf5 && quad && this.qpi) {
      this.qpi = false; // exit QPI
    } else if (value === 0x35 && this.understood && !this.qpi) {
      this.qpi = true; // enter QPI
    } else if (value === 0x66 && this.understood) {
      this.resetEnabled = true;
    } else if (value === 0x99 && this.understood && resetEnabled) {
      this.qpi = false; // reset: SPI mode (APS6404L 12)
    }
  }

  // What keeps window 1 from reading (and, for a write, writing) the PSRAM as it is set up; none when all is right
  problems(write) {
    const problems = [];
    const mcu = this.mcu;
    const pin = mcu.gpio[CS_PIN];
    if (pin.functionSelect !== FUNCTION_QMI_CS1) {
      problems.push(`GPIO47 is at function ${pin.functionSelect}, not 9 (QMI CS1n)`);
    }

    if ((pin.padValue & (PAD_ISOLATION | PAD_OUTPUT_DISABLE)) !== 0) {
      problems.push(`GPIO47's pad ${hex(pin.padValue)} has its output disabled or is isolated`);
    }

    if (!this.present) {
      problems.push('no PSRAM answers on CS1 (--no-psram)');
    } else if (!this.qpi) {
      problems.push('the PSRAM is not in QPI mode (0x35 in SPI mode)');
    }

    const { timing, rfmt, rcmd, wfmt, wcmd } = this.m1;
    const field = (value, at, bits) => (value >>> at) & ((1 << bits) - 1);
    const quadPhases = (format) => [0, 2, 6, 8].every((at) => field(format, at, 2) === QUAD)
      && field(format, 12, 1) === 1 && field(format, 14, 2) === 0 && field(format, 28, 1) === 0;
    if ((rcmd & 0xff) !== 0xeb || !quadPhases(rfmt) || field(rfmt, 16, 3) !== 6) {
      problems.push(`reads are not 0xEB on four lines with 24 dummy bits (M1_RFMT ${hex(rfmt)}, M1_RCMD ${hex(rcmd)})`);
    }

    if (write && ((wcmd & 0xff) !== 0x38 || !quadPhases(wfmt) || field(wfmt, 16, 3) !== 0)) {
      problems.push(`writes are not 0x38 on four lines (M1_WFMT ${hex(wfmt)}, M1_WCMD ${hex(wcmd)})`);
    }

    const clock = mcu.clkSys;
    const divisor = field(timing, 0, 8) || 256;
    const pagebreak = field(timing, 28, 2);
    const sckLimit = pagebreak === 1 || pagebreak === 2 ? 109e6 : 84e6;
    if (clock / divisor > sckLimit) {
      problems.push(`SCK ${(clock / divisor / 1e6).toFixed(2)} MHz is over the APS6404L's ${sckLimit / 1e6} MHz`);
    }

    // the longest transfer MAX_SELECT may have to finish: a cache line's 0xEB read, 2 + 6 + 6 + 16 SCK
    const maxSelect = field(timing, 17, 6);
    const longest = 30 * divisor;
    if (maxSelect === 0 || maxSelect * 64 + longest > 8e-6 * clock) {
      problems.push(`MAX_SELECT ${maxSelect} keeps CS1 low past tCEM, 8 us`);
    }

    const minDeselect = field(timing, 12, 5);
    if ((Math.ceil(divisor / 2) + minDeselect) / clock < 18e-9) {
      problems.push(`MIN_DESELECT ${minDeselect} keeps CS1 high less than tCPH, 18 ns`);
    }

    if (pagebreak !== 1 && pagebreak !== 2) {
      problems.push(`PAGEBREAK ${pagebreak} lets a burst cross the PSRAM's 1 KB page`);
    }

    if (write && (this.xipCtrl.readUint32(0) & WRITABLE_M1) === 0) {
      problems.push('XIP_CTRL.WRITABLE_M1 is clear: a write is a bus fault');
    }

    return problems;
  }

  // An access at address in the XIP space (0x10000000-0x1fffffff)
  access(address, write) {
    if (this.direct) {
      throw new Error(`XIP ${write ? 'write' : 'read'} at ${hex(address)} while the QMI is in direct mode ` +
        '(DIRECT_CSR.EN): a bus fault on the chip (datasheet 12.14.5)');
    }

    const mirror = (address >>> 26) & 3; // 0 cached, 1 uncached, 2 maintenance, 3 uncached and untranslated
    if (mirror === 2) {
      if (write) {
        this.maintain(address);
      }

      return;
    }

    if ((address & 0x03000000) !== 0x01000000) {
      return; // window 0, the flash
    }

    const problems = this.problems(write);
    if (problems.length > 0) {
      throw new Error(`PSRAM ${write ? 'write' : 'read'} at ${hex(address)}, but ${problems.join('; ')}`);
    }

    if (write && mirror === 0) {
      this.dirty = true;
      if (this.cleanedCount > 0) {
        this.cleaned.fill(0);
        this.cleanedCount = 0;
      }
    }

    this.report();
  }

  // A write to the cache maintenance mirror: the 3 low bits are the operation (datasheet 4.4.1.1)
  maintain(address) {
    const offset = address & 0x03ffffff;
    const operation = offset & 7;
    const line = (offset >>> 3) & (CACHE_LINES - 1);
    if (operation === 1) {
      if (offset < QMI_SPACE && this.dirty) {
        throw new Error(`clean by set/way at ${hex(address)}, inside the QMI's addresses, while the cache holds PSRAM ` +
          'writes: the cleaned line would take that address as its tag (erratum RP2350-E11)');
      }

      if (this.cleaned[line] === 0) {
        this.cleaned[line] = 1;
        if (++this.cleanedCount === CACHE_LINES) {
          this.dirty = false;
        }
      }
    } else if (this.dirty && (operation === 0 || (operation === 2 && (offset & 0x03000000) === 0x01000000))) {
      throw new Error(`the XIP cache was invalidated (${operation === 0 ? 'by set/way' : 'by address'}, ${hex(address)}) ` +
        'while it held PSRAM writes not cleaned out: they would be lost');
    }
  }

  // The settings, printed at the first access that passes and whenever they change
  report() {
    const { timing, rcmd, wcmd } = this.m1;
    const writable = (this.xipCtrl.readUint32(0) & WRITABLE_M1) !== 0;
    const key = `${timing}/${rcmd}/${wcmd}/${writable}/${this.mcu.clkSys}`;
    if (key === this.printed) {
      return;
    }

    this.printed = key;
    const field = (at, bits) => (timing >>> at) & ((1 << bits) - 1);
    const clock = this.mcu.clkSys;
    const divisor = field(0, 8) || 256;
    const pagebreak = [0, 256, 1024, 4096][field(28, 2)];
    this.log(`PSRAM: QPI, window 1 reads 0x${(rcmd & 0xff).toString(16)} and writes 0x${(wcmd & 0xff).toString(16)} ` +
      `on four lines, SCK ${(clock / divisor / 1e6).toFixed(2)} MHz (CLKDIV ${divisor}, RXDELAY ${field(8, 3)}), CS1 low ` +
      `at most ${((field(17, 6) * 64) / clock * 1e6).toFixed(2)} us (MAX_SELECT ${field(17, 6)}) and high at least ` +
      `${((Math.ceil(divisor / 2) + field(12, 5)) / clock * 1e9).toFixed(1)} ns (MIN_DESELECT ${field(12, 5)}), page ` +
      `break ${pagebreak}, cooldown ${field(30, 2)}, ${writable ? 'writable' : 'read-only'}`);
  }
}
