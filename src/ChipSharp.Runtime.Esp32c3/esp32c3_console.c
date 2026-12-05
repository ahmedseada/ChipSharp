// ChipSharp runtime for the Espressif ESP32-C3: the console on UART0 (GPIO21 TX, GPIO20 RX, 115200 baud), for a target
// whose "consolePort" is "uart0" (Esp32c3Runtime builds this file in then, and the shared layer's console leaves the USB
// Serial/JTAG port alone: esp32c3_chip.h, ESP_CONSOLE_USB 0). The SuperMini's console is its USB-C port, the chip's USB
// Serial/JTAG ("consolePort" "usb", the default); UART0 is for a board with a USB-to-UART adapter on those pins, and for
// Espressif's QEMU, whose USB Serial/JTAG controller is a stub that reads 0 (its EP1_CONF never says the FIFO has room).
//
// Freestanding, like the shared layer's files. It is the S3's console UART (esp32s3_uart.c) on the C3's pins:
//
//   chipsharp_esp_uart_console_write    the bytes, once the TX FIFO (128 bytes) has room: at 115200 baud a byte takes
//                                       87 us on the line, so a long text waits for the line
//   chipsharp_esp_uart_console_receive  the next byte received, or -1; never waits
//   chipsharp_esp_uart_console_listen   the next byte wakes Console.Read: UART0's receive interrupts on (the source
//                                       UART0, routed to CPU line 22), whose handler turns them off again and ends the
//                                       wait (the bytes stay in the RX FIFO, 128 of them, for Read)
//   chipsharp_esp_uart_console_drain    waits until what was given has left the line, before the program stops
//
// The port is set up on its first use, the same whoever started the program: its clock the crystal (UART_CLK_CONF's
// SCLK_SEL 3, XTAL, 40 MHz, as the ROM leaves it: esp_rom_caps.h ESP_ROM_UART_CLK_IS_XTAL, "UART clock source is
// selected to XTAL in ROM"); the divider for 115200 baud as ESP-IDF's uart_ll_set_baudrate computes it (40 MHz * 16 /
// 115200 = 5555 sixteenths: CLKDIV 347, FRAG 3, 0.01 % fast); 8 data bits, no parity, one stop bit; the FIFOs emptied,
// once what the ROM was still sending has gone out at the speed it was sent; the pins on UART0's own IO MUX function 0
// (U0TXD, U0RXD), RX with its input and pull-up on, as the reset leaves them.
//
// UART0 is also ChipSharp.Hardware.Uart's port 0 (esp32c3_uart.c): once a program opens it, the port runs at the
// program's speed, the console writes there at that speed too (it does not set the port up again:
// chipsharp_c3_uart0_started), and what arrives goes to the port's buffer, from which the console reads too
// (chipsharp_c3_uart0_take, which Open sets: a pointer, so that a program without Uart links none of its code).

#include "chipsharp_hardware.h"
#include "esp32c3_chip.h"
#include "espressif.h"

#define TX_PIN ESP32C3_U0TXD_PIN
#define RX_PIN ESP32C3_U0RXD_PIN

// 40 MHz * 16 / 115200, as uart_ll_set_baudrate rounds it (down): 347 and 3/16
#define BAUD_SIXTEENTHS 5555u

// The receive interrupts: more than RECEIVE_THRESHOLD bytes in the FIFO, or the line quiet for RECEIVE_TIMEOUT_BITS bits'
// time with bytes in it (a single key typed)
#define RECEIVE_THRESHOLD 1u
#define RECEIVE_TIMEOUT_BITS 10u
#define RECEIVE_INTERRUPTS (UART0_INT_ENA_RXFIFO_FULL_INT_ENA_MASK | UART0_INT_ENA_RXFIFO_TOUT_INT_ENA_MASK)

// The TX FIFO's 128 bytes
#define TX_FIFO_BYTES 128u

// UART0 is set up, by the console or by Uart.Open(0, ...) (esp32c3_uart.c)
unsigned int chipsharp_c3_uart0_started;
static unsigned int uart_listening; // UART0's interrupt is routed to line 22 and enabled

// Set by Uart.Open(0, ...): the next byte of the port's buffer, or -1; the port's interrupt fills the buffer and ends the
// console's wait
chipsharp_i32 (*chipsharp_c3_uart0_take)(void);

static int tx_busy(void)
{
    return (UART0_STATUS & UART0_STATUS_TXFIFO_CNT_MASK) != 0 || (UART0_FSM_STATUS & UART0_FSM_STATUS_ST_UTX_OUT_MASK) != 0;
}

// The pad on UART0's own function (IO MUX function 0), its input on (and, for RX, its pull-up, as the reset leaves it).
static void select_uart(int pin, uint32_t more)
{
    ESP_IO_MUX(pin) = (ESP_IO_MUX(pin) & ~IO_MUX_GPIO0_MCU_SEL_MASK) | IO_MUX_GPIO0_MCU_SEL(0) | IO_MUX_GPIO0_FUN_IE_MASK | more;
}

static void uart_start(void)
{
    // what the port is still sending goes out first, at the speed it was sent
    while (tx_busy())
    {
    }

    UART0_CLK_CONF = (UART0_CLK_CONF & ~(UART0_CLK_CONF_SCLK_DIV_B_MASK | UART0_CLK_CONF_SCLK_DIV_A_MASK
            | UART0_CLK_CONF_SCLK_DIV_NUM_MASK | UART0_CLK_CONF_SCLK_SEL_MASK))
        | UART0_CLK_CONF_SCLK_SEL(3) | UART0_CLK_CONF_SCLK_EN_MASK | UART0_CLK_CONF_TX_SCLK_EN_MASK
        | UART0_CLK_CONF_RX_SCLK_EN_MASK;
    UART0_CLKDIV = UART0_CLKDIV_CLKDIV(BAUD_SIXTEENTHS >> 4) | UART0_CLKDIV_FRAG(BAUD_SIXTEENTHS & 15u);
    uint32_t conf0 = (UART0_CONF0 & ~(UART0_CONF0_PARITY_EN_MASK | UART0_CONF0_BIT_NUM_MASK | UART0_CONF0_STOP_BIT_NUM_MASK
            | UART0_CONF0_LOOPBACK_MASK | UART0_CONF0_TX_FLOW_EN_MASK | UART0_CONF0_AUTOBAUD_EN_MASK))
        | UART0_CONF0_BIT_NUM(3) | UART0_CONF0_STOP_BIT_NUM(1);
    UART0_CONF0 = conf0 | UART0_CONF0_RXFIFO_RST_MASK | UART0_CONF0_TXFIFO_RST_MASK;
    UART0_CONF0 = conf0;
    UART0_CONF1 = (UART0_CONF1 & ~UART0_CONF1_RXFIFO_FULL_THRHD_MASK) | UART0_CONF1_RXFIFO_FULL_THRHD(RECEIVE_THRESHOLD)
        | UART0_CONF1_RX_TOUT_EN_MASK;
    UART0_MEM_CONF = (UART0_MEM_CONF & ~UART0_MEM_CONF_RX_TOUT_THRHD_MASK) | UART0_MEM_CONF_RX_TOUT_THRHD(RECEIVE_TIMEOUT_BITS);
    UART0_INT_ENA = 0;
    UART0_INT_CLR = 0xffffffffu;
    select_uart(TX_PIN, 0);
    select_uart(RX_PIN, IO_MUX_GPIO0_FUN_WPU_MASK);
    chipsharp_c3_uart0_started = 1;
}

void chipsharp_esp_uart_console_write(const char *bytes, unsigned int count)
{
    if (!chipsharp_c3_uart0_started)
    {
        uart_start();
    }

    for (unsigned int i = 0; i < count; i++)
    {
        while (((UART0_STATUS & UART0_STATUS_TXFIFO_CNT_MASK) >> UART0_STATUS_TXFIFO_CNT_POS) >= TX_FIFO_BYTES - 1u)
        {
        }

        UART0_FIFO = (unsigned char)bytes[i];
    }
}

chipsharp_i32 chipsharp_esp_uart_console_receive(void)
{
    if (chipsharp_c3_uart0_take != 0)
    {
        return chipsharp_c3_uart0_take();
    }

    if (!chipsharp_c3_uart0_started)
    {
        uart_start();
    }

    if ((UART0_STATUS & UART0_STATUS_RXFIFO_CNT_MASK) != 0)
    {
        return (chipsharp_i32)(UART0_FIFO & 0xffu);
    }

    return -1;
}

// CPU line 22: a byte came. The interrupts go off again (the bytes stay in the FIFO, and a level interrupt would come
// again and again until Read takes them), and the console's wait ends.
void chipsharp_isr_irq22(void)
{
    UART0_INT_ENA &= ~RECEIVE_INTERRUPTS;
    UART0_INT_CLR = RECEIVE_INTERRUPTS;
    esp_wake(&chipsharp_esp_console_woken);
}

// The next byte wakes Console.Read. The caller looks at the FIFO again after this: a byte that came before the clear
// below is there, and one after it raises the interrupt. While the program has the port (Uart.Open), its own interrupt
// fills the buffer and wakes the console.
void chipsharp_esp_uart_console_listen(void)
{
    if (chipsharp_c3_uart0_take != 0)
    {
        return;
    }

    if (!chipsharp_c3_uart0_started)
    {
        uart_start();
    }

    if (!uart_listening)
    {
        esp_route(ESP32C3_IRQ_UART0, C3_LINE_CONSOLE_UART);
        esp_enable(C3_LINE_CONSOLE_UART);
        uart_listening = 1;
    }

    unsigned int enabled = esp_interrupts_off();
    UART0_INT_CLR = RECEIVE_INTERRUPTS;
    UART0_INT_ENA |= RECEIVE_INTERRUPTS;
    esp_interrupts_back(enabled);
}

// The program stops: what UART0 was given goes out on the line first (nothing, if the console never wrote).
void chipsharp_esp_uart_console_drain(void)
{
    if (chipsharp_c3_uart0_started)
    {
        while (tx_busy())
        {
        }
    }
}
