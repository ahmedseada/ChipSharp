// The ATmega32U4's USB device controller and the PLL that clocks it, modelled far enough to run a CDC serial port end to
// end in avr8js, and a USB host that drives it: enumeration, the console's bytes, text typed into it, and the
// 1200-baud touch. For tools/avr-sim/run.mjs's --chip atmega32u4.
//
// The registers and what each bit does are the datasheet's (ATmega16U4/32U4, Atmel-7766J 04/2016: 6.11.5-6.11.6 the PLL,
// 21.13 and 22.18 the USB registers, 22.2-22.17 the device's operation), cross-checked against the code that runs on
// real boards: Arduino's ArduinoCore-avr (cores/arduino/USBCore.cpp, CDC.cpp, USBAPI.h) and LUFA
// (LUFA/Drivers/USB/Core/AVR8: Endpoint_AVR8.h/.c, USBController_AVR8.c, Device_AVR8.h, DeviceStandardReq.c). Where the
// datasheet leaves a behaviour open, the one those stacks rely on is modelled, and named.
//
// The device (DS 22):
//   PLLCSR, PLLFRQ    PLLE starts the PLL, PLOCK comes LOCK_US later; the USB clock is 48 MHz only with PINDIV set (16 MHz
//                     in, divided by 2) and PLLFRQ's PDIV 0100 with PLLUSB 0, or PDIV 1010 (96 MHz) with PLLUSB 1
//   UHWCON, USBCON    UVREGE; USBE (0 resets the controller: every USB register to its reset value), FRZCLK, OTGPADE
//   USBSTA            VBUS, with the VBUS pad on (OTGPADE)
//   UDCON             DETACH (reset 1); attached while USBE, the clock on (FRZCLK 0), the PLL locked, DETACH 0
//   UDINT, UDIEN      SUSPI, SOFI, EORSTI, WAKEUPI, EORSMI, UPRSMI, cleared by writing 0 (writing 1 does nothing): the
//                     USB_GEN interrupt (vector 11, word address 0x14) while one is set with its enable
//   UDADDR            UADD, and ADDEN, which hardware clears; the host talks to address UADD only with ADDEN set.
//                     "ADDEN and UADD shall not be written at the same time" (DS 22.7): a write of both with ADDEN set
//                     while UADD changes is reported
//   UDFNUML, UDFNUMH  the frame number, one more each start of frame
//   UENUM             the endpoint the registers below are (0-6)
//   UERST             EPRSTn empties endpoint n's banks and resets its UEINTX, UESTA0X and UESTA1X (not its data toggle)
//   UECONX            EPEN (0 resets the endpoint and its data toggle), STALLRQ, STALLRQC, RSTDT
//   UECFG0X, UECFG1X  type and direction; size, banks and ALLOC: CFGOK when it fits (endpoint 0: 64 bytes and one bank,
//                     endpoint 1: 256 and two, the others 64 and two; 832 bytes in all). An endpoint allocated while a
//                     higher one is (the memory is allocated from endpoint 0 up: DS 21.9) is reported
//   UESTA0X, UESTA1X  CFGOK, DTSEQ, NBUSYBK; CTRLDIR, CURRBK
//   UEINTX            FIFOCON, NAKINI, RWAL, NAKOUTI, RXSTPI, RXOUTI/KILLBK, STALLEDI, TXINI: a flag is cleared by
//                     writing 0 while it is set (a write is weighed against the flags as they were); FIFOCON written 0
//                     sends an IN bank or frees an OUT one; KILLBK written 1 on an IN endpoint kills the last bank written,
//                     which is reported (a program clears TXINI and FIFOCON on an IN endpoint with bit 2 at 0, as
//                     Arduino's ReleaseTX, 0x3A, does). The control endpoint (DS 22.12): one bank for SETUP, OUT and IN;
//                     RXSTPI when a SETUP is in it (which clears every other flag and the bank, and the stall), RXOUTI
//                     when an OUT is, TXINI while the bank is free; TXINI cleared sends what was written (an empty
//                     packet when nothing was); an OUT in the status stage drops what was written (DS 22.12.2)
//   UEIENX, UEINT     the interrupt enables of each endpoint, and which endpoints ask: USB_COM (vector 12, 0x16)
//   UEDATX, UEBCLX    the bank's bytes, one at a time, and how many there are; a read of an empty bank, or a write into a
//                     full one, is reported
//   data toggles      each bulk and interrupt endpoint's, the device's and the host's: an OUT with the wrong one is
//                     acknowledged and dropped, an IN with the wrong one dropped by the host, both reported
//
// The host: 100 ms after the device attaches, a bus reset (EORSTI), then frames every millisecond (SOFI), and the
// enumeration Windows does: GET_DESCRIPTOR of the device (64 bytes asked), SET_ADDRESS 5, GET_DESCRIPTOR of the device
// (18), of the configuration (9, then its total), of strings 0, 2 and 1, SET_CONFIGURATION 1; then the CDC ACM function
// is found from the descriptors (its interface association, the communications and data interfaces, the bulk IN and OUT
// endpoints) and the port opened as a terminal opens it: SET_LINE_CODING 115200 8N1, SET_CONTROL_LINE_STATE DTR and RTS.
// While the port is open the bulk IN endpoint is read every frame (the console), and text to send goes out over the
// bulk OUT one, 64 bytes a packet, as it is taken. The 1200-baud touch (as PlatformIO's and the Arduino IDE's): the port
// at 1200 baud with DTR on, then DTR off. Control transfers wait for the device (it NAKs until its interrupt has
// answered); each transaction is one bus step, BUS_STEP_US apart.
//
// What it leaves out, which the console and the reset do not need: the bus's electrical side and its timing within a
// frame (one transaction a bus step, never two at once), low speed, suspend and resume (the host never suspends the
// bus), remote wake-up, isochronous endpoints, the interrupt endpoint's notifications (the host never reads endpoint
// 1: the device never sends any), more than one configuration, the bus's bandwidth (a bulk transaction may come each
// bus step), the OTG and host parts of the controller, CRC errors, and the first NAK of the status stage (DS 22.12.2).

const LOCK_US = 100; // the PLL's lock time here (DS 6.11.5: "about several ms" on the chip; any wait for PLOCK works)
const BUS_STEP_US = 20; // a transaction every 20 microseconds
const ATTACH_MS = 100; // the host's wait after the attach (USB 2.0 7.1.7.3: at least 100 ms)
const RESET_MS = 10; // the bus reset (USB 2.0 7.1.7.5: at least 10 ms)
const RESET_RECOVERY_MS = 10; // after the bus reset (USB 2.0 7.1.7.5: TRSTRCY)
const ADDRESS_RECOVERY_MS = 2; // after SET_ADDRESS (USB 2.0 9.2.6.3)
const TRANSFER_LIMIT_MS = 500; // a control transfer that takes longer is an error
const DEVICE_ADDRESS = 5;

// Registers (data addresses).
const PLLCSR = 0x49;
const PLLFRQ = 0x52;
const UHWCON = 0xd7;
const USBCON = 0xd8;
const USBSTA = 0xd9;
const USBINT = 0xda;
const UDCON = 0xe0;
const UDINT = 0xe1;
const UDIEN = 0xe2;
const UDADDR = 0xe3;
const UDFNUML = 0xe4;
const UDFNUMH = 0xe5;
const UDMFN = 0xe6;
const UEINTX = 0xe8;
const UENUM = 0xe9;
const UERST = 0xea;
const UECONX = 0xeb;
const UECFG0X = 0xec;
const UECFG1X = 0xed;
const UESTA0X = 0xee;
const UESTA1X = 0xef;
const UEIENX = 0xf0;
const UEDATX = 0xf1;
const UEBCLX = 0xf2;
const UEBCHX = 0xf3;
const UEINT = 0xf4;

// Bits.
const PLOCK = 0x01;
const PLLE = 0x02;
const PINDIV = 0x10;
const USBE = 0x80;
const FRZCLK = 0x20;
const OTGPADE = 0x10;
const UVREGE = 0x01;
const DETACH = 0x01;
const LSM = 0x04;
const SOFI = 0x04;
const EORSTI = 0x08;
const ADDEN = 0x80;
const FIFOCON = 0x80;
const NAKINI = 0x40;
const RWAL = 0x20;
const NAKOUTI = 0x10;
const RXSTPI = 0x08;
const RXOUTI = 0x04;
const STALLEDI = 0x02;
const TXINI = 0x01;
const TXINE = 0x01;
const STALLEDE = 0x02;
const RXOUTE = 0x04;
const RXSTPE = 0x08;
const NAKOUTE = 0x10;
const NAKINE = 0x40;
const STALLRQ = 0x20;
const STALLRQC = 0x10;
const RSTDT = 0x08;
const EPEN = 0x01;
const ALLOC = 0x02;
const CFGOK = 0x80;

const USB_GEN = { address: 0x14, flagRegister: UDINT, flagMask: 0, enableRegister: UDIEN, enableMask: 0, constant: true };
const USB_COM = { address: 0x16, flagRegister: UEINT, flagMask: 0, enableRegister: UEINT, enableMask: 0, constant: true };

const ENDPOINTS = 7;
const DPRAM = 832;

const REQUESTS = {
  0: 'GET_STATUS', 1: 'CLEAR_FEATURE', 3: 'SET_FEATURE', 5: 'SET_ADDRESS', 6: 'GET_DESCRIPTOR', 8: 'GET_CONFIGURATION',
  9: 'SET_CONFIGURATION', 10: 'GET_INTERFACE', 11: 'SET_INTERFACE', 0x20: 'SET_LINE_CODING', 0x21: 'GET_LINE_CODING',
  0x22: 'SET_CONTROL_LINE_STATE', 0x23: 'SEND_BREAK',
};

const hex2 = (value) => value.toString(16).padStart(2, '0');
const hex4 = (value) => value.toString(16).padStart(4, '0');

// One endpoint of the device: its configuration, its banks, its flags.
class Endpoint {
  constructor(number) {
    this.number = number;
    this.cfg0 = 0;
    this.cfg1 = 0;
    this.enabled = false;
    this.allocated = false;
    this.cfgok = false;
    this.ienx = 0;
    this.stall = false;
    this.reset();
  }

  get type() {
    return this.cfg0 >> 6; // 0 control, 1 isochronous, 2 bulk, 3 interrupt
  }

  get isIn() {
    return this.type !== 0 && (this.cfg0 & 1) !== 0;
  }

  get size() {
    return 8 << ((this.cfg1 >> 4) & 7);
  }

  get bankCount() {
    return ((this.cfg1 >> 2) & 3) + 1;
  }

  // Empties the banks and resets the flags (an endpoint reset, DS 22.3): the data toggle stays.
  reset() {
    // the control endpoint's one bank: 'free', 'setup' (a SETUP to read), 'out' (an OUT to read), 'in' (an IN to send)
    this.control = { state: 'free', bytes: [], read: 0 };
    // a bulk or interrupt endpoint's banks: an IN bank is 'cpu' (being filled) or 'host' (sent, waiting for the host); an
    // OUT bank is 'host' (empty, the host's) or 'cpu' (full, to read)
    this.banks = [];
    this.cpuBank = 0;
    this.hostBank = 0;
    this.flags = 0; // TXINI, RXOUTI, RXSTPI, NAKINI, NAKOUTI, STALLEDI as the hardware set them
    this.lastWritten = null; // the IN bank written last, for KILLBK
    if (this.toggle === undefined) {
      this.toggle = 0;
    }
  }

  // The banks as the configuration has them, each empty, the first the CPU's.
  makeBanks() {
    this.banks = Array.from({ length: this.bankCount }, () => ({ state: this.isIn ? 'cpu' : 'host', bytes: [], read: 0 }));
    this.cpuBank = 0;
    this.hostBank = 0;
    this.flags = this.isIn ? TXINI : 0;
  }
}

export class Usb32u4 {
  // cpu: avr8js's CPU; clockHz; print(text): a line with the time; report(text): a fault, printed as "USB error: ...";
  // options: { host: true, open: ms or null (open the port once configured, or at that time), sends: [{ bytes, at }],
  // ports: [{ baud, dtr, at }] (SET_LINE_CODING and SET_CONTROL_LINE_STATE at a time), onConsole(bytes) }
  constructor(cpu, clockHz, print, options) {
    this.cpu = cpu;
    this.clockHz = clockHz;
    this.print = print;
    this.options = options;
    this.errors = 0;
    this.endpoints = Array.from({ length: ENDPOINTS }, (_, n) => new Endpoint(n));
    this.consoleLine = [];
    this.consoleBytes = [];
    this.pllLockAt = null;
    this.resetController();
    cpu.data[USBCON] = FRZCLK;
    cpu.data[PLLFRQ] = 0x04;
    this.host = { state: 'detached', address: 0, toggles: {}, queue: [], transfer: null, open: false, sendQueue: [] };
    this.hook();
    this.step = () => this.busStep();
    this.frame = () => this.startOfFrame();
    cpu.addClockEvent(this.step, this.cycles(BUS_STEP_US));
  }

  cycles(microseconds) {
    return Math.max(1, Math.round((microseconds * this.clockHz) / 1e6));
  }

  error(text) {
    this.errors++;
    this.print(`USB error: ${text}`);
  }

  // USBE cleared, or start-up: every USB device register to its reset value (DS 22.2).
  resetController() {
    const { data } = this.cpu;
    data[UDCON] = DETACH;
    data[UDINT] = 0;
    data[UDIEN] = 0;
    data[UDADDR] = 0;
    data[UDFNUML] = 0;
    data[UDFNUMH] = 0;
    data[UENUM] = 0;
    for (const endpoint of this.endpoints) {
      endpoint.cfg0 = 0;
      endpoint.cfg1 = 0;
      endpoint.enabled = false;
      endpoint.allocated = false;
      endpoint.cfgok = false;
      endpoint.ienx = 0;
      endpoint.stall = false;
      endpoint.toggle = 0;
      endpoint.reset();
    }

    this.frameNumber = 0;
  }

  get selected() {
    return this.endpoints[this.cpu.data[UENUM] & 7] ?? this.endpoints[0];
  }

  get pllLocked() {
    return (this.cpu.data[PLLCSR] & PLLE) !== 0 && this.pllLockAt !== null && this.cpu.cycles >= this.pllLockAt;
  }

  // 48 MHz for the controller: PINDIV with a 16 MHz clock, and PLLFRQ's PDIV 0100 (48 MHz, PLLUSB 0) or 1010 (96 MHz,
  // PLLUSB 1) (DS 6.11.6).
  get usbClockOk() {
    const frq = this.cpu.data[PLLFRQ];
    const pdiv = frq & 0x0f;
    const pllusb = (frq & 0x40) !== 0;
    const input = (this.cpu.data[PLLCSR] & PINDIV) !== 0 ? this.clockHz / 2 : this.clockHz;
    return input === 8e6 && (frq & 0x80) === 0 && ((pdiv === 4 && !pllusb) || (pdiv === 10 && pllusb));
  }

  get attached() {
    const { data } = this.cpu;
    return (data[USBCON] & USBE) !== 0 && (data[USBCON] & FRZCLK) === 0 && this.pllLocked && this.usbClockOk
      && (data[UDCON] & DETACH) === 0;
  }

  // ---- The registers ---------------------------------------------------------------------------------------------

  hook() {
    const { cpu } = this;
    const write = (address, handler) => {
      cpu.writeHooks[address] = (value) => {
        handler(value & 0xff);
        this.update();
        return true;
      };
    };
    const read = (address, handler) => {
      cpu.readHooks[address] = () => handler();
    };

    write(PLLCSR, (value) => {
      const before = cpu.data[PLLCSR];
      cpu.data[PLLCSR] = value & (PINDIV | PLLE);
      if ((value & PLLE) && !(before & PLLE)) {
        this.pllLockAt = cpu.cycles + this.cycles(LOCK_US);
        cpu.addClockEvent(() => this.update(), this.cycles(LOCK_US) + 1);
      } else if (!(value & PLLE)) {
        this.pllLockAt = null;
      }
    });
    read(PLLCSR, () => (cpu.data[PLLCSR] & (PINDIV | PLLE)) | (this.pllLocked ? PLOCK : 0));
    write(PLLFRQ, (value) => {
      cpu.data[PLLFRQ] = value;
    });
    write(UHWCON, (value) => {
      cpu.data[UHWCON] = value & UVREGE;
    });
    write(USBCON, (value) => {
      const before = cpu.data[USBCON];
      cpu.data[USBCON] = value & (USBE | FRZCLK | OTGPADE | 0x01);
      if (!(value & USBE)) {
        if (before & USBE) {
          this.resetController();
        }
      }
    });
    read(USBSTA, () => ((cpu.data[USBCON] & OTGPADE) && this.options.host !== false ? 0x01 : 0) | 0x02);
    write(USBSTA, () => {});
    write(USBINT, (value) => {
      cpu.data[USBINT] &= value;
    });
    write(UDCON, (value) => {
      if (!(cpu.data[USBCON] & USBE)) {
        return;
      }

      if (value & LSM) {
        this.error('UDCON: LSM set, low speed; the host is a full-speed one');
      }

      cpu.data[UDCON] = (cpu.data[UDCON] & 0x02) | (value & 0x0d) | (value & 0x02);
    });
    write(UDINT, (value) => {
      if (value & 0x82) {
        this.error(`UDINT written 0x${hex2(value)}: bits 7 and 1 are reserved ("do not set")`);
      }

      cpu.data[UDINT] &= value | 0x82;
    });
    write(UDIEN, (value) => {
      cpu.data[UDIEN] = value & 0x7d;
    });
    write(UDADDR, (value) => {
      const before = cpu.data[UDADDR];
      if ((value & ADDEN) && (value & 0x7f) !== (before & 0x7f)) {
        this.error(`UDADDR written 0x${hex2(value)}: UADD and ADDEN at once ("ADDEN and UADD shall not be written at ` +
          'the same time", DS 22.7)');
      }

      // ADDEN: set by software, cleared by hardware only (DS 22.18.1)
      cpu.data[UDADDR] = (value & 0x7f) | ((value | before) & ADDEN);
    });
    read(UDFNUML, () => this.frameNumber & 0xff);
    read(UDFNUMH, () => (this.frameNumber >> 8) & 0x07);
    read(UDMFN, () => 0);
    write(UENUM, (value) => {
      if ((value & 7) === 7) {
        this.error('UENUM written 7, which is forbidden');
      }

      cpu.data[UENUM] = value & 7;
    });
    write(UERST, (value) => {
      for (let n = 0; n < ENDPOINTS; n++) {
        if (value & (1 << n)) {
          const endpoint = this.endpoints[n];
          endpoint.reset();
          if (endpoint.allocated) {
            endpoint.makeBanks();
          }
        }
      }

      cpu.data[UERST] = value & 0x7f;
    });
    write(UECONX, (value) => {
      const endpoint = this.selected;
      if (value & STALLRQC) {
        endpoint.stall = false;
      }

      if (value & STALLRQ) {
        endpoint.stall = true;
      }

      if (value & RSTDT) {
        endpoint.toggle = 0;
      }

      const enable = (value & EPEN) !== 0;
      if (!enable && endpoint.enabled) {
        endpoint.toggle = 0; // "A clear of EPEN acts as an endpoint reset ... It resets the data toggle field" (DS 22.6)
        endpoint.reset();
      }

      endpoint.enabled = enable;
    });
    read(UECONX, () => (this.selected.enabled ? EPEN : 0) | (this.selected.stall ? STALLRQ : 0));
    write(UECFG0X, (value) => {
      this.selected.cfg0 = value & 0xc1;
    });
    read(UECFG0X, () => this.selected.cfg0);
    write(UECFG1X, (value) => this.configure(this.selected, value & 0x7e));
    read(UECFG1X, () => this.selected.cfg1);
    read(UESTA0X, () => {
      const endpoint = this.selected;
      const busy = endpoint.banks.filter((bank) => (endpoint.isIn ? bank.state === 'host' : bank.state === 'cpu')).length;
      return (endpoint.cfgok ? CFGOK : 0) | ((endpoint.toggle & 1) << 2) | busy;
    });
    write(UESTA0X, () => {});
    read(UESTA1X, () => {
      const endpoint = this.selected;
      return (endpoint.number === 0 && this.ctrlDirIn ? 0x04 : 0) | (endpoint.cpuBank & 3);
    });
    write(UEIENX, (value) => {
      this.selected.ienx = value & 0xdf;
    });
    read(UEIENX, () => this.selected.ienx);
    read(UEINTX, () => this.ueintx(this.selected));
    write(UEINTX, (value) => this.writeUeintx(this.selected, value));
    read(UEDATX, () => this.readData(this.selected));
    write(UEDATX, (value) => this.writeData(this.selected, value));
    read(UEBCLX, () => this.byteCount(this.selected) & 0xff);
    read(UEBCHX, () => (this.byteCount(this.selected) >> 8) & 0x07);
    read(UEINT, () => this.ueint());
  }

  // UECFG1X with ALLOC: the endpoint's memory, CFGOK when it fits (DS 21.9, 22.6, 22.18.2).
  configure(endpoint, value) {
    endpoint.cfg1 = value;
    if (!(value & ALLOC)) {
      endpoint.allocated = false;
      endpoint.cfgok = false;
      return;
    }

    const higher = this.endpoints.find((other) => other.number > endpoint.number && other.allocated);
    if (higher !== undefined && !endpoint.allocated) {
      this.error(`endpoint ${endpoint.number} allocated after endpoint ${higher.number}: the memory is allocated from ` +
        'endpoint 0 up (DS 21.9), so the higher one\'s moves');
    }

    const size = endpoint.size;
    const banks = endpoint.bankCount;
    const most = endpoint.number === 0 ? 64 : endpoint.number === 1 ? 256 : 64;
    const others = this.endpoints.filter((other) => other !== endpoint && other.allocated)
      .reduce((sum, other) => sum + other.size * other.bankCount, 0);
    endpoint.allocated = true;
    endpoint.cfgok = size <= most && banks <= (endpoint.number === 0 ? 1 : 2) && ((value >> 2) & 3) < 2
      && others + size * banks <= DPRAM;
    if (!endpoint.cfgok) {
      this.error(`endpoint ${endpoint.number}: ${size} bytes in ${banks} banks do not fit (CFGOK 0)`);
    }

    if (endpoint.type === 0) {
      endpoint.control = { state: 'free', bytes: [], read: 0 };
    } else {
      endpoint.makeBanks();
    }
  }

  // UEINTX as the CPU reads it.
  ueintx(endpoint) {
    if (endpoint.type === 0) {
      const { state } = endpoint.control;
      return (endpoint.flags & (RXSTPI | RXOUTI | NAKINI | NAKOUTI | STALLEDI)) | (state === 'free' ? TXINI : 0);
    }

    const bank = endpoint.banks[endpoint.cpuBank];
    if (bank === undefined) {
      return endpoint.flags & (NAKINI | NAKOUTI | STALLEDI);
    }

    const mine = bank.state === 'cpu';
    const rwal = endpoint.stall ? false : endpoint.isIn ? mine && bank.bytes.length < endpoint.size
      : mine && bank.read < bank.bytes.length;
    return endpoint.flags | (mine ? FIFOCON : 0) | (rwal ? RWAL : 0);
  }

  // UEINTX written: each flag set before and written 0 is cleared, and does what clearing it does.
  writeUeintx(endpoint, value) {
    const before = this.ueintx(endpoint);
    const cleared = before & ~value;
    endpoint.flags &= ~(cleared & (NAKINI | NAKOUTI | STALLEDI));
    if (endpoint.type === 0) {
      const { control } = endpoint;
      if (cleared & RXSTPI) {
        endpoint.flags &= ~RXSTPI;
        if (control.state === 'setup') {
          control.state = 'free';
          control.bytes = [];
          control.read = 0;
        }
      }

      if (cleared & RXOUTI) {
        endpoint.flags &= ~RXOUTI;
        if (control.state === 'out') {
          control.state = 'free';
          control.bytes = [];
          control.read = 0;
        }
      }

      if ((cleared & TXINI) && control.state === 'free') {
        control.state = 'in'; // what was written goes at the next IN (an empty packet when nothing was)
      }

      return;
    }

    if (endpoint.isIn) {
      if (value & RXOUTI) {
        // bit 2 is KILLBK on an IN endpoint: a 1 kills the last bank written (DS 22.18.2)
        this.error(`UEINTX written 0x${hex2(value)} on IN endpoint ${endpoint.number}: KILLBK (bit 2) set, which kills ` +
          'the last bank written');
        const killed = endpoint.lastWritten;
        if (killed !== null && killed.state === 'host') {
          killed.state = 'cpu';
          killed.bytes = [];
        }
      }

      endpoint.flags &= ~(cleared & TXINI);
      if (cleared & FIFOCON) {
        const bank = endpoint.banks[endpoint.cpuBank];
        bank.state = 'host';
        endpoint.lastWritten = bank;
        endpoint.cpuBank = (endpoint.cpuBank + 1) % endpoint.banks.length;
        if (endpoint.banks[endpoint.cpuBank].state === 'cpu') {
          endpoint.flags |= TXINI;
        }
      }

      return;
    }

    endpoint.flags &= ~(cleared & RXOUTI);
    if (cleared & FIFOCON) {
      const bank = endpoint.banks[endpoint.cpuBank];
      bank.state = 'host';
      bank.bytes = [];
      bank.read = 0;
      endpoint.cpuBank = (endpoint.cpuBank + 1) % endpoint.banks.length;
      if (endpoint.banks[endpoint.cpuBank].state === 'cpu') {
        endpoint.flags |= RXOUTI;
      }
    }
  }

  readData(endpoint) {
    const bank = endpoint.type === 0 ? endpoint.control : endpoint.banks[endpoint.cpuBank];
    const readable = endpoint.type === 0 ? bank.state === 'setup' || bank.state === 'out'
      : bank !== undefined && bank.state === 'cpu' && !endpoint.isIn;
    if (!readable || bank.read >= bank.bytes.length) {
      this.error(`UEDATX read on endpoint ${endpoint.number} with no byte in its bank`);
      return 0;
    }

    return bank.bytes[bank.read++];
  }

  writeData(endpoint, value) {
    const bank = endpoint.type === 0 ? endpoint.control : endpoint.banks[endpoint.cpuBank];
    const writable = endpoint.type === 0 ? bank.state === 'free'
      : bank !== undefined && bank.state === 'cpu' && endpoint.isIn && bank.bytes.length < endpoint.size;
    if (!writable || bank.bytes.length >= endpoint.size) {
      this.error(`UEDATX written on endpoint ${endpoint.number} with no room in its bank`);
      return;
    }

    bank.bytes.push(value);
  }

  byteCount(endpoint) {
    const bank = endpoint.type === 0 ? endpoint.control : endpoint.banks[endpoint.cpuBank];
    if (bank === undefined) {
      return 0;
    }

    return endpoint.isIn || (endpoint.type === 0 && bank.state === 'free') ? bank.bytes.length : bank.bytes.length - bank.read;
  }

  // Which endpoints ask for an interrupt (UEINT): a flag with its enable.
  ueint() {
    let bits = 0;
    for (const endpoint of this.endpoints) {
      const flags = this.ueintx(endpoint);
      const { ienx } = endpoint;
      if (((flags & TXINI) && (ienx & TXINE)) || ((flags & RXOUTI) && (ienx & RXOUTE))
        || ((flags & RXSTPI) && (ienx & RXSTPE)) || ((flags & STALLEDI) && (ienx & STALLEDE))
        || ((flags & NAKOUTI) && (ienx & NAKOUTE)) || ((flags & NAKINI) && (ienx & NAKINE))) {
        bits |= 1 << endpoint.number;
      }
    }

    return bits;
  }

  // The two interrupts follow their flags: pending while one is set with its enable, until the program clears it.
  update() {
    const { cpu } = this;
    const general = (cpu.data[UDINT] & cpu.data[UDIEN]) !== 0 || ((cpu.data[USBINT] & 1) && (cpu.data[USBCON] & 1));
    if (general) {
      cpu.queueInterrupt(USB_GEN);
    } else {
      cpu.clearInterrupt(USB_GEN, false);
    }

    if (this.ueint() !== 0) {
      cpu.queueInterrupt(USB_COM);
    } else {
      cpu.clearInterrupt(USB_COM, false);
    }

    const attached = this.attached;
    if (attached !== this.wasAttached) {
      this.wasAttached = attached;
      this.attachChanged(attached);
    }
  }

  setGeneral(bits) {
    this.cpu.data[UDINT] |= bits;
    this.update();
  }

  // ---- Transactions: the device's side of each -------------------------------------------------------------------

  // The device answers at the address the host sends to: UADD with ADDEN, else 0.
  answers(address) {
    const udaddr = this.cpu.data[UDADDR];
    return address === ((udaddr & ADDEN) ? udaddr & 0x7f : 0);
  }

  usable(endpoint) {
    return endpoint.enabled && endpoint.allocated && endpoint.cfgok;
  }

  // A SETUP packet to endpoint 0: always acknowledged; the bank holds it, every other flag and the stall cleared (DS
  // 22.11.1, 22.12). 'ACK', or null when the endpoint does not answer.
  setup(bytes) {
    const endpoint = this.endpoints[0];
    if (!this.usable(endpoint) || endpoint.type !== 0) {
      return null;
    }

    endpoint.stall = false;
    endpoint.flags = RXSTPI;
    endpoint.control = { state: 'setup', bytes: [...bytes], read: 0 };
    this.ctrlDirIn = (bytes[0] & 0x80) !== 0;
    this.update();
    return 'ACK';
  }

  // An IN to an endpoint: { data } when a bank was ready, 'NAK', 'STALL', or null when it does not answer.
  in(number) {
    const endpoint = this.endpoints[number];
    if (!this.usable(endpoint) || (endpoint.type !== 0 && !endpoint.isIn)) {
      return null;
    }

    let result;
    if (endpoint.stall) {
      endpoint.flags |= STALLEDI;
      result = 'STALL';
    } else if (endpoint.type === 0) {
      const { control } = endpoint;
      if (control.state === 'in') {
        result = { data: control.bytes, toggle: null };
        endpoint.control = { state: 'free', bytes: [], read: 0 };
      } else {
        endpoint.flags |= NAKINI;
        result = 'NAK';
      }
    } else {
      const bank = endpoint.banks[endpoint.hostBank];
      if (bank.state === 'host') {
        result = { data: bank.bytes, toggle: endpoint.toggle };
        endpoint.toggle ^= 1;
        bank.state = 'cpu';
        bank.bytes = [];
        endpoint.hostBank = (endpoint.hostBank + 1) % endpoint.banks.length;
        if (bank === endpoint.banks[endpoint.cpuBank]) {
          endpoint.flags |= TXINI;
        }
      } else {
        endpoint.flags |= NAKINI;
        result = 'NAK';
      }
    }

    this.update();
    return result;
  }

  // An OUT to an endpoint: 'ACK', 'NAK', 'STALL', or null when it does not answer.
  out(number, bytes, toggle) {
    const endpoint = this.endpoints[number];
    if (!this.usable(endpoint) || (endpoint.type !== 0 && endpoint.isIn)) {
      return null;
    }

    let result;
    if (endpoint.stall) {
      endpoint.flags |= STALLEDI;
      result = 'STALL';
    } else if (endpoint.type === 0) {
      const { control } = endpoint;
      if (control.state === 'in' && bytes.length === 0) {
        control.state = 'free'; // the status stage: what was written is dropped (DS 22.12.2)
        control.bytes = [];
      }

      if (control.state === 'free') {
        endpoint.control = { state: bytes.length === 0 ? 'free' : 'out', bytes: [...bytes], read: 0 };
        endpoint.flags |= RXOUTI;
        result = 'ACK';
      } else {
        endpoint.flags |= NAKOUTI;
        result = 'NAK';
      }
    } else if (bytes.length > endpoint.size) {
      this.error(`OUT of ${bytes.length} bytes to endpoint ${number}, whose size is ${endpoint.size}`);
      result = 'ACK';
    } else {
      const bank = endpoint.banks[endpoint.hostBank];
      if (bank.state === 'host') {
        if (toggle !== endpoint.toggle) {
          this.error(`OUT to endpoint ${number} with DATA${toggle}, the device expects DATA${endpoint.toggle}: ` +
            'acknowledged and dropped (the data toggles disagree)');
          result = 'ACK';
        } else {
          endpoint.toggle ^= 1;
          bank.state = 'cpu';
          bank.bytes = [...bytes];
          bank.read = 0;
          endpoint.hostBank = (endpoint.hostBank + 1) % endpoint.banks.length;
          if (bank === endpoint.banks[endpoint.cpuBank]) {
            endpoint.flags |= RXOUTI;
          }

          result = 'ACK';
        }
      } else {
        endpoint.flags |= NAKOUTI;
        result = 'NAK';
      }
    }

    this.update();
    return result;
  }

  // ---- The host ----------------------------------------------------------------------------------------------------

  attachChanged(attached) {
    const { host } = this;
    if (this.options.host === false) {
      return;
    }

    if (attached) {
      this.print('USB attached, full speed');
      host.state = 'attached';
      host.generation = (host.generation ?? 0) + 1;
      const generation = host.generation;
      this.cpu.addClockEvent(() => {
        if (host.generation === generation && this.attached) {
          this.busReset();
        }
      }, this.cycles(ATTACH_MS * 1000));
    } else if (host.state !== 'detached') {
      this.print('USB detached');
      host.state = 'detached';
      host.generation = (host.generation ?? 0) + 1;
      host.transfer = null;
      host.queue = [];
      host.open = false;
      this.cpu.clearClockEvent(this.frame);
    }
  }

  // The bus reset: when it ends, EORSTI; the device's address 0, its endpoints but 0 disabled (DS 22.4).
  busReset() {
    const { host } = this;
    host.state = 'reset';
    this.print('USB bus reset');
    const generation = host.generation;
    this.cpu.addClockEvent(() => {
      if (host.generation !== generation) {
        return;
      }

      this.cpu.data[UDADDR] = 0;
      for (const endpoint of this.endpoints.slice(1)) {
        endpoint.enabled = false;
        endpoint.toggle = 0;
        endpoint.reset();
      }

      host.state = 'default';
      host.address = 0;
      host.toggles = {};
      host.pauseUntil = this.cpu.cycles + this.cycles(RESET_RECOVERY_MS * 1000);
      this.setGeneral(EORSTI);
      this.cpu.clearClockEvent(this.frame);
      this.cpu.addClockEvent(this.frame, this.cycles(1000));
      this.enumerate();
    }, this.cycles(RESET_MS * 1000));
  }

  startOfFrame() {
    if (this.host.state === 'detached') {
      return;
    }

    this.frameNumber = (this.frameNumber + 1) & 0x7ff;
    this.setGeneral(SOFI);
    this.cpu.addClockEvent(this.frame, this.cycles(1000));
  }

  // The enumeration, as Windows does it, then the port opened.
  enumerate() {
    const { host } = this;
    const queue = (setup, data, then) => host.queue.push({ setup, data, then });
    const get = (type, index, length, then) => queue([0x80, 6, index, type, 0, 0, length & 0xff, length >> 8], null, then);
    get(1, 0, 64, (bytes) => {
      if (bytes.length < 8 || bytes[1] !== 1) {
        this.error(`the device descriptor's first bytes are ${this.dump(bytes)}`);
      }
    });
    queue([0x00, 5, DEVICE_ADDRESS, 0, 0, 0, 0, 0], null, () => {
      host.address = DEVICE_ADDRESS;
      host.pauseUntil = this.cpu.cycles + this.cycles(ADDRESS_RECOVERY_MS * 1000);
      this.print(`USB SET_ADDRESS ${DEVICE_ADDRESS}`);
    });
    get(1, 0, 18, (bytes) => this.deviceDescriptor(bytes));
    get(2, 0, 9, (bytes) => {
      const total = bytes[2] | (bytes[3] << 8);
      if (bytes.length !== 9 || bytes[1] !== 2) {
        this.error(`the configuration descriptor's first 9 bytes are ${this.dump(bytes)}`);
        return;
      }

      host.queue.unshift({
        setup: [0x80, 6, 0, 2, 0, 0, total & 0xff, total >> 8], data: null,
        then: (all) => this.configurationDescriptor(all, total),
      });
    });
    get(3, 0, 255, (bytes) => {
      if (bytes.length < 4 || bytes[1] !== 3 || (bytes[2] | (bytes[3] << 8)) !== 0x0409) {
        this.error(`string descriptor 0 is ${this.dump(bytes)}: not US English (0409)`);
      }
    });
    for (const [index, what] of [[2, 'product'], [1, 'manufacturer']]) {
      get(3, index, 255, (bytes) => {
        host.strings = { ...host.strings, [what]: this.text(bytes) };
        if (what === 'manufacturer') {
          this.print(`USB strings: manufacturer "${host.strings.manufacturer}", product "${host.strings.product}"`);
        }
      });
    }

    queue([0x00, 9, 1, 0, 0, 0, 0, 0], null, () => {
      host.state = 'configured';
      host.toggles = {};
      this.print('USB SET_CONFIGURATION 1');
      if (this.options.open === null || this.options.open === undefined) {
        this.openPort(115200, true);
      }
    });

    if (this.options.open !== null && this.options.open !== undefined) {
      this.cpu.addClockEvent(() => this.openPort(115200, true), Math.max(1, this.cycles(this.options.open * 1000) - this.cpu.cycles));
    }

    for (const { baud, dtr, at } of this.options.ports ?? []) {
      this.cpu.addClockEvent(() => {
        this.print(`USB port: ${baud} baud, DTR ${dtr ? 'on' : 'off'}`);
        this.lineCoding(baud, dtr);
      }, Math.max(1, this.cycles(at * 1000) - this.cpu.cycles));
    }

    for (const { bytes, at, label } of this.options.sends ?? []) {
      this.cpu.addClockEvent(() => {
        this.print(`input: USB ${label}`);
        host.sendQueue.push(...bytes);
      }, Math.max(1, this.cycles(at * 1000) - this.cpu.cycles));
    }
  }

  // SET_LINE_CODING (115200 8N1 or the speed given) and SET_CONTROL_LINE_STATE (DTR and RTS on or off).
  lineCoding(baud, dtr) {
    const { host } = this;
    const index = host.acm ?? 0;
    host.queue.push({
      setup: [0x21, 0x20, 0, 0, index, 0, 7, 0],
      data: [baud & 0xff, (baud >> 8) & 0xff, (baud >> 16) & 0xff, (baud >>> 24) & 0xff, 0, 0, 8], then: () => {},
    });
    host.queue.push({
      setup: [0x21, 0x22, dtr ? 0x03 : 0x00, 0, index, 0, 0, 0], data: null, then: () => {
        host.open = dtr;
      },
    });
  }

  openPort(baud, dtr) {
    if (this.host.state !== 'configured' || this.host.dataIn === undefined) {
      this.error('the port cannot be opened: the device is not configured as a CDC ACM function');
      return;
    }

    this.print(`USB port opened: ${baud} baud, DTR ${dtr ? 'on' : 'off'}`);
    this.lineCoding(baud, dtr);
  }

  deviceDescriptor(bytes) {
    if (bytes.length !== 18 || bytes[0] !== 18 || bytes[1] !== 1) {
      this.error(`the device descriptor is ${this.dump(bytes)}`);
      return;
    }

    const vendor = bytes[8] | (bytes[9] << 8);
    const product = bytes[10] | (bytes[11] << 8);
    this.host.device = { vendor, product };
    this.print(`USB device ${hex4(vendor)}:${hex4(product)}, USB ${bytes[3]}.${hex2(bytes[2])}, class ` +
      `${hex2(bytes[4])}/${hex2(bytes[5])}/${hex2(bytes[6])}, endpoint 0 of ${bytes[7]} bytes`);
    if (bytes[7] !== 64) {
      this.error(`bMaxPacketSize0 is ${bytes[7]}; the controller's endpoint 0 here has 64`);
    }
  }

  // The CDC ACM function from the configuration descriptor: the interface association, the communications interface
  // (class 02, subclass 02) with its interrupt IN endpoint, the data interface (class 0A) with a bulk IN and OUT one.
  configurationDescriptor(bytes, total) {
    if (bytes.length !== total) {
      this.error(`the configuration descriptor has ${bytes.length} bytes, its wTotalLength says ${total}`);
    }

    const { host } = this;
    let interfaceClass = null;
    const found = { association: false, acm: null, data: null, notification: null, in: null, out: null, functional: 0 };
    for (let at = 0; at < bytes.length;) {
      const length = bytes[at];
      const type = bytes[at + 1];
      if (length < 2 || at + length > bytes.length) {
        this.error(`a descriptor of ${length} bytes at ${at} of the configuration`);
        break;
      }

      if (type === 11 && bytes[at + 4] === 2 && bytes[at + 5] === 2) {
        found.association = true;
      } else if (type === 4) {
        interfaceClass = bytes[at + 5];
        if (interfaceClass === 2 && bytes[at + 6] === 2) {
          found.acm = bytes[at + 2];
        } else if (interfaceClass === 0x0a) {
          found.data = bytes[at + 2];
        }
      } else if (type === 0x24) {
        found.functional++;
      } else if (type === 5) {
        const address = bytes[at + 2];
        const kind = bytes[at + 3] & 3;
        const size = bytes[at + 4] | (bytes[at + 5] << 8);
        if (interfaceClass === 2 && kind === 3 && (address & 0x80)) {
          found.notification = { address, size };
        } else if (interfaceClass === 0x0a && kind === 2) {
          found[address & 0x80 ? 'in' : 'out'] = { address, size };
        }
      }

      at += length;
    }

    if (found.acm === null || found.data === null || found.in === null || found.out === null || found.functional < 3) {
      this.error(`the configuration is not a CDC ACM function: ${JSON.stringify(found)}`);
      return;
    }

    host.acm = found.acm;
    host.dataIn = found.in.address & 0x0f;
    host.dataOut = found.out.address & 0x0f;
    host.outSize = found.out.size;
    this.print(`USB configuration: ${bytes[4]} interfaces, CDC ACM (interface ${found.acm}, data ${found.data}` +
      `${found.association ? ', with an interface association' : ''}), notification IN 0x${hex2(found.notification?.address ?? 0)}, ` +
      `bulk IN 0x${hex2(found.in.address)} and OUT 0x${hex2(found.out.address)} of ${found.in.size} bytes, ${bytes[8] * 2} mA`);
  }

  text(bytes) {
    if (bytes.length < 2 || bytes[1] !== 3 || bytes[0] !== bytes.length) {
      this.error(`a string descriptor is ${this.dump(bytes)}`);
      return '';
    }

    return Buffer.from(bytes.slice(2)).toString('utf16le');
  }

  dump(bytes) {
    return bytes.map(hex2).join(' ');
  }

  // One transaction a bus step: the control transfer under way, else the console's IN and OUT endpoints.
  busStep() {
    this.cpu.addClockEvent(this.step, this.cycles(BUS_STEP_US));
    const { host } = this;
    if (!['default', 'configured'].includes(host.state) || (host.pauseUntil !== undefined && this.cpu.cycles < host.pauseUntil)) {
      return;
    }

    if (host.transfer === null && host.queue.length > 0) {
      const next = host.queue.shift();
      host.transfer = { ...next, stage: 'setup', received: [], sent: 0, started: this.cpu.cycles };
    }

    if (host.transfer !== null) {
      this.controlStep(host.transfer);
      return;
    }

    // while the port is open, a read of the console's IN endpoint is always pending, as a PC's serial driver keeps one
    // (usbser.sys): the host tries it each bus step, NAKed until the device has a bank ready; text to send takes turns
    if (host.state === 'configured' && host.open && host.dataIn !== undefined) {
      host.turn = !host.turn;
      if (host.turn && host.sendQueue.length > 0) {
        this.sendConsole();
      } else {
        this.readConsole();
      }
    }
  }

  // A step of a control transfer: the SETUP, the data stage's packets, the status stage (USB 2.0 8.5.3).
  controlStep(transfer) {
    const { host } = this;
    const { setup } = transfer;
    const name = REQUESTS[setup[1]] ?? `request 0x${hex2(setup[1])}`;
    if (this.cpu.cycles - transfer.started > this.cycles(TRANSFER_LIMIT_MS * 1000)) {
      this.error(`${name}: the device did not finish it within ${TRANSFER_LIMIT_MS} ms (stage ${transfer.stage}` +
        `${transfer.unanswered ? ', endpoint 0 not enabled or not configured' : ''})`);
      host.transfer = null;
      return;
    }

    if (!this.answers(host.address)) {
      this.error(`${name}: the device does not answer at address ${host.address} (UDADDR 0x${hex2(this.cpu.data[UDADDR])})`);
      host.transfer = null;
      return;
    }

    const length = setup[6] | (setup[7] << 8);
    const toHost = (setup[0] & 0x80) !== 0;
    const done = (data) => {
      host.transfer = null;
      transfer.then(data);
    };
    const stalled = () => {
      this.error(`${name} (${this.dump(setup)}) was stalled`);
      host.transfer = null;
    };
    if (transfer.stage === 'setup') {
      if (this.setup(setup) === null) {
        transfer.unanswered = true; // no handshake: the host tries again, until the transfer's time is up
        return;
      }

      transfer.stage = length === 0 ? 'status' : 'data';
      return;
    }

    if (transfer.stage === 'data' && toHost) {
      const answer = this.in(0);
      if (answer === 'STALL') {
        stalled();
      } else if (answer !== 'NAK' && answer !== null) {
        transfer.received.push(...answer.data);
        if (answer.data.length > 64) {
          this.error(`${name}: an IN packet of ${answer.data.length} bytes on endpoint 0`);
        }

        if (answer.data.length < 64 || transfer.received.length >= length) {
          if (transfer.received.length > length) {
            this.error(`${name}: ${transfer.received.length} bytes sent, ${length} asked for`);
          }

          transfer.stage = 'status';
        }
      }

      return;
    }

    if (transfer.stage === 'data') {
      const chunk = transfer.data.slice(transfer.sent, transfer.sent + 64);
      const answer = this.out(0, chunk, null);
      if (answer === 'STALL') {
        stalled();
      } else if (answer === 'ACK') {
        transfer.sent += chunk.length;
        if (transfer.sent >= transfer.data.length) {
          transfer.stage = 'status';
        }
      }

      return;
    }

    // the status stage: an empty OUT after a read, an empty IN after a write or no data
    if (toHost) {
      const answer = this.out(0, [], null);
      if (answer === 'STALL') {
        stalled();
      } else if (answer === 'ACK') {
        done(transfer.received);
      }
    } else {
      const answer = this.in(0);
      if (answer === 'STALL') {
        stalled();
      } else if (answer !== 'NAK' && answer !== null) {
        if (answer.data.length !== 0) {
          this.error(`${name}: the status stage's IN had ${answer.data.length} bytes, not 0`);
        }

        done(null);
      }
    }
  }

  // The console's IN endpoint: a packet, when the device has one ready.
  readConsole() {
    const { host } = this;
    const answer = this.in(host.dataIn);
    if (answer === 'NAK' || answer === null) {
      return;
    }

    if (answer === 'STALL') {
      if (!host.stalledIn) {
        this.error(`the bulk IN endpoint ${host.dataIn} is stalled`);
      }

      host.stalledIn = true;
      return;
    }

    const expected = host.toggles[host.dataIn] ?? 0;
    if (answer.toggle !== expected) {
      this.error(`an IN from endpoint ${host.dataIn} with DATA${answer.toggle}, the host expects DATA${expected}: dropped`);
      return;
    }

    host.toggles[host.dataIn] = expected ^ 1;
    for (const byte of answer.data) {
      this.consoleBytes.push(byte);
      if (byte === 0x0a) {
        this.print(`USB: ${Buffer.from(this.consoleLine).toString('latin1').replace(/\r$/, '')}`);
        this.consoleLine = [];
      } else {
        this.consoleLine.push(byte);
      }
    }

  }

  // The text to send, a packet of up to the OUT endpoint's size a step, sent again when the device NAKs it.
  sendConsole() {
    const { host } = this;
    const packet = host.sendQueue.slice(0, host.outSize);
    const toggle = host.toggles[host.dataOut] ?? 0;
    const answer = this.out(host.dataOut, packet, toggle);
    if (answer === 'ACK') {
      host.toggles[host.dataOut] = toggle ^ 1;
      host.sendQueue.splice(0, packet.length);
    } else if (answer === 'STALL') {
      this.error(`the bulk OUT endpoint ${host.dataOut} is stalled`);
      host.sendQueue = [];
    }
  }

  // What the console has not ended with a line ending.
  finish() {
    if (this.consoleLine.length > 0) {
      this.print(`USB: ${Buffer.from(this.consoleLine).toString('latin1')} (no line ending)`);
      this.consoleLine = [];
    }
  }
}
