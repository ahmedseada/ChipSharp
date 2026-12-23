import clr
from Antmicro.Renode.Peripherals.Bus import SysbusAccessWidth, Access
from Antmicro.Renode.Core import IGPIOReceiver

chipsharp_machine = monitor.Machine
chipsharp_bus = chipsharp_machine.SystemBus
chipsharp_events = open(r'{events}', 'w')
chipsharp_ports = []

def chipsharp_now():
    return chipsharp_machine.ElapsedVirtualTime.TimeElapsed.TotalMilliseconds

def chipsharp_emit(text):
    chipsharp_events.write('%.6f %s\n' % (chipsharp_now(), text))
    chipsharp_events.flush()

def chipsharp_watch(address, hook):
    chipsharp_bus.AddWatchpointHook(address, SysbusAccessWidth.DoubleWord, Access.Write, hook)

def chipsharp_watch_baud(port, address, clock):
    def written(cpu, at, width, value):
        if value != 0:
            chipsharp_emit('baud %d %d' % (port, int(round(float(clock) / value))))
    chipsharp_watch(address, written)

def chipsharp_drive(pin, high):
    for port in chipsharp_ports:
        if port.first <= pin < port.first + port.count:
            port.drive(pin - port.first, high)

class ChipSharpEdges(IGPIOReceiver):
    def __init__(self, port, bit):
        self.port = port
        self.bit = bit

    def OnGPIO(self, number, value):
        if self.port.alternate(self.bit):
            chipsharp_emit('edge %d %d' % (self.port.first + self.bit, 1 if value else 0))

    def Reset(self):
        pass

chipsharp_nrf_bauds = {
    0x0004F000: 1200, 0x0009D000: 2400, 0x0013B000: 4800, 0x00275000: 9600, 0x003AF000: 14400,
    0x004EA000: 19200, 0x0075C000: 28800, 0x00800000: 31250, 0x009D0000: 38400, 0x00E50000: 56000,
    0x00EB0000: 57600, 0x013A9000: 76800, 0x01D60000: 115200, 0x03B00000: 230400, 0x04000000: 250000,
    0x07400000: 460800, 0x0F000000: 921600, 0x10000000: 1000000}

def chipsharp_watch_baud_nrf(port, address, clock):
    def written(cpu, at, width, value):
        if value != 0:
            baud = chipsharp_nrf_bauds.get(value, int(round(value * 16000000.0 / 4294967296.0)))
            chipsharp_emit('baud %d %d' % (port, baud))
    chipsharp_watch(address, written)

class NrfGpio:
    def __init__(self, name, base, first, count):
        self.port = chipsharp_machine['sysbus.' + name]
        self.base = base
        self.first = first
        self.count = count
        self.out = chipsharp_bus.ReadDoubleWord(base + 0x504)
        self.dir = chipsharp_bus.ReadDoubleWord(base + 0x514)
        self.cnf = [chipsharp_bus.ReadDoubleWord(base + 0x700 + 4 * bit) for bit in range(count)]
        self.state = {}
        self.driven = {}
        self.pulled = {}
        for offset in (0x504, 0x508, 0x50C, 0x514, 0x518, 0x51C):
            chipsharp_watch(base + offset, self.written)
        for bit in range(count):
            chipsharp_watch(base + 0x700 + 4 * bit, self.written)

    def alternate(self, bit):
        return False

    def written(self, cpu, address, width, value):
        offset = address - self.base
        mask = (1 << self.count) - 1
        if offset == 0x504:
            self.out = value & mask
        elif offset == 0x508:
            self.out = self.out | (value & mask)
        elif offset == 0x50C:
            self.out = self.out & ~value & mask
        elif offset == 0x514:
            self.dir = value & mask
        elif offset == 0x518:
            self.dir = self.dir | (value & mask)
        elif offset == 0x51C:
            self.dir = self.dir & ~value & mask
        elif offset >= 0x700:
            bit = (offset - 0x700) // 4
            self.cnf[bit] = value
            if value & 1:
                self.dir = self.dir | (1 << bit)
            else:
                self.dir = self.dir & ~(1 << bit)
        self.update()

    def drive(self, bit, high):
        self.driven[bit] = high
        self.port.OnGPIO(bit, high)

    def update(self):
        for bit in range(self.count):
            cnf = self.cnf[bit]
            level = (self.out >> bit) & 1
            output = (self.dir >> bit) & 1
            drive = (cnf >> 8) & 7
            pull = (cnf >> 2) & 3
            if output:
                if (drive == 6 or drive == 7) and level:
                    state = 'input'
                elif (drive == 4 or drive == 5) and not level:
                    state = 'input'
                else:
                    state = 'high' if level else 'low'
            elif pull == 3:
                state = 'input pull-up'
            elif pull == 1:
                state = 'input pull-down'
            else:
                state = 'input'
            if self.state.get(bit) != state:
                self.state[bit] = state
                chipsharp_emit('pin %d %s' % (self.first + bit, state))
            if not output and bit not in self.driven:
                up = pull == 3
                if self.pulled.get(bit, False) != up:
                    self.pulled[bit] = up
                    self.port.OnGPIO(bit, up)

chipsharp_ports.append(NrfGpio('gpio0', 0x50000000, 0, 32))
chipsharp_ports.append(NrfGpio('gpio1', 0x50000300, 32, 16))
chipsharp_watch_baud_nrf(0, 0x40002524, 0)
