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
//   ChipSharp_Runtime_UartFormat, ...  Uart.Open's frame formats, WaitSent, Sending, SendBreak, BreakReceived and
//                                      DriverEnable: the end of this file, only in the build of a program that uses one
//
// Receiving: from Open, USART1's receive interrupt (atmega32u4_interrupts.S) moves each byte into a buffer of 64 bytes,
// as the Uno's; when it is full, the bytes that come after are dropped. A byte goes out when the one before has (polling
// UDRE1, no send buffer), 87 microseconds each at 115200 baud.
//
// A port the chip does not have, a pin it cannot use, a speed it cannot run at, or a port used before Open stop the
// program (as .NET's exceptions, on the console) with a message that says what to do.

#include "chipsharp_hardware.h"
#include "atmega32u4_board.h"

#if __has_include("chipsharp_uart_line.h")
#include "chipsharp_uart_line.h"
#define ATMEGA32U4_UART_LINE 1 // the build's marker of the line control (UartLineRuntime adds it for a program that uses it)
#endif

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
#define UCSR1A_FE1 0x10u // a byte received without its stop bit (a break's 0 among them), the line control's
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

#if defined(CHIPSHARP_UART_BREAKS)
// While a break waits (break_waiting), where it came among the bytes received (a count, as head): the program takes the
// bytes before it, then the break (UartBreakReceived), then the bytes after it.
static volatile u8 break_at;
static volatile u8 break_waiting;
#define TAKEABLE() (head != tail && !(break_waiting && tail == break_at))
#define RECEIVED() (break_waiting ? break_at : head)
#else
#define TAKEABLE() (head != tail)
#define RECEIVED() (head)
#endif
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
static void driver_on(void); // the line control's, at the end of this file
static void driver_armed(void);
static void driver_forget(void);
#endif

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
#if defined(CHIPSHARP_UART_BREAKS)
        // a 0 without its stop bit is a break (the line low past the frame): it waits where it came, its 0 not kept; one
        // that comes while another waits drops the bytes between the two (the port keeps one). FE1 is read before UDR1.
        u8 status = REG(UCSR1A);
        u8 value = REG(UDR1);
        if ((status & UCSR1A_FE1) != 0 && value == 0)
        {
            if (break_waiting)
            {
                head = break_at;
            }
            else
            {
                break_at = head;
                break_waiting = 1;
            }

            continue;
        }
#else
        u8 value = REG(UDR1);
#endif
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
#if defined(CHIPSHARP_UART_BREAKS)
    break_waiting = 0;
#endif
    interrupts_back(sreg);
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    driver_forget(); // a later Open: 8N1 again (usart1_start), and no driver-enable pin
#endif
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
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    driver_on();
    send((u8)value);
    driver_armed();
#else
    send((u8)value);
#endif
}

// The next byte in the buffer, or -1, with interrupts off for the moment it takes.
static i32 take(void)
{
    u8 sreg = interrupts_off();
    i32 value = -1;
    if (TAKEABLE())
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
    return (u8)(RECEIVED() - tail);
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

// ---- Uart's line control: frame formats, WaitSent and Sending, breaks, the driver-enable pin ------------------------
//
// Only the build of a program that uses one has this part (the build has chipsharp_uart_line.h, ChipSharp.Abstractions'
// UartLineRuntime): every other program is compiled without it, to the byte. The header says too whether the program
// calls Uart.BreakReceived (CHIPSHARP_UART_BREAKS: the receive interrupt above takes breaks apart from bytes) and
// Uart.DriverEnable (CHIPSHARP_UART_DRIVER_ENABLE: UartWriteByte switches the pin on, the TX complete interrupt off).
// The register bits: the ATmega32U4 datasheet (Atmel-7766J), 18.11.2-18.11.4.
//
//   ChipSharp_Runtime_UartFormat        UCSR1C's UPM1 (parity: 10 even, 11 odd), USBS1 (two stop bits) and UCSZ1 (11
//                                       eight data bits, 10 seven), written right after Open, nothing sent yet
//   ChipSharp_Runtime_UartWaitSent      a byte has gone to USART1 (sent) and TXC1 is not set ("set when the entire frame
//   ChipSharp_Runtime_UartSending       in the Transmit Shift Register has been shifted out and there are no new data
//                                       currently present in the transmit buffer", 18.11.2); then the pin low
//   ChipSharp_Runtime_UartSendBreak     TXEN1 off once nothing is sending, D1 (PD3) an output low, the break's time
//                                       (Timer1 polled, as the delays do, so a handler may call it), D1 high, TXEN1 on,
//                                       the mark's time
//   ChipSharp_Runtime_UartBreakReceived a 0 received with FE1 set (no stop bit: the line held low past the frame) is a
//                                       break; the receive interrupt above keeps its place
//   ChipSharp_Runtime_UartDriverEnable  the pin an output, low; each byte sends it high, then turns TXCIE1 on:
//                                       USART1_TX (DS Table 9-1 vector 28, avr-libc's __vector_27), the TX complete
//                                       interrupt, comes once the last stop bit has gone, takes the pin low and TXCIE1
//                                       off. A C handler, only in such a build: the vector table's entry is avr-libc's
//                                       weak one otherwise

#if defined(ATMEGA32U4_UART_LINE)

#define UCSR1B_TXCIE1 0x40u
#define UCSR1C_PARITY_EVEN 0x20u // UPM11
#define UCSR1C_PARITY_ODD 0x30u  // UPM11, UPM10
#define UCSR1C_TWO_STOP_BITS 0x08u // USBS1
#define UCSR1C_7_BITS 0x04u // UCSZ11
#define DDRD 0x2a
#define PORTD 0x2b
#define TX_BIT 0x08u // D1 is PD3

// Sending: a byte has gone to USART1 and TXC1, which each byte clears, is not set yet.
static u8 usart1_sending(void)
{
    return sent && (REG(UCSR1A) & UCSR1A_TXC1) == 0;
}

void ChipSharp_Runtime_UartFormat(i32 port, i32 parity, i32 data_bits, i32 stop_bits)
{
    check_open(port);
    if (data_bits != 7 && data_bits != 8)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentOutOfRangeException: UART0 cannot send {0} data bits: ChipSharp's "
            "serial ports send 7 or 8. (Parameter 'dataBits')"), data_bits, 0, 0, 0);
    }

    if (parity < CHIPSHARP_UART_PARITY_NONE || parity > CHIPSHARP_UART_PARITY_EVEN)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentOutOfRangeException: {0} is not a UartParity: None (0), Odd (1) "
            "or Even (2). (Parameter 'parity')"), parity, 0, 0, 0);
    }

    if (stop_bits != 1 && stop_bits != 2)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentOutOfRangeException: {0} is not a UartStopBits: One (1) or Two "
            "(2). (Parameter 'stopBits')"), stop_bits, 0, 0, 0);
    }

    REG(UCSR1C) = (data_bits == 8 ? UCSR1C_8_BITS : UCSR1C_7_BITS)
        | (parity == CHIPSHARP_UART_PARITY_EVEN ? UCSR1C_PARITY_EVEN
            : parity == CHIPSHARP_UART_PARITY_ODD ? UCSR1C_PARITY_ODD : 0u)
        | (stop_bits == 2 ? UCSR1C_TWO_STOP_BITS : 0u);
}

i32 ChipSharp_Runtime_UartSending(i32 port)
{
    check_open(port);
    return usart1_sending();
}

#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
static i32 driver = -1; // the driver-enable pin; -1 for none

// USART1_TX: the last stop bit has gone. The pin low, the interrupt off (executing it cleared TXC1: nothing is sending).
__attribute__((signal)) void __vector_27(void)
{
    REG(UCSR1B) &= (u8)~UCSR1B_TXCIE1;
    sent = 0;
    if (driver >= 0)
    {
        ChipSharp_Runtime_PinWrite(driver, 0);
    }
}

// Before a byte: the pin high (the start bit follows it).
static void driver_on(void)
{
    if (driver >= 0)
    {
        ChipSharp_Runtime_PinWrite(driver, 1);
    }
}

// After a byte has gone into UDR1 (which cleared TXC1): the TX complete interrupt on, to take the pin low.
static void driver_armed(void)
{
    if (driver >= 0)
    {
        REG(UCSR1B) |= UCSR1B_TXCIE1;
    }
}

// Open: the pin low, an output still, no longer the port's.
static void driver_forget(void)
{
    u8 sreg = interrupts_off();
    REG(UCSR1B) &= (u8)~UCSR1B_TXCIE1;
    if (driver >= 0)
    {
        ChipSharp_Runtime_PinWrite(driver, 0);
        driver = -1;
    }

    interrupts_back(sreg);
}

void ChipSharp_Runtime_UartDriverEnable(i32 port, i32 pin)
{
    check_open(port);
    if (pin <= 1 || (pin > 23 && pin != 30))
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentException: Pin {0} cannot be UART0's driver-enable pin: it is "
            "pin 2 to 23 or 30 (D2 to D17, A0 to A5, D30), not D0 or D1, UART0's own. (Parameter 'pin')"), pin, 0, 0, 0);
    }

    driver_forget();
    ChipSharp_Runtime_PinWrite(pin, 0);
    ChipSharp_Runtime_PinOutput(pin);
    driver = pin;
}
#else
// A program that does not call Uart.DriverEnable has none of it (the header says), but the contract's function is there
void ChipSharp_Runtime_UartDriverEnable(i32 port, i32 pin)
{
    (void)pin;
    check_open(port);
}
#endif

void ChipSharp_Runtime_UartWaitSent(i32 port)
{
    check_open(port);
    while (usart1_sending())
    {
    }

#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    u8 sreg = interrupts_off();
    if (driver >= 0 && !usart1_sending()) // (a handler may have sent since)
    {
        REG(UCSR1B) &= (u8)~UCSR1B_TXCIE1;
        ChipSharp_Runtime_PinWrite(driver, 0);
    }

    interrupts_back(sreg);
#endif
}

void ChipSharp_Runtime_UartSendBreak(i32 port, i32 break_time, i32 mark_time)
{
    check_open(port);
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    // the pin high from now on, for the break and the mark, and no interrupt to take it low: the bytes after them arm it
    u8 sreg = interrupts_off();
    REG(UCSR1B) &= (u8)~UCSR1B_TXCIE1;
    driver_on();
    interrupts_back(sreg);
#endif
    while (usart1_sending())
    {
    }

    if (break_time > 0)
    {
        REG(PORTD) &= (u8)~TX_BIT;
        REG(DDRD) |= TX_BIT;
        REG(UCSR1B) &= (u8)~UCSR1B_TXEN1; // D1 the port's PORTD3 now: low
        ChipSharp_Runtime_DelayMicroseconds(break_time);
        REG(PORTD) |= TX_BIT;
        REG(UCSR1B) |= UCSR1B_TXEN1; // and the transmitter's again: high, idle
    }

    if (mark_time > 0)
    {
        ChipSharp_Runtime_DelayMicroseconds(mark_time);
    }
}

#if defined(CHIPSHARP_UART_BREAKS)
i32 ChipSharp_Runtime_UartBreakReceived(i32 port)
{
    check_open(port);
    u8 sreg = interrupts_off();
    i32 taken = break_waiting && tail == break_at;
    if (taken)
    {
        break_waiting = 0;
    }

    interrupts_back(sreg);
    return taken;
}
#else
// A program that does not call Uart.BreakReceived has none of it (the header says), but the contract's function is there
i32 ChipSharp_Runtime_UartBreakReceived(i32 port)
{
    check_open(port);
    return 0;
}
#endif
#endif
