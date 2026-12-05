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
/// would; that is all they add to Renode's chip.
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
    /// (set in bits 0-15, reset in 16-31, set first). For the STM32F411 and STM32H743 to come: written from their manuals,
    /// not run yet (the Blue Pill's GPIO is the STM32F1's). The reset values differ by port (MODER's debug pins on port A
    /// and B): the model starts from what the registers read when the run starts.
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
    /// The watch of an SPI controller's transmit register (the H7's TXDR, which the runtime writes a byte at a time): each
    /// byte the program sends, a line <c>spi 1 2a</c> (the bus, the byte in hex), in order with the pins' changes, so that
    /// a chip select's and a D/C pin's levels say what each byte is. The bytes coming back are the controller's to make
    /// (Renode's STM32H7_SPI with no device on it gives 0s back).
    /// </summary>
    public const string SpiWatch = """
        def chipsharp_watch_spi(bus, address):
            def written(cpu, at, width, value):
                chipsharp_emit('spi %d %02x' % (bus, value & 0xFF))
            chipsharp_bus.AddWatchpointHook(address, SysbusAccessWidth.Byte, Access.Write, written)


        """;

    /// <summary>The Python of the GPIO model <paramref name="name"/>.</summary>
    public static string Model(string name) => name switch
    {
        nameof(Stm32f1Gpio) => Stm32f1Gpio,
        nameof(Stm32Gpio) => Stm32Gpio,
        _ => throw new ArgumentException($"No GPIO model {name} for Renode: add it to RenodeScript.", nameof(name)),
    };
}
