// ChipSharp runtime for the ATmega32U4: its serial port USART1 as ChipSharp.Hardware.Uart's port 0, TX on D1 (PD3) and RX
// on D0 (PD2), the Pro Micro's TX0 and RX1 pins. The console is the USB port's (atmega32u4_usb.c), so a program has
// both, as on the ESP32-C5 (its console on the USB Serial/JTAG port, UART0 the program's). Not yet tried on a real
// board.
//
// Freestanding, like atmega32u4_runtime.c. The Uno's USART0 code (atmega328p_runtime.c and atmega328p_uart.c) on
// USART1's registers (DS 18.11: UCSR1A-C 0xc8-0xca, UBRR1 0xcc-0xcd, UDR1 0xce; the vector USART1_RX, DS Table 9-1
// vector 26, avr-libc's __vector_25): 8 data bits, no parity, one stop bit; the speed with U2X1, 16 MHz / (8 * (UBRR1 +
// 1)), the divisor rounded down as the Arduino core's Serial1.begin rounds it: 489 to 2000000 baud.
//
//   ChipSharp_Runtime_UartOpen         Uart.Open(0, 1, 0, baud): the port at a speed; it receives from then on
//   ChipSharp_Runtime_UartWriteByte    Uart.Write and WriteByte: one byte, once the port has room
//   ChipSharp_Runtime_UartReadByte     Uart.Read and ReadByte: the next byte received, or -1; never waits
//   ChipSharp_Runtime_UartAvailable    Uart.Available: how many bytes wait in the buffer
//   ChipSharp_Runtime_UartWatch, ...   Uart.Watch and Unwatch: the uart event, the program's [Interrupt(Event.Uart)]
//                                      method's entry chipsharp_isr_irq45 (atmega32u4.json's "interrupts.uart.irq")
//   chipsharp_usart1_finish            before the program stops: what USART1 still sends goes out
//
// Receiving: from Open, USART1's receive interrupt (atmega32u4_interrupts.S) moves each byte into a buffer of 64 bytes,
// as the Uno's; when it is full, the bytes that come after are dropped. A byte goes out when the one before has (polling
// UDRE1, no send buffer), 87 microseconds each at 115200 baud.
//
// A port the chip does not have, a pin it cannot use, a speed it cannot run at, or a port used before Open stop the
// program (as .NET's exceptions, on the console) with a message that says what to do.

#include "chipsharp_hardware.h"
#include "atmega32u4_board.h"

typedef unsigned char u8;
typedef unsigned int u16;
typedef long i32;
typedef unsigned long u32;

#define REG(address) (*(volatile u8 *)(u16)(address))

#define SREG 0x5f
#define PRR1 0x65
#define PRR1_USART1 0x01u

#define UCSR1A 0xc8
#define UCSR1A_RXC1 0x80u
#define UCSR1A_TXC1 0x40u
#define UCSR1A_UDRE1 0x20u
#define UCSR1A_U2X1 0x02u
#define UCSR1B 0xc9
#define UCSR1B_RXCIE1 0x80u
#define UCSR1B_RXEN1 0x10u
#define UCSR1B_TXEN1 0x08u
#define UCSR1C 0xca
#define UCSR1C_8_BITS 0x06u // UCSZ11, UCSZ10: 8 data bits, no parity, one stop bit
#define UBRR1L 0xcc
#define UBRR1H 0xcd
#define UDR1 0xce

#define BAUD_MIN 489
#define BAUD_MAX 2000000

#define HOOK_RECEIVE 2

// Bytes received and not read yet; a power of two that divides 256, as head and tail count in bytes.
#define BUFFER_SIZE 64u

// In atmega32u4_runtime.c.
extern void (*volatile chipsharp_interrupt_hooks[4])(u8 source);

// In avr_runtime.c: stops the program as a failure (after chipsharp_before_halt, which sends what is still going out).
__attribute__((noreturn)) void chipsharp_halt_failure(void);

// The entry of the program's [Interrupt(Event.Uart)] method; this empty one when it has none.
__attribute__((weak)) void chipsharp_isr_irq45(void)
{
}

static volatile u8 head;
static volatile u8 tail;
static volatile u8 watched;
static u8 open;
static u8 sent;
static u8 bytes[BUFFER_SIZE];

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

// ---- Failures ----------------------------------------------------------------------------------------------------

typedef const __flash char flash_char;

#define TEXT_OF(name) #name
#define SECTION_NAME(number) ".progmem.data.chipsharp_uart" TEXT_OF(number)
#define FLASH(text)                                                                                                    \
    (__extension__({                                                                                                   \
        static const __flash char flash_text[] __attribute__((section(SECTION_NAME(__COUNTER__)))) = text;             \
        flash_text;                                                                                                    \
    }))

// In atmega32u4_failures.c: "Unhandled exception. " and the text, its {0} to {3} the numbers, on the console; the stop.
__attribute__((noreturn)) void chipsharp_hardware_failure(flash_char *text, i32 n0, i32 n1, i32 n2, i32 n3);

static void check_port(i32 port)
{
    if (port != 0)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentOutOfRangeException: The ATmega32U4 has one serial port, UART0 "
            "(its USART1, on D0 and D1; the console is the USB port); there is no UART{0}. (Parameter 'port')"),
            port, 0, 0, 0);
    }
}

// ---- Sending -----------------------------------------------------------------------------------------------------

// Sets USART1 up: its speed (UBRR1, with U2X1), 8N1, sending on D1, receiving on D0 (with the receive interrupt). What
// it was still sending goes out first, at the speed it had.
static void usart1_start(u16 divisor)
{
    if (sent)
    {
        while ((REG(UCSR1A) & UCSR1A_TXC1) == 0)
        {
        }
    }

    u8 sreg = interrupts_off();
    REG(PRR1) &= (u8)~PRR1_USART1;
    REG(UCSR1B) = 0;
    REG(UBRR1H) = (u8)(divisor >> 8);
    REG(UBRR1L) = (u8)divisor;
    REG(UCSR1A) = UCSR1A_U2X1;
    REG(UCSR1C) = UCSR1C_8_BITS;
    REG(UCSR1B) = UCSR1B_TXEN1 | UCSR1B_RXEN1 | UCSR1B_RXCIE1;
    sent = 0;
    interrupts_back(sreg);
}

// Sends a byte once USART1 has room for it, as the Uno's send (atmega328p_runtime.c): the check and the write with
// interrupts off, TXC1 cleared with each byte (a 1 written, U2X1 kept).
static void send(u8 value)
{
    for (;;)
    {
        while ((REG(UCSR1A) & UCSR1A_UDRE1) == 0)
        {
        }

        u8 sreg = interrupts_off();
        if ((REG(UCSR1A) & UCSR1A_UDRE1) != 0)
        {
            REG(UCSR1A) = (REG(UCSR1A) & UCSR1A_U2X1) | UCSR1A_TXC1;
            REG(UDR1) = value;
            sent = 1;
            interrupts_back(sreg);
            return;
        }

        interrupts_back(sreg);
    }
}

void chipsharp_usart1_finish(void)
{
    if (sent)
    {
        while ((REG(UCSR1A) & UCSR1A_TXC1) == 0)
        {
        }
    }
}

// ---- Receiving ---------------------------------------------------------------------------------------------------

// USART1_RX: bytes are in. A byte with a framing error or one after an overrun is kept as it came, as on the Uno.
static void received(u8 source)
{
    (void)source;
    while ((REG(UCSR1A) & UCSR1A_RXC1) != 0)
    {
        u8 value = REG(UDR1);
        if ((u8)(head - tail) < BUFFER_SIZE)
        {
            bytes[head % BUFFER_SIZE] = value;
            head++;
        }
    }

    if (watched)
    {
        chipsharp_isr_irq45();
    }
}

void ChipSharp_Runtime_UartOpen(i32 port, i32 tx, i32 rx, i32 baud)
{
    check_port(port);
    if (tx != 1)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentException: Pin {0} cannot be UART0's TX: on " ATMEGA32U4_BOARD
            " it is pin 1 (D1, USART1's TXD1). (Parameter 'tx')"), tx, 0, 0, 0);
    }

    if (rx != 0)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentException: Pin {0} cannot be UART0's RX: on " ATMEGA32U4_BOARD
            " it is pin 0 (D0, USART1's RXD1). (Parameter 'rx')"), rx, 0, 0, 0);
    }

    if (baud < BAUD_MIN || baud > BAUD_MAX)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentOutOfRangeException: UART0 cannot run at {0} baud: on the 16 MHz "
            "ATmega32U4 it runs at 489 to 2000000 baud. (Parameter 'baud')"), baud, 0, 0, 0);
    }

    u8 sreg = interrupts_off();
    chipsharp_interrupt_hooks[HOOK_RECEIVE] = received;
    head = 0;
    tail = 0;
    open = 1;
    interrupts_back(sreg);
    // 16 MHz / (8 * (divisor + 1)), rounded down as the Arduino core rounds it: (16 MHz / 4 / baud - 1) / 2
    usart1_start((u16)((4000000u / (u32)baud - 1u) >> 1));
}

static void check_open(i32 port)
{
    check_port(port);
    if (!open)
    {
        chipsharp_hardware_failure(FLASH("System.InvalidOperationException: UART{0} is not open: call Uart.Open({0}, 1, 0, "
            "baud) first."), port, 0, 0, 0);
    }
}

void ChipSharp_Runtime_UartWriteByte(i32 port, i32 value)
{
    check_open(port);
    send((u8)value);
}

// The next byte in the buffer, or -1, with interrupts off for the moment it takes.
static i32 take(void)
{
    u8 sreg = interrupts_off();
    i32 value = -1;
    if (head != tail)
    {
        value = bytes[tail % BUFFER_SIZE];
        tail++;
    }

    interrupts_back(sreg);
    return value;
}

i32 ChipSharp_Runtime_UartReadByte(i32 port)
{
    check_open(port);
    return take();
}

i32 ChipSharp_Runtime_UartAvailable(i32 port)
{
    check_open(port);
    return (u8)(head - tail);
}

// ---- The uart event ----------------------------------------------------------------------------------------------

// Bytes already waiting run the method at once, with interrupts off, as their interrupt would have.
void ChipSharp_Runtime_UartWatch(i32 port)
{
    check_open(port);
    u8 sreg = interrupts_off();
    watched = 1;
    if (head != tail)
    {
        chipsharp_isr_irq45();
    }

    interrupts_back(sreg);
}

void ChipSharp_Runtime_UartUnwatch(i32 port)
{
    check_open(port);
    watched = 0;
}
