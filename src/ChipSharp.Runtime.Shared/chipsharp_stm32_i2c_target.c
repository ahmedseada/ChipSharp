// ChipSharp runtime for the STM32F103 and the STM32F411: ChipSharp.Hardware.I2cTarget, the chip as a device (a target,
// "slave" in the manuals) on an I2C bus, on I2C1, the same controller in both chips. What differs between them (the
// pins, the clocks) is in stm32f103_device.h and stm32f411_device.h. Only a program that uses I2cTarget has this file
// (ChipSharp.Abstractions' DeviceModeRuntime).
//
//   ChipSharp_Runtime_I2cTargetOpen        the controller set up as a target with the program's two buffers
//   ChipSharp_Runtime_I2cTargetRead        the write that waits
//   ChipSharp_Runtime_I2cTargetRequested   a read waits for its first byte
//   ChipSharp_Runtime_I2cTargetReply       what reads get
//   ChipSharp_Runtime_I2cTargetClose       off the bus
//
// Two priorities. I2C1's interrupts (I2C1_EV and I2C1_ER) move the bytes, at the highest priority, unlike every other
// interrupt of the runtime, because the chip's errata ask for it (below). They run none of the program's code: they make
// a third interrupt pending, I2C2's, a controller ChipSharp does not use, which has every other event's priority and
// calls the program's [Interrupt(Event.I2cTarget)] method (STM32_I2C_TARGET_EVENT; a weak one that does nothing without
// it) after each write and at the start of each read. So the method never interrupts another handler, and none of them
// makes a byte late. The functions above change what the byte interrupt uses with every interrupt off (PRIMASK), for a
// few instructions, and never while they copy.
//
// How the controller behaves (RM0008 Rev 21, 26.3.2; RM0383 Rev 4, 18.3.2, the same text):
//
//   - After its address (ADDR) it "stretches SCL low until ADDR is cleared", by reading SR1 and then SR2, and SR2 is also
//     what says whether the controller of the bus reads or writes: a message that comes while a write waits for the
//     program is held there, before it is known which it is.
//   - A read is held until DR has its first byte (TxE), which is where it waits for the program's answer. After that DR
//     is written while the byte before it goes out, one ahead: the last one written of each read is never sent, and the
//     controller drops it at the stop or the next start (TxE's description, 26.6.6).
//   - A read ends with the byte that is not acknowledged (AF), without STOPF; a write with STOPF, or with the next ADDR
//     when a repeated start follows. When both are set, STOPF is of the message before, so it is dealt with first.
//   - NOSTRETCH stays 0: with it bytes would be lost, and tVD;DAT is violated (ES096 2.8.6, ES0287 2.9.5).
//
// The errata. ES096 (Rev 15, the STM32F103x8 and xB) 2.8.1: "Some software events must be managed before the current byte
// is being transferred", among them a target's two, EV2 (a byte came) and EV3 (a byte is wanted): late, a byte may be
// read twice, or missed. Its second workaround is what this file does: the I2C interrupts at the highest priority, "to
// make them uninterruptible". They then have a byte's time, 22 us at 400 kHz, and need one or two. The one thing that
// keeps them waiting longer is Storage, whose writes stop the chip's flash, and with it the program, for up to a page's
// erase. ES0287 (Rev 6, the STM32F411) has no such entry. ES096 2.8.7 (the filter that locks BUSY) and 2.8.4 are of the
// controller of a bus, not of a target, and ES0287 2.9.1 too.
//
// Built and checked against a model of these registers, not yet tried on a real board.

#if __has_include("stm32f103_device.h")
#include "stm32f103_device.h"
#else
#include "stm32f411_device.h"
#endif

#define SDA_PIN 23 // PB7
#define SCL_PIN 22 // PB6
#define LOWEST_ADDRESS 8
#define HIGHEST_ADDRESS 119
#define FILLER 0xffu

// The interrupts, the same in both chips (RM0008 Table 63, RM0383 Table 37): I2C1's two, and I2C2's, for the method
#define IRQ_EVENT 31u
#define IRQ_ERROR 32u
#define IRQ_METHOD 33u

#define LISTENING (I2C1_CR1_PE_MASK | I2C1_CR1_ACK_MASK)
#define OAR1_KEPT 0x4000u // bit 14, which software must keep at 1 (RM0008 26.6.3, RM0383 18.6.3)
#define ERRORS (I2C1_SR1_AF_MASK | I2C1_SR1_BERR_MASK | I2C1_SR1_ARLO_MASK | I2C1_SR1_OVR_MASK)

// The program's buffers, from Open to Close; received is 0 while the bus is not open
static u8 *volatile received;
static u8 *reply;
static u32 received_size;
static u32 reply_size;

static volatile u32 count;       // the write's bytes in received
static volatile u32 reply_count; // the reply's bytes in reply
static u32 sent;                 // how many of them this read has had
static u8 writing;               // a write to this address is under way
static volatile u8 waits;        // a write is whole, and waits for Read
static volatile u8 owed;         // Read has taken a write, and neither Reply nor another Read has come since: a read is held
static volatile u8 asked;        // a read waits for its first byte
static volatile u8 telling;      // the program's method has still to run for it
static volatile u8 reading;      // a read has had its first byte

// The program's [Interrupt(Event.I2cTarget)] method takes this one's place.
__attribute__((weak)) void STM32_I2C_TARGET_EVENT(void)
{
}

static u32 all_off(void)
{
    u32 before;
    __asm__ volatile("mrs %0, primask\n\tcpsid i" : "=r"(before) : : "memory");
    return before;
}

static void all_back(u32 before)
{
    __asm__ volatile("msr primask, %0" : : "r"(before) : "memory");
}

// ---- The byte interrupts -----------------------------------------------------------------------------------------

// What waits stays set, and holds the clock: only its interrupt goes off, until go_on.
static void hold(void)
{
    I2C1_CR2 &= ~(I2C1_CR2_ITEVTEN_MASK | I2C1_CR2_ITBUFEN_MASK);
}

// The interrupt looks at what is set again, and holds again if it still must.
static void go_on(void)
{
    I2C1_CR2 |= I2C1_CR2_ITEVTEN_MASK | (asked ? I2C1_CR2_ITBUFEN_MASK : 0u);
}

// Between two messages: its address and the end of a message only, not the empty or full data register
static void listen(void)
{
    reading = 0;
    asked = 0;
    I2C1_CR2 = (I2C1_CR2 & ~I2C1_CR2_ITBUFEN_MASK) | I2C1_CR2_ITEVTEN_MASK;
}

static void end_write(void)
{
    if (writing)
    {
        writing = 0;
        if (count != 0)
        {
            waits = 1;
            armv7m_pend_irq(IRQ_METHOD);
        }
    }
}

// Its address: SCL is low until SR2 is read, after which SR2's TRA has said which way the message goes.
static void addressed(void)
{
    end_write(); // by a repeated start
    listen();
    if (waits)
    {
        hold(); // until Read
        return;
    }

    if ((I2C1_SR2 & I2C1_SR2_TRA_MASK) != 0)
    {
        asked = 1;
        telling = 1;
        armv7m_pend_irq(IRQ_METHOD);
    }
    else
    {
        writing = 1;
        count = 0;
    }

    I2C1_CR2 |= I2C1_CR2_ITBUFEN_MASK;
}

static void serve(void)
{
    u32 status = I2C1_SR1;
    if ((status & I2C1_SR1_RxNE_MASK) != 0)
    {
        u8 byte = (u8)I2C1_DR;
        if (writing && count < received_size)
        {
            received[count] = byte;
            count = count + 1u;
        }

        return; // whatever else is set makes the interrupt come again, after the byte that came before it
    }

    if ((status & ERRORS) != 0)
    {
        I2C1_SR1 = ~ERRORS & 0xffffu; // a 0 clears each, a 1 leaves the others
        if ((status & I2C1_SR1_BERR_MASK) != 0)
        {
            writing = 0; // a start or a stop in the middle of a byte: the message is not one
        }

        listen();
    }

    if ((status & I2C1_SR1_STOPF_MASK) != 0)
    {
        I2C1_CR1 = LISTENING; // SR1 read, then CR1 written, clears it
        end_write();
        listen();
    }

    if ((status & I2C1_SR1_ADDR_MASK) != 0)
    {
        addressed();
        return;
    }

    if ((status & I2C1_SR1_TxE_MASK) != 0 && (asked || reading))
    {
        if (asked)
        {
            if (telling || owed)
            {
                hold(); // until the method has run, and until Reply, or Read once more
                return;
            }

            asked = 0;
            reading = 1;
            sent = 0;
        }

        I2C1_DR = sent < reply_count ? reply[sent++] : FILLER;
    }
}

// The vector table's entries for I2C1_EV and I2C1_ER (weak ones of the runtime's otherwise)
void chipsharp_isr_irq31(void);
void chipsharp_isr_irq32(void);

void chipsharp_isr_irq31(void)
{
    serve();
}

void chipsharp_isr_irq32(void)
{
    serve();
}

// ---- The program's method ----------------------------------------------------------------------------------------

void chipsharp_isr_irq33(void);

void chipsharp_isr_irq33(void)
{
    u32 tells = telling; // a read that comes while the method runs for something else has a run of its own
    STM32_I2C_TARGET_EVENT();
    if (tells && received != 0)
    {
        u32 before = all_off();
        telling = 0;
        go_on();
        all_back(before);
    }
}

// ---- The program's functions -------------------------------------------------------------------------------------

static void check_bus(chipsharp_i32 bus)
{
    if (bus != 0)
    {
        chipsharp_hardware_failure("System.ArgumentException: I2C bus {0} does not exist: the " STM32_CHIP " has bus 0 (SDA "
            "23, PB7; SCL 22, PB6). (Parameter 'bus')", bus, 0, 0, 0);
    }
}

static void check_open(chipsharp_i32 bus)
{
    check_bus(bus);
    if (received == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: I2C0 is not open as a target: call I2cTarget.Open(0, "
            "23, 22, address, received, reply) first.", 0, 0, 0, 0);
    }
}

static void reset_controller(void)
{
    RCC_APB1RSTR |= RCC_APB1RSTR_I2C1RST_MASK;
    RCC_APB1RSTR &= ~RCC_APB1RSTR_I2C1RST_MASK;
}

void ChipSharp_Runtime_I2cTargetOpen(chipsharp_i32 bus, chipsharp_i32 sda, chipsharp_i32 scl, chipsharp_i32 address,
    chipsharp_u8 *into, chipsharp_i32 into_count, chipsharp_u8 *from, chipsharp_i32 from_count)
{
    check_bus(bus);
    if (sda != SDA_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} is not I2C0's SDA: " STM32_ON_CHIP " it is pin 23 "
            "(PB7). (Parameter 'sda')", sda, 0, 0, 0);
    }

    if (scl != SCL_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} is not I2C0's SCL: " STM32_ON_CHIP " it is pin 22 "
            "(PB6). (Parameter 'scl')", scl, 0, 0, 0);
    }

    if (address < LOWEST_ADDRESS || address > HIGHEST_ADDRESS)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: {0} is not an address an I2C target can have: they "
            "are 8 to 119; the I2C bus reserves the others. (Parameter 'address')", address, 0, 0, 0);
    }

    if (into_count <= 0 || from_count <= 0)
    {
        chipsharp_hardware_failure("System.ArgumentException: I2cTarget.Open's received and reply buffers need a byte or "
            "more each: they have {0} and {1}.", into_count, from_count, 0, 0);
    }

    u32 before = all_off();
    stm32_i2c_clock_on();
    reset_controller(); // off, whatever it was: open already, or the bus's controller (I2c)
    received = into;
    received_size = (u32)into_count;
    reply = from;
    reply_size = (u32)from_count;
    count = 0;
    reply_count = 0;
    writing = 0;
    waits = 0;
    owed = 0;
    asked = 0;
    telling = 0;
    reading = 0;

    stm32_i2c_pins(sda, scl);
    I2C1_CR2 = I2C1_CR2_FREQ(STM32_PCLK1_HZ / 1000000u);
    I2C1_OAR1 = OAR1_KEPT | ((u32)address << 1);
    I2C1_CR1 = I2C1_CR1_PE_MASK;
    I2C1_CR1 = LISTENING; // ACK stays 0 while PE is (26.6.1)
    I2C1_CR2 |= I2C1_CR2_ITEVTEN_MASK | I2C1_CR2_ITERREN_MASK;

    ARMV7M_NVIC_IPR[IRQ_EVENT] = 0;
    ARMV7M_NVIC_IPR[IRQ_ERROR] = 0;
    armv7m_enable_irq(IRQ_EVENT);
    armv7m_enable_irq(IRQ_ERROR);
    armv7m_enable_irq(IRQ_METHOD);
    all_back(before);
}

chipsharp_i32 ChipSharp_Runtime_I2cTargetRead(chipsharp_i32 bus, chipsharp_u8 *data, chipsharp_i32 size)
{
    check_open(bus);
    u32 mask = armv7m_mask(); // no handler of the program's in between
    u32 given = 0;
    if (waits)
    {
        // the byte interrupt leaves the buffer alone while the write waits
        while (given < count && (chipsharp_i32)given < size)
        {
            data[given] = received[given];
            given++;
        }

        // the reply before it was for the messages before: a read is held until the program answers this one
        u32 before = all_off();
        count = 0;
        waits = 0;
        reply_count = 0;
        owed = 1;
        go_on();
        all_back(before);
    }
    else if (owed)
    {
        u32 before = all_off();
        owed = 0; // asked for the next write with no answer to the last: a read gets filler
        go_on();
        all_back(before);
    }

    armv7m_unmask(mask);
    return (chipsharp_i32)given;
}

chipsharp_i32 ChipSharp_Runtime_I2cTargetRequested(chipsharp_i32 bus)
{
    check_open(bus);
    return asked;
}

chipsharp_i32 ChipSharp_Runtime_I2cTargetReply(chipsharp_i32 bus, const chipsharp_u8 *data, chipsharp_i32 size)
{
    check_open(bus);
    if (size < 0 || (u32)size > reply_size)
    {
        chipsharp_hardware_failure("System.ArgumentException: A reply of {0} bytes is longer than the reply buffer "
            "I2cTarget.Open was given ({1} bytes). (Parameter 'data')", size, (chipsharp_i32)reply_size, 0, 0);
    }

    u32 mask = armv7m_mask();
    u32 before = all_off();
    u32 taken = !waits && !reading;
    if (taken)
    {
        owed = 1; // a read that comes while the bytes are copied is held
    }

    all_back(before);
    if (taken)
    {
        for (u32 i = 0; i < (u32)size; i++)
        {
            reply[i] = data[i];
        }

        before = all_off();
        reply_count = (u32)size;
        owed = 0;
        go_on();
        all_back(before);
    }

    armv7m_unmask(mask);
    return (chipsharp_i32)taken;
}

void ChipSharp_Runtime_I2cTargetClose(chipsharp_i32 bus)
{
    check_bus(bus);
    u32 before = all_off();
    if (received != 0)
    {
        reset_controller(); // lets go of the pins, and of a clock it holds
        armv7m_disable_irq(IRQ_EVENT);
        armv7m_disable_irq(IRQ_ERROR);
        armv7m_disable_irq(IRQ_METHOD);
        ARMV7M_NVIC_ICPR[IRQ_EVENT >> 5] = 1u << (IRQ_EVENT & 31u);
        ARMV7M_NVIC_ICPR[IRQ_ERROR >> 5] = (1u << (IRQ_ERROR & 31u)) | (1u << (IRQ_METHOD & 31u));
        ARMV7M_NVIC_IPR[IRQ_EVENT] = (u8)ARMV7M_EVENT_PRIORITY;
        ARMV7M_NVIC_IPR[IRQ_ERROR] = (u8)ARMV7M_EVENT_PRIORITY;
        ChipSharp_Runtime_PinInput(SDA_PIN);
        ChipSharp_Runtime_PinInput(SCL_PIN);
        received = 0;
    }

    all_back(before);
}
