// ChipSharp runtime for the ATmega328P: its serial port USART0 as ChipSharp.Hardware.Uart's port 0 (TX on D1, RX on D0:
// the Uno's USB serial port), and the console's input (Console.Read, on the same port).
//
// Freestanding, like atmega328p_runtime.c, which sets USART0 up (chipsharp_usart0_start) and sends. 8 data bits, no
// parity, one stop bit; the speed with U2X0, the clock / (8 * (UBRR0 + 1)), the divisor rounded down as the Arduino
// core's Serial.begin rounds it: 489 to 2000000 baud at 16 MHz, 245 to 1000000 at 8 MHz (the board header's clock).
//
//   ChipSharp_Runtime_UartOpen         Uart.Open(0, 1, 0, baud): the port at a speed; it receives from then on
//   ChipSharp_Runtime_UartWriteByte    Uart.Write and WriteByte: one byte, once the port has room
//   ChipSharp_Runtime_UartReadByte     Uart.Read and ReadByte: the next byte received, or -1; never waits
//   ChipSharp_Runtime_UartAvailable    Uart.Available: how many bytes wait in the buffer
//   ChipSharp_Runtime_UartWatch, ...   Uart.Watch and Unwatch: the uart event, the program's [Interrupt(Event.Uart)]
//                                      method's entry chipsharp_isr_irq28 (atmega328p.json's "interrupts.uart.irq")
//   ChipSharp_Runtime_ConsoleRead      Console.Read: the next char of USART0's input, UTF-8 decoded as .NET decodes it;
//                                      waits for it, asleep (idle) until an interrupt comes
//   ChipSharp_Runtime_ConsoleKeyAvailable  Console.KeyAvailable: whether Console.Read has input waiting; never waits
//   chipsharp_console_receive          the next byte of USART0's input, or -1, for the live loader (atmega328p_live.c)
//   ChipSharp_Runtime_UartFormat, ...  Uart.Open's frame formats, WaitSent, Sending, SendBreak, BreakReceived and
//                                      DriverEnable: the end of this file, only in the build of a program that uses one
//
// Receiving: from Open (or the first Console.Read, which opens the port at 115200 baud unless the program did), USART0's
// receive interrupt (USART_RX, __vector_18, atmega328p_interrupts.S) moves each byte into a buffer of BUFFER_SIZE bytes,
// so that bytes are not lost while the program is busy (USART0 itself holds two); when it is full, the bytes that come
// after are dropped. 64 bytes, as the Arduino core's: 5.5 ms of input at 115200 baud, of the chip's 2 KB of RAM, in a
// program that receives only. After the bytes are in, a watched port runs the uart event's method, in the same interrupt.
//
// A port the chip does not have, a pin it cannot use, a speed it cannot run at, or a port used before Open stop the
// program (as .NET's exceptions, on USART0 itself) with a message that says what to do.

#include "chipsharp_hardware.h"
#include "atmega328p_board.h"

#if __has_include("chipsharp_uart_line.h")
#include "chipsharp_uart_line.h"
#define ATMEGA328P_UART_LINE 1 // the build's marker of the line control (UartLineRuntime adds it for a program that uses it)
#endif

typedef unsigned char u8;
typedef unsigned int u16;
typedef long i32;
typedef unsigned long u32;

#define REG(address) (*(volatile u8 *)(u16)(address))

#define SREG 0x5f
#define SREG_I 0x80u
#define SMCR 0x53
#define SMCR_IDLE 0x01u // SE, sleep mode idle: the CPU stops, the timers and USART0 go on

#define UCSR0A 0xc0
#define UCSR0A_RXC0 0x80u
#define UCSR0A_FE0 0x10u // a byte received without its stop bit (a break's 0 among them), the line control's
#define UDR0 0xc6

#define UBRR_115200 ATMEGA328P_UBRR_115200

// the clock / (8 * 4096) rounded up, and the clock / 8: UBRR0 4095 and 0
#if ATMEGA328P_CLOCK_SHIFT == 0
#define BAUD_MIN 489
#define BAUD_MAX 2000000
#define BAUD_TEXT "on the Uno's 16 MHz ATmega328P it runs at 489 to 2000000 baud"
#else
#define BAUD_MIN 245
#define BAUD_MAX 1000000
#define BAUD_TEXT "on an 8 MHz ATmega328P it runs at 245 to 1000000 baud"
#endif

#define HOOK_RECEIVE 2

// Bytes received and not read yet; a power of two that divides 256, as head and tail count in bytes.
#define BUFFER_SIZE 64u

// In atmega328p_runtime.c.
extern void (*volatile chipsharp_interrupt_hooks[4])(u8 source);
extern u8 chipsharp_usart0_started;
void chipsharp_usart0_start(u16 divisor, u8 receive);
void chipsharp_usart0_write(const char *bytes, unsigned int count);

// In avr_runtime.c: stops the program as a failure (after chipsharp_before_halt, which sends what is still going out).
__attribute__((noreturn)) void chipsharp_halt_failure(void);

// The entry of the program's [Interrupt(Event.Uart)] method; this empty one when it has none.
__attribute__((weak)) void chipsharp_isr_irq28(void)
{
}

// Bytes received, counted since Open: the interrupt adds at head, the program takes at tail, each wrapping round the
// buffer; head - tail are waiting.
static volatile u8 head;
static volatile u8 tail;
static volatile u8 watched;
static u8 open;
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

// Text in flash, in a section of its own (LLVM puts every __flash constant of a file in one .progmem.data, which the
// linker would keep whole for any one of them).
#define TEXT_OF(name) #name
#define SECTION_NAME(number) ".progmem.data.chipsharp_uart" TEXT_OF(number)
#define FLASH(text)                                                                                                    \
    (__extension__({                                                                                                   \
        static const __flash char flash_text[] __attribute__((section(SECTION_NAME(__COUNTER__)))) = text;             \
        flash_text;                                                                                                    \
    }))

static void write_char(char c)
{
    chipsharp_usart0_write(&c, 1);
}

static void write_flash(flash_char *text)
{
    for (char c = *text; c != 0; c = *++text)
    {
        write_char(c);
    }
}

// "Unhandled exception. " and text, with number in place of its {0}, as .NET's exception would say it; then the stop.
// The stop alone in a program that owns the console's port (ChipSharp.Hardware.ConsolePort, the end of this file: its
// build has chipsharp_console_port.h).
__attribute__((noreturn)) static void fail(flash_char *text, i32 number)
{
#if __has_include("chipsharp_console_port.h")
    (void)text;
    (void)number;
#else
    write_flash(FLASH("Unhandled exception. "));
    for (char c = *text; c != 0; c = *++text)
    {
        if (c == '{' && text[1] == '0' && text[2] == '}')
        {
            // the number as .NET writes it, a '-' first when negative, with no division
            static const __flash u32 powers[] = {1000000000u, 100000000u, 10000000u, 1000000u, 100000u, 10000u, 1000u,
                100u, 10u, 1u};
            u32 magnitude = number < 0 ? 0u - (u32)number : (u32)number;
            u8 started = 0;
            if (number < 0)
            {
                write_char('-');
            }

            for (u8 i = 0; i < 10; i++)
            {
                char digit = '0';
                while (magnitude >= powers[i])
                {
                    magnitude -= powers[i];
                    digit++;
                }

                if (digit != '0' || started || i == 9)
                {
                    write_char(digit);
                    started = 1;
                }
            }

            text += 2;
        }
        else
        {
            write_char(c);
        }
    }

    write_char('\r');
    write_char('\n');
#endif
    chipsharp_halt_failure();
}

static void check_port(i32 port)
{
    if (port != 0)
    {
        fail(FLASH("System.ArgumentOutOfRangeException: The ATmega328P has one serial port, UART0 (the Uno's D0 and "
            "D1); there is no UART{0}. (Parameter 'port')"), port);
    }
}

#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
static void driver_on(void); // the line control's, at the end of this file
static void driver_armed(void);
static void driver_forget(void);
#endif

// ---- Receiving ---------------------------------------------------------------------------------------------------

// USART_RX: bytes are in. A byte with a framing error or one after an overrun is kept as it came, as on the Pico.
static void received(u8 source)
{
    (void)source;
    while ((REG(UCSR0A) & UCSR0A_RXC0) != 0)
    {
#if defined(CHIPSHARP_UART_BREAKS)
        // a 0 without its stop bit is a break (the line low past the frame): it waits where it came, its 0 not kept; one
        // that comes while another waits drops the bytes between the two (the port keeps one). FE0 is read before UDR0.
        u8 status = REG(UCSR0A);
        u8 value = REG(UDR0);
        if ((status & UCSR0A_FE0) != 0 && value == 0)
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
        u8 value = REG(UDR0);
#endif
        if ((u8)(head - tail) < BUFFER_SIZE)
        {
            bytes[head % BUFFER_SIZE] = value;
            head++;
        }
    }

    if (watched)
    {
        chipsharp_isr_irq28();
    }
}

// Sets USART0 up at the divisor's speed, receiving into an empty buffer.
static void start(u16 divisor)
{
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
    driver_forget(); // a later Open: 8N1 again (chipsharp_usart0_start), and no driver-enable pin
#endif
    chipsharp_usart0_start(divisor, 1);
}

void ChipSharp_Runtime_UartOpen(i32 port, i32 tx, i32 rx, i32 baud)
{
    check_port(port);
    if (tx != 1)
    {
        fail(FLASH("System.ArgumentException: Pin {0} cannot be UART0's TX: on " ATMEGA328P_BOARD " it is pin 1 (D1). "
            "(Parameter 'tx')"), tx);
    }

    if (rx != 0)
    {
        fail(FLASH("System.ArgumentException: Pin {0} cannot be UART0's RX: on " ATMEGA328P_BOARD " it is pin 0 (D0). "
            "(Parameter 'rx')"), rx);
    }

    if (baud < BAUD_MIN || baud > BAUD_MAX)
    {
        fail(FLASH("System.ArgumentOutOfRangeException: UART0 cannot run at {0} baud: " BAUD_TEXT ". (Parameter 'baud')"),
            baud);
    }

    // the clock / (8 * (divisor + 1)), rounded down as the Arduino core rounds it: (the clock / 4 / baud - 1) / 2
    start((u16)(((4000000u >> ATMEGA328P_CLOCK_SHIFT) / (u32)baud - 1u) >> 1));
}

static void check_open(i32 port)
{
    check_port(port);
    if (!open)
    {
        fail(FLASH("System.InvalidOperationException: UART{0} is not open: call Uart.Open({0}, 1, 0, baud) first."),
            port);
    }
}

// ---- Sending and reading -----------------------------------------------------------------------------------------

void ChipSharp_Runtime_UartWriteByte(i32 port, i32 value)
{
    check_open(port);
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    driver_on();
    write_char((char)value);
    driver_armed();
#else
    write_char((char)value);
#endif
}

// The next byte in the buffer, or -1. Interrupts are off for the moment it takes, as the program's main code and its
// [Interrupt(Event.Uart)] method may both read.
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
        chipsharp_isr_irq28();
    }

    interrupts_back(sreg);
}

void ChipSharp_Runtime_UartUnwatch(i32 port)
{
    check_open(port);
    watched = 0;
}

// ---- Console.Read ------------------------------------------------------------------------------------------------

// The next byte of USART0's input, or -1; never waits. USART0 starts receiving as for Console.Read. For the live loader
// (atmega328p_live.c), which reads the console's input for the host's frames.
i32 chipsharp_console_receive(void)
{
    if (!open)
    {
        start(UBRR_115200);
    }

    return take();
}

// A byte read too far (not part of the char before it), which the next char starts with; -1 for none.
static i32 console_next = -1;

// The second half (a low surrogate) of a char above U+FFFF, which the next Console.Read returns; 0 for none.
static u16 console_low_surrogate;

// The next byte of USART0's input, waiting for it: asleep (idle) until an interrupt comes, as one does when a byte
// arrives. SEI's next instruction runs before any interrupt, so none comes between the look at the buffer and the SLEEP.
static u8 console_byte(void)
{
    if (console_next >= 0)
    {
        u8 value = (u8)console_next;
        console_next = -1;
        return value;
    }

    for (;;)
    {
        u8 sreg = interrupts_off();
        if (head != tail)
        {
            u8 value = bytes[tail % BUFFER_SIZE];
            tail++;
            interrupts_back(sreg);
            return value;
        }

        if ((sreg & SREG_I) == 0)
        {
            // interrupts were off (a program never waits so: chipsharp check), so no interrupt brings bytes: they are
            // taken from USART0 here
            if ((REG(UCSR0A) & UCSR0A_RXC0) != 0)
            {
                received(0);
            }

            interrupts_back(sreg);
            continue;
        }

        REG(SMCR) = SMCR_IDLE;
        __asm__ volatile("sei\n\tsleep" ::: "memory");
        REG(SMCR) = 0;
    }
}

// Console.Read: the next char of the console's input, as .NET reads UTF-8: a char of one to three bytes, or the two
// halves of one of four bytes (a surrogate pair), and U+FFFD for each byte that is not part of a well-formed one. On the
// first call, USART0 starts receiving on D0 at 115200 baud (unless the program opened it with Uart.Open). It never ends:
// a serial line has no end of input.
i32 ChipSharp_Runtime_ConsoleRead(void)
{
    if (!open)
    {
        start(UBRR_115200);
    }

    if (console_low_surrogate != 0)
    {
        u16 low = console_low_surrogate;
        console_low_surrogate = 0;
        return low;
    }

    u8 first = console_byte();
    u8 count;
    u32 value;
    u8 low = 0x80u; // the range the next byte must be in (the second one's is narrower after some firsts)
    u8 high = 0xbfu;
    if (first < 0x80u)
    {
        return first;
    }
    else if (first >= 0xc2u && first <= 0xdfu)
    {
        count = 1;
        value = first & 0x1fu;
    }
    else if (first >= 0xe0u && first <= 0xefu)
    {
        count = 2;
        value = first & 0x0fu;
        low = first == 0xe0u ? 0xa0u : low;   // not an overlong form
        high = first == 0xedu ? 0x9fu : high; // not a surrogate
    }
    else if (first >= 0xf0u && first <= 0xf4u)
    {
        count = 3;
        value = first & 0x07u;
        low = first == 0xf0u ? 0x90u : low;   // not an overlong form
        high = first == 0xf4u ? 0x8fu : high; // not above U+10FFFF
    }
    else
    {
        return 0xfffd;
    }

    for (u8 i = 0; i < count; i++)
    {
        u8 next = console_byte();
        if (next < low || next > high)
        {
            console_next = next;
            return 0xfffd;
        }

        value = (value << 6) | (next & 0x3fu);
        low = 0x80u;
        high = 0xbfu;
    }

    if (value >= 0x10000u)
    {
        value -= 0x10000u;
        console_low_surrogate = (u16)(0xdc00u | (value & 0x3ffu));
        return (i32)(0xd800u | (value >> 10));
    }

    return (i32)value;
}

// Console.KeyAvailable: 1 when Console.Read has input waiting (the second half of a char it began, a byte it read too
// far, a byte in the buffer, or one USART0 holds that its interrupt has not moved yet: RXC0, which a caller with
// interrupts off sees too), else 0; never waits. USART0 starts receiving on the first call, as on Console.Read's.
i32 ChipSharp_Runtime_ConsoleKeyAvailable(void)
{
    if (!open)
    {
        start(UBRR_115200);
    }

    return console_low_surrogate != 0 || console_next >= 0 || head != tail || (REG(UCSR0A) & UCSR0A_RXC0) != 0;
}

// ---- Uart's line control: frame formats, WaitSent and Sending, breaks, the driver-enable pin ------------------------
//
// Only the build of a program that uses one has this part (the build has chipsharp_uart_line.h, ChipSharp.Abstractions'
// UartLineRuntime): every other program is compiled without it, to the byte. The header says too whether the program
// calls Uart.BreakReceived (CHIPSHARP_UART_BREAKS: the receive interrupt above takes breaks apart from bytes) and
// Uart.DriverEnable (CHIPSHARP_UART_DRIVER_ENABLE: UartWriteByte switches the pin on, the TX complete interrupt off).
// The register bits: the ATmega328P datasheet (Atmel-42735B), 24.12.2-24.12.4.
//
//   ChipSharp_Runtime_UartFormat        UCSR0C's UPM0 (parity: 10 even, 11 odd), USBS0 (two stop bits) and UCSZ0 (11
//                                       eight data bits, 10 seven), written right after Open, nothing sent yet; the
//                                       console's text on the port goes in the same format
//   ChipSharp_Runtime_UartWaitSent      polls atmega328p_runtime.c's chipsharp_usart0_sending: a byte has gone to
//   ChipSharp_Runtime_UartSending       USART0 and TXC0 is not set ("set when the entire frame in the Transmit Shift
//                                       Register has been shifted out and there are no new data currently present in
//                                       the transmit buffer", 24.12.2); then the driver-enable pin low
//   ChipSharp_Runtime_UartSendBreak     TXEN0 off ("the Transmitter will no longer override the TxDn pin", 24.12.3)
//                                       once nothing is sending, D1 an output low, the break's time (Timer1 polled, as
//                                       the delays do, so a handler may call it), D1 high, TXEN0 on, the mark's time
//   ChipSharp_Runtime_UartBreakReceived a 0 received with FE0 set (no stop bit: the line held low past the frame) is a
//                                       break; the receive interrupt above keeps its place
//   ChipSharp_Runtime_UartDriverEnable  the pin an output, low; each byte sends it high, then turns TXCIE0 on: USART_TX
//                                       (__vector_20), the TX complete interrupt, comes once the last stop bit has
//                                       gone, takes the pin low and TXCIE0 off. A C handler, only in such a build: the
//                                       vector table's entry is avr-libc's weak one otherwise

#if defined(ATMEGA328P_UART_LINE)

#define UCSR0A_TXC0 0x40u
#define UCSR0A_UDRE0 0x20u
#define UCSR0B 0xc1
#define UCSR0B_TXCIE0 0x40u
#define UCSR0B_TXEN0 0x08u
#define UCSR0C 0xc2
#define UCSR0C_PARITY_EVEN 0x20u // UPM01
#define UCSR0C_PARITY_ODD 0x30u  // UPM01, UPM00
#define UCSR0C_TWO_STOP_BITS 0x08u // USBS0
#define UCSR0C_8_BITS 0x06u // UCSZ01, UCSZ00
#define UCSR0C_7_BITS 0x04u // UCSZ01
#define DDRD 0x2a
#define PORTD 0x2b
#define TX_BIT 0x02u // D1 is PD1

// atmega328p_runtime.c's (only in such a build)
u8 chipsharp_usart0_sending(void);
void chipsharp_usart0_sent(void);

void ChipSharp_Runtime_UartFormat(i32 port, i32 parity, i32 data_bits, i32 stop_bits)
{
    check_open(port);
    if (data_bits != 7 && data_bits != 8)
    {
        fail(FLASH("System.ArgumentOutOfRangeException: UART0 cannot send {0} data bits: ChipSharp's serial ports send 7 "
            "or 8. (Parameter 'dataBits')"), data_bits);
    }

    if (parity < CHIPSHARP_UART_PARITY_NONE || parity > CHIPSHARP_UART_PARITY_EVEN)
    {
        fail(FLASH("System.ArgumentOutOfRangeException: {0} is not a UartParity: None (0), Odd (1) or Even (2). "
            "(Parameter 'parity')"), parity);
    }

    if (stop_bits != 1 && stop_bits != 2)
    {
        fail(FLASH("System.ArgumentOutOfRangeException: {0} is not a UartStopBits: One (1) or Two (2). "
            "(Parameter 'stopBits')"), stop_bits);
    }

    REG(UCSR0C) = (data_bits == 8 ? UCSR0C_8_BITS : UCSR0C_7_BITS)
        | (parity == CHIPSHARP_UART_PARITY_EVEN ? UCSR0C_PARITY_EVEN
            : parity == CHIPSHARP_UART_PARITY_ODD ? UCSR0C_PARITY_ODD : 0u)
        | (stop_bits == 2 ? UCSR0C_TWO_STOP_BITS : 0u);
}

i32 ChipSharp_Runtime_UartSending(i32 port)
{
    check_open(port);
    return chipsharp_usart0_sending();
}

#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
static i32 driver = -1; // the driver-enable pin; -1 for none

// USART_TX: the last stop bit has gone. The pin low, the interrupt off (executing it cleared TXC0: the runtime's word
// that nothing is sending).
__attribute__((signal)) void __vector_20(void)
{
    REG(UCSR0B) &= (u8)~UCSR0B_TXCIE0;
    chipsharp_usart0_sent();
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

// After a byte has gone into UDR0 (which cleared TXC0): the TX complete interrupt on, to take the pin low.
static void driver_armed(void)
{
    if (driver >= 0)
    {
        REG(UCSR0B) |= UCSR0B_TXCIE0;
    }
}

// Open: the pin low, an output still, no longer the port's.
static void driver_forget(void)
{
    u8 sreg = interrupts_off();
    REG(UCSR0B) &= (u8)~UCSR0B_TXCIE0;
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
    if (pin <= 1 || pin > 19)
    {
        fail(FLASH("System.ArgumentException: Pin {0} cannot be UART0's driver-enable pin: it is D2 to D13 or A0 to A5 "
            "(pins 2 to 19), not D0 or D1, UART0's own. (Parameter 'pin')"), pin);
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
    while (chipsharp_usart0_sending())
    {
    }

#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    u8 sreg = interrupts_off();
    if (driver >= 0 && !chipsharp_usart0_sending()) // (a handler may have sent since)
    {
        REG(UCSR0B) &= (u8)~UCSR0B_TXCIE0;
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
    REG(UCSR0B) &= (u8)~UCSR0B_TXCIE0;
    driver_on();
    interrupts_back(sreg);
#endif
    while (chipsharp_usart0_sending())
    {
    }

    if (break_time > 0)
    {
        REG(PORTD) &= (u8)~TX_BIT;
        REG(DDRD) |= TX_BIT;
        REG(UCSR0B) &= (u8)~UCSR0B_TXEN0; // D1 the port's PORTD1 now: low
        ChipSharp_Runtime_DelayMicroseconds(break_time);
        REG(PORTD) |= TX_BIT;
        REG(UCSR0B) |= UCSR0B_TXEN0; // and the transmitter's again: high, idle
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

// ---- The console's port as raw bytes (ChipSharp.Hardware.ConsolePort) -----------------------------------------------
//
// Only the build of a program that uses it has this part (the build has chipsharp_console_port.h,
// ChipSharp.Abstractions' ConsolePortRuntime): every other program is compiled without it, to the byte. The port is
// USART0 (D1 TX, D0 RX, the Uno's and the Nano's USB-to-serial chip), which is Uart's port 0 too (above): Open opens it
// as Uart.Open(0, 1, 0, 115200) does, and the bytes go through port 0's functions, so the two are one port (a later
// Uart.Open(0, 1, 0, baud) changes its speed). The bytes that arrive wait in port 0's buffer (64 bytes, filled by its
// receive interrupt); those that come while it is full are lost: no flow control. A program that calls these owns the
// port: its build has chipsharp_console_port.h, and the runtime's failure messages (atmega328p_runtime.c's
// chipsharp_failure_write, atmega328p_failures.c's and this file's own) are not written then: the program stops without
// a word.
//
//   ChipSharp_Runtime_ConsolePortOpen       USART0 at 115200 baud, 8N1, receiving into port 0's buffer
//   ChipSharp_Runtime_ConsolePortWrite      each byte, once USART0 has room (the bytes may be in flash: an address
//                                           with bit 15 set, the program's constants)
//   ChipSharp_Runtime_ConsolePortRead       what the buffer holds, at most count bytes; never waits
//   ChipSharp_Runtime_ConsolePortAvailable  how many bytes wait there
//   ChipSharp_Runtime_ConsolePortFlush      waits until TXC0 says the last byte's stop bit has gone
//   ChipSharp_Runtime_ConsolePortConnected  1: a UART cannot tell whether a PC is at the other end
//
// Not silenced, and not the runtime's: the reset. The Uno's and the Nano's USB-to-serial chip resets the ATmega328P
// through a capacitor on DTR, so a PC that opens the port (raising DTR) restarts the program, and the bootloader runs
// for a moment first.

#if __has_include("chipsharp_console_port.h")
#define UCSR0A_TXC0 0x40u

static u8 console_port_opened;
static u8 console_port_wrote; // a byte has gone to USART0 through here: TXC0 says when the last has left

static void console_port_ready(void)
{
    if (!console_port_opened)
    {
        console_port_opened = 1;
        ChipSharp_Runtime_UartOpen(0, 1, 0, 115200);
    }
}

void ChipSharp_Runtime_ConsolePortOpen(void)
{
    console_port_ready();
}

void ChipSharp_Runtime_ConsolePortWrite(const chipsharp_u8 *data, chipsharp_i32 count)
{
    console_port_ready();
    for (chipsharp_i32 i = 0; i < count; i++)
    {
        u16 bits = (u16)(data + i);
        ChipSharp_Runtime_UartWriteByte(0, (bits & 0x8000u) != 0 ? *(const __flash u8 *)(bits & 0x7fffu) : data[i]);
        console_port_wrote = 1;
    }
}

chipsharp_i32 ChipSharp_Runtime_ConsolePortRead(chipsharp_u8 *data, chipsharp_i32 count)
{
    console_port_ready();
    chipsharp_i32 moved = 0;
    while (moved < count)
    {
        chipsharp_i32 value = ChipSharp_Runtime_UartReadByte(0);
        if (value < 0)
        {
            break;
        }

        data[moved++] = (chipsharp_u8)value;
    }

    return moved;
}

chipsharp_i32 ChipSharp_Runtime_ConsolePortAvailable(void)
{
    console_port_ready();
    return ChipSharp_Runtime_UartAvailable(0);
}

// TXC0 is cleared with each byte sent (atmega328p_runtime.c's send), and set once the last has gone with nothing after.
void ChipSharp_Runtime_ConsolePortFlush(void)
{
    console_port_ready();
    if (console_port_wrote)
    {
        while ((REG(UCSR0A) & UCSR0A_TXC0) == 0)
        {
        }
    }
}

chipsharp_i32 ChipSharp_Runtime_ConsolePortConnected(void)
{
    return 1;
}
#endif
