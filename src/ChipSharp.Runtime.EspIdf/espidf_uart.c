// ChipSharp runtime of an ESP-IDF build on the ESP32-S3 (the runtime "espidf-xtensa"): the serial ports UART0, UART1 and
// UART2 (ChipSharp.Hardware.Uart's ports 0, 1 and 2) and the uart event, in a program that uses Wifi (Wi-Fi wave 2, piece
// E1). The freestanding S3's esp32s3_serial.c on ESP-IDF, with its behaviour, pins, speeds and messages; why not ESP-IDF's
// UART driver, and what stays ESP-IDF's: espidf_peripherals.h.
//
//   ChipSharp_Runtime_UartOpen         Uart.Open: a port on its pins at a speed; it receives from then on
//   ChipSharp_Runtime_UartWriteByte    Uart.Write and WriteByte: one byte, once the send FIFO has room
//   ChipSharp_Runtime_UartReadByte     Uart.Read and ReadByte: the next byte received, or -1; never waits
//   ChipSharp_Runtime_UartAvailable    Uart.Available: how many bytes wait in the port's buffer
//   ChipSharp_Runtime_UartWatch, ...   Uart.Watch and Unwatch: the uart event of [Interrupt(Event.Uart)] methods
//
// The pins. Port 0 is UART0 on GPIO43 (TX) and GPIO44 (RX), their IO MUX function 0 (U0TXD, U0RXD): ESP-IDF's console's
// port (CONFIG_ESP_CONSOLE_UART_NUM 0), which the program then shares with the console as on the freestanding S3: the
// console writes at the program's speed (ESP-IDF's stdout writes UART0's FIFO), and Console.Read reads the port's buffer
// (chipsharp_espidf_console_uart0_taken). Ports 1 and 2 are UART1 and UART2 on any GPIO through the GPIO matrix (U1TXD and
// U1RXD 15, U2TXD and U2RXD 18: ESP-IDF's soc/esp32s3/include/soc/gpio_sig_map.h), on every pin through the matrix, as
// the freestanding build (ESP-IDF's uart_set_pin would take UART1's own IO MUX pins 17 and 18 around it: soc/esp32s3/
// include/soc/uart_pins.h): TX driven push-pull, RX with its pull-up on, so that a line nothing drives reads idle.
//
// The clocks. Each port runs from the 40 MHz crystal (UART_CLK_CONF's SCLK_SEL 3, XTAL_CLK: hal/uart_ll.h
// uart_ll_set_sclk) over an integer (SCLK_DIV_NUM + 1) and the baud divider of 12 bits and a fraction of sixteenths, the
// freestanding build's numbers: 100 to 2500000 baud; 115200 is 347 3/16 (115212 baud). UART1 and UART2 are clocked and
// taken through a reset on Open under ESP-IDF's lock (PERIPH_RCC_ATOMIC; uart_ll_enable_bus_clock and
// uart_ll_reset_register, with the S3's workaround, the core held in reset meanwhile); UART0, the console's, is not reset
// (ESP-IDF does not reset the console's UART either: esp_driver_uart/src/uart.c, uart_module_enable), but what it is still
// sending goes out at its old speed first.
//
// Receiving: from Open on, the port's interrupt (the sources ETS_UART0_INTR_SOURCE, UART1, UART2: soc/esp32s3/include/
// soc/interrupts.h), allocated on the program's core with esp_intr_alloc from its task, moves the bytes from the FIFO into
// the port's buffer of BUFFER_SIZE bytes, so bytes are not lost while the program is busy (on 16 bytes in the FIFO, or
// when the line has been quiet for 10 bits' time); when the buffer is full, the bytes that come after are dropped. Port
// 0's bytes end the console's wait too.
//
// The uart event: while a program watches a port (Uart.Watch), its interrupt's handler runs the program's
// [Interrupt(Event.Uart)] method (CHIPSHARP_UART_EVENT, the target's "interrupts.uart" entry: espidf_xtensa_target.h)
// after the bytes are in the buffer, on the program's stack (chipsharp_espidf_run_event); its clear function
// (chipsharp_clear_uart_event, the table's "clear") first does what the handler does for the watched ports, as on the
// freestanding S3. Bytes that were already there when Watch was called run it at once: the core's software interrupt 0
// (internal interrupt 7, level 1: ESP-IDF's intr_alloc.c ETS_INTERNAL_SW0_INTR_NO, which ESP-IDF itself does not use on the
// S3), set through INTSET and cleared through INTCLEAR by the clear function (the Xtensa ISA's Interrupt Option: a software
// interrupt stays raised until written), as the freestanding build uses FROM_CPU_INTR0. All are level 1, so Interrupts.Off
// holds them off and they do not nest.
//
// A port that does not exist, pins it cannot use, a speed it cannot run at, or a port used before Open stop the program
// (chipsharp_hardware_failure, espressif_failures.c) with the freestanding build's message.

#include <stdint.h>
#include "sdkconfig.h"
#include "esp_intr_alloc.h"
#include "esp_private/periph_ctrl.h"
#include "soc/interrupts.h"
#include "soc/gpio_sig_map.h"
#include "hal/uart_ll.h"
#include "espidf_peripherals.h"
#include "espidf_xtensa_target.h"

#define PORT_COUNT 3
#define UART0_TX_PIN 43
#define UART0_RX_PIN 44

#define BAUD_MIN 100
#define BAUD_MAX 2500000
#define MAX_BAUD_DIVIDER 4095u

// The interrupts: 16 bytes in the FIFO, or 10 bits of quiet with bytes in it; a FIFO that overflowed
#define RECEIVE_THRESHOLD 16u
#define RECEIVE_TIMEOUT_BITS 10u
#define RECEIVE_INTERRUPTS (UART_INTR_RXFIFO_FULL | UART_INTR_RXFIFO_TOUT | UART_INTR_RXFIFO_OVF)

// The TX FIFO's 128 bytes (soc_caps.h SOC_UART_FIFO_LEN)
#define TX_FIFO_BYTES 128u

// Bytes received and not read yet, per port; a power of two.
#define BUFFER_SIZE 256u

// The core's software interrupt 0: internal interrupt 7 (intr_alloc.c ETS_INTERNAL_SW0_INTR_NO; core-isa.h's
// XCHAL_INT7_TYPE XTHAL_INTTYPE_SOFTWARE, XCHAL_INT7_LEVEL 1)
#define SOFTWARE_INTERRUPT_BIT (1u << 7)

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

// Each port's interrupt on the program's core, allocated by its first Open; the software interrupt, by the first Watch
static intr_handle_t port_interrupts[PORT_COUNT];
static intr_handle_t waiting_interrupt;

// The program's [Interrupt(Event.Uart)] method's entry; none in a program without one
extern void CHIPSHARP_UART_EVENT(void) __attribute__((weak));

static uart_dev_t *uart_of(int port)
{
    return UART_LL_GET_HW(port);
}

static int source_of(int port)
{
    return port == 0 ? ETS_UART0_INTR_SOURCE : port == 1 ? ETS_UART1_INTR_SOURCE : ETS_UART2_INTR_SOURCE;
}

static inline void software_interrupt_set(void)
{
    __asm__ volatile("wsr %0, INTSET\n\trsync" : : "r"(SOFTWARE_INTERRUPT_BIT) : "memory");
}

static inline void software_interrupt_clear(void)
{
    __asm__ volatile("wsr %0, INTCLEAR\n\trsync" : : "r"(SOFTWARE_INTERRUPT_BIT) : "memory");
}

// ---- Receiving ---------------------------------------------------------------------------------------------------

// Takes what the port's FIFO holds into its buffer, and clears its interrupts. Interrupts are off (this is a handler, or
// called from one).
static void receive(int port)
{
    uart_dev_t *uart = uart_of(port);
    struct port *p = &ports[port];
    for (;;)
    {
        while (uart_ll_get_rxfifo_len(uart) != 0)
        {
            uint8_t value;
            uart_ll_read_rxfifo(uart, &value, 1);
            if (p->head - p->tail < BUFFER_SIZE)
            {
                p->bytes[p->head % BUFFER_SIZE] = value;
                p->head++;
            }
        }

        // a clear while the FIFO still held enough raises the interrupt again at once: clear, then look once more
        uart_ll_clr_intsts_mask(uart, RECEIVE_INTERRUPTS);
        if (uart_ll_get_rxfifo_len(uart) == 0)
        {
            break;
        }
    }

    if (port == 0)
    {
        chipsharp_espidf_console_received(); // Console.Read takes port 0's bytes too
    }
}

// A port's interrupt: its bytes into its buffer, then, while the program watches it, the program's method
static void port_interrupt(void *argument)
{
    int port = (int)(intptr_t)argument;
    receive(port);
    if (ports[port].watched && CHIPSHARP_UART_EVENT != NULL)
    {
        chipsharp_espidf_run_event(CHIPSHARP_UART_EVENT);
    }
}

// The software interrupt: bytes were waiting when Watch was called
static void bytes_waiting(void *argument)
{
    (void)argument;
    if (CHIPSHARP_UART_EVENT != NULL)
    {
        chipsharp_espidf_run_event(CHIPSHARP_UART_EVENT);
    }
    else
    {
        software_interrupt_clear();
    }
}

// The interrupt entry of [Interrupt(Event.Uart)] calls this before the method (the target's "interrupts.uart.clear").
void chipsharp_clear_uart_event(void)
{
    software_interrupt_clear();
    for (int port = 0; port < PORT_COUNT; port++)
    {
        if (ports[port].open && ports[port].watched)
        {
            receive(port);
        }
    }
}

// The program failed: none of the uart event's interrupts runs its method again (chipsharp_halt_failure)
static void events_off(void)
{
    for (int port = 0; port < PORT_COUNT; port++)
    {
        if (port_interrupts[port] != NULL)
        {
            esp_intr_disable(port_interrupts[port]);
        }
    }

    if (waiting_interrupt != NULL)
    {
        esp_intr_disable(waiting_interrupt);
    }

    software_interrupt_clear();
}

// The next byte of the port's buffer, or -1, with this core's interrupts off for the moment it takes, as the program's
// main code and its [Interrupt(Event.Uart)] method may both read
static chipsharp_i32 take(int port)
{
    struct port *p = &ports[port];
    unsigned int ps = espidf_interrupts_off();
    chipsharp_i32 value = -1;
    if (p->head != p->tail)
    {
        value = p->bytes[p->tail % BUFFER_SIZE];
        p->tail++;
    }

    espidf_interrupts_back(ps);
    return value;
}

// Console.Read's way to port 0's buffer, once the program has the port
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

    if (!espidf_is_pin(tx) || !espidf_is_pin(rx) || tx == rx)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} and GPIO {1} cannot be UART{2}'s TX and RX: they are "
            "two of GPIO0 to GPIO21 and GPIO26 to GPIO48. (Parameter 'tx')", tx, rx, port, 0);
    }
}

// The pad on UART0's own function (IO MUX function 0: soc/esp32s3/include/soc/io_mux_reg.h FUNC_U0TXD_U0TXD and
// FUNC_U0RXD_U0RXD), its input on (and, for RX, its pull-up, as the reset leaves it); its other pulls as they are
static void select_uart0(int pin, int pull_up)
{
    gpio_ll_func_sel(&GPIO, (uint8_t)pin, 0);
    gpio_ll_input_enable(&GPIO, (uint32_t)pin);
    if (pull_up)
    {
        gpio_ll_pullup_en(&GPIO, (uint32_t)pin);
    }
}

// The port's clock on and its controller through a reset, the core held in reset meanwhile (hal/uart_ll.h
// uart_ll_reset_register for the S3: "enable core reset before enabling uart module clock to prevent uart output garbage
// value"), under ESP-IDF's lock of the shared clock and reset registers; UART0, the console's, is left running.
static void reset_port(int port)
{
    if (port == 0)
    {
        return;
    }

    PERIPH_RCC_ATOMIC()
    {
        uart_ll_enable_bus_clock(port, true);
        uart_ll_reset_register(port);
    }
}

// The port's interrupt on the program's core (allocated by the first Open, from the program's task: esp_intr_alloc takes
// the core that calls it), and its receive interrupts on
static void listen(int port)
{
    if (port_interrupts[port] == NULL)
    {
        if (port == 0)
        {
            chipsharp_espidf_console_uart0_taken(take0); // the console's own UART0 interrupt, if it had one, freed first
        }

        if (esp_intr_alloc(source_of(port), ESP_INTR_FLAG_LEVEL1 | ESP_INTR_FLAG_INTRDISABLED, port_interrupt,
                (void *)(intptr_t)port, &port_interrupts[port]) != ESP_OK)
        {
            port_interrupts[port] = NULL;
        }
    }

    uart_dev_t *uart = uart_of(port);
    unsigned int ps = espidf_interrupts_off();
    uart_ll_clr_intsts_mask(uart, UINT32_MAX);
    uart_ll_ena_intr_mask(uart, RECEIVE_INTERRUPTS);
    if (port_interrupts[port] != NULL)
    {
        esp_intr_enable(port_interrupts[port]);
    }

    chipsharp_espidf_events_off = events_off;
    espidf_interrupts_back(ps);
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

    // what the port is still sending goes out first, at the old speed (a port whose clock is off sends nothing); then the
    // port starts afresh
    uart_dev_t *uart = uart_of(port);
    if (uart_ll_is_enabled((uint32_t)port))
    {
        while (!uart_ll_is_tx_idle(uart))
        {
        }
    }

    unsigned int ps = espidf_interrupts_off();
    uart->int_ena.val = 0;
    espidf_interrupts_back(ps);
    reset_port(port);

    // the speed: the crystal over a whole number, so that the baud divider (in sixteenths) fits its 12 bits
    unsigned int sclk_divider = (ESPIDF_XTAL_HZ / (unsigned int)baud + MAX_BAUD_DIVIDER - 1u) / MAX_BAUD_DIVIDER;
    if (sclk_divider < 1u)
    {
        sclk_divider = 1u;
    }

    unsigned int sixteenths = (unsigned int)(((unsigned long long)ESPIDF_XTAL_HZ << 4)
        / ((unsigned long long)baud * sclk_divider));
    uart_clk_conf_reg_t clock = { .val = 0 };
    clock.sclk_sel = 3; // XTAL_CLK
    clock.sclk_div_num = sclk_divider - 1u;
    clock.sclk_en = 1;
    clock.tx_sclk_en = 1;
    clock.rx_sclk_en = 1;
    uart->clk_conf.val = clock.val;
    uart_clkdiv_reg_t divider = { .val = 0 };
    divider.clkdiv = sixteenths >> 4;
    divider.clkdiv_frag = sixteenths & 15u;
    uart->clkdiv.val = divider.val;

    // 8 data bits (BIT_NUM 3), no parity, one stop bit (STOP_BIT_NUM 1), no loopback, flow control or autobaud; the FIFOs
    // emptied
    uart_conf0_reg_t conf0 = { .val = uart->conf0.val };
    conf0.parity_en = 0;
    conf0.bit_num = 3;
    conf0.stop_bit_num = 1;
    conf0.loopback = 0;
    conf0.tx_flow_en = 0;
    conf0.autobaud_en = 0;
    conf0.rxfifo_rst = 1;
    conf0.txfifo_rst = 1;
    uart->conf0.val = conf0.val;
    conf0.rxfifo_rst = 0;
    conf0.txfifo_rst = 0;
    uart->conf0.val = conf0.val;
    uart_conf1_reg_t conf1 = { .val = uart->conf1.val };
    conf1.rxfifo_full_thrhd = RECEIVE_THRESHOLD;
    conf1.rx_flow_en = 0;
    conf1.rx_tout_en = 1;
    uart->conf1.val = conf1.val;
    uart_mem_conf_reg_t memory = { .val = uart->mem_conf.val };
    memory.rx_tout_thrhd = RECEIVE_TIMEOUT_BITS;
    uart->mem_conf.val = memory.val;

    if (port == 0)
    {
        select_uart0(tx, 0);
        select_uart0(rx, 1);
    }
    else
    {
        unsigned int signal = port == 1 ? U1TXD_OUT_IDX : U2TXD_OUT_IDX; // and U1RXD_IN_IDX, U2RXD_IN_IDX: the same numbers
        espidf_pad(tx, 0);
        espidf_open_drain(tx, 0);
        gpio_ll_output_enable(&GPIO, (uint32_t)tx);
        espidf_connect_output(tx, signal);
        espidf_pad(rx, 1);
        espidf_connect_input(rx, port == 1 ? U1RXD_IN_IDX : U2RXD_IN_IDX);
    }

    ps = espidf_interrupts_off();
    struct port *p = &ports[port];
    p->head = 0;
    p->tail = 0;
    p->open = 1;
    espidf_interrupts_back(ps);
    listen(port);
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
    uart_dev_t *uart = uart_of(port);
    while (uart->status.txfifo_cnt >= TX_FIFO_BYTES - 1u)
    {
    }

    uint8_t byte = (uint8_t)value;
    uart_ll_write_txfifo(uart, &byte, 1);
}

// The next byte in the buffer, or -1.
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
    if (waiting_interrupt == NULL
        && esp_intr_alloc(ETS_INTERNAL_SW0_INTR_SOURCE, ESP_INTR_FLAG_LEVEL1, bytes_waiting, NULL, &waiting_interrupt) != ESP_OK)
    {
        waiting_interrupt = NULL;
    }

    unsigned int ps = espidf_interrupts_off();
    p->watched = 1;
    if (p->head != p->tail && waiting_interrupt != NULL)
    {
        software_interrupt_set(); // bytes are waiting: the method runs at once
    }

    espidf_interrupts_back(ps);
}

void ChipSharp_Runtime_UartUnwatch(chipsharp_i32 port)
{
    struct port *p = open_port(port);
    unsigned int ps = espidf_interrupts_off();
    p->watched = 0;
    unsigned int any = 0;
    for (int other = 0; other < PORT_COUNT; other++)
    {
        any |= ports[other].watched;
    }

    if (!any)
    {
        software_interrupt_clear();
    }

    espidf_interrupts_back(ps);
}
