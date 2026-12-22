// ChipSharp runtime for the ATmega328P: ChipSharp.Hardware.I2cTarget, the chip as a device (a target, "slave" in the
// datasheet) on an I2C bus, on its two-wire interface (TWI), SDA on A4 (pin 18) and SCL on A5 (pin 19). Only a program
// that uses I2cTarget has this file (ChipSharp.Abstractions' DeviceModeRuntime).
//
//   ChipSharp_Runtime_I2cTargetOpen        the TWI set up as a target with the program's two buffers
//   ChipSharp_Runtime_I2cTargetRead        the write that waits
//   ChipSharp_Runtime_I2cTargetRequested   a read waits for its first byte
//   ChipSharp_Runtime_I2cTargetReply       what reads get
//   ChipSharp_Runtime_I2cTargetClose       off the bus
//
// The interrupt does the work, whether the program has an [Interrupt(Event.I2cTarget)] method or asks in Main: the
// functions above only change the state below, with interrupts off, and turn the TWI's interrupt back on. It moves the
// bytes, one an interrupt, and calls the method (chipsharp_isr_irq29; a weak one that does nothing without it) after each
// write and at the start of each read. Interrupts stay off while a handler runs, so nothing comes in between.
//
// How the TWI behaves (ATmega48A/PA/88A/PA/168A/PA/328/P datasheet, DS40002061B):
//
//   - After each step it sets TWINT, and "the SCL low period is stretched" until the software writes it 1 (22.9.2): every
//     byte waits for its interrupt, at any clock up to 400 kHz, and a message waits for the program by leaving TWINT set
//     with the interrupt (TWIE) off, which is how the clock is held here.
//   - TWSR says what the step was (tables 22-4 and 22-5, the states below). TWEA stays 1: a byte past the program's buffer
//     is acknowledged and dropped, as the other chips have it.
//   - The erratum "TWI Data Setup Time Can Be Too Short" (DS80000855, 2.3.1; the datasheet's 41.8 names it too): as a
//     slave with a system clock above 2 MHz the first bit after an ACK may come too close to SCL's edge, which can look
//     like a start or a stop. Its workaround, a delay between writing TWDR and TWCR, is in send_next. (The errata sheet
//     could not be downloaded when this was written: its text is known from an extract.)
//   - The CPU's clock must be at least 16 times SCL (22.5.2): 6.4 MHz for 400 kHz, which 8 and 16 MHz are.
//
// Not yet tried on a real board.

#include "chipsharp_hardware.h"
#include "atmega328p_board.h"

typedef unsigned char u8;
typedef unsigned int u16;
typedef long i32;
typedef unsigned long u32;

#define REG(address) (*(volatile u8 *)(u16)(address))

#define SREG 0x5f
#define PRR 0x64
#define PRR_TWI 0x80u

#define DDRC 0x27
#define PORTC 0x28
#define DIDR0 0x7e
#define PINS_SDA_SCL 0x30u // PC4 (A4) and PC5 (A5)

#define TWSR 0xb9
#define TWAR 0xba
#define TWDR 0xbb
#define TWCR 0xbc
#define TWAMR 0xbd
#define TWINT 0x80u
#define TWEA 0x40u
#define TWSTO 0x10u
#define TWEN 0x04u
#define TWIE 0x01u
#define STATUS_MASK 0xf8u

// On with the next step; the clock held (TWINT not written, the interrupt off); the interrupt on, for the step that waits
// or the next one
#define GO_ON (TWINT | TWEA | TWEN | TWIE)
#define HOLD (TWEA | TWEN)
#define LISTEN (TWEA | TWEN | TWIE)

// The states of the TWI as a target (TWSR, datasheet tables 22-4, 22-5 and 22-6)
#define BUS_ERROR 0x00u     // a start or a stop where none may be
#define WRITE_BEGINS 0x60u  // its address with "write"
#define BYTE_CAME 0x80u
#define WRITE_ENDS 0xa0u    // a stop or a repeated start
#define READ_BEGINS 0xa8u   // its address with "read"
#define BYTE_SENT 0xb8u     // and acknowledged: the controller wants another
#define READ_ENDS 0xc0u     // not acknowledged: that was the last
#define READ_ENDS_LAST 0xc8u // (after a byte sent with TWEA 0, which none is here)

#define SDA_PIN 18
#define SCL_PIN 19
#define LOWEST_ADDRESS 8
#define HIGHEST_ADDRESS 119
#define FILLER 0xffu

typedef const __flash char flash_char;

// Text in flash, in a section of its own (atmega328p_i2c.c says why).
#define TEXT_OF(name) #name
#define SECTION_NAME(number) ".progmem.data.chipsharp_i2c_target" TEXT_OF(number)
#define FLASH(text)                                                                                                    \
    (__extension__({                                                                                                   \
        static const __flash char flash_text[] __attribute__((section(SECTION_NAME(__COUNTER__)))) = text;             \
        flash_text;                                                                                                    \
    }))

// In atmega328p_failures.c.
__attribute__((noreturn)) void chipsharp_hardware_failure(flash_char *text, i32 n0, i32 n1, i32 n2, i32 n3);

// The program's buffers, from Open to Close; received is 0 while the bus is not open
static u8 *volatile received;
static u8 *reply;
static u16 received_size;
static u16 reply_size;

static u16 count;       // the write's bytes in received
static u16 reply_count; // the reply's bytes in reply
static u16 sent;        // how many of them this read has had
static u8 waits;        // a write is whole, and waits for Read
static u8 owed;         // Read has taken a write, and neither Reply nor another Read has come since: a read is held
static volatile u8 requested; // a read waits for its first byte, and the program has been told
static u8 reading;      // a read has had its first byte

// The program's [Interrupt(Event.I2cTarget)] method takes this one's place.
__attribute__((weak)) void chipsharp_isr_irq29(void)
{
}

static u8 interrupts_off(void)
{
    u8 sreg = REG(SREG);
    __asm__ volatile("cli" ::: "memory");
    return sreg;
}

static void interrupts_back(u8 sreg)
{
    __asm__ volatile("" ::: "memory");
    REG(SREG) = sreg;
}

// A byte the program gives: in flash when its address has bit 15 set, in RAM otherwise.
static u8 program_byte(const u8 *address)
{
    u16 bits = (u16)address;
    return (bits & 0x8000u) != 0 ? *(const __flash u8 *)(bits & 0x7fffu) : *address;
}

// ---- The interrupt -----------------------------------------------------------------------------------------------

static void send_next(void)
{
    REG(TWDR) = sent < reply_count ? reply[sent++] : FILLER;

    // the erratum's delay: 8 cycles, half a microsecond at 16 MHz (the bus wants 100 ns at 400 kHz, 250 at 100)
    __asm__ volatile("rjmp .+0\n\trjmp .+0\n\trjmp .+0\n\trjmp .+0");
    REG(TWCR) = GO_ON;
}

// TWI (vector 25 of the datasheet's table 12-6)
__attribute__((signal)) void __vector_24(void)
{
    switch (REG(TWSR) & STATUS_MASK)
    {
    case WRITE_BEGINS:
        requested = 0;
        if (waits)
        {
            REG(TWCR) = HOLD; // until Read
            return;
        }

        count = 0;
        break;

    case BYTE_CAME:
    {
        u8 byte = REG(TWDR);
        if (count < received_size)
        {
            received[count++] = byte;
        }

        break;
    }

    case WRITE_ENDS:
        REG(TWCR) = GO_ON; // the next start may come while the method runs: its address then waits for this to return
        if (count != 0)
        {
            waits = 1;
            chipsharp_isr_irq29();
        }

        return;

    case READ_BEGINS:
        if (waits)
        {
            REG(TWCR) = HOLD; // until Read
            return;
        }

        if (!requested)
        {
            requested = 1;
            chipsharp_isr_irq29();
            if (received == 0)
            {
                return; // the method has closed it
            }
        }

        if (owed)
        {
            REG(TWCR) = HOLD; // until Reply, or Read once more
            return;
        }

        requested = 0;
        reading = 1;
        sent = 0;
        send_next();
        return;

    case BYTE_SENT:
        send_next();
        return;

    case READ_ENDS:
    case READ_ENDS_LAST:
        reading = 0;
        break;

    case BUS_ERROR:
        // TWSTO lets go of the bus and makes the TWI wait for its address again; no stop is sent (22.7.5)
        requested = 0;
        reading = 0;
        REG(TWCR) = GO_ON | TWSTO;
        return;

    default:
        break;
    }

    REG(TWCR) = GO_ON;
}

// ---- The program's functions -------------------------------------------------------------------------------------

static void check_bus(i32 bus)
{
    if (bus != 0)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentException: I2C bus {0} does not exist: the ATmega328P has bus 0 "
            "(I2C0, its TWI, on A4 and A5). (Parameter 'bus')"), bus, 0, 0, 0);
    }
}

static void check_open(i32 bus)
{
    check_bus(bus);
    if (received == 0)
    {
        chipsharp_hardware_failure(FLASH("System.InvalidOperationException: I2C0 is not open as a target: call I2cTarget"
            ".Open(0, 18, 19, address, received, reply) first."), 0, 0, 0, 0);
    }
}

void ChipSharp_Runtime_I2cTargetOpen(i32 bus, i32 sda, i32 scl, i32 address, u8 *into, i32 into_count, u8 *from,
    i32 from_count)
{
    check_bus(bus);
    if (sda != SDA_PIN)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentException: Pin {0} is not the SDA pin of I2C0: on " ATMEGA328P_BOARD
            " it is pin 18 (A4). (Parameter 'sda')"), sda, 0, 0, 0);
    }

    if (scl != SCL_PIN)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentException: Pin {0} is not the SCL pin of I2C0: on " ATMEGA328P_BOARD
            " it is pin 19 (A5). (Parameter 'scl')"), scl, 0, 0, 0);
    }

    if (address < LOWEST_ADDRESS || address > HIGHEST_ADDRESS)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentOutOfRangeException: {0} is not an address an I2C target can have: "
            "they are 8 to 119; the I2C bus reserves the others. (Parameter 'address')"), address, 0, 0, 0);
    }

    if (into_count <= 0 || from_count <= 0)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentException: I2cTarget.Open's received and reply buffers need a byte "
            "or more each: they have {0} and {1}."), into_count, from_count, 0, 0);
    }

    u8 sreg = interrupts_off();
    REG(PRR) &= (u8)~PRR_TWI;
    REG(TWCR) = 0; // off, whatever it was: open already, or the bus's controller (I2c)
    received = into;
    received_size = (u16)into_count;
    reply = from;
    reply_size = (u16)from_count;
    count = 0;
    reply_count = 0;
    waits = 0;
    owed = 0;
    requested = 0;
    reading = 0;

    REG(DIDR0) &= (u8)~PINS_SDA_SCL;
    REG(DDRC) &= (u8)~PINS_SDA_SCL;
    REG(PORTC) |= PINS_SDA_SCL; // the pull-ups
    REG(TWAMR) = 0;
    REG(TWAR) = (u8)((u8)address << 1); // TWGCE 0: the general call is not for the program
    REG(TWCR) = LISTEN;
    interrupts_back(sreg);
}

i32 ChipSharp_Runtime_I2cTargetRead(i32 bus, u8 *data, i32 size)
{
    check_open(bus);
    u8 sreg = interrupts_off();
    u16 given = 0;
    if (waits)
    {
        while (given < count && (i32)given < size)
        {
            data[given] = received[given];
            given++;
        }

        // the reply before it was for the messages before: a read is held until the program answers this one
        count = 0;
        waits = 0;
        reply_count = 0;
        owed = 1;
        REG(TWCR) = LISTEN; // to go on with what was held
    }
    else if (owed)
    {
        owed = 0; // asked for the next write with no answer to the last: a read gets filler
        REG(TWCR) = LISTEN;
    }

    interrupts_back(sreg);
    return (i32)given;
}

i32 ChipSharp_Runtime_I2cTargetRequested(i32 bus)
{
    check_open(bus);
    return requested;
}

i32 ChipSharp_Runtime_I2cTargetReply(i32 bus, const u8 *data, i32 size)
{
    check_open(bus);
    if (size < 0 || size > (i32)reply_size)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentException: A reply of {0} bytes is longer than the reply buffer "
            "I2cTarget.Open was given ({1} bytes). (Parameter 'data')"), size, (i32)reply_size, 0, 0);
    }

    u8 sreg = interrupts_off();
    u8 taken = !waits && !reading;
    if (taken)
    {
        for (u16 i = 0; i < (u16)size; i++)
        {
            reply[i] = program_byte(data + i);
        }

        reply_count = (u16)size;
        owed = 0;
        REG(TWCR) = LISTEN;
    }

    interrupts_back(sreg);
    return taken;
}

void ChipSharp_Runtime_I2cTargetClose(i32 bus)
{
    check_bus(bus);
    u8 sreg = interrupts_off();
    if (received != 0)
    {
        REG(TWCR) = 0; // lets go of the pins, and of a clock it holds
        REG(PORTC) &= (u8)~PINS_SDA_SCL;
        received = 0;
    }

    interrupts_back(sreg);
}
