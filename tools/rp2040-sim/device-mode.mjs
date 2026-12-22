// The I2C and SPI controllers of an RP2040 or RP2350 as the device of a bus (I2C target, SPI peripheral), which rp2040js
// and rp2350js do not have (theirs are the bus's controller only), and the wires between two simulated chips:
// two-chips.mjs uses it. Nothing here touches a run of run.mjs.
//
// Both are written from the RP2040 datasheet (release 14): 4.3 (DW_apb_i2c: 4.3.10.1, "Slave Mode Operation", and the
// registers of 4.3.17) and 4.4 (PL022: 4.4.3.10 to 4.4.3.13 and 4.4.4). They are models by the reader who wrote the
// driver, not measured on a chip: a run says that the driver and this reading of the datasheet agree, no more.
//
// What they do: the FIFOs and their interrupts as levels; a byte takes its 9 (I2C) or 8 (SPI) clocks of the controller's
// speed; the target holds SCL while RD_REQ waits for a byte and, with RX_FIFO_FULL_HLD_CTRL, while its receive FIFO is
// full; leftovers in the transmit FIFO at a read raise TX_ABRT; a START with SDA held low by a target in the middle of
// a byte does not get through. The PL022 takes frames only while selected and enabled, and only from a select that fell
// after it was enabled; it sends 0x00 when its FIFO is empty (the chip: undefined), and says when a byte is lost.
// RESETS resets the blocks, which rp2040js's does not.

const R = { DATA_CMD: 0x10, INTR_MASK: 0x30, RAW: 0x34, STAT: 0x2c, CLR_INTR: 0x40, CLR_RD_REQ: 0x50, CLR_TX_ABRT: 0x54,
  CLR_RX_DONE: 0x58, CLR_STOP_DET: 0x60, CLR_START_DET: 0x64, ENABLE: 0x6c, STATUS: 0x70, CLR_RESTART_DET: 0xa8 };
const RX_FULL = 1 << 2, RD_REQ = 1 << 5, TX_ABRT = 1 << 6, RX_DONE = 1 << 7, STOP_DET = 1 << 9, START_DET = 1 << 10,
  RESTART_DET = 1 << 12;
const FIRST_DATA_BYTE = 1 << 11;
const CON_MASTER = 1 << 0, CON_SLAVE_DISABLE = 1 << 6, CON_STOP_IF_ADDRESSED = 1 << 7, CON_RX_FULL_HOLDS = 1 << 9;

// A chip's I2C controller: its own (the bus's controller) until the program makes it a target.
export function targetMode(i2c, warn) {
  const own = { read: i2c.readUint32.bind(i2c), write: i2c.writeUint32.bind(i2c) };
  const t = { addressed: false, reading: false, wants: null, room: null, flags: 0, mask: 0, line: false, epoch: 0 };
  const isTarget = () => (i2c.control & (CON_MASTER | CON_SLAVE_DISABLE)) === 0;
  const enabled = () => isTarget() && (i2c.enable & 1) !== 0;
  const raw = () => t.flags | (i2c.rxFIFO.itemCount > i2c.rxThreshold ? RX_FULL : 0);

  // the interrupt line, a level: raised again as long as it is high when the core has left the handler (poll)
  const update = () => {
    const high = enabled() && (raw() & t.mask) !== 0;
    if (high !== t.line) {
      t.line = high;
      (i2c.rp2040 ?? i2c.rpchip).setInterrupt(i2c.irq, high);
    }
  };

  i2c.readUint32 = (offset) => {
    if (!isTarget()) {
      return own.read(offset);
    }

    const clear = (bits) => {
      const was = (t.flags & bits) !== 0 ? 1 : 0;
      t.flags &= ~bits;
      update();
      return was;
    };
    switch (offset) {
      case R.DATA_CMD: {
        const value = i2c.rxFIFO.pull();
        update();
        const room = t.room;
        t.room = null;
        room?.();
        return value;
      }
      case R.STAT: return raw() & t.mask;
      case R.INTR_MASK: return t.mask;
      case R.RAW: return raw();
      case R.CLR_INTR: return clear(~0);
      case R.CLR_RD_REQ: return clear(RD_REQ);
      case R.CLR_TX_ABRT: return clear(TX_ABRT);
      case R.CLR_RX_DONE: return clear(RX_DONE);
      case R.CLR_STOP_DET: return clear(STOP_DET);
      case R.CLR_START_DET: return clear(START_DET);
      case R.CLR_RESTART_DET: return clear(RESTART_DET);
      case R.STATUS: return (t.addressed ? 0x41 : 0) | (i2c.rxFIFO.empty ? 0 : 0x08) | (i2c.txFIFO.empty ? 0x04 : 0) | 0x02;
      default: return own.read(offset);
    }
  };

  i2c.writeUint32 = (offset, value) => {
    if (offset === R.INTR_MASK) {
      t.mask = value;
      if (isTarget()) {
        update();
        return;
      }
    }

    if (!isTarget()) {
      own.write(offset, value);
      return;
    }

    if (offset === R.DATA_CMD) {
      if ((t.flags & TX_ABRT) !== 0) {
        return; // the FIFO is held empty until the abort is cleared
      }

      i2c.txFIFO.push(value & 0xff);
      const wants = t.wants;
      t.wants = null;
      wants?.();
    } else if (offset === R.ENABLE) {
      i2c.enable = value;
      if ((value & 1) === 0) {
        i2c.txFIFO.reset();
        i2c.rxFIFO.reset();
        t.addressed = false;
      }

      update();
    } else {
      own.write(offset, value);
    }
  };

  return {
    poll() {
      if (t.line) {
        (i2c.rp2040 ?? i2c.rpchip).setInterrupt(i2c.irq, true);
      }
    },
    // RESETS: the block as at power-up
    reset() {
      t.epoch++;
      Object.assign(t, { addressed: false, reading: false, wants: null, flags: 0, mask: 0 });
      const room = t.room;
      t.room = null;
      room?.();
      update();
      i2c.rxFIFO.reset();
      i2c.txFIFO.reset();
      Object.assign(i2c, { control: CON_SLAVE_DISABLE | (1 << 5) | (2 << 1) | CON_MASTER, enable: 0, intRaw: 0, intEnable: 0,
        state: 0, busy: false, stop: false, pendingRestart: false, slaveAddress: 0x55 });
    },
    get epoch() {
      return t.epoch;
    },
    // what the target does to the bus
    holds: () => enabled() && (t.wants !== null || t.room !== null),
    sdaLow: () => enabled() && t.sending !== undefined && (t.sending & 0x80) === 0,
    start(restart) {
      t.sending = undefined;
      if (!enabled()) {
        return;
      }

      if (restart && t.addressed) {
        t.flags |= RESTART_DET;
      }

      t.flags |= START_DET;
      t.addressed = false;
      update();
    },
    address(address, reading) {
      if (!enabled() || (i2c.slaveAddress & 0x7f) !== address) {
        return false;
      }

      Object.assign(t, { addressed: true, reading, first: true });
      if (reading && !i2c.txFIFO.empty) {
        warn(`I2C target: ${i2c.txFIFO.itemCount} bytes left in the transmit FIFO at a read: TX_ABRT`);
        i2c.txFIFO.reset();
        t.flags |= TX_ABRT;
      }

      if (reading) {
        this.request();
      }

      return true;
    },
    request() {
      if (i2c.txFIFO.empty) {
        t.flags |= RD_REQ;
        update();
      }
    },
    // the controller's byte has been clocked: acknowledged once it is in the FIFO, which may hold the clock
    write(value, done) {
      if (!enabled()) {
        done(false);
        return;
      }

      const store = () => {
        i2c.rxFIFO.push(value | (t.first ? FIRST_DATA_BYTE : 0));
        t.first = false;
        update();
        done(true);
      };
      if (!i2c.rxFIFO.full) {
        store();
      } else if ((i2c.control & CON_RX_FULL_HOLDS) !== 0) {
        t.room = () => (i2c.rxFIFO.full ? undefined : store());
      } else {
        warn('I2C target: a byte lost, the receive FIFO was full');
        done(true);
      }
    },
    // the controller wants a byte: given once there is one
    read(done) {
      const give = () => done(t.sending = enabled() ? i2c.txFIFO.pull() & 0xff : 0xff);
      if (enabled() && i2c.txFIFO.empty) {
        t.wants = give;
      } else {
        give();
      }
    },
    // the byte's ninth clock: the controller wants another, or not
    acknowledged(more) {
      t.sending = undefined;
      if (!enabled()) {
        return;
      }

      if (more) {
        this.request();
      } else {
        t.flags |= RX_DONE;
        update();
      }
    },
    stop() {
      t.sending = undefined;
      if (enabled() && (t.addressed || (i2c.control & CON_STOP_IF_ADDRESSED) === 0)) {
        t.flags |= STOP_DET;
      }

      t.addressed = false;
      update();
    },
  };
}

// The first chip's I2C controller wired to the second's target: its callbacks (rp2040js's), each after its bits' time, and
// once the target lets go of the clock.
export function wireI2c(controller, own, target, alarm, bitNanos, log) {
  let transfer = null;
  const ended = () => {
    if (transfer !== null) {
      log(transfer);
      transfer = null;
    }
  };
  // a step of the bus after some bits, unless the controller has been reset meanwhile
  const later = (bits, step) => {
    const epoch = own.epoch;
    alarm(bits * bitNanos(), () => {
      if (epoch === own.epoch) {
        step();
      }
    });
  };
  // the bus free for the controller's edge: SCL let go, and SDA for a START
  const whenFree = (start, step) => {
    if (target.holds() || (start && target.sdaLow())) {
      later(1, () => whenFree(start, step));
    } else {
      step();
    }
  };

  controller.onStart = (restart) => later(1, () => whenFree(true, () => {
    if (!restart) {
      ended();
    }

    target.start(restart);
    controller.completeStart();
  }));
  controller.onConnect = (address, mode) => later(9, () => whenFree(false, () => {
    const answered = target.address(address, mode === 1);
    transfer = `${transfer === null ? '' : `${transfer}, `}0x${address.toString(16)} ${mode === 1 ? 'read' : 'write'}` +
      `${answered ? '' : ' (no answer)'}`;
    controller.completeConnect(answered);
  }));
  controller.onWriteByte = (value) => whenFree(false, () => later(9, () => {
    const epoch = own.epoch;
    target.write(value, (taken) => {
      if (epoch === own.epoch) {
        transfer += ` ${value.toString(16).padStart(2, '0')}`;
        controller.completeWrite(taken);
      }
    });
  }));
  controller.onReadByte = (more) => {
    const epoch = own.epoch;
    target.read((value) => {
      if (epoch !== own.epoch) {
        return; // the controller gave up: the target has its first bit on SDA, and nobody clocks it
      }

      later(9, () => {
        transfer += ` ${value.toString(16).padStart(2, '0')}`;
        target.acknowledged(more);
        controller.completeRead(value);
      });
    });
  };
  controller.onStop = () => later(1, () => whenFree(false, () => {
    target.stop();
    ended();
    controller.completeStop();
  }));
}

const S = { CR0: 0x00, CR1: 0x04, DR: 0x08, ICR: 0x20 };
const CR0_CPOL = 1 << 6, CR0_CPHA = 1 << 7, CR1_ENABLE = 1 << 1, CR1_SLAVE = 1 << 2;

const modeOf = (spi) => (spi.control0 & CR0_CPOL ? 2 : 0) + (spi.control0 & CR0_CPHA ? 1 : 0);

// A chip's SPI controller: its own until the program makes it a peripheral, whose select pin select() reads.
export function peripheralMode(spi, warn) {
  const own = { write: spi.writeUint32.bind(spi) };
  const p = { selected: false, ready: false, line: false };
  const chip = spi.rp2040 ?? spi.rpchip;
  const isPeripheral = () => (spi.control1 & CR1_SLAVE) !== 0;
  const enabled = () => isPeripheral() && (spi.control1 & CR1_ENABLE) !== 0;

  spi.writeUint32 = (offset, value) => {
    if (offset === S.DR && isPeripheral()) {
      if (!spi.txFIFO.full) {
        spi.txFIFO.push(value & 0xff);
        spi.fifosUpdated();
      }

      return;
    }

    own.write(offset, value);
    if (offset === S.CR1 && !enabled()) {
      p.ready = false;
    }
  };

  return {
    poll() {
      if (spi.intStatus !== 0) {
        chip.setInterrupt(spi.irq, true);
      }
    },
    reset() {
      spi.rxFIFO.reset();
      spi.txFIFO.reset();
      Object.assign(spi, { busy: false, control0: 0, control1: 0, dmaControl: 0, clockDivisor: 0, intRaw: 0, intEnable: 0 });
      p.ready = false;
      chip.setInterrupt(spi.irq, false);
    },
    select(low) {
      if (low && !p.selected) {
        p.ready = enabled();
        if (!p.ready) {
          warn('SPI peripheral: selected before it was ready');
        }
      }

      p.selected = low;
    },
    // a frame of the controller's: what goes out from its start, and what is taken at its end
    begin(mode) {
      if (!enabled() || !p.selected || !p.ready) {
        return p.selected ? 0x5a : 0xff; // bits of a frame it joined in the middle; or its TX not looked at
      }

      if (mode !== modeOf(spi)) {
        warn(`SPI peripheral: in mode ${modeOf(spi)}, the controller in mode ${mode}`);
      }

      if (spi.txFIFO.empty) {
        warn('SPI peripheral: its transmit FIFO was empty');
        return 0x00;
      }

      const value = spi.txFIFO.pull();
      spi.fifosUpdated();
      return value;
    },
    end(value) {
      if (!enabled() || !p.selected) {
        return;
      }

      if (spi.rxFIFO.full) {
        warn('SPI peripheral: a byte lost, the receive FIFO was full');
        spi.intRaw |= 1;
        spi.checkInterrupts();
      } else {
        spi.rxFIFO.push(p.ready ? value : 0x5a);
        spi.fifosUpdated();
      }
    },
  };
}

// A chip's SPI controller as wireSpi takes it: its mode, a bit's time, and the byte's two callbacks.
export function spiController(spi, clkPeri) {
  return {
    mode: () => modeOf(spi),
    bitNanos: () => (spi.clockDivisor * (1 + ((spi.control0 >> 8) & 0xff)) * 1e9) / clkPeri(),
    set onTransmit(callback) {
      spi.onTransmit = callback;
    },
    completeTransmit: (value) => spi.completeTransmit(value),
  };
}

// The first chip's SPI controller wired to the second's peripheral. The last bit is sampled half a clock before the
// byte's end, where the next may begin at once: all the time a peripheral with no FIFO has for its next byte.
export function wireSpi(controller, peripheral, alarm) {
  controller.onTransmit = (value) => {
    const bit = controller.bitNanos();
    const out = peripheral.begin(controller.mode());
    alarm(7.5 * bit, () => {
      peripheral.end(value);
      alarm(0.5 * bit, () => controller.completeTransmit(out));
    });
  };
}

// RESETS (its block's readUint32 and writeUint32): each block it takes into reset is reset; blocks: bit -> reset().
export function resetBlocks(resets, blocks) {
  const write = resets.writeUint32.bind(resets);
  resets.writeUint32 = (offset, value) => {
    const before = resets.reset;
    write(offset, value);
    for (const [bit, reset] of blocks) {
      if (offset === 0 && (value & (1 << bit)) !== 0 && (before & (1 << bit)) === 0) {
        reset();
      }
    }
  };
}
