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
//   ChipSharp_Runtime_UartFormat, ...  Uart.Open's frame formats, WaitSent, Sending, SendBreak, BreakReceived and
//                                      DriverEnable: the end of this file, only in the build of a program that uses one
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

#if __has_include("chipsharp_uart_line.h")
#include "chipsharp_uart_line.h"
#define STM32_UART_LINE 1 // the build's marker of the line control (UartLineRuntime adds it for a program that uses it)
#endif

// Serial port 0: USART1 on PA9 and PA10, or USART3 on PD8 and PD9 on a board whose stm32h743_board.h says so (the
// Nucleo-H743ZI2's virtual COM port, its ST-LINK's: UM2407 7.6.5, Table 10). The two have the same registers and bits
// (RM0433 48.7), so the code names them UART0_..., and the bits' masks are USART1's; their clock, interrupt and pins
// differ. Each is AF7 on its pins (DS12110 Table 10)
#if defined(STM32H743_UART0_USART3)
#define UART0_CR1 USART3_CR1
#define UART0_CR2 USART3_CR2
#define UART0_CR3 USART3_CR3
#define UART0_BRR USART3_BRR
#define UART0_ISR USART3_ISR
#define UART0_ICR USART3_ICR
#define UART0_RDR USART3_RDR
#define UART0_TDR USART3_TDR
#define UART0_PRESC USART3_PRESC
#define UART0_CLOCK RCC_APB1LENR
#define UART0_CLOCK_ON RCC_APB1LENR_USART3EN_MASK
#define UART0_IRQ STM32H743VI_IRQ_USART3
#define UART0_HANDLER chipsharp_isr_irq39
#define TX_PIN STM32H743VI_PIN_PD8
#define RX_PIN STM32H743VI_PIN_PD9
#define TX_PIN_TEXT "pin 56 (PD8)"
#define RX_PIN_TEXT "pin 57 (PD9)"
#define UART0_CHIP_TEXT "STM32H743ZI"
#define UART0_TEXT "USART3"
#define UART0_PINS_TEXT "PD8 and PD9"
#else
#define UART0_CR1 USART1_CR1
#define UART0_CR2 USART1_CR2
#define UART0_CR3 USART1_CR3
#define UART0_BRR USART1_BRR
#define UART0_ISR USART1_ISR
#define UART0_ICR USART1_ICR
#define UART0_RDR USART1_RDR
#define UART0_TDR USART1_TDR
#define UART0_PRESC USART1_PRESC
#define UART0_CLOCK RCC_APB2ENR
#define UART0_CLOCK_ON RCC_APB2ENR_USART1EN_MASK
#define UART0_IRQ STM32H743VI_IRQ_USART1
#define UART0_HANDLER chipsharp_isr_irq37
#define TX_PIN STM32H743VI_PIN_PA9
#define RX_PIN STM32H743VI_PIN_PA10
#define TX_PIN_TEXT "pin 9 (PA9)"
#define RX_PIN_TEXT "pin 10 (PA10)"
#define UART0_CHIP_TEXT "STM32H743VI"
#define UART0_TEXT "USART1"
#define UART0_PINS_TEXT "PA9 and PA10"
#endif
#define AF_USART1 7u // PA9's USART1_TX and PA10's USART1_RX, PD8's USART3_TX and PD9's USART3_RX (DS12110 Table 10)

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

#if defined(STM32_UART_LINE)
// The bits of a received byte that are data: all 8, or 7 in a 7-bit frame (RDR's MSB holds the parity bit when PCE is
// set, RM0433 48.5)
static u8 data_bits_mask = 0xffu;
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
static void driver_off(void);
static void driver_forget(void);
#endif

volatile u8 stm32_usart_started;

// USART1's interrupt reaches the receiving through this, which its start puts in
static void (*volatile receive_hook)(void);

// ---- Starting and sending ------------------------------------------------------------------------------------------

// True once the port receives (Uart.Open or Console.Read).
static u32 receiving(void)
{
    return STM32_USART_STARTED() && (UART0_CR1 & USART1_CR1_RE_MASK) != 0;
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
        while ((UART0_ISR & USART1_ISR_TC_MASK) == 0)
        {
        }
    }
    else
    {
        u32 mask = armv7m_mask();
        UART0_CLOCK |= UART0_CLOCK_ON;
        armv7m_unmask(mask);
        (void)UART0_CLOCK; // read back: the clock is on before the port's registers are written
    }

    stm32_usart_started = 1;

    u32 control = USART1_CR1_TE_MASK | (receive != 0 ? USART1_CR1_RE_MASK | USART1_CR1_RXNEIE_MASK : 0u);
    UART0_CR1 = 0;
    UART0_CR2 = 0;
    UART0_CR3 = 0; // EIE 0, OVRDIS 0: an overrun sets ORE, which the interrupt clears
    UART0_PRESC = 0;
    UART0_BRR = brr;
    UART0_CR1 = control;
    UART0_CR1 = control | USART1_CR1_UE_MASK;

    stm32_alternate(TX_PIN, AF_USART1, 0, STM32_SPEED_LOW, STM32_PULL_NONE);
    if (receive != 0)
    {
        stm32_alternate(RX_PIN, AF_USART1, 0, STM32_SPEED_LOW, STM32_PULL_UP);
        armv7m_enable_irq(UART0_IRQ);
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
        while ((UART0_ISR & USART1_ISR_TXE_MASK) == 0)
        {
        }

        UART0_TDR = (u8)text[i];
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
        u32 status = UART0_ISR;
        if ((status & RX_ERRORS) != 0)
        {
            UART0_ICR = RX_ERRORS_CLEAR;
        }

        if ((status & USART1_ISR_RXNE_MASK) == 0)
        {
            break;
        }

#if defined(STM32_UART_LINE)
        u8 value = (u8)UART0_RDR & data_bits_mask;
#if defined(CHIPSHARP_UART_BREAKS)
        // a 0 without its stop bit (FE) is a break, the line low past the frame: it waits where it came, its 0 not kept;
        // one that comes while another waits drops the bytes between the two (the port keeps one)
        if ((status & USART1_ISR_FE_MASK) != 0 && value == 0)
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
#endif
#else
        u8 value = (u8)UART0_RDR;
#endif
        if ((u8)(head - tail) < BUFFER_SIZE)
        {
            bytes[head % BUFFER_SIZE] = value;
            head++;
        }
    }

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

// USART1's interrupt (IRQ 37): to the hook the receiving put in; one that comes without it (it cannot) reads the byte
// and clears the flags, so that it does not come again and again.
void UART0_HANDLER(void)
{
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    // TC with TCIE: the last stop bit has gone (the line control's driver-enable pin, at the end of this file)
    if ((UART0_CR1 & USART1_CR1_TCIE_MASK) != 0 && (UART0_ISR & USART1_ISR_TC_MASK) != 0)
    {
        driver_off();
    }
#endif
    void (*hook)(void) = receive_hook;
    if (hook != 0)
    {
        hook();
    }
    else
    {
        (void)UART0_RDR;
        UART0_ICR = RX_ERRORS_CLEAR;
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
#if defined(STM32_UART_LINE)
    data_bits_mask = 0xffu; // 8N1 again (start), until a frame format
#endif
#if defined(CHIPSHARP_UART_BREAKS)
    break_waiting = 0;
#endif
    armv7m_unmask(mask);
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    driver_forget();
#endif
    start(brr, 1);
}

// ---- Uart ------------------------------------------------------------------------------------------------------------

static void check_port(chipsharp_i32 port)
{
    if (port != 0)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The " UART0_CHIP_TEXT " has one serial port for "
            "Uart, 0 (its " UART0_TEXT ", on " UART0_PINS_TEXT "); there is no port {0}. (Parameter 'port')", port, 0, 0, 0);
    }
}

void ChipSharp_Runtime_UartOpen(chipsharp_i32 port, chipsharp_i32 tx, chipsharp_i32 rx, chipsharp_i32 baud)
{
    check_port(port);
    if (tx != TX_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} cannot be serial port 0's TX: on the " UART0_CHIP_TEXT
            " it is " TX_PIN_TEXT ". (Parameter 'tx')", tx, 0, 0, 0);
    }

    if (rx != RX_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} cannot be serial port 0's RX: on the " UART0_CHIP_TEXT
            " it is " RX_PIN_TEXT ". (Parameter 'rx')", rx, 0, 0, 0);
    }

    if (baud < BAUD_MIN || baud > BAUD_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: Serial port 0 cannot run at {0} baud: the "
            UART0_CHIP_TEXT " runs " UART0_TEXT " from 100 MHz, at 1526 to 6250000 baud. (Parameter 'baud')", baud, 0, 0, 0);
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
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    driver_on();
    send(&byte, 1);
    driver_armed();
#else
    send(&byte, 1);
#endif
}

// The next byte in the buffer, or -1. The runtime's interrupts are masked for the moment it takes, as the program's main
// code and its [Interrupt(Event.Uart)] method may both read.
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

// ---- The uart event --------------------------------------------------------------------------------------------------

// Bytes already waiting run the method at once: USART1's interrupt is made pending, as if a byte had come.
void ChipSharp_Runtime_UartWatch(chipsharp_i32 port)
{
    check_open(port);
    u32 mask = armv7m_mask();
    watched = 1;
    if (head != tail)
    {
        armv7m_pend_irq(UART0_IRQ);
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
        start_receiving(STM32_USART_STARTED() ? UART0_BRR : BRR_115200);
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
        start_receiving(STM32_USART_STARTED() ? UART0_BRR : BRR_115200);
    }

    return console_low_surrogate != 0 || console_next != 0 || head != tail;
}
#endif

// ---- Uart's line control: frame formats, WaitSent and Sending, breaks, the driver-enable pin ------------------------
//
// Only the build of a program that uses one has this part (the build has chipsharp_uart_line.h, ChipSharp.Abstractions'
// UartLineRuntime): every other program is compiled without it, to the byte. The header says too whether the program
// calls Uart.BreakReceived (CHIPSHARP_UART_BREAKS: the receive interrupt above takes breaks apart from bytes) and
// Uart.DriverEnable (CHIPSHARP_UART_DRIVER_ENABLE: UartWriteByte switches a pin the USART does not on, its TC interrupt
// off). RM0433 48 (USART): 48.8 the registers.
//
//   ChipSharp_Runtime_UartFormat        CR1's M1 and M0 (a frame of 7, 8 or 9 bits with the parity bit, which PCE puts
//                                       last: 7N is M 10, 7E/7O and 8N M 00, 8E/8O M 01), PCE and PS, and CR2's STOP
//                                       (00 one, 10 two); M, PCE, PS and STOP "can only be written when the USART is
//                                       disabled (UE=0)", so UE is off for the moment of the writes, once TC says
//                                       nothing is going out, right after Open
//   ChipSharp_Runtime_UartWaitSent      ISR's TC: the last frame's stop bit gone with TDR empty (reset value 1); then
//   ChipSharp_Runtime_UartSending       the driver-enable pin low
//   ChipSharp_Runtime_UartSendBreak     once TC is set, PA9 a general-purpose output (MODER 01) low for the break's time
//                                       (the base's microseconds, polled, so a handler may call it), high, AF7 again,
//                                       then the mark's time
//   ChipSharp_Runtime_UartBreakReceived a 0 received with ISR's FE set (no stop bit) is a break; the receive interrupt
//                                       above keeps its place
//   ChipSharp_Runtime_UartDriverEnable  on PA12, USART1's own DE pin (its AF7, USART1_RTS/USART1_DE: DS12110 Table 10;
//                                       Linux's pinctrl-stm32h743.c has PA12's USART1_RTS at PA9's USART1_TX's AF),
//                                       the USART switches it: CR3's DEM on, DEP 0 (high while sending), CR1's DEAT and
//                                       DEDT 0 (no extra time before the start bit or after the last stop bit), with UE
//                                       off for the write (RM0433 48.5, "RS485 driver enable"); PA12 is the WeAct board's
//                                       USB D+ too, so not with the USB port in use. On any other pin, as the F103's:
//                                       the pin high before each byte, TC's interrupt then on, USART1's interrupt (IRQ
//                                       37) takes it low once TC is set and turns itself off.

#if defined(STM32_UART_LINE)

#define DE_PIN STM32H743VI_PIN_PA12

// The base's microseconds pass, at least microseconds of them (polled: a handler may wait so).
static void line_wait(chipsharp_i32 microseconds)
{
    u64 begun = armv7m_microseconds();
    while (armv7m_microseconds() - begun <= (u64)microseconds)
    {
    }
}

// The bits of CR1 and CR3 that only a USART off takes, written: UE off, the writes, UE on as it was.
static void line_configure(u32 cr1_clear, u32 cr1_set, u32 cr2_clear, u32 cr2_set, u32 cr3_set)
{
    while ((UART0_ISR & USART1_ISR_TC_MASK) == 0)
    {
    }

    u32 mask = armv7m_mask();
    u32 control = UART0_CR1;
    UART0_CR1 = control & ~USART1_CR1_UE_MASK;
    UART0_CR2 = (UART0_CR2 & ~cr2_clear) | cr2_set;
    UART0_CR3 |= cr3_set;
    UART0_CR1 = ((control & ~cr1_clear) | cr1_set) & ~USART1_CR1_UE_MASK;
    UART0_CR1 = (control & ~cr1_clear) | cr1_set;
    armv7m_unmask(mask);
}

void ChipSharp_Runtime_UartFormat(chipsharp_i32 port, chipsharp_i32 parity, chipsharp_i32 data_bits,
    chipsharp_i32 stop_bits)
{
    check_open(port);
    if (data_bits != 7 && data_bits != 8)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: Serial port {0} cannot send {1} data bits: "
            "ChipSharp's serial ports send 7 or 8. (Parameter 'dataBits')", port, data_bits, 0, 0);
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

    u32 with_parity = parity != CHIPSHARP_UART_PARITY_NONE;
    u32 word = data_bits == 7 ? (with_parity ? 0u : USART1_CR1_M1_MASK) : (with_parity ? USART1_CR1_M0_MASK : 0u);
    line_configure(USART1_CR1_M1_MASK | USART1_CR1_M0_MASK | USART1_CR1_PCE_MASK | USART1_CR1_PS_MASK,
        word | (with_parity ? USART1_CR1_PCE_MASK : 0u) | (parity == CHIPSHARP_UART_PARITY_ODD ? USART1_CR1_PS_MASK : 0u),
        USART1_CR2_STOP_MASK, USART1_CR2_STOP(stop_bits == 2 ? 2u : 0u), 0u);
    data_bits_mask = data_bits == 7 ? 0x7fu : 0xffu;
}

chipsharp_i32 ChipSharp_Runtime_UartSending(chipsharp_i32 port)
{
    check_open(port);
    return (UART0_ISR & USART1_ISR_TC_MASK) == 0;
}

#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
static chipsharp_i32 driver = -1; // the driver-enable pin the runtime switches; -1 for none (or PA12, the USART's)

// Before a byte: the pin high (the start bit follows it).
static void driver_on(void)
{
    if (driver >= 0)
    {
        STM32_BSRR(driver) = STM32_MASK(driver);
    }
}

// After a byte has gone into TDR (which cleared TC): TC's interrupt on.
static void driver_armed(void)
{
    if (driver >= 0)
    {
        u32 mask = armv7m_mask();
        UART0_CR1 |= USART1_CR1_TCIE_MASK;
        armv7m_unmask(mask);
    }
}

// USART1's interrupt, TC set with TCIE: the pin low, TCIE off.
static void driver_off(void)
{
    UART0_CR1 &= ~USART1_CR1_TCIE_MASK;
    if (driver >= 0)
    {
        STM32_BSRR(driver) = STM32_MASK(driver) << 16;
    }
}

// Open: the pin low, an output still, no longer the port's (start clears CR3, DEM with it; PA12 back to the port).
static void driver_forget(void)
{
    u32 mask = armv7m_mask();
    if (STM32_USART_STARTED())
    {
        UART0_CR1 &= ~USART1_CR1_TCIE_MASK;
    }

    if (driver >= 0)
    {
        STM32_BSRR(driver) = STM32_MASK(driver) << 16;
        driver = -1;
    }
    else if (STM32_USART_STARTED() && (UART0_CR3 & USART1_CR3_DEM_MASK) != 0)
    {
        STM32_BSRR(DE_PIN) = STM32_MASK(DE_PIN) << 16;
        stm32_mode(DE_PIN, STM32_MODE_OUTPUT);
    }

    armv7m_unmask(mask);
}

void ChipSharp_Runtime_UartDriverEnable(chipsharp_i32 port, chipsharp_i32 pin)
{
    check_open(port);
    if (!STM32_IS_USABLE(pin))
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The STM32H743VI's board has no pin {0} a program "
            "can use. (Parameter 'pin')", pin, 0, 0, 0);
    }

    if (pin == TX_PIN || pin == RX_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: Pin {0} is serial port 0's TX or RX: the driver-enable pin "
            "is another. (Parameter 'pin')", pin, 0, 0, 0);
    }

    driver_forget();
    if (pin == DE_PIN)
    {
        // the USART's own DE: low while idle (DEP 0), so the pin is the USART's at once
        line_configure(USART1_CR1_DEAT4_MASK | USART1_CR1_DEAT3_MASK | USART1_CR1_DEAT2_MASK | USART1_CR1_DEAT1_MASK
            | USART1_CR1_DEAT0_MASK | USART1_CR1_DEDT4_MASK | USART1_CR1_DEDT3_MASK | USART1_CR1_DEDT2_MASK
            | USART1_CR1_DEDT1_MASK | USART1_CR1_DEDT0_MASK, 0u, 0u, 0u, USART1_CR3_DEM_MASK);
        stm32_alternate(DE_PIN, AF_USART1, 0, STM32_SPEED_LOW, STM32_PULL_NONE);
        return;
    }

    u32 mask = armv7m_mask();
    driver = pin;
    STM32_BSRR(pin) = STM32_MASK(pin) << 16;
    armv7m_unmask(mask);
    stm32_mode(pin, STM32_MODE_OUTPUT);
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
    while ((UART0_ISR & USART1_ISR_TC_MASK) == 0)
    {
    }

#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    u32 mask = armv7m_mask();
    if (driver >= 0 && (UART0_ISR & USART1_ISR_TC_MASK) != 0) // (a handler may have sent since)
    {
        driver_off();
    }

    armv7m_unmask(mask);
#endif
}

void ChipSharp_Runtime_UartSendBreak(chipsharp_i32 port, chipsharp_i32 break_time, chipsharp_i32 mark_time)
{
    check_open(port);
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    // a pin the runtime switches high from now on, for the break and the mark, and no interrupt to take it low: the
    // bytes after them arm it (PA12, the USART's own, goes high with the first of them: not for the break)
    u32 mask = armv7m_mask();
    UART0_CR1 &= ~USART1_CR1_TCIE_MASK;
    driver_on();
    armv7m_unmask(mask);
#endif
    while ((UART0_ISR & USART1_ISR_TC_MASK) == 0)
    {
    }

    if (break_time > 0)
    {
        STM32_BSRR(TX_PIN) = STM32_MASK(TX_PIN) << 16;
        stm32_mode(TX_PIN, STM32_MODE_OUTPUT); // PA9 the port's now: low
        line_wait(break_time);
        STM32_BSRR(TX_PIN) = STM32_MASK(TX_PIN);
        stm32_mode(TX_PIN, STM32_MODE_ALTERNATE); // and the USART's again (AF7): high, idle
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
        ChipSharp_Runtime_UartOpen(0, TX_PIN, RX_PIN, 115200);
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
    while ((UART0_ISR & USART1_ISR_TC_MASK) == 0)
    {
    }
}

chipsharp_i32 ChipSharp_Runtime_ConsolePortConnected(void)
{
    return 1;
}
#endif
#endif
