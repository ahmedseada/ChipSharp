# The replayed USB differentials (tools/chipsim-diff/renode/README.md; W7's): the device side of the Black Pill's USB
# as ChipSharp's runtime drives it, in IronPython for Renode's monitor:
# src/ChipSharp.Runtime.Shared/chipsharp_dwc2_usb.c (the DWC2 driver, every register access in its order, each wait one
# read: no time passes within a step) with stm32f411_usb.c's start-up, and the requests of chipsharp_usb_cdc.c
# (standard_request, class_request) with UsbCdcConsole's descriptors. The console is an echo, as the Echo program of
# run 0021: "open" when the PC opens the port, then what it sends, back; plus a 100-byte greeting (two packets) and a
# 64-byte line (a packet and an empty one) on the steps' asking.

USB = 0x50000000
GOTGINT = 0x004; GAHBCFG = 0x008; GUSBCFG = 0x00c; GRSTCTL = 0x010; GINTSTS = 0x014; GINTMSK = 0x018
GRXSTSR = 0x01c; GRXSTSP = 0x020; GRXFSIZ = 0x024; DIEPTXF0 = 0x028; GCCFG = 0x038; DIEPTXF1 = 0x104
DCFG = 0x800; DCTL = 0x804; DSTS = 0x808; DIEPMSK = 0x810; DOEPMSK = 0x814; DAINT = 0x818; DAINTMSK = 0x81c
DIEPCTL0 = 0x900; DIEPINT0 = 0x908; DIEPTSIZ0 = 0x910; DTXFSTS0 = 0x918
DOEPCTL0 = 0xb00; DOEPINT0 = 0xb08; DOEPTSIZ0 = 0xb10; PCGCCTL = 0xe00; FIFO0 = 0x1000

def DIEPCTL(n): return DIEPCTL0 + 0x20 * n
def DIEPINT(n): return DIEPINT0 + 0x20 * n
def DIEPTSIZ(n): return DIEPTSIZ0 + 0x20 * n
def DOEPCTL(n): return DOEPCTL0 + 0x20 * n
def DOEPINT(n): return DOEPINT0 + 0x20 * n
def DOEPTSIZ(n): return DOEPTSIZ0 + 0x20 * n
def FIFO(n): return FIFO0 + 0x1000 * n
def DIEPTXF(n): return DIEPTXF1 + 4 * (n - 1)

GAHBCFG_GINT = 1 << 0
GUSBCFG_PHYSEL = 1 << 6; GUSBCFG_FHMOD = 1 << 29; GUSBCFG_FDMOD = 1 << 30; GUSBCFG_TRDT_MASK = 0xf << 10
GRSTCTL_CSRST = 1 << 0; GRSTCTL_RXFFLSH = 1 << 4; GRSTCTL_TXFFLSH = 1 << 5; GRSTCTL_TXFNUM_ALL = 0x10 << 6
GINT_RXFLVL = 1 << 4; GINT_USBRST = 1 << 12; GINT_ENUMDNE = 1 << 13; GINT_IEPINT = 1 << 18; GINT_OEPINT = 1 << 19
DCFG_DSPD_FULL = 3; DCFG_NZLSOHSK = 1 << 2; DCFG_DAD = 0x7f << 4; DCFG_FIELDS = 0x1ff7
DCTL_SDIS = 1 << 1; DCTL_CGINAK = 1 << 8
DIEPMSK_XFRCM = 1 << 0; DIEPMSK_TOM = 1 << 3; DOEPMSK_XFRCM = 1 << 0; DOEPMSK_STUPM = 1 << 3
EPCTL_USBAEP = 1 << 15; EPCTL_EPTYP_BULK = 2 << 18; EPCTL_EPTYP_INTERRUPT = 3 << 18; EPCTL_STALL = 1 << 21
EPCTL_CNAK = 1 << 26; EPCTL_SNAK = 1 << 27; EPCTL_SD0PID = 1 << 28; EPCTL_EPDIS = 1 << 30; EPCTL_EPENA = 1 << 31
EPINT_XFRC = 1 << 0; EPINT_EPDISD = 1 << 1; DOEPINT_STUP = 1 << 3; DIEPINT_INEPNE = 1 << 6; DOEPINT_STPKTRX = 1 << 15
TSIZ_ONE_PACKET = 1 << 19; TSIZ_SETUPS = 3 << 29; SETUP_BYTES = 24
GCCFG_PWRDWN = 1 << 16; GCCFG_NOVBUSSENS = 1 << 21
PACKET = 64

IDLE = 0; DATA_IN = 1; DATA_OUT = 2; STATUS_IN = 3; STATUS_OUT = 4
STALL = 0; SEND = 1; RECEIVE = 2; STATUS = 3

DEVICE = [18, 1, 0x00, 0x02, 0xef, 0x02, 0x01, 64, 0x09, 0x12, 0x01, 0x00, 0x00, 0x01, 1, 2, 0, 1]
FUNCTIONS = [8, 11, 0, 2, 0x02, 0x02, 0x00, 0,
             9, 4, 0, 0, 1, 0x02, 0x02, 0x00, 0,
             5, 0x24, 0x00, 0x10, 0x01,
             5, 0x24, 0x01, 0x01, 0x01,
             4, 0x24, 0x02, 0x06,
             5, 0x24, 0x06, 0x00, 0x01,
             7, 5, 0x81, 0x03, 0x10, 0x00, 0x40,
             9, 4, 1, 0, 2, 0x0a, 0x00, 0x00, 0,
             7, 5, 0x02, 0x02, 0x40, 0x00, 0x00,
             7, 5, 0x83, 0x02, 0x40, 0x00, 0x00]
CONFIGURATION = [9, 2, 9 + len(FUNCTIONS), 0, 2, 1, 0, 0x80, 250] + FUNCTIONS
LANGUAGES = [4, 3, 0x09, 0x04]

class Usb:
    pass

usb = Usb()
usb.dcfg = 0; usb.setup = [0, 0]; usb.stage = IDLE; usb.ep0_from = []; usb.ep0_left = 0; usb.ep0_short = 0
usb.ep0_last = 0; usb.configured = 0; usb.receive_armed = 0; usb.receive_halted = 0; usb.receive_bytes = []
usb.send_busy = 0; usb.send_halted = 0; usb.send_empty_owed = 0; usb.started = 0
usb.configuration = 0; usb.line_state = 0; usb.after = 0; usb.new_address = 0
usb.tx = []

def R(offset):
    return r(USB + offset)

usb.writes = 0

def W(offset, value):
    usb.writes += 1
    w(USB + offset, value & 0xffffffff)

def OR(offset, bits):
    W(offset, R(offset) | bits)

# ---- start-up (stm32f411_usb_start, chipsharp_dwc2_usb_reset, chipsharp_dwc2_usb_start) ----

def startup():
    OR(GUSBCFG, GUSBCFG_PHYSEL)
    R(GRSTCTL)
    W(GRSTCTL, GRSTCTL_CSRST)
    R(GRSTCTL)
    R(GRSTCTL)
    W(GCCFG, GCCFG_PWRDWN | GCCFG_NOVBUSSENS)
    W(GUSBCFG, (R(GUSBCFG) & ~(GUSBCFG_FHMOD | GUSBCFG_TRDT_MASK)) | GUSBCFG_FDMOD | GUSBCFG_PHYSEL | (6 << 10))
    W(PCGCCTL, 0)
    usb.dcfg = (R(DCFG) & ~DCFG_FIELDS) | DCFG_DSPD_FULL | DCFG_NZLSOHSK
    W(DCFG, usb.dcfg)
    W(DCTL, DCTL_SDIS)
    W(GINTMSK, 0)
    W(GINTSTS, 0xffffffff)
    W(GOTGINT, 0xffffffff)
    W(GINTMSK, GINT_USBRST | GINT_ENUMDNE | GINT_RXFLVL | GINT_IEPINT | GINT_OEPINT)
    W(GAHBCFG, GAHBCFG_GINT)
    usb.stage = IDLE
    usb.started = 1

def connect():
    W(DCTL, 0)

def disconnect():
    W(DCTL, DCTL_SDIS)

# ---- the core ----

def flush(command):
    W(GRSTCTL, command)
    R(GRSTCTL)

def push(n, data):
    i = 0
    while i < len(data):
        word = 0
        j = 0
        while j < 4 and i + j < len(data):
            word |= data[i + j] << (8 * j)
            j += 1
        W(FIFO(n), word)
        i += 4

def pop(count, room):
    out = []
    i = 0
    while i < count:
        word = R(FIFO(0))
        j = 0
        while j < 4 and i + j < room:
            out.append((word >> (8 * j)) & 0xff)
            j += 1
        i += 4
    return out

def in_send(n, data):
    W(DIEPTSIZ(n), TSIZ_ONE_PACKET | len(data))
    OR(DIEPCTL(n), EPCTL_EPENA | EPCTL_CNAK)
    push(n, data)

def in_disable(n):
    if (R(DIEPCTL(n)) & EPCTL_EPENA) != 0:
        OR(DIEPCTL(n), EPCTL_SNAK)
        R(DIEPINT(n))
        OR(DIEPCTL(n), EPCTL_EPDIS | EPCTL_SNAK)
        R(DIEPINT(n))
        W(DIEPINT(n), DIEPINT_INEPNE | EPINT_EPDISD)
    flush((n << 6) | GRSTCTL_TXFFLSH)

def set_address(address):
    usb.dcfg = (usb.dcfg & ~DCFG_DAD) | ((address & 0x7f) << 4)
    W(DCFG, usb.dcfg)

# ---- endpoint 0 ----

def ep0_send():
    count = min(usb.ep0_left, PACKET)
    in_send(0, usb.ep0_from[:count])
    usb.ep0_from = usb.ep0_from[count:]
    usb.ep0_left -= count
    usb.ep0_last = 1 if (count < PACKET or (usb.ep0_left == 0 and not usb.ep0_short)) else 0
    if usb.ep0_left == 0 and count == PACKET:
        usb.ep0_short = 0

def ep0_receive_next():
    W(DOEPTSIZ(0), TSIZ_SETUPS | TSIZ_ONE_PACKET | PACKET)
    OR(DOEPCTL(0), EPCTL_EPENA | EPCTL_CNAK)

def ep0_status_in():
    usb.stage = STATUS_IN
    in_send(0, [])

def descriptor(kind, index):
    table = {0x100: DEVICE, 0x200: CONFIGURATION, 0x300: LANGUAGES}
    return table.get((kind << 8) | index)

def usb_setup(b):
    kind = b[0]; request = b[1]; value = b[2] | (b[3] << 8); index = b[4] | (b[5] << 8)
    usb.after = 0
    if (kind & 0x60) == 0x00:
        if request == 6:
            data = descriptor(value >> 8, value & 0xff)
            if data is None:
                return (STALL, None)
            return (SEND, data)
        if request == 5:
            usb.new_address = value & 0x7f
            usb.after = 1
            return (STATUS, None)
        if request == 9:
            if (kind & 0x1f) != 0 or value > 1:
                return (STALL, None)
            configure(value)
            usb.configuration = value
            usb.line_state = 0
            return (STATUS, None)
        return (STALL, None)
    if (kind & 0x60) == 0x20:
        recipient = kind & 0x1f
        if (recipient != 1 and recipient != 0) or (index & 0xff) != 0:
            return (STALL, None)
        if request == 0x22:
            usb.line_state = value & 3
            usb.after = 2
            return (STATUS, None)
        return (STALL, None)
    return (STALL, None)

def setup_received():
    W(DOEPTSIZ(0), TSIZ_SETUPS | TSIZ_ONE_PACKET | SETUP_BYTES)
    usb.stage = IDLE
    b = [(usb.setup[i // 4] >> (8 * (i % 4))) & 0xff for i in range(8)]
    asked = b[6] | (b[7] << 8)
    (answer, data) = usb_setup(b)
    if answer == SEND:
        usb.ep0_from = list(data)
        length = CONFIGURATION[2] if data is CONFIGURATION else data[0]
        usb.ep0_left = min(length, asked)
        usb.ep0_short = 1 if usb.ep0_left < asked else 0
        usb.stage = DATA_IN
        ep0_send()
    elif answer == STATUS:
        if b[0] == 0x00 and b[1] == 5:
            set_address(b[2])
        ep0_status_in()
    else:
        OR(DIEPCTL(0), EPCTL_STALL)
        OR(DOEPCTL(0), EPCTL_STALL)

def status_done():
    after = usb.after
    usb.after = 0
    if after == 1:
        set_address(usb.new_address)
    elif after == 2 and usb.line_state != 0:
        app_open()

def ep0_in_done():
    if usb.stage == DATA_IN:
        if usb.ep0_last:
            usb.stage = STATUS_OUT
            ep0_receive_next()
        else:
            ep0_send()
    elif usb.stage == STATUS_IN:
        usb.stage = IDLE
        status_done()

def ep0_out_done():
    if usb.stage == STATUS_OUT:
        usb.stage = IDLE

# ---- the function's endpoints ----

def receive_arm():
    if not usb.configured or usb.receive_armed or usb.receive_halted:
        return
    W(DOEPTSIZ(2), TSIZ_ONE_PACKET | PACKET)
    OR(DOEPCTL(2), EPCTL_EPENA | EPCTL_CNAK)
    usb.receive_armed = 1

def send_next():
    if not usb.configured or usb.send_busy or usb.send_halted:
        return
    data = usb.tx[:PACKET]
    usb.tx = usb.tx[PACKET:]
    if len(data) == 0 and not usb.send_empty_owed:
        return
    usb.send_empty_owed = 1 if len(data) == PACKET else 0
    in_send(3, data)
    usb.send_busy = 1

def configure(on):
    active = EPCTL_USBAEP if on else 0
    in_disable(1)
    in_disable(3)
    W(DIEPCTL(1), active | EPCTL_EPTYP_INTERRUPT | 16 | (1 << 22) | EPCTL_SD0PID | EPCTL_SNAK)
    W(DIEPCTL(3), active | EPCTL_EPTYP_BULK | PACKET | (3 << 22) | EPCTL_SD0PID | EPCTL_SNAK)
    usb.receive_armed = 1 if (R(DOEPCTL(2)) & EPCTL_EPENA) != 0 else 0
    W(DOEPCTL(2), active | EPCTL_EPTYP_BULK | PACKET | EPCTL_SD0PID | (EPCTL_CNAK if usb.receive_armed else EPCTL_SNAK))
    W(DAINTMSK, 1 | (1 << 16) | (((1 << 1) | (1 << 3) | (1 << 18)) if on else 0))
    usb.configured = on
    usb.receive_halted = 0; usb.send_busy = 0; usb.send_halted = 0; usb.send_empty_owed = 0
    receive_arm()

# ---- the bus ----

def bus_reset():
    for n in range(4):
        OR(DOEPCTL(n), EPCTL_SNAK)
        if (R(DIEPCTL(n)) & EPCTL_EPENA) != 0:
            OR(DIEPCTL(n), EPCTL_SNAK | EPCTL_EPDIS)
    W(DAINTMSK, 1 | (1 << 16))
    W(DOEPMSK, DOEPMSK_STUPM | DOEPMSK_XFRCM)
    W(DIEPMSK, DIEPMSK_XFRCM | DIEPMSK_TOM)
    W(GRXFSIZ, 64)
    W(DIEPTXF0, (16 << 16) | 64)
    W(DIEPTXF(1), (16 << 16) | 80)
    W(DIEPTXF(2), (16 << 16) | 96)
    W(DIEPTXF(3), (32 << 16) | 112)
    flush(GRSTCTL_TXFNUM_ALL | GRSTCTL_TXFFLSH)
    flush(GRSTCTL_RXFFLSH)
    set_address(0)
    W(DOEPTSIZ(0), TSIZ_SETUPS | TSIZ_ONE_PACKET | SETUP_BYTES)
    usb.configured = 0; usb.receive_armed = 0; usb.receive_halted = 0; usb.receive_bytes = []
    usb.send_busy = 0; usb.send_halted = 0; usb.send_empty_owed = 0; usb.stage = IDLE
    usb.configuration = 0; usb.line_state = 0; usb.after = 0

def receive_fifo():
    status = R(GRXSTSP)
    endpoint = status & 0xf
    count = (status >> 4) & 0x7ff
    kind = (status >> 17) & 0xf
    if kind == 6:
        usb.setup[0] = R(FIFO(0))
        usb.setup[1] = R(FIFO(0))
    elif kind == 2:
        if endpoint == 2:
            usb.receive_bytes = pop(count, min(count, PACKET))
        else:
            pop(count, 0)

def interrupt():
    if not usb.started:
        return
    status = R(GINTSTS) & R(GINTMSK)
    if (status & GINT_USBRST) != 0:
        W(GINTSTS, GINT_USBRST)
        bus_reset()
    if (status & GINT_ENUMDNE) != 0:
        W(GINTSTS, GINT_ENUMDNE)
        W(DIEPCTL(0), R(DIEPCTL(0)) & ~3)
        OR(DCTL, DCTL_CGINAK)
    entries = 0
    while entries < 64 and (R(GINTSTS) & GINT_RXFLVL) != 0:
        receive_fifo()
        entries += 1
    daint = R(DAINT) & R(DAINTMSK)
    for n in range(4):
        if (daint & (1 << (16 + n))) != 0:
            events = R(DOEPINT(n))
            W(DOEPINT(n), events)
            if n == 0 and (events & DOEPINT_STUP) != 0:
                setup_received()
            elif (events & EPINT_XFRC) != 0 and (events & DOEPINT_STPKTRX) == 0:
                if n == 0:
                    ep0_out_done()
                elif n == 2:
                    app_received(usb.receive_bytes)
                    usb.receive_bytes = []
                    usb.receive_armed = 0
                    receive_arm()
        if (daint & (1 << n)) != 0:
            events = R(DIEPINT(n))
            W(DIEPINT(n), events)
            if (events & EPINT_XFRC) != 0:
                if n == 0:
                    ep0_in_done()
                elif n == 3:
                    usb.send_busy = 0
                    send_next()

# ---- the console: an echo ----

def app_open():
    usb.tx += [ord(c) for c in 'open\r\n']

def app_received(data):
    usb.tx += data

def say(kind):
    if kind == 'greeting':
        usb.tx += [ord('a') + (i % 26) for i in range(100)]
    elif kind == 'line':
        usb.tx += [ord('0') + (i % 10) for i in range(62)] + [13, 10]
    send_next()

# the steps' interrupt pass: while the core's line is up, the interrupt, until a pass writes nothing (the core's model
# can keep its line up with nothing to do: the firmware's handler would run again and again, reading, until the next
# write), then what waits to go
def isr():
    passes = 0
    while chip_p('usb').IRQ.IsSet and passes < 20:
        chip_emit('isr 1')
        before = usb.writes
        interrupt()
        passes += 1
        if usb.writes == before:
            break
    if len(usb.tx) > 0:
        chip_emit('send')
        send_next()

# ---- the steps' other asks (call NAME) ----

def nak_out():
    OR(DOEPCTL(2), EPCTL_SNAK)

def cnak_out():
    OR(DOEPCTL(2), EPCTL_CNAK)

def flush_rx():
    flush(GRSTCTL_RXFFLSH)

def flush_tx3():
    flush((3 << 6) | GRSTCTL_TXFFLSH)

def flush_tx_all():
    flush(GRSTCTL_TXFNUM_ALL | GRSTCTL_TXFFLSH)

# EP3 armed for 8 bytes and given 4: a packet the host cannot take yet
def partial_tx():
    W(DIEPTSIZ(3), TSIZ_ONE_PACKET | 8)
    OR(DIEPCTL(3), EPCTL_EPENA | EPCTL_CNAK)
    W(FIFO(3), 0x34333231)
    R(DTXFSTS0 + 0x20 * 3)

def finish_tx():
    W(FIFO(3), 0x38373635)
    R(DTXFSTS0 + 0x20 * 3)

# endpoint 0 made a bulk endpoint, and back: the host's setup endpoint refused meanwhile
def ep0_bulk():
    OR(DIEPCTL(0), EPCTL_EPTYP_BULK)

def ep0_control():
    W(DIEPCTL(0), R(DIEPCTL(0)) & ~(3 << 18))

def unmask_srq():
    OR(GINTMSK, 1 << 30)

def clear_srq():
    W(GINTSTS, 1 << 30)

def mask_all():
    W(GAHBCFG, 0)

def unmask_all():
    W(GAHBCFG, GAHBCFG_GINT)
