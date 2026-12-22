// ChipSharp runtime for the nRF52840: its serial port UARTE0 (PS "UARTE"), as the console (Console.Write and WriteLine,
// the failure messages, Console.Read), ChipSharp.Hardware.Uart's port 0 and the uart event. Its pins are any two
// (PSEL), the console's P0.06 (TX) and P0.08 (RX), the nRF52840 SuperMini's TX and RX, until Uart.Open gives others.
// The SuperMini's USB port is the chip's own, which only the board "nrf52840-supermini-usb" makes the console (below): on
// "nrf52840-supermini" a USB-UART adapter at 3.3 V with its RX on TX and its TX on RX brings the console to a PC.
//
// 8 data bits, no parity, one stop bit (CONFIG 0), at the BAUDRATE of the PS's table for the speeds it has (1200 to
// 1000000 baud: 115200 is 0x01D60000, 9600 is 0x00275000, 1000000 is 0x10000000), at baud * 2^32 / 16 MHz rounded to
// steps of 0x1000 for another. Its bytes go through EasyDMA, which reads and writes the Data RAM alone (PS "EasyDMA":
// "EasyDMA is not able to access flash"):
//
//   chipsharp_console_write            Console.Write's bytes (chipsharp_console.c makes them), sent before it returns:
//   chipsharp_failure_write            the failures' messages too; copied into a RAM buffer, TXD.PTR at it, STARTTX,
//                                      then ENDTX (EasyDMA has read them all); UARTE0 starts at 115200 baud on P0.06
//                                      and P0.08 on the first, unless Uart.Open set it up, whose speed and pins the
//                                      console then keeps
//   ChipSharp_Runtime_UartOpen         Uart.Open(0, tx, rx, baud): the port on those pins at a speed; it receives from
//                                      then on
//   ChipSharp_Runtime_UartWriteByte    Uart.Write and WriteByte: one byte
//   ChipSharp_Runtime_UartReadByte     Uart.Read and ReadByte: the next byte received, or -1; never waits
//   ChipSharp_Runtime_UartAvailable    Uart.Available: how many bytes wait in the buffer
//   ChipSharp_Runtime_UartWatch, ...   Uart.Watch and Unwatch: the uart event, the program's [Interrupt(Event.Uart)]
//                                      method's entry chipsharp_isr_irq50 (nrf52840.json's "interrupts.uart.irq")
//   ChipSharp_Runtime_ConsoleRead      Console.Read: the next char of the console's input, UTF-8 decoded as .NET
//                                      decodes it; waits for it, the core asleep (WFI) until an interrupt comes
//   ChipSharp_Runtime_ConsoleKeyAvailable  Console.KeyAvailable: whether Console.Read has input waiting; never waits
//   nrf_uarte_finish                   before the program stops: the last bytes out of the transmitter
//   ChipSharp_Runtime_UartFormat, ...  Uart.Open's frame formats, WaitSent, Sending, SendBreak, BreakReceived and
//                                      DriverEnable: the end of this file, only in the build of a program that uses one
//
// Receiving: from Open (or the first Console.Read, which starts receiving at the console's speed), EasyDMA moves each
// byte into a one-byte RAM buffer (RXD.MAXCNT 1), and UARTE0's interrupt (IRQ 2: ENDRX) moves it into a buffer of
// BUFFER_SIZE bytes and starts the next (STARTRX); bytes that come between the two wait in the receiver's internal RX
// FIFO (PS "UARTE", Reception: "Data received when the internal RX FIFO is filled up, will be lost": a few bytes, a few
// hundred microseconds at 115200 baud, which only a long Interrupts.Off reaches). When the buffer is full, the bytes
// that come after are dropped; a byte with an error (framing, parity, a
// break) is kept as it came, as on the Pico, its ERROR event cleared. 64 bytes, 5.6 ms of input at 115200 baud; a
// program that sends only links none of it (the interrupt reaches the receiving through a hook its start puts in).
// After the bytes are in, a watched port runs the uart event's method, in the same interrupt.
//
// On a board whose console is the chip's USB port ("consolePort": "usb", the board "nrf52840-supermini-usb": the build
// has nrf52840_usb_console.h) the console's functions, Console.Read and ConsolePort are nrf52840_usb.c's and
// chipsharp_usb_cdc.c's, and UARTE0 is the program's serial port 0 alone (Uart.Open(0, ...)).

#include "nrf52840_chip.h"

#if __has_include("chipsharp_uart_line.h")
#include "chipsharp_uart_line.h"
#define NRF_UART_LINE 1 // the build's marker of the line control (UartLineRuntime adds it for a program that uses it)
#endif

#if __has_include("nrf52840_usb_console.h")
// the board's console is its USB port (nrf52840_usb.c): no console here, UARTE0 the program's serial port alone
#define NRF52840_USB_CONSOLE 1 // the build's marker of the USB console (Nrf52840Runtime adds it for such a board alone)
#endif

#define BAUD_MIN 1200
#define BAUD_MAX 1000000
#define BAUD_DEFAULT 115200

// The console's pins until Uart.Open gives others: the SuperMini's TX and RX
#define TX_DEFAULT NRF52840_PIN_P0_06
#define RX_DEFAULT NRF52840_PIN_P0_08

// Bytes received and not read yet; a power of two that divides 256, as head and tail count in bytes.
#define BUFFER_SIZE 64u

// The bytes EasyDMA sends from at a time, from a buffer on the sender's stack
#define SEND_SIZE 32u

// Bytes received, counted since receiving started: the interrupt adds at head, the program takes at tail, each wrapping
// round the buffer; head - tail are waiting.
static volatile u8 head;
static volatile u8 tail;
static volatile u8 watched;
static u8 bytes[BUFFER_SIZE];

// EasyDMA's buffer, in RAM, of the byte received
static volatile u8 received_byte;

// A transfer has been started: from then on, ENDTX set says the transmitter's EasyDMA is free (it is never cleared but to
// start the next transfer)
static u8 transmitted;

static u8 started;          // UARTE0 is set up (enabled, its pins and speed set)
static u8 receiving;        // and receives
static u32 baud_now;        // its speed, for nrf_uarte_finish's wait
static chipsharp_i32 tx_pin = -1;
static chipsharp_i32 rx_pin = -1;

// UARTE0's interrupt reaches the receiving through this, which its start puts in
static void (*volatile receive_hook)(void);

#if defined(NRF_UART_LINE)
static u64 line_sent_at; // when the last transfer's ENDTX came (the base's microseconds)
static u32 line_bits = 10u; // a character's bits in the port's format: 10 for 8N1
#endif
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

// ---- Starting and sending ------------------------------------------------------------------------------------------

// The speeds UARTE0's BAUDRATE has a value for (the SVD's, from the PS's table): each speed and its value
static const u32 speeds[][2] = {
    {1200u, UARTE0_BAUDRATE_BAUDRATE_Baud1200}, {2400u, UARTE0_BAUDRATE_BAUDRATE_Baud2400},
    {4800u, UARTE0_BAUDRATE_BAUDRATE_Baud4800}, {9600u, UARTE0_BAUDRATE_BAUDRATE_Baud9600},
    {14400u, UARTE0_BAUDRATE_BAUDRATE_Baud14400}, {19200u, UARTE0_BAUDRATE_BAUDRATE_Baud19200},
    {28800u, UARTE0_BAUDRATE_BAUDRATE_Baud28800}, {31250u, UARTE0_BAUDRATE_BAUDRATE_Baud31250},
    {38400u, UARTE0_BAUDRATE_BAUDRATE_Baud38400}, {56000u, UARTE0_BAUDRATE_BAUDRATE_Baud56000},
    {57600u, UARTE0_BAUDRATE_BAUDRATE_Baud57600}, {76800u, UARTE0_BAUDRATE_BAUDRATE_Baud76800},
    {115200u, UARTE0_BAUDRATE_BAUDRATE_Baud115200}, {230400u, UARTE0_BAUDRATE_BAUDRATE_Baud230400},
    {250000u, UARTE0_BAUDRATE_BAUDRATE_Baud250000}, {460800u, UARTE0_BAUDRATE_BAUDRATE_Baud460800},
    {921600u, UARTE0_BAUDRATE_BAUDRATE_Baud921600}, {1000000u, UARTE0_BAUDRATE_BAUDRATE_Baud1M},
};

// BAUDRATE for baud: the table's value for a speed it has (115200 is 0x01D60000, 115108 baud in fact: 16 MHz / 139);
// for another, baud * 2^32 / 16 MHz rounded to a multiple of 0x1000, the formula Nordic gives on DevZone for a speed
// its table does not have (near the speed asked for, not exactly it).
static u32 baudrate_of(u32 baud)
{
    for (u32 i = 0; i < sizeof speeds / sizeof speeds[0]; i++)
    {
        if (speeds[i][0] == baud)
        {
            return speeds[i][1];
        }
    }

    u64 exact = ((u64)baud << 32) / NRF_PCLK_HZ;
    return (u32)((exact + 0x800u) & 0xFFFFF000u);
}

// UARTE0 on tx and rx at baud, the TX pin an output high (the line's idle level) and the RX pin an input with its
// pull-up (the idle level when nothing is wired to it), as the PS's pin configuration has them. What it was still
// sending goes out first, at the speed it had.
static void start(chipsharp_i32 tx, chipsharp_i32 rx, u32 baud)
{
    nrf_uarte_finish();
    UARTE0_ENABLE = 0;
    NRF_OUTSET(tx) = NRF_MASK(tx);
    nrf_configure(tx, NRF_CNF_OUTPUT);
    nrf_configure(rx, NRF_CNF_INPUT | NRF_CNF_PULL_UP);
    UARTE0_PSEL_TXD = (u32)tx;
    UARTE0_PSEL_RXD = (u32)rx;
    UARTE0_PSEL_RTS = NRF52840_PSEL_DISCONNECTED;
    UARTE0_PSEL_CTS = NRF52840_PSEL_DISCONNECTED;
    UARTE0_CONFIG = 0;
    UARTE0_BAUDRATE = baudrate_of(baud);
    UARTE0_ENABLE = NRF52840_ENABLE_UARTE;
    tx_pin = tx;
    rx_pin = rx;
    baud_now = baud;
    started = 1;
}

// Waits until the transmitter's EasyDMA is free (ENDTX of the transfer before), then starts one of count bytes from
// bytes (in RAM), with the runtime's interrupts masked from the look at ENDTX to STARTTX, so that a handler's send never
// comes between them; then waits for its ENDTX. A handler's send that comes while Main's transfer runs waits for its end
// before it starts its own, and leaves ENDTX set: Main's wait ends with it.
static void transfer(const u8 *bytes, u32 count)
{
    for (;;)
    {
        u32 mask = armv7m_mask();
        if (!transmitted || UARTE0_EVENTS_ENDTX != 0)
        {
            NRF_CLEAR(UARTE0_EVENTS_ENDTX);
            UARTE0_TXD_PTR = (u32)(__UINTPTR_TYPE__)bytes;
            UARTE0_TXD_MAXCNT = count;
            NRF_TRIGGER(UARTE0_TASKS_STARTTX);
            transmitted = 1;
            armv7m_unmask(mask);
            break;
        }

        armv7m_unmask(mask);
    }

    while (UARTE0_EVENTS_ENDTX == 0)
    {
    }
#if defined(NRF_UART_LINE)
    line_sent_at = armv7m_microseconds();
#endif
}

// count bytes, a piece at a time through a buffer on the stack (the text may be in flash, which EasyDMA cannot read): at
// 115200 baud on P0.06 and P0.08 from the first unless the port was set up. Each caller has its own buffer, so a
// handler may send while Main does.
static void send(const char *text, chipsharp_count count)
{
    if (!started)
    {
        start(TX_DEFAULT, RX_DEFAULT, BAUD_DEFAULT);
    }

    u8 piece[SEND_SIZE];
    chipsharp_count done = 0;
    while (done < count)
    {
        u32 size = count - done > SEND_SIZE ? SEND_SIZE : (u32)(count - done);
        for (u32 i = 0; i < size; i++)
        {
            piece[i] = (u8)text[done + i];
        }

        transfer(piece, size);
        done += size;
    }
}

#if !defined(NRF52840_USB_CONSOLE)
void chipsharp_console_write(const char *text, chipsharp_count count)
{
    send(text, count);
}

// Nowhere in a program that owns the console's port (ChipSharp.Hardware.ConsolePort, the end of this file: its build
// has chipsharp_console_port.h).
void chipsharp_failure_write(const char *text, chipsharp_count count)
{
#if __has_include("chipsharp_console_port.h")
    (void)text;
    (void)count;
#else
    send(text, count);
#endif
}
#endif

// The last piece is in the transmitter at its ENDTX: two bytes' time at the port's speed (10 bits each) after it, and it
// has gone out.
void nrf_uarte_finish(void)
{
    if (started && transmitted && baud_now != 0)
    {
        while (UARTE0_EVENTS_ENDTX == 0)
        {
        }

        nrf_pause(20000000u / baud_now + 1u);
    }
}

// ---- Receiving -----------------------------------------------------------------------------------------------------

// The next byte into the one-byte RAM buffer.
static void receive_next(void)
{
    UARTE0_RXD_PTR = (u32)(__UINTPTR_TYPE__)&received_byte;
    UARTE0_RXD_MAXCNT = 1;
    NRF_TRIGGER(UARTE0_TASKS_STARTRX);
}

// The hook: a byte is in (ENDRX, RXD.AMOUNT 1); it goes into the buffer, and the next one is started. A wait
// (Console.Read) is woken.
static void received(void)
{
#if defined(CHIPSHARP_UART_BREAKS)
    u32 broke = 0;
#endif
    if (UARTE0_EVENTS_ERROR != 0)
    {
#if defined(CHIPSHARP_UART_BREAKS)
        broke = UARTE0_ERRORSRC & UARTE0_ERRORSRC_BREAK_MASK; // the line low past a frame (PS "UARTE", ERRORSRC)
#endif
        UARTE0_ERRORSRC = UARTE0_ERRORSRC; // the error's bits cleared (a 1 clears one)
        NRF_CLEAR(UARTE0_EVENTS_ERROR);
    }

    if (UARTE0_EVENTS_ENDRX != 0)
    {
        NRF_CLEAR(UARTE0_EVENTS_ENDRX);
#if defined(CHIPSHARP_UART_BREAKS)
        if (UARTE0_RXD_AMOUNT != 0 && !(broke && received_byte == 0) && (u8)(head - tail) < BUFFER_SIZE)
#else
        if (UARTE0_RXD_AMOUNT != 0 && (u8)(head - tail) < BUFFER_SIZE)
#endif
        {
            bytes[head % BUFFER_SIZE] = received_byte;
            head++;
        }

        receive_next();
    }

#if defined(CHIPSHARP_UART_BREAKS)
    if (broke)
    {
        // a break: it waits where it came, its 0 not kept; one that comes while another waits drops the bytes between the
        // two (the port keeps one)
        if (break_waiting)
        {
            head = break_at;
        }
        else
        {
            break_at = head;
            break_waiting = 1;
        }
    }
#endif

    armv7m_wake();
#if defined(CHIPSHARP_UART_BREAKS)
    if (watched && (head != tail || break_waiting)) // a break runs the method too
#else
    if (watched && head != tail)
#endif
    {
        UART_EVENT();
    }
}

// UARTE0's interrupt (IRQ 2): to the hook the receiving put in; one that comes without it (it cannot) clears the
// events, so that it does not come again and again.
void chipsharp_isr_irq2(void)
{
    void (*hook)(void) = receive_hook;
    if (hook != 0)
    {
        hook();
    }
    else
    {
        NRF_CLEAR(UARTE0_EVENTS_ENDRX);
        NRF_CLEAR(UARTE0_EVENTS_ERROR);
    }
}

// The entry of the program's [Interrupt(Event.Uart)] method; this empty one when it has none.
__attribute__((weak)) void UART_EVENT(void)
{
}

// Receiving on the port as it is set up, into an empty buffer.
static void start_receiving(void)
{
    u32 mask = armv7m_mask();
    receive_hook = received;
    head = 0;
    tail = 0;
#if defined(CHIPSHARP_UART_BREAKS)
    break_waiting = 0;
#endif
    if (!receiving)
    {
        NRF_CLEAR(UARTE0_EVENTS_ENDRX);
        NRF_CLEAR(UARTE0_EVENTS_ERROR);
        UARTE0_INTENSET = UARTE0_INTENSET_ENDRX_MASK | UARTE0_INTENSET_ERROR_MASK;
        receive_next();
        receiving = 1;
    }

    armv7m_unmask(mask);
    armv7m_enable_irq(NRF52840_IRQ_UART0_UARTE0);
}

// The receiver stopped (before the port is set up again): STOPRX, then RXTO, its end.
static void stop_receiving(void)
{
    if (!receiving)
    {
        return;
    }

    armv7m_disable_irq(NRF52840_IRQ_UART0_UARTE0);
    UARTE0_INTENCLR = 0xffffffffu;
    NRF_CLEAR(UARTE0_EVENTS_RXTO);
    NRF_TRIGGER(UARTE0_TASKS_STOPRX);
    u64 from = armv7m_microseconds();
    while (UARTE0_EVENTS_RXTO == 0 && armv7m_microseconds() - from < 10000u)
    {
    }

    NRF_CLEAR(UARTE0_EVENTS_RXTO);
    NRF_CLEAR(UARTE0_EVENTS_ENDRX);
    receiving = 0;
}

// ---- Uart
// ------------------------------------------------------------------------------------------------------------

static void check_port(chipsharp_i32 port)
{
    if (port != 0)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The nRF52840 has one serial port for Uart, 0 "
            "(its UARTE0); there is no port {0}. (Parameter 'port')", port, 0, 0, 0);
    }
}

void ChipSharp_Runtime_UartOpen(chipsharp_i32 port, chipsharp_i32 tx, chipsharp_i32 rx, chipsharp_i32 baud)
{
    check_port(port);
    if (!NRF_IS_USABLE(tx))
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} cannot be serial port 0's TX: the nRF52840 has "
            "no such pin to give it (P0.00-P0.31 are 0-31, P1.00-P1.15 32-47). (Parameter 'tx')", tx, 0, 0, 0);
    }

    if (!NRF_IS_USABLE(rx) || rx == tx)
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} cannot be serial port 0's RX: the nRF52840 has "
            "no such pin to give it, or it is the TX pin. (Parameter 'rx')", rx, 0, 0, 0);
    }

    if (baud < BAUD_MIN || baud > BAUD_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: Serial port 0 cannot run at {0} baud: the "
            "nRF52840 runs UARTE0 at 1200 to 1000000 baud. (Parameter 'baud')", baud, 0, 0, 0);
    }

    stop_receiving();
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    driver_forget(); // a later Open: 8N1 again (start's CONFIG 0), and no driver-enable pin
#endif
#if defined(NRF_UART_LINE)
    line_bits = 10u;
#endif
    start(tx, rx, (u32)baud);
    start_receiving();
}

static void check_open(chipsharp_i32 port)
{
    check_port(port);
    if (!receiving)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: Serial port {0} is not open: call Uart.Open({0}, "
            "tx, rx, baud) first.", port, 0, 0, 0);
    }
}

void ChipSharp_Runtime_UartWriteByte(chipsharp_i32 port, chipsharp_i32 value)
{
    check_open(port);
    char byte = (char)value;
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    driver_on();
    send(&byte, 1);
    driver_armed();
#else
    send(&byte, 1);
#endif
}

// The next byte in the buffer, or -1. The runtime's interrupts are masked for the moment it takes, as the program's
// main code and its [Interrupt(Event.Uart)] method may both read.
static chipsharp_i32 take(void)
{
    u32 mask = armv7m_mask();
    chipsharp_i32 value = -1;
    if (TAKEABLE())
    {
        value = bytes[tail % BUFFER_SIZE];
        tail++;
    }

    armv7m_unmask(mask);
    return value;
}

chipsharp_i32 ChipSharp_Runtime_UartReadByte(chipsharp_i32 port)
{
    check_open(port);
    return take();
}

chipsharp_i32 ChipSharp_Runtime_UartAvailable(chipsharp_i32 port)
{
    check_open(port);
    return (u8)(RECEIVED() - tail);
}

// ---- The uart event
// --------------------------------------------------------------------------------------------------

// Bytes already waiting run the method at once: UARTE0's interrupt is made pending, as if a byte had come.
void ChipSharp_Runtime_UartWatch(chipsharp_i32 port)
{
    check_open(port);
    u32 mask = armv7m_mask();
    watched = 1;
    if (head != tail)
    {
        armv7m_pend_irq(NRF52840_IRQ_UART0_UARTE0);
    }

    armv7m_unmask(mask);
}

void ChipSharp_Runtime_UartUnwatch(chipsharp_i32 port)
{
    check_open(port);
    watched = 0;
}

// ---- Console.Read
// ----------------------------------------------------------------------------------------------------

#if !defined(NRF52840_USB_CONSOLE)

// A byte read too far (not part of the char before it), which the next char starts with: 0x100 | the byte; 0 for none.
static unsigned short console_next;

// The second half (a low surrogate) of a char above U+FFFF, which the next Console.Read returns; 0 for none.
static unsigned short console_low_surrogate;

// The next byte of UARTE0's input, waiting for it: asleep (WFI) until an interrupt comes, as one does when a byte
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
        chipsharp_i32 value = take();
        if (value >= 0)
        {
            return (u8)value;
        }

        armv7m_sleep(&armv7m_woken);
    }
}

// Console.Read: the next char of the console's input, as .NET reads UTF-8: a char of one to three bytes, or the two
// halves of one of four bytes (a surrogate pair), and U+FFFD for each byte that is not part of a well-formed one. On
// the first call, UARTE0 starts receiving at the console's speed (115200 baud on P0.06 and P0.08, unless Uart.Open set
// others). It never ends: a serial line has no end of input.
chipsharp_i32 ChipSharp_Runtime_ConsoleRead(void)
{
    if (!receiving)
    {
        if (!started)
        {
            start(TX_DEFAULT, RX_DEFAULT, BAUD_DEFAULT);
        }

        start_receiving();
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
// far, a byte in the buffer), else 0; never waits. UARTE0 starts receiving on the first call, as on Console.Read's.
chipsharp_i32 ChipSharp_Runtime_ConsoleKeyAvailable(void)
{
    if (!receiving)
    {
        if (!started)
        {
            start(TX_DEFAULT, RX_DEFAULT, BAUD_DEFAULT);
        }

        start_receiving();
    }

    return console_low_surrogate != 0 || console_next != 0 || head != tail;
}
#endif

// ---- Uart's line control: frame formats, WaitSent and Sending, breaks, the driver-enable pin ------------------------
//
// Only the build of a program that uses one has this part (the build has chipsharp_uart_line.h, ChipSharp.Abstractions'
// UartLineRuntime): every other program is compiled without it, to the byte. The header says too whether the program
// calls Uart.BreakReceived (CHIPSHARP_UART_BREAKS: the receive interrupt above takes breaks apart from bytes) and
// Uart.DriverEnable (CHIPSHARP_UART_DRIVER_ENABLE: UartWriteByte switches the pin on, TIMER2 off). The nRF52840 PS v1.8:
// UARTE (CONFIG, ERRORSRC, ENABLE, PSEL), TIMER.
//
//   ChipSharp_Runtime_UartFormat        CONFIG's PARITY (Included, 7: an even parity bit) and STOP (Two). The UARTE has
//                                       8 data bits only and no odd parity (CONFIG has no PARITYTYPE on the nRF52840:
//                                       nrfx v3.4.0 mdk/nrf52840_bitfields.h lines 15794-15807), so "uart.formats" is
//                                       8N1, 8N2, 8E1 and 8E2, and the runtime stops a program that asks for another.
//                                       Written once what was being sent has gone (nrf_uarte_finish)
//   ChipSharp_Runtime_UartWaitSent      the UARTE says when EasyDMA has read the last byte (ENDTX: send waits for it),
//   ChipSharp_Runtime_UartSending       not when it has left the pin: as nrf_uarte_finish, it has gone two characters'
//                                       time after ENDTX (the bytes the transmitter still holds then); Sending is 1
//                                       until that time has passed, WaitSent waits for it; then the pin low
//   ChipSharp_Runtime_UartSendBreak     once that time has passed, the receiver stopped (STOPRX, RXTO) and the UARTE off
//                                       (ENABLE 0: PSEL's pins are the GPIO's again, start's TX an output), TX low for
//                                       the break's time (the base's microseconds, polled), high, the UARTE on and
//                                       receiving again (the bytes in its buffer kept), then the mark's time. A byte
//                                       that comes while it is off is lost
//   ChipSharp_Runtime_UartBreakReceived ERRORSRC's BREAK on the ERROR event: the receive interrupt above drops the 0 that
//                                       came with it and keeps the break's place
//   ChipSharp_Runtime_UartDriverEnable  the pin an output, low; each byte sends it high, and its ENDTX starts TIMER2 (IRQ
//                                       10: 1 MHz, CC[0] two characters' time, SHORTS' COMPARE0_STOP), again for each
//                                       byte; its COMPARE0 interrupt takes the pin low. The UARTE has no driver-enable
//                                       output and no transmit-complete event. TIMER1 is the runtime's clock; TIMER2 is
//                                       no one else's (nor the SoftDevice's, which has TIMER0)

#if defined(NRF_UART_LINE)

// Two characters' time at the port's speed and format, in microseconds (rounded up), from ENDTX to the pin idle.
static u32 line_after_endtx(void)
{
    return (2u * line_bits * 1000000u + baud_now - 1u) / baud_now;
}

// 1 while bytes may still be leaving the pin: two characters' time since the last ENDTX has not passed.
static u32 line_sending(void)
{
    return transmitted && armv7m_microseconds() - line_sent_at < line_after_endtx();
}

void ChipSharp_Runtime_UartFormat(chipsharp_i32 port, chipsharp_i32 parity, chipsharp_i32 data_bits,
    chipsharp_i32 stop_bits)
{
    check_open(port);
    if (data_bits != 8)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: Serial port {0} cannot send {1} data bits: the "
            "nRF52840's UARTE sends 8. (Parameter 'dataBits')", port, data_bits, 0, 0);
    }

    if (parity != CHIPSHARP_UART_PARITY_NONE && parity != CHIPSHARP_UART_PARITY_EVEN)
    {
        chipsharp_hardware_failure("System.ArgumentException: The nRF52840's UARTE has no parity {0} (UartParity.Odd is "
            "1): it sends an even parity bit or none. (Parameter 'parity')", parity, 0, 0, 0);
    }

    if (stop_bits != 1 && stop_bits != 2)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: {0} is not a UartStopBits: One (1) or Two (2). "
            "(Parameter 'stopBits')", stop_bits, 0, 0, 0);
    }

    nrf_uarte_finish();
    u32 mask = armv7m_mask();
    UARTE0_CONFIG = (parity == CHIPSHARP_UART_PARITY_EVEN ? UARTE0_CONFIG_PARITY_Included : UARTE0_CONFIG_PARITY_Excluded)
        | (stop_bits == 2 ? UARTE0_CONFIG_STOP_Two : UARTE0_CONFIG_STOP_One);
    line_bits = CHIPSHARP_UART_FRAME_BITS(parity, 8, stop_bits);
    armv7m_unmask(mask);
}

chipsharp_i32 ChipSharp_Runtime_UartSending(chipsharp_i32 port)
{
    check_open(port);
    return (chipsharp_i32)line_sending();
}

#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
static chipsharp_i32 driver = -1; // the driver-enable pin; -1 for none

// TIMER2's COMPARE0, two characters' time after the last byte's ENDTX: the pin low (SHORTS stopped the timer).
void chipsharp_isr_irq10(void)
{
    NRF_CLEAR(TIMER2_EVENTS_COMPARE0);
    if (driver >= 0)
    {
        NRF_OUTCLR(driver) = NRF_MASK(driver);
    }
}

// Before a byte: the pin high (the start bit follows it), TIMER2 stopped (it would take the pin low between two bytes).
static void driver_on(void)
{
    if (driver >= 0)
    {
        NRF_TRIGGER(TIMER2_TASKS_STOP);
        NRF_OUTSET(driver) = NRF_MASK(driver);
    }
}

// After a byte's ENDTX: TIMER2 from 0 to two characters' time, its interrupt then.
static void driver_armed(void)
{
    if (driver >= 0)
    {
        u32 mask = armv7m_mask();
        NRF_TRIGGER(TIMER2_TASKS_CLEAR);
        TIMER2_CC0 = line_after_endtx();
        NRF_TRIGGER(TIMER2_TASKS_START);
        armv7m_unmask(mask);
    }
}

// Open: the pin low, an output still, no longer the port's; TIMER2 stopped.
static void driver_forget(void)
{
    u32 mask = armv7m_mask();
    if (driver >= 0)
    {
        NRF_TRIGGER(TIMER2_TASKS_STOP);
        NRF_OUTCLR(driver) = NRF_MASK(driver);
        driver = -1;
    }

    armv7m_unmask(mask);
}

void ChipSharp_Runtime_UartDriverEnable(chipsharp_i32 port, chipsharp_i32 pin)
{
    check_open(port);
    if (!NRF_IS_USABLE(pin) || pin == tx_pin || pin == rx_pin)
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} cannot be serial port 0's driver-enable pin: the "
            "nRF52840 has no such pin to give it (P0.00-P0.31 are 0-31, P1.00-P1.15 32-47), or it is the port's TX or "
            "RX. (Parameter 'pin')", pin, 0, 0, 0);
    }

    driver_forget();
    NRF_OUTCLR(pin) = NRF_MASK(pin);
    nrf_configure(pin, NRF_CNF_OUTPUT);
    // TIMER2: a timer of 32 bits at 16 MHz / 2^4, 1 MHz; COMPARE0 stops it and raises its interrupt
    NRF_TRIGGER(TIMER2_TASKS_STOP);
    TIMER2_MODE = 0;
    TIMER2_BITMODE = 3;
    TIMER2_PRESCALER = 4;
    TIMER2_SHORTS = TIMER2_SHORTS_COMPARE0_STOP_MASK;
    NRF_CLEAR(TIMER2_EVENTS_COMPARE0);
    TIMER2_INTENSET = TIMER2_INTENSET_COMPARE0_MASK;
    armv7m_enable_irq(NRF52840_IRQ_TIMER2);
    driver = pin;
}
#else
// A program that does not call Uart.DriverEnable has none of it (the header says), but the contract's function is there
void ChipSharp_Runtime_UartDriverEnable(chipsharp_i32 port, chipsharp_i32 pin)
{
    (void)pin;
    check_open(port);
}
#endif

void ChipSharp_Runtime_UartWaitSent(chipsharp_i32 port)
{
    check_open(port);
    while (line_sending())
    {
    }

#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    u32 mask = armv7m_mask();
    if (driver >= 0 && !line_sending()) // (a handler may have sent since)
    {
        NRF_TRIGGER(TIMER2_TASKS_STOP);
        NRF_OUTCLR(driver) = NRF_MASK(driver);
    }

    armv7m_unmask(mask);
#endif
}

void ChipSharp_Runtime_UartSendBreak(chipsharp_i32 port, chipsharp_i32 break_time, chipsharp_i32 mark_time)
{
    check_open(port);
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    // the pin high from now on, for the break and the mark, and TIMER2 stopped: the bytes after them start it
    u32 mask = armv7m_mask();
    driver_on();
    armv7m_unmask(mask);
#endif
    while (line_sending())
    {
    }

    if (break_time > 0)
    {
        // the receiver stopped with its interrupt held, the UARTE off: TX is the GPIO's output, high
        armv7m_disable_irq(NRF52840_IRQ_UART0_UARTE0);
        NRF_CLEAR(UARTE0_EVENTS_RXTO);
        NRF_TRIGGER(UARTE0_TASKS_STOPRX);
        u64 from = armv7m_microseconds();
        while (UARTE0_EVENTS_RXTO == 0 && armv7m_microseconds() - from < 10000u)
        {
        }

        UARTE0_ENABLE = 0;
        NRF_OUTCLR(tx_pin) = NRF_MASK(tx_pin);
        nrf_pause((u32)break_time + 1u);
        NRF_OUTSET(tx_pin) = NRF_MASK(tx_pin);
        UARTE0_ENABLE = NRF52840_ENABLE_UARTE;
        // receiving again: a byte the stop left is the buffer's, then the next one started
        u32 masked = armv7m_mask();
        NRF_CLEAR(UARTE0_EVENTS_RXTO);
        if (UARTE0_EVENTS_ENDRX != 0)
        {
            NRF_CLEAR(UARTE0_EVENTS_ENDRX);
            if (UARTE0_RXD_AMOUNT != 0 && (u8)(head - tail) < BUFFER_SIZE)
            {
                bytes[head % BUFFER_SIZE] = received_byte;
                head++;
            }
        }

        NRF_CLEAR(UARTE0_EVENTS_ERROR);
        UARTE0_ERRORSRC = UARTE0_ERRORSRC;
        receive_next();
        armv7m_unmask(masked);
        armv7m_enable_irq(NRF52840_IRQ_UART0_UARTE0);
    }

    if (mark_time > 0)
    {
        nrf_pause((u32)mark_time + 1u);
    }
}

#if defined(CHIPSHARP_UART_BREAKS)
chipsharp_i32 ChipSharp_Runtime_UartBreakReceived(chipsharp_i32 port)
{
    check_open(port);
    u32 mask = armv7m_mask();
    chipsharp_i32 taken = break_waiting && tail == break_at;
    if (taken)
    {
        break_waiting = 0;
    }

    armv7m_unmask(mask);
    return taken;
}
#else
// A program that does not call Uart.BreakReceived has none of it (the header says), but the contract's function is there
chipsharp_i32 ChipSharp_Runtime_UartBreakReceived(chipsharp_i32 port)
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
// UARTE0 (P0.06 TX, P0.08 RX, the SuperMini's TX and RX), which is Uart's port 0 too (above): Open opens it as
// Uart.Open(0, tx, rx, 115200) does on the console's pins, and the bytes go through port 0's functions, so the two are
// one port (a later Uart.Open(0, ...) changes its speed or pins). The bytes that arrive wait in port 0's buffer (64
// bytes, filled by its interrupt); those that come while it is full are lost: a UART has no flow control here. A
// program that calls these owns the port: its build has chipsharp_console_port.h, and this file's
// chipsharp_failure_write writes nothing then.
//
//   ChipSharp_Runtime_ConsolePortOpen       the port at 115200 baud, 8N1, receiving into port 0's buffer
//   ChipSharp_Runtime_ConsolePortWrite      each byte, once the port has room for it
//   ChipSharp_Runtime_ConsolePortRead       what the buffer holds, at most count bytes; never waits
//   ChipSharp_Runtime_ConsolePortAvailable  how many bytes wait there
//   ChipSharp_Runtime_ConsolePortFlush      waits until the transmitter has sent the last byte (nrf_uarte_finish:
//                                           ENDTX, then two bytes' time)
//   ChipSharp_Runtime_ConsolePortConnected  1: a UART cannot tell whether a PC is at the other end
//
// On the USB port (nrf52840-supermini-usb: the build has nrf52840_usb_console.h) it is the CDC serial port's buffers
// (chipsharp_usb_cdc.c's chipsharp_usb_port_...), as on the RP2350-Zero's (rp2350_uart.c): a write waits for room while
// the PC has the port open (DTR or RTS on) and drops its bytes while it is closed; a read takes what has come; the PC's
// packets wait (NAK) while the receive buffer is full, so none is lost; Flush waits until the PC has taken the last
// packet (and the empty one after a full one); Connected is the port open. The 1200-baud touch still reboots the chip
// into its bootloader: a PC that opens the port at 1200 baud and closes it.

#if __has_include("chipsharp_console_port.h")
#if defined(NRF52840_USB_CONSOLE)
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
        ChipSharp_Runtime_UartOpen(0, NRF52840_PIN_P0_06, NRF52840_PIN_P0_08, 115200);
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

void ChipSharp_Runtime_ConsolePortFlush(void)
{
    console_port_ready();
    nrf_uarte_finish();
}

chipsharp_i32 ChipSharp_Runtime_ConsolePortConnected(void)
{
    return 1;
}
#endif
#endif
