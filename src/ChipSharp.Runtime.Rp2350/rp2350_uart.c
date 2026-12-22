// ChipSharp runtime for the Raspberry Pi RP2350: the serial ports UART0 and UART1 (ARM's PL011, the RP2040's, datasheet
// 12.1), as the console (Console.Write and WriteLine, the failures' messages, Console.Read: UART0), ChipSharp.Hardware's
// Uart and the uart event. rp2040_uart.c and the console of rp2040_runtime.c, at the RP2350's addresses and interrupts
// (UART0_IRQ 33, UART1_IRQ 34), on the ARMv7-M base (BASEPRI's masking, armv7m_sleep's wait).
//
// 8 data bits, no parity, one stop bit; the FIFOs (32 bytes each way) on. The speed is clk_peri (150 MHz) / (16 * the
// divisor), the divisor in 64ths, rounded as pico-sdk's uart_set_baudrate rounds it: 144 to 9375000 baud.
//
//   chipsharp_console_write            Console.Write's bytes (chipsharp_console.c makes them), once the send FIFO has
//   chipsharp_failure_write            room for each: the failures' messages too; UART0 starts at 115200 baud on GPIO 0
//                                      (TX) and 1 (RX) on the first, unless Uart.Open set it up, whose pins and speed the
//                                      console then keeps
//   ChipSharp_Runtime_UartOpen         Uart.Open: a port on two of its pins, at a speed; it receives from then on
//   ChipSharp_Runtime_UartWriteByte    Uart.Write and WriteByte: one byte, once the send FIFO has room
//   ChipSharp_Runtime_UartReadByte     Uart.Read and ReadByte: the next byte received, or -1; never waits
//   ChipSharp_Runtime_UartAvailable    Uart.Available: how many bytes wait
//   ChipSharp_Runtime_UartWatch, ...   Uart.Watch and Unwatch: the uart event, the program's [Interrupt(Event.Uart)]
//                                      method's entry chipsharp_isr_irq54 (rp2350.json's "interrupts.uart.irq")
//   ChipSharp_Runtime_ConsoleRead      Console.Read: the next char of UART0's input, UTF-8 decoded as .NET decodes it;
//                                      waits for it, the core asleep (WFI) until an interrupt comes
//   ChipSharp_Runtime_ConsoleKeyAvailable  Console.KeyAvailable: whether Console.Read has input waiting; never waits
//   ChipSharp_Runtime_UartFormat, ...  Uart.Open's frame formats, WaitSent, Sending, SendBreak, BreakReceived and
//                                      DriverEnable: the end of this file, only in the build of a program that uses one
//
// Receiving: from Open (or the first Console.Read, which starts UART0 receiving at the console's speed), each port's
// interrupt (on 16 bytes in the FIFO, or when the line has been quiet for 32 bits' time) moves the bytes from the FIFO
// into the port's buffer of BUFFER_SIZE bytes, so bytes are not lost while the program is busy; when it is full, the
// bytes that come after are dropped. After the bytes are in, a watched port runs the uart event's method, in the same
// interrupt. The interrupts' handlers reach the receiving through a hook that Open puts in, so a program that only sends
// links none of it (the vector table names the handlers, and keeps them, in every program).
//
// A program that asks (UartReadByte, UartAvailable, UartBreakReceived) does not wait for that interrupt: when the
// buffer is empty, it takes the FIFO's oldest byte, as rp2040_uart.c does and explains, each with the interrupts masked
// for a moment (37 clock cycles, 0.25 us; 22 when the FIFO is empty). Not on a port the program watches, whose bytes
// come with the event; Console.Read and ConsolePort take the buffer's bytes alone.
//
// A port that does not exist, a pin it cannot use, a speed it cannot run at, or a port used before Open stop the program
// (chipsharp_hardware_failure, armv7m_console_failures.c) with a message that says what to do.

#include "rp2350_chip.h"

#if __has_include("rp2350_usb_console.h")
// the board's console is its USB port ("consolePort": "usb", rp2350_usb.c): no console here, the two ports the program's
#define RP2350_USB_CONSOLE 1 // the build's marker of the USB console (Rp2350Runtime adds it for such a board alone)
#endif

#if __has_include("chipsharp_uart_line.h")
#include "chipsharp_uart_line.h"
#define RP2350_UART_LINE 1 // the build's marker of the line control (UartLineRuntime adds it for a program that uses it)
#endif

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
#define PORT_COUNT 2
#define CONSOLE_BAUD 115200

// The speeds the divisor makes from clk_peri: 16 * 65535 clocks a bit (with the fraction) down to 16.
#define BAUD_MIN 144
#define BAUD_MAX 9375000

// Bytes received and not read yet, per port; a power of two.
#define BUFFER_SIZE 256u

struct port
{
    // Bytes received, counted since Open: the interrupt adds at head, the program takes at tail, each wrapping round the
    // buffer; head - tail are waiting.
    volatile u32 head;
    volatile u32 tail;
    volatile u32 watched;
    u32 open;
    chipsharp_i32 tx; // the pins, while it is open
    chipsharp_i32 rx;
    u8 bytes[BUFFER_SIZE];
#if defined(RP2350_UART_LINE)
    u32 lcr; // LCR_H as Open and the frame format left it, which DetectBaud's reset keeps
#if defined(CHIPSHARP_UART_BREAKS)
    // While a break waits (break_waiting), where it came among the bytes received (a count, as head): the program takes
    // the bytes before it, then the break (UartBreakReceived), then the bytes after it.
    volatile u32 break_at;
    volatile u32 break_waiting;
#endif
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    u32 driver; // the driver-enable pin's bit in SIO's GPIO registers; 0 for none
    volatile u32 driver_check; // while driver_waits, when the alarm looks at the port next (TIMERAWL's count)
    volatile u32 driver_waits;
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
static void driver_on(chipsharp_i32 index);
static void driver_forget(struct port *port);
#endif

volatile u8 rp2350_uart0_started;

// The ports' interrupts reach the receiving through these, which Open puts in
static void (*volatile receive_hook[PORT_COUNT])(chipsharp_i32 port);

// ---- Starting and sending ------------------------------------------------------------------------------------------

// The port through a reset, then set up at baud: the divisor in 1/128ths, rounded as pico-sdk's uart_set_baudrate does.
static void start(chipsharp_i32 port, chipsharp_i32 baud)
{
    u32 base = RP2350_UART_BASE(port);
    rp2350_reset(RESET_UART0 << port);
    u32 divisor = 8u * RP2350_CLK_PERI_HZ / (u32)baud + 1u;
    REG(base + UART_IBRD) = divisor >> 7;
    REG(base + UART_FBRD) = (divisor & 0x7fu) >> 1;
    REG(base + UART_LCR_H) = UART_LCR_H_8_BITS | UART_LCR_H_FIFO_ENABLE; // also latches the divisors
    REG(base + UART_CR) = UART_CR_ENABLE;
}

static void send(chipsharp_i32 port, const char *bytes, chipsharp_count count)
{
    u32 base = RP2350_UART_BASE(port);
    for (chipsharp_count i = 0; i < count; i++)
    {
        while ((REG(base + UART_FR) & UART_FR_TXFF) != 0)
        {
        }

        REG(base + UART_DR) = (u8)bytes[i];
    }
}

#if !defined(RP2350_USB_CONSOLE)
// UART0 as the console: at 115200 baud on GPIO 0 and 1, the first time it writes (unless Uart.Open set it up).
static void start_console(void)
{
    u32 mask = armv7m_mask();
    if (!rp2350_uart0_started)
    {
        start(0, CONSOLE_BAUD);
        rp2350_select_function(0, FUNCTION_UART);
        rp2350_select_function(1, FUNCTION_UART);
        rp2350_uart0_started = 1;
    }

    armv7m_unmask(mask);
}

// Console.Write and Console.WriteLine (chipsharp_console.c) write here: text as the UTF-8 bytes of its literal.
void chipsharp_console_write(const char *bytes, chipsharp_count count)
{
    start_console();
    send(0, bytes, count);
}

// The hardware contract's failure output: the console's UART0, where armv7m_console_failures.c's messages go; nowhere
// in a program that owns the console's port (ChipSharp.Hardware.ConsolePort, the end of this file: its build has
// chipsharp_console_port.h).
void chipsharp_failure_write(const char *text, chipsharp_count count)
{
#if __has_include("chipsharp_console_port.h")
    (void)text;
    (void)count;
#else
    start_console();
    send(0, text, count);
#endif
}
#endif

// ---- Receiving -----------------------------------------------------------------------------------------------------

// The entry of the program's [Interrupt(Event.Uart)] method; this empty one when it has none.
__attribute__((weak)) void UART_EVENT(void)
{
}

// The hook: the FIFO's bytes into the buffer (bits 8-11 of DR say what went wrong with one, if anything: it is kept as
// it came), a wait (Console.Read) woken, and the method of a watched port with bytes waiting.
static void received(chipsharp_i32 index)
{
    struct port *port = &ports[index];
    u32 base = RP2350_UART_BASE(index);
    while ((REG(base + UART_FR) & UART_FR_RXFE) == 0)
    {
#if defined(CHIPSHARP_UART_BREAKS)
        u32 data = REG(base + UART_DR);
        u32 value = data & 0xffu;
        if ((data & UART_DR_BE) != 0) // a break: its zero byte is not kept
        {
            break_came(port);
            continue;
        }
#else
        u32 value = REG(base + UART_DR) & 0xffu;
#endif
        if (port->head - port->tail < BUFFER_SIZE)
        {
            port->bytes[port->head % BUFFER_SIZE] = (u8)value;
            port->head++;
        }
    }

    REG(base + UART_ICR) = UART_RECEIVE_INTERRUPTS; // write 1 to clear (an empty FIFO clears them too)
    armv7m_wake();
#if defined(CHIPSHARP_UART_BREAKS)
    if (port->watched && (port->head != port->tail || port->break_waiting)) // a break runs the method too
#else
    if (port->watched && port->head != port->tail)
#endif
    {
        UART_EVENT();
    }
}

// A port's interrupt: to the hook Open put in; one that comes without it (it cannot) is cleared, so that it does not
// come again and again.
static void interrupt(chipsharp_i32 port)
{
    void (*hook)(chipsharp_i32) = receive_hook[port];
    if (hook != 0)
    {
        hook(port);
    }
    else
    {
        REG(RP2350_UART_BASE(port) + UART_IMSC) = 0;
    }
}

void chipsharp_isr_irq33(void)
{
    interrupt(0);
}

void chipsharp_isr_irq34(void)
{
    interrupt(1);
}

// ---- Uart.Open ---------------------------------------------------------------------------------------------------

// The UART a pin can be the TX (0) or RX (1) of, its function 2 (datasheet 9.4, Table 677, the RP2040's): GPIO 0-3 are
// UART0's TX, RX, CTS and RTS, GPIO 4-7 UART1's, 8-11 UART1's, 12-15 UART0's, and so on in fours (16-19 UART0, 20-23 and
// 24-27 UART1, 28-29 UART0).
static int can_be(chipsharp_i32 pin, chipsharp_i32 port, u32 role)
{
    return RP2350_IS_PIN(pin) && ((u32)pin & 3u) == role && (chipsharp_i32)((((u32)pin + 4u) >> 3) & 1u) == port;
}

static void check_pin(chipsharp_i32 pin, chipsharp_i32 port, u32 role)
{
    if (can_be(pin, port, role))
    {
        return;
    }

    if (role == 0)
    {
        chipsharp_hardware_failure(port == 0
            ? "System.ArgumentException: GPIO {0} cannot be UART0's TX: on the RP2350 it is GPIO 0, 12, 16 or 28. "
              "(Parameter 'tx')"
            : "System.ArgumentException: GPIO {0} cannot be UART1's TX: on the RP2350 it is GPIO 4, 8, 20 or 24. "
              "(Parameter 'tx')", pin, 0, 0, 0);
    }

    chipsharp_hardware_failure(port == 0
        ? "System.ArgumentException: GPIO {0} cannot be UART0's RX: on the RP2350 it is GPIO 1, 13, 17 or 29. "
          "(Parameter 'rx')"
        : "System.ArgumentException: GPIO {0} cannot be UART1's RX: on the RP2350 it is GPIO 5, 9, 21 or 25. "
          "(Parameter 'rx')", pin, 0, 0, 0);
}

static void check_port(chipsharp_i32 port)
{
    if (port < 0 || port >= PORT_COUNT)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The RP2350 has UART0 and UART1; there is no "
            "UART{0}. (Parameter 'port')", port, 0, 0, 0);
    }
}

void ChipSharp_Runtime_UartOpen(chipsharp_i32 port, chipsharp_i32 tx, chipsharp_i32 rx, chipsharp_i32 baud)
{
    check_port(port);
    check_pin(tx, port, 0);
    check_pin(rx, port, 1);
    if (baud < BAUD_MIN || baud > BAUD_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: UART{0} cannot run at {1} baud: the RP2350's "
            "UARTs run at 144 to 9375000 baud. (Parameter 'baud')", port, baud, 0, 0);
    }

    struct port *state = &ports[port];
    u32 base = RP2350_UART_BASE(port);

    // what the port is still sending goes out first, at the old speed; then the port starts afresh
    if (state->open || (port == 0 && rp2350_uart0_started))
    {
        while ((REG(base + UART_FR) & UART_FR_BUSY) != 0)
        {
        }
    }

    u32 mask = armv7m_mask();

    // the pins it was open on before, or the console's, are no longer the port's
    if (state->open || (port == 0 && rp2350_uart0_started))
    {
        REG(IO_BANK0_GPIO_CTRL(state->open ? state->tx : 0)) = FUNCTION_NONE;
        REG(IO_BANK0_GPIO_CTRL(state->open ? state->rx : 1)) = FUNCTION_NONE;
    }

    start(port, baud);
    rp2350_select_function(tx, FUNCTION_UART);
    rp2350_select_function(rx, FUNCTION_UART);
    state->open = 1;
    state->tx = tx;
    state->rx = rx;
    state->head = 0;
    state->tail = 0;
#if defined(RP2350_UART_LINE)
    state->lcr = UART_LCR_H_8_BITS | UART_LCR_H_FIFO_ENABLE; // 8N1 again, until a frame format
#if defined(CHIPSHARP_UART_BREAKS)
    state->break_waiting = 0;
#endif
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    driver_forget(state);
#endif
#endif
    receive_hook[port] = received;
    REG(base + UART_IMSC) = UART_RECEIVE_INTERRUPTS;
    armv7m_enable_irq(RP2350_IRQ_UART0_IRQ + (u32)port);
    if (port == 0)
    {
        rp2350_uart0_started = 1;
    }

    armv7m_unmask(mask);
}

static struct port *open_port(chipsharp_i32 port)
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

void ChipSharp_Runtime_UartWriteByte(chipsharp_i32 port, chipsharp_i32 value)
{
    open_port(port);
    char byte = (char)value;
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    // the driver-enable pin high and its alarm set, once the FIFO has room (send waits for it again, at once)
    while ((REG(RP2350_UART_BASE(port) + UART_FR) & UART_FR_TXFF) != 0)
    {
    }

    driver_on(port);
#endif
    send(port, &byte, 1);
}

// The next byte in the buffer, or -1. The runtime's interrupts are masked for the moment it takes, as the program's main
// code and its [Interrupt(Event.Uart)] method may both read.
static chipsharp_i32 take(struct port *port)
{
    u32 mask = armv7m_mask();
    chipsharp_i32 value = -1;
    if (TAKEABLE(port))
    {
        value = port->bytes[port->tail % BUFFER_SIZE];
        port->tail++;
    }

    armv7m_unmask(mask);
    return value;
}

// The oldest entry of the FIFO into the buffer, as the receive interrupt would put it there (or its break noted), for a
// program that looks before the interrupt comes; 1 when there was one. Not on a port the program watches: its bytes come
// with the event. The interrupts are masked, and the buffer has room.
static u32 fetch(chipsharp_i32 index)
{
    struct port *port = &ports[index];
    u32 base = RP2350_UART_BASE(index);
    if (port->watched || (REG(base + UART_FR) & UART_FR_RXFE) != 0)
    {
        return 0;
    }

    u32 data = REG(base + UART_DR);
#if defined(CHIPSHARP_UART_BREAKS)
    if ((data & UART_DR_BE) != 0)
    {
        break_came(port);
        return 1;
    }
#endif
    port->bytes[port->head % BUFFER_SIZE] = (u8)data;
    port->head++;
    return 1;
}

// When the buffer has nothing for the program (no byte, no break), the FIFO's oldest entry: the buffer's bytes are all
// older than the FIFO's, so the order stays.
static u32 look(chipsharp_i32 index)
{
    struct port *port = &ports[index];
    u32 mask = armv7m_mask();
    u32 came = port->head == port->tail && !BREAK_WAITING(port) && fetch(index);
    armv7m_unmask(mask);
    return came;
}

// The next byte of the buffer or, when it is empty, of the FIFO; -1 when neither has one.
chipsharp_i32 ChipSharp_Runtime_UartReadByte(chipsharp_i32 port)
{
    struct port *state = open_port(port);
    chipsharp_i32 value = take(state);
    return value < 0 && look(port) ? take(state) : value;
}

// The PL011 does not say how many bytes its FIFO holds, so they go into the buffer, while it has room; the interrupts are
// masked for one byte at a time.
chipsharp_i32 ChipSharp_Runtime_UartAvailable(chipsharp_i32 port)
{
    struct port *state = open_port(port);
    u32 more;
    do
    {
        u32 mask = armv7m_mask();
        more = state->head - state->tail < BUFFER_SIZE && !BREAK_WAITING(state) && fetch(port);
        armv7m_unmask(mask);
    }
    while (more);
    return (chipsharp_i32)(RECEIVED(state) - state->tail);
}

// ---- The uart event ----------------------------------------------------------------------------------------------

// Bytes already waiting run the method at once: the port's interrupt is made pending, as if a byte had come.
void ChipSharp_Runtime_UartWatch(chipsharp_i32 port)
{
    struct port *state = open_port(port);
    u32 mask = armv7m_mask();
    state->watched = 1;
    if (state->head != state->tail)
    {
        armv7m_pend_irq(RP2350_IRQ_UART0_IRQ + (u32)port);
    }

    armv7m_unmask(mask);
}

void ChipSharp_Runtime_UartUnwatch(chipsharp_i32 port)
{
    open_port(port)->watched = 0;
}

// ---- Console.Read ------------------------------------------------------------------------------------------------

#if !defined(RP2350_USB_CONSOLE)

// A byte read too far (not part of the char before it), which the next char starts with: 0x100 | the byte; 0 for none.
static unsigned short console_next;

// The second half (a low surrogate) of a char above U+FFFF, which the next Console.Read returns; 0 for none.
static unsigned short console_low_surrogate;

// The next byte of UART0's input, waiting for it: asleep (WFI) until an interrupt comes, as one does when a byte
// arrives (armv7m_sleep: one that comes between the look at the buffer and the WFI wakes it at once).
static u8 console_byte(void)
{
    if (console_next != 0)
    {
        u8 value = (u8)console_next;
        console_next = 0;
        return value;
    }

    for (;;)
    {
        armv7m_woken = 0;
        chipsharp_i32 value = take(&ports[0]);
        if (value >= 0)
        {
            return (u8)value;
        }

        armv7m_sleep(&armv7m_woken);
    }
}

// Console.Read: the next char of the console's input, as .NET reads UTF-8: a char of one to three bytes, or the two
// halves of one of four bytes (a surrogate pair), and U+FFFD for each byte that is not part of a well-formed one. On the
// first call, UART0 starts receiving where the console sends: on GPIO 0 and 1, at 115200 baud (unless the program opened
// it with Uart.Open). It never ends: a serial line has no end of input.
chipsharp_i32 ChipSharp_Runtime_ConsoleRead(void)
{
    if (!ports[0].open)
    {
        ChipSharp_Runtime_UartOpen(0, 0, 1, CONSOLE_BAUD);
    }

    if (console_low_surrogate != 0)
    {
        unsigned short low = console_low_surrogate;
        console_low_surrogate = 0;
        return low;
    }

    u8 first = console_byte();
    u32 count;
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

    for (u32 i = 0; i < count; i++)
    {
        u8 next = console_byte();
        if (next < low || next > high)
        {
            console_next = (unsigned short)(0x100u | next);
            return 0xfffd;
        }

        value = (value << 6) | (next & 0x3fu);
        low = 0x80u;
        high = 0xbfu;
    }

    if (value >= 0x10000u)
    {
        value -= 0x10000u;
        console_low_surrogate = (unsigned short)(0xdc00u | (value & 0x3ffu));
        return (chipsharp_i32)(0xd800u | (value >> 10));
    }

    return (chipsharp_i32)value;
}

// Console.KeyAvailable: 1 when Console.Read has input waiting (the second half of a char it began, a byte it read too
// far, a byte in UART0's buffer), else 0; never waits. UART0 starts receiving on the first call, as on Console.Read's.
chipsharp_i32 ChipSharp_Runtime_ConsoleKeyAvailable(void)
{
    if (!ports[0].open)
    {
        ChipSharp_Runtime_UartOpen(0, 0, 1, CONSOLE_BAUD);
    }

    return console_low_surrogate != 0 || console_next != 0 || ports[0].head != ports[0].tail;
}
#endif

// ---- The console's port as raw bytes (ChipSharp.Hardware.ConsolePort) -----------------------------------------------
//
// Only the build of a program that uses it has this part (the build has chipsharp_console_port.h,
// ChipSharp.Abstractions' ConsolePortRuntime): every other program is compiled without it, to the byte. The port is
// where the board's console is. A program that calls these owns the port: its build has chipsharp_console_port.h, and
// this file's chipsharp_failure_write (rp2350_usb.c's on the USB port) write nothing then.
//
// On UART0 (GPIO 0 TX, GPIO 1 RX, 115200 baud: every board but rp2350-zero-usb) it is Uart's port 0: Open opens it as
// Uart.Open(0, 0, 1, 115200) does, and the bytes go through port 0's functions, its buffer of 256 bytes filled by its
// interrupt (those that come while it is full are lost: a UART has no flow control here), so the two are one port (a
// later Uart.Open(0, ...) moves it or changes its speed). Flush waits until FR's BUSY is clear: the FIFO empty and the
// last byte's stop bit sent. Connected is always 1: a UART cannot tell whether a PC is at the other end.
//
// On the USB port (rp2350-zero-usb, "consolePort": "usb": the build has rp2350_usb_console.h) it is the CDC serial
// port's buffers (chipsharp_usb_cdc.c's chipsharp_usb_port_...): a write waits for room while the PC has the port open
// (DTR or RTS on) and drops its bytes while it is closed; a read takes what has come; the PC's packets wait (NAK) while
// the receive buffer is full, so none is lost; Flush waits until the PC has taken the last packet (and the empty one
// after a full one); Connected is the port open. The 1200-baud touch still reboots the chip into BOOTSEL: a PC that
// opens the port at 1200 baud and closes it.

#if __has_include("chipsharp_console_port.h")
#if defined(RP2350_USB_CONSOLE)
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
    while ((REG(RP2350_UART_BASE(0) + UART_FR) & UART_FR_BUSY) != 0)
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
//                                       stop bits), datasheet 12.1; the PL011 takes a new LCR_H only while it is off
//                                       (pico-sdk 2.x's uart_set_format turns UARTEN off around it), so the port is
//                                       off for the moment of the write, right after Open, with nothing to send yet
//   ChipSharp_Runtime_UartWaitSent      waits until FR's BUSY is clear: "set as soon as the transmit FIFO becomes
//   ChipSharp_Runtime_UartSending       non-empty, and remains set until the complete byte, including all the stop
//                                       bits, has been sent from the shift register" (PL011 TRM, UARTFR); then the
//                                       driver-enable pin low
//   ChipSharp_Runtime_UartSendBreak     LCR_H's BRK: "a low-level is continually output on the UARTTXD output, after
//                                       completing transmission of the current character" (datasheet 12.1), set once
//                                       BUSY is clear, cleared after the break's time on TIMERAWL (a microsecond a
//                                       count), then the mark's time, polled with the interrupts on
//   ChipSharp_Runtime_UartBreakReceived a byte received with DR's BE set is a break (the line low past a whole
//                                       character: the PL011 then loads a 0 into the FIFO with BE, PL011 TRM UARTDR);
//                                       BEIM makes it raise the interrupt at once. The byte is dropped and the place
//                                       kept (break_at), up to which UartReadByte and UartAvailable give bytes until
//                                       UartBreakReceived takes it
//   ChipSharp_Runtime_UartDriverEnable  the pin an SIO output, low. The PL011 has no transmit-complete interrupt (its TX
//                                       interrupt is the FIFO's level), so TIMER0's alarm 3 (TIMER0_IRQ_3, IRQ 3: alarm
//                                       0 is the delays' and the timer event's) looks at the port a character's time
//                                       after the first byte; BUSY still set, it looks again a bit's time later when the
//                                       FIFO is empty (TXFE), a character's when not; BUSY clear, the pin goes low: at
//                                       most a bit's time after the last stop bit. Its handler is chipsharp_isr_irq3,
//                                       the vector table's weak one put in, at the runtime's one priority.

#if defined(RP2350_UART_LINE)

#define UART_FR_TXFE (1u << 7)
#define UART_LCR_H_BRK (1u << 0)
#define UART_LCR_H_PEN (1u << 1)
#define UART_LCR_H_EPS (1u << 2)
#define UART_LCR_H_STP2 (1u << 3)
#define UART_LCR_H_WLEN_SHIFT 5

#define LINE_TIMERAWL TIMER0_TIMERAWL

// The time on TIMERAWL, a microsecond a count, passes microseconds (at least: a count that has begun is not counted).
static void line_wait(chipsharp_i32 microseconds)
{
    u32 begun = REG(LINE_TIMERAWL);
    while (REG(LINE_TIMERAWL) - begun <= (u32)microseconds)
    {
    }
}

void ChipSharp_Runtime_UartFormat(chipsharp_i32 port, chipsharp_i32 parity, chipsharp_i32 data_bits,
    chipsharp_i32 stop_bits)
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

    u32 lcr = ((u32)(data_bits - 5) << UART_LCR_H_WLEN_SHIFT) | UART_LCR_H_FIFO_ENABLE
        | (parity != CHIPSHARP_UART_PARITY_NONE ? UART_LCR_H_PEN : 0u)
        | (parity == CHIPSHARP_UART_PARITY_EVEN ? UART_LCR_H_EPS : 0u) | (stop_bits == 2 ? UART_LCR_H_STP2 : 0u);
    u32 base = RP2350_UART_BASE(port);
    while (REG(base + UART_FR) & UART_FR_BUSY)
    {
    }

    u32 mask = armv7m_mask();
    REG(base + UART_CR) = 0;
    REG(base + UART_LCR_H) = lcr;
    REG(base + UART_CR) = UART_CR_ENABLE;
    state->lcr = lcr;
    armv7m_unmask(mask);
}

chipsharp_i32 ChipSharp_Runtime_UartSending(chipsharp_i32 port)
{
    open_port(port);
    return (REG(RP2350_UART_BASE(port) + UART_FR) & UART_FR_BUSY) != 0;
}

void ChipSharp_Runtime_UartWaitSent(chipsharp_i32 port)
{
    struct port *state = open_port(port);
    u32 base = RP2350_UART_BASE(port);
    while (REG(base + UART_FR) & UART_FR_BUSY)
    {
    }

#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    u32 mask = armv7m_mask();
    if (state->driver != 0 && (REG(base + UART_FR) & UART_FR_BUSY) == 0) // (a handler may have sent since)
    {
        REG(SIO_GPIO_OUT_CLR) = state->driver;
        state->driver_waits = 0;
    }

    armv7m_unmask(mask);
#else
    (void)state;
#endif
}

void ChipSharp_Runtime_UartSendBreak(chipsharp_i32 port, chipsharp_i32 break_time, chipsharp_i32 mark_time)
{
    struct port *state = open_port(port);
    u32 base = RP2350_UART_BASE(port);
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    // the pin high from now on, for the break and the mark, and no alarm to take it low: the bytes after them set one
    u32 mask = armv7m_mask();
    if (state->driver != 0)
    {
        REG(SIO_GPIO_OUT_SET) = state->driver;
        state->driver_waits = 0;
    }

    armv7m_unmask(mask);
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

chipsharp_i32 ChipSharp_Runtime_UartBreakReceived(chipsharp_i32 port)
{
    struct port *state = open_port(port);
    look(port); // (a break still in the FIFO, for a program that has the interrupts off or calls from a handler)
    u32 mask = armv7m_mask();
    chipsharp_i32 taken = state->break_waiting && state->tail == state->break_at;
    if (taken)
    {
        state->break_waiting = 0;
    }

    armv7m_unmask(mask);
    return taken;
}
#else
// A program that does not call Uart.BreakReceived has none of it (the header says), but the contract's function is there
chipsharp_i32 ChipSharp_Runtime_UartBreakReceived(chipsharp_i32 port)
{
    open_port(port);
    return 0;
}
#endif

#if defined(CHIPSHARP_UART_DRIVER_ENABLE)

#define LINE_TIMER_ALARM3 0x400b001cu
#define LINE_TIMER_ARMED TIMER0_ARMED
#define LINE_TIMER_INTR TIMER0_INTR
#define LINE_TIMER_INTE TIMER0_INTE
#define LINE_TIMER_INTF 0x400b0044u // (datasheet 12.8.5: INTR, INTE, INTF, INTS)
#define LINE_TIMER_ALARM3_BIT (1u << 3)
#define LINE_TIMER_IRQ_3 3u

// The time bits take on the port, in microseconds, rounded up: the divisor (IBRD and FBRD, 64ths of a bit's 16 clocks) over
// clk_peri / 16, 600 of its 64ths a microsecond at 150 MHz; and a character's bits, from LCR_H.
static u32 line_bits_time(u32 base, u32 bits)
{
    u32 divisor = 64u * REG(base + UART_IBRD) + REG(base + UART_FBRD);
    return (bits * divisor + RP2350_CLK_PERI_HZ / 250000u - 1u) / (RP2350_CLK_PERI_HZ / 250000u);
}

static u32 line_character_bits(u32 base)
{
    u32 lcr = REG(base + UART_LCR_H);
    return 1u + 5u + ((lcr >> UART_LCR_H_WLEN_SHIFT) & 3u) + ((lcr & UART_LCR_H_PEN) != 0) + ((lcr & UART_LCR_H_STP2) != 0 ? 2u : 1u);
}

// Alarm 3 at when (TIMERAWL's count), as rp2040_interrupts.c sets alarm 1: one for a time that has passed already is
// disarmed and its interrupt forced (INTF), as the alarm itself would not fire until the count comes round again.
static void driver_alarm_at(u32 when)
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
    u32 now = REG(LINE_TIMERAWL);
    u32 next = 0;
    u32 any = 0;
    for (chipsharp_i32 index = 0; index < PORT_COUNT; index++)
    {
        struct port *port = &ports[index];
        if (!port->driver_waits)
        {
            continue;
        }

        if ((int)(now - port->driver_check) >= 0)
        {
            u32 base = RP2350_UART_BASE(index);
            u32 flags = REG(base + UART_FR);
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

void chipsharp_isr_irq3(void)
{
    REG(LINE_TIMER_INTF + ALIAS_CLEAR) = LINE_TIMER_ALARM3_BIT;
    REG(LINE_TIMER_INTR) = LINE_TIMER_ALARM3_BIT; // write 1 to clear
    driver_look();
}

// Before a byte goes into the FIFO: the pin high and, unless one is set, a look a character's time from now.
static void driver_on(chipsharp_i32 index)
{
    struct port *port = &ports[index];
    if (port->driver == 0)
    {
        return;
    }

    u32 mask = armv7m_mask();
    REG(SIO_GPIO_OUT_SET) = port->driver;
    if (!port->driver_waits)
    {
        u32 base = RP2350_UART_BASE(index);
        port->driver_check = REG(LINE_TIMERAWL) + line_bits_time(base, line_character_bits(base));
        port->driver_waits = 1;
        driver_look();
    }

    armv7m_unmask(mask);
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

void ChipSharp_Runtime_UartDriverEnable(chipsharp_i32 port, chipsharp_i32 pin)
{
    struct port *state = open_port(port);
    if (!RP2350_IS_PIN(pin))
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The RP2350A has GPIO 0 to 29; there is no GPIO "
            "{0}. (Parameter 'pin')", pin, 0, 0, 0);
    }

    if (pin == state->tx || pin == state->rx)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is UART{1}'s TX or RX: the driver-enable pin is "
            "another. (Parameter 'pin')", pin, port, 0, 0);
    }

    ChipSharp_Runtime_PinWrite(pin, 0);
    ChipSharp_Runtime_PinOutput(pin);
    u32 mask = armv7m_mask();
    driver_forget(state);
    state->driver = 1u << pin;
    REG(LINE_TIMER_INTE + ALIAS_SET) = LINE_TIMER_ALARM3_BIT;
    armv7m_enable_irq(LINE_TIMER_IRQ_3);
    armv7m_unmask(mask);
}
#else
// A program that does not call Uart.DriverEnable has none of it (the header says), but the contract's function is there
void ChipSharp_Runtime_UartDriverEnable(chipsharp_i32 port, chipsharp_i32 pin)
{
    (void)pin;
    open_port(port);
}
#endif
#endif

// ---- Uart.Close and Uart.DetectBaud ----------------------------------------------------------------------------------
//
// Only the build of a program that calls one has this part (the build has chipsharp_uart_control.h, ChipSharp.Abstractions'
// UartControlRuntime): every other program is compiled without it, to the byte. rp2040_uart.c's, at the RP2350's
// addresses, with the base's masking (BASEPRI, the runtime's interrupts) and SysTick at clk_sys's 150 MHz (clk_peri too),
// which this runtime does not use otherwise (its time is TIMER0's).
//
//   ChipSharp_Runtime_UartClose       what the port sends goes out (FR's BUSY clear), then its interrupt off, the UART
//                                     held in reset (as at start-up), its buffer emptied, not watched, its pins SIO's
//                                     inputs with no pull (Pin.Input); UART0's console starts it again on its next text
//   ChipSharp_Runtime_UartDetectBaud  times the next character's edges on the open port's RX pin (SIO's GPIO_IN) on
//                                     SysTick, the runtime's interrupts masked from the start bit's fall to the
//                                     character's end, then the port through a reset at that bit time (the divisor's
//                                     1/128ths are 8 * clk_peri / baud: 8 * span / bits, SysTick counting clk_peri)
//
// The steps and the limits are rp2040_uart.c's: 300 baud to about 1 Mbaud; the port at its new speed about 4 us after
// the character's last edge (the M33 divides in hardware), so a character sent right after, with no gap, is received up
// to 115200 baud.

#if __has_include("chipsharp_uart_control.h")
#include "chipsharp_uart_control.h"

#define SYST_ON (ARMV7M_SYST_CSR_ENABLE | ARMV7M_SYST_CSR_CLKSOURCE)
#define TICKS_MASK 0xffffffu
#define TICKS_HZ RP2350_CLK_SYS_HZ
#define TICKS() (~ARMV7M_SYST_CVR)

// A character at the slowest speed, ten bits: past it with no edge, the line is held low, not a character.
#define SLOWEST_CHARACTER (10u * (TICKS_HZ / CHIPSHARP_UART_SLOWEST_BAUD))

void ChipSharp_Runtime_UartClose(chipsharp_i32 port)
{
    check_port(port);
    struct port *state = &ports[port];
    if (!state->open)
    {
        return;
    }

    u32 base = RP2350_UART_BASE(port);
    while ((REG(base + UART_FR) & UART_FR_BUSY) != 0)
    {
    }

    u32 irq = RP2350_IRQ_UART0_IRQ + (u32)port;
    u32 mask = armv7m_mask();
    armv7m_disable_irq(irq);
    REG(base + UART_IMSC) = 0;
    REG(RESETS_RESET + ALIAS_SET) = RESET_UART0 << port;
    ARMV7M_NVIC_ICPR[irq >> 5] = 1u << (irq & 31u);
    receive_hook[port] = 0;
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
        rp2350_uart0_started = 0; // the console starts UART0 again, on GPIO 0 and 1 at 115200 baud
    }

    armv7m_unmask(mask);
    ChipSharp_Runtime_PinInput(state->tx);
    ChipSharp_Runtime_PinInput(state->rx);
}

// The edges of the character whose fall SysTick counted at fall, into times (ticks since the fall), until the rules of
// chipsharp_uart_control.h end it; how many. The runtime's interrupts are masked.
static u8 capture(u32 pin_mask, u32 fall, chipsharp_u32 *times)
{
    u8 count = 1;
    u32 level = 0; // the line after the last edge: low after the fall
    u32 shortest = TICKS_MASK;
    u32 limit = SLOWEST_CHARACTER;
    times[0] = 0;
    for (;;)
    {
        u32 t = (TICKS() - fall) & TICKS_MASK;
        u32 high = REG(SIO_GPIO_IN) & pin_mask;
        if (high != level)
        {
            u32 between = t - times[count - 1];
            u32 w = between < shortest ? between : shortest;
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

chipsharp_i32 ChipSharp_Runtime_UartDetectBaud(chipsharp_i32 port, chipsharp_i32 timeout)
{
    struct port *state = open_port(port);
    if (timeout <= 0)
    {
        return 0;
    }

    u32 base = RP2350_UART_BASE(port);
    u32 pin_mask = 1u << state->rx;
    u32 begun = rp2350_timer_low();
    while ((REG(base + UART_FR) & UART_FR_BUSY) != 0)
    {
    }

    u32 csr = ARMV7M_SYST_CSR;
    u32 rvr = ARMV7M_SYST_RVR;
    ARMV7M_SYST_RVR = TICKS_MASK;
    ARMV7M_SYST_CVR = 0;
    ARMV7M_SYST_CSR = SYST_ON;
    chipsharp_i32 found = 0;
    for (;;)
    {
        // the line idle (high), then its fall: the count read just before the look that saw it low, and the one before
        while ((REG(SIO_GPIO_IN) & pin_mask) == 0)
        {
            if (rp2350_timer_low() - begun >= (u32)timeout)
            {
                goto done;
            }
        }

        u32 mask;
        u32 before = TICKS();
        u32 fall;
        for (;;)
        {
            mask = armv7m_mask();
            fall = TICKS();
            if ((REG(SIO_GPIO_IN) & pin_mask) == 0)
            {
                break;
            }

            armv7m_unmask(mask);
            if (rp2350_timer_low() - begun >= (u32)timeout)
            {
                goto done;
            }

            before = fall;
        }

        chipsharp_u32 times[CHIPSHARP_UART_EDGES];
        u8 count = capture(pin_mask, fall, times);
        chipsharp_u32 span;
        u8 bits = chipsharp_uart_bits(times, count, &span);
        u32 look = (fall - before) & TICKS_MASK;
        if (bits != 0 && 4u * look * bits <= span)
        {
            // the port at once at that bit time, through a reset (which drops what the UART had of the character)
            u32 divisor = 8u * span / bits + 1u;
            if ((divisor >> 7) >= 1u && (divisor >> 7) <= 0xffffu)
            {
                rp2350_reset(RESET_UART0 << port);
                REG(base + UART_IBRD) = divisor >> 7;
                REG(base + UART_FBRD) = (divisor & 0x7fu) >> 1;
#if defined(RP2350_UART_LINE)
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

            armv7m_unmask(mask);
            found = chipsharp_uart_standard(chipsharp_uart_baud(span, bits, TICKS_HZ));
            break;
        }

        armv7m_unmask(mask);
    }

done:
    ARMV7M_SYST_CSR = csr;
    ARMV7M_SYST_RVR = rvr;
    return found;
}
#endif
