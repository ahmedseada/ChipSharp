# The Renode side of the replayed differentials (tools/chipsim-diff/renode/README.md; W7's): the steps run through
# Renode's monitor (the runner's script, cs/TraceRun.cs's ReplayScript), every event logged as "<virtual time in ns>
# <event>", and the runner's C# side then replays this log on the port. Events: s NAME LEVEL (a watched line's level at
# the start), g NAME LEVEL (it changed), w/wb/wh/wq ADDR VALUE (a write of 32/8/16/64 bits through the system bus),
# r/rb/rh/rq ADDR VALUE (a read), run N (a RunFor of N ns starts), at (it ended), register (the USB host terminal
# registered on the DWC2 core), rx NAME BYTE (a byte typed into a terminal), tx NAME BYTE (a byte a terminal received),
# isr IRQ (the USB driver's interrupt pass), send, say NAME, call NAME (usbdriver.py's), reset NAME, err TYPE (a model
# threw).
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

def chip_watch(name, gpio):
    chip_emit('s %s %d' % (name, 1 if gpio.IsSet else 0))
    def hook(v):
        chip_emit('g %s %d' % (name, 1 if v else 0))
    gpio.AddStateChangedHook(Action[bool](hook))

def chip_p(name):
    return chip_m['sysbus.' + name]

def chip_tx(name):
    def received(b):
        chip_emit('tx %s %d' % (name, b))
    chip_p(name).CharReceived += received

def chip_setup(board):
    if board == 'blackpill-usb':
        chip_watch('usb.IRQ', chip_p('usb').IRQ)
        chip_tx('usb_uart')

def chip_try(action):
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

def wb(addr, value):
    chip_emit('wb 0x%08x 0x%02x' % (addr, value))
    chip_try(lambda: chip_bus.WriteByte(addr, value))

def wh(addr, value):
    chip_emit('wh 0x%08x 0x%04x' % (addr, value))
    chip_try(lambda: chip_bus.WriteWord(addr, value))

def wq(addr, value):
    chip_emit('wq 0x%08x 0x%016x' % (addr, value))
    chip_try(lambda: chip_bus.WriteQuadWord(addr, value))

def r(addr):
    value = chip_bus.ReadDoubleWord(addr)
    chip_emit('r 0x%08x 0x%08x' % (addr, value))
    return value

def rb(addr):
    value = chip_bus.ReadByte(addr)
    chip_emit('rb 0x%08x 0x%02x' % (addr, value))
    return value

def rh(addr):
    value = chip_bus.ReadWord(addr)
    chip_emit('rh 0x%08x 0x%04x' % (addr, value))
    return value

def rq(addr):
    value = chip_bus.ReadQuadWord(addr)
    chip_emit('rq 0x%08x 0x%016x' % (addr, value))
    return value

def rx(name, value):
    chip_emit('rx %s %d' % (name, value))
    chip_p(name).WriteChar(value)

def reset(name):
    chip_emit('reset %s' % name)
    chip_try(lambda: chip_p(name).Reset())

def run_mark(ns):
    chip_emit('run %d' % ns)

def at():
    chip_emit('at')

def done():
    chip_out.close()
