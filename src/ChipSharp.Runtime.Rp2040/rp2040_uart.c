// ChipSharp runtime for the Raspberry Pi RP2040: the serial ports UART0 and UART1 (ChipSharp.Hardware.Uart), and the
// console's input (Console.Read and Console.ReadLine, on UART0).
//
// Freestanding, like rp2040_runtime.c. 8 data bits, no parity, one stop bit; the FIFOs (32 bytes each way) on.
//
//   ChipSharp_Runtime_UartOpen         Uart.Open: a port on two of its pins, at a speed; it receives from then on
//   ChipSharp_Runtime_UartWriteByte    Uart.Write and WriteByte: one byte, once the send FIFO has room
//   ChipSharp_Runtime_UartReadByte     Uart.Read and ReadByte: the next byte received, or -1; never waits
//   ChipSharp_Runtime_UartAvailable    Uart.Available: how many bytes wait
//   ChipSharp_Runtime_UartWatch, ...   Uart.Watch and Unwatch: the uart event of [Interrupt(Event.Uart)] methods
//   ChipSharp_Runtime_ConsoleRead      Console.Read (and ReadLine, which reads with it): the next char of UART0's
//                                      input, UTF-8 decoded as .NET decodes it; waits for it
//   ChipSharp_Runtime_ConsoleKeyAvailable  Console.KeyAvailable: whether Console.Read has input waiting; never waits
//   chipsharp_console_receive          the next byte of UART0's input, or -1, for the live loader (rp2040_live.c)
//   ChipSharp_Runtime_UartFormat, ...  Uart.Open's frame formats, WaitSent, Sending, SendBreak, BreakReceived and
//                                      DriverEnable: the end of this file, only in the build of a program that uses one
//
// Receiving: from Open on, each port's receive interrupt (UART0_IRQ is IRQ 20, UART1_IRQ IRQ 21; on 16 bytes in the
// FIFO, or when the line has been quiet for 32 bits' time) moves the bytes from the FIFO into the port's buffer of
// BUFFER_SIZE bytes, so bytes are not lost while the program is busy; when the buffer is full, the bytes that come
// after are dropped. The handlers are the runtime's own, needed only by programs that receive, so they are not in the
// vector table in flash (which names every handler a program might have, so the linker would keep them, and their
// buffers, in every program): the first Open copies the table into RAM, points VTOR at the copy and puts them there,
// as pico-sdk's irq_set_exclusive_handler does. The program's own handlers are in the copy too.
//
// A program that asks (UartReadByte, UartAvailable, UartBreakReceived) does not wait for that interrupt: when the
// buffer is empty, it takes the FIFO's oldest byte, which the UART has there in the middle of its stop bit. The FIFO's
// bytes are all younger than the buffer's, and each is moved with the interrupts off (39 clock cycles, 0.3 us; 24 when
// the FIFO is empty), so the order is the line's whoever moves them, and a break (DR's BE) is noted where it stands.
// Not on a port the program watches: its bytes come with the event, as below. The event cannot come sooner without an
// interrupt for every byte: the FIFO's lowest level is 4 bytes (UARTIFLS, datasheet 4.2.8), the time-out is fixed
// (4.2.6.4), and without the FIFO a byte not taken within a character's time is lost. Console.Read and ConsolePort take
// the buffer's bytes alone.
//
// The uart event: after the bytes are in the buffer, a port that Uart.Watch watches makes IRQ 26, a spare interrupt
// with no peripheral of its own (pico-sdk's first "user IRQ"), pending; the target's "interrupts" table gives the
// program's [Interrupt(Event.Uart)] method that interrupt. It has the same priority, so it runs right after.
//
// A port that does not exist, a pin it cannot use, a speed it cannot run at, or a port used before Open stop the
// program (chipsharp_hardware_failure, rp2040_failures.c) with a message that says what to do.

#include "chipsharp_hardware.h"

#if __has_include("rp2040_usb_console.h")
#define RP2040_USB_CONSOLE 1 // the build's marker of the USB console (Rp2040Runtime adds it for such a board alone)
#endif

#if __has_include("chipsharp_uart_line.h")
#include "chipsharp_uart_line.h"
#define RP2040_UART_LINE 1 // the build's marker of the line control (UartLineRuntime adds it for a program that uses it)
#endif

#define REG(address) (*(volatile unsigned int *)(address))

// Every peripheral register has aliases that change only some bits in one write (datasheet 2.1.2).
#define ALIAS_SET 0x2000u
#define ALIAS_CLEAR 0x3000u

#define CLK_PERI_HZ 125000000u

#define RESETS_RESET 0x4000c000u
#define RESETS_RESET_DONE 0x4000c008u
#define RESET_UART0 (1u << 22)

#define IO_BANK0_GPIO_CTRL(pin) (0x40014004u + 8u * (unsigned int)(pin))
#define PADS_BANK0_GPIO(pin) (0x4001c004u + 4u * (unsigned int)(pin))
#define PAD_INPUT_ENABLE (1u << 6)
#define PAD_OUTPUT_DISABLE (1u << 7)
#define FUNCTION_UART 2u
#define FUNCTION_NONE 0x1fu
#define PIN_COUNT 30

#define UART_BASE(port) (0x40034000u + 0x4000u * (unsigned int)(port))
#define UART_DR 0x00u
#define UART_FR 0x18u
#define UART_IBRD 0x24u
#define UART_FBRD 0x28u
#define UART_LCR_H 0x2cu
#define UART_CR 0x30u
#define UART_IMSC 0x38u
#define UART_ICR 0x44u
#define UART_FR_BUSY (1u << 3)
#define UART_FR_RXFE (1u << 4)
#define UART_FR_TXFF (1u << 5)
#define UART_DR_BE (1u << 10) // a break received (with a 0), the line control's (the end of this file)
#define UART_LCR_H_8_BITS (3u << 5)
#define UART_LCR_H_FIFO_ENABLE (1u << 4)
#define UART_CR_ENABLE ((1u << 0) | (1u << 8) | (1u << 9)) // UARTEN, TXE, RXE
#if defined(CHIPSHARP_UART_BREAKS)
// and BEIM (a break received), in the build of a program that watches for breaks (the end of this file)
#define UART_RECEIVE_INTERRUPTS ((1u << 4) | (1u << 6) | (1u << 9))
#else
#define UART_RECEIVE_INTERRUPTS ((1u << 4) | (1u << 6))  // RXIM (the FIFO is half full), RTIM (the line is quiet)
#endif
#define UART_IRQ(port) (20u + (unsigned int)(port))
#define PORT_COUNT 2

// The speeds the divisor can make from clk_peri: 16 * 65535 clocks a bit (with the fraction) down to 16.
#define BAUD_MIN 120
#define BAUD_MAX 7812500

// The uart event's interrupt: rp2040.json's "interrupts.uart.irq".
#define UART_EVENT_IRQ 26u

#define NVIC_ISER 0xe000e100u
#define NVIC_ISPR 0xe000e200u
#define VTOR 0xe000ed08u
#define VECTOR_COUNT 48u // 16 for the core, 32 interrupts

// Bytes received and not read yet, per port; a power of two.
#define BUFFER_SIZE 256u

__attribute__((noreturn)) void chipsharp_hardware_failure(const char *text, int n0, int n1, int n2, int n3);

// In rp2040_runtime.c: set once UART0 is set up, so that the console keeps the pins and speed Open gave it.
extern unsigned int chipsharp_uart0_started;

typedef void (*vector)(void);

struct port
{
    // Bytes received, counted since Open: the interrupt adds at head, the program takes at tail, each wrapping round
    // the buffer; head - tail are waiting.
    volatile unsigned int head;
    volatile unsigned int tail;
    volatile unsigned int watched;
    unsigned int open;
    int tx; // the pins, while it is open
    int rx;
    unsigned char bytes[BUFFER_SIZE];
#if defined(RP2040_UART_LINE)
    unsigned int lcr; // LCR_H as Open and the frame format left it, which DetectBaud's reset keeps
#if defined(CHIPSHARP_UART_BREAKS)
    // While a break waits (break_waiting), where it came among the bytes received (a count, as head): the program takes
    // the bytes before it, then the break (UartBreakReceived), then the bytes after it.
    volatile unsigned int break_at;
    volatile unsigned int break_waiting;
#endif
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    unsigned int driver; // the driver-enable pin's bit in SIO's GPIO registers; 0 for none
    volatile unsigned int driver_check; // while driver_waits, when the alarm looks at the port next (TIMERAWL's count)
    volatile unsigned int driver_waits;
#endif
#endif
};

static struct port ports[PORT_COUNT];

#if defined(CHIPSHARP_UART_BREAKS)
static void break_came(struct port *port); // the line control's, at the end of this file
#define TAKEABLE(port) ((port)->head != (port)->tail && !((port)->break_waiting && (port)->tail == (port)->break_at))
#define RECEIVED(port) ((port)->break_waiting ? (port)->break_at : (port)->head)
#define BREAK_WAITING(port) ((port)->break_waiting)
#else
#define TAKEABLE(port) ((port)->head != (port)->tail)
#define RECEIVED(port) ((port)->head)
#define BREAK_WAITING(port) 0
#endif
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
static void driver_on(int index);
static void driver_forget(struct port *port);
#endif

// The vector table, in RAM, once the first port is open; aligned as VTOR needs (its bits 31-8).
static vector vectors_in_ram[VECTOR_COUNT] __attribute__((aligned(256)));

static unsigned int interrupts_off(void)
{
    unsigned int primask;
    __asm__ volatile("mrs %0, primask\n\tcpsid i" : "=r"(primask)::"memory");
    return primask;
}

static void interrupts_back(unsigned int primask)
{
    __asm__ volatile("msr primask, %0" ::"r"(primask) : "memory");
}

// ---- Receiving ---------------------------------------------------------------------------------------------------

static void receive(int index)
{
    struct port *port = &ports[index];
    unsigned int base = UART_BASE(index);
    while ((REG(base + UART_FR) & UART_FR_RXFE) == 0)
    {
#if defined(CHIPSHARP_UART_BREAKS)
        unsigned int data = REG(base + UART_DR);
        unsigned int value = data & 0xffu;
        if ((data & UART_DR_BE) != 0) // a break: its zero byte is not kept
        {
            break_came(port);
            continue;
        }
#else
        unsigned int value = REG(base + UART_DR) & 0xffu; // (bits 8-11 say what went wrong with it, if anything)
#endif
        if (port->head - port->tail < BUFFER_SIZE)
        {
            port->bytes[port->head % BUFFER_SIZE] = (unsigned char)value;
            port->head++;
        }
    }

    REG(base + UART_ICR) = UART_RECEIVE_INTERRUPTS; // write 1 to clear (an empty FIFO clears them too)
    if (port->watched)
    {
        REG(NVIC_ISPR) = 1u << UART_EVENT_IRQ;
    }
}

static void received_on_uart0(void)
{
    receive(0);
}

static void received_on_uart1(void)
{
    receive(1);
}

// Makes handler the one of interrupt irq, in the vector table in RAM (copied from the one VTOR points at, the first
// time). Interrupts are off.
static void handle(unsigned int irq, vector handler)
{
    if (REG(VTOR) != (unsigned int)vectors_in_ram)
    {
        const vector *table = (const vector *)REG(VTOR);
        for (unsigned int i = 0; i < VECTOR_COUNT; i++)
        {
            vectors_in_ram[i] = table[i];
        }

        REG(VTOR) = (unsigned int)vectors_in_ram;
        __asm__ volatile("dsb" ::: "memory");
    }

    vectors_in_ram[16u + irq] = handler;
}

// ---- Open --------------------------------------------------------------------------------------------------------

static void select_function(int pin, unsigned int function)
{
    unsigned int pad = REG(PADS_BANK0_GPIO(pin));
    REG(PADS_BANK0_GPIO(pin)) = (pad & ~PAD_OUTPUT_DISABLE) | PAD_INPUT_ENABLE;
    REG(IO_BANK0_GPIO_CTRL(pin)) = function;
}

// The UART a pin can be the TX (0) or RX (1) of, its function 2 (datasheet 2.19.2): GPIO 0-3 are UART0's TX, RX, CTS
// and RTS, GPIO 4-7 UART1's, 8-11 UART1's, 12-15 UART0's, and so on in fours (16-19 UART0, 20-23 and 24-27 UART1,
// 28-29 UART0).
static int can_be(int pin, int port, unsigned int role)
{
    return pin >= 0 && pin < PIN_COUNT && ((unsigned int)pin & 3u) == role
        && (int)((((unsigned int)pin + 4u) >> 3) & 1u) == port;
}

static void check_pin(int pin, int port, unsigned int role)
{
    if (can_be(pin, port, role))
    {
        return;
    }

    if (role == 0)
    {
        chipsharp_hardware_failure(port == 0
            ? "System.ArgumentException: GPIO {0} cannot be UART0's TX: on the RP2040 it is GPIO 0, 12, 16 or 28. "
              "(Parameter 'tx')"
            : "System.ArgumentException: GPIO {0} cannot be UART1's TX: on the RP2040 it is GPIO 4, 8, 20 or 24. "
              "(Parameter 'tx')", pin, 0, 0, 0);
    }

    chipsharp_hardware_failure(port == 0
        ? "System.ArgumentException: GPIO {0} cannot be UART0's RX: on the RP2040 it is GPIO 1, 13, 17 or 29. "
          "(Parameter 'rx')"
        : "System.ArgumentException: GPIO {0} cannot be UART1's RX: on the RP2040 it is GPIO 5, 9, 21 or 25. "
          "(Parameter 'rx')", pin, 0, 0, 0);
}

static void check_port(int port)
{
    if (port < 0 || port >= PORT_COUNT)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The RP2040 has UART0 and UART1; there is no "
            "UART{0}. (Parameter 'port')", port, 0, 0, 0);
    }
}

void ChipSharp_Runtime_UartOpen(int port, int tx, int rx, int baud)
{
    check_port(port);
    check_pin(tx, port, 0);
    check_pin(rx, port, 1);
    if (baud < BAUD_MIN || baud > BAUD_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: UART{0} cannot run at {1} baud: the RP2040's "
            "UARTs run at 120 to 7812500 baud. (Parameter 'baud')", port, baud, 0, 0);
    }

    struct port *state = &ports[port];
    unsigned int base = UART_BASE(port);
    unsigned int reset = RESET_UART0 << port;

    // what the port is still sending goes out first, at the old speed; then the port starts afresh
    if ((REG(RESETS_RESET) & reset) == 0 && (REG(base + UART_CR) & 1u) != 0)
    {
        while (REG(base + UART_FR) & UART_FR_BUSY)
        {
        }
    }

    // the pins it was open on before, or the console's, are no longer the port's
    unsigned int primask = interrupts_off();
    if (state->open || (port == 0 && chipsharp_uart0_started))
    {
        REG(IO_BANK0_GPIO_CTRL(state->open ? state->tx : 0)) = FUNCTION_NONE;
        REG(IO_BANK0_GPIO_CTRL(state->open ? state->rx : 1)) = FUNCTION_NONE;
    }

    REG(RESETS_RESET + ALIAS_SET) = reset;
    REG(RESETS_RESET + ALIAS_CLEAR) = reset;
    while ((REG(RESETS_RESET_DONE) & reset) == 0)
    {
    }

    // the divisor in 1/128ths, rounded as pico-sdk's uart_set_baudrate does
    unsigned int divisor = 8u * CLK_PERI_HZ / (unsigned int)baud + 1u;
    REG(base + UART_IBRD) = divisor >> 7;
    REG(base + UART_FBRD) = (divisor & 0x7fu) >> 1;
    REG(base + UART_LCR_H) = UART_LCR_H_8_BITS | UART_LCR_H_FIFO_ENABLE; // also latches the divisors
    REG(base + UART_CR) = UART_CR_ENABLE;
    select_function(tx, FUNCTION_UART);
    select_function(rx, FUNCTION_UART);
    state->open = 1;
    state->tx = tx;
    state->rx = rx;
    state->head = 0;
    state->tail = 0;
#if defined(RP2040_UART_LINE)
    state->lcr = UART_LCR_H_8_BITS | UART_LCR_H_FIFO_ENABLE; // 8N1 again, until a frame format
#if defined(CHIPSHARP_UART_BREAKS)
    state->break_waiting = 0;
#endif
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    driver_forget(state);
#endif
#endif

    handle(UART_IRQ(port), port == 0 ? received_on_uart0 : received_on_uart1);
    REG(base + UART_IMSC) = UART_RECEIVE_INTERRUPTS;
    REG(NVIC_ISER) = 1u << UART_IRQ(port);
    if (port == 0)
    {
        chipsharp_uart0_started = 1;
    }

    interrupts_back(primask);
}

static struct port *open_port(int port)
{
    check_port(port);
    if (!ports[port].open)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: UART{0} is not open: call Uart.Open({0}, tx, rx, "
            "baud) first.", port, 0, 0, 0);
    }

    return &ports[port];
}

// ---- Sending and reading -----------------------------------------------------------------------------------------

void ChipSharp_Runtime_UartWriteByte(int port, int value)
{
    open_port(port);
    unsigned int base = UART_BASE(port);
    while (REG(base + UART_FR) & UART_FR_TXFF)
    {
    }

#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    driver_on(port); // the driver-enable pin high, its alarm set
#endif
    REG(base + UART_DR) = (unsigned int)value & 0xffu;
}

// The next byte in the buffer, or -1. Interrupts are off for the moment it takes, as the program's main code and its
// [Interrupt(Event.Uart)] method may both read.
static int take(struct port *port)
{
    unsigned int primask = interrupts_off();
    int value = -1;
    if (TAKEABLE(port))
    {
        value = port->bytes[port->tail % BUFFER_SIZE];
        port->tail++;
    }

    interrupts_back(primask);
    return value;
}

// The oldest entry of the FIFO into the buffer, as the receive interrupt would put it there (or its break noted), for a
// program that looks before the interrupt comes; 1 when there was one. Not on a port the program watches: its bytes come
// with the event. Interrupts are off, and the buffer has room.
static unsigned int fetch(int index)
{
    struct port *port = &ports[index];
    unsigned int base = UART_BASE(index);
    if (port->watched || (REG(base + UART_FR) & UART_FR_RXFE) != 0)
    {
        return 0;
    }

    unsigned int data = REG(base + UART_DR);
#if defined(CHIPSHARP_UART_BREAKS)
    if ((data & UART_DR_BE) != 0)
    {
        break_came(port);
        return 1;
    }
#endif
    port->bytes[port->head % BUFFER_SIZE] = (unsigned char)data;
    port->head++;
    return 1;
}

// When the buffer has nothing for the program (no byte, no break), the FIFO's oldest entry: the buffer's bytes are all
// older than the FIFO's, so the order stays.
static unsigned int look(int index)
{
    struct port *port = &ports[index];
    unsigned int primask = interrupts_off();
    unsigned int came = port->head == port->tail && !BREAK_WAITING(port) && fetch(index);
    interrupts_back(primask);
    return came;
}

// The next byte of the buffer or, when it is empty, of the FIFO; -1 when neither has one.
int ChipSharp_Runtime_UartReadByte(int port)
{
    struct port *state = open_port(port);
    int value = take(state);
    return value < 0 && look(port) ? take(state) : value;
}

// The PL011 does not say how many bytes its FIFO holds, so they go into the buffer, while it has room; the interrupts are
// off for one byte at a time.
int ChipSharp_Runtime_UartAvailable(int port)
{
    struct port *state = open_port(port);
    unsigned int more;
    do
    {
        unsigned int primask = interrupts_off();
        more = state->head - state->tail < BUFFER_SIZE && !BREAK_WAITING(state) && fetch(port);
        interrupts_back(primask);
    }
    while (more);
    return (int)(RECEIVED(state) - state->tail);
}

// ---- The uart event ----------------------------------------------------------------------------------------------

void ChipSharp_Runtime_UartWatch(int port)
{
    struct port *state = open_port(port);
    unsigned int primask = interrupts_off();
    state->watched = 1;
    REG(NVIC_ISER) = 1u << UART_EVENT_IRQ;
    if (state->head != state->tail)
    {
        REG(NVIC_ISPR) = 1u << UART_EVENT_IRQ; // bytes are waiting: the method runs at once
    }

    interrupts_back(primask);
}

void ChipSharp_Runtime_UartUnwatch(int port)
{
    open_port(port)->watched = 0;
}

// ---- Console.Read ------------------------------------------------------------------------------------------------

// The next byte of UART0's input, or -1; never waits. UART0 starts receiving as for Console.Read. For the live loader
// (rp2040_live.c), which reads the console's input for the host's frames.
int chipsharp_console_receive(void)
{
    if (!ports[0].open)
    {
        ChipSharp_Runtime_UartOpen(0, 0, 1, 115200);
    }

    return take(&ports[0]);
}

// A byte read too far (not part of the char before it), which the next char starts with; -1 for none.
static int console_next = -1;

// The second half (a low surrogate) of a char above U+FFFF, which the next Console.Read returns; 0 for none.
static unsigned int console_low_surrogate;

// In a firmware for live upload, the live loader's (chipsharp_live.c), which reads UART0's input itself: the next byte
// that is not a frame's, or -1. Without the loader, there is none (a weak reference: null).
__attribute__((weak)) int chipsharp_live_console_byte(void);

// The next byte of UART0's input, waiting for it (asleep until an interrupt comes, as one does when a byte arrives).
static unsigned int console_byte(void)
{
    if (console_next >= 0)
    {
        unsigned int value = (unsigned int)console_next;
        console_next = -1;
        return value;
    }

    for (;;)
    {
        int value = chipsharp_live_console_byte != 0 ? chipsharp_live_console_byte() : take(&ports[0]);
        if (value >= 0)
        {
            return (unsigned int)value;
        }

        // an interrupt's return sets the event register, so a byte that arrives before this WFE wakes it at once
        __asm__ volatile("wfe");
    }
}

// Console.Read: the next char of the console's input, as .NET reads UTF-8: a char of one to three bytes, or the two
// halves of one of four bytes (a surrogate pair), and U+FFFD for each byte that is not part of a well-formed one. On
// the first call, UART0 starts receiving where the console sends: on GPIO 0 and 1, at 115200 baud (unless the program
// opened it with Uart.Open). It never ends: a serial line has no end of input.
#if defined(RP2040_USB_CONSOLE)
// On a board with the USB console, Console.Read is rp2040_usb.c's; this is UART0's for a firmware with the live loader
#define ChipSharp_Runtime_ConsoleRead rp2040_uart0_console_read
#endif
int ChipSharp_Runtime_ConsoleRead(void)
{
    if (!ports[0].open)
    {
        ChipSharp_Runtime_UartOpen(0, 0, 1, 115200);
    }

    if (console_low_surrogate != 0)
    {
        unsigned int low = console_low_surrogate;
        console_low_surrogate = 0;
        return (int)low;
    }

    unsigned int first = console_byte();
    unsigned int count;
    unsigned int value;
    unsigned int low = 0x80u; // the range the next byte must be in (the second one's is narrower after some firsts)
    unsigned int high = 0xbfu;
    if (first < 0x80u)
    {
        return (int)first;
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

    for (unsigned int i = 0; i < count; i++)
    {
        unsigned int next = console_byte();
        if (next < low || next > high)
        {
            console_next = (int)next;
            return 0xfffd;
        }

        value = (value << 6) | (next & 0x3fu);
        low = 0x80u;
        high = 0xbfu;
    }

    if (value >= 0x10000u)
    {
        value -= 0x10000u;
        console_low_surrogate = 0xdc00u | (value & 0x3ffu);
        return (int)(0xd800u | (value >> 10));
    }

    return (int)value;
}

// Console.KeyAvailable: 1 when Console.Read has input waiting, the second half of a char it began or a byte it read too
// far, a byte in UART0's buffer (with the live loader, its next byte that is not a frame's, which Console.Read then takes
// first); never waits. UART0 starts receiving on the first call, as on Console.Read's.
#if defined(RP2040_USB_CONSOLE)
// on a board with the USB console, rp2040_usb.c's is Console.KeyAvailable; this is UART0's, for the live loader's firmware
#define ChipSharp_Runtime_ConsoleKeyAvailable rp2040_uart0_console_key_available
#endif
int ChipSharp_Runtime_ConsoleKeyAvailable(void)
{
    if (!ports[0].open)
    {
        ChipSharp_Runtime_UartOpen(0, 0, 1, 115200);
    }

    if (console_low_surrogate != 0 || console_next >= 0)
    {
        return 1;
    }

    if (chipsharp_live_console_byte != 0)
    {
        console_next = chipsharp_live_console_byte();
        return console_next >= 0;
    }

    return ports[0].head != ports[0].tail;
}

// ---- The console's port as raw bytes (ChipSharp.Hardware.ConsolePort) -----------------------------------------------
//
// Only the build of a program that uses it has this part (the build has chipsharp_console_port.h,
// ChipSharp.Abstractions' ConsolePortRuntime): every other program is compiled without it, to the byte. The port is
// where the board's console is. A program that calls these owns the port: its build has chipsharp_console_port.h, and
// rp2040_runtime.c's chipsharp_failure_write and chipsharp_uart0_write (rp2040_usb.c's on the USB port) write nothing
// then.
//
// On UART0 (GPIO 0 TX, GPIO 1 RX, 115200 baud: every board but pico-usb) it is Uart's port 0: Open opens it as
// Uart.Open(0, 0, 1, 115200) does, and the bytes go through port 0's functions, its buffer of 256 bytes filled by its
// interrupt (those that come while it is full are lost: a UART has no flow control here), so the two are one port (a
// later Uart.Open(0, ...) moves it or changes its speed). Flush waits until FR's BUSY is clear: the FIFO empty and the
// last byte's stop bit sent. Connected is always 1: a UART cannot tell whether a PC is at the other end.
//
// On the USB port (pico-usb, "consolePort": "usb": the build has rp2040_usb_console.h) it is the CDC serial port's
// buffers (chipsharp_usb_cdc.c's chipsharp_usb_port_...): a write waits for room while the PC has the port open (DTR or
// RTS on) and drops its bytes while it is closed; a read takes what has come; the PC's packets wait (NAK) while the
// receive buffer is full, so none is lost; Flush waits until the PC has taken the last packet (and the empty one after
// a full one); Connected is the port open. The 1200-baud touch still reboots the chip into BOOTSEL: a PC that opens the
// port at 1200 baud and closes it.

#if __has_include("chipsharp_console_port.h")
#if defined(RP2040_USB_CONSOLE)
// chipsharp_usb_cdc.c's
void chipsharp_usb_port_write(const unsigned char *bytes, unsigned int count);
unsigned int chipsharp_usb_port_read(unsigned char *to, unsigned int count);
unsigned int chipsharp_usb_port_available(void);
void chipsharp_usb_port_flush(void);
int chipsharp_usb_open(void);

void ChipSharp_Runtime_ConsolePortOpen(void)
{
}

void ChipSharp_Runtime_ConsolePortWrite(const chipsharp_u8 *data, chipsharp_i32 count)
{
    if (count > 0)
    {
        chipsharp_usb_port_write(data, (unsigned int)count);
    }
}

chipsharp_i32 ChipSharp_Runtime_ConsolePortRead(chipsharp_u8 *data, chipsharp_i32 count)
{
    return count > 0 ? (chipsharp_i32)chipsharp_usb_port_read(data, (unsigned int)count) : 0;
}

chipsharp_i32 ChipSharp_Runtime_ConsolePortAvailable(void)
{
    return (chipsharp_i32)chipsharp_usb_port_available();
}

void ChipSharp_Runtime_ConsolePortFlush(void)
{
    chipsharp_usb_port_flush();
}

chipsharp_i32 ChipSharp_Runtime_ConsolePortConnected(void)
{
    return chipsharp_usb_open();
}
#else

static unsigned char console_port_opened;

static void console_port_ready(void)
{
    if (!console_port_opened)
    {
        console_port_opened = 1;
        ChipSharp_Runtime_UartOpen(0, 0, 1, 115200);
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
        ChipSharp_Runtime_UartWriteByte(0, data[i]);
    }
}

chipsharp_i32 ChipSharp_Runtime_ConsolePortRead(chipsharp_u8 *data, chipsharp_i32 count)
{
    console_port_ready();
    chipsharp_i32 moved = 0;
    while (moved < count)
    {
        chipsharp_i32 value = take(open_port(0)); // (as the interrupt brings them, as for Console.Read)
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
    struct port *state = open_port(0);
    return (chipsharp_i32)(RECEIVED(state) - state->tail);
}

void ChipSharp_Runtime_ConsolePortFlush(void)
{
    console_port_ready();
    while ((REG(0x40034018u) & UART_FR_BUSY) != 0)
    {
    }
}

chipsharp_i32 ChipSharp_Runtime_ConsolePortConnected(void)
{
    return 1;
}
#endif
#endif

// ---- Uart's line control: frame formats, WaitSent and Sending, breaks, the driver-enable pin ------------------------
//
// Only the build of a program that uses one has this part (the build has chipsharp_uart_line.h, ChipSharp.Abstractions'
// UartLineRuntime): every other program is compiled without it, to the byte. The header says too whether the program
// calls Uart.BreakReceived (CHIPSHARP_UART_BREAKS: the receive interrupt above takes breaks apart from bytes) and
// Uart.DriverEnable (CHIPSHARP_UART_DRIVER_ENABLE: UartWriteByte switches the pin on); a program that does not has
// neither.
//
//   ChipSharp_Runtime_UartFormat        LCR_H's WLEN (5 to 8 bits: 7 or 8 here), PEN and EPS (the parity), STP2 (two
//                                       stop bits), datasheet 4.2.8; the PL011 takes a new LCR_H only while it is off
//                                       (pico-sdk 2.x's uart_set_format turns UARTEN off around it), so the port is
//                                       off for the moment of the write, right after Open, with nothing to send yet
//   ChipSharp_Runtime_UartWaitSent      waits until FR's BUSY is clear: "set as soon as the transmit FIFO becomes
//   ChipSharp_Runtime_UartSending       non-empty, and remains set until the complete byte, including all the stop
//                                       bits, has been sent from the shift register" (PL011 TRM, UARTFR); then the
//                                       driver-enable pin low
//   ChipSharp_Runtime_UartSendBreak     LCR_H's BRK: "a low-level is continually output on the UARTTXD output, after
//                                       completing transmission of the current character" (datasheet 4.2.8), set once
//                                       BUSY is clear, cleared after the break's time on TIMERAWL (a microsecond a
//                                       count), then the mark's time, polled with the interrupts on
//   ChipSharp_Runtime_UartBreakReceived a byte received with DR's BE set is a break (the line low past a whole
//                                       character: the PL011 then loads a 0 into the FIFO with BE, PL011 TRM UARTDR);
//                                       BEIM makes it raise the interrupt at once. The byte is dropped and the place
//                                       kept (break_at), up to which UartReadByte and UartAvailable give bytes until
//                                       UartBreakReceived takes it
//   ChipSharp_Runtime_UartDriverEnable  the pin an SIO output, low. The PL011 has no transmit-complete interrupt (its TX
//                                       interrupt is the FIFO's level), so timer alarm 3 (TIMER_IRQ_3: alarm 0 is the
//                                       delays', alarm 1 the timer event's) looks at the port a character's time after
//                                       the first byte; BUSY still set, it looks again a bit's time later when the FIFO
//                                       is empty (TXFE), a character's when not; BUSY clear, the pin goes low: at most
//                                       a bit's time after the last stop bit. Its handler is in the RAM vector table,
//                                       as the receive handlers are.

#if defined(RP2040_UART_LINE)

#define UART_FR_TXFE (1u << 7)
#define UART_LCR_H_BRK (1u << 0)
#define UART_LCR_H_PEN (1u << 1)
#define UART_LCR_H_EPS (1u << 2)
#define UART_LCR_H_STP2 (1u << 3)
#define UART_LCR_H_WLEN_SHIFT 5

#define LINE_TIMERAWL 0x40054028u
#define SIO_GPIO_OUT_SET 0xd0000014u
#define SIO_GPIO_OUT_CLR 0xd0000018u

// The time on TIMERAWL, a microsecond a count, passes microseconds (at least: a count that has begun is not counted).
static void line_wait(int microseconds)
{
    unsigned int begun = REG(LINE_TIMERAWL);
    while (REG(LINE_TIMERAWL) - begun <= (unsigned int)microseconds)
    {
    }
}

void ChipSharp_Runtime_UartFormat(int port, int parity, int data_bits, int stop_bits)
{
    struct port *state = open_port(port);
    if (data_bits != 7 && data_bits != 8)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: UART{0} cannot send {1} data bits: ChipSharp's "
            "serial ports send 7 or 8. (Parameter 'dataBits')", port, data_bits, 0, 0);
    }

    if (parity < CHIPSHARP_UART_PARITY_NONE || parity > CHIPSHARP_UART_PARITY_EVEN)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: {0} is not a UartParity: None (0), Odd (1) or "
            "Even (2). (Parameter 'parity')", parity, 0, 0, 0);
    }

    if (stop_bits != 1 && stop_bits != 2)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: {0} is not a UartStopBits: One (1) or Two (2). "
            "(Parameter 'stopBits')", stop_bits, 0, 0, 0);
    }

    unsigned int lcr = ((unsigned int)(data_bits - 5) << UART_LCR_H_WLEN_SHIFT) | UART_LCR_H_FIFO_ENABLE
        | (parity != CHIPSHARP_UART_PARITY_NONE ? UART_LCR_H_PEN : 0u)
        | (parity == CHIPSHARP_UART_PARITY_EVEN ? UART_LCR_H_EPS : 0u) | (stop_bits == 2 ? UART_LCR_H_STP2 : 0u);
    unsigned int base = UART_BASE(port);
    while (REG(base + UART_FR) & UART_FR_BUSY)
    {
    }

    unsigned int primask = interrupts_off();
    REG(base + UART_CR) = 0;
    REG(base + UART_LCR_H) = lcr;
    REG(base + UART_CR) = UART_CR_ENABLE;
    state->lcr = lcr;
    interrupts_back(primask);
}

int ChipSharp_Runtime_UartSending(int port)
{
    open_port(port);
    return (REG(UART_BASE(port) + UART_FR) & UART_FR_BUSY) != 0;
}

void ChipSharp_Runtime_UartWaitSent(int port)
{
    struct port *state = open_port(port);
    unsigned int base = UART_BASE(port);
    while (REG(base + UART_FR) & UART_FR_BUSY)
    {
    }

#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    unsigned int primask = interrupts_off();
    if (state->driver != 0 && (REG(base + UART_FR) & UART_FR_BUSY) == 0) // (a handler may have sent since)
    {
        REG(SIO_GPIO_OUT_CLR) = state->driver;
        state->driver_waits = 0;
    }

    interrupts_back(primask);
#else
    (void)state;
#endif
}

void ChipSharp_Runtime_UartSendBreak(int port, int break_time, int mark_time)
{
    struct port *state = open_port(port);
    unsigned int base = UART_BASE(port);
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    // the pin high from now on, for the break and the mark, and no alarm to take it low: the bytes after them set one
    unsigned int primask = interrupts_off();
    if (state->driver != 0)
    {
        REG(SIO_GPIO_OUT_SET) = state->driver;
        state->driver_waits = 0;
    }

    interrupts_back(primask);
#else
    (void)state;
#endif
    while (REG(base + UART_FR) & UART_FR_BUSY)
    {
    }

    if (break_time > 0)
    {
        REG(base + UART_LCR_H + ALIAS_SET) = UART_LCR_H_BRK; // (BRK alone may change while the port is on)
        line_wait(break_time);
        REG(base + UART_LCR_H + ALIAS_CLEAR) = UART_LCR_H_BRK;
    }

    if (mark_time > 0)
    {
        line_wait(mark_time);
    }
}

#if defined(CHIPSHARP_UART_BREAKS)
// A break has come, after the bytes before it (head): it waits there; one that comes while another waits drops the bytes
// between the two (head back at the first), as the port keeps one. Interrupts are off (the receive handler).
static void break_came(struct port *port)
{
    if (port->break_waiting)
    {
        port->head = port->break_at;
    }
    else
    {
        port->break_at = port->head;
        port->break_waiting = 1;
    }
}

int ChipSharp_Runtime_UartBreakReceived(int port)
{
    struct port *state = open_port(port);
    look(port); // (a break still in the FIFO, for a program that has the interrupts off or calls from a handler)
    unsigned int primask = interrupts_off();
    int taken = state->break_waiting && state->tail == state->break_at;
    if (taken)
    {
        state->break_waiting = 0;
    }

    interrupts_back(primask);
    return taken;
}
#else
// A program that does not call Uart.BreakReceived has none of it (the header says), but the contract's function is there
int ChipSharp_Runtime_UartBreakReceived(int port)
{
    open_port(port);
    return 0;
}
#endif

#if defined(CHIPSHARP_UART_DRIVER_ENABLE)

#define LINE_TIMER_ALARM3 0x4005401cu
#define LINE_TIMER_ARMED 0x40054020u
#define LINE_TIMER_INTR 0x40054034u
#define LINE_TIMER_INTE 0x40054038u
#define LINE_TIMER_INTF 0x4005403cu
#define LINE_TIMER_ALARM3_BIT (1u << 3)
#define LINE_TIMER_IRQ_3 3u

// The time bits take on the port, in microseconds, rounded up: the divisor (IBRD and FBRD, 64ths of a bit's 16 clocks) over
// clk_peri / 16, 500 of its 64ths a microsecond at 125 MHz; and a character's bits, from LCR_H.
static unsigned int line_bits_time(unsigned int base, unsigned int bits)
{
    unsigned int divisor = 64u * REG(base + UART_IBRD) + REG(base + UART_FBRD);
    return (bits * divisor + 499u) / 500u;
}

static unsigned int line_character_bits(unsigned int base)
{
    unsigned int lcr = REG(base + UART_LCR_H);
    return 1u + 5u + ((lcr >> UART_LCR_H_WLEN_SHIFT) & 3u) + ((lcr & UART_LCR_H_PEN) != 0) + ((lcr & UART_LCR_H_STP2) != 0 ? 2u : 1u);
}

// Alarm 3 at when (TIMERAWL's count), as rp2040_interrupts.c sets alarm 1: one for a time that has passed already is
// disarmed and its interrupt forced (INTF), as the alarm itself would not fire until the count comes round again.
static void driver_alarm_at(unsigned int when)
{
    REG(LINE_TIMER_ALARM3) = when;
    if ((int)(REG(LINE_TIMERAWL) - when) >= 0 && (REG(LINE_TIMER_ARMED) & LINE_TIMER_ALARM3_BIT) != 0)
    {
        REG(LINE_TIMER_ARMED) = LINE_TIMER_ALARM3_BIT; // write 1 to disarm
        REG(LINE_TIMER_INTF + ALIAS_SET) = LINE_TIMER_ALARM3_BIT;
    }
}

// Each port whose pin waits and whose time has come: BUSY clear, the pin low; else a look again later. Then the alarm at
// the earliest look to come. Interrupts are off.
static void driver_look(void)
{
    unsigned int now = REG(LINE_TIMERAWL);
    unsigned int next = 0;
    unsigned int any = 0;
    for (int index = 0; index < PORT_COUNT; index++)
    {
        struct port *port = &ports[index];
        if (!port->driver_waits)
        {
            continue;
        }

        if ((int)(now - port->driver_check) >= 0)
        {
            unsigned int base = UART_BASE(index);
            unsigned int flags = REG(base + UART_FR);
            if ((flags & UART_FR_BUSY) == 0)
            {
                REG(SIO_GPIO_OUT_CLR) = port->driver;
                port->driver_waits = 0;
                continue;
            }

            port->driver_check = now + line_bits_time(base, (flags & UART_FR_TXFE) != 0 ? 1u : line_character_bits(base));
        }

        if (!any || (int)(port->driver_check - next) < 0)
        {
            next = port->driver_check;
            any = 1;
        }
    }

    if (any)
    {
        driver_alarm_at(next);
    }
}

static void driver_alarm(void)
{
    REG(LINE_TIMER_INTF + ALIAS_CLEAR) = LINE_TIMER_ALARM3_BIT;
    REG(LINE_TIMER_INTR) = LINE_TIMER_ALARM3_BIT; // write 1 to clear
    driver_look();
}

// Before a byte goes into the FIFO: the pin high and, unless one is set, a look a character's time from now.
static void driver_on(int index)
{
    struct port *port = &ports[index];
    if (port->driver == 0)
    {
        return;
    }

    unsigned int primask = interrupts_off();
    REG(SIO_GPIO_OUT_SET) = port->driver;
    if (!port->driver_waits)
    {
        unsigned int base = UART_BASE(index);
        port->driver_check = REG(LINE_TIMERAWL) + line_bits_time(base, line_character_bits(base));
        port->driver_waits = 1;
        driver_look();
    }

    interrupts_back(primask);
}

// Open and Close: the pin low, an output still, and no longer the port's.
static void driver_forget(struct port *port)
{
    if (port->driver != 0)
    {
        REG(SIO_GPIO_OUT_CLR) = port->driver;
        port->driver = 0;
        port->driver_waits = 0;
    }
}

void ChipSharp_Runtime_UartDriverEnable(int port, int pin)
{
    struct port *state = open_port(port);
    if (pin < 0 || pin >= PIN_COUNT)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The RP2040 has GPIO 0 to 29; there is no GPIO "
            "{0}. (Parameter 'pin')", pin, 0, 0, 0);
    }

    if (pin == state->tx || pin == state->rx)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is UART{1}'s TX or RX: the driver-enable pin is "
            "another. (Parameter 'pin')", pin, port, 0, 0);
    }

    ChipSharp_Runtime_PinWrite(pin, 0);
    ChipSharp_Runtime_PinOutput(pin);
    unsigned int primask = interrupts_off();
    driver_forget(state);
    state->driver = 1u << pin;
    handle(LINE_TIMER_IRQ_3, driver_alarm);
    REG(LINE_TIMER_INTE + ALIAS_SET) = LINE_TIMER_ALARM3_BIT;
    REG(NVIC_ISER) = 1u << LINE_TIMER_IRQ_3;
    interrupts_back(primask);
}
#else
// A program that does not call Uart.DriverEnable has none of it (the header says), but the contract's function is there
void ChipSharp_Runtime_UartDriverEnable(int port, int pin)
{
    (void)pin;
    open_port(port);
}
#endif
#endif

// ---- Uart.Close and Uart.DetectBaud ----------------------------------------------------------------------------------
//
// Only the build of a program that calls one has this part (the build has chipsharp_uart_control.h, ChipSharp.Abstractions'
// UartControlRuntime): every other program is compiled without it, to the byte.
//
//   ChipSharp_Runtime_UartClose       what the port sends goes out (FR's BUSY clear), then its interrupt off, the UART
//                                     held in reset (as at start-up), its buffer emptied, not watched, its pins SIO's
//                                     inputs with no pull (Pin.Input); UART0's console starts it again on its next text
//   ChipSharp_Runtime_UartDetectBaud  times the next character's edges on the open port's RX pin (SIO's GPIO_IN) on
//                                     SysTick, which counts clk_sys (125 MHz, clk_peri too) and which the runtime does not
//                                     use otherwise; then the port through a reset at that bit time
//
// DetectBaud, step by step (chipsharp_uart_control.h has the rules it shares): the line high first, then its fall, each
// look with the interrupts off (PRIMASK); from the fall on the interrupts stay off while capture() keeps each edge's
// SysTick count, read just before the pin, a turn of its loop a few dozen cycles; then the port at once at the bit time
// found, in the divisor's 1/128ths (8 * clk_peri / baud, as Open: with SysTick counting clk_peri, 8 * span / bits); the
// interrupts back on. A fall seen after a look that took more than a quarter of a bit (an interrupt's handler ran in
// between), or edges that do not make a character, and it waits for the next character. A character ends at the latest
// 9.5 bits after its fall (a 'U' at its ninth edge, the stop bit's rise); the sums and the reset then take about 22 us
// (the M0+ divides in software), so a character sent right after, with no gap, is received up to 38400 baud. The speeds
// it finds: 300 baud (CHIPSHARP_UART_SLOWEST_BAUD) to about 1 Mbaud, within a few cycles of 125 MHz an edge.

#if __has_include("chipsharp_uart_control.h")
#include "chipsharp_uart_control.h"

#define NVIC_ICER 0xe000e180u
#define NVIC_ICPR 0xe000e280u
#define SIO_GPIO_IN 0xd0000004u
#define TIMER_TIMERAWL 0x40054028u

// SysTick (ARMv6-M ARM B3.3): CSR's ENABLE and CLKSOURCE (the processor's clock), the reload, the count (24 bits, down)
#define SYST_CSR 0xe000e010u
#define SYST_RVR 0xe000e014u
#define SYST_CVR 0xe000e018u
#define SYST_ON 5u
#define TICKS_MASK 0xffffffu
#define TICKS_HZ 125000000u
#define TICKS() (~REG(SYST_CVR))

// A character at the slowest speed, ten bits: past it with no edge, the line is held low, not a character.
#define SLOWEST_CHARACTER (10u * (TICKS_HZ / CHIPSHARP_UART_SLOWEST_BAUD))

void ChipSharp_Runtime_UartClose(int port)
{
    check_port(port);
    struct port *state = &ports[port];
    if (!state->open)
    {
        return;
    }

    unsigned int base = UART_BASE(port);
    while (REG(base + UART_FR) & UART_FR_BUSY)
    {
    }

    unsigned int primask = interrupts_off();
    REG(NVIC_ICER) = 1u << UART_IRQ(port);
    REG(base + UART_IMSC) = 0;
    REG(RESETS_RESET + ALIAS_SET) = RESET_UART0 << port;
    REG(NVIC_ICPR) = 1u << UART_IRQ(port);
    state->open = 0;
    state->watched = 0;
    state->head = 0;
    state->tail = 0;
#if defined(CHIPSHARP_UART_BREAKS)
    state->break_waiting = 0;
#endif
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    driver_forget(state); // the pin low: the transceiver receives
#endif
    if (port == 0)
    {
        chipsharp_uart0_started = 0; // the console starts UART0 again, on GPIO 0 and 1 at 115200 baud
    }

    interrupts_back(primask);
    ChipSharp_Runtime_PinInput(state->tx);
    ChipSharp_Runtime_PinInput(state->rx);
}

// The edges of the character whose fall SysTick counted at fall, into times (ticks since the fall), until the rules of
// chipsharp_uart_control.h end it; how many. The interrupts are off.
static unsigned char capture(unsigned int mask, unsigned int fall, chipsharp_u32 *times)
{
    unsigned char count = 1;
    unsigned int level = 0; // the line after the last edge: low after the fall
    unsigned int shortest = TICKS_MASK;
    unsigned int limit = SLOWEST_CHARACTER;
    times[0] = 0;
    for (;;)
    {
        unsigned int t = (TICKS() - fall) & TICKS_MASK;
        unsigned int high = REG(SIO_GPIO_IN) & mask;
        if (high != level)
        {
            unsigned int between = t - times[count - 1];
            unsigned int w = between < shortest ? between : shortest;
            if (chipsharp_uart_past(t, w))
            {
                return count;
            }

            times[count++] = t;
            level = high;
            shortest = w;
            if (count == CHIPSHARP_UART_EDGES || chipsharp_uart_last(t, w))
            {
                return count;
            }

            limit = 19u * w / 2u < SLOWEST_CHARACTER ? 19u * w / 2u : SLOWEST_CHARACTER;
        }
        else if (t >= limit)
        {
            return count;
        }
    }
}

int ChipSharp_Runtime_UartDetectBaud(int port, int timeout)
{
    struct port *state = open_port(port);
    if (timeout <= 0)
    {
        return 0;
    }

    unsigned int base = UART_BASE(port);
    unsigned int mask = 1u << state->rx;
    unsigned int begun = REG(TIMER_TIMERAWL);
    while (REG(base + UART_FR) & UART_FR_BUSY)
    {
    }

    unsigned int csr = REG(SYST_CSR);
    unsigned int rvr = REG(SYST_RVR);
    REG(SYST_RVR) = TICKS_MASK;
    REG(SYST_CVR) = 0;
    REG(SYST_CSR) = SYST_ON;
    int found = 0;
    for (;;)
    {
        // the line idle (high), then its fall: the count read just before the look that saw it low, and the one before
        while ((REG(SIO_GPIO_IN) & mask) == 0)
        {
            if (REG(TIMER_TIMERAWL) - begun >= (unsigned int)timeout)
            {
                goto done;
            }
        }

        unsigned int primask;
        unsigned int before = TICKS();
        unsigned int fall;
        for (;;)
        {
            primask = interrupts_off();
            fall = TICKS();
            if ((REG(SIO_GPIO_IN) & mask) == 0)
            {
                break;
            }

            interrupts_back(primask);
            if (REG(TIMER_TIMERAWL) - begun >= (unsigned int)timeout)
            {
                goto done;
            }

            before = fall;
        }

        chipsharp_u32 times[CHIPSHARP_UART_EDGES];
        unsigned char count = capture(mask, fall, times);
        chipsharp_u32 span;
        unsigned char bits = chipsharp_uart_bits(times, count, &span);
        unsigned int look = (fall - before) & TICKS_MASK;
        if (bits != 0 && 4u * look * bits <= span)
        {
            // the port at once at that bit time, through a reset (which drops what the UART had of the character)
            unsigned int divisor = 8u * span / bits + 1u;
            if ((divisor >> 7) >= 1u && (divisor >> 7) <= 0xffffu)
            {
                unsigned int reset = RESET_UART0 << port;
                REG(RESETS_RESET + ALIAS_SET) = reset;
                REG(RESETS_RESET + ALIAS_CLEAR) = reset;
                while ((REG(RESETS_RESET_DONE) & reset) == 0)
                {
                }

                REG(base + UART_IBRD) = divisor >> 7;
                REG(base + UART_FBRD) = (divisor & 0x7fu) >> 1;
#if defined(RP2040_UART_LINE)
                REG(base + UART_LCR_H) = state->lcr; // the port's frame format; also latches the divisors
#else
                REG(base + UART_LCR_H) = UART_LCR_H_8_BITS | UART_LCR_H_FIFO_ENABLE; // also latches the divisors
#endif
                REG(base + UART_CR) = UART_CR_ENABLE;
                REG(base + UART_IMSC) = UART_RECEIVE_INTERRUPTS;
                state->head = 0;
                state->tail = 0;
#if defined(CHIPSHARP_UART_BREAKS)
                state->break_waiting = 0;
#endif
            }

            interrupts_back(primask);
            found = chipsharp_uart_standard(chipsharp_uart_baud(span, bits, TICKS_HZ));
            break;
        }

        interrupts_back(primask);
    }

done:
    REG(SYST_CSR) = csr;
    REG(SYST_RVR) = rvr;
    return found;
}
#endif
