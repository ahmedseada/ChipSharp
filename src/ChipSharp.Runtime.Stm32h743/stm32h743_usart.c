// ChipSharp runtime for the STM32H743VI: its serial port USART1, TX on PA9 (pin 9), RX on PA10 (pin 10), alternate
// function 7 (DS12110 Table 10), as the console (Console.Write and WriteLine, the failure messages, Console.Read),
// ChipSharp.Hardware.Uart's port 0 and the uart event. The WeAct board's USB-C port is the chip's own USB (PA11, PA12),
// not a USB-serial chip: a USB-UART adapter (CP2102, CH340G, PL2303) with its RX on PA9 and its TX on PA10 brings the
// console to a PC.
//
// 8 data bits, no parity, one stop bit (CR1's M1:M0 00 and PCE 0; CR2's STOP 00, the reset value: its encoding NOT
// CONFIRMED in RM0433, the same in every STM32 USART), FIFO mode off (CR1's FIFOEN 0, its reset value: one byte each
// way, as the F103's; Renode's model has no FIFO mode), oversampling by 16 (OVER8 0), at the kernel clock / BRR: the
// kernel clock is rcc_pclk2, 100 MHz (RCC_D2CCIP2R's USART16SEL 000, its reset value; stm32h743_chip.h), PRESC 0, its
// reset value, dividing by 1 (HAL's UARTPrescTable: NOT CONFIRMED), so BRR = 100 MHz / baud, rounded to the nearest
// (ST's HAL UART_SetConfig, UART_DIV_SAMPLING16): 1526 to 6250000 baud (BRR from 65535 down to 16, HAL's UART_BRR_MAX
// and UART_BRR_MIN). 115200 baud is 868 (115207 baud, 0.006% fast); 9600 is 10417 (0.003% slow). RM0433 48 (USART).
//
//   chipsharp_console_write            Console.Write's bytes (chipsharp_console.c makes them), sent before it returns:
//   chipsharp_failure_write            the failures' messages too; USART1 starts at 115200 baud on the first, unless
//                                      Uart.Open set it up, whose speed the console then keeps
//   ChipSharp_Runtime_UartOpen         Uart.Open(0, 9, 10, baud): the port at a speed; it receives from then on
//   ChipSharp_Runtime_UartWriteByte    Uart.Write and WriteByte: one byte, once the port has room
//   ChipSharp_Runtime_UartReadByte     Uart.Read and ReadByte: the next byte received, or -1; never waits
//   ChipSharp_Runtime_UartAvailable    Uart.Available: how many bytes wait in the buffer
//   ChipSharp_Runtime_UartWatch, ...   Uart.Watch and Unwatch: the uart event, the program's [Interrupt(Event.Uart)]
//                                      method's entry chipsharp_isr_irq152 (stm32h743vi.json's "interrupts.uart.irq")
//   ChipSharp_Runtime_ConsoleRead      Console.Read: the next char of USART1's input, UTF-8 decoded as .NET decodes it;
//                                      waits for it, the core asleep (WFI) until an interrupt comes
//   ChipSharp_Runtime_ConsoleKeyAvailable  Console.KeyAvailable: whether Console.Read has input waiting; never waits
//
// Receiving: from Open (or the first Console.Read, which starts receiving at the console's speed), USART1's interrupt
// (IRQ 37: RXNE, or ORE, with RXNEIE) moves each byte into a buffer of BUFFER_SIZE bytes, so that bytes are not lost while
// the program is busy (USART1 itself holds one); when it is full, the bytes that come after are dropped. 64 bytes, 5.6
// ms of input at 115200 baud; a program that sends only links none of it (the interrupt reaches the receiving through a
// hook its start puts in). After the bytes are in, a watched port runs the uart event's method, in the same interrupt.
//
// The port's registers are used only once its clock is on (RCC_APB2ENR.USART1EN, set when it starts and read back, and
// the runtime's flag with it): before, they would read nothing. The program's end waits for TC, the last byte gone
// (chipsharp_before_halt, stm32h743_runtime.c).
//
// On a board whose console is the USB port (weact-h743-usb, "consolePort": "usb": the build has
// stm32h743_usb_console.h, and stm32h743_chip.h defines STM32H743_USB_CONSOLE), USART1 is no console: Console.Write,
// the failures' messages and Console.Read are stm32h743_usb.c's, and USART1 is Uart's port 0, the program's alone.

#include "stm32h743_chip.h"

#define BAUD_MIN 1526
#define BAUD_MAX 6250000

// BRR of a speed: the kernel clock / baud, rounded to the nearest
#define BRR_OF(baud) ((STM32_USART1_KERNEL_HZ + (u32)(baud) / 2u) / (u32)(baud))
#define BRR_115200 BRR_OF(115200) // 868

#define TX_PIN STM32H743VI_PIN_PA9
#define RX_PIN STM32H743VI_PIN_PA10
#define AF_USART1 7u // PA9's USART1_TX and PA10's USART1_RX (DS12110 Table 10)

// The flags of a byte received with an error (parity, noise, framing) or after an overrun, in ISR, and the bits of ICR
// that clear them (a 1 clears one: the same bit numbers)
#define RX_ERRORS (USART1_ISR_PE_MASK | USART1_ISR_NF_MASK | USART1_ISR_FE_MASK | USART1_ISR_ORE_MASK)
#define RX_ERRORS_CLEAR (USART1_ICR_PECF_MASK | USART1_ICR_NCF_MASK | USART1_ICR_FECF_MASK | USART1_ICR_ORECF_MASK)

// Bytes received and not read yet; a power of two that divides 256, as head and tail count in bytes.
#define BUFFER_SIZE 64u

// Bytes received, counted since receiving started: the interrupt adds at head, the program takes at tail, each wrapping
// round the buffer; head - tail are waiting.
static volatile u8 head;
static volatile u8 tail;
static volatile u8 watched;
static u8 bytes[BUFFER_SIZE];

volatile u8 stm32_usart_started;

// USART1's interrupt reaches the receiving through this, which its start puts in
static void (*volatile receive_hook)(void);

// ---- Starting and sending ------------------------------------------------------------------------------------------

// True once the port receives (Uart.Open or Console.Read).
static u32 receiving(void)
{
    return STM32_USART_STARTED() && (USART1_CR1 & USART1_CR1_RE_MASK) != 0;
}

// USART1 at brr, sending on PA9 (push-pull, as USART1's TX must be to leave the chip) and receiving on PA10 (with its
// pull-up, the line's idle level when nothing is wired to it) with its interrupt when receive is set. What it was still
// sending goes out first, at the speed it had. BRR, M, OVER8 and FIFOEN are written while UE is 0 (as ST's HAL does:
// RM0433's wording NOT CONFIRMED), so CR1 is cleared first (which ends what the port was doing), then written with TE,
// RE and RXNEIE, then with UE too, the order of HAL_UART_Init. The pins become USART1's once it runs: TX from a pin that
// drove nothing (analog, its reset) to USART1's idle level, high.
static void start(u32 brr, u32 receive)
{
    if (STM32_USART_STARTED())
    {
        while ((USART1_ISR & USART1_ISR_TC_MASK) == 0)
        {
        }
    }
    else
    {
        u32 mask = armv7m_mask();
        RCC_APB2ENR |= RCC_APB2ENR_USART1EN_MASK;
        armv7m_unmask(mask);
        (void)RCC_APB2ENR; // read back: the clock is on before USART1's registers are written
    }

    stm32_usart_started = 1;

    u32 control = USART1_CR1_TE_MASK | (receive != 0 ? USART1_CR1_RE_MASK | USART1_CR1_RXNEIE_MASK : 0u);
    USART1_CR1 = 0;
    USART1_CR2 = 0;
    USART1_CR3 = 0; // EIE 0, OVRDIS 0: an overrun sets ORE, which the interrupt clears
    USART1_PRESC = 0;
    USART1_BRR = brr;
    USART1_CR1 = control;
    USART1_CR1 = control | USART1_CR1_UE_MASK;

    stm32_alternate(TX_PIN, AF_USART1, 0, STM32_SPEED_LOW, STM32_PULL_NONE);
    if (receive != 0)
    {
        stm32_alternate(RX_PIN, AF_USART1, 0, STM32_SPEED_LOW, STM32_PULL_UP);
        armv7m_enable_irq(STM32H743VI_IRQ_USART1);
    }
}

// count bytes, once the port has room for each (ISR's TXE: TDR empty; the SVD's name for CMSIS's TXE_TXFNF, which is
// TXE while the FIFO mode is off): at 115200 baud from the first unless it was set up.
static void send(const char *text, chipsharp_count count)
{
    if (!STM32_USART_STARTED())
    {
        start(BRR_115200, 0);
    }

    for (chipsharp_count i = 0; i < count; i++)
    {
        while ((USART1_ISR & USART1_ISR_TXE_MASK) == 0)
        {
        }

        USART1_TDR = (u8)text[i];
    }
}

#if !defined(STM32H743_USB_CONSOLE)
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

// ---- Receiving -----------------------------------------------------------------------------------------------------

// The hook: a byte is in (RXNE), or an overrun came (ORE: a byte arrived while RDR still held one, which RDR keeps; the
// new one is lost). Reading RDR clears RXNE; ORE, and a byte's parity, noise and framing flags, are cleared through ICR
// (a 1 clears each), not by the read as on the F103: with RXNEIE, ORE left set would bring the interrupt back at once
// (RM0433's wording NOT CONFIRMED; ST's HAL clears it so). A byte with a framing error is kept as it came, as on the
// Pico. A wait (Console.Read) is woken.
static void received(void)
{
    for (;;)
    {
        u32 status = USART1_ISR;
        if ((status & RX_ERRORS) != 0)
        {
            USART1_ICR = RX_ERRORS_CLEAR;
        }

        if ((status & USART1_ISR_RXNE_MASK) == 0)
        {
            break;
        }

        u8 value = (u8)USART1_RDR;
        if ((u8)(head - tail) < BUFFER_SIZE)
        {
            bytes[head % BUFFER_SIZE] = value;
            head++;
        }
    }

    armv7m_wake();
    if (watched && head != tail)
    {
        UART_EVENT();
    }
}

// USART1's interrupt (IRQ 37): to the hook the receiving put in; one that comes without it (it cannot) reads the byte
// and clears the flags, so that it does not come again and again.
void chipsharp_isr_irq37(void)
{
    void (*hook)(void) = receive_hook;
    if (hook != 0)
    {
        hook();
    }
    else
    {
        (void)USART1_RDR;
        USART1_ICR = RX_ERRORS_CLEAR;
    }
}

// The entry of the program's [Interrupt(Event.Uart)] method; this empty one when it has none.
__attribute__((weak)) void UART_EVENT(void)
{
}

// Receiving at brr, into an empty buffer.
static void start_receiving(u32 brr)
{
    u32 mask = armv7m_mask();
    receive_hook = received;
    head = 0;
    tail = 0;
    armv7m_unmask(mask);
    start(brr, 1);
}

// ---- Uart ------------------------------------------------------------------------------------------------------------

static void check_port(chipsharp_i32 port)
{
    if (port != 0)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The STM32H743VI has one serial port for Uart, 0 "
            "(its USART1, on PA9 and PA10); there is no port {0}. (Parameter 'port')", port, 0, 0, 0);
    }
}

void ChipSharp_Runtime_UartOpen(chipsharp_i32 port, chipsharp_i32 tx, chipsharp_i32 rx, chipsharp_i32 baud)
{
    check_port(port);
    if (tx != TX_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} cannot be serial port 0's TX: on the STM32H743VI it "
            "is pin 9 (PA9). (Parameter 'tx')", tx, 0, 0, 0);
    }

    if (rx != RX_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} cannot be serial port 0's RX: on the STM32H743VI it "
            "is pin 10 (PA10). (Parameter 'rx')", rx, 0, 0, 0);
    }

    if (baud < BAUD_MIN || baud > BAUD_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: Serial port 0 cannot run at {0} baud: the "
            "STM32H743VI runs USART1 from 100 MHz, at 1526 to 6250000 baud. (Parameter 'baud')", baud, 0, 0, 0);
    }

    start_receiving(BRR_OF(baud));
}

static void check_open(chipsharp_i32 port)
{
    check_port(port);
    if (!receiving())
    {
        chipsharp_hardware_failure("System.InvalidOperationException: Serial port {0} is not open: call Uart.Open({0}, "
            "9, 10, baud) first.", port, 0, 0, 0);
    }
}

void ChipSharp_Runtime_UartWriteByte(chipsharp_i32 port, chipsharp_i32 value)
{
    check_open(port);
    char byte = (char)value;
    send(&byte, 1);
}

// The next byte in the buffer, or -1. The runtime's interrupts are masked for the moment it takes, as the program's main
// code and its [Interrupt(Event.Uart)] method may both read.
static chipsharp_i32 take(void)
{
    u32 mask = armv7m_mask();
    chipsharp_i32 value = -1;
    if (head != tail)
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
    return (u8)(head - tail);
}

// ---- The uart event --------------------------------------------------------------------------------------------------

// Bytes already waiting run the method at once: USART1's interrupt is made pending, as if a byte had come.
void ChipSharp_Runtime_UartWatch(chipsharp_i32 port)
{
    check_open(port);
    u32 mask = armv7m_mask();
    watched = 1;
    if (head != tail)
    {
        armv7m_pend_irq(STM32H743VI_IRQ_USART1);
    }

    armv7m_unmask(mask);
}

void ChipSharp_Runtime_UartUnwatch(chipsharp_i32 port)
{
    check_open(port);
    watched = 0;
}

// ---- Console.Read ----------------------------------------------------------------------------------------------------

#if !defined(STM32H743_USB_CONSOLE)

// A byte read too far (not part of the char before it), which the next char starts with: 0x100 | the byte; 0 for none.
static unsigned short console_next;

// The second half (a low surrogate) of a char above U+FFFF, which the next Console.Read returns; 0 for none.
static unsigned short console_low_surrogate;

// The next byte of USART1's input, waiting for it: asleep (WFI) until an interrupt comes, as one does when a byte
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
// halves of one of four bytes (a surrogate pair), and U+FFFD for each byte that is not part of a well-formed one. On the
// first call, USART1 starts receiving on PA10 at the console's speed (115200 baud, unless Uart.Open set another). It
// never ends: a serial line has no end of input.
chipsharp_i32 ChipSharp_Runtime_ConsoleRead(void)
{
    if (!receiving())
    {
        start_receiving(STM32_USART_STARTED() ? USART1_BRR : BRR_115200);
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
// far, a byte in the buffer), else 0; never waits. USART1 starts receiving on the first call, as on Console.Read's.
chipsharp_i32 ChipSharp_Runtime_ConsoleKeyAvailable(void)
{
    if (!receiving())
    {
        start_receiving(STM32_USART_STARTED() ? USART1_BRR : BRR_115200);
    }

    return console_low_surrogate != 0 || console_next != 0 || head != tail;
}
#endif

// ---- The console's port as raw bytes (ChipSharp.Hardware.ConsolePort) -----------------------------------------------
//
// Only the build of a program that uses it has this part (the build has chipsharp_console_port.h,
// ChipSharp.Abstractions' ConsolePortRuntime): every other program is compiled without it, to the byte. The port is
// USART1 (PA9 TX, PA10 RX), which is Uart's port 0 too (above): Open opens it as Uart.Open(0, tx, rx, 115200) does on
// the console's pins, and the bytes go through port 0's functions, so the two are one port (a later Uart.Open(0, ...)
// changes its speed or pins). The bytes that arrive wait in port 0's buffer (64 bytes, filled by its interrupt); those
// that come while it is full are lost: a UART has no flow control here. A program that calls these owns the port: its
// build has chipsharp_console_port.h, and this file's chipsharp_failure_write writes nothing then.
//
//   ChipSharp_Runtime_ConsolePortOpen       the port at 115200 baud, 8N1, receiving into port 0's buffer
//   ChipSharp_Runtime_ConsolePortWrite      each byte, once the port has room for it
//   ChipSharp_Runtime_ConsolePortRead       what the buffer holds, at most count bytes; never waits
//   ChipSharp_Runtime_ConsolePortAvailable  how many bytes wait there
//   ChipSharp_Runtime_ConsolePortFlush      waits until ISR's TC is set: the last byte's stop bit sent
//   ChipSharp_Runtime_ConsolePortConnected  1: a UART cannot tell whether a PC is at the other end
//
// On the USB port (weact-h743-usb, "consolePort": "usb") it is the CDC serial port's buffers (chipsharp_usb_cdc.c's
// chipsharp_usb_port_...): a write waits for room while the PC has the port open (DTR or RTS on) and drops its bytes
// while it is closed; a read takes what has come; the PC's packets wait (NAK) while the receive buffer is full, so none
// is lost; Flush waits until the PC has taken the last packet (and the empty one after a full one); Connected is the
// port open. USART1 stays Uart's port 0, apart from it.

#if __has_include("chipsharp_console_port.h")
#if defined(STM32H743_USB_CONSOLE)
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
        ChipSharp_Runtime_UartOpen(0, STM32H743VI_PIN_PA9, STM32H743VI_PIN_PA10, 115200);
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
    while ((USART1_ISR & USART1_ISR_TC_MASK) == 0)
    {
    }
}

chipsharp_i32 ChipSharp_Runtime_ConsolePortConnected(void)
{
    return 1;
}
#endif
#endif
