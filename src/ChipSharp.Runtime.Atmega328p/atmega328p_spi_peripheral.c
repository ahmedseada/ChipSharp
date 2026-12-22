// ChipSharp runtime for the ATmega328P: ChipSharp.Hardware.SpiPeripheral, the chip as a device (a peripheral, "slave" in
// the datasheet) on an SPI bus, on its SPI controller: SCK on D13, TX (MISO) on D12, RX (MOSI) on D11 and the select (SS)
// on D10. Only a program that uses SpiPeripheral has this file (ChipSharp.Abstractions' DeviceModeRuntime).
//
//   ChipSharp_Runtime_SpiPeripheralOpen    the controller set up as a peripheral with the program's two buffers
//   ChipSharp_Runtime_SpiPeripheralRead    the transfer that waits
//   ChipSharp_Runtime_SpiPeripheralReply   what the next transfer gets
//   ChipSharp_Runtime_SpiPeripheralClose   off the bus
//
// Two interrupts do the work, whether the program has an [Interrupt(Event.SpiPeripheral)] method or asks in Main: the
// controller's after each byte (SPI_STC, __vector_17), and the pin change interrupt of port B (PCINT0) at the select
// pin's edges, which ends the transfer, calls the method (chipsharp_isr_irq30; a weak one that does nothing without it)
// and gets the next transfer's first byte ready. The pin event's pins of port B share PCINT0 (atmega328p_spi_peripheral.h).
//
// How the controller behaves (ATmega48A/PA/88A/PA/168A/PA/328/P datasheet, DS40002061B):
//
//   - It is "single buffered in the transmit direction" (19.2): the next byte to send can be written only when the one
//     before is over, and must be there at SCK's next edge. A byte written later is not taken (WCOL, 19.5.2), and what
//     goes out is what the shift register has: the controller's own last byte. So the interrupt begins with a byte made
//     ready before (in GPIOR0, an I/O register for the program's use, 8.6.6), written some 14 cycles after the byte's
//     end, and does the rest after it. Whatever holds interrupts off longer than the controller's pause between two bytes
//     (another event's handler, the clock's own interrupt, some 2 us) makes it late: such a transfer is spoiled, and
//     dropped whole, so the program never sees one with a hole.
//   - Received bytes have one buffer: a byte not read by the end of the next one is lost, with no flag. The interrupt is
//     never that late at the clocks docs/hardware/spi-peripheral.md gives.
//   - SCK's high and low must each be longer than 2 cycles of the CPU (19.2): below a quarter of its clock.
//   - The select high resets the controller's logic and lets go of MISO (19.3.1), so other devices can be on the bus.
//   - PCINT0's vector comes before SPI_STC's (table 12-6): when both wait, the handler of the select takes the last byte.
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
#define PRR_SPI 0x04u

#define PINB 0x23
#define DDRB 0x24
#define PORTB 0x25
#define PIN_SS 0x04u   // PB2, D10
#define PIN_MOSI 0x08u // PB3, D11
#define PIN_MISO 0x10u // PB4, D12
#define PIN_SCK 0x20u  // PB5, D13

#define PCIFR 0x3b
#define PCICR 0x68
#define PCMSK0 0x6b
#define PORT_B_PINS 0x01u // PCIF0, PCIE0

#define GPIOR0 0x3e // the byte to send after the one under way

#define SPCR 0x4c
#define SPSR 0x4d
#define SPDR 0x4e
#define SPIE 0x80u
#define SPE 0x40u
#define CPOL 0x08u
#define CPHA 0x04u
#define SPIF 0x80u
#define WCOL 0x40u

#define PWM_D11 0x02u // in chipsharp_pwm_outputs
#define HOOK_PINS 0
#define SOURCE_PORT_B 2

#define SCK_PIN 13
#define TX_PIN 12
#define RX_PIN 11
#define SELECT_PIN 10
#define FILLER 0xffu

typedef const __flash char flash_char;

// Text in flash, in a section of its own (atmega328p_i2c.c says why).
#define TEXT_OF(name) #name
#define SECTION_NAME(number) ".progmem.data.chipsharp_spi_peripheral" TEXT_OF(number)
#define FLASH(text)                                                                                                    \
    (__extension__({                                                                                                   \
        static const __flash char flash_text[] __attribute__((section(SECTION_NAME(__COUNTER__)))) = text;             \
        flash_text;                                                                                                    \
    }))

// In atmega328p_failures.c, atmega328p_pwm.c (the PWM outputs, a bit each) and atmega328p_runtime.c.
__attribute__((noreturn)) void chipsharp_hardware_failure(flash_char *text, i32 n0, i32 n1, i32 n2, i32 n3);
extern u8 chipsharp_pwm_outputs;
extern void (*volatile chipsharp_interrupt_hooks[4])(u8 source);

#include "atmega328p_spi_peripheral.h"

u8 chipsharp_spi_select_watched;
void (*volatile chipsharp_pin_event)(u8 source);

// The program's buffers, from Open to Close; received is 0 while the bus is not open
static u8 *volatile received;
static u8 *reply;
static u16 received_size;
static u16 reply_size;

static volatile u16 count; // the transfer's bytes in received
static u16 reply_count;    // the reply's bytes in reply
static u16 sent;           // how many of them the controller, or GPIOR0, has had
static volatile u8 came;   // the transfer has had a byte
static volatile u8 waits;  // the transfer is over, and waits for Read; the next one's bytes are dropped
static volatile u8 spoiled; // a byte came too late, or the transfer began before the reply was ready
static u8 selected;        // the select was low when its interrupt last came
static u8 ending;          // end_transfer runs the program's method, and gets the next transfer ready after it
static volatile u8 taking; // Read copies the transfer: another Read, in a handler meanwhile, gets none

// The program's [Interrupt(Event.SpiPeripheral)] method takes this one's place.
__attribute__((weak)) void chipsharp_isr_irq30(void)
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

// ---- The bytes ---------------------------------------------------------------------------------------------------

static u8 next_byte(void)
{
    return sent < reply_count ? reply[sent++] : FILLER;
}

// The byte that has come, taken from the controller (which clears WCOL and SPIF: SPSR read, then SPDR)
static void take(void)
{
    if ((REG(SPSR) & WCOL) != 0)
    {
        spoiled = 1; // the byte to send was written after its first clock edge, and not taken
    }

    u8 byte = REG(SPDR);
    came = 1;
    if (!waits && count < received_size)
    {
        received[count++] = byte;
    }
}

// SPI_STC: first the byte to send, which the next clock edge wants (none of these changes a flag of SREG), then the rest
// in C. The name starts as a vector's, as compilers want of an interrupt function.
__attribute__((naked, used)) void __vector_17(void)
{
    __asm__ volatile(
        "push r24\n\t"
        "in r24, 0x1e\n\t"  // GPIOR0
        "out 0x2e, r24\n\t" // SPDR
        "pop r24\n\t"
        "jmp __vector_spi_byte");
}

__attribute__((signal, used)) void __vector_spi_byte(void)
{
    take();
    REG(GPIOR0) = next_byte();
}

// The next transfer's first two bytes, with the select high. When the controller has begun it already, it is spoiled: 0.
static u8 get_ready(void)
{
    sent = 0;
    came = 0;
    (void)REG(SPSR);
    REG(SPDR) = next_byte(); // and clears what SPSR had
    REG(GPIOR0) = next_byte();
    spoiled = (REG(PINB) & PIN_SS) == 0;
    return !spoiled;
}

// ---- The select pin ----------------------------------------------------------------------------------------------

static void end_transfer(void)
{
    if (!waits)
    {
        waits = !spoiled;
        if (spoiled)
        {
            count = 0;
        }
    }

    reply_count = 0; // sent once
    came = 0;
    if (waits)
    {
        ending = 1;
        chipsharp_isr_irq30();
        ending = 0;
    }
}

// The interrupt of port B's pins: the select pin's edges, or another watched pin's
static void select_changed(void)
{
    if ((REG(PINB) & PIN_SS) == 0)
    {
        if (selected && REG(PCMSK0) == PIN_SS)
        {
            spoiled = 1; // high and low again since: two transfers, whose bytes can no longer be told apart
        }

        selected = 1;
        return;
    }

    if (!selected && !came && !spoiled && (REG(SPSR) & SPIF) == 0)
    {
        return; // another pin's edge
    }

    selected = 0;
    if ((REG(SPSR) & SPIF) != 0)
    {
        take(); // the last byte, whose own interrupt comes after this one
    }

    if (came || spoiled)
    {
        end_transfer();
    }

    if (received != 0) // else the method has closed it
    {
        get_ready();
    }
}

void chipsharp_pins_changed(u8 source)
{
    if (source == SOURCE_PORT_B && received != 0)
    {
        select_changed();
    }

    void (*others)(u8) = chipsharp_pin_event;
    if (others != 0)
    {
        others(source);
    }
}

// ---- The program's functions -------------------------------------------------------------------------------------

static void check_bus(i32 bus)
{
    if (bus != 0)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentException: SPI bus {0} does not exist: the ATmega328P has bus 0 "
            "(SPI0: SCK on D13, D12, D11 and the select on D10). (Parameter 'bus')"), bus, 0, 0, 0);
    }
}

static void check_open(i32 bus)
{
    check_bus(bus);
    if (received == 0)
    {
        chipsharp_hardware_failure(FLASH("System.InvalidOperationException: SPI0 is not open as a peripheral: call "
            "SpiPeripheral.Open(0, 13, 12, 11, 10, mode, received, reply) first."), 0, 0, 0, 0);
    }
}

void ChipSharp_Runtime_SpiPeripheralOpen(i32 bus, i32 sck, i32 tx, i32 rx, i32 select, i32 mode, u8 *into, i32 into_count,
    u8 *from, i32 from_count)
{
    check_bus(bus);
    if (sck != SCK_PIN || tx != TX_PIN || rx != RX_PIN || select != SELECT_PIN)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentException: Pins {0}, {1}, {2} and {3} are not SPI0's as a "
            "peripheral: on " ATMEGA328P_BOARD " sck is pin 13, tx 12 (D12, MISO), rx 11 (D11, MOSI) and select 10 (D10, "
            "SS)."), sck, tx, rx, select);
    }

    if (mode < 0 || mode > 3)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentException: SPI mode {0} does not exist: the mode is 0, 1, 2 or 3. "
            "(Parameter 'mode')"), mode, 0, 0, 0);
    }

    if (into_count <= 0 || from_count <= 0)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentException: SpiPeripheral.Open's received and reply buffers need a "
            "byte or more each: they have {0} and {1}."), into_count, from_count, 0, 0);
    }

    if ((chipsharp_pwm_outputs & PWM_D11) != 0)
    {
        chipsharp_hardware_failure(FLASH("System.InvalidOperationException: Pin 11 (D11) is a PWM output, and while SPI0 is "
            "open it is the bus's RX (MOSI). Stop it first (Pwm.Stop(11)), or use another PWM pin: 3, 5, 6 or 9."),
            0, 0, 0, 0);
    }

    u8 sreg = interrupts_off();
    REG(PRR) &= (u8)~PRR_SPI;
    REG(SPCR) = 0; // off, whatever it was: open already, or the bus's controller (Spi)
    received = into;
    received_size = (u16)into_count;
    reply = from;
    reply_size = (u16)from_count;
    count = 0;
    reply_count = 0;
    waits = 0;

    REG(DDRB) = (REG(DDRB) & (u8)~(PIN_SS | PIN_MOSI | PIN_SCK)) | PIN_MISO;
    REG(PORTB) = (REG(PORTB) & (u8)~(PIN_MOSI | PIN_SCK)) | PIN_SS; // the select's pull-up: high with no controller there
    REG(SPCR) = SPIE | SPE | (mode & 2 ? CPOL : 0u) | (mode & 1 ? CPHA : 0u);
    selected = !get_ready(); // a controller that holds the select low has begun before the chip: not a transfer for it

    chipsharp_spi_select_watched = PIN_SS;
    chipsharp_interrupt_hooks[HOOK_PINS] = chipsharp_pins_changed;
    REG(PCIFR) = PORT_B_PINS; // write 1 to clear
    REG(PCMSK0) |= PIN_SS;
    REG(PCICR) |= PORT_B_PINS;
    interrupts_back(sreg);
}

i32 ChipSharp_Runtime_SpiPeripheralRead(i32 bus, u8 *data, i32 size)
{
    check_open(bus);
    u8 sreg = interrupts_off();
    if (!waits || taking)
    {
        interrupts_back(sreg);
        return 0;
    }

    // copied with interrupts on: the next transfer's bytes are dropped while this one waits, but have their filler in time
    taking = 1;
    interrupts_back(sreg);
    u16 given = 0;
    while (given < count && (i32)given < size)
    {
        data[given] = received[given];
        given++;
    }

    sreg = interrupts_off();
    taking = 0;
    count = 0;
    waits = 0;
    if (came || (REG(PINB) & PIN_SS) == 0)
    {
        spoiled = 1; // another is under way, whose bytes were dropped so far: lost whole
    }

    interrupts_back(sreg);
    return (i32)given;
}

i32 ChipSharp_Runtime_SpiPeripheralReply(i32 bus, const u8 *data, i32 size)
{
    check_open(bus);
    if (size < 0 || size > (i32)reply_size)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentException: A reply of {0} bytes is longer than the reply buffer "
            "SpiPeripheral.Open was given ({1} bytes). (Parameter 'data')"), size, (i32)reply_size, 0, 0);
    }

    // between two transfers only: not while one is under way, or over with its interrupt still to come
    u8 sreg = interrupts_off();
    u8 taken = !waits && !came && (REG(SPSR) & SPIF) == 0 && (REG(PINB) & PIN_SS) != 0;
    if (taken)
    {
        for (u16 i = 0; i < (u16)size; i++)
        {
            reply[i] = program_byte(data + i);
        }

        reply_count = (u16)size;
        if (!ending) // in the event's method select_changed does it, once
        {
            taken = get_ready();
        }
    }

    interrupts_back(sreg);
    return taken;
}

void ChipSharp_Runtime_SpiPeripheralClose(i32 bus)
{
    check_bus(bus);
    u8 sreg = interrupts_off();
    if (received != 0)
    {
        REG(SPCR) = 0;
        REG(DDRB) &= (u8)~PIN_MISO;
        REG(PORTB) &= (u8)~(PIN_SS | PIN_MISO);
        chipsharp_spi_select_watched = 0;
        REG(PCMSK0) &= (u8)~PIN_SS;
        received = 0;
    }

    interrupts_back(sreg);
}
