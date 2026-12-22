// ChipSharp runtime for the Espressif ESP32-C3: the serial port UART0 (ChipSharp.Hardware.Uart), on GPIO21 TX and GPIO20
// RX (the SuperMini's TX and RX pins; it has no USB-to-UART bridge, so the port is the program's), and the uart event.
//
// Freestanding, like esp32c3_runtime.c. 8 data bits, no parity, one stop bit; the FIFOs (128 bytes each way). The
// console is the USB Serial/JTAG controller (espressif_usb_console.c), so a program has both, as on the C6; with the
// target's "consolePort" "uart0" the console is UART0 (esp32c3_console.c), which a program that opens port 0 then shares
// with it, as the S3's UART0: the console writes at the program's speed, and reads the port's buffer too.
//
//   ChipSharp_Runtime_UartOpen         Uart.Open: port 0 on GPIO21 and GPIO20 (the pins of its IO MUX function 0: the only
//                                      ones; the GPIO matrix could put it on others, which this runtime does not), at a
//                                      speed; it receives from then on
//   ChipSharp_Runtime_UartWriteByte    Uart.Write and WriteByte: one byte, once the send FIFO has room
//   ChipSharp_Runtime_UartReadByte     Uart.Read and ReadByte: the next byte received, or -1; never waits
//   ChipSharp_Runtime_UartAvailable    Uart.Available: how many bytes wait
//   ChipSharp_Runtime_UartWatch, ...   Uart.Watch and Unwatch: the uart event of [Interrupt(Event.Uart)] methods
//   ChipSharp_Runtime_UartFormat, ...  Uart.Open's frame formats, WaitSent, Sending, SendBreak, BreakReceived and
//                                      DriverEnable: the end of this file, only in the build of a program that uses one
//
// The speed. The UART's clock is the 40 MHz crystal (UART_CLK_CONF's SCLK_SEL 3, XTAL: ESP-IDF's uart_ll_set_sclk for the
// C3; the S3's register, in the UART, not a PCR's), over an integer (SCLK_DIV_NUM + 1, 1 to 256) and the baud divider of
// 12 bits and a fraction of sixteenths, as ESP-IDF's uart_ll_set_baudrate works them out for the C3: the integer the
// smallest whose baud divider fits its 12 bits, the divider rounded down: 100 to 2500000 baud (a baud divider of 16 at
// the top, the receiver sampling 16 times a bit); 115200 is 347 3/16 (115212 baud). No register needs UART_REG_UPDATE:
// the ID register's UPDATE_CTRL (bit 30) is set from reset, which takes a setting over on its own, and ESP-IDF's
// uart_ll.h for the C3 has no update. UART0 is not reset (the ROM uses it, and ESP-IDF does not reset its console's
// UART either): what it is still sending goes out at its old speed first.
//
// Receiving: from Open on, UART0's interrupt (the source UART0, 21, routed to CPU line 20) moves the bytes from the FIFO
// into the port's buffer of BUFFER_SIZE bytes, so bytes are not lost while the program is busy (on 16 bytes in the FIFO,
// or when the line has been quiet for 10 bits' time); when the buffer is full, the bytes that come after are dropped.
//
// A program that asks (UartReadByte, UartAvailable, UartBreakReceived) does not wait for that interrupt: when the
// buffer is empty, it takes the FIFO's oldest byte itself, one at a time, the interrupts off for each (28 clock cycles,
// 0.7 us, as chipsim counts them; 17 when the FIFO is empty). The FIFO's bytes are all younger than the buffer's, so
// the order is the line's whoever moves them. (The chip's errata have nothing on the UART's FIFO, unlike the classic
// ESP32's.) In the build of a program that watches for breaks, a byte that is alone in the FIFO is taken only once the
// line is high and the receiver idle (STATUS's RXD, FSM_STATUS's ST_URX_OUT 0, its reset value): it could be the 0 of a
// break whose BRK_DET is still to come. Not on a port the program watches: its bytes come with the event, as below,
// left as it was (esp32_uart.c says why). With the console on UART0, Console.Read and ConsolePort take the buffer's
// bytes alone.
//
// The uart event: while a program watches the port (Uart.Watch), the same source is routed to line 19 instead, the
// program's [Interrupt(Event.Uart)] method's, whose clear function (chipsharp_clear_uart_event, the target's
// "interrupts.uart.clear") first does what line 20's handler does, so the method finds the bytes in the buffer. Bytes that
// were already there when Watch was called run it at once: the software interrupt FROM_CPU_INTR0 (SYSTEM's
// CPU_INTR_FROM_CPU_0, source 50), routed to line 19 too, which the clear function ends.
//
// A port that does not exist, pins it cannot use, a speed it cannot run at, or a port used before Open stop the program
// (chipsharp_hardware_failure, espressif_failures.c) with a message that says what to do.

#include "chipsharp_hardware.h"
#include "esp32c3_chip.h"
#include "espressif.h"

#if __has_include("chipsharp_uart_line.h")
#include "chipsharp_uart_line.h"
#define ESP_UART_LINE 1 // the build's marker of the line control (UartLineRuntime adds it for a program that uses it)
#endif

#define PORT_COUNT 1
#define TX_PIN ESP32C3_U0TXD_PIN
#define RX_PIN ESP32C3_U0RXD_PIN

#define BAUD_MIN 100
#define BAUD_MAX 2500000
#define MAX_BAUD_DIVIDER 4095u

// The interrupts: 16 bytes in the FIFO, or 10 bits of quiet with bytes in it
#define RECEIVE_THRESHOLD 16u
#define RECEIVE_TIMEOUT_BITS 10u
#if defined(CHIPSHARP_UART_BREAKS)
// and BRK_DET (a break received), in the build of a program that watches for breaks (the end of this file)
#define RECEIVE_INTERRUPTS (UART0_INT_RAW_RXFIFO_FULL_INT_RAW_MASK | UART0_INT_RAW_RXFIFO_TOUT_INT_RAW_MASK \
    | UART0_INT_RAW_RXFIFO_OVF_INT_RAW_MASK | UART0_INT_RAW_BRK_DET_INT_RAW_MASK)
#else
#define RECEIVE_INTERRUPTS (UART0_INT_RAW_RXFIFO_FULL_INT_RAW_MASK | UART0_INT_RAW_RXFIFO_TOUT_INT_RAW_MASK \
    | UART0_INT_RAW_RXFIFO_OVF_INT_RAW_MASK)
#endif

// The TX FIFO's 128 bytes
#define TX_FIFO_BYTES 128u

// Bytes received and not read yet; a power of two.
#define BUFFER_SIZE 256u

#if ESP_CONSOLE_UART
// In esp32c3_console.c: UART0 is set up (the console does not set it up again), and the console's way to the port's buffer
extern unsigned int chipsharp_c3_uart0_started;
extern chipsharp_i32 (*chipsharp_c3_uart0_take)(void);
#endif

static struct
{
    // Bytes received, counted since Open: the interrupt adds at head, the program takes at tail, each wrapping round the
    // buffer; head - tail are waiting.
    volatile unsigned int head;
    volatile unsigned int tail;
    volatile unsigned int watched;
    unsigned int open;
    unsigned char bytes[BUFFER_SIZE];
#if defined(CHIPSHARP_UART_BREAKS)
    // While a break waits (break_waiting), where it came among the bytes received (a count, as head): the program takes
    // the bytes before it, then the break (UartBreakReceived), then the bytes after it.
    volatile unsigned int break_at;
    volatile unsigned int break_waiting;
#endif
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    unsigned char driver; // the driver-enable pin + 1; 0 for none
#endif
} port0;

#if defined(CHIPSHARP_UART_BREAKS)
static void break_came(unsigned int head_before); // the line control's, at the end of this file
#define TAKEABLE() (port0.head != port0.tail && !(port0.break_waiting && port0.tail == port0.break_at))
#define RECEIVED() (port0.break_waiting ? port0.break_at : port0.head)
#define BREAK_WAITING() (port0.break_waiting)
#else
#define TAKEABLE() (port0.head != port0.tail)
#define RECEIVED() (port0.head)
#define BREAK_WAITING() 0
#endif
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
static void driver_on(void);
static void driver_look(void);
static void driver_forget(void);
#endif

// ---- Receiving ---------------------------------------------------------------------------------------------------

// Takes what the FIFO holds into the buffer, and clears the interrupts. Interrupts are off (this is a handler, or called
// with them off).
static void receive(void)
{
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    driver_look(); // TX_DONE: the driver-enable pin low once the last stop bit has gone
#endif
#if defined(CHIPSHARP_UART_BREAKS)
    unsigned int head_before = port0.head;
#endif
    for (;;)
    {
        while ((UART0_STATUS & UART0_STATUS_RXFIFO_CNT_MASK) != 0)
        {
            unsigned int value = UART0_FIFO & 0xffu;
            if (port0.head - port0.tail < BUFFER_SIZE)
            {
                port0.bytes[port0.head % BUFFER_SIZE] = (unsigned char)value;
                port0.head++;
            }
        }

        // a clear while the FIFO still held enough raises the interrupt again at once: clear, then look once more
#if defined(CHIPSHARP_UART_BREAKS)
        unsigned int brk = UART0_INT_ST & UART0_INT_RAW_BRK_DET_INT_RAW_MASK;
        UART0_INT_CLR = RECEIVE_INTERRUPTS;
        if (brk != 0)
        {
            break_came(head_before); // the break's 0, the FIFO's last byte, dropped
        }
#else
        UART0_INT_CLR = RECEIVE_INTERRUPTS;
#endif
        if ((UART0_STATUS & UART0_STATUS_RXFIFO_CNT_MASK) == 0)
        {
            break;
        }
    }

#if ESP_CONSOLE_UART
    esp_wake(&chipsharp_esp_console_woken); // Console.Read takes the port's bytes too
#endif
}

// Line 20: UART0, while no program watches it
void chipsharp_isr_irq20(void)
{
    receive();
}

// The interrupt entry of [Interrupt(Event.Uart)] calls this before the method (the target's "interrupts.uart.clear").
void chipsharp_clear_uart_event(void)
{
    SYSTEM_CPU_INTR_FROM_CPU_0 = 0;
    receive();
}

// The next byte in the buffer, or -1. Interrupts are off for the moment it takes, as the program's main code and its
// [Interrupt(Event.Uart)] method may both read (and Console.Read, with the console on UART0).
static chipsharp_i32 take(void)
{
    unsigned int enabled = esp_interrupts_off();
    chipsharp_i32 value = -1;
    if (TAKEABLE())
    {
        value = port0.bytes[port0.tail % BUFFER_SIZE];
        port0.tail++;
    }

    esp_interrupts_back(enabled);
    return value;
}

// ---- Open --------------------------------------------------------------------------------------------------------

static void check_port(chipsharp_i32 port)
{
    if (port < 0 || port >= PORT_COUNT)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The ESP32-C3 has one UART for programs, UART0; "
            "there is no UART{0}. (Parameter 'port')", port, 0, 0, 0);
    }
}

static int tx_busy(void)
{
    return (UART0_STATUS & UART0_STATUS_TXFIFO_CNT_MASK) != 0 || (UART0_FSM_STATUS & UART0_FSM_STATUS_ST_UTX_OUT_MASK) != 0;
}

// Connects the pad to UART0's own function (IO MUX function 0 of GPIO21 and GPIO20), with its input on (and, for RX,
// its pull-up, as the reset leaves it).
static void select_uart(chipsharp_i32 pin, uint32_t more)
{
    ESP_IO_MUX(pin) = (ESP_IO_MUX(pin) & ~IO_MUX_GPIO0_MCU_SEL_MASK) | IO_MUX_GPIO0_MCU_SEL(0) | IO_MUX_GPIO0_FUN_IE_MASK | more;
}

void ChipSharp_Runtime_UartOpen(chipsharp_i32 port, chipsharp_i32 tx, chipsharp_i32 rx, chipsharp_i32 baud)
{
    check_port(port);
    if (tx != TX_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} cannot be UART0's TX: on the ESP32-C3 it is GPIO "
            "21. (Parameter 'tx')", tx, 0, 0, 0);
    }

    if (rx != RX_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} cannot be UART0's RX: on the ESP32-C3 it is GPIO "
            "20. (Parameter 'rx')", rx, 0, 0, 0);
    }

    if (baud < BAUD_MIN || baud > BAUD_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: UART{0} cannot run at {1} baud: the ESP32-C3's "
            "UART runs at 100 to 2500000 baud. (Parameter 'baud')", port, baud, 0, 0);
    }

    // the port's clock on (the ROM leaves it on: SYSTEM_PERIP_CLK_EN0's UART_CLK_EN and UART_MEM_CLK_EN); what it is
    // still sending goes out first, at the old speed; then the port starts afresh
    unsigned int enabled = esp_interrupts_off();
    SYSTEM_PERIP_CLK_EN0 |= SYSTEM_PERIP_CLK_EN0_UART_CLK_EN_MASK | SYSTEM_PERIP_CLK_EN0_UART_MEM_CLK_EN_MASK;
    UART0_INT_ENA = 0;
    esp_interrupts_back(enabled);
    while (tx_busy())
    {
    }

    // the speed: the crystal over a whole number, so that the baud divider (in sixteenths) fits its 12 bits
    unsigned int sclk_divider = (C3_XTAL_HZ / (unsigned int)baud + MAX_BAUD_DIVIDER - 1u) / MAX_BAUD_DIVIDER;
    if (sclk_divider < 1u)
    {
        sclk_divider = 1u;
    }

    unsigned int sixteenths = (unsigned int)(((unsigned long long)C3_XTAL_HZ << 4) / ((unsigned long long)baud * sclk_divider));
    UART0_CLK_CONF = UART0_CLK_CONF_SCLK_SEL(3) | UART0_CLK_CONF_SCLK_DIV_NUM(sclk_divider - 1u)
        | UART0_CLK_CONF_SCLK_EN_MASK | UART0_CLK_CONF_TX_SCLK_EN_MASK | UART0_CLK_CONF_RX_SCLK_EN_MASK;
    UART0_CLKDIV = UART0_CLKDIV_CLKDIV(sixteenths >> 4) | UART0_CLKDIV_FRAG(sixteenths & 15u);
    uint32_t conf0 = (UART0_CONF0 & ~(UART0_CONF0_PARITY_EN_MASK | UART0_CONF0_BIT_NUM_MASK | UART0_CONF0_STOP_BIT_NUM_MASK
            | UART0_CONF0_LOOPBACK_MASK | UART0_CONF0_TX_FLOW_EN_MASK | UART0_CONF0_AUTOBAUD_EN_MASK))
        | UART0_CONF0_BIT_NUM(3) | UART0_CONF0_STOP_BIT_NUM(1);
    UART0_CONF0 = conf0 | UART0_CONF0_RXFIFO_RST_MASK | UART0_CONF0_TXFIFO_RST_MASK;
    UART0_CONF0 = conf0;
    UART0_CONF1 = (UART0_CONF1 & ~(UART0_CONF1_RXFIFO_FULL_THRHD_MASK | UART0_CONF1_RX_FLOW_EN_MASK))
        | UART0_CONF1_RXFIFO_FULL_THRHD(RECEIVE_THRESHOLD) | UART0_CONF1_RX_TOUT_EN_MASK;
    UART0_MEM_CONF = (UART0_MEM_CONF & ~UART0_MEM_CONF_RX_TOUT_THRHD_MASK) | UART0_MEM_CONF_RX_TOUT_THRHD(RECEIVE_TIMEOUT_BITS);

    enabled = esp_interrupts_off();
    select_uart(tx, 0);
    select_uart(rx, IO_MUX_GPIO0_FUN_WPU_MASK);
    port0.open = 1;
    port0.head = 0;
    port0.tail = 0;
#if defined(CHIPSHARP_UART_BREAKS)
    port0.break_waiting = 0;
#endif
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    driver_forget(); // 8N1 again (CONF0 above), and no driver-enable pin
#endif
#if ESP_CONSOLE_UART
    chipsharp_c3_uart0_started = 1;
    chipsharp_c3_uart0_take = take;
#endif
    UART0_INT_CLR = 0xffffffffu;
    UART0_INT_ENA = RECEIVE_INTERRUPTS;
    esp_route(ESP32C3_IRQ_UART0, port0.watched ? C3_LINE_UART_EVENT : C3_LINE_UART_RECEIVE);
    esp_enable(C3_LINE_UART_RECEIVE);
    esp_interrupts_back(enabled);
}

static void open_port(chipsharp_i32 port)
{
    check_port(port);
    if (!port0.open)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: UART{0} is not open: call Uart.Open({0}, tx, rx, "
            "baud) first.", port, 0, 0, 0);
    }
}

// ---- Sending and reading -----------------------------------------------------------------------------------------

void ChipSharp_Runtime_UartWriteByte(chipsharp_i32 port, chipsharp_i32 value)
{
    open_port(port);
    while (((UART0_STATUS & UART0_STATUS_TXFIFO_CNT_MASK) >> UART0_STATUS_TXFIFO_CNT_POS) >= TX_FIFO_BYTES - 1u)
    {
    }

#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    driver_on(); // the driver-enable pin high, TX_DONE's interrupt on
#endif
    UART0_FIFO = (unsigned int)value & 0xffu;
}

#if ESP_CONSOLE_UART
// The next byte in the buffer, or -1, and how many wait there: for the console's port (espressif_usb_console.c's
// ConsolePort), which takes UART0's bytes as the interrupt brings them, as Console.Read does.
chipsharp_i32 chipsharp_esp_uart_received(chipsharp_i32 port)
{
    open_port(port);
    return take();
}

chipsharp_i32 chipsharp_esp_uart_waiting(chipsharp_i32 port)
{
    open_port(port);
    return (chipsharp_i32)(RECEIVED() - port0.tail);
}
#endif

// (With the console on UART0, a program that does not receive with Uart has the two above alone.)
#if !(ESP_CONSOLE_UART && __has_include("chipsharp_uart_console.h"))
// The oldest byte of the FIFO into the buffer, before the receive interrupt comes for it; 1 when there was one. Not on a
// port the program watches: its bytes come with the event. Interrupts are off, and the buffer has room.
static unsigned int fetch(void)
{
    if (port0.watched)
    {
        return 0;
    }

    unsigned int status = UART0_STATUS;
#if defined(CHIPSHARP_UART_BREAKS)
    // a break leaves its 0 in the FIFO, and BRK_DET need not come with it: the FIFO's last byte is the program's only once
    // the line rests (or another byte follows), so that no break passes for a byte; one that has come goes the
    // interrupt's way at once
    unsigned int receiver = UART0_FSM_STATUS & UART0_FSM_STATUS_ST_URX_OUT_MASK;
    if ((UART0_INT_RAW & UART0_INT_RAW_BRK_DET_INT_RAW_MASK) != 0)
    {
        receive();
        return 1;
    }

    if ((status & UART0_STATUS_RXFIFO_CNT_MASK) == UART0_STATUS_RXFIFO_CNT(1)
        && (receiver != 0 || (status & UART0_STATUS_RXD_MASK) == 0))
    {
        return 0;
    }
#endif
    if ((status & UART0_STATUS_RXFIFO_CNT_MASK) == 0)
    {
        return 0;
    }

    port0.bytes[port0.head % BUFFER_SIZE] = (unsigned char)UART0_FIFO;
    port0.head++;
    return 1;
}

// When the buffer has nothing for the program (no byte, no break), the FIFO's oldest byte: the buffer's are all older than
// the FIFO's, so the order stays.
static unsigned int look(void)
{
    unsigned int enabled = esp_interrupts_off();
    unsigned int came = port0.head == port0.tail && !BREAK_WAITING() && fetch();
    esp_interrupts_back(enabled);
    return came;
}

// The next byte of the buffer or, when it is empty, of the FIFO; -1 when neither has one.
chipsharp_i32 ChipSharp_Runtime_UartReadByte(chipsharp_i32 port)
{
    open_port(port);
    chipsharp_i32 value = take();
    return value < 0 && look() ? take() : value;
}

// The FIFO's bytes go into the buffer, while it has room; the interrupts are off for one byte at a time.
chipsharp_i32 ChipSharp_Runtime_UartAvailable(chipsharp_i32 port)
{
    open_port(port);
    unsigned int more;
    do
    {
        unsigned int enabled = esp_interrupts_off();
        more = port0.head - port0.tail < BUFFER_SIZE && !BREAK_WAITING() && fetch();
        esp_interrupts_back(enabled);
    }
    while (more);
    return (chipsharp_i32)(RECEIVED() - port0.tail);
}
#endif

// ---- The uart event ----------------------------------------------------------------------------------------------

void ChipSharp_Runtime_UartWatch(chipsharp_i32 port)
{
    open_port(port);
    unsigned int enabled = esp_interrupts_off();
    port0.watched = 1;
    esp_route(ESP32C3_IRQ_UART0, C3_LINE_UART_EVENT);
    esp_route(ESP32C3_IRQ_FROM_CPU_INTR0, C3_LINE_UART_EVENT);
    esp_enable(C3_LINE_UART_EVENT);
    if (port0.head != port0.tail)
    {
        SYSTEM_CPU_INTR_FROM_CPU_0 = 1; // bytes are waiting: the method runs at once
    }

    esp_interrupts_back(enabled);
}

void ChipSharp_Runtime_UartUnwatch(chipsharp_i32 port)
{
    open_port(port);
    unsigned int enabled = esp_interrupts_off();
    port0.watched = 0;
    esp_route(ESP32C3_IRQ_UART0, C3_LINE_UART_RECEIVE);
    esp_route(ESP32C3_IRQ_FROM_CPU_INTR0, 0);
    SYSTEM_CPU_INTR_FROM_CPU_0 = 0;
    esp_interrupts_back(enabled);
}

// ---- Uart's line control: frame formats, WaitSent and Sending, breaks, the driver-enable pin ------------------------
//
// Only the build of a program that uses one has this part (the build has chipsharp_uart_line.h, ChipSharp.Abstractions'
// UartLineRuntime): every other program is compiled without it, to the byte. The header says too whether the program
// calls Uart.BreakReceived (CHIPSHARP_UART_BREAKS: the receive interrupt above takes breaks apart from bytes) and
// Uart.DriverEnable (CHIPSHARP_UART_DRIVER_ENABLE: UartWriteByte switches the pin on, the TX_DONE interrupt off). The
// TRM, chapter 26 (UART): CONF0, INT_*, STATUS, FSM_STATUS; ESP-IDF v6.1.1's uart_ll.h for the chip.
//
//   ChipSharp_Runtime_UartFormat        CONF0's BIT_NUM (data bits less 5), PARITY_EN and PARITY (1 odd), STOP_BIT_NUM
//                                       (1 one, 3 two: the chip's own two stop bits, which ESP-IDF sets as they are,
//                                       uart_ll_set_stop_bits; the classic ESP32's workaround is not needed)
//   ChipSharp_Runtime_UartWaitSent      STATUS's TXFIFO_CNT 0 and FSM_STATUS's ST_UTX_OUT 0, the transmitter idle
//   ChipSharp_Runtime_UartSending       (uart_ll_is_tx_idle); then the driver-enable pin low
//   ChipSharp_Runtime_UartSendBreak     once the port is idle, CONF0's TXD_INV: the idle line inverted, low, for the
//                                       break's time (SYSTIMER's ticks, polled, so a handler may call it), then high
//                                       again, then the mark's time
//   ChipSharp_Runtime_UartBreakReceived INT_RAW's BRK_DET, with RECEIVE_INTERRUPTS: the receive interrupt above drops the
//                                       0 the break left in the FIFO and keeps the break's place
//   ChipSharp_Runtime_UartDriverEnable  the pin an output, low; each byte sends it high and turns TX_DONE's interrupt on;
//                                       the port's interrupt (either line, the receive interrupt's or the uart event's
//                                       clear function: both run receive) takes it low once the transmitter is idle, and
//                                       TX_DONE off, as ESP-IDF's RS485 half-duplex mode does in software (uart.c lines
//                                       1295-1300, 1597-1611: the UART has no driver-enable output of its own)

#if defined(ESP_UART_LINE)

// 1 while the port sends: bytes in the TX FIFO, or the transmitter not idle (its last stop bit not gone).
static unsigned int line_sending(void)
{
    return (UART0_STATUS & UART0_STATUS_TXFIFO_CNT_MASK) != 0 || (UART0_FSM_STATUS & UART0_FSM_STATUS_ST_UTX_OUT_MASK) != 0;
}

// SYSTIMER's ticks pass, at least microseconds' worth (polled: a handler may wait so).
static void line_wait(chipsharp_i32 microseconds)
{
    unsigned long long until = chipsharp_esp_ticks() + (unsigned long long)microseconds * ESP_TICKS_PER_MICROSECOND + 1u;
    while (chipsharp_esp_ticks() < until)
    {
    }
}

void ChipSharp_Runtime_UartFormat(chipsharp_i32 port, chipsharp_i32 parity, chipsharp_i32 data_bits,
    chipsharp_i32 stop_bits)
{
    open_port(port);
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

    UART0_CONF0 = (UART0_CONF0 & ~(UART0_CONF0_PARITY_MASK | UART0_CONF0_PARITY_EN_MASK | UART0_CONF0_BIT_NUM_MASK
            | UART0_CONF0_STOP_BIT_NUM_MASK))
        | UART0_CONF0_BIT_NUM((unsigned int)data_bits - 5u) | UART0_CONF0_STOP_BIT_NUM(stop_bits == 2 ? 3u : 1u)
        | (parity != CHIPSHARP_UART_PARITY_NONE ? UART0_CONF0_PARITY_EN_MASK : 0u)
        | (parity == CHIPSHARP_UART_PARITY_ODD ? UART0_CONF0_PARITY_MASK : 0u);
}

chipsharp_i32 ChipSharp_Runtime_UartSending(chipsharp_i32 port)
{
    open_port(port);
    return (chipsharp_i32)line_sending();
}

#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
// Before a byte: the pin high, TX_DONE's interrupt on (cleared first: an old one would take the pin low at once, as
// ESP-IDF's uart_enable_tx_write_fifo says).
static void driver_on(void)
{
    if (port0.driver == 0)
    {
        return;
    }

    unsigned int enabled = esp_interrupts_off();
    ChipSharp_Runtime_PinWrite(port0.driver - 1, 1);
    UART0_INT_CLR = UART0_INT_RAW_TX_DONE_INT_RAW_MASK;
    UART0_INT_ENA |= UART0_INT_RAW_TX_DONE_INT_RAW_MASK;
    esp_interrupts_back(enabled);
}

// The port's interrupt: TX_DONE with the transmitter idle, the pin low and TX_DONE off; not idle yet (TX_DONE comes a
// moment early at times, as ESP-IDF's handler finds), it stays and comes again.
static void driver_look(void)
{
    if ((UART0_INT_ST & UART0_INT_RAW_TX_DONE_INT_RAW_MASK) == 0 || line_sending())
    {
        return;
    }

    UART0_INT_ENA &= ~UART0_INT_RAW_TX_DONE_INT_RAW_MASK;
    UART0_INT_CLR = UART0_INT_RAW_TX_DONE_INT_RAW_MASK;
    if (port0.driver != 0)
    {
        ChipSharp_Runtime_PinWrite(port0.driver - 1, 0);
    }
}

// Open: the pin low, an output still, no longer the port's.
static void driver_forget(void)
{
    if (port0.driver != 0)
    {
        ChipSharp_Runtime_PinWrite(port0.driver - 1, 0);
    }

    port0.driver = 0;
}

void ChipSharp_Runtime_UartDriverEnable(chipsharp_i32 port, chipsharp_i32 pin)
{
    open_port(port);
    if (!esp_is_pin(pin))
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The ESP32-C3 has no GPIO {0}. (Parameter "
            "'pin')", pin, 0, 0, 0);
    }

    if (pin == TX_PIN || pin == RX_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is UART0's TX or RX: the driver-enable pin is "
            "another. (Parameter 'pin')", pin, 0, 0, 0);
    }

    unsigned int enabled = esp_interrupts_off();
    driver_forget();
    esp_interrupts_back(enabled);
    ChipSharp_Runtime_PinWrite(pin, 0);
    ChipSharp_Runtime_PinOutput(pin);
    port0.driver = (unsigned char)(pin + 1);
}
#else
// A program that does not call Uart.DriverEnable has none of it (the header says), but the contract's function is there
void ChipSharp_Runtime_UartDriverEnable(chipsharp_i32 port, chipsharp_i32 pin)
{
    (void)pin;
    open_port(port);
}
#endif

void ChipSharp_Runtime_UartWaitSent(chipsharp_i32 port)
{
    open_port(port);
    while (line_sending())
    {
    }

#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    unsigned int enabled = esp_interrupts_off();
    if (port0.driver != 0 && !line_sending())
    {
        UART0_INT_ENA &= ~UART0_INT_RAW_TX_DONE_INT_RAW_MASK;
        UART0_INT_CLR = UART0_INT_RAW_TX_DONE_INT_RAW_MASK;
        ChipSharp_Runtime_PinWrite(port0.driver - 1, 0);
    }

    esp_interrupts_back(enabled);
#endif
}

void ChipSharp_Runtime_UartSendBreak(chipsharp_i32 port, chipsharp_i32 break_time, chipsharp_i32 mark_time)
{
    open_port(port);
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    // the pin high from now on, for the break and the mark, and no interrupt to take it low: the bytes after them arm it
    unsigned int enabled = esp_interrupts_off();
    UART0_INT_ENA &= ~UART0_INT_RAW_TX_DONE_INT_RAW_MASK;
    if (port0.driver != 0)
    {
        ChipSharp_Runtime_PinWrite(port0.driver - 1, 1);
    }

    esp_interrupts_back(enabled);
#endif
    while (line_sending())
    {
    }

    if (break_time > 0)
    {
        UART0_CONF0 |= UART0_CONF0_TXD_INV_MASK; // the idle line, inverted: low
        line_wait(break_time);
        UART0_CONF0 &= ~UART0_CONF0_TXD_INV_MASK;
    }

    if (mark_time > 0)
    {
        line_wait(mark_time);
    }
}

#if defined(CHIPSHARP_UART_BREAKS)
// A break has come (BRK_DET), after the bytes this run of the handler took (from head_before): the 0 it left in the FIFO
// is the last of them, dropped; it waits there; one that comes while another waits drops the bytes between the two (head
// back at the first), as the port keeps one. Interrupts are off (the receive handler).
static void break_came(unsigned int head_before)
{
    if (port0.head != head_before && port0.head != port0.tail && port0.bytes[(port0.head - 1u) % BUFFER_SIZE] == 0)
    {
        port0.head--;
    }

    if (port0.break_waiting)
    {
        port0.head = port0.break_at;
    }
    else
    {
        port0.break_at = port0.head;
        port0.break_waiting = 1;
    }
}

chipsharp_i32 ChipSharp_Runtime_UartBreakReceived(chipsharp_i32 port)
{
    open_port(port);
    look(); // (a break not taken in yet, for a program that has the interrupts off or calls from a handler)
    unsigned int enabled = esp_interrupts_off();
    chipsharp_i32 taken = port0.break_waiting && port0.tail == port0.break_at;
    if (taken)
    {
        port0.break_waiting = 0;
    }

    esp_interrupts_back(enabled);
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
#endif
