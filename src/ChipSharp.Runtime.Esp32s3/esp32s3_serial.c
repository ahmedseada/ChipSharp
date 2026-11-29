// ChipSharp runtime for the Espressif ESP32-S3: the serial ports UART0, UART1 and UART2 (ChipSharp.Hardware.Uart's ports
// 0, 1 and 2), and the uart event.
//
// Freestanding, like the shared layer's files. 8 data bits, no parity, one stop bit; the FIFOs (128 bytes each way). The
// three UARTs are the same controller (the SVD's UART1 and UART2 are UART0's registers at their own bases: 0x60000000,
// 0x60010000, 0x6002e000), so one set of code drives them by base.
//
//   ChipSharp_Runtime_UartOpen         Uart.Open: a port on its pins at a speed; it receives from then on
//   ChipSharp_Runtime_UartWriteByte    Uart.Write and WriteByte: one byte, once the send FIFO has room
//   ChipSharp_Runtime_UartReadByte     Uart.Read and ReadByte: the next byte received, or -1; never waits
//   ChipSharp_Runtime_UartAvailable    Uart.Available: how many bytes wait in the port's buffer
//   ChipSharp_Runtime_UartWatch, ...   Uart.Watch and Unwatch: the uart event of [Interrupt(Event.Uart)] methods
//
// The pins. Port 0 is UART0 on GPIO43 (TX) and GPIO44 (RX), its IO MUX function 0 (U0TXD, U0RXD), the pins the board's
// USB-to-UART bridge is on (the devkit's "UART" port): the console's second port (esp32s3_uart.c), which the program then
// shares with the console, as the Pico's UART0 (the console writes at the program's speed, and reads the port's buffer
// too). Ports 1 and 2 are UART1 and UART2 on any GPIO through the GPIO matrix (the signals U1TXD and U1RXD 15, U2TXD and
// U2RXD 18: ESP-IDF's gpio_sig_map.h): TX driven push-pull, RX with its pull-up on, so that a line nothing drives reads
// idle (the board's "pinFunctions" uart1.tx, ... say which pins a program may use: none of the board's own).
//
// The clocks. Each port runs from the 40 MHz crystal (UART_CLK_CONF's SCLK_SEL 3, XTAL_CLK), so its speed does not depend
// on the CPU's clock or APB, over an integer (SCLK_DIV_NUM + 1, 1 to 256) and the baud divider of 12 bits and a fraction
// of sixteenths, as ESP-IDF's uart_ll_set_baudrate works them out for the S3: the integer the smallest whose baud divider
// fits its 12 bits, the divider rounded down: 100 to 2500000 baud (a baud divider of 16 at the top, the receiver sampling
// 16 times a bit); 115200 is 347 3/16 (115212 baud), 9600 is the crystal over 2 and 2083 5/16 (9600.04). UART1 and UART2
// are clocked and taken through a reset on Open (SYSTEM_PERIP_CLK_EN0's UART1_CLK_EN, PERIP_CLK_EN1's UART2_CLK_EN and the
// RST_EN registers, with the S3's workaround: the core held in reset meanwhile, CLK_CONF's RST_CORE; ESP-IDF's
// uart_ll_enable_bus_clock and uart_ll_reset_register); UART0, the console's, is not reset (ESP-IDF does not reset the
// console's UART either), but what it is still sending goes out at its old speed first.
//
// Receiving: from Open on, the port's interrupt (the sources UART0 27, UART1 28, UART2 29, routed to the core's
// interrupt 12 while nothing watches the port) moves the bytes from the FIFO into the port's buffer of BUFFER_SIZE bytes,
// so bytes are not lost while the program is busy (on 16 bytes in the FIFO, or when the line has been quiet for 10 bits'
// time); when the buffer is full, the bytes that come after are dropped. Port 0's bytes end the console's wait too.
//
// The uart event: while a program watches a port (Uart.Watch), its source is routed to the core's interrupt 5 instead,
// the program's [Interrupt(Event.Uart)] method's, whose clear function (chipsharp_clear_uart_event, the target's
// "interrupts.uart.clear") first does what interrupt 12's handler does for the watched ports, so the method finds the
// bytes in the buffers. Bytes that were already there when Watch was called run it at once: the software interrupt
// FROM_CPU_INTR0 (SYSTEM_CPU_INTR_FROM_CPU_0, source 79), routed to interrupt 5 too, which the clear function ends. Both
// interrupts are level 1, external and level-triggered (esp32s3_chip.h).
//
// A port that does not exist, pins it cannot use, a speed it cannot run at, or a port used before Open stop the program
// (chipsharp_hardware_failure, espressif_failures.c) with a message that says what to do.

#include "chipsharp_hardware.h"
#include "esp32s3_chip.h"
#include "espressif.h"

#define PORT_COUNT 3
#define UART0_TX_PIN 43
#define UART0_RX_PIN 44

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

// Bytes received and not read yet, per port; a power of two.
#define BUFFER_SIZE 256u

// A port's register: the same offset from its base as UART0's from UART0's
#define UART(port, reg) (*(volatile uint32_t *)(__UINTPTR_TYPE__)(base_of(port) + ((reg##_ADDRESS) - UART0_FIFO_ADDRESS)))

// In esp32s3_uart.c: UART0 is set up (the console does not set it up again), and the console's way to port 0's buffer
extern unsigned int chipsharp_s3_uart0_started;
extern chipsharp_i32 (*chipsharp_s3_uart0_take)(void);

struct port
{
    // Bytes received, counted since Open: the interrupt adds at head, the program takes at tail, each wrapping round the
    // buffer; head - tail are waiting.
    volatile unsigned int head;
    volatile unsigned int tail;
    volatile unsigned int watched;
    unsigned int open;
    unsigned char bytes[BUFFER_SIZE];
};

static struct port ports[PORT_COUNT];

static unsigned int base_of(int port)
{
    return port == 0 ? UART0_FIFO_ADDRESS : port == 1 ? UART1_FIFO_ADDRESS : UART2_FIFO_ADDRESS;
}

static unsigned int source_of(int port)
{
    return port == 0 ? ESP32S3_IRQ_UART0 : port == 1 ? ESP32S3_IRQ_UART1 : ESP32S3_IRQ_UART2;
}

// ---- Receiving ---------------------------------------------------------------------------------------------------

// Takes what the port's FIFO holds into its buffer, and clears its interrupts. Interrupts are off (this is a handler, or
// called with them off).
static void receive(int port)
{
    struct port *p = &ports[port];
    for (;;)
    {
        while ((UART(port, UART0_STATUS) & UART0_STATUS_RXFIFO_CNT_MASK) != 0)
        {
            unsigned int value = UART(port, UART0_FIFO) & 0xffu;
            if (p->head - p->tail < BUFFER_SIZE)
            {
                p->bytes[p->head % BUFFER_SIZE] = (unsigned char)value;
                p->head++;
            }
        }

        // a clear while the FIFO still held enough raises the interrupt again at once: clear, then look once more
        UART(port, UART0_INT_CLR) = RECEIVE_INTERRUPTS;
        if ((UART(port, UART0_STATUS) & UART0_STATUS_RXFIFO_CNT_MASK) == 0)
        {
            break;
        }
    }

    if (port == 0)
    {
        esp_wake(&chipsharp_esp_console_woken); // Console.Read takes port 0's bytes too
    }
}

// The core's interrupt 12: a port nothing watches has bytes
static void received(void)
{
    for (int port = 0; port < PORT_COUNT; port++)
    {
        if (ports[port].open && !ports[port].watched)
        {
            receive(port);
        }
    }
}

// The handler of the core's interrupt 12, set by the first Uart.Open: the dispatch names chipsharp_isr_irq12 in every
// program, so the handler itself is only reached through this pointer, and a program that opens no port has none of its
// code nor its buffers (the ESP32 runtime's chipsharp_esp32_uart_handler is the same). Not static, so that the compiler
// keeps the call through it.
void (*chipsharp_s3_uart_handler)(void);

void ESP_HANDLER(S3_LINE_UART_RECEIVE)(void)
{
    chipsharp_s3_uart_handler();
}

// The interrupt entry of [Interrupt(Event.Uart)] calls this before the method (the target's "interrupts.uart.clear").
void chipsharp_clear_uart_event(void)
{
    SYSTEM_CPU_INTR_FROM_CPU_0 = 0;
    for (int port = 0; port < PORT_COUNT; port++)
    {
        if (ports[port].open && ports[port].watched)
        {
            receive(port);
        }
    }
}

// The next byte of port 0's buffer, or -1: Console.Read's, once the program has the port (esp32s3_uart.c).
static chipsharp_i32 take(int port)
{
    struct port *p = &ports[port];
    unsigned int enabled = esp_interrupts_off();
    chipsharp_i32 value = -1;
    if (p->head != p->tail)
    {
        value = p->bytes[p->tail % BUFFER_SIZE];
        p->tail++;
    }

    esp_interrupts_back(enabled);
    return value;
}

static chipsharp_i32 take0(void)
{
    return take(0);
}

// ---- Open --------------------------------------------------------------------------------------------------------

static void check_port(chipsharp_i32 port)
{
    if (port < 0 || port >= PORT_COUNT)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The ESP32-S3 has three UARTs, UART0 to UART2; "
            "there is no UART{0}. (Parameter 'port')", port, 0, 0, 0);
    }
}

static int tx_busy(int port)
{
    return (UART(port, UART0_STATUS) & UART0_STATUS_TXFIFO_CNT_MASK) != 0
        || (UART(port, UART0_FSM_STATUS) & UART0_FSM_STATUS_ST_UTX_OUT_MASK) != 0;
}

// The pad on UART0's own function (IO MUX function 0), its input on (and, for RX, its pull-up, as the reset leaves it).
static void select_uart0(int pin, uint32_t more)
{
    ESP_IO_MUX(pin) = (ESP_IO_MUX(pin) & ~IO_MUX_GPIO0_MCU_SEL_MASK) | IO_MUX_GPIO0_MCU_SEL(0) | IO_MUX_GPIO0_FUN_IE_MASK | more;
}

static void check_pins(chipsharp_i32 port, chipsharp_i32 tx, chipsharp_i32 rx)
{
    if (port == 0)
    {
        if (tx != UART0_TX_PIN)
        {
            chipsharp_hardware_failure("System.ArgumentException: GPIO {0} cannot be UART0's TX: on the ESP32-S3 it is "
                "GPIO 43 (UART1 and UART2 take any pin). (Parameter 'tx')", tx, 0, 0, 0);
        }

        if (rx != UART0_RX_PIN)
        {
            chipsharp_hardware_failure("System.ArgumentException: GPIO {0} cannot be UART0's RX: on the ESP32-S3 it is "
                "GPIO 44 (UART1 and UART2 take any pin). (Parameter 'rx')", rx, 0, 0, 0);
        }

        return;
    }

    if (!esp_is_pin(tx) || !esp_is_pin(rx) || tx == rx)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} and GPIO {1} cannot be UART{2}'s TX and RX: they are "
            "two of GPIO0 to GPIO21 and GPIO26 to GPIO48. (Parameter 'tx')", tx, rx, port, 0);
    }
}

// The port's clock on and its controller through a reset, the core held in reset meanwhile (ESP-IDF's
// uart_ll_reset_register for the S3: "enable core reset before enabling uart module clock to prevent uart output garbage
// value"); UART0, the console's, is left running.
static void reset_port(int port)
{
    if (port == 0)
    {
        return;
    }

    UART(port, UART0_CLK_CONF) |= UART0_CLK_CONF_RST_CORE_MASK;
    if (port == 1)
    {
        s3_peripheral_on(&SYSTEM_PERIP_CLK_EN0, &SYSTEM_PERIP_RST_EN0, SYSTEM_PERIP_CLK_EN0_UART1_CLK_EN_MASK);
    }
    else
    {
        s3_peripheral_on(&SYSTEM_PERIP_CLK_EN1, &SYSTEM_PERIP_RST_EN1, SYSTEM_PERIP_CLK_EN1_UART2_CLK_EN_MASK);
    }

    UART(port, UART0_CLK_CONF) &= ~UART0_CLK_CONF_RST_CORE_MASK;
}

void ChipSharp_Runtime_UartOpen(chipsharp_i32 port, chipsharp_i32 tx, chipsharp_i32 rx, chipsharp_i32 baud)
{
    check_port(port);
    check_pins(port, tx, rx);
    if (baud < BAUD_MIN || baud > BAUD_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: UART{0} cannot run at {1} baud: the ESP32-S3's "
            "UARTs run at 100 to 2500000 baud. (Parameter 'baud')", port, baud, 0, 0);
    }

    // what the port is still sending goes out first, at the old speed; then the port starts afresh
    while (tx_busy(port))
    {
    }

    unsigned int enabled = esp_interrupts_off();
    UART(port, UART0_INT_ENA) = 0;
    esp_interrupts_back(enabled);
    reset_port(port);

    // the speed: the crystal over a whole number, so that the baud divider (in sixteenths) fits its 12 bits
    unsigned int sclk_divider = (S3_XTAL_HZ / (unsigned int)baud + MAX_BAUD_DIVIDER - 1u) / MAX_BAUD_DIVIDER;
    if (sclk_divider < 1u)
    {
        sclk_divider = 1u;
    }

    unsigned int sixteenths = (unsigned int)(((unsigned long long)S3_XTAL_HZ << 4) / ((unsigned long long)baud * sclk_divider));
    UART(port, UART0_CLK_CONF) = UART0_CLK_CONF_SCLK_SEL(3) | UART0_CLK_CONF_SCLK_DIV_NUM(sclk_divider - 1u)
        | UART0_CLK_CONF_SCLK_EN_MASK | UART0_CLK_CONF_TX_SCLK_EN_MASK | UART0_CLK_CONF_RX_SCLK_EN_MASK;
    UART(port, UART0_CLKDIV) = UART0_CLKDIV_CLKDIV(sixteenths >> 4) | UART0_CLKDIV_FRAG(sixteenths & 15u);
    uint32_t conf0 = (UART(port, UART0_CONF0) & ~(UART0_CONF0_PARITY_EN_MASK | UART0_CONF0_BIT_NUM_MASK
            | UART0_CONF0_STOP_BIT_NUM_MASK | UART0_CONF0_LOOPBACK_MASK | UART0_CONF0_TX_FLOW_EN_MASK
            | UART0_CONF0_AUTOBAUD_EN_MASK))
        | UART0_CONF0_BIT_NUM(3) | UART0_CONF0_STOP_BIT_NUM(1);
    UART(port, UART0_CONF0) = conf0 | UART0_CONF0_RXFIFO_RST_MASK | UART0_CONF0_TXFIFO_RST_MASK;
    UART(port, UART0_CONF0) = conf0;
    UART(port, UART0_CONF1) = (UART(port, UART0_CONF1) & ~(UART0_CONF1_RXFIFO_FULL_THRHD_MASK | UART0_CONF1_RX_FLOW_EN_MASK))
        | UART0_CONF1_RXFIFO_FULL_THRHD(RECEIVE_THRESHOLD) | UART0_CONF1_RX_TOUT_EN_MASK;
    UART(port, UART0_MEM_CONF) = (UART(port, UART0_MEM_CONF) & ~UART0_MEM_CONF_RX_TOUT_THRHD_MASK)
        | UART0_MEM_CONF_RX_TOUT_THRHD(RECEIVE_TIMEOUT_BITS);

    if (port == 0)
    {
        select_uart0(tx, 0);
        select_uart0(rx, IO_MUX_GPIO0_FUN_WPU_MASK);
    }
    else
    {
        unsigned int signal = port == 1 ? 15u : 18u; // U1TXD_OUT_IDX and U1RXD_IN_IDX, U2TXD and U2RXD
        esp_pad(tx, 0);
        esp_open_drain(tx, 0);
        ESP_GPIO(GPIO_ENABLE_W1TS, GPIO_ENABLE1_W1TS, tx) = ESP_GPIO_BIT(tx);
        esp_connect_output(tx, signal);
        esp_pad(rx, 1);
        esp_connect_input(rx, signal);
    }

    enabled = esp_interrupts_off();
    struct port *p = &ports[port];
    p->open = 1;
    p->head = 0;
    p->tail = 0;
    if (port == 0)
    {
        chipsharp_s3_uart0_started = 1;
        chipsharp_s3_uart0_take = take0;
    }

    chipsharp_s3_uart_handler = received;
    UART(port, UART0_INT_CLR) = 0xffffffffu;
    UART(port, UART0_INT_ENA) = RECEIVE_INTERRUPTS;
    esp_route(source_of(port), p->watched ? S3_LINE_UART_EVENT : S3_LINE_UART_RECEIVE);
    esp_enable(S3_LINE_UART_RECEIVE);
    esp_interrupts_back(enabled);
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
    while (((UART(port, UART0_STATUS) & UART0_STATUS_TXFIFO_CNT_MASK) >> UART0_STATUS_TXFIFO_CNT_POS) >= TX_FIFO_BYTES - 1u)
    {
    }

    UART(port, UART0_FIFO) = (unsigned int)value & 0xffu;
}

// The next byte in the buffer, or -1. Interrupts are off for the moment it takes, as the program's main code and its
// [Interrupt(Event.Uart)] method may both read.
chipsharp_i32 ChipSharp_Runtime_UartReadByte(chipsharp_i32 port)
{
    open_port(port);
    return take(port);
}

chipsharp_i32 ChipSharp_Runtime_UartAvailable(chipsharp_i32 port)
{
    struct port *p = open_port(port);
    return (chipsharp_i32)(p->head - p->tail);
}

// ---- The uart event ----------------------------------------------------------------------------------------------

void ChipSharp_Runtime_UartWatch(chipsharp_i32 port)
{
    struct port *p = open_port(port);
    unsigned int enabled = esp_interrupts_off();
    p->watched = 1;
    esp_route(source_of(port), S3_LINE_UART_EVENT);
    esp_route(ESP32S3_IRQ_FROM_CPU_INTR0, S3_LINE_UART_EVENT);
    esp_enable(S3_LINE_UART_EVENT);
    if (p->head != p->tail)
    {
        SYSTEM_CPU_INTR_FROM_CPU_0 = 1; // bytes are waiting: the method runs at once
    }

    esp_interrupts_back(enabled);
}

void ChipSharp_Runtime_UartUnwatch(chipsharp_i32 port)
{
    struct port *p = open_port(port);
    unsigned int enabled = esp_interrupts_off();
    p->watched = 0;
    esp_route(source_of(port), S3_LINE_UART_RECEIVE);
    unsigned int any = 0;
    for (int other = 0; other < PORT_COUNT; other++)
    {
        any |= ports[other].watched;
    }

    if (!any)
    {
        esp_route(ESP32S3_IRQ_FROM_CPU_INTR0, S3_LINE_NONE);
        SYSTEM_CPU_INTR_FROM_CPU_0 = 0;
    }

    esp_interrupts_back(enabled);
}
