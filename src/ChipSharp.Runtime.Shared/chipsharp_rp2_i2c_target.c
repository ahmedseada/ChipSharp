// ChipSharp runtime for the Raspberry Pi RP2040 and RP2350: ChipSharp.Hardware.I2cTarget, the chip as a device (a
// target, "slave" in the datasheets) on an I2C bus, on the two DW_apb_i2c controllers both chips have. What differs
// between them (addresses, interrupts, pins) is in rp2040_device.h and rp2350_device.h. Only a program that uses
// I2cTarget has this file (ChipSharp.Abstractions' DeviceModeRuntime).
//
//   ChipSharp_Runtime_I2cTargetOpen        the controller set up as a target with the program's two buffers
//   ChipSharp_Runtime_I2cTargetRead        the write that waits
//   ChipSharp_Runtime_I2cTargetRequested   a read waits for its first byte
//   ChipSharp_Runtime_I2cTargetReply       what reads get
//   ChipSharp_Runtime_I2cTargetClose       off the bus
//
// The interrupt does the work, whether the program has an [Interrupt(Event.I2cTarget)] method or asks in Main: the
// functions above only change the state below, with interrupts off, and make the interrupt pending. It moves the bytes,
// and calls the method (RP2_I2C_TARGET_EVENT; a weak one that does nothing without it) after each write and at the start
// of each read. Every interrupt of the runtime has one priority, so nothing comes in between.
//
// How the controller behaves (RP2040 datasheet, release 14, 4.3; the RP2350's is 12.2, the same text):
//
//   - A byte the controller of the bus writes goes into the 16-byte receive FIFO and is acknowledged; the first one after
//     the address carries FIRST_DATA_BYTE (4.3.17, IC_DATA_CMD bit 11), which is how two messages in the FIFO are told
//     apart. With RX_FIFO_FULL_HLD_CTRL (IC_CON bit 9) a full FIFO holds SCL low instead of losing bytes: that is the
//     clock held while a write waits for the program and the next one comes, once the FIFO has its 16 bytes.
//   - At a read, and again for each byte the reader acknowledges, the controller holds SCL low and raises RD_REQ until
//     software writes a byte to IC_DATA_CMD and clears the request (4.3.10.1.2, 4.3.10.1.4). This file writes exactly one
//     byte a request, so none is left over for the next read, which would raise TX_ABRT and flush both FIFOs.
//   - It cannot refuse a byte in the middle of a message in a useful way (IC_SLV_DATA_NACK_ONLY changes only while the
//     controller is idle), so the bytes past the program's buffer are acknowledged and dropped.
//   - "It is recommended that the DW_apb_i2c Slave be brought out of reset only when the I2C bus is IDLE", or that the
//     slave is enabled about six ic_clk cycles after the reset (4.3.10.1.1's warning), which Open does.
//   - It answers the general call from reset (IC_ACK_GENERAL_CALL): Open turns that off, the program did not ask for it.

#if __has_include("rp2040_device.h")
#include "rp2040_device.h"
#else
#include "rp2350_device.h"
#endif

// The registers of an I2C controller (RP2040 datasheet 4.3.17, RP2350's 12.2.17)
#define IC_CON 0x00u
#define IC_SAR 0x08u
#define IC_DATA_CMD 0x10u
#define IC_INTR_MASK 0x30u
#define IC_RAW_INTR_STAT 0x34u
#define IC_RX_TL 0x38u
#define IC_CLR_INTR 0x40u
#define IC_CLR_RD_REQ 0x50u
#define IC_CLR_TX_ABRT 0x54u
#define IC_CLR_RX_DONE 0x58u
#define IC_CLR_STOP_DET 0x60u
#define IC_ENABLE 0x6cu
#define IC_STATUS 0x70u
#define IC_RXFLR 0x78u
#define IC_SDA_HOLD 0x7cu
#define IC_ACK_GENERAL_CALL 0x98u
#define IC_CLR_RESTART_DET 0xa8u

#define CON_MASTER (1u << 0)
#define CON_SPEED_FAST (2u << 1)
#define CON_RESTART_EN (1u << 5)
#define CON_SLAVE_DISABLE (1u << 6)
#define CON_STOP_DET_IF_ADDRESSED (1u << 7)
#define CON_RX_FULL_HOLDS (1u << 9)

#define DATA_FIRST (1u << 11) // FIRST_DATA_BYTE: the first byte after the address

#define INTR_RX_FULL (1u << 2)
#define INTR_RD_REQ (1u << 5)
#define INTR_TX_ABRT (1u << 6)
#define INTR_RX_DONE (1u << 7)
#define INTR_STOP_DET (1u << 9)
#define INTR_RESTART_DET (1u << 12)
#define INTR_ENDS (INTR_TX_ABRT | INTR_RX_DONE | INTR_STOP_DET | INTR_RESTART_DET)

#define STATUS_TARGET_BUSY (1u << 6) // SLV_ACTIVITY

#define BUS_COUNT 2
#define LOWEST_ADDRESS 8
#define HIGHEST_ADDRESS 119
#define FILLER 0xffu

struct target
{
    // the program's buffers, from Open to Close; received is 0 on a bus that is not open
    u8 *received;
    u8 *reply;
    u32 received_size;
    u32 reply_size;
    chipsharp_i32 sda;
    chipsharp_i32 scl;

    u32 count;       // the write's bytes in received
    u32 reply_count; // the reply's bytes in reply
    u32 sent;        // how many of them this read has had
    u32 next;        // the first byte of the write after, taken from the FIFO with the end of this one: 0x100 and the byte
    u8 writing;      // a write has begun (count may stay at the buffer's size)
    u8 waits;        // the write is whole, and waits for Read
    u8 owed;         // Read has taken a write, and neither Reply nor another Read has come since: a read is held
    u8 requested;    // a read waits for its first byte, and the program has been told
    u8 reading;      // a read has had its first byte
    u8 ended;        // the bus has stopped, or started again, with a write's bytes here
    u8 late;         // this write came before the one ahead of it was read, whose end may have hidden its own
};

static struct target targets[BUS_COUNT];

// The program's [Interrupt(Event.I2cTarget)] method takes this one's place.
__attribute__((weak)) void RP2_I2C_TARGET_EVENT(void)
{
}

// ---- The interrupt -----------------------------------------------------------------------------------------------

static void store(struct target *target, u32 byte)
{
    target->writing = 1;
    if (target->count < target->received_size)
    {
        target->received[target->count++] = (u8)byte;
    }
}

// Takes the FIFO's bytes into the received buffer: to its end, or to the first byte of another message, which is kept.
// 1 when that one ended this write.
static u32 take_bytes(struct target *target, u32 base)
{
    if (target->next != 0)
    {
        store(target, target->next & 0xffu);
        target->next = 0;
    }

    while (REG(base + IC_RXFLR) != 0)
    {
        u32 data = REG(base + IC_DATA_CMD);
        if ((data & DATA_FIRST) != 0 && target->writing)
        {
            target->next = 0x100u | (data & 0xffu);
            return 1;
        }

        store(target, data);
    }

    return 0;
}

static void serve(chipsharp_i32 bus)
{
    struct target *target = &targets[bus];
    u32 base = RP2_I2C_BASE(bus);
    while (target->received != 0)
    {
        u32 raised = REG(base + IC_RAW_INTR_STAT);

        // the end of a message: of a read (its last byte not acknowledged: RX_DONE), a stop, a repeated start
        if ((raised & INTR_TX_ABRT) != 0)
        {
            (void)REG(base + IC_CLR_TX_ABRT);
            target->requested = 0;
        }

        if ((raised & INTR_RX_DONE) != 0)
        {
            (void)REG(base + IC_CLR_RX_DONE);
        }

        if ((raised & INTR_ENDS) != 0)
        {
            target->reading = 0;
        }

        if ((raised & (INTR_STOP_DET | INTR_RESTART_DET)) != 0)
        {
            (void)REG(base + IC_CLR_STOP_DET);
            (void)REG(base + IC_CLR_RESTART_DET);
            if (target->writing || target->next != 0 || REG(base + IC_RXFLR) != 0)
            {
                target->ended = 1;
            }
        }

        // a write: whole once another message's bytes follow, the bus has stopped or started again, or a read waits
        // (which the controller raises after the write's last byte is in the FIFO). Of several writes that came before
        // the program read the first, the last one's stop may have been taken for another's: an idle controller ends it
        if (!target->waits)
        {
            u32 idle = (REG(base + IC_STATUS) & STATUS_TARGET_BUSY) == 0;
            u32 whole = take_bytes(target, base);
            if (target->writing && (whole || target->ended || (target->late && idle) || (raised & INTR_RD_REQ) != 0))
            {
                target->writing = 0;
                target->waits = 1;
                target->ended = 0;
                target->late = (u8)whole;
                RP2_I2C_TARGET_EVENT();
                continue;
            }
        }

        // a read's next byte, once every write before it has been read
        if ((raised & INTR_RD_REQ) != 0 && !target->waits && !target->writing && target->next == 0)
        {
            if (!target->reading && !target->requested)
            {
                target->requested = 1;
                target->sent = 0;
                RP2_I2C_TARGET_EVENT();
                continue;
            }

            if (target->reading || !target->owed)
            {
                target->requested = 0;
                target->reading = 1;
                REG(base + IC_DATA_CMD) = target->sent < target->reply_count ? target->reply[target->sent++] : FILLER;
                (void)REG(base + IC_CLR_RD_REQ);
                continue;
            }
        }

        break;
    }

    if (target->received == 0)
    {
        return; // the method has closed it
    }

    // what the program must do something about first does not make the interrupt come again: Read and Reply do. The
    // controller holds the clock meanwhile
    u32 mask = INTR_ENDS;
    if (!target->waits)
    {
        mask |= INTR_RX_FULL;
        if (!(target->requested && target->owed))
        {
            mask |= INTR_RD_REQ;
        }
    }

    REG(base + IC_INTR_MASK) = mask;
}

// The vector table's entries for the two controllers (weak ones of the runtime's otherwise)
void RP2_I2C0_HANDLER(void);
void RP2_I2C1_HANDLER(void);

void RP2_I2C0_HANDLER(void)
{
    serve(0);
}

void RP2_I2C1_HANDLER(void)
{
    serve(1);
}

// ---- The program's functions -------------------------------------------------------------------------------------

static void check_bus(chipsharp_i32 bus)
{
    if (bus < 0 || bus >= BUS_COUNT)
    {
        chipsharp_hardware_failure("System.ArgumentException: I2C bus {0} does not exist: the " RP2_CHIP
            " has bus 0 and bus 1 (I2C0 and I2C1). (Parameter 'bus')", (int)bus, 0, 0, 0);
    }
}

static struct target *opened(chipsharp_i32 bus)
{
    check_bus(bus);
    if (targets[bus].received == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: I2C{0} is not open as a target: call I2cTarget.Open("
            "{0}, sda, scl, address, received, reply) first.", (int)bus, 0, 0, 0);
    }

    return &targets[bus];
}

// Function 3 of GPIO n is SDA (n even) or SCL (n odd) of I2C0 or I2C1, by turns: 0 and 1 are I2C0's, 2 and 3 I2C1's.
static u32 is_pin(chipsharp_i32 pin, chipsharp_i32 bus, chipsharp_i32 scl)
{
    return pin >= 0 && pin < RP2_PIN_COUNT && ((pin >> 1) & 1) == bus && (pin & 1) == scl;
}

void ChipSharp_Runtime_I2cTargetOpen(chipsharp_i32 bus, chipsharp_i32 sda, chipsharp_i32 scl, chipsharp_i32 address,
    chipsharp_u8 *received, chipsharp_i32 received_count, chipsharp_u8 *reply, chipsharp_i32 reply_count)
{
    check_bus(bus);
    if (!is_pin(sda, bus, 0))
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is not an SDA pin of I2C{1}: its SDA pins are GPIO "
            "{2} and every fourth after it. (Parameter 'sda')", (int)sda, (int)bus, (int)(2 * bus), 0);
    }

    if (!is_pin(scl, bus, 1))
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is not an SCL pin of I2C{1}: its SCL pins are GPIO "
            "{2} and every fourth after it. (Parameter 'scl')", (int)scl, (int)bus, (int)(2 * bus + 1), 0);
    }

    if (address < LOWEST_ADDRESS || address > HIGHEST_ADDRESS)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: {0} is not an address an I2C target can have: they "
            "are 8 to 119 (0x08 to 0x77); the I2C bus reserves the others. (Parameter 'address')", (int)address, 0, 0, 0);
    }

    if (received_count <= 0 || reply_count <= 0)
    {
        chipsharp_hardware_failure("System.ArgumentException: I2cTarget.Open's received and reply buffers need a byte or "
            "more each: they have {0} and {1}.", (int)received_count, (int)reply_count, 0, 0);
    }

    ChipSharp_Runtime_I2cTargetClose(bus); // open already: afresh
    u32 before = rp2_mask();
    struct target *target = &targets[bus];
    u32 base = RP2_I2C_BASE(bus);
    *target = (struct target){.received = received, .reply = reply, .received_size = (u32)received_count,
        .reply_size = (u32)reply_count, .sda = sda, .scl = scl};

    // out of reset as the controller it is at reset, its pins on the bus, and a target once it has seen their levels: a
    // few cycles, which one microsecond is well past
    rp2_reset(RP2_I2C_RESET(bus));
    REG(base + IC_ENABLE) = 0;
    REG(base + IC_CON) = CON_MASTER | CON_SLAVE_DISABLE | CON_SPEED_FAST | CON_RESTART_EN;
    rp2_connect(sda, FUNCTION_I2C, 1);
    rp2_connect(scl, FUNCTION_I2C, 1);
    for (u32 cycle = 0; cycle < RP2_CYCLES_A_MICROSECOND; cycle++)
    {
        __asm__ volatile("nop");
    }

    REG(base + IC_SAR) = (u32)address;
    REG(base + IC_CON) = CON_SPEED_FAST | CON_RESTART_EN | CON_STOP_DET_IF_ADDRESSED | CON_RX_FULL_HOLDS;
    REG(base + IC_ACK_GENERAL_CALL) = 0;
    REG(base + IC_RX_TL) = 0; // an interrupt from the first byte on

    // a bit it sends changes 300 ns after SCL falls, as the controller's side has it (rp2040_i2c.c)
    REG(base + IC_SDA_HOLD) = RP2_CYCLES_A_MICROSECOND * 3u / 10u + 1u;
    REG(base + IC_INTR_MASK) = INTR_ENDS | INTR_RX_FULL | INTR_RD_REQ;
    REG(base + IC_ENABLE) = 1;
    (void)REG(base + IC_CLR_INTR);
    rp2_enable_irq(RP2_IRQ_I2C(bus));
    rp2_unmask(before);
}

chipsharp_i32 ChipSharp_Runtime_I2cTargetRead(chipsharp_i32 bus, chipsharp_u8 *data, chipsharp_i32 count)
{
    struct target *target = opened(bus);
    u32 before = rp2_mask();
    u32 given = 0;
    if (target->waits)
    {
        while (given < target->count && (chipsharp_i32)given < count)
        {
            data[given] = target->received[given];
            given++;
        }

        // the reply before it was for the messages before: a read is held until the program answers this one
        target->count = 0;
        target->waits = 0;
        target->reply_count = 0;
        target->owed = 1;
        rp2_pend_irq(RP2_IRQ_I2C(bus)); // to go on with what was held
    }
    else if (target->owed)
    {
        target->owed = 0; // asked for the next write with no answer to the last: a read gets filler
        rp2_pend_irq(RP2_IRQ_I2C(bus));
    }

    rp2_unmask(before);
    return (chipsharp_i32)given;
}

chipsharp_i32 ChipSharp_Runtime_I2cTargetRequested(chipsharp_i32 bus)
{
    return *(volatile u8 *)&opened(bus)->requested;
}

chipsharp_i32 ChipSharp_Runtime_I2cTargetReply(chipsharp_i32 bus, const chipsharp_u8 *data, chipsharp_i32 count)
{
    struct target *target = opened(bus);
    if (count < 0 || (u32)count > target->reply_size)
    {
        chipsharp_hardware_failure("System.ArgumentException: A reply of {0} bytes is longer than the reply buffer I2cTarget"
            ".Open was given ({1} bytes). (Parameter 'data')", (int)count, (int)target->reply_size, 0, 0);
    }

    u32 before = rp2_mask();
    u32 taken = !target->waits && !target->reading;
    if (taken)
    {
        for (chipsharp_i32 i = 0; i < count; i++)
        {
            target->reply[i] = data[i];
        }

        target->reply_count = (u32)count;
        target->owed = 0;
        rp2_pend_irq(RP2_IRQ_I2C(bus));
    }

    rp2_unmask(before);
    return (chipsharp_i32)taken;
}

void ChipSharp_Runtime_I2cTargetClose(chipsharp_i32 bus)
{
    check_bus(bus);
    u32 before = rp2_mask();
    struct target *target = &targets[bus];
    if (target->received != 0)
    {
        rp2_disable_irq(RP2_IRQ_I2C(bus));
        rp2_release(target->sda);
        rp2_release(target->scl);
        rp2_hold_in_reset(RP2_I2C_RESET(bus)); // which lets go of a clock it holds
        target->received = 0;
    }

    rp2_unmask(before);
}
