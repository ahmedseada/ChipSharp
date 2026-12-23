// ChipSharp runtime for the ATtiny85: the USI (DS 15) as ChipSharp.Hardware.I2c's bus 0 and Spi's bus 0, one at a time:
// they share the USI and its pins.
//
// Freestanding, like attiny85_runtime.c. The USI shifts the bits and counts the clock's edges; the clock is the
// runtime's, a strobe (USITC) for each edge, the waits between them timed by the instructions (a loop of 4 cycles), so
// that the bus runs at the frequency asked for or below it (the instructions around each edge take some time too).
// Interrupts stay on: a handler that comes makes a clock phase longer, which a controller's bus allows.
//
//   ChipSharp_Runtime_I2cOpen          I2c.Open(0, 0, 2, frequency): two-wire mode (USIWM1:0 = 10), SDA on PB0, SCL on
//                                      PB2, both driven low or let go (open drain, DS 15.3.3); the bus needs pull-up
//                                      resistors (the chip's own are off in two-wire mode; most I2C modules have them)
//   ChipSharp_Runtime_I2cWrite, Read   a transfer as Atmel's application note AVR310 (USI TWI master) makes it: start
//                                      (SDA low while SCL is high), the address and each byte (8 bits from the USI's
//                                      data register, USISR's counter at 0), the acknowledge (1 bit, the counter at 14),
//                                      a stop or, after a write without one, a repeated start next. It gives up (0) when
//                                      the address or a byte is not acknowledged, or when a device holds SCL low for more
//                                      than 25 ms
//   ChipSharp_Runtime_SpiOpen          Spi.Open(0, 2, 1, 0, frequency, mode): three-wire mode (USIWM1:0 = 01), USCK on
//                                      PB2, DO on PB1, DI on PB0, as AVR319 (USI SPI): mode 0 (USCK low between bytes,
//                                      DI read on its rising edge, USICS0 = 0) or mode 1 (read on its falling edge,
//                                      USICS0 = 1). Modes 2 and 3 (USCK high between bytes) the USI does not make. RX
//                                      -1 (nothing to receive, as for a shift register) leaves PB0's direction and
//                                      level as they were: the three-wire mode does not take DI's pin over (DS 10.3.1,
//                                      PB0's DI: it is read only when made an input), so PB0 stays a pin of the
//                                      program's (a latch, a chip select), and Read and Transfer get its level's bits
//   ChipSharp_Runtime_Spi...           each byte: USIDR written, USISR's counter at 0, then 16 strobes, each a USCK edge,
//                                      until the counter's overflow (USIOIF); what came in is in USIDR
//
// A bus number, pin or mode the chip does not have, the other bus while one is open, PB1 while it is a PWM output (for
// SPI's DO), and the console's pin once the console has sent stop the program (chipsharp_hardware_failure,
// attiny85_failures.c) with a message that says what to do.

#include "chipsharp_hardware.h"
#include "attiny85_board.h"

typedef unsigned char u8;
typedef unsigned int u16;
typedef long i32;
typedef unsigned long u32;

#define REG(address) (*(volatile u8 *)(u16)(address))

#define SREG 0x5f
#define PRR 0x40
#define PRR_USI 0x02u

#define PINB 0x36
#define DDRB 0x37
#define PORTB 0x38
#define DIDR0 0x34

#define USICR 0x2d
#define USISR 0x2e
#define USIDR 0x2f
#define USIWM1 0x20u
#define USIWM0 0x10u
#define USI_MODE 0x30u
#define USICS1 0x08u
#define USICS0 0x04u
#define USICLK 0x02u
#define USITC 0x01u
#define USISIF 0x80u
#define USIOIF 0x40u
#define USIPF 0x20u
#define USIDC 0x10u

#define TCCR1 0x50
#define COM1A_MASK 0x30u // PB1's PWM output on (attiny85_pwm.c)

#define SDA 0x01u // PB0: SDA, DI
#define DO 0x02u  // PB1: DO
#define SCL 0x04u // PB2: SCL, USCK

#define TWO_WIRE (USIWM1 | USICS1 | USICLK)  // two-wire, the data shifted on SCL's rising edge, the counter by strobe
#define THREE_WIRE (USIWM0 | USICS1 | USICLK) // three-wire, the same (mode 0; USICS0 for mode 1)
#define EIGHT_BITS (USISIF | USIOIF | USIPF | USIDC)          // the flags cleared, the counter at 0: 16 edges
#define ONE_BIT (USISIF | USIOIF | USIPF | USIDC | 0x0eu)     // the counter at 14: 2 edges

// A device may hold SCL low this long, in microseconds, before a transfer gives up.
#define STRETCH_US 25000u

typedef const __flash char flash_char;

#define TEXT_OF(name) #name
#define SECTION_NAME(number) ".progmem.data.chipsharp_usi" TEXT_OF(number)
#define FLASH(text)                                                                                                    \
    (__extension__({                                                                                                   \
        static const __flash char flash_text[] __attribute__((section(SECTION_NAME(__COUNTER__)))) = text;             \
        flash_text;                                                                                                    \
    }))

// In attiny85_failures.c and attiny85_runtime.c.
__attribute__((noreturn)) void chipsharp_hardware_failure(flash_char *text, i32 n0, i32 n1, i32 n2, i32 n3);
void chipsharp_console_pin_check(i32 pin);
void ChipSharp_Runtime_DelayMicroseconds(i32 microseconds);

static u8 bus_open;     // 0 none, 1 I2C, 2 SPI
static u8 spi_control;  // USICR's value for a strobe of the SPI bus, USITC with it
static u16 half_period; // the wait between two clock edges, in turns of a loop of 4 cycles
static u8 i2c_held;     // a write ended without a stop: the next transfer starts again (a repeated start)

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

static void change(u8 address, u8 mask, u8 high)
{
    u8 sreg = interrupts_off();
    REG(address) = high ? REG(address) | mask : REG(address) & (u8)~mask;
    interrupts_back(sreg);
}

// Waits turns of a loop of 4 cycles (none for 0).
static void pause(u16 turns)
{
    if (turns != 0)
    {
        __asm__ volatile(
            "1:\n\t"
            "sbiw %[turns], 1\n\t"
            "brne 1b\n\t"
            : [turns] "+w"(turns)
            :
            : "memory");
    }
}

// The turns of the 4-cycle loop in half a period of frequency (at least 1 Hz): what is left of it after the strobe's
// own instructions, some 12 cycles.
static u16 turns_for(i32 frequency)
{
    u32 cycles = ATTINY85_CLOCK_HZ / ((u32)frequency << 1);
    cycles = cycles > 12u ? cycles - 12u : 0u;
    return cycles >> 2 > 0xffffu ? 0xffffu : (u16)(cycles >> 2);
}

// The bus may be opened as kind (1 I2C, 2 SPI): the USI free or its already, its pins not the console's.
static void claim(u8 kind, i32 bus, i32 frequency)
{
    if (bus_open != 0 && bus_open != kind)
    {
        chipsharp_hardware_failure(kind == 1
            ? FLASH("System.InvalidOperationException: The USI is the SPI bus's (Spi.Open): the I2C bus shares it and its "
                "pins (PB0, PB2), so it cannot be opened too.")
            : FLASH("System.InvalidOperationException: The USI is the I2C bus's (I2c.Open): the SPI bus shares it and its "
                "pins (PB0, PB2), so it cannot be opened too."), bus, 0, 0, 0);
    }

    if (frequency <= 0)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentOutOfRangeException: The bus's frequency must be positive, not "
            "{0} Hz. (Parameter 'frequency')"), frequency, 0, 0, 0);
    }

    chipsharp_console_pin_check(0);
    chipsharp_console_pin_check(2);
    REG(PRR) &= (u8)~PRR_USI;
    REG(DIDR0) &= (u8)~(SDA | SCL); // their digital inputs on: the USI reads them
    bus_open = kind;
    half_period = turns_for(frequency);
}

// ---- I2C ---------------------------------------------------------------------------------------------------------

void ChipSharp_Runtime_I2cOpen(i32 bus, i32 sda, i32 scl, i32 frequency)
{
    if (bus != 0 || sda != 0 || scl != 2)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentException: " ATTINY85_BOARD " has one I2C bus, 0, on the USI: "
            "SDA on pin 0 (PB0), SCL on pin 2 (PB2), not bus {0} on pins {1} and {2}."), bus, sda, scl, 0);
    }

    claim(1, bus, frequency);
    u8 sreg = interrupts_off();
    REG(PORTB) |= SDA | SCL; // let go: the bus's pull-ups take them high
    REG(DDRB) |= SDA | SCL;  // open drain in two-wire mode: low when PORTB (or USIDR's bit 7, for SDA) is 0
    REG(USIDR) = 0xff;
    REG(USICR) = TWO_WIRE;
    REG(USISR) = EIGHT_BITS;
    i2c_held = 0;
    interrupts_back(sreg);
}

// Waits for SCL to be high (a device may hold it low): 1 when it is, 0 when it stayed low too long.
static u8 scl_high(void)
{
    for (u16 waited = 0; (REG(PINB) & SCL) == 0; waited++)
    {
        if (waited >= STRETCH_US)
        {
            return 0;
        }

        ChipSharp_Runtime_DelayMicroseconds(1);
    }

    return 1;
}

// Clocks out (or in) what the USI holds: 8 bits or 1, as status presets the counter. Returns what came in, -1 when SCL
// was held low too long. SDA is let go and an output again after.
static i32 transfer(u8 status)
{
    REG(USISR) = status;
    do
    {
        pause(half_period);
        REG(USICR) = TWO_WIRE | USITC; // SCL high
        if (!scl_high())
        {
            return -1;
        }

        pause(half_period);
        REG(USICR) = TWO_WIRE | USITC; // SCL low
    } while ((REG(USISR) & USIOIF) == 0);

    pause(half_period);
    u8 data = REG(USIDR);
    REG(USIDR) = 0xff;
    change(DDRB, SDA, 1);
    return data;
}

// A start, or a repeated start: SDA low while SCL is high, then SCL low and SDA let go. 0 when SCL stayed low.
static u8 start(void)
{
    change(PORTB, SCL, 1);
    if (!scl_high())
    {
        return 0;
    }

    pause(half_period);
    change(PORTB, SDA, 0);
    pause(half_period);
    change(PORTB, SCL, 0);
    change(PORTB, SDA, 1);
    return 1;
}

// A stop: SDA low, SCL let go, then SDA let go while SCL is high.
static void stop(void)
{
    change(PORTB, SDA, 0);
    change(PORTB, SCL, 1);
    scl_high();
    pause(half_period);
    change(PORTB, SDA, 1);
    pause(half_period);
    i2c_held = 0;
}

// Sends a byte and reads the acknowledge: 1 when the device took it.
static u8 send(u8 value)
{
    change(PORTB, SCL, 0);
    REG(USIDR) = value;
    if (transfer(EIGHT_BITS) < 0)
    {
        return 0;
    }

    change(DDRB, SDA, 0); // SDA an input: the device's acknowledge
    i32 ack = transfer(ONE_BIT);
    return ack >= 0 && (ack & 1) == 0;
}

// Reads a byte, then acknowledges it (more to come) or not (the last).
static i32 receive(u8 last)
{
    change(DDRB, SDA, 0);
    i32 data = transfer(EIGHT_BITS);
    if (data < 0)
    {
        return -1;
    }

    REG(USIDR) = last ? 0xff : 0x00;
    return transfer(ONE_BIT) < 0 ? -1 : data;
}

static void i2c_check(i32 bus)
{
    if (bus != 0 || bus_open != 1)
    {
        chipsharp_hardware_failure(FLASH("System.InvalidOperationException: I2C bus {0} is not open: call I2c.Open(0, 0, 2, "
            "frequency) first."), bus, 0, 0, 0);
    }
}

i32 ChipSharp_Runtime_I2cWrite(i32 bus, i32 address, const u8 *data, i32 count, i32 end)
{
    i2c_check(bus);
    u8 ok = start() && send((u8)((u8)address << 1));
    for (i32 i = 0; ok && i < count; i++)
    {
        ok = send(data[i]);
    }

    if (ok && end == 0)
    {
        i2c_held = 1;
        return 1;
    }

    stop();
    return ok;
}

i32 ChipSharp_Runtime_I2cRead(i32 bus, i32 address, u8 *data, i32 count)
{
    i2c_check(bus);
    u8 ok = start() && send((u8)((u8)address << 1 | 1u));
    for (i32 i = 0; ok && i < count; i++)
    {
        i32 value = receive(i == count - 1);
        ok = value >= 0;
        data[i] = (u8)value;
    }

    stop();
    return ok;
}

// ---- SPI ---------------------------------------------------------------------------------------------------------

void ChipSharp_Runtime_SpiOpen(i32 bus, i32 sck, i32 tx, i32 rx, i32 frequency, i32 mode)
{
    if (bus != 0 || sck != 2 || tx != 1 || (u32)rx + 1u > 1u) // rx 0 or -1
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentException: " ATTINY85_BOARD " has one SPI bus, 0, on the USI: SCK "
            "on pin 2 (PB2), TX (DO) on pin 1 (PB1), RX (DI) on pin 0 (PB0) or -1 for none, not bus {0} on pins {1}, {2} "
            "and {3}."), bus, sck, tx, rx);
    }

    if ((u32)mode > 1u)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentOutOfRangeException: The USI makes SPI modes 0 and 1 (its clock "
            "low between bytes), not mode {0}. (Parameter 'mode')"), mode, 0, 0, 0);
    }

    if ((REG(TCCR1) & COM1A_MASK) != 0)
    {
        chipsharp_hardware_failure(FLASH("System.InvalidOperationException: Pin 1 (PB1) is a PWM output (Pwm.Output), so it "
            "cannot be the SPI bus's TX (DO): Pwm.Stop(1) first."), 1, 0, 0, 0);
    }

    u8 di = (u8)rx + 1u; // PB0's bit (SDA) for RX 0; none for -1, which leaves PB0 as the program has it
    chipsharp_console_pin_check(1);
    claim(2, bus, frequency);
    spi_control = THREE_WIRE | (mode != 0 ? USICS0 : 0u) | USITC;
    u8 sreg = interrupts_off();
    REG(PORTB) &= (u8)~(SCL | DO);
    REG(DDRB) = (REG(DDRB) | SCL | DO) & (u8)~di;
    REG(PORTB) &= (u8)~di; // DI: an input, no pull-up
    REG(USICR) = THREE_WIRE | (mode != 0 ? USICS0 : 0u);
    interrupts_back(sreg);
}

static void spi_check(i32 bus)
{
    if (bus != 0 || bus_open != 2)
    {
        chipsharp_hardware_failure(FLASH("System.InvalidOperationException: SPI bus {0} is not open: call Spi.Open(0, 2, 1, "
            "0, frequency, mode) first."), bus, 0, 0, 0);
    }
}

// Sends a byte and returns the one that came in meanwhile: 16 strobes, a USCK edge each.
static u8 exchange(u8 value)
{
    REG(USIDR) = value;
    REG(USISR) = USIOIF; // the counter at 0
    do
    {
        REG(USICR) = spi_control;
        pause(half_period);
    } while ((REG(USISR) & USIOIF) == 0);

    return REG(USIDR);
}

void ChipSharp_Runtime_SpiWrite(i32 bus, const u8 *data, i32 count)
{
    spi_check(bus);
    for (i32 i = 0; i < count; i++)
    {
        exchange(data[i]);
    }
}

void ChipSharp_Runtime_SpiRead(i32 bus, u8 *data, i32 count)
{
    spi_check(bus);
    for (i32 i = 0; i < count; i++)
    {
        data[i] = exchange(0);
    }
}

void ChipSharp_Runtime_SpiTransfer(i32 bus, const u8 *write, i32 write_count, u8 *read, i32 read_count)
{
    spi_check(bus);
    if (write_count != read_count)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentException: Spi.Transfer sends a byte for each it receives: {0} to "
            "send but {1} to receive."), write_count, read_count, 0, 0);
    }

    for (i32 i = 0; i < write_count; i++)
    {
        read[i] = exchange(write[i]);
    }
}
