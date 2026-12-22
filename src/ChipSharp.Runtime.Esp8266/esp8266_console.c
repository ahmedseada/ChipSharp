// ChipSharp runtime for the Espressif ESP8266: the console and the serial port, both UART0 (GPIO1 TX, GPIO3 RX, their IO
// MUX function 0: U0TXD and U0RXD, pin_mux_register.h), which the D1 Mini's CH340 bridge has on its USB port, at 115200
// baud, 8N1 (esp8266_runtime.c sets the divider for the bus's 52 MHz at start-up).
//
// Freestanding, like esp8266_runtime.c. A terminal on the serial port the CH340 shows, at 115200 baud, reads what the
// program writes and writes what Console.Read returns. (Before the program starts, the ROM writes its own lines at 74880
// baud: targets/chip/esp8266.json.)
//
//   chipsharp_console_write            where Console.Write and Console.WriteLine write (the text, with lines that end with
//                                      "\r\n", comes from chipsharp_console.c): each byte into UART0's 128-byte TX FIFO once
//                                      it has room, sent before the program goes on
//   chipsharp_failure_write            the contract's failure output: the same place, so one terminal shows both
//   ChipSharp_Runtime_ConsoleRead      Console.Read (and ReadLine, which reads with it): the next char of UART0's input,
//                                      UTF-8 decoded as .NET decodes it; sleeps until a byte comes
//   ChipSharp_Runtime_ConsoleKeyAvailable  Console.KeyAvailable: whether Console.Read has input waiting; never waits
//   ChipSharp_Runtime_Uart...          ChipSharp.Hardware.Uart: port 0, UART0, on GPIO1 and GPIO3 alone (UART1 only
//                                      transmits, the ESP8266EX datasheet), at the speed asked; its received bytes are the
//                                      console's: Console.Read and Uart.ReadByte take them from the same buffer
//   ChipSharp_Runtime_UartFormat, ...  Uart.Open's frame formats, WaitSent, Sending, SendBreak, BreakReceived and
//                                      DriverEnable: the end of this file, only in the build of a program that uses one
//
// Receiving. From the first Console.Read or Uart.Open(0, ...) on, UART0's interrupt (CPU interrupt 5, ETS_UART_INUM in
// rom/ets_sys.h) comes on RXFIFO_FULL with a threshold of 1 byte and on RXFIFO_TOUT (the line quiet for two bytes' time
// after one: CONF1's RX_TOUT_THRHD, RX_TOUT_EN), and its handler moves what the 128-byte RX FIFO holds into a buffer of
// 256 bytes (more is dropped: no flow control), clears both, and runs the uart event's entry (chipsharp_isr_irq12, the
// target's "interrupts.uart") when the port is watched.

#include "chipsharp_hardware.h"
#include "esp8266_chip.h"

#if __has_include("chipsharp_uart_line.h")
#include "chipsharp_uart_line.h"
#define ESP8266_UART_LINE 1 // the build's marker of the line control (UartLineRuntime adds it for a program that uses it)
#endif

// CONF1's RX_TOUT_THRHD: 2 (bytes' time of a quiet line)
#define RECEIVE_TIMEOUT 2u

#if defined(CHIPSHARP_UART_BREAKS)
// and BRK_DET (bit 7, a break received), in the build of a program that watches for breaks (the end of this file)
#define RECEIVE_INTERRUPTS (ESP8266_UART_RXFIFO_FULL | ESP8266_UART_RXFIFO_TOUT | (1u << 7))
#else
#define RECEIVE_INTERRUPTS (ESP8266_UART_RXFIFO_FULL | ESP8266_UART_RXFIFO_TOUT)
#endif

// the slowest and the fastest speed: the divider's 20 bits (52000000 / 1048575 is 49.6 baud) and the fastest a divider of
// 13 makes (targets/chip/esp8266.json's "uart.baud")
#define BAUD_MIN 50
#define BAUD_MAX 4000000

#define BUFFER_BYTES 256u

void chipsharp_esp8266_uart_speed(unsigned int divider);

static void uart0_write(const char *bytes, unsigned int count)
{
    for (unsigned int i = 0; i < count; i++)
    {
        while (ESP8266_UART_TX_COUNT(ESP8266_UART0_STATUS) >= ESP8266_UART_FIFO_BYTES - 1u)
        {
        }

        ESP8266_UART0_FIFO = (unsigned char)bytes[i];
    }
}

// Console.Write and Console.WriteLine (chipsharp_console.c) write here: text as the UTF-8 bytes of its literal.
void chipsharp_console_write(const char *bytes, chipsharp_count count)
{
    uart0_write(bytes, count);
}

// The hardware contract's failure output: the console, where the failures' messages go. Nowhere in a program that owns
// the console's port (ChipSharp.Hardware.ConsolePort, the end of this file: its build has chipsharp_console_port.h).
void chipsharp_failure_write(const char *text, chipsharp_count count)
{
#if __has_include("chipsharp_console_port.h")
    (void)text;
    (void)count;
#else
    uart0_write(text, count);
#endif
}

// ---- Receiving ---------------------------------------------------------------------------------------------------

static volatile unsigned char buffer[BUFFER_BYTES];
static volatile unsigned int buffer_head; // where the next byte received goes
static volatile unsigned int buffer_tail; // the next byte to read
static volatile unsigned int receive_woken;
static unsigned int receiving;           // UART0's interrupt is set up and on
unsigned int chipsharp_esp8266_uart_watched;
static unsigned int uart_open;

#if defined(CHIPSHARP_UART_BREAKS)
// While a break waits (break_waiting), where it came in the buffer (an index, as buffer_head): the program takes the bytes
// before it, then the break (UartBreakReceived), then the bytes after it.
static volatile unsigned int break_at;
static volatile unsigned int break_waiting;
#define STOP() (break_waiting ? break_at : buffer_head)
#else
#define STOP() (buffer_head)
#endif

// The uart event's entry: the program's [Interrupt(Event.Uart)] method, or the dispatch's weak chipsharp_unhandled_interrupt
void chipsharp_isr_irq12(void);

// UART0's interrupt (CPU interrupt 5): the RX FIFO into the buffer, the interrupts cleared, the waits woken; then the uart
// event, for a watched port that got bytes.
void chipsharp_isr_irq5(void)
{
    unsigned int got = 0;
#if defined(CHIPSHARP_UART_BREAKS)
    unsigned int head_before = buffer_head;
#endif
    while (ESP8266_UART_RX_COUNT(ESP8266_UART0_STATUS) != 0)
    {
        unsigned char value = (unsigned char)ESP8266_UART0_FIFO;
        unsigned int next = (buffer_head + 1u) % BUFFER_BYTES;
        if (next != buffer_tail)
        {
            buffer[buffer_head] = value;
            buffer_head = next;
            got = 1;
        }
    }

#if defined(CHIPSHARP_UART_BREAKS)
    if ((ESP8266_UART0_INT_ST & (1u << 7)) != 0)
    {
        // a break (BRK_DET): the 0 it left in the FIFO, the last byte taken, dropped; it waits there; one that comes
        // while another waits drops the bytes between the two, as the port keeps one
        unsigned int last = (buffer_head + BUFFER_BYTES - 1u) % BUFFER_BYTES;
        if (buffer_head != head_before && buffer_head != buffer_tail && buffer[last] == 0)
        {
            buffer_head = last;
        }

        if (break_waiting)
        {
            buffer_head = break_at;
        }
        else
        {
            break_at = buffer_head;
            break_waiting = 1;
        }

        got = 1;
    }
#endif
    ESP8266_UART0_INT_CLR = RECEIVE_INTERRUPTS;
    receive_woken = 1;
    if (got && chipsharp_esp8266_uart_watched)
    {
        chipsharp_isr_irq12();
    }
}

// UART0's input on: whatever the ROM left on off and cleared, the thresholds set, RXFIFO_FULL and RXFIFO_TOUT on, and the
// CPU interrupt on (chipsharp_before_halt turns it off).
static void start_receiving(void)
{
    if (!receiving)
    {
        unsigned int ps = esp8266_interrupts_off();
        ESP8266_UART0_INT_ENA = 0;
        ESP8266_UART0_INT_CLR = 0xffffffffu;
        ESP8266_UART0_CONF1 = 1u | (RECEIVE_TIMEOUT << 24) | ESP8266_UART_RX_TOUT_EN;
        ESP8266_UART0_INT_ENA = RECEIVE_INTERRUPTS;
        receiving = 1;
        esp8266_interrupts_back(ps);
    }

    esp8266_cpu_interrupt(ESP8266_CPU_UART, 1);
}

static unsigned int buffered(void)
{
    return (STOP() - buffer_tail + BUFFER_BYTES) % BUFFER_BYTES;
}

// The next byte of the buffer, or -1 when it is empty.
static int take(void)
{
    unsigned int ps = esp8266_interrupts_off();
    int value = -1;
    if (buffer_tail != STOP())
    {
        value = buffer[buffer_tail];
        buffer_tail = (buffer_tail + 1u) % BUFFER_BYTES;
    }

    esp8266_interrupts_back(ps);
    return value;
}

// A byte read too far (not part of the char before it), which the next char starts with; -1 for none.
static int console_next = -1;

// The second half (a low surrogate) of a char above U+FFFF, which the next Console.Read returns; 0 for none.
static unsigned int console_low_surrogate;

// The next byte of UART0's input, asleep until one comes: the wake flag cleared with the buffer looked at, both with the
// interrupts masked, so that a byte that comes after the look wakes the sleep.
static unsigned int console_byte(void)
{
    if (console_next >= 0)
    {
        unsigned int value = (unsigned int)console_next;
        console_next = -1;
        return value;
    }

    start_receiving();
    for (;;)
    {
        unsigned int ps = esp8266_interrupts_off();
        receive_woken = 0;
        esp8266_interrupts_back(ps);
        int value = take();
        if (value >= 0)
        {
            return (unsigned int)value;
        }

        esp8266_sleep(&receive_woken);
    }
}

// Console.Read: the next char of the console's input, as .NET reads UTF-8: a char of one to three bytes, or the two halves
// of one of four bytes (a surrogate pair), and U+FFFD for each byte that is not part of a well-formed one. It never ends: a
// serial line has no end of input.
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
// far, a byte in the buffer, or one the RX FIFO holds that the interrupt has not moved yet: its count, which a caller
// with interrupts masked sees too), else 0; never waits. UART0 starts receiving on the first call, as on Console.Read's.
chipsharp_i32 ChipSharp_Runtime_ConsoleKeyAvailable(void)
{
    start_receiving();
    return console_low_surrogate != 0 || console_next >= 0 || buffer_head != buffer_tail
        || ESP8266_UART_RX_COUNT(ESP8266_UART0_STATUS) != 0;
}

// ---- Uart: port 0 ------------------------------------------------------------------------------------------------

static void check_port(chipsharp_i32 port)
{
    if (port != 0)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The ESP8266 has one serial port that receives, "
            "UART0 (port 0, on GPIO 1 and 3: the D1 Mini's USB bridge); there is no port {0}. (Parameter 'port')",
            port, 0, 0, 0);
    }
}

static void check_open(chipsharp_i32 port)
{
    check_port(port);
    if (!uart_open)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: UART{0} is not open: call Uart.Open({0}, tx, rx, "
            "baud) first.", port, 0, 0, 0);
    }
}

// Uart.Open(0, 1, 3, baud): UART0 on its IO MUX pins (function 0, U0TXD and U0RXD, which Pin on GPIO1 or GPIO3 may have
// taken), at the divider nearest 52 MHz / baud, 8N1, its input on.
void ChipSharp_Runtime_UartOpen(chipsharp_i32 port, chipsharp_i32 tx, chipsharp_i32 rx, chipsharp_i32 baud)
{
    check_port(port);
    if (tx != 1)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} cannot be UART0's TX: on the ESP8266 it is GPIO 1 "
            "(TX on the D1 Mini, its USB bridge). (Parameter 'tx')", tx, 0, 0, 0);
    }

    if (rx != 3)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} cannot be UART0's RX: on the ESP8266 it is GPIO 3 "
            "(RX on the D1 Mini, its USB bridge). (Parameter 'rx')", rx, 0, 0, 0);
    }

    if (baud < BAUD_MIN || baud > BAUD_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: UART{0} cannot run at {1} baud: the ESP8266's UART0 "
            "runs at 50 to 4000000 baud. (Parameter 'baud')", port, baud, 0, 0);
    }

    unsigned int divider = (ESP8266_CPU_HZ + (unsigned int)baud / 2u) / (unsigned int)baud;
    chipsharp_esp8266_uart_speed(divider);
    ESP8266_UART0_CONF0 = ESP8266_UART_8N1;
    ESP8266_IO_MUX(chipsharp_esp8266_iomux(1)) &= ~ESP8266_IO_MUX_FUNCTION_MASK;
    ESP8266_IO_MUX(chipsharp_esp8266_iomux(3)) &= ~ESP8266_IO_MUX_FUNCTION_MASK;
    ESP8266_GPIO_ENABLE_W1TC = (1u << 1) | (1u << 3);
    uart_open = 1;
#if defined(CHIPSHARP_UART_BREAKS)
    break_waiting = 0;
#endif
    start_receiving();
}

void ChipSharp_Runtime_UartWriteByte(chipsharp_i32 port, chipsharp_i32 value)
{
    check_open(port);
    char byte = (char)(value & 0xff);
    uart0_write(&byte, 1);
}

chipsharp_i32 ChipSharp_Runtime_UartReadByte(chipsharp_i32 port)
{
    check_open(port);
    return take();
}

chipsharp_i32 ChipSharp_Runtime_UartAvailable(chipsharp_i32 port)
{
    check_open(port);
    unsigned int ps = esp8266_interrupts_off();
    unsigned int count = buffered();
    esp8266_interrupts_back(ps);
    return (chipsharp_i32)count;
}

void ChipSharp_Runtime_UartWatch(chipsharp_i32 port)
{
    check_open(port);
    chipsharp_esp8266_uart_watched = 1;
}

void ChipSharp_Runtime_UartUnwatch(chipsharp_i32 port)
{
    check_open(port);
    chipsharp_esp8266_uart_watched = 0;
}

void chipsharp_esp8266_uart_receive(void)
{
    start_receiving();
}

// ---- Uart's line control: frame formats, WaitSent and Sending, breaks, the driver-enable pin ------------------------
//
// Only the build of a program that uses one has this part (the build has chipsharp_uart_line.h, ChipSharp.Abstractions'
// UartLineRuntime): every other program is compiled without it, to the byte. The header says too whether the program
// calls Uart.BreakReceived (CHIPSHARP_UART_BREAKS: the interrupt above takes breaks apart from bytes) and
// Uart.DriverEnable, which the ESP8266 has not (below).
// The ESP8266 Technical Reference, UART registers (UART_CONF0, UART_CONF1, UART_INT_*, UART_STATUS), as
// esp8266_chip.h has them.
//
//   ChipSharp_Runtime_UartFormat        CONF0's BIT_NUM (bits 2-3, data bits less 5), PARITY_EN (bit 1) and PARITY (bit 0,
//                                       1 odd), STOP_BIT_NUM (bits 4-5: 1 one, 3 two)
//   ChipSharp_Runtime_UartWaitSent      the TX FIFO empty (STATUS's TXFIFO_CNT), then a character's time (its bits, at the
//   ChipSharp_Runtime_UartSending       divider: a bit's cycles) for the last one in the shift register, as
//                                       esp8266_runtime.c's chipsharp_esp8266_uart_speed waits: the ESP8266's UART says
//                                       nothing of its shift register (no TX_DONE, no transmitter state), so Sending is 1
//                                       until that time has passed since the FIFO was seen empty
//   ChipSharp_Runtime_UartSendBreak     once the port is idle, CONF0's TXD_INV (bit 22): the idle line inverted, low, for
//                                       the break's time (CCOUNT, polled, so a handler may call it), then high again,
//                                       then the mark's time
//   ChipSharp_Runtime_UartBreakReceived INT_RAW's BRK_DET (bit 7), with RECEIVE_INTERRUPTS: the interrupt above drops the
//                                       0 the break left in the FIFO and keeps the break's place
//   ChipSharp_Runtime_UartDriverEnable  refused: see below

#if defined(ESP8266_UART_LINE)

#define CONF0_PARITY (1u << 0)
#define CONF0_PARITY_EN (1u << 1)
#define CONF0_FORMAT ((1u << 0) | (1u << 1) | (3u << 2) | (3u << 4)) // PARITY, PARITY_EN, BIT_NUM, STOP_BIT_NUM
#define CONF0_TXD_INV (1u << 22)

// A character's cycles at the port's divider (a bit's cycles) and format: start, data, parity, stop bits.
static unsigned int line_character(void)
{
    unsigned int conf0 = ESP8266_UART0_CONF0;
    unsigned int bits = 1u + 5u + ((conf0 >> 2) & 3u) + ((conf0 & CONF0_PARITY_EN) != 0) + (((conf0 >> 4) & 3u) == 3u ? 2u : 1u);
    return bits * (ESP8266_UART0_CLKDIV & 0xfffffu);
}

// When the TX FIFO was last seen empty with nothing sent since (CCOUNT), and whether it was.
static uint32_t empty_since;
static unsigned int empty_seen;

// 1 while the port sends: bytes in the TX FIFO, or not yet a character's time since it was seen empty.
static unsigned int line_sending(void)
{
    unsigned int ps = esp8266_interrupts_off();
    unsigned int sending = 1;
    if (ESP8266_UART_TX_COUNT(ESP8266_UART0_STATUS) != 0)
    {
        empty_seen = 0;
    }
    else if (!empty_seen)
    {
        empty_seen = 1;
        empty_since = esp8266_ccount();
    }
    else
    {
        sending = esp8266_ccount() - empty_since < line_character();
    }

    esp8266_interrupts_back(ps);
    return sending;
}

// CCOUNT passes, at least microseconds' worth (polled: a handler may wait so).
static void line_wait(chipsharp_i32 microseconds)
{
    uint32_t start = esp8266_ccount();
    while (esp8266_ccount() - start <= (uint32_t)microseconds * ESP8266_TICKS_PER_MICROSECOND)
    {
    }
}

void ChipSharp_Runtime_UartFormat(chipsharp_i32 port, chipsharp_i32 parity, chipsharp_i32 data_bits,
    chipsharp_i32 stop_bits)
{
    check_open(port);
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

    while (line_sending())
    {
    }

    ESP8266_UART0_CONF0 = (ESP8266_UART0_CONF0 & ~CONF0_FORMAT) | ((unsigned int)(data_bits - 5) << 2)
        | ((stop_bits == 2 ? 3u : 1u) << 4) | (parity != CHIPSHARP_UART_PARITY_NONE ? CONF0_PARITY_EN : 0u)
        | (parity == CHIPSHARP_UART_PARITY_ODD ? CONF0_PARITY : 0u);
}

chipsharp_i32 ChipSharp_Runtime_UartSending(chipsharp_i32 port)
{
    check_open(port);
    return (chipsharp_i32)line_sending();
}

// Uart.DriverEnable: the ESP8266's UART has no transmit-complete interrupt (no TX_DONE, no transmitter state: its TX
// FIFO's empty interrupt comes as the last byte begins), and FRC1, the one spare timer, is the PWM outputs', so nothing
// could take the pin low when the last stop bit has gone. chipsharp check refuses it ("uartDriverEnable": false in
// esp8266.json); a program that calls it anyway stops here.
void ChipSharp_Runtime_UartDriverEnable(chipsharp_i32 port, chipsharp_i32 pin)
{
    check_open(port);
    chipsharp_hardware_failure("System.PlatformNotSupportedException: The ESP8266 cannot switch a driver-enable pin (GPIO "
        "{0}): its UART has no transmit-complete interrupt. Switch it with Pin.Write around Uart.Write and Uart.WaitSent.",
        pin, 0, 0, 0);
}

void ChipSharp_Runtime_UartWaitSent(chipsharp_i32 port)
{
    check_open(port);
    while (line_sending())
    {
    }

}

void ChipSharp_Runtime_UartSendBreak(chipsharp_i32 port, chipsharp_i32 break_time, chipsharp_i32 mark_time)
{
    check_open(port);
    while (line_sending())
    {
    }

    if (break_time > 0)
    {
        ESP8266_UART0_CONF0 |= CONF0_TXD_INV; // the idle line, inverted: low
        line_wait(break_time);
        ESP8266_UART0_CONF0 &= ~CONF0_TXD_INV;
    }

    if (mark_time > 0)
    {
        line_wait(mark_time);
    }
}

#if defined(CHIPSHARP_UART_BREAKS)
chipsharp_i32 ChipSharp_Runtime_UartBreakReceived(chipsharp_i32 port)
{
    check_open(port);
    unsigned int ps = esp8266_interrupts_off();
    chipsharp_i32 taken = break_waiting && buffer_tail == break_at;
    if (taken)
    {
        break_waiting = 0;
    }

    esp8266_interrupts_back(ps);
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
// UART0 (GPIO1 TX, GPIO3 RX, the D1 Mini's CH340 bridge), which is Uart's port 0 too (above): Open opens it as
// Uart.Open(0, tx, rx, 115200) does on the console's pins, and the bytes go through port 0's functions, so the two are
// one port (a later Uart.Open(0, ...) changes its speed or pins). The bytes that arrive wait in port 0's buffer (256
// bytes, filled by its interrupt); those that come while it is full are lost: a UART has no flow control here. A
// program that calls these owns the port: its build has chipsharp_console_port.h, and this file's
// chipsharp_failure_write writes nothing then.
//
//   ChipSharp_Runtime_ConsolePortOpen       the port at 115200 baud, 8N1, receiving into port 0's buffer
//   ChipSharp_Runtime_ConsolePortWrite      each byte, once the port has room for it
//   ChipSharp_Runtime_ConsolePortRead       what the buffer holds, at most count bytes; never waits
//   ChipSharp_Runtime_ConsolePortAvailable  how many bytes wait there
//   ChipSharp_Runtime_ConsolePortFlush      waits until the TX FIFO is empty and a character's time more
//                                           (esp8266_runtime.c's chipsharp_esp8266_uart_speed, the speed kept)
//   ChipSharp_Runtime_ConsolePortConnected  1: a UART cannot tell whether a PC is at the other end
//
// Not the runtime's, and not silenced: the ROM's boot messages, at 74880 baud on UART0 at every reset (the D1 Mini's
// CH340 passes them on).

#if __has_include("chipsharp_console_port.h")
static unsigned char console_port_opened;

static void console_port_ready(void)
{
    if (!console_port_opened)
    {
        console_port_opened = 1;
        ChipSharp_Runtime_UartOpen(0, 1, 3, 115200);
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
    chipsharp_esp8266_uart_speed(ESP8266_UART0_CLKDIV & 0xfffffu);
}

chipsharp_i32 ChipSharp_Runtime_ConsolePortConnected(void)
{
    return 1;
}
#endif
