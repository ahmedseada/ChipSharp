// ChipSharp runtime for the Raspberry Pi RP2040 and RP2350: ChipSharp.Hardware.SpiPeripheral, the chip as a device (a
// peripheral, "slave" in the datasheets) on an SPI bus, on the two PL022 controllers both chips have. What differs
// between them (addresses, interrupts, pins) is in rp2040_device.h and rp2350_device.h. Only a program that uses
// SpiPeripheral has this file (ChipSharp.Abstractions' DeviceModeRuntime).
//
//   ChipSharp_Runtime_SpiPeripheralOpen    the controller set up as a peripheral with the program's two buffers
//   ChipSharp_Runtime_SpiPeripheralRead    the transfer that waits
//   ChipSharp_Runtime_SpiPeripheralReply   what the next transfer gets
//   ChipSharp_Runtime_SpiPeripheralClose   off the bus
//
// Two interrupts do the work, whether the program has an [Interrupt(Event.SpiPeripheral)] method or asks in Main: the
// PL022's when 4 bytes have come, which stores them and gives as many to send, and IO_IRQ_BANK0's at the select pin's
// rising edge, which ends the transfer, calls the method (RP2_SPI_PERIPHERAL_EVENT; a weak one that does nothing without
// it) and makes the controller ready for the next. Every interrupt of the runtime has one priority, so nothing comes in
// between, and a long handler of any event delays these two.
//
// How the controller behaves (RP2040 datasheet, release 14, 4.4; the RP2350's is 12.3, the same text but for TX):
//
//   - The clock may be up to a twelfth of clk_peri (4.4.3.4, "Clock ratios"): 10.4 MHz on the RP2040, 12.5 MHz on the
//     RP2350. The FIFOs hold 8 bytes each way: a transfer of 8 bytes or fewer needs nothing of the program while it
//     runs, a longer one these interrupts, within the time of 4 bytes.
//   - Modes 1 and 3 only (the clock's phase 1). With phase 0 "the slave select pin freezes the data in its serial
//     peripheral register", so "the master device must raise the SSPFSSIN pin of the slave device between each data
//     transfer" (4.4.3.10; 4.4.3.12 for mode 2): a select low for a whole transfer, as controllers do, would give one
//     byte. Open refuses modes 0 and 2, and so does chipsharp check.
//   - The transmit FIFO empties only by being sent or through the block's reset (RESETS), so what was made ready and
//     not sent goes out with a reset, about a microsecond: at the end of each transfer, and for a Reply between two.
//   - The RP2040 always drives TX, selected or not (4.4, "The SPI TX pin function is wired to always assert the pad output
//     enable"): alone on its bus, or behind a buffer. The RP2350 lets go of it when not selected (12.3.1).

#if __has_include("rp2040_device.h")
#include "rp2040_device.h"
#else
#include "rp2350_device.h"
#endif

// The registers of an SPI controller (RP2040 datasheet 4.4.4, RP2350's 12.3.5)
#define SSPCR0 0x000u
#define SSPCR1 0x004u
#define SSPDR 0x008u
#define SSPSR 0x00cu
#define SSPCPSR 0x010u
#define SSPIMSC 0x014u
#define SSPRIS 0x018u
#define SSPICR 0x020u

#define CR0_8_BITS 7u        // DSS: 8 bits; FRF 0: Motorola's SPI
#define CR0_CPOL (1u << 6)   // SPO: the clock high when idle
#define CR0_CPHA (1u << 7)   // SPH: bits read on the clock's second edge
#define CR1_ENABLE (1u << 1) // SSE
#define CR1_PERIPHERAL (1u << 2) // MS: slave
#define SR_TX_NOT_FULL (1u << 1)
#define SR_RX_NOT_EMPTY (1u << 2)
#define INTR_RX_OVERRUN (1u << 0) // a byte lost: the receive FIFO was full
#define INTR_RX_HALF_FULL (1u << 2)

// A pin's 4 bits in IO_BANK0's interrupt registers: levels in the low two, edges in the high two (2.19.3)
#define EDGE_FELL 4u
#define EDGE_ROSE 8u
#define EDGE_BIT(pin, edge) ((edge) << (4u * ((u32)(pin) % 8u)))
#define EVERY_EDGE 0xccccccccu

#define BUS_COUNT 2
#define FILLER 0xffu

// The role of a pin in function 1 is its number modulo 4 (RP2040 datasheet 2.19.2)
#define ROLE_RX 0
#define ROLE_SELECT 1
#define ROLE_SCK 2
#define ROLE_TX 3

struct peripheral
{
    // the program's buffers, from Open to Close; received is 0 on a bus that is not open
    u8 *received;
    u8 *reply;
    u32 received_size;
    u32 reply_size;
    chipsharp_i32 pins[4]; // by role
    u32 control;           // SSPCR0: the mode

    u32 count;       // the transfer's bytes in received
    u32 reply_count; // the reply's bytes in reply
    u32 sent;        // how many of them are with the controller
    u8 came;         // the transfer has had a byte
    u8 waits;        // the transfer is over, and waits for Read; the next one's bytes are dropped
    u8 spoiled;      // bytes were lost, or the transfer began before the controller was ready: not one for the program
    u8 ending;       // end_transfer runs the program's method, and gets the controller ready after it
};

typedef void (*vector)(void);

static struct peripheral peripherals[BUS_COUNT];

// The vector table in RAM, with this file's handler of IO_IRQ_BANK0 before the one that was there (the pin event's), as
// rp2040_uart.c has its own: each copies the one VTOR names, so whichever comes second has the first's handlers too
static vector vectors_in_ram[RP2_VECTOR_COUNT] __attribute__((aligned(RP2_VECTOR_ALIGNMENT)));
static vector pins_handler;

// The program's [Interrupt(Event.SpiPeripheral)] method takes this one's place.
__attribute__((weak)) void RP2_SPI_PERIPHERAL_EVENT(void)
{
}

// ---- The bytes ---------------------------------------------------------------------------------------------------

static void fill(struct peripheral *peripheral, u32 base)
{
    while ((REG(base + SSPSR) & SR_TX_NOT_FULL) != 0)
    {
        REG(base + SSPDR) = peripheral->sent < peripheral->reply_count ? peripheral->reply[peripheral->sent++] : FILLER;
    }
}

static void take(struct peripheral *peripheral, u32 base)
{
    if ((REG(base + SSPRIS) & INTR_RX_OVERRUN) != 0)
    {
        REG(base + SSPICR) = INTR_RX_OVERRUN; // write 1 to clear
        peripheral->spoiled = 1;
    }

    while ((REG(base + SSPSR) & SR_RX_NOT_EMPTY) != 0)
    {
        u8 byte = (u8)REG(base + SSPDR);
        peripheral->came = 1;
        if (!peripheral->waits && peripheral->count < peripheral->received_size)
        {
            peripheral->received[peripheral->count++] = byte;
        }
    }
}

static u32 selected(const struct peripheral *peripheral)
{
    return ((REG(SIO_GPIO_IN) >> peripheral->pins[ROLE_SELECT]) & 1u) == 0;
}

// The controller afresh, with the reply (or filler) in its FIFO. A transfer that began meanwhile is spoiled: 0 then.
static u32 get_ready(chipsharp_i32 bus)
{
    struct peripheral *peripheral = &peripherals[bus];
    u32 base = RP2_SPI_BASE(bus);
    chipsharp_i32 select = peripheral->pins[ROLE_SELECT];
    REG(IO_BANK0_INTR(select)) = EDGE_BIT(select, EDGE_FELL); // write 1 to clear
    rp2_reset(RP2_SPI_RESET(bus));
    REG(base + SSPCR0) = peripheral->control;
    REG(base + SSPCPSR) = 2; // unused as a peripheral, but 0 is not a divider
    REG(base + SSPCR1) = CR1_PERIPHERAL;
    peripheral->sent = 0;
    peripheral->came = 0;
    fill(peripheral, base);
    REG(base + SSPIMSC) = INTR_RX_OVERRUN | INTR_RX_HALF_FULL;
    REG(base + SSPCR1) = CR1_PERIPHERAL | CR1_ENABLE;
    u32 began = selected(peripheral) || (REG(IO_BANK0_INTR(select)) & EDGE_BIT(select, EDGE_FELL)) != 0;
    peripheral->spoiled = (u8)began;
    return !began;
}

// 4 bytes have come, or one was lost
static void move_bytes(chipsharp_i32 bus)
{
    struct peripheral *peripheral = &peripherals[bus];
    u32 base = RP2_SPI_BASE(bus);
    take(peripheral, base);
    fill(peripheral, base);
}

// The select pin went high: the transfer is over.
static void end_transfer(chipsharp_i32 bus)
{
    struct peripheral *peripheral = &peripherals[bus];
    take(peripheral, RP2_SPI_BASE(bus));
    if (selected(peripheral))
    {
        peripheral->spoiled = 1; // the next one has begun before this one was dealt with: whose bytes they are is lost
    }

    if (!peripheral->came && !peripheral->spoiled)
    {
        return; // selected and let go without a byte: still ready
    }

    if (!peripheral->waits)
    {
        peripheral->waits = !peripheral->spoiled;
        if (peripheral->spoiled)
        {
            peripheral->count = 0;
        }
    }

    peripheral->reply_count = 0; // sent once
    peripheral->came = 0;
    if (peripheral->waits)
    {
        peripheral->ending = 1;
        RP2_SPI_PERIPHERAL_EVENT();
        peripheral->ending = 0;
    }

    if (peripheral->received != 0) // else the method has closed it
    {
        get_ready(bus);
    }
}

// The vector table's entries for the two controllers (weak ones of the runtime's otherwise)
void RP2_SPI0_HANDLER(void);
void RP2_SPI1_HANDLER(void);

void RP2_SPI0_HANDLER(void)
{
    move_bytes(0);
}

void RP2_SPI1_HANDLER(void)
{
    move_bytes(1);
}

// ---- The select pins' edges --------------------------------------------------------------------------------------

// IO_IRQ_BANK0: the select pins' rising edges, and then the pin event's handler if a pin the program watches changed. It
// clears every edge the interrupt came for, so this file's pins are held back while it runs, or one of theirs would be
// lost: such an edge stays latched (INTR) and makes the interrupt come again.
static void pins_changed(void)
{
    for (chipsharp_i32 bus = 0; bus < BUS_COUNT; bus++)
    {
        chipsharp_i32 select = peripherals[bus].pins[ROLE_SELECT];
        if (peripherals[bus].received != 0 && (REG(IO_BANK0_INTR(select)) & EDGE_BIT(select, EDGE_ROSE)) != 0)
        {
            REG(IO_BANK0_INTR(select)) = EDGE_BIT(select, EDGE_ROSE); // write 1 to clear
            end_transfer(bus);
        }
    }

    u32 held = 0;
    for (chipsharp_i32 bus = 0; bus < BUS_COUNT; bus++)
    {
        if (peripherals[bus].received != 0)
        {
            chipsharp_i32 select = peripherals[bus].pins[ROLE_SELECT];
            REG(IO_BANK0_PROC0_INTE(select) + ALIAS_CLEAR) = EDGE_BIT(select, EDGE_ROSE);
            held |= 1u << bus;
        }
    }

    u32 edges = 0;
    for (u32 bank = 0; bank < RP2_EDGE_BANKS; bank++)
    {
        edges |= REG(IO_BANK0_PROC0_INTS(bank)) & EVERY_EDGE;
    }

    if (edges != 0)
    {
        pins_handler();
    }

    for (chipsharp_i32 bus = 0; bus < BUS_COUNT; bus++)
    {
        if ((held & (1u << bus)) != 0 && peripherals[bus].received != 0)
        {
            chipsharp_i32 select = peripherals[bus].pins[ROLE_SELECT];
            REG(IO_BANK0_PROC0_INTE(select) + ALIAS_SET) = EDGE_BIT(select, EDGE_ROSE);
        }
    }
}

// Puts pins_changed before the handler of IO_IRQ_BANK0 there is, once. Interrupts are off.
static void take_pins_interrupt(void)
{
    vector *table = (vector *)REG(RP2_VTOR);
    if (table[16u + RP2_IRQ_IO_BANK0] == pins_changed)
    {
        return;
    }

    for (u32 i = 0; i < RP2_VECTOR_COUNT; i++)
    {
        vectors_in_ram[i] = table[i];
    }

    pins_handler = vectors_in_ram[16u + RP2_IRQ_IO_BANK0];
    vectors_in_ram[16u + RP2_IRQ_IO_BANK0] = pins_changed;
    REG(RP2_VTOR) = (u32)vectors_in_ram;
    __asm__ volatile("dsb\n\tisb" : : : "memory");
}

// ---- The program's functions -------------------------------------------------------------------------------------

static void check_bus(chipsharp_i32 bus)
{
    if (bus < 0 || bus >= BUS_COUNT)
    {
        chipsharp_hardware_failure("System.ArgumentException: SPI bus {0} does not exist: the " RP2_CHIP
            " has bus 0 and bus 1 (SPI0 and SPI1). (Parameter 'bus')", (int)bus, 0, 0, 0);
    }
}

static struct peripheral *opened(chipsharp_i32 bus)
{
    check_bus(bus);
    if (peripherals[bus].received == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: SPI{0} is not open as a peripheral: call "
            "SpiPeripheral.Open({0}, sck, tx, rx, select, mode, received, reply) first.", (int)bus, 0, 0, 0);
    }

    return &peripherals[bus];
}

// Function 1 of a GPIO: SPI0's in GPIO 0-7 and 16-23, SPI1's in 8-15 and 24-29, its role the number modulo 4.
static u32 is_pin(chipsharp_i32 pin, chipsharp_i32 bus, chipsharp_i32 role)
{
    return pin >= 0 && pin < RP2_PIN_COUNT && ((pin >> 3) & 1) == bus && (pin & 3) == role;
}

static void check_pin(chipsharp_i32 pin, chipsharp_i32 bus, chipsharp_i32 role)
{
    if (is_pin(pin, bus, role))
    {
        return;
    }

    const char *text =
        role == ROLE_SCK ? "System.ArgumentException: GPIO {0} is not an SCK pin of SPI{1}: GPIO {2} is one. (Parameter 'sck')"
        : role == ROLE_TX ? "System.ArgumentException: GPIO {0} is not a TX pin of SPI{1}: GPIO {2} is one. (Parameter 'tx')"
        : role == ROLE_RX ? "System.ArgumentException: GPIO {0} is not an RX pin of SPI{1}: GPIO {2} is one. (Parameter 'rx')"
        : "System.ArgumentException: GPIO {0} is not a chip select (CSn) pin of SPI{1}: GPIO {2} is one. (Parameter 'select')";
    chipsharp_hardware_failure(text, (int)pin, (int)bus, (int)((bus == 0 ? 16 : 8) + role), 0);
}

void ChipSharp_Runtime_SpiPeripheralOpen(chipsharp_i32 bus, chipsharp_i32 sck, chipsharp_i32 tx, chipsharp_i32 rx,
    chipsharp_i32 select, chipsharp_i32 mode, chipsharp_u8 *received, chipsharp_i32 received_count, chipsharp_u8 *reply,
    chipsharp_i32 reply_count)
{
    check_bus(bus);
    check_pin(sck, bus, ROLE_SCK);
    check_pin(tx, bus, ROLE_TX);
    check_pin(rx, bus, ROLE_RX);
    check_pin(select, bus, ROLE_SELECT);
    if (mode != 1 && mode != 3)
    {
        chipsharp_hardware_failure("System.ArgumentException: The " RP2_CHIP " cannot be an SPI peripheral in mode {0}: in "
            "modes 0 and 2 it takes one byte per select. Use mode 1 or 3, on the controller too. (Parameter 'mode')",
            (int)mode, 0, 0, 0);
    }

    if (received_count <= 0 || reply_count <= 0)
    {
        chipsharp_hardware_failure("System.ArgumentException: SpiPeripheral.Open's received and reply buffers need a byte "
            "or more each: they have {0} and {1}.", (int)received_count, (int)reply_count, 0, 0);
    }

    ChipSharp_Runtime_SpiPeripheralClose(bus); // open already: afresh
    u32 before = rp2_mask();
    struct peripheral *peripheral = &peripherals[bus];
    *peripheral = (struct peripheral){.received = received, .reply = reply, .received_size = (u32)received_count,
        .reply_size = (u32)reply_count, .pins = {[ROLE_RX] = rx, [ROLE_SELECT] = select, [ROLE_SCK] = sck, [ROLE_TX] = tx},
        .control = CR0_8_BITS | CR0_CPHA | (mode == 3 ? CR0_CPOL : 0u)};

    // the select's pull-up: not selected while no controller is there
    rp2_connect(select, FUNCTION_SPI, 1);
    rp2_connect(sck, FUNCTION_SPI, 0);
    rp2_connect(rx, FUNCTION_SPI, 0);
    get_ready(bus);
    rp2_connect(tx, FUNCTION_SPI, 0);

    take_pins_interrupt();
    REG(IO_BANK0_INTR(select)) = EDGE_BIT(select, EDGE_ROSE); // write 1 to clear
    REG(IO_BANK0_PROC0_INTE(select) + ALIAS_CLEAR) = EDGE_BIT(select, 0xfu);
    REG(IO_BANK0_PROC0_INTE(select) + ALIAS_SET) = EDGE_BIT(select, EDGE_ROSE);
    rp2_enable_irq(RP2_IRQ_IO_BANK0);
    rp2_enable_irq(RP2_IRQ_SPI(bus));
    rp2_unmask(before);
}

chipsharp_i32 ChipSharp_Runtime_SpiPeripheralRead(chipsharp_i32 bus, chipsharp_u8 *data, chipsharp_i32 count)
{
    struct peripheral *peripheral = opened(bus);
    u32 before = rp2_mask();
    u32 given = 0;
    if (peripheral->waits)
    {
        while (given < peripheral->count && (chipsharp_i32)given < count)
        {
            data[given] = peripheral->received[given];
            given++;
        }

        peripheral->count = 0;
        peripheral->waits = 0;
        if (peripheral->came || selected(peripheral))
        {
            peripheral->spoiled = 1; // another is under way, whose bytes were dropped so far: lost whole
        }
    }

    rp2_unmask(before);
    return (chipsharp_i32)given;
}

chipsharp_i32 ChipSharp_Runtime_SpiPeripheralReply(chipsharp_i32 bus, const chipsharp_u8 *data, chipsharp_i32 count)
{
    struct peripheral *peripheral = opened(bus);
    if (count < 0 || (u32)count > peripheral->reply_size)
    {
        chipsharp_hardware_failure("System.ArgumentException: A reply of {0} bytes is longer than the reply buffer "
            "SpiPeripheral.Open was given ({1} bytes). (Parameter 'data')", (int)count, (int)peripheral->reply_size, 0, 0);
    }

    // between two transfers only: not while one is under way, or over with its interrupt still to come
    u32 before = rp2_mask();
    chipsharp_i32 select = peripheral->pins[ROLE_SELECT];
    u32 taken = !peripheral->waits && !peripheral->came && !selected(peripheral)
        && (REG(IO_BANK0_INTR(select)) & EDGE_BIT(select, EDGE_ROSE)) == 0;
    if (taken)
    {
        for (chipsharp_i32 i = 0; i < count; i++)
        {
            peripheral->reply[i] = data[i];
        }

        peripheral->reply_count = (u32)count;
        if (!peripheral->ending) // in the event's method end_transfer does it, once
        {
            taken = get_ready(bus);
        }
    }

    rp2_unmask(before);
    return (chipsharp_i32)taken;
}

void ChipSharp_Runtime_SpiPeripheralClose(chipsharp_i32 bus)
{
    check_bus(bus);
    u32 before = rp2_mask();
    struct peripheral *peripheral = &peripherals[bus];
    if (peripheral->received != 0)
    {
        chipsharp_i32 select = peripheral->pins[ROLE_SELECT];
        rp2_disable_irq(RP2_IRQ_SPI(bus));
        REG(IO_BANK0_PROC0_INTE(select) + ALIAS_CLEAR) = EDGE_BIT(select, 0xfu);
        for (u32 role = 0; role < 4; role++)
        {
            rp2_release(peripheral->pins[role]);
        }

        rp2_hold_in_reset(RP2_SPI_RESET(bus));
        peripheral->received = 0;
    }

    rp2_unmask(before);
}
