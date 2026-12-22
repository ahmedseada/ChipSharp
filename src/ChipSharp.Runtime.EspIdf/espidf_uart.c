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
//
// The classic ESP32 (Wi-Fi wave 2, piece E2b): the freestanding esp32 runtime's esp32_uart.c on ESP-IDF, its parts under
// CONFIG_IDF_TARGET_ESP32 below, the S3's as they were. Port 0 is UART0 on its IO MUX pins GPIO1 (TX) and GPIO3 (RX),
// function 0 (U0TXD, U0RXD), U0RXD read from the IO MUX (its GPIO_FUNC14_IN_SEL_CFG 0), shared with the console as on the
// S3; ports 1 and 2 through the GPIO matrix (U1TXD and U1RXD 17, U2TXD and U2RXD 198: soc/esp32/include/soc/
// gpio_sig_map.h), TX any pin that can drive, RX any pin but TX, both without a pull (esp32_uart.c). The speed: the APB, 80
// MHz under ESP-IDF (espidf_peripherals.h), over CLKDIV + CLKDIV_FRAG / 16 (20 bits and 4; CONF0's TICK_REF_ALWAYS_ON 1),
// as uart_ll_set_baudrate works it out, so the same 39 to 5000000 baud as the freestanding build's 40 MHz APB: below 77
// baud, where the APB's divider no longer fits its 20 bits, the port counts REF_TICK's 1 MHz instead (TICK_REF_ALWAYS_ON
// 0: soc/esp32/include/soc/soc.h REF_CLK_FREQ; ESP-IDF's UART_SCLK_REF_TICK). The receive interrupts as esp32_uart.c's: more
// than 16 bytes in the FIFO, the line quiet for 2 x 8 bit times (RX_TOUT_THRHD 2), the FIFO overflowed. The FIFO is read
// and the counts of STATUS are read with this core's interrupts off (ESP32 errata CPU-3.21 and UART-3.17, as
// espidf_xtensa.c's uart_receive reads UART0's; ESP-IDF's esp32 uart_ll.h reads the FIFO through its DPORT address and
// writes it through its AHB one, errata CPU-3.3); the RX FIFO is emptied by reading it (uart_ll_rxfifo_rst: "we can not use
// `rxfifo_rst` to reset the hw rxfifo"). Open again on other pins gives the old ones back as inputs. Uart.Close and
// Uart.DetectBaud ("uartControl") as esp32_uart.c has them, at the end of this file: the ESP32's ESP-IDF build has them in
// every program (its glue has chipsharp_uart_control.h: EspIdfXtensaRuntime.Glue), the link drops them where nothing
// calls them.
//
// The RISC-V chips (Wi-Fi wave 2's D2: the runtime "espidf-riscv", espidf_riscv.c): the freestanding esp32c3_uart.c,
// esp32c6_uart.c and esp32c5_uart.c on ESP-IDF, their parts under CONFIG_IDF_TARGET_ARCH_RISCV below, the S3's and the
// ESP32's as they were. One port, as the freestanding builds have: UART0 on its IO MUX pins (function 0: U0TXD and U0RXD,
// soc/<chip>/include/soc/uart_pins.h, the C3's GPIO 21 and 20, the C6's 16 and 17, the C5's 11 and 12), ESP-IDF's console's
// port, shared with the console as on the S3. The speed from the crystal (40 MHz, the C5's 48: espidf_peripherals.h) over
// SCLK_DIV_NUM + 1 and the 12-bit divider with its sixteenths, the freestanding builds' numbers: 100 to 2500000 baud on the
// C3, 3000000 on the C6 and the C5; written through ESP-IDF's LL (uart_ll_set_sclk, uart_ll_set_baudrate, whose sums are the
// freestanding ones: "sclk_div = DIV_UP(sclk_freq, max_div * baud)", "clk_div = (sclk_freq << 4) / (baud * sclk_div)"),
// since the C6's and the C5's function clock is PCR's (PCR_UARTn_SCLK_CONF) and their configuration reaches the UART's
// core only through uart_ll_update. The bytes that waited at Uart.Watch run the method through the software interrupt
// FROM_CPU_INTR1 (ETS_FROM_CPU_INTR1_SOURCE: the C3's SYSTEM_CPU_INTR_FROM_CPU_1_REG, the C6's and C5's
// INTPRI_CPU_INTR_FROM_CPU_1_REG), a second core's yield, which ESP-IDF on a chip of one core leaves unused (its
// crosscore_int.c allocates FROM_CPU_INTR0 alone there), as the freestanding builds use FROM_CPU_INTR0.

#include <stdint.h>
#include "sdkconfig.h"
#include "esp_intr_alloc.h"
#include "esp_private/periph_ctrl.h"
#include "soc/interrupts.h"
#include "soc/gpio_sig_map.h"
#include "hal/uart_ll.h"
#include "espidf_peripherals.h"
#if CONFIG_IDF_TARGET_ARCH_RISCV
#include "espidf_riscv_target.h"
#include "soc/uart_pins.h"
#if CONFIG_IDF_TARGET_ESP32C3
#include "soc/system_reg.h"
#else
#include "soc/intpri_reg.h"
#endif
#else
#include "espidf_xtensa_target.h"
#endif
#if CONFIG_IDF_TARGET_ESP32
#include "soc/soc.h"
#include "soc/uart_reg.h"
#endif

#if CONFIG_IDF_TARGET_ARCH_RISCV
#define PORT_COUNT 1
#else
#define PORT_COUNT 3
#endif
#if CONFIG_IDF_TARGET_ESP32
// UART0's IO MUX pins and function (U0TXD, U0RXD: function 0 of GPIO1 and GPIO3)
#define UART0_TX_PIN 1
#define UART0_RX_PIN 3
#define UART0_IO_MUX_FUNCTION 0u

#define BAUD_MIN 39
#define BAUD_MAX 5000000
#define MAX_BAUD_DIVIDER UART_CLKDIV_V     // CLKDIV's 20 bits
#define REF_TICK_HZ ((unsigned int)REF_CLK_FREQ)

// RX_TOUT_THRHD in 8 bit times (the APB), and with REF_TICK (uart_ll_set_rx_tout: 8 times the bits then, at most 127)
#define RECEIVE_TIMEOUT 2u
#define RECEIVE_TIMEOUT_REF_TICK 127u
#define TXFIFO_EMPTY_THRESHOLD 0x60u      // CONF1's TXFIFO_EMPTY_THRHD, as esp32_uart.c sets it
#elif CONFIG_IDF_TARGET_ARCH_RISCV
#define CHIPSHARP_UART_STRINGIFY(x) #x
#define CHIPSHARP_UART_STRING(x) CHIPSHARP_UART_STRINGIFY(x)
// UART0's IO MUX pins (soc/uart_pins.h), and the freestanding builds' speeds (esp32c3_uart.c's BAUD_MAX 2500000, the
// C6's and the C5's 3000000: their chip files' "uart.baud")
#define UART0_TX_PIN U0TXD_GPIO_NUM
#define UART0_RX_PIN U0RXD_GPIO_NUM
#define BAUD_MIN 100
#if CONFIG_IDF_TARGET_ESP32C3
#define BAUD_MAX 2500000
#else
#define BAUD_MAX 3000000
#endif
#else
#define UART0_TX_PIN 43
#define UART0_RX_PIN 44

#define BAUD_MIN 100
#define BAUD_MAX 2500000
#define MAX_BAUD_DIVIDER 4095u
#endif

// The interrupts: 16 bytes in the FIFO, or 10 bits of quiet with bytes in it; a FIFO that overflowed
#define RECEIVE_THRESHOLD 16u
#define RECEIVE_TIMEOUT_BITS 10u
#define RECEIVE_INTERRUPTS (UART_INTR_RXFIFO_FULL | UART_INTR_RXFIFO_TOUT | UART_INTR_RXFIFO_OVF)

// The TX FIFO's 128 bytes (soc_caps.h SOC_UART_FIFO_LEN)
#define TX_FIFO_BYTES 128u

// Bytes received and not read yet, per port; a power of two.
#define BUFFER_SIZE 256u

#if CONFIG_IDF_TARGET_ARCH_RISCV
// The software interrupt FROM_CPU_INTR1 (above): its source, and its register, which holds it raised while bit 0 is set
#define SOFTWARE_INTERRUPT_SOURCE ETS_FROM_CPU_INTR1_SOURCE
#if CONFIG_IDF_TARGET_ESP32C3
#define SOFTWARE_INTERRUPT_REG SYSTEM_CPU_INTR_FROM_CPU_1_REG
#else
#define SOFTWARE_INTERRUPT_REG INTPRI_CPU_INTR_FROM_CPU_1_REG
#endif
#else
// The core's software interrupt 0: internal interrupt 7 (intr_alloc.c ETS_INTERNAL_SW0_INTR_NO; core-isa.h's
// XCHAL_INT7_TYPE XTHAL_INTTYPE_SOFTWARE, XCHAL_INT7_LEVEL 1)
#define SOFTWARE_INTERRUPT_SOURCE ETS_INTERNAL_SW0_INTR_SOURCE
#define SOFTWARE_INTERRUPT_BIT (1u << 7)
#endif

struct port
{
    // Bytes received, counted since Open: the interrupt adds at head, the program takes at tail, each wrapping round the
    // buffer; head - tail are waiting.
    volatile unsigned int head;
    volatile unsigned int tail;
    volatile unsigned int watched;
    unsigned int open;
#if CONFIG_IDF_TARGET_ESP32
    signed char tx; // the pins, while it is open
    signed char rx;
#endif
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

#if CONFIG_IDF_TARGET_ARCH_RISCV
static int source_of(int port)
{
    (void)port;
    return ETS_UART0_INTR_SOURCE;
}

static inline void software_interrupt_set(void)
{
    *(volatile uint32_t *)SOFTWARE_INTERRUPT_REG = 1u;
}

static inline void software_interrupt_clear(void)
{
    *(volatile uint32_t *)SOFTWARE_INTERRUPT_REG = 0u;
}
#else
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
#endif

// ---- Receiving ---------------------------------------------------------------------------------------------------

// Takes what the port's FIFO holds into its buffer, and clears its interrupts. Interrupts are off (this is a handler, or
// called from one).
static void receive(int port)
{
    uart_dev_t *uart = uart_of(port);
    struct port *p = &ports[port];
#if CONFIG_IDF_TARGET_ESP32
    // the FIFO and its count read with this core's interrupts off, the level-2 and level-3 ones too (FreeRTOS's tick):
    // errata CPU-3.21, UART-3.17 (above)
    unsigned int ps = espidf_interrupts_off();
#endif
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

#if CONFIG_IDF_TARGET_ESP32
    espidf_interrupts_back(ps);
#endif
    if (port == 0)
    {
        chipsharp_espidf_console_received(); // Console.Read takes port 0's bytes too
    }
}

#if CHIPSHARP_UART_EVENT_NO_CLEAR
void chipsharp_clear_uart_event(void);
#endif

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
#if CHIPSHARP_UART_EVENT_NO_CLEAR
        // the entry runs no clear function (the ESP32's table names none: espidf_xtensa_target.h): cleared here first
        chipsharp_clear_uart_event();
#endif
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

#if CONFIG_IDF_TARGET_ESP32
// The freestanding esp32 runtime's checks and messages (esp32_uart.c)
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

    if (!espidf_is_output_pin(tx))
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} cannot be UART{1}'s TX: it is any pin that can "
            "drive, GPIO 0-19, 21-23, 25-27, 32 or 33. (Parameter 'tx')", tx, port, 0, 0);
    }

    if (!espidf_is_pin(rx) || rx == tx)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} cannot be UART{1}'s RX: it is any pin of GPIO 0-19, "
            "21-23, 25-27 or 32-39 but its TX. (Parameter 'rx')", rx, port, 0, 0);
    }
}
#elif CONFIG_IDF_TARGET_ARCH_RISCV
// The freestanding RISC-V runtimes' checks and messages (esp32c3_uart.c, esp32c6_uart.c, esp32c5_uart.c): one port, UART0,
// on its two pins
static void check_port(chipsharp_i32 port)
{
    if (port < 0 || port >= PORT_COUNT)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: The " ESPIDF_CHIP_NAME " has one UART for programs, "
            "UART0; there is no UART{0}. (Parameter 'port')", port, 0, 0, 0);
    }
}

static void check_pins(chipsharp_i32 port, chipsharp_i32 tx, chipsharp_i32 rx)
{
    (void)port;
    if (tx != UART0_TX_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} cannot be UART0's TX: on the " ESPIDF_CHIP_NAME " it "
            "is GPIO " CHIPSHARP_UART_STRING(UART0_TX_PIN) ". (Parameter 'tx')", tx, 0, 0, 0);
    }

    if (rx != UART0_RX_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} cannot be UART0's RX: on the " ESPIDF_CHIP_NAME " it "
            "is GPIO " CHIPSHARP_UART_STRING(UART0_RX_PIN) ". (Parameter 'rx')", rx, 0, 0, 0);
    }
}
#else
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
#endif

#if !CONFIG_IDF_TARGET_ESP32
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
#endif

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

#if CONFIG_IDF_TARGET_ESP32
// The ESP32's UARTn signal, the TX output's and the RX input's the same number (gpio_sig_map.h: U0TXD_OUT_IDX and
// U0RXD_IN_IDX 14, U1 17, U2 198)
static unsigned int signal_of(int port)
{
    return port == 0 ? U0RXD_IN_IDX : port == 1 ? U1RXD_IN_IDX : U2RXD_IN_IDX;
}

// STATUS's TX count, read with this core's interrupts off (above)
static unsigned int tx_count(uart_dev_t *uart)
{
    unsigned int ps = espidf_interrupts_off();
    unsigned int count = uart->status.txfifo_cnt;
    espidf_interrupts_back(ps);
    return count;
}

// What the port sends goes out: its TX FIFO empty and its transmitter idle (STATUS's TXFIFO_CNT and ST_UTX_OUT 0)
static void sent(uart_dev_t *uart)
{
    for (;;)
    {
        unsigned int ps = espidf_interrupts_off();
        int idle = uart_ll_is_tx_idle(uart);
        espidf_interrupts_back(ps);
        if (idle)
        {
            return;
        }
    }
}

// The RX FIFO read empty (uart_ll_rxfifo_rst: the hardware's reset does not), with this core's interrupts off
static void drain(uart_dev_t *uart)
{
    unsigned int ps = espidf_interrupts_off();
    uart_ll_rxfifo_rst(uart);
    espidf_interrupts_back(ps);
}

// The port's pins taken back from the matrix: the simple GPIO output on TX again, RX no longer the signal's (its
// GPIO_FUNCn_IN_SEL_CFG 0, as after reset), both inputs with no pull (Pin.Input). UART0's stay its own.
static void release_pins(int port)
{
    struct port *p = &ports[port];
    if (port == 0 || !p->open)
    {
        return;
    }

    GPIO.func_out_sel_cfg[p->tx].val = SIG_GPIO_OUT_IDX;
    GPIO.func_in_sel_cfg[signal_of(port)].val = 0;
    ChipSharp_Runtime_PinInput(p->tx);
    ChipSharp_Runtime_PinInput(p->rx);
}

// UART0's pads its own IO MUX function again (Pin on GPIO1 or GPIO3 makes them GPIOs), their inputs on, no pull, U0RXD
// read from the IO MUX (not the matrix), as esp32_uart.c's select_uart0
static void select_uart0(void)
{
    espidf_pad(UART0_TX_PIN, 0);
    gpio_ll_func_sel(&GPIO, UART0_TX_PIN, UART0_IO_MUX_FUNCTION);
    espidf_pad(UART0_RX_PIN, 0);
    gpio_ll_func_sel(&GPIO, UART0_RX_PIN, UART0_IO_MUX_FUNCTION);
    GPIO.func_in_sel_cfg[U0RXD_IN_IDX].val = 0;
}

// The port at a speed of `sixteenths` of its clock a bit (CLKDIV and CLKDIV_FRAG), its clock the APB, or REF_TICK when
// ref_tick: 8 data bits, no parity, one stop bit, the receive thresholds (esp32_uart.c's CONF0 and CONF1)
static void set_speed(uart_dev_t *uart, unsigned int sixteenths, int ref_tick)
{
    uart->clk_div.val = ((sixteenths >> 4) << UART_CLKDIV_S) | ((sixteenths & 15u) << UART_CLKDIV_FRAG_S);
    uart->conf0.val = (ref_tick ? 0u : UART_TICK_REF_ALWAYS_ON) | (3u << UART_BIT_NUM_S) | (1u << UART_STOP_BIT_NUM_S);
    uart->conf1.val = (RECEIVE_THRESHOLD << UART_RXFIFO_FULL_THRHD_S) | (TXFIFO_EMPTY_THRESHOLD << UART_TXFIFO_EMPTY_THRHD_S)
        | ((ref_tick ? RECEIVE_TIMEOUT_REF_TICK : RECEIVE_TIMEOUT) << UART_RX_TOUT_THRHD_S) | UART_RX_TOUT_EN;
}

void ChipSharp_Runtime_UartOpen(chipsharp_i32 port, chipsharp_i32 tx, chipsharp_i32 rx, chipsharp_i32 baud)
{
    check_port(port);
    check_pins(port, tx, rx);
    if (baud < BAUD_MIN || baud > BAUD_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: UART{0} cannot run at {1} baud: the ESP32's UARTs "
            "run at 39 to 5000000 baud. (Parameter 'baud')", port, baud, 0, 0);
    }

    // what the port is still sending goes out first, at the old speed (a port whose clock is off sends nothing); then the
    // port starts afresh, on its new pins
    uart_dev_t *uart = uart_of(port);
    if (uart_ll_is_enabled((uint32_t)port))
    {
        sent(uart);
    }

    unsigned int ps = espidf_interrupts_off();
    uart->int_ena.val = 0;
    release_pins(port);
    espidf_interrupts_back(ps);
    reset_port(port);

    // the speed: the APB over the divider (uart_ll_set_baudrate), or REF_TICK's 1 MHz where it no longer fits
    unsigned int sixteenths = (unsigned int)(((unsigned long long)ESPIDF_APB_HZ << 4) / (unsigned int)baud);
    int ref_tick = (sixteenths >> 4) > MAX_BAUD_DIVIDER;
    if (ref_tick)
    {
        sixteenths = (unsigned int)(((unsigned long long)REF_TICK_HZ << 4) / (unsigned int)baud);
    }

    uart->int_ena.val = 0;
    set_speed(uart, sixteenths, ref_tick);
    drain(uart);

    // the pins: UART0's IO MUX ones; UART1's and UART2's through the matrix, TX driven by the port's signal, RX read by it
    ps = espidf_interrupts_off();
    if (port == 0)
    {
        select_uart0();
    }
    else
    {
        espidf_pad(rx, 0);
        espidf_connect_input(rx, signal_of(port));
        espidf_pad(tx, 0);
        espidf_open_drain(tx, 0);
        espidf_connect_output(tx, signal_of(port));
        gpio_ll_output_enable(&GPIO, (uint32_t)tx);
    }

    struct port *p = &ports[port];
    p->head = 0;
    p->tail = 0;
    p->tx = (signed char)tx;
    p->rx = (signed char)rx;
    p->open = 1;
    espidf_interrupts_back(ps);
    listen(port);
}
#elif CONFIG_IDF_TARGET_ARCH_RISCV
// The RISC-V chips' Open (UART0 alone): the S3's steps through ESP-IDF's LL, whose register layouts differ on the three
// (the C6's and the C5's clock in PCR, their conf registers synced into the core by uart_ll_update)
void ChipSharp_Runtime_UartOpen(chipsharp_i32 port, chipsharp_i32 tx, chipsharp_i32 rx, chipsharp_i32 baud)
{
    check_port(port);
    check_pins(port, tx, rx);
    if (baud < BAUD_MIN || baud > BAUD_MAX)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: UART{0} cannot run at {1} baud: the " ESPIDF_CHIP_NAME
            "'s UART runs at 100 to " CHIPSHARP_UART_STRING(BAUD_MAX) " baud. (Parameter 'baud')", port, baud, 0, 0);
    }

    // what the port is still sending goes out first, at the old speed; then the port starts afresh (UART0, the console's,
    // is never reset: reset_port)
    uart_dev_t *uart = uart_of(port);
    while (!uart_ll_is_tx_idle(uart))
    {
    }

    unsigned int ps = espidf_interrupts_off();
    uart_ll_disable_intr_mask(uart, UINT32_MAX);
    espidf_interrupts_back(ps);
    reset_port(port);

    // the speed: the crystal over a whole number, so that the baud divider (in sixteenths) fits its 12 bits
    uart_ll_set_sclk(uart, (soc_module_clk_t)UART_SCLK_XTAL);
    uart_ll_set_baudrate(uart, (uint32_t)baud, ESPIDF_XTAL_HZ);
    uart_ll_sclk_enable(uart);

    // 8 data bits, no parity, one stop bit, no loopback, flow control or autobaud; the FIFOs emptied
    uart_ll_set_mode_normal(uart);
    uart_ll_set_data_bit_num(uart, UART_DATA_8_BITS);
    uart_ll_set_parity(uart, UART_PARITY_DISABLE);
    uart_ll_set_stop_bits(uart, UART_STOP_BITS_1);
    uart_ll_set_loop_back(uart, false);
    uart_ll_set_hw_flow_ctrl(uart, UART_HW_FLOWCTRL_DISABLE, 0);
    uart_ll_set_autobaud_en(uart, false);
    uart_ll_set_rxfifo_full_thr(uart, RECEIVE_THRESHOLD);
    uart_ll_set_rx_tout(uart, RECEIVE_TIMEOUT_BITS);
#if !CONFIG_IDF_TARGET_ESP32C3
    uart_ll_update(uart);
#endif
    uart_ll_rxfifo_rst(uart);
    uart_ll_txfifo_rst(uart);

    select_uart0(tx, 0);
    select_uart0(rx, 1);

    ps = espidf_interrupts_off();
    struct port *p = &ports[port];
    p->head = 0;
    p->tail = 0;
    p->open = 1;
    espidf_interrupts_back(ps);
    listen(port);
}
#else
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
#endif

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
#if CONFIG_IDF_TARGET_ESP32
    while (tx_count(uart) >= TX_FIFO_BYTES - 1u)
#elif CONFIG_IDF_TARGET_ARCH_RISCV
    while (uart_ll_get_txfifo_len(uart) <= 1u) // the FIFO's room, as the S3's count of TX_FIFO_BYTES - 1 or more
#else
    while (uart->status.txfifo_cnt >= TX_FIFO_BYTES - 1u)
#endif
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
        && esp_intr_alloc(SOFTWARE_INTERRUPT_SOURCE, ESP_INTR_FLAG_LEVEL1, bytes_waiting, NULL, &waiting_interrupt) != ESP_OK)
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

// ---- Uart.Close and Uart.DetectBaud: the ESP32's -----------------------------------------------------------------------
//
// esp32_uart.c's, on ESP-IDF (that file says how each works and why), in a build whose glue has
// chipsharp_uart_control.h (the ESP32's, in every program: EspIdfXtensaRuntime.Glue); its timing on esp_timer's ticks (16
// a microsecond) and the autobaud counts in cycles of ESP-IDF's 80 MHz APB:
//
//   ChipSharp_Runtime_UartClose       what the port sends goes out first, then its interrupts off, its buffer emptied, not
//                                     watched. UART1 and UART2: their pins taken back from the matrix as inputs with no
//                                     pull (Pin.Input), the port's interrupt off (it stays allocated on this core for the
//                                     next Open) and its clock off (uart_ll_enable_bus_clock under ESP-IDF's lock), so it
//                                     sends nothing; the next Open takes it through a reset again. UART0 goes back to the
//                                     console as ESP-IDF set it up (115200 baud from the APB on GPIO1 and GPIO3): its
//                                     interrupt freed, and Console.Read reads its FIFO again (chipsharp_espidf_console_
//                                     uart0_taken with none: the console's own interrupt is allocated at its next wait).
//   ChipSharp_Runtime_UartDetectBaud  the UART's autobaud hardware (TRM v5, 19.3.4; uart_ll_set_autobaud_en,
//                                     uart_ll_get_low_pulse_cnt, uart_ll_get_high_pulse_cnt, uart_ll_get_rxd_edge_cnt):
//                                     the shortest low and high pulses in APB cycles less one, GLITCH_FILT 8 (pulses under
//                                     0.1 us not counted, as the freestanding build's 4 at its 40 MHz); the port then runs
//                                     at the bit found at once (CLKDIV's sixteenths 8 * (low + high)). Its accuracy: a
//                                     cycle of the 80 MHz APB a pulse, 0.15% at 115200 baud.

#if CONFIG_IDF_TARGET_ESP32 && __has_include("chipsharp_uart_control.h")
#pragma GCC diagnostic push
#pragma GCC diagnostic ignored "-Wunused-function" // chipsharp_uart_control.h's helpers of the chips without autobaud
#include "chipsharp_uart_control.h"
#pragma GCC diagnostic pop

#define PULSE_NONE UART_LOWPULSE_MIN_CNT        // a count's reset value: no pulse yet
#define AUTOBAUD_FILTER (8u << UART_GLITCH_FILT_S)
#define CYCLES_PER_TICK (ESPIDF_APB_HZ / (ESPIDF_TICKS_PER_MICROSECOND * 1000000u))

// A character at the slowest speed, ten bits, in APB cycles
#define SLOWEST_CHARACTER (10u * (ESPIDF_APB_HZ / CHIPSHARP_UART_SLOWEST_BAUD))

void ChipSharp_Runtime_UartClose(chipsharp_i32 port)
{
    check_port(port);
    struct port *p = &ports[port];
    if (!p->open)
    {
        return;
    }

    uart_dev_t *uart = uart_of(port);
    sent(uart);
    unsigned int ps = espidf_interrupts_off();
    uart->int_ena.val = 0;
    uart->int_clr.val = UART_LL_INTR_MASK;
    p->open = 0;
    p->watched = 0;
    p->head = 0;
    p->tail = 0;
    espidf_interrupts_back(ps);
    if (port == 0)
    {
        // the console's port again: 115200 baud from the APB (ESP-IDF's console: CONFIG_ESP_CONSOLE_UART_BAUDRATE, its
        // clock UART_SCLK_DEFAULT, the APB on the ESP32), 8N1
        uart->auto_baud.val = 0;
        set_speed(uart, (unsigned int)(((unsigned long long)ESPIDF_APB_HZ << 4) / CONFIG_ESP_CONSOLE_UART_BAUDRATE), 0);
        if (port_interrupts[0] != NULL)
        {
            esp_intr_free(port_interrupts[0]);
            port_interrupts[0] = NULL;
        }

        chipsharp_espidf_console_uart0_taken(NULL);
        return;
    }

    // the pins: TX's driver off before the simple GPIO output is selected on it (Pin.Input's order: no low glitch on the
    // line), RX no longer the signal's; the port's interrupt off and its clock off
    if (port_interrupts[port] != NULL)
    {
        esp_intr_disable(port_interrupts[port]);
    }

    GPIO.func_in_sel_cfg[signal_of(port)].val = 0;
    ChipSharp_Runtime_PinInput(p->tx);
    ChipSharp_Runtime_PinInput(p->rx);
    PERIPH_RCC_ATOMIC()
    {
        uart_ll_enable_bus_clock(port, false);
    }
}

// Twice the bit, in APB cycles, from the autobaud counts; 0 before a lone bit has passed.
static unsigned int bit_halves(uart_dev_t *uart)
{
    unsigned int low = uart->lowpulse.val & PULSE_NONE;
    unsigned int high = uart->highpulse.val & PULSE_NONE;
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

// The port at a speed of sixteenths of an APB cycle a bit, the character's bytes dropped. Interrupts are off.
static void restart(chipsharp_i32 port, unsigned int sixteenths)
{
    uart_dev_t *uart = uart_of(port);
    if (port == 0)
    {
        // UART0 is never reset (the console's): its receiver idle at the new speed (12 bits at most), then its FIFO read empty
        uart->auto_baud.val = 0;
        uart->conf0.val |= UART_TICK_REF_ALWAYS_ON; // the APB, should Open have taken REF_TICK for a slow speed
        uart->clk_div.val = ((sixteenths >> 4) << UART_CLKDIV_S) | ((sixteenths & 15u) << UART_CLKDIV_FRAG_S);
        unsigned long long until = espidf_ticks() + (unsigned long long)(12u * sixteenths / 16u / CYCLES_PER_TICK) + 1u;
        while (uart->status.st_urx_out != 0 && espidf_ticks() < until)
        {
        }
    }
    else
    {
        reset_port(port);
        uart->int_ena.val = 0;
        set_speed(uart, sixteenths, 0);
    }

    uart_ll_rxfifo_rst(uart);
    uart->int_clr.val = UART_LL_INTR_MASK;
    uart->int_ena.val = RECEIVE_INTERRUPTS;
    ports[port].head = 0;
    ports[port].tail = 0;
}

chipsharp_i32 ChipSharp_Runtime_UartDetectBaud(chipsharp_i32 port, chipsharp_i32 timeout)
{
    struct port *p = open_port(port);
    if (timeout <= 0)
    {
        return 0;
    }

    uart_dev_t *uart = uart_of(port);
    int rx = p->rx;
    unsigned long long limit = espidf_ticks() + (unsigned long long)(unsigned int)timeout * ESPIDF_TICKS_PER_MICROSECOND;
    sent(uart);

    // the port's receive interrupts held meanwhile: what the UART makes of the character at the old speed is never the
    // buffer's (nor a watched port's event); at the timeout they are on again
    uart->int_ena.val = 0;
    for (;;)
    {
        // the line idle (high), then the counts from zero (EN off clears them) and on, then the fall: the first edge
        while (gpio_ll_get_level(&GPIO, (uint32_t)rx) == 0)
        {
            if (espidf_ticks() >= limit)
            {
                uart->int_ena.val = RECEIVE_INTERRUPTS;
                return 0;
            }
        }

        uart->auto_baud.val = AUTOBAUD_FILTER;
        uart->auto_baud.val = AUTOBAUD_FILTER | UART_AUTOBAUD_EN;
        unsigned long long fall;
        for (;;)
        {
            fall = espidf_ticks();
            if ((uart->rxd_cnt.val & UART_RXD_EDGE_CNT) != 0)
            {
                break;
            }

            if (fall >= limit)
            {
                uart->auto_baud.val = 0;
                uart->int_ena.val = RECEIVE_INTERRUPTS;
                return 0;
            }
        }

        // the character's end: its tenth edge, or 9.5 bits after the fall
        unsigned int halves;
        for (;;)
        {
            unsigned int edges = uart->rxd_cnt.val & UART_RXD_EDGE_CNT;
            halves = bit_halves(uart);
            unsigned long long cycles = (espidf_ticks() - fall) * CYCLES_PER_TICK;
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
        if (halves != 0 && sixteenths >= 16u * (ESPIDF_APB_HZ / BAUD_MAX) && (sixteenths >> 4) <= MAX_BAUD_DIVIDER)
        {
            unsigned int ps = espidf_interrupts_off();
            restart(port, sixteenths);
            espidf_interrupts_back(ps);
            return chipsharp_uart_standard((2u * ESPIDF_APB_HZ + halves / 2u) / halves);
        }

        uart->auto_baud.val = 0;
        if (halves != 0)
        {
            uart->int_ena.val = RECEIVE_INTERRUPTS;
            return chipsharp_uart_standard((2u * ESPIDF_APB_HZ + halves / 2u) / halves); // a speed the port cannot run at
        }
    }
}
#endif
