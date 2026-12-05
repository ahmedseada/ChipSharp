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
//   ChipSharp_Runtime_UartAvailable    Uart.Available: how many bytes wait in the port's buffer
//   ChipSharp_Runtime_UartWatch, ...   Uart.Watch and Unwatch: the uart event of [Interrupt(Event.Uart)] methods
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

#define PORT_COUNT 1
#define TX_PIN ESP32C3_U0TXD_PIN
#define RX_PIN ESP32C3_U0RXD_PIN

#define BAUD_MIN 100
#define BAUD_MAX 2500000
#define MAX_BAUD_DIVIDER 4095u

// The interrupts: 16 bytes in the FIFO, or 10 bits of quiet with bytes in it
#define RECEIVE_THRESHOLD 16u
#define RECEIVE_TIMEOUT_BITS 10u
#define RECEIVE_INTERRUPTS (UART0_INT_RAW_RXFIFO_FULL_INT_RAW_MASK | UART0_INT_RAW_RXFIFO_TOUT_INT_RAW_MASK \
    | UART0_INT_RAW_RXFIFO_OVF_INT_RAW_MASK)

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
} port0;

// ---- Receiving ---------------------------------------------------------------------------------------------------

// Takes what the FIFO holds into the buffer, and clears the interrupts. Interrupts are off (this is a handler, or called
// with them off).
static void receive(void)
{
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
        UART0_INT_CLR = RECEIVE_INTERRUPTS;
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
    if (port0.head != port0.tail)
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

    UART0_FIFO = (unsigned int)value & 0xffu;
}

chipsharp_i32 ChipSharp_Runtime_UartReadByte(chipsharp_i32 port)
{
    open_port(port);
    return take();
}

chipsharp_i32 ChipSharp_Runtime_UartAvailable(chipsharp_i32 port)
{
    open_port(port);
    return (chipsharp_i32)(port0.head - port0.tail);
}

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
