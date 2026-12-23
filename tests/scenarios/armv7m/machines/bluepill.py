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

class Stm32f1Gpio:
    def __init__(self, name, base, first, count):
        self.port = chipsharp_machine['sysbus.' + name]
        self.base = base
        self.first = first
        self.count = count
        self.cr = [0x44444444, 0x44444444]
        self.odr = 0
        self.state = {}
        self.driven = {}
        self.pulled = {}
        self.edges = []
        for offset in (0x0, 0x4, 0xC, 0x10, 0x14):
            chipsharp_watch(base + offset, self.written)
        for bit in range(count):
            receiver = ChipSharpEdges(self, bit)
            self.edges.append(receiver)
            self.port.Connections[bit].Connect(receiver, 0)

    def config(self, bit):
        return (self.cr[bit >> 3] >> (4 * (bit & 7))) & 0xF

    def alternate(self, bit):
        config = self.config(bit)
        return (config & 3) != 0 and (config & 8) != 0

    def written(self, cpu, address, width, value):
        offset = address - self.base
        if offset == 0x0:
            self.cr[0] = value
        elif offset == 0x4:
            self.cr[1] = value
        elif offset == 0xC:
            self.odr = value & 0xFFFF
        elif offset == 0x10:
            self.odr = (self.odr & ~((value >> 16) & 0xFFFF)) | (value & 0xFFFF)
        elif offset == 0x14:
            self.odr = self.odr & ~(value & 0xFFFF)
        self.update()

    def drive(self, bit, high):
        self.driven[bit] = high
        self.port.OnGPIO(bit, high)

    def update(self):
        for bit in range(self.count):
            config = self.config(bit)
            mode = config & 3
            cnf = config >> 2
            level = (self.odr >> bit) & 1
            if mode != 0:
                if cnf >= 2:
                    state = 'alternate'
                elif cnf == 1:
                    state = 'input' if level else 'low'
                else:
                    state = 'high' if level else 'low'
            elif cnf == 2:
                state = 'input pull-up' if level else 'input pull-down'
            elif cnf == 0:
                state = 'input analog'
            else:
                state = 'input'
            if self.state.get(bit) != state:
                self.state[bit] = state
                chipsharp_emit('pin %d %s' % (self.first + bit, state))
            if mode == 0 and bit not in self.driven:
                pull = cnf == 2 and level == 1
                if self.pulled.get(bit, False) != pull:
                    self.pulled[bit] = pull
                    self.port.OnGPIO(bit, pull)

chipsharp_ports.append(Stm32f1Gpio('gpioPortA', 0x40010800, 0, 16))
chipsharp_ports.append(Stm32f1Gpio('gpioPortB', 0x40010c00, 16, 16))
chipsharp_ports.append(Stm32f1Gpio('gpioPortC', 0x40011000, 32, 16))
chipsharp_watch_baud(0, 0x40013808, 72000000)
