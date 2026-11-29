// ChipSharp runtime for the Espressif ESP32-S3: UART0 as the console's second port, the devkit's "UART" Micro-USB port (a
// CP2102N USB-to-UART bridge on GPIO43 TX and GPIO44 RX, through which esptool flashes the board).
//
// Freestanding, like the shared layer's files. The console writes to both ports, the USB Serial/JTAG one and this
// (espressif_usb_console.c), and Console.Read reads whichever has a byte first: whichever Micro-USB port a PC is on, its
// terminal shows the program's text. It is what ESP-IDF does on the S3 by default (esp_system's Kconfig:
// ESP_CONSOLE_UART_DEFAULT, UART0 at 115200 baud, the console; ESP_CONSOLE_SECONDARY_USB_SERIAL_JTAG, the USB port its
// secondary output), and what the ROM does with its own messages. The C5's console is its USB port alone, as the C5 has
// one UART for programs (esp32c5_uart.c); the S3 has three (soc_caps.h SOC_UART_NUM 3), and its UART1 and UART2 reach
// any pin through the GPIO matrix.
//
//   chipsharp_esp_uart_console_write    the bytes, once the TX FIFO (128 bytes) has room: at 115200 baud a byte takes
//                                       87 us on the line, so a long text waits for the line
//   chipsharp_esp_uart_console_receive  the next byte received, or -1; never waits
//   chipsharp_esp_uart_console_listen   the next byte wakes Console.Read: UART0's receive interrupts on (the source
//                                       UART0, routed to the core's interrupt 8), whose handler turns them off again
//                                       and ends the wait (the bytes stay in the RX FIFO, 128 of them, for Read)
//   chipsharp_esp_uart_console_drain    waits until what was given has left the line, before the program stops
//
// The port is set up on its first use, the same whoever started the program: its clock the crystal (UART_CLK_CONF's
// SCLK_SEL 3, XTAL_CLK, 40 MHz, as the ROM leaves it: esp_rom_caps.h ESP_ROM_UART_CLK_IS_XTAL, "UART clock source is
// selected to XTAL in ROM"), so its speed does not depend on the CPU's clock, which ESP-IDF's bootloader changes; the
// divider for 115200 baud as ESP-IDF's uart_ll_set_baudrate computes it (40 MHz * 16 / 115200 = 5555 sixteenths:
// CLKDIV 347, FRAG 3, 0.01 % fast); 8 data bits, no parity, one stop bit; the FIFOs emptied, once what the ROM (or the
// bootloader) was still sending has gone out at the speed it was sent; the pins on UART0's own IO MUX function 0
// (U0TXD, U0RXD), RX with its input and pull-up on, as the reset leaves them. The registers are the S3's (UART_CLK_CONF
// in the UART, its CLKDIV, CONF0 and CONF1, RX_TOUT_THRHD in MEM_CONF); no register needs UART_REG_UPDATE (ESP-IDF's
// uart_ll.h for the S3 has none).
//
// UART0 is also ChipSharp.Hardware.Uart's port 0 (esp32s3_serial.c), as the Pico's UART0 is its console's and its Uart's:
// once a program opens it, the port runs at the program's speed, the console writes there at that speed too (it does not
// set the port up again: chipsharp_s3_uart0_started), and what arrives goes to the port's buffer, from which the console
// reads too (chipsharp_s3_uart0_take, which Open sets: a pointer, so that a program without Uart links none of its code).

#include "chipsharp_hardware.h"
#include "esp32s3_chip.h"
#include "espressif.h"

#define TX_PIN 43
#define RX_PIN 44

// 40 MHz * 16 / 115200, as uart_ll_set_baudrate rounds it (down): 347 and 3/16
#define BAUD_SIXTEENTHS 5555u

// The receive interrupts: more than RECEIVE_THRESHOLD bytes in the FIFO, or the line quiet for RECEIVE_TIMEOUT_BITS bits'
// time with bytes in it (a single key typed)
#define RECEIVE_THRESHOLD 1u
#define RECEIVE_TIMEOUT_BITS 10u
#define RECEIVE_INTERRUPTS (UART0_INT_ENA_RXFIFO_FULL_INT_ENA_MASK | UART0_INT_ENA_RXFIFO_TOUT_INT_ENA_MASK)

// The TX FIFO's 128 bytes
#define TX_FIFO_BYTES 128u

// UART0 is set up, by the console or by Uart.Open(0, ...) (esp32s3_serial.c)
unsigned int chipsharp_s3_uart0_started;
static unsigned int uart_listening; // UART0's interrupt is routed and enabled

// Set by Uart.Open(0, ...): the next byte of the port's buffer, or -1; the port's interrupt fills the buffer and ends the
// console's wait
chipsharp_i32 (*chipsharp_s3_uart0_take)(void);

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
    chipsharp_s3_uart0_started = 1;
}

void chipsharp_esp_uart_console_write(const char *bytes, unsigned int count)
{
    if (!chipsharp_s3_uart0_started)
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
    if (chipsharp_s3_uart0_take != 0)
    {
        return chipsharp_s3_uart0_take();
    }

    if (!chipsharp_s3_uart0_started)
    {
        uart_start();
    }

    if ((UART0_STATUS & UART0_STATUS_RXFIFO_CNT_MASK) != 0)
    {
        return (chipsharp_i32)(UART0_FIFO & 0xffu);
    }

    return -1;
}

// The core's interrupt 8: a byte came. The interrupts go off again (the bytes stay in the FIFO, and a level interrupt
// would come again and again until Read takes them), and the console's wait ends.
void chipsharp_isr_irq8(void)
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
    if (chipsharp_s3_uart0_take != 0)
    {
        return;
    }

    if (!chipsharp_s3_uart0_started)
    {
        uart_start();
    }

    if (!uart_listening)
    {
        esp_route(ESP32S3_IRQ_UART0, S3_LINE_UART0);
        esp_enable(S3_LINE_UART0);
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
    if (chipsharp_s3_uart0_started)
    {
        while (tx_busy())
        {
        }
    }
}
