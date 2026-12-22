// ChipSharp runtime for the Espressif ESP32: the console, on UART0 (GPIO1 TX, GPIO3 RX, their IO_MUX function 0: U0TXD
// and U0RXD), which the DevKitC's USB-to-UART bridge (a CP2102 or CH9102) has on its USB port, at 115200 baud, 8N1, as
// the ROM leaves it (esp32_runtime.c's chipsharp_chip_init sets the speed again for the crystal: an ESP-IDF bootloader
// sets it for its 80 MHz).
//
// Freestanding, like esp32_runtime.c. A terminal on the serial port the bridge shows, at 115200 baud, reads what the
// program writes and writes what Console.Read returns.
//
//   chipsharp_console_write            where Console.Write and Console.WriteLine write (the text, with lines that end with
//                                      "\r\n" like .NET's on Windows, comes from chipsharp_console.c): each byte into
//                                      UART0's 128-byte TX FIFO once it has room, sent before the program goes on
//   chipsharp_failure_write            the contract's failure output: the same place, so one terminal shows both (none
//                                      in a program that owns the port with ChipSharp.Hardware.ConsolePort)
//   ChipSharp_Runtime_ConsoleRead      Console.Read (and ReadLine, which reads with it): the next char of UART0's input,
//                                      UTF-8 decoded as .NET decodes it; sleeps until a byte comes (once Uart.Open(0, ...)
//                                      has taken UART0's input, from port 0's buffer: esp32_uart.c)
//   ChipSharp_Runtime_ConsoleKeyAvailable  Console.KeyAvailable: whether Console.Read has input waiting; never waits
//
// Writing. The FIFO is written through its AHB address, 0x60000000, as ESP-IDF's uart_ll_write_txfifo does ("we use AHB
// address"): consecutive writes of one DPORT address may be lost on the first revision (ESP32 errata CPU-3.3: "use the
// equivalent AHB address not the DPORT address" for "FIFO-like addresses"). STATUS's TXFIFO_CNT says how many bytes wait.
//
// Reading. Received bytes wait in UART0's 128-byte RX FIFO, which holds what comes while the program is busy (more is
// lost: no flow control). The FIFO is read through its DPORT address (AHB "cannot ... read FIFO", the errata's CPU-3.3
// note), with the interrupts masked, as are reads of RXFIFO_CNT: a read of these interrupted can halt every later access
// of a peripheral (CPU-3.21: "Disable CPU interrupts before reading these five FIFO registers") and count a byte too few
// (UART-3.17). Console.Read waits for a byte asleep: UART0's interrupt (the source UART0, routed to CPU interrupt 12 the
// first time) on RXFIFO_FULL with a threshold of 1 and on RXFIFO_TOUT (the line quiet for 2 x 8 bit times after a byte:
// the ESP32's RX_TOUT_THRHD counts eight bit times, ESP-IDF's uart_ll_set_rx_tout), which catches a lone byte where FULL
// would wait for a second (the TRM's "more data than" the threshold). The handler turns both off and wakes the wait,
// which reads the FIFO itself.

#include "chipsharp_hardware.h"
#include "esp32_chip.h"

// UART0's FIFO through the AHB (ESP-IDF's UART_FIFO_AHB_REG(0)), for writing
#define UART0_FIFO_AHB (*(volatile uint32_t *)0x60000000u)

#define FIFO_BYTES 128u

#define RECEIVE_INTERRUPTS (UART0_INT_ENA_RXFIFO_FULL_INT_ENA_MASK | UART0_INT_ENA_RXFIFO_TOUT_INT_ENA_MASK)

// RX_TOUT_THRHD: 2, sixteen bit times
#define RECEIVE_TIMEOUT 2u

static unsigned int tx_count(void)
{
    unsigned int ps = esp32_interrupts_off();
    unsigned int count = (UART0_STATUS & UART0_STATUS_TXFIFO_CNT_MASK) >> UART0_STATUS_TXFIFO_CNT_POS;
    esp32_interrupts_back(ps);
    return count;
}

static void uart0_write(const char *bytes, unsigned int count)
{
    for (unsigned int i = 0; i < count; i++)
    {
        while (tx_count() >= FIFO_BYTES)
        {
        }

        UART0_FIFO_AHB = (unsigned char)bytes[i];
    }
}

// Console.Write and Console.WriteLine (chipsharp_console.c) write here: text as the UTF-8 bytes of its literal.
void chipsharp_console_write(const char *bytes, chipsharp_count count)
{
    uart0_write(bytes, count);
}

// The hardware contract's failure output: the console, where esp32_failures.c's messages go; nowhere in a program that
// owns the console's port (ChipSharp.Hardware.ConsolePort, the end of this file: its build has
// chipsharp_console_port.h).
void chipsharp_failure_write(const char *text, chipsharp_count count)
{
#if __has_include("chipsharp_console_port.h")
    (void)text;
    (void)count;
#else
    uart0_write(text, count);
#endif
}

// ---- Console.Read ------------------------------------------------------------------------------------------------

static volatile unsigned int console_woken;
static unsigned int console_receiving; // UART0's interrupt is set up and routed

// UART0's interrupt: bytes came. Its receive interrupts go off (the FIFO keeps the bytes, and FULL would stay on until
// they are read), and the wait for them ends.
void chipsharp_isr_irq12(void)
{
    UART0_INT_ENA &= ~RECEIVE_INTERRUPTS;
    UART0_INT_CLR = RECEIVE_INTERRUPTS;
    console_woken = 1;
}

// A byte read too far (not part of the char before it), which the next char starts with; -1 for none.
static int console_next = -1;

// Set by Uart.Open(0, ...) (esp32_uart.c): UART0's input goes to port 0's buffer from then on, and Console.Read takes
// its bytes from there.
unsigned int (*chipsharp_esp32_console_input)(void);

// The second half (a low surrogate) of a char above U+FFFF, which the next Console.Read returns; 0 for none.
static unsigned int console_low_surrogate;

// The next byte of UART0's input, asleep until one comes. The interrupts' flags are cleared before the FIFO is looked at,
// and turned on after: a byte that comes after the look raises them (FULL at once, TOUT once the line is quiet).
static unsigned int console_byte(void)
{
    if (console_next >= 0)
    {
        unsigned int value = (unsigned int)console_next;
        console_next = -1;
        return value;
    }

    if (chipsharp_esp32_console_input != 0)
    {
        return chipsharp_esp32_console_input();
    }

    if (!console_receiving)
    {
        UART0_INT_ENA = 0; // whatever the ROM left on
        UART0_INT_CLR = 0xffffffffu;
        UART0_CONF1 = (UART0_CONF1 & ~(UART0_CONF1_RXFIFO_FULL_THRHD_MASK | UART0_CONF1_RX_TOUT_THRHD_MASK))
            | UART0_CONF1_RXFIFO_FULL_THRHD(1) | UART0_CONF1_RX_TOUT_THRHD(RECEIVE_TIMEOUT) | UART0_CONF1_RX_TOUT_EN_MASK;
        esp32_route(ESP32_IRQ_UART0, ESP32_CPU_CONSOLE);
        console_receiving = 1;
    }

    esp32_cpu_interrupt(ESP32_CPU_CONSOLE, 1); // chipsharp_before_halt turns it off
    for (;;)
    {
        unsigned int ps = esp32_interrupts_off();
        UART0_INT_CLR = RECEIVE_INTERRUPTS;
        if ((UART0_STATUS & UART0_STATUS_RXFIFO_CNT_MASK) != 0)
        {
            unsigned int value = UART0_FIFO & 0xffu;
            esp32_interrupts_back(ps);
            return value;
        }

        console_woken = 0;
        UART0_INT_ENA |= RECEIVE_INTERRUPTS;
        esp32_interrupts_back(ps);
        esp32_sleep(&console_woken);
    }
}

// Console.Read: the next char of the console's input, as .NET reads UTF-8: a char of one to three bytes, or the two
// halves of one of four bytes (a surrogate pair), and U+FFFD for each byte that is not part of a well-formed one. It
// never ends: a serial line has no end of input.
chipsharp_i32 ChipSharp_Runtime_ConsoleRead(void)
{
    if (console_low_surrogate != 0)
    {
        unsigned int low = console_low_surrogate;
        console_low_surrogate = 0;
        return (chipsharp_i32)low;
    }

    unsigned int first = console_byte();
    unsigned int count;
    unsigned int value;
    unsigned int low = 0x80u; // the range the next byte must be in (the second one's is narrower after some firsts)
    unsigned int high = 0xbfu;
    if (first < 0x80u)
    {
        return (chipsharp_i32)first;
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
        return (chipsharp_i32)(0xd800u | (value >> 10));
    }

    return (chipsharp_i32)value;
}

// Console.KeyAvailable: 1 when Console.Read has input waiting (the second half of a char it began, a byte it read too
// far, a byte in UART0's RX FIFO, which receives from the ROM's start on; once Uart.Open(0, ...) has taken UART0's
// input, a byte in port 0's buffer), else 0; never waits.
chipsharp_i32 ChipSharp_Runtime_ConsoleKeyAvailable(void)
{
    if (console_low_surrogate != 0 || console_next >= 0)
    {
        return 1;
    }

    if (chipsharp_esp32_console_input != 0)
    {
        return ChipSharp_Runtime_UartAvailable(0) != 0;
    }

    return (UART0_STATUS & UART0_STATUS_RXFIFO_CNT_MASK) != 0;
}

// ---- The console's port as raw bytes (ChipSharp.Hardware.ConsolePort) -----------------------------------------------
//
// Only the build of a program that uses it has this part (the build has chipsharp_console_port.h,
// ChipSharp.Abstractions' ConsolePortRuntime): every other program is compiled without it, to the byte. The port is
// UART0 (GPIO1 TX, GPIO3 RX, the DevKitC's USB-to-UART bridge), which is Uart's port 0 too (esp32_uart.c): Open opens
// it as Uart.Open(0, 1, 3, 115200) does, and the bytes go through port 0's functions, so the two are one port (a later
// Uart.Open(0, 1, 3, baud) changes its speed). A program that calls these owns the port: its build has
// chipsharp_console_port.h, and this file's chipsharp_failure_write writes nothing then.
//
//   ChipSharp_Runtime_ConsolePortOpen       UART0 at 115200 baud, 8N1, receiving into port 0's buffer (256 bytes,
//                                           filled by its interrupt; bytes that come while it is full are lost: the
//                                           bridge has no flow control on the DevKitC)
//   ChipSharp_Runtime_ConsolePortWrite      each byte into the TX FIFO once it has room
//   ChipSharp_Runtime_ConsolePortRead       what port 0's buffer holds, at most count bytes; never waits
//   ChipSharp_Runtime_ConsolePortAvailable  how many bytes wait there
//   ChipSharp_Runtime_ConsolePortFlush      waits until the TX FIFO is empty and its last byte's stop bit has gone
//   ChipSharp_Runtime_ConsolePortConnected  1: a UART cannot tell whether a PC is at the other end
//
// Not the runtime's, and not silenced: the ROM's boot messages, which it sends on UART0 at 115200 baud at every reset
// unless GPIO15 (MTDO) is held low as the chip comes out of reset (the datasheet's strapping pins).

#if __has_include("chipsharp_console_port.h")
#define CONSOLE_PORT 0
#define CONSOLE_TX 1
#define CONSOLE_RX 3
#define CONSOLE_BAUD 115200

static unsigned char console_port_opened;

static void console_port_ready(void)
{
    if (!console_port_opened)
    {
        console_port_opened = 1;
        ChipSharp_Runtime_UartOpen(CONSOLE_PORT, CONSOLE_TX, CONSOLE_RX, CONSOLE_BAUD);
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
        ChipSharp_Runtime_UartWriteByte(CONSOLE_PORT, data[i]);
    }
}

chipsharp_i32 ChipSharp_Runtime_ConsolePortRead(chipsharp_u8 *data, chipsharp_i32 count)
{
    console_port_ready();
    chipsharp_i32 moved = 0;
    while (moved < count)
    {
        chipsharp_i32 value = ChipSharp_Runtime_UartReadByte(CONSOLE_PORT);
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
    return ChipSharp_Runtime_UartAvailable(CONSOLE_PORT);
}

// STATUS's TXFIFO_CNT and ST_UTX_OUT (the transmitter's state, 0 when idle) both 0, read with interrupts masked as
// esp32_uart.c reads them (errata UART-3.17)
void ChipSharp_Runtime_ConsolePortFlush(void)
{
    console_port_ready();
    for (;;)
    {
        unsigned int ps = esp32_interrupts_off();
        unsigned int busy = UART0_STATUS & (UART0_STATUS_TXFIFO_CNT_MASK | UART0_STATUS_ST_UTX_OUT_MASK);
        esp32_interrupts_back(ps);
        if (busy == 0)
        {
            return;
        }
    }
}

chipsharp_i32 ChipSharp_Runtime_ConsolePortConnected(void)
{
    return 1;
}
#endif
