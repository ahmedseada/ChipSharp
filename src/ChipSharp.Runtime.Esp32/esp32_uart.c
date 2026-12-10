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
//   ChipSharp_Runtime_UartAvailable    Uart.Available: how many bytes wait in the port's buffer
//   ChipSharp_Runtime_UartWatch, ...   Uart.Watch and Unwatch: the uart event of [Interrupt(Event.Uart)] methods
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
#define RECEIVE_INTERRUPTS (UART0_INT_ENA_RXFIFO_FULL_INT_ENA_MASK | UART0_INT_ENA_RXFIFO_TOUT_INT_ENA_MASK \
    | UART0_INT_ENA_RXFIFO_OVF_INT_ENA_MASK)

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
};

static struct port ports[PORT_COUNT];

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
        UART_REG(base, INT_CLR) = RECEIVE_INTERRUPTS;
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

    *(volatile uint32_t *)(__UINTPTR_TYPE__)ESP32_AHB(base + FIFO) = (unsigned int)value & 0xffu;
}

// The next byte in the buffer, or -1. Interrupts are masked for the moment it takes, as the program's main code and its
// [Interrupt(Event.Uart)] method may both read.
static int take(struct port *port)
{
    unsigned int ps = esp32_interrupts_off();
    int value = -1;
    if (port->head != port->tail)
    {
        value = port->bytes[port->tail % BUFFER_SIZE];
        port->tail++;
    }

    esp32_interrupts_back(ps);
    return value;
}

chipsharp_i32 ChipSharp_Runtime_UartReadByte(chipsharp_i32 port)
{
    return take(open_port(port));
}

chipsharp_i32 ChipSharp_Runtime_UartAvailable(chipsharp_i32 port)
{
    struct port *state = open_port(port);
    return (chipsharp_i32)(state->head - state->tail);
}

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
    if (port == 0)
    {
        UART_REG(base, AUTOBAUD) = 0;
        UART_REG(base, CLKDIV) = UART0_115200;
        UART_REG(base, CONF1) = CONSOLE_CONF1;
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
        UART_REG(base, CONF0) = CONF0_8N1_APB;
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
