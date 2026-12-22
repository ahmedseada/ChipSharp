# The Renode side of the model differentials (tools/chipsim-diff/renode/README.md), run by Renode 1.17.1's Python
# (IronPython) in the monitor: the runner's script (resc) sets LOGFILE, includes this file and calls these functions,
# one a step. The runner's C# side (cs/TraceRun.cs) writes the same lines for chipsim's port.
#
# Each line: "<virtual time in nanoseconds> <event>". Events: s NAME LEVEL (a watched line's level when the watch
# starts), g NAME LEVEL (a watched line changed), w/ww/wb ADDR VALUE (a write of 32, 16 or 8 bits, before it is done),
# r/rw/rb ADDR VALUE (a read), tx UART BYTE (a byte a UART sent), dev NAME ... (what a trace device was asked: see
# TraceDevices.cs), pin/af/rx/set (a step that drives a model, before it is done), reset NAME (a model reset), en NAME
# 0|1 (whether the bus has the model switched on), mreset (the machine reset, as a watchdog asks), err TYPE (an
# exception a step threw, by its .NET type's name), at (the end of a run).
import clr
from System import Action

chip_m = monitor.Machine
chip_bus = chip_m.SystemBus
chip_out = open(LOGFILE, 'w')

def chip_now():
    return chip_m.ElapsedVirtualTime.TimeElapsed.Ticks

def chip_emit(text):
    chip_out.write('%d %s\n' % (chip_now(), text))
    chip_out.flush()

def chip_p(name):
    return chip_m['sysbus.' + name]

def chip_watch(name, gpio):
    chip_emit('s %s %d' % (name, 1 if gpio.IsSet else 0))
    def hook(v):
        chip_emit('g %s %d' % (name, 1 if v else 0))
    gpio.AddStateChangedHook(Action[bool](hook))

def chip_tx(name):
    def received(b):
        chip_emit('tx %s %d' % (name, b))
    chip_p(name).CharReceived += received

def chip_machine_reset(m):
    chip_emit('mreset')

chip_m.MachineReset += chip_machine_reset

# what a watch of each kind of model covers, in this order (cs/TraceRun.cs has the same table)
CHIP_KINDS = {
    'STM32_UART': ['IRQ', 'DMARequest'],
    'STM32_Timer': ['IRQ', 'BreakInterrupt', 'UpdateInterrupt', 'TriggerInterrupt', 'CommutationInterrupt',
                    'CaptureCompareInterrupt', 0, 1, 2, 3],
    'STM32F1_I2C': ['EventInterrupt', 'ErrorInterrupt', 'RxDMARequest', 'TxDMARequest'],
    'STM32F7_I2C': ['EventInterrupt', 'ErrorInterrupt', 'DmaReceive'],
    'STM32SPI': ['IRQ', 'DMAReceive', 'DMASend'],
    'STM32F4_RTC': ['AlarmIRQ', 'WakeupIRQ'],
    'STM32F4_RCC': ['Timer9Reset'],
    'STM32F4_EXTI': 'numbered',
    'STM32F1AFIO': 'numbered',
    'STM32F1GPIOPort': 'numbered',
    'STM32_GPIOPort': 'numbered',
    'STM32DMA': 'numbered',
    'STM32G0DMA': 'numbered',
}

def chip_watch_model(name):
    p = chip_p(name)
    kind = CHIP_KINDS[p.GetType().Name]
    if kind == 'numbered':
        count = len(list(p.Connections.Keys))
        for i in range(count):
            chip_watch('%s.%d' % (name, i), p.Connections[i])
        return
    for line in kind:
        if isinstance(line, int):
            chip_watch('%s.%d' % (name, line), p.Connections[line])
        else:
            chip_watch('%s.%s' % (name, line), getattr(p, line))
    if p.GetType().Name == 'STM32_UART':
        chip_tx(name)

# phase 1's watches, for a steps file that names none: the UARTs, EXTI, AFIO (the Blue Pill), the ports, the RCC's
# line (the Black Pill), in that order
CHIP_DEFAULT = {
    'bluepill': ['usart1', 'usart2', 'usart3', 'exti', 'afio', 'gpioPortA', 'gpioPortB', 'gpioPortC', 'gpioPortD',
                 'gpioPortE', 'gpioPortF', 'gpioPortG'],
    'blackpill': ['usart1', 'usart2', 'usart6', 'exti', 'gpioPortA', 'gpioPortB', 'gpioPortC', 'gpioPortD',
                  'gpioPortE', 'gpioPortH', 'rcc'],
}

def chip_setup(board, names):
    for name in (names or CHIP_DEFAULT[board]):
        chip_watch_model(name)

def chip_try(action):
    # an exception a model throws is logged as its .NET type's name, and the steps go on
    try:
        action()
    except Exception as e:
        name = type(e).__name__
        try:
            name = e.clsException.GetType().Name
        except:
            pass
        chip_emit('err %s' % name)

def w(addr, value):
    chip_emit('w 0x%08x 0x%08x' % (addr, value))
    chip_try(lambda: chip_bus.WriteDoubleWord(addr, value))

def ww(addr, value):
    chip_emit('ww 0x%08x 0x%04x' % (addr, value))
    chip_try(lambda: chip_bus.WriteWord(addr, value))

def wb(addr, value):
    chip_emit('wb 0x%08x 0x%02x' % (addr, value))
    chip_try(lambda: chip_bus.WriteByte(addr, value))

def chip_read(kind, digits, addr, read):
    result = []
    chip_try(lambda: result.append(read(addr)))
    if result:
        chip_emit('%s 0x%08x 0x%0*x' % (kind, addr, digits, result[0]))

def r(addr):
    chip_read('r', 8, addr, chip_bus.ReadDoubleWord)

def rw(addr):
    chip_read('rw', 4, addr, chip_bus.ReadWord)

def rb(addr):
    chip_read('rb', 2, addr, chip_bus.ReadByte)

def pin(name, n, v):
    chip_emit('pin %s %d %d' % (name, n, v))
    chip_try(lambda: chip_p(name).OnGPIO(n, v != 0))

def af(name, n, f, v):
    chip_emit('af %s %d %d %d' % (name, n, f, v))
    chip_p(name).GetLocalReceiver(n).OnGPIO(f, v != 0)

def rx(name, value):
    chip_emit('rx %s %d' % (name, value))
    chip_p(name).WriteChar(value)

def en(name):
    chip_emit('en %s %d' % (name, 1 if chip_bus.IsPeripheralEnabled(chip_p(name)) else 0))

def reset(name):
    chip_emit('reset %s' % name)
    chip_try(lambda: chip_p(name).Reset())

def setprop(name, prop, value):
    chip_emit('set %s %s %d' % (name, prop, value))
    p = chip_p(name)
    current = getattr(p, prop)
    setattr(p, prop, (value != 0) if isinstance(current, bool) else value)

def device(name, kind, parent, address, first):
    # a trace device (TraceDevices.cs) the script has just put on a controller (LoadPlatformDescriptionFromString): its
    # first byte, and its trace
    dev = chip_m['sysbus.%s.%s' % (parent, name)]
    dev.First = first
    def traced(t):
        chip_emit('dev %s %s' % (name, t))
    dev.Traced += traced
    chip_emit('device %s %s %s %d %d' % (name, kind, parent, address, first))

def at():
    chip_emit('at')

def done():
    chip_out.close()
