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

class Stm32Gpio:
    def __init__(self, name, base, first, count):
        self.port = chipsharp_machine['sysbus.' + name]
        self.base = base
        self.first = first
        self.count = count
        self.moder = chipsharp_bus.ReadDoubleWord(base + 0x00)
        self.otyper = chipsharp_bus.ReadDoubleWord(base + 0x04)
        self.pupdr = chipsharp_bus.ReadDoubleWord(base + 0x0C)
        self.odr = chipsharp_bus.ReadDoubleWord(base + 0x14) & 0xFFFF
        self.state = {}
        self.driven = {}
        self.pulled = {}
        self.edges = []
        for offset in (0x00, 0x04, 0x0C, 0x14, 0x18):
            chipsharp_watch(base + offset, self.written)
        for bit in range(count):
            receiver = ChipSharpEdges(self, bit)
            self.edges.append(receiver)
            self.port.Connections[bit].Connect(receiver, 0)

    def alternate(self, bit):
        return ((self.moder >> (2 * bit)) & 3) == 2

    def written(self, cpu, address, width, value):
        offset = address - self.base
        if offset == 0x00:
            self.moder = value
        elif offset == 0x04:
            self.otyper = value
        elif offset == 0x0C:
            self.pupdr = value
        elif offset == 0x14:
            self.odr = value & 0xFFFF
        elif offset == 0x18:
            self.odr = (self.odr & ~((value >> 16) & 0xFFFF)) | (value & 0xFFFF)
        self.update()

    def drive(self, bit, high):
        self.driven[bit] = high
        self.port.OnGPIO(bit, high)

    def update(self):
        for bit in range(self.count):
            mode = (self.moder >> (2 * bit)) & 3
            pull = (self.pupdr >> (2 * bit)) & 3
            level = (self.odr >> bit) & 1
            if mode == 1:
                if (self.otyper >> bit) & 1:
                    state = 'input' if level else 'low'
                else:
                    state = 'high' if level else 'low'
            elif mode == 2:
                state = 'alternate'
            elif mode == 3:
                state = 'input analog'
            elif pull == 1:
                state = 'input pull-up'
            elif pull == 2:
                state = 'input pull-down'
            else:
                state = 'input'
            if self.state.get(bit) != state:
                self.state[bit] = state
                chipsharp_emit('pin %d %s' % (self.first + bit, state))
            if mode == 0 and bit not in self.driven:
                up = pull == 1
                if self.pulled.get(bit, False) != up:
                    self.pulled[bit] = up
                    self.port.OnGPIO(bit, up)

chipsharp_ports.append(Stm32Gpio('gpioPortA', 0x58020000, 0, 16))
chipsharp_ports.append(Stm32Gpio('gpioPortB', 0x58020400, 16, 16))
chipsharp_ports.append(Stm32Gpio('gpioPortC', 0x58020800, 32, 16))
chipsharp_ports.append(Stm32Gpio('gpioPortD', 0x58020c00, 48, 16))
chipsharp_ports.append(Stm32Gpio('gpioPortE', 0x58021000, 64, 16))
chipsharp_watch_baud(0, 0x4000480c, 100000000)
def chipsharp_watch_spi(bus, address):
    def written(cpu, at, width, value):
        chipsharp_emit('spi %d %02x' % (bus, value & 0xFF))
    for width in (SysbusAccessWidth.Byte, SysbusAccessWidth.Word, SysbusAccessWidth.DoubleWord):
        chipsharp_bus.AddWatchpointHook(address, width, Access.Write, written)

chipsharp_watch_spi(0, 0x40013020)
chipsharp_watch_spi(1, 0x40013420)
class ChipSharpDac:
    def __init__(self, base, pin1, pin2, reference):
        self.base = base
        self.pins = (pin1, pin2)
        self.reference = reference
        self.regs = {}
        self.shown = ['off', 'off']
        for offset in (0x00, 0x08, 0x14, 0x20, 0x3C):
            self.regs[offset] = chipsharp_bus.ReadDoubleWord(base + offset)
            chipsharp_watch(base + offset, self.written)

    def written(self, cpu, address, width, value):
        offset = address - self.base
        self.regs[offset] = value
        if offset == 0x20:
            self.regs[0x08] = value & 0xFFF
            self.regs[0x14] = (value >> 16) & 0xFFF
        for channel in (0, 1):
            half = 16 * channel
            mode = (self.regs[0x3C] >> half) & 7
            step = self.regs[0x08 if channel == 0 else 0x14] & 0xFFF
            if ((self.regs[0x00] >> half) & 1) == 0 or mode in (3, 7):
                state = 'off'
            elif mode >= 4:
                state = 'on, sample and hold (not modelled)'
            else:
                state = '%.6f %d' % (self.reference * step / 4096.0, step)
            if state != self.shown[channel]:
                self.shown[channel] = state
                chipsharp_emit('dac %d %s' % (self.pins[channel], state))

chipsharp_dac = ChipSharpDac(0x40007400, 4, 5, 3.3)
