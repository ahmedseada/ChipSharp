// ChipSharp runtime for the Espressif ESP32: the serial ports UART0, UART1 and UART2 (ChipSharp.Hardware.Uart), 8 data
// bits, no parity, one stop bit, from the APB's 40 MHz.
//
// Freestanding, like esp32_runtime.c. Port n is UARTn (TRM v5, chapter 19; the three are the same controller, at
// 0x3ff40000, 0x3ff50000 and 0x3ff6e000):
//   - UART0 is the console's too (esp32_console.c: the DevKitC's USB-to-UART bridge), on its IO MUX pins GPIO1 (TX, the
//     pad's function 0, U0TXD) and GPIO3 (RX, U0RXD), as the ROM leaves it; Uart.Open(0, 1, 3, baud) sets its speed, and
//     the console sends at that speed from then on, and Console.Read reads the port's buffer.
//   - UART1 and UART2 go through the GPIO matrix (gpio_sig_map.h: U1TXD_OUT_IDX and U1RXD_IN_IDX 17, U2TXD_OUT_IDX and
//     U2RXD_IN_IDX 198), so TX can be any pin that can drive and RX any pin. UART1's own IO MUX pins are GPIO9 (RX) and
//     GPIO10 (TX), the module's flash (soc/esp32 uart_pins.h): never used here; and UART2's, GPIO16 and 17, the PSRAM's
//     on a WROVER module. Safe pins on the DevKitC are arduino-esp32's defaults (its HardwareSerial.h, 3.3: UART1 TX 27,
//     RX 26; UART2 TX 25, RX 4), or any of the board's "pinFunctions.uart1.tx" and ".rx" lists.
//
//   ChipSharp_Runtime_UartOpen         Uart.Open: a port on its pins at a speed (39 to 5000000 baud); it receives from then on
//   ChipSharp_Runtime_UartWriteByte    Uart.Write and WriteByte: one byte, once the send FIFO has room
//   ChipSharp_Runtime_UartReadByte     Uart.Read and ReadByte: the next byte received, or -1; never waits
//   ChipSharp_Runtime_UartAvailable    Uart.Available: how many bytes wait
//   ChipSharp_Runtime_UartWatch, ...   Uart.Watch and Unwatch: the uart event of [Interrupt(Event.Uart)] methods
//   ChipSharp_Runtime_UartFormat, ...  Uart.Open's frame formats, WaitSent, Sending, SendBreak, BreakReceived and
//                                      DriverEnable: the end of this file, only in the build of a program that uses one
//
// The speed: the APB over CLKDIV + CLKDIV_FRAG / 16 (20 bits and 4; CONF0's TICK_REF_ALWAYS_ON 1, the APB rather than
// REF_TICK), as ESP-IDF's uart_ll_set_baudrate works it out: (40000000 << 4) / baud, so 115200 baud is 347 and 3/16 (the
// ROM's), 9600 is 4166 and 11/16, within 0.01% of the speed asked. The slowest speed whose divider fits is 39 baud; the
// fastest the chip runs, 5000000 (soc_caps.h SOC_UART_BITRATE_MAX), a divider of 8.
//
// Receiving: from Open on, the port's interrupt (the sources UART0, UART1, UART2: 34, 35, 36, routed to CPU interrupt 13,
// level 1, the runtime's: esp32_chip.h) moves the bytes from the 128-byte RX FIFO into the port's buffer of BUFFER_SIZE
// bytes, so bytes are not lost while the program is busy: on RXFIFO_FULL (more than 16 bytes in the FIFO: CONF1's
// RXFIFO_FULL_THRHD, "more data than its threshold", TRM 19.5) or RXFIFO_TOUT (the line quiet for RX_TOUT_THRHD times 8 bit
// times once a byte came, 16: "the register counts by UART baud cycle multiplied by 8" with the APB clock, TRM 19.5, and
// ESP-IDF's uart_ll_set_rx_tout), and RXFIFO_OVF. When the buffer is full, the bytes that come after are dropped. The FIFO
// is read through its DPORT address in the handler, where the level-1 interrupts are masked, as are STATUS's counts
// everywhere: a FIFO read that an interrupt cuts short halts the APB peripherals (ESP32 errata CPU-3.21), and a read of
// RXFIFO_CNT that one cuts short counts a byte too few (UART-3.17). The TX FIFO is written through its AHB address
// (CPU-3.3). The RX FIFO is emptied by reading it, not with CONF0's RXFIFO_RST: ESP-IDF's uart_ll_rxfifo_rst, "Hardware
// issue: we can not use `rxfifo_rst` to reset the hw rxfifo"; and UART2 has no FIFO reset, UART1's disturbs UART2's FIFOs
// (TRM 19.3.3), so neither is used.
//
// A program that asks (UartReadByte, UartAvailable, UartBreakReceived) does not wait for that interrupt: when the
// buffer is empty, it takes the FIFO's oldest byte itself, one at a time, the interrupts masked for each, as the errata
// above want (43 clock cycles, 1.1 us at 40 MHz, as chipsim counts them; 28 when the FIFO is empty). The FIFO's bytes
// are all younger than the buffer's, so the order is the line's whoever moves them. In the build of a program that
// watches for breaks, a byte that is alone in the FIFO is taken only once the line is high and the receiver idle
// (STATUS's RXD and ST_URX_OUT, 0 RX_IDLE: TRM 19.5): it could be the 0 of a break whose BRK_DET ("a Break condition
// has been completed", 19.3.5) is still to come. Not on a port the program watches: its bytes come with the event, as
// below, which is left as it was: an RXFIFO_FULL_THRHD of 0 would bring it at every byte, with an interrupt for each,
// and take a break's 0 before BRK_DET. Console.Read, KeyAvailable and ConsolePort take the buffer's bytes alone.
//
// The uart event: the same handler, once the bytes are in the buffer of a port the program watches (Uart.Watch), calls the
// program's [Interrupt(Event.Uart)] method's entry, chipsharp_isr_irq18 (the target's "interrupts.uart": 18 is a CPU
// interrupt nothing raises, as the pin event's 7: its entry is the event's), in the same interrupt, once for every port
// that got bytes. Bytes that were already in the buffer when Watch was called run it at once: Watch raises the interrupt
// matrix's software source FROM_CPU_INTR0 (24, DPORT_CPU_INTR_FROM_CPU_0), routed to CPU interrupt 13 too, which the
// handler clears.
//
// A port that does not exist, pins it cannot use, a speed it cannot run at, or a port used before Open stop the program
// (chipsharp_hardware_failure, esp32_failures.c) with a message that says what to do.

#include "chipsharp_hardware.h"
#include "esp32_chip.h"
#include "esp32_bus.h"

#if __has_include("chipsharp_uart_line.h")
#include "chipsharp_uart_line.h"
#define ESP32_UART_LINE 1 // the build's marker of the line control (UartLineRuntime adds it for a program that uses it)
#endif

#define PORT_COUNT 3
#define BAUD_MIN 39
#define BAUD_MAX 5000000
#define FIFO_BYTES 128u

// UART0's IO MUX pins and function (U0TXD, U0RXD: function 0 of GPIO1 and GPIO3)
#define UART0_TX_PIN 1
#define UART0_RX_PIN 3
#define UART0_IO_MUX_FUNCTION 0u

// A port's registers, from its base (the three ports have UART0's layout)
#define UART_REG(base, offset) (*(volatile uint32_t *)(__UINTPTR_TYPE__)((base) + (offset)))
#define FIFO 0x00u
#define INT_RAW 0x04u
#define INT_ST 0x08u
#define INT_ENA 0x0cu
#define INT_CLR 0x10u
#define CLKDIV 0x14u
#define STATUS 0x1cu
#define CONF0 0x20u
#define CONF1 0x24u

// The interrupts: more than 16 bytes in the FIFO, the line quiet for 2 x 8 bit times, the FIFO overflowed
#define RECEIVE_THRESHOLD 16u
#define RECEIVE_TIMEOUT 2u
#if defined(CHIPSHARP_UART_BREAKS)
// and BRK_DET (a break received), in the build of a program that watches for breaks (the end of this file)
#define RECEIVE_INTERRUPTS (UART0_INT_ENA_RXFIFO_FULL_INT_ENA_MASK | UART0_INT_ENA_RXFIFO_TOUT_INT_ENA_MASK \
    | UART0_INT_ENA_RXFIFO_OVF_INT_ENA_MASK | UART0_INT_ENA_BRK_DET_INT_ENA_MASK)
#else
#define RECEIVE_INTERRUPTS (UART0_INT_ENA_RXFIFO_FULL_INT_ENA_MASK | UART0_INT_ENA_RXFIFO_TOUT_INT_ENA_MASK \
    | UART0_INT_ENA_RXFIFO_OVF_INT_ENA_MASK)
#endif

// CONF0: the APB as the clock, 8 data bits, 1 stop bit (the reset value, 0x0800001c)
#define CONF0_8N1_APB (UART0_CONF0_TICK_REF_ALWAYS_ON_MASK | UART0_CONF0_BIT_NUM(3) | UART0_CONF0_STOP_BIT_NUM(1))

// Bytes received and not read yet, per port; a power of two.
#define BUFFER_SIZE 256u

struct uart
{
    uint32_t base;          // the registers (DPORT addresses)
    uint32_t clock;         // the DPORT_PERIP_CLK_EN (and _RST_EN) bit
    unsigned short signal;  // the GPIO matrix's TX output and RX input signal
    unsigned char source;   // the interrupt matrix's source
};

static const struct uart uarts[PORT_COUNT] =
{
    { UART0_FIFO_ADDRESS, DPORT_PERIP_CLK_EN_UART_CLK_EN_MASK, 14, ESP32_IRQ_UART0 },
    { UART1_FIFO_ADDRESS, DPORT_PERIP_CLK_EN_UART1_CLK_EN_MASK, 17, ESP32_IRQ_UART1 },
    { UART2_FIFO_ADDRESS, DPORT_PERIP_CLK_EN_UART2_CLK_EN_MASK, 198, ESP32_IRQ_UART2 },
};

struct port
{
    // Bytes received, counted since Open: the interrupt adds at head, the program takes at tail, each wrapping round the
    // buffer; head - tail are waiting.
    volatile unsigned int head;
    volatile unsigned int tail;
    volatile unsigned int watched;
    unsigned int open;
    signed char tx; // the pins, while it is open
    signed char rx;
    unsigned char bytes[BUFFER_SIZE];
#if defined(ESP32_UART_LINE)
    unsigned int conf0;  // CONF0 as Open and the frame format left it, which DetectBaud's reset keeps
    unsigned int rs485;  // RS485_CONF's DL1_EN, two stop bits' second (the frame format's)
#if defined(CHIPSHARP_UART_BREAKS)
    // While a break waits (break_waiting), where it came among the bytes received (a count, as head): the program takes
    // the bytes before it, then the break (UartBreakReceived), then the bytes after it.
    volatile unsigned int break_at;
    volatile unsigned int break_waiting;
#endif
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    unsigned char driver; // the driver-enable pin + 1; 0 for none
#endif
#endif
};

static struct port ports[PORT_COUNT];

#if defined(CHIPSHARP_UART_BREAKS)
static void break_came(struct port *port, unsigned int head_before); // the line control's, at the end of this file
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
static void driver_look(int index);
static void driver_forget(int index);
#endif

// The uart event's entry: the program's [Interrupt(Event.Uart)] method (the code generator's), or the dispatch's weak
// chipsharp_unhandled_interrupt when the program has none
void chipsharp_isr_irq18(void);

// ---- Receiving ---------------------------------------------------------------------------------------------------

// How many bytes the port's RX FIFO holds (STATUS's RXFIFO_CNT; interrupts are masked: UART-3.17).
static unsigned int rx_count(uint32_t base)
{
    return (UART_REG(base, STATUS) & UART0_STATUS_RXFIFO_CNT_MASK) >> UART0_STATUS_RXFIFO_CNT_POS;
}

// Takes what the port's FIFO holds into its buffer, and clears its interrupts; 1 when bytes came. Interrupts are masked
// (this is the handler, or called with them masked).
static unsigned int receive(int index)
{
    struct port *port = &ports[index];
    uint32_t base = uarts[index].base;
    unsigned int came = 0;
#if defined(CHIPSHARP_UART_BREAKS)
    unsigned int head_before = port->head;
#endif
    for (;;)
    {
        while (rx_count(base) != 0)
        {
            unsigned int value = UART_REG(base, FIFO) & 0xffu;
            came = 1;
            if (port->head - port->tail < BUFFER_SIZE)
            {
                port->bytes[port->head % BUFFER_SIZE] = (unsigned char)value;
                port->head++;
            }
        }

        // a clear while the FIFO still held enough raises the interrupt again at once: clear, then look once more
#if defined(CHIPSHARP_UART_BREAKS)
        unsigned int brk = UART_REG(base, INT_ST) & UART0_INT_ENA_BRK_DET_INT_ENA_MASK;
        UART_REG(base, INT_CLR) = RECEIVE_INTERRUPTS;
        if (brk != 0)
        {
            break_came(port, head_before); // the break's 0, the FIFO's last byte, dropped
            came = 1;
        }
#else
        UART_REG(base, INT_CLR) = RECEIVE_INTERRUPTS;
#endif
        if (rx_count(base) == 0)
        {
            return came;
        }
    }
}

// Set by Watch with FROM_CPU_INTR0 when bytes already wait: why the software source was raised is kept here, and the
// register only written (cleared), as ESP-IDF's esp_crosscore_int.c keeps its reasons (QEMU's model reads it as 0).
static volatile unsigned int watch_raised;

// CPU interrupt 13 (chipsharp_isr_irq13, below): every open port's bytes into its buffer; then, when a watched port got
// bytes, or Watch asked (FROM_CPU_INTR0), the program's uart event.
static void received(void)
{
    unsigned int event = 0;
    if (watch_raised)
    {
        watch_raised = 0;
        DPORT_CPU_INTR_FROM_CPU_0 = 0;
        event = 1;
    }

    for (int index = 0; index < PORT_COUNT; index++)
    {
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
        if (ports[index].open)
        {
            driver_look(index); // TX_DONE: the driver-enable pin low once the last stop bit has gone
        }
#endif
        if (ports[index].open && receive(index) && ports[index].watched)
        {
            event = 1;
        }
    }

    if (event)
    {
        chipsharp_isr_irq18();
    }
}

// The handler of CPU interrupt 13, set by the first Uart.Open: the dispatch names chipsharp_isr_irq13 in every program, so
// the handler itself is only reached through this pointer, and a program that opens no port has none of its code nor its
// buffers (the GPIO's handler, esp32_runtime.c's chipsharp_isr_irq9, is the same). Not static: a static pointer that only
// ever holds received lets clang call (and inline) received itself, which would link it into every program.
void (*chipsharp_esp32_uart_handler)(void);

void chipsharp_isr_irq13(void)
{
    chipsharp_esp32_uart_handler();
}

// ---- Open --------------------------------------------------------------------------------------------------------

static void check_port(chipsharp_i32 port)
{
    if (port < 0 || port >= PORT_COUNT)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The ESP32 has UART0, UART1 and UART2; there is "
            "no UART{0}. (Parameter 'port')", port, 0, 0, 0);
    }
}

static void check_pins(chipsharp_i32 port, chipsharp_i32 tx, chipsharp_i32 rx)
{
    if (port == 0)
    {
        if (tx != UART0_TX_PIN)
        {
            chipsharp_hardware_failure("System.ArgumentException: GPIO {0} cannot be UART0's TX: on the ESP32 it is GPIO 1 "
                "(the DevKitC's USB bridge). (Parameter 'tx')", tx, 0, 0, 0);
        }

        if (rx != UART0_RX_PIN)
        {
            chipsharp_hardware_failure("System.ArgumentException: GPIO {0} cannot be UART0's RX: on the ESP32 it is GPIO 3 "
                "(the DevKitC's USB bridge). (Parameter 'rx')", rx, 0, 0, 0);
        }

        return;
    }

    if (!esp32_output_pin(tx))
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} cannot be UART{1}'s TX: it is any pin that can "
            "drive, GPIO 0-19, 21-23, 25-27, 32 or 33. (Parameter 'tx')", tx, port, 0, 0);
    }

    if (chipsharp_esp32_pad(rx) == 0 || rx == tx)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} cannot be UART{1}'s RX: it is any pin of GPIO 0-19, "
            "21-23, 25-27 or 32-39 but its TX. (Parameter 'rx')", rx, port, 0, 0);
    }
}

// The port's pins taken back: the simple GPIO output on TX again (GPIO_ENABLE off), RX no longer the signal's; both
// inputs, as after start-up. UART0's stay its own.
static void release_pins(int index)
{
    struct port *port = &ports[index];
    if (index == 0 || !port->open)
    {
        return;
    }

    ESP32_GPIO_OUT_SEL(port->tx) = ESP32_SIMPLE_GPIO_OUTPUT;
    ESP32_IN_SEL(uarts[index].signal) = 0;
    ChipSharp_Runtime_PinInput(port->tx);
    ChipSharp_Runtime_PinInput(port->rx);
}

// UART0's pads its own IO MUX function again (Pin on GPIO1 or GPIO3 makes them GPIOs), RX's input on, U0RXD read from
// the IO MUX (not the matrix).
static void select_uart0(void)
{
    const struct esp32_pad *tx = chipsharp_esp32_pad(UART0_TX_PIN);
    const struct esp32_pad *rx = chipsharp_esp32_pad(UART0_RX_PIN);
    esp32_select(tx, UART0_IO_MUX_FUNCTION, 0);
    esp32_select(rx, UART0_IO_MUX_FUNCTION, 0);
    ESP32_IN_SEL(uarts[0].signal) = 0;
}

static unsigned int console_take(void);

void ChipSharp_Runtime_UartOpen(chipsharp_i32 port, chipsharp_i32 tx, chipsharp_i32 rx, chipsharp_i32 baud)
{
    check_port(port);
    check_pins(port, tx, rx);
    if (baud < BAUD_MIN || baud > BAUD_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: UART{0} cannot run at {1} baud: the ESP32's UARTs "
            "run at 39 to 5000000 baud. (Parameter 'baud')", port, baud, 0, 0);
    }

    const struct uart *uart = &uarts[port];
    struct port *state = &ports[port];
    uint32_t base = uart->base;

    // what the port is still sending goes out first, at the old speed (when its clock is on: UART0's always is)
    if ((DPORT_PERIP_CLK_EN & uart->clock) != 0)
    {
        for (;;)
        {
            unsigned int ps = esp32_interrupts_off();
            unsigned int busy = UART_REG(base, STATUS) & (UART0_STATUS_TXFIFO_CNT_MASK | UART0_STATUS_ST_UTX_OUT_MASK);
            esp32_interrupts_back(ps);
            if (busy == 0)
            {
                break;
            }
        }
    }

    unsigned int ps = esp32_interrupts_off();
    esp32_route(uart->source, ESP32_CPU_NONE);
    release_pins(port);
    if (port == 0)
    {
        esp32_peripheral_clock(uart->clock); // the console's: not reset
    }
    else
    {
        esp32_peripheral_reset(uart->clock);
    }

    // the speed (uart_ll_set_baudrate), 8N1 from the APB, the thresholds, the FIFO emptied by reading it
    unsigned int sixteenths = (unsigned int)(((unsigned long long)ESP32_APB_HZ << 4) / (unsigned int)baud);
    UART_REG(base, INT_ENA) = 0;
    UART_REG(base, CLKDIV) = UART0_CLKDIV_CLKDIV(sixteenths >> 4) | UART0_CLKDIV_FRAG(sixteenths & 15u);
    UART_REG(base, CONF0) = CONF0_8N1_APB;
    UART_REG(base, CONF1) = UART0_CONF1_RXFIFO_FULL_THRHD(RECEIVE_THRESHOLD) | UART0_CONF1_TXFIFO_EMPTY_THRHD(0x60u)
        | UART0_CONF1_RX_TOUT_THRHD(RECEIVE_TIMEOUT) | UART0_CONF1_RX_TOUT_EN_MASK;
    while (rx_count(base) != 0)
    {
        (void)UART_REG(base, FIFO);
    }

    // the pins: UART0's IO MUX ones; UART1's and UART2's through the matrix, TX driven by the port's signal, RX read by it
    if (port == 0)
    {
        select_uart0();
    }
    else
    {
        esp32_select(chipsharp_esp32_pad(rx), ESP32_IO_MUX_GPIO, 0);
        esp32_connect_input(rx, uart->signal);
        esp32_select(chipsharp_esp32_pad(tx), ESP32_IO_MUX_GPIO, 0);
        esp32_open_drain(tx, 0);
        esp32_connect_output(tx, uart->signal);
    }

    state->open = 1;
    state->tx = (signed char)tx;
    state->rx = (signed char)rx;
    state->head = 0;
    state->tail = 0;
#if defined(ESP32_UART_LINE)
    state->conf0 = CONF0_8N1_APB; // 8N1 again, until a frame format
    state->rs485 = 0;
    UART_REG(base, UART0_RS485_CONF_ADDRESS - UART0_FIFO_ADDRESS) = 0; // (UART0 is never reset)
#if defined(CHIPSHARP_UART_BREAKS)
    state->break_waiting = 0;
#endif
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    driver_forget(port);
#endif
#endif
    UART_REG(base, INT_CLR) = 0xffffffffu;
    UART_REG(base, INT_ENA) = RECEIVE_INTERRUPTS;
    chipsharp_esp32_uart_handler = received;
    esp32_route(uart->source, ESP32_CPU_UART);
    esp32_cpu_interrupt(ESP32_CPU_UART, 1);
    if (port == 0)
    {
        chipsharp_esp32_console_input = console_take; // Console.Read reads the port's buffer from now on
    }

    esp32_interrupts_back(ps);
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

static unsigned int tx_count(uint32_t base)
{
    unsigned int ps = esp32_interrupts_off();
    unsigned int count = (UART_REG(base, STATUS) & UART0_STATUS_TXFIFO_CNT_MASK) >> UART0_STATUS_TXFIFO_CNT_POS;
    esp32_interrupts_back(ps);
    return count;
}

void ChipSharp_Runtime_UartWriteByte(chipsharp_i32 port, chipsharp_i32 value)
{
    open_port(port);
    uint32_t base = uarts[port].base;
    while (tx_count(base) >= FIFO_BYTES - 1u)
    {
    }

#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    driver_on(port); // the driver-enable pin high, TX_DONE's interrupt on
#endif
    *(volatile uint32_t *)(__UINTPTR_TYPE__)ESP32_AHB(base + FIFO) = (unsigned int)value & 0xffu;
}

// The next byte in the buffer, or -1. Interrupts are masked for the moment it takes, as the program's main code and its
// [Interrupt(Event.Uart)] method may both read.
static int take(struct port *port)
{
    unsigned int ps = esp32_interrupts_off();
    int value = -1;
    if (TAKEABLE(port))
    {
        value = port->bytes[port->tail % BUFFER_SIZE];
        port->tail++;
    }

    esp32_interrupts_back(ps);
    return value;
}

// The next byte in the buffer, or -1, and how many wait there: for esp32_console.c, whose Console.KeyAvailable and
// ConsolePort take UART0's bytes as the interrupt brings them, as Console.Read does.
chipsharp_i32 chipsharp_esp32_uart_received(chipsharp_i32 port)
{
    return take(open_port(port));
}

chipsharp_i32 chipsharp_esp32_uart_waiting(chipsharp_i32 port)
{
    struct port *state = open_port(port);
    return (chipsharp_i32)(RECEIVED(state) - state->tail);
}

#if !__has_include("chipsharp_uart_console.h") // (a program that does not receive with Uart has the two above alone)
// The oldest byte of the FIFO into the buffer, before the receive interrupt comes for it; 1 when there was one. Not on a
// port the program watches: its bytes come with the event. Interrupts are masked, and the buffer has room. (One read
// of the FIFO at a time, masked and through DPORT, as the handler's: errata CPU-3.21 and CPU-3.3. CPU-3.16's nops between
// two reads are for a CPU at 160 MHz or more; this runtime's is at 40.)
static unsigned int fetch(int index)
{
    struct port *port = &ports[index];
    uint32_t base = uarts[index].base;
    if (port->watched)
    {
        return 0;
    }

#if __has_include("chipsharp_uart_control.h")
    // while DetectBaud times a character it holds the port's interrupts: what the UART makes of it is not for a handler
    if (UART_REG(base, INT_ENA) == 0)
    {
        return 0;
    }
#endif
    unsigned int status = UART_REG(base, STATUS);
#if defined(CHIPSHARP_UART_BREAKS)
    // a break leaves its 0 in the FIFO, and BRK_DET need not come with it: the FIFO's last byte is the program's only once
    // the line rests (or another byte follows), so that no break passes for a byte; one that has come goes the
    // interrupt's way at once
    if ((UART_REG(base, INT_RAW) & UART0_INT_ENA_BRK_DET_INT_ENA_MASK) != 0)
    {
        receive(index);
        return 1;
    }

    if ((status & UART0_STATUS_RXFIFO_CNT_MASK) == UART0_STATUS_RXFIFO_CNT(1)
        && (status & (UART0_STATUS_RXD_MASK | UART0_STATUS_ST_URX_OUT_MASK)) != UART0_STATUS_RXD_MASK)
    {
        return 0;
    }
#endif
    if ((status & UART0_STATUS_RXFIFO_CNT_MASK) == 0)
    {
        return 0;
    }

    port->bytes[port->head % BUFFER_SIZE] = (unsigned char)UART_REG(base, FIFO);
    port->head++;
    return 1;
}

// When the buffer has nothing for the program (no byte, no break), the FIFO's oldest byte: the buffer's are all older than
// the FIFO's, so the order stays.
static unsigned int look(int index)
{
    struct port *port = &ports[index];
    unsigned int ps = esp32_interrupts_off();
    unsigned int came = port->head == port->tail && !BREAK_WAITING(port) && fetch(index);
    esp32_interrupts_back(ps);
    return came;
}

// The next byte of the buffer or, when it is empty, of the FIFO; -1 when neither has one.
chipsharp_i32 ChipSharp_Runtime_UartReadByte(chipsharp_i32 port)
{
    struct port *state = open_port(port);
    chipsharp_i32 value = take(state);
    return value < 0 && look(port) ? take(state) : value;
}

// The FIFO's bytes go into the buffer, while it has room; the interrupts are masked for one byte at a time.
chipsharp_i32 ChipSharp_Runtime_UartAvailable(chipsharp_i32 port)
{
    struct port *state = open_port(port);
    unsigned int more;
    do
    {
        unsigned int ps = esp32_interrupts_off();
        more = state->head - state->tail < BUFFER_SIZE && !BREAK_WAITING(state) && fetch(port);
        esp32_interrupts_back(ps);
    }
    while (more);
    return (chipsharp_i32)(RECEIVED(state) - state->tail);
}
#endif

// Console.Read's next byte once Uart.Open(0, ...) has taken UART0's input (esp32_console.c calls it through
// chipsharp_esp32_console_input): from port 0's buffer, asleep until a byte comes (CPU interrupt 13 wakes the core). The
// check with the interrupts masked, then WAITI 0 (esp32_chip.h): a byte that comes after the check is taken by the WAITI.
static unsigned int console_take(void)
{
    struct port *port = &ports[0];
    for (;;)
    {
        int value = take(port);
        if (value >= 0)
        {
            return (unsigned int)value;
        }

        unsigned int ps = esp32_interrupts_off();
        if (port->head == port->tail)
        {
            __asm__ volatile("waiti 0" : : : "memory");
        }

        esp32_interrupts_back(ps);
    }
}

// ---- The uart event ----------------------------------------------------------------------------------------------

void ChipSharp_Runtime_UartWatch(chipsharp_i32 port)
{
    struct port *state = open_port(port);
    unsigned int ps = esp32_interrupts_off();
    state->watched = 1;
    esp32_route(ESP32_IRQ_FROM_CPU_INTR0, ESP32_CPU_UART);
    if (state->head != state->tail)
    {
        watch_raised = 1; // bytes wait: the method runs at once
        DPORT_CPU_INTR_FROM_CPU_0 = DPORT_CPU_INTR_FROM_CPU_0_CPU_INTR_FROM_CPU_0_MASK;
    }

    esp32_interrupts_back(ps);
}

void ChipSharp_Runtime_UartUnwatch(chipsharp_i32 port)
{
    open_port(port)->watched = 0;
}

// ---- Uart's line control: frame formats, WaitSent and Sending, breaks, the driver-enable pin ------------------------
//
// Only the build of a program that uses one has this part (the build has chipsharp_uart_line.h, ChipSharp.Abstractions'
// UartLineRuntime): every other program is compiled without it, to the byte. The header says too whether the program
// calls Uart.BreakReceived (CHIPSHARP_UART_BREAKS: the receive interrupt above takes breaks apart from bytes) and
// Uart.DriverEnable (CHIPSHARP_UART_DRIVER_ENABLE: UartWriteByte switches the pin on, the TX_DONE interrupt off). TRM v5,
// chapter 19: CONF0, INT_*, STATUS, RS485_CONF.
//
//   ChipSharp_Runtime_UartFormat        CONF0's BIT_NUM (data bits less 5), PARITY_EN and PARITY (1 odd), STOP_BIT_NUM;
//                                       two stop bits as ESP-IDF sets them on the ESP32 (uart_ll.h, uart_ll_set_stop_bits:
//                                       "workaround for hardware bug, when uart stop bit set as 2-bit mode": STOP_BIT_NUM
//                                       1 and RS485_CONF's DL1_EN, a bit's delay after the stop bit), kept for
//                                       DetectBaud's reset
//   ChipSharp_Runtime_UartWaitSent      STATUS's TXFIFO_CNT 0 and ST_UTX_OUT 0, the transmitter's state machine idle
//   ChipSharp_Runtime_UartSending       (ESP-IDF's uart_ll_is_tx_idle), read with the interrupts masked (UART-3.17); then
//                                       the driver-enable pin low
//   ChipSharp_Runtime_UartSendBreak     once the port is idle, CONF0's TXD_INV: the idle line inverted, low, for the
//                                       break's time (the runtime's ticks, polled, so a handler may call it), then high
//                                       again, then the mark's time
//   ChipSharp_Runtime_UartBreakReceived INT_RAW's BRK_DET ("the receiver detects a NULL character ... after stop bits"),
//                                       with RECEIVE_INTERRUPTS: the receive interrupt above drops the 0 the break left
//                                       in the FIFO and keeps the break's place
//   ChipSharp_Runtime_UartDriverEnable  the pin an output, low; each byte sends it high and turns TX_DONE's interrupt on;
//                                       the port's interrupt takes it low once the transmitter is idle, and TX_DONE off,
//                                       as ESP-IDF's RS485 half-duplex mode does in its own interrupt (uart.c lines
//                                       1295-1300, 1597-1611: its "RS485 mode" switches RTS in software, the UART has no
//                                       driver-enable output of its own)

#if defined(ESP32_UART_LINE)

#define RS485_CONF (UART0_RS485_CONF_ADDRESS - UART0_FIFO_ADDRESS)

// 1 while the port sends: bytes in the TX FIFO, or the transmitter not idle (its last stop bit not gone).
static unsigned int line_sending(uint32_t base)
{
    unsigned int ps = esp32_interrupts_off();
    unsigned int busy = UART_REG(base, STATUS) & (UART0_STATUS_TXFIFO_CNT_MASK | UART0_STATUS_ST_UTX_OUT_MASK);
    esp32_interrupts_back(ps);
    return busy != 0;
}

// The runtime's ticks pass, at least microseconds' worth (polled: a handler may wait so).
static void line_wait(chipsharp_i32 microseconds)
{
    unsigned long long until = esp32_ticks() + (unsigned long long)microseconds * ESP32_TICKS_PER_MICROSECOND + 1u;
    while (esp32_ticks() < until)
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

    uint32_t base = uarts[port].base;
    while (line_sending(base))
    {
    }

    unsigned int conf0 = UART0_CONF0_TICK_REF_ALWAYS_ON_MASK | UART0_CONF0_BIT_NUM((unsigned int)data_bits - 5u)
        | UART0_CONF0_STOP_BIT_NUM(1) | (parity != CHIPSHARP_UART_PARITY_NONE ? UART0_CONF0_PARITY_EN_MASK : 0u)
        | (parity == CHIPSHARP_UART_PARITY_ODD ? UART0_CONF0_PARITY_MASK : 0u);
    unsigned int ps = esp32_interrupts_off();
    state->conf0 = conf0;
    state->rs485 = stop_bits == 2 ? UART0_RS485_CONF_DL1_EN_MASK : 0u;
    UART_REG(base, CONF0) = conf0;
    UART_REG(base, RS485_CONF) = state->rs485;
    esp32_interrupts_back(ps);
}

chipsharp_i32 ChipSharp_Runtime_UartSending(chipsharp_i32 port)
{
    open_port(port);
    return (chipsharp_i32)line_sending(uarts[port].base);
}

#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
// Before a byte: the pin high, TX_DONE's interrupt on (cleared first: an old one would take the pin low at once, as
// ESP-IDF's uart_enable_tx_write_fifo says).
static void driver_on(int index)
{
    struct port *port = &ports[index];
    if (port->driver == 0)
    {
        return;
    }

    uint32_t base = uarts[index].base;
    unsigned int ps = esp32_interrupts_off();
    ChipSharp_Runtime_PinWrite(port->driver - 1, 1);
    UART_REG(base, INT_CLR) = UART0_INT_ENA_TX_DONE_INT_ENA_MASK;
    UART_REG(base, INT_ENA) |= UART0_INT_ENA_TX_DONE_INT_ENA_MASK;
    esp32_interrupts_back(ps);
}

// The port's interrupt: TX_DONE with the transmitter idle, the pin low and TX_DONE off; not idle yet (TX_DONE comes a
// moment early at times, as ESP-IDF's handler finds), it stays and comes again. Interrupts are masked.
static void driver_look(int index)
{
    struct port *port = &ports[index];
    uint32_t base = uarts[index].base;
    if ((UART_REG(base, INT_ST) & UART0_INT_ENA_TX_DONE_INT_ENA_MASK) == 0
        || (UART_REG(base, STATUS) & (UART0_STATUS_TXFIFO_CNT_MASK | UART0_STATUS_ST_UTX_OUT_MASK)) != 0)
    {
        return;
    }

    UART_REG(base, INT_ENA) &= ~UART0_INT_ENA_TX_DONE_INT_ENA_MASK;
    UART_REG(base, INT_CLR) = UART0_INT_ENA_TX_DONE_INT_ENA_MASK;
    if (port->driver != 0)
    {
        ChipSharp_Runtime_PinWrite(port->driver - 1, 0);
    }
}

// Open and Close: the pin low, an output still, no longer the port's. Interrupts are masked.
static void driver_forget(int index)
{
    struct port *port = &ports[index];
    if (port->driver != 0)
    {
        ChipSharp_Runtime_PinWrite(port->driver - 1, 0);
    }

    port->driver = 0;
}

void ChipSharp_Runtime_UartDriverEnable(chipsharp_i32 port, chipsharp_i32 pin)
{
    struct port *state = open_port(port);
    if (!esp32_output_pin(pin))
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} cannot be a driver-enable pin: it is any pin that "
            "can drive, GPIO 0-19, 21-23, 25-27, 32 or 33. (Parameter 'pin')", pin, 0, 0, 0);
    }

    if (pin == state->tx || pin == state->rx)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is UART{1}'s TX or RX: the driver-enable pin is "
            "another. (Parameter 'pin')", pin, port, 0, 0);
    }

    unsigned int ps = esp32_interrupts_off();
    driver_forget(port);
    esp32_interrupts_back(ps);
    ChipSharp_Runtime_PinWrite(pin, 0);
    ChipSharp_Runtime_PinOutput(pin);
    state->driver = (unsigned char)(pin + 1);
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
    struct port *state = open_port(port);
    uint32_t base = uarts[port].base;
    while (line_sending(base))
    {
    }

#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    unsigned int ps = esp32_interrupts_off();
    if (state->driver != 0 && (UART_REG(base, STATUS) & (UART0_STATUS_TXFIFO_CNT_MASK | UART0_STATUS_ST_UTX_OUT_MASK)) == 0)
    {
        UART_REG(base, INT_ENA) &= ~UART0_INT_ENA_TX_DONE_INT_ENA_MASK;
        UART_REG(base, INT_CLR) = UART0_INT_ENA_TX_DONE_INT_ENA_MASK;
        ChipSharp_Runtime_PinWrite(state->driver - 1, 0);
    }

    esp32_interrupts_back(ps);
#else
    (void)state;
#endif
}

void ChipSharp_Runtime_UartSendBreak(chipsharp_i32 port, chipsharp_i32 break_time, chipsharp_i32 mark_time)
{
    struct port *state = open_port(port);
    uint32_t base = uarts[port].base;
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    // the pin high from now on, for the break and the mark, and no interrupt to take it low: the bytes after them arm it
    unsigned int ps = esp32_interrupts_off();
    UART_REG(base, INT_ENA) &= ~UART0_INT_ENA_TX_DONE_INT_ENA_MASK;
    if (state->driver != 0)
    {
        ChipSharp_Runtime_PinWrite(state->driver - 1, 1);
    }

    esp32_interrupts_back(ps);
#else
    (void)state;
#endif
    while (line_sending(base))
    {
    }

    if (break_time > 0)
    {
        UART_REG(base, CONF0) |= UART0_CONF0_TXD_INV_MASK; // the idle line, inverted: low
        line_wait(break_time);
        UART_REG(base, CONF0) &= ~UART0_CONF0_TXD_INV_MASK;
    }

    if (mark_time > 0)
    {
        line_wait(mark_time);
    }
}

#if defined(CHIPSHARP_UART_BREAKS)
// A break has come (BRK_DET), after the bytes this run of the handler took (from head_before): the 0 it left in the FIFO
// is the last of them, dropped; it waits there; one that comes while another waits drops the bytes between the two (head
// back at the first), as the port keeps one. Interrupts are masked (the receive handler).
static void break_came(struct port *port, unsigned int head_before)
{
    if (port->head != head_before && port->head != port->tail && port->bytes[(port->head - 1u) % BUFFER_SIZE] == 0)
    {
        port->head--;
    }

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
    look(port); // (a break not taken in yet, for a program that has the interrupts off or calls from a handler)
    unsigned int ps = esp32_interrupts_off();
    chipsharp_i32 taken = state->break_waiting && state->tail == state->break_at;
    if (taken)
    {
        state->break_waiting = 0;
    }

    esp32_interrupts_back(ps);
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

// ---- Uart.Close and Uart.DetectBaud ----------------------------------------------------------------------------------
//
// Only the build of a program that calls one has this part (the build has chipsharp_uart_control.h, ChipSharp.Abstractions'
// UartControlRuntime): every other program is compiled without it, to the byte.
//
//   ChipSharp_Runtime_UartClose       what the port sends goes out first, then its interrupt source unrouted, its
//                                     interrupts off, its buffer emptied, not watched. UART1 and UART2: their pins
//                                     taken back from the matrix as inputs with no pull (Pin.Input), the UART held in
//                                     reset with its clock off, as at start-up. UART0 is the console's: it goes back to
//                                     the console as the ROM left it (115200 baud on GPIO1 and GPIO3, which stay its IO
//                                     MUX pins; its interrupt routed to the console's CPU interrupt 12, Console.Read
//                                     reading its FIFO again).
//   ChipSharp_Runtime_UartDetectBaud  the UART's own autobaud hardware (TRM v5, 19.3.4 "Baud Rate Detection"; ESP-IDF 6's
//                                     uart_detect_bitrate_start and _stop): with AUTOBAUD's EN set it counts the RX
//                                     line's edges (RXD_CNT) and keeps the shortest low pulse (LOWPULSE) and high pulse
//                                     (HIGHPULSE) in APB cycles, less one (ESP-IDF adds the one back), whatever the
//                                     port's own speed. EN off clears them. The runtime waits for the line high, sets
//                                     EN, waits for the first edge (the fall), then for the character's end: its tenth
//                                     edge (a 'U': the stop bit's rise) or 9.5 bits after the fall, the bit from the
//                                     registers once a lone bit has passed (CHIPSHARP_UART_SLOWEST_BAUD's character
//                                     time without one: no character, it waits for the next). The bit: a lone low and a
//                                     lone high pulse within a quarter of each other, their mean (as ESP-IDF's
//                                     2 * clock / (low + high), which a slow edge does not tilt); else the shorter. The
//                                     port then runs at it at once: CLKDIV's sixteenths are 16 bits' cycles, so 8 *
//                                     (low + high). UART1 and UART2 go through a reset for it (which drops what the
//                                     receiver had of the character) and are set up again as Open does; UART0, which is
//                                     never reset, waits up to 12 bits for its receiver to be idle, then its FIFO is read
//                                     empty. The CPU's interrupts stay on while it waits (the hardware times the edges);
//                                     the port's own receive interrupts are held, so what the UART makes of the character
//                                     at the old speed never reaches the buffer. Its accuracy: a cycle of APB's
//                                     40 MHz a pulse, 0.3% at 115200 baud; 39 baud (20-bit counts) to 5 Mbaud (GLITCH_FILT
//                                     4: pulses under 0.1 us are not counted).

#if __has_include("chipsharp_uart_control.h")
#include "chipsharp_uart_control.h"

#define AUTOBAUD 0x18u
#define LOWPULSE 0x28u
#define HIGHPULSE 0x2cu
#define RXD_CNT 0x30u
#define PULSE_NONE UART0_LOWPULSE_MIN_CNT_MASK // a count's reset value: no pulse yet
#define AUTOBAUD_ON (UART0_AUTOBAUD_EN_MASK | UART0_AUTOBAUD_GLITCH_FILT(4))
#define CYCLES_PER_TICK (ESP32_APB_HZ / (ESP32_TICKS_PER_MICROSECOND * 1000000u))

// A character at the slowest speed, ten bits, in APB cycles
#define SLOWEST_CHARACTER (10u * (ESP32_APB_HZ / CHIPSHARP_UART_SLOWEST_BAUD))

// UART0's divider for the console's 115200 baud, and its CONF1 for Console.Read (esp32_console.c's)
#define UART0_115200 (UART0_CLKDIV_CLKDIV(347) | UART0_CLKDIV_FRAG(3))
#define CONSOLE_CONF1 (UART0_CONF1_RXFIFO_FULL_THRHD(1) | UART0_CONF1_TXFIFO_EMPTY_THRHD(0x60u) \
    | UART0_CONF1_RX_TOUT_THRHD(RECEIVE_TIMEOUT) | UART0_CONF1_RX_TOUT_EN_MASK)

// Waits until what the port was sending has gone out (its clock is on: it is open).
static void sent(uint32_t base)
{
    for (;;)
    {
        unsigned int ps = esp32_interrupts_off();
        unsigned int busy = UART_REG(base, STATUS) & (UART0_STATUS_TXFIFO_CNT_MASK | UART0_STATUS_ST_UTX_OUT_MASK);
        esp32_interrupts_back(ps);
        if (busy == 0)
        {
            return;
        }
    }
}

void ChipSharp_Runtime_UartClose(chipsharp_i32 port)
{
    check_port(port);
    struct port *state = &ports[port];
    if (!state->open)
    {
        return;
    }

    const struct uart *uart = &uarts[port];
    uint32_t base = uart->base;
    sent(base);
    unsigned int ps = esp32_interrupts_off();
    UART_REG(base, INT_ENA) = 0;
    UART_REG(base, INT_CLR) = 0xffffffffu;
#if defined(CHIPSHARP_UART_DRIVER_ENABLE)
    driver_forget(port); // the pin low: the transceiver receives
#endif
    if (port == 0)
    {
        UART_REG(base, AUTOBAUD) = 0;
        UART_REG(base, CLKDIV) = UART0_115200;
        UART_REG(base, CONF1) = CONSOLE_CONF1;
#if defined(ESP32_UART_LINE)
        UART_REG(base, CONF0) = CONF0_8N1_APB; // and 8N1, the console's
        UART_REG(base, UART0_RS485_CONF_ADDRESS - UART0_FIFO_ADDRESS) = 0;
#endif
        esp32_route(uart->source, ESP32_CPU_CONSOLE);
        chipsharp_esp32_console_input = 0;
    }
    else
    {
        // the pins: TX's driver off before the simple GPIO output is selected on it (Pin.Input's order: no low glitch
        // on the line), RX no longer the signal's
        esp32_route(uart->source, ESP32_CPU_NONE);
        ESP32_IN_SEL(uart->signal) = 0;
        ChipSharp_Runtime_PinInput(state->tx);
        ChipSharp_Runtime_PinInput(state->rx);
        DPORT_PERIP_RST_EN |= uart->clock;
        DPORT_PERIP_CLK_EN &= ~uart->clock;
    }

    state->open = 0;
    state->watched = 0;
    state->head = 0;
    state->tail = 0;
#if defined(CHIPSHARP_UART_BREAKS)
    state->break_waiting = 0;
#endif
    esp32_interrupts_back(ps);
}

// Twice the bit, in APB cycles, from the autobaud counts; 0 before a lone bit has passed.
static unsigned int bit_halves(uint32_t base)
{
    unsigned int low = UART_REG(base, LOWPULSE) & PULSE_NONE;
    unsigned int high = UART_REG(base, HIGHPULSE) & PULSE_NONE;
    if (low == PULSE_NONE && high == PULSE_NONE)
    {
        return 0;
    }

    if (low != PULSE_NONE && high != PULSE_NONE && 4u * (low + 1u) <= 5u * (high + 1u) && 4u * (high + 1u) <= 5u * (low + 1u))
    {
        return low + high + 2u;
    }

    return 2u * ((low < high ? low : high) + 1u);
}

// The port at a speed of sixteenths of an APB cycle a bit, the character's bytes dropped. Interrupts are masked.
static void restart(chipsharp_i32 port, unsigned int sixteenths)
{
    const struct uart *uart = &uarts[port];
    uint32_t base = uart->base;
    unsigned int clkdiv = UART0_CLKDIV_CLKDIV(sixteenths >> 4) | UART0_CLKDIV_FRAG(sixteenths & 15u);
    if (port == 0)
    {
        // UART0 is never reset (the console's): its receiver idle at the new speed (12 bits at most), then its FIFO read empty
        UART_REG(base, AUTOBAUD) = 0;
        UART_REG(base, CLKDIV) = clkdiv;
        unsigned long long until = esp32_ticks() + (unsigned long long)(12u * sixteenths / 16u / CYCLES_PER_TICK) + 1u;
        while ((UART_REG(base, STATUS) & UART0_STATUS_ST_URX_OUT_MASK) != 0 && esp32_ticks() < until)
        {
        }
    }
    else
    {
        esp32_peripheral_reset(uart->clock);
        UART_REG(base, INT_ENA) = 0;
        UART_REG(base, CLKDIV) = clkdiv;
#if defined(ESP32_UART_LINE)
        UART_REG(base, CONF0) = ports[port].conf0; // the port's frame format, which the reset cleared
        UART_REG(base, UART0_RS485_CONF_ADDRESS - UART0_FIFO_ADDRESS) = ports[port].rs485;
#else
        UART_REG(base, CONF0) = CONF0_8N1_APB;
#endif
        UART_REG(base, CONF1) = UART0_CONF1_RXFIFO_FULL_THRHD(RECEIVE_THRESHOLD) | UART0_CONF1_TXFIFO_EMPTY_THRHD(0x60u)
            | UART0_CONF1_RX_TOUT_THRHD(RECEIVE_TIMEOUT) | UART0_CONF1_RX_TOUT_EN_MASK;
    }

    while (rx_count(base) != 0)
    {
        (void)UART_REG(base, FIFO);
    }

    UART_REG(base, INT_CLR) = 0xffffffffu;
    UART_REG(base, INT_ENA) = RECEIVE_INTERRUPTS;
    ports[port].head = 0;
    ports[port].tail = 0;
}

chipsharp_i32 ChipSharp_Runtime_UartDetectBaud(chipsharp_i32 port, chipsharp_i32 timeout)
{
    struct port *state = open_port(port);
    if (timeout <= 0)
    {
        return 0;
    }

    uint32_t base = uarts[port].base;
    unsigned int bank = ESP32_BANK(state->rx);
    unsigned int bit = ESP32_BIT(state->rx);
    unsigned long long limit = esp32_ticks() + (unsigned long long)(unsigned int)timeout * ESP32_TICKS_PER_MICROSECOND;
    sent(base);

    // the port's receive interrupts held meanwhile: what the UART makes of the character at the old speed is never the
    // buffer's (nor a watched port's event); at the timeout they are on again
    UART_REG(base, INT_ENA) = 0;
    for (;;)
    {
        // the line idle (high), then the counts from zero (EN off clears them) and on, then the fall: the first edge
        while ((ESP32_GPIO_IN(bank) & bit) == 0)
        {
            if (esp32_ticks() >= limit)
            {
                UART_REG(base, INT_ENA) = RECEIVE_INTERRUPTS;
                return 0;
            }
        }

        UART_REG(base, AUTOBAUD) = UART0_AUTOBAUD_GLITCH_FILT(4);
        UART_REG(base, AUTOBAUD) = AUTOBAUD_ON;
        unsigned long long fall;
        for (;;)
        {
            fall = esp32_ticks();
            if ((UART_REG(base, RXD_CNT) & UART0_RXD_CNT_RXD_EDGE_CNT_MASK) != 0)
            {
                break;
            }

            if (fall >= limit)
            {
                UART_REG(base, AUTOBAUD) = 0;
                UART_REG(base, INT_ENA) = RECEIVE_INTERRUPTS;
                return 0;
            }
        }

        // the character's end: its tenth edge, or 9.5 bits after the fall
        unsigned int halves;
        for (;;)
        {
            unsigned int edges = UART_REG(base, RXD_CNT) & UART0_RXD_CNT_RXD_EDGE_CNT_MASK;
            halves = bit_halves(base);
            unsigned long long cycles = (esp32_ticks() - fall) * CYCLES_PER_TICK;
            if (edges >= CHIPSHARP_UART_EDGES || (halves != 0 && 4u * cycles >= 19u * (unsigned long long)halves))
            {
                break;
            }

            if (halves == 0 && cycles >= SLOWEST_CHARACTER)
            {
                break;
            }
        }

        unsigned int sixteenths = 8u * halves;
        if (halves != 0 && sixteenths >= 16u * (ESP32_APB_HZ / BAUD_MAX) && (sixteenths >> 4) <= 0xfffffu)
        {
            unsigned int ps = esp32_interrupts_off();
            restart(port, sixteenths);
            esp32_interrupts_back(ps);
            return chipsharp_uart_standard((2u * ESP32_APB_HZ + halves / 2u) / halves);
        }

        UART_REG(base, AUTOBAUD) = 0;
        if (halves != 0)
        {
            UART_REG(base, INT_ENA) = RECEIVE_INTERRUPTS;
            return chipsharp_uart_standard((2u * ESP32_APB_HZ + halves / 2u) / halves); // a speed the port cannot run at
        }
    }
}
#endif
