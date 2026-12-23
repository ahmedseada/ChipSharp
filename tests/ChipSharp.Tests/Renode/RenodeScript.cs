namespace ChipSharp.Tests.Renode;

/// <summary>
/// The Python (Renode's IronPython, 2.7) a run includes in Renode's monitor to watch the chip: hooks on the writes to the
/// GPIO ports' registers, which keep a model of each pin (input, pulled, driven low or high, a peripheral's) and write
/// each change to the events file with its virtual time; hooks on the serial ports' speed registers; a receiver on each
/// pin's line, for the edges a peripheral makes on it (PWM); and <c>chipsharp_drive</c>, which the run calls to drive a
/// pin from outside. Each line of the events file is "milliseconds what": <c>pin 29 high</c>, <c>edge 8 1</c>,
/// <c>baud 0 115200</c>.
/// </summary>
/// <remarks>
/// Renode's GPIO models have no pulls: an input nothing drives reads 0. The models here drive such an input to its pull's
/// level when the program turns a pull on or off (a pin the run drives from outside is the run's), as the pad's resistor
/// would; that is all they add to Renode's chip. (Renode's nRF52840 GPIO has pulls, but not for a pin that was an output
/// before: <see cref="NrfGpio"/> does the same for it.)
/// </remarks>
internal static class RenodeScript
{
    /// <summary>What every machine's script starts with; EVENTS_FILE is replaced with the events file's path.</summary>
    public const string Common = """
        import clr
        from Antmicro.Renode.Peripherals.Bus import SysbusAccessWidth, Access
        from Antmicro.Renode.Core import IGPIOReceiver

        chipsharp_machine = monitor.Machine
        chipsharp_bus = chipsharp_machine.SystemBus
        chipsharp_events = open(r'EVENTS_FILE', 'w')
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


        """;

    /// <summary>
    /// The STM32F1's GPIO (RM0008 9.2): CRL and CRH, four bits a pin (MODE: 00 input, else an output; CNF of an input 00
    /// analog, 01 floating, 10 pulled by ODR's bit; of an output 00 push-pull, 01 open-drain, 10 and 11 a peripheral's),
    /// ODR, BSRR (set in bits 0-15, reset in 16-31, set first) and BRR (reset).
    /// </summary>
    public const string Stm32f1Gpio = """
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


        """;

    /// <summary>
    /// The GPIO of the STM32F2/F4/F7/H7 (RM0383 8.4 for the STM32F411, RM0433 11.4 for the STM32H743): MODER, two bits a
    /// pin (00 input, 01 output, 10 a peripheral's, 11 analog), OTYPER (1: open-drain), PUPDR (01 up, 10 down), ODR, BSRR
    /// (set in bits 0-15, reset in 16-31, set first). The Black Pill's (the STM32F411CE's, in Renode's STM32F412): its
    /// examples and the conformance cases run through it (BlackPillRenodeTests: the LED, the KEY's pull-up and presses, the
    /// traffic lights, TIM1's PWM on PA8); the STM32H743's to come has the same GPIO. The reset values differ by port
    /// (MODER's debug pins on port A and B): the model starts from what the registers read when the run starts.
    /// </summary>
    public const string Stm32Gpio = """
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


        """;

    /// <summary>
    /// The nRF52840's GPIO (Nordic's nRF52840 Product Specification v1.11, "GPIO"), a port from its base (P0 at
    /// 0x50000000, P1 at 0x50000300): OUT (0x504), OUTSET (0x508) and OUTCLR (0x50C), the levels driven; DIR (0x514),
    /// DIRSET (0x518) and DIRCLR (0x51C), the outputs; PIN_CNF[n] (0x700 + 4n): DIR (bit 0, the same as DIR's), INPUT (bit
    /// 1), PULL (bits 3-2: 1 down, 3 up) and DRIVE (bits 10-8: S0D1 and H0D1 let a 1 go, D0S1 and D0H1 a 0). Renode's
    /// NRF52840_GPIO has the pulls until something drives the pin, but not after a pin was an output (it takes the
    /// level of then as the input's): as the STM32 models, this one drives an input nothing outside drives to its pull's
    /// level. A peripheral's pins (PSEL) are not GPIO's in Renode, so no pin is "alternate". And the speed of UARTE0 from
    /// its BAUDRATE register: the UARTE's values for the speeds it has (the SVD's, from the Product Specification's
    /// table), else BAUDRATE * 16 MHz / 2^32.
    /// </summary>
    public const string NrfGpio = """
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


        """;

    /// <summary>
    /// The watch of an SPI controller's transmit register (the H7's TXDR, which the runtime writes a byte at a time; the
    /// STM32F4's DR, which it writes as the whole 32-bit register): each byte the program sends, a line <c>spi 1 2a</c>
    /// (the bus, the byte in hex: the write's low 8 bits, whatever its width), in order with the pins' changes, so that a
    /// chip select's and a D/C pin's levels say what each byte is. A watchpoint hook sees the accesses of its own width
    /// alone, so there is one for each width. The bytes coming back are the controller's to make (Renode's STM32H7_SPI
    /// with no device on it gives 0s back).
    /// </summary>
    public const string SpiWatch = """
        def chipsharp_watch_spi(bus, address):
            def written(cpu, at, width, value):
                chipsharp_emit('spi %d %02x' % (bus, value & 0xFF))
            for width in (SysbusAccessWidth.Byte, SysbusAccessWidth.Word, SysbusAccessWidth.DoubleWord):
                chipsharp_bus.AddWatchpointHook(address, width, Access.Write, written)


        """;

    /// <summary>
    /// A DAC's outputs (the STM32H743's DAC1, RM0433's DAC chapter): hooks on the writes to DAC_CR (ENx, bits 0 and
    /// 16), DHR12R1, DHR12R2, DHR12RD (the steps, 12 bits right-aligned) and DAC_MCR (MODEx, bits 0-2 and 16-18), which
    /// keep a copy of each, and each change of a channel's output written to the events file: <c>dac 4 1.650000
    /// 2048</c> (the pin, VREF+ * step / 4096, the step) while the channel is on in a mode that drives its pin (MODEx
    /// 000-010), <c>dac 4 off</c> while it is off or not on its pin (011, 111); the sample-and-hold modes (100-110) are
    /// not modelled. The buffer's own limits (DS12110 Table 79: 0.2 V to VREF+ - 0.2 V with the buffer on), its
    /// settling and its wake-up are not modelled either: the output is the formula's, at once.
    /// </summary>
    public const string DacWatch = """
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


        """;

    /// <summary>The Python of the GPIO model <paramref name="name"/>.</summary>
    public static string Model(string name) => name switch
    {
        nameof(Stm32f1Gpio) => Stm32f1Gpio,
        nameof(Stm32Gpio) => Stm32Gpio,
        nameof(NrfGpio) => NrfGpio,
        _ => throw new ArgumentException($"No GPIO model {name} for Renode: add it to RenodeScript.", nameof(name)),
    };
}
