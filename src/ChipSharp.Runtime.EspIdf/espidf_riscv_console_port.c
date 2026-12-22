// ChipSharp runtime of an ESP-IDF build on the RISC-V chips (the runtime "espidf-riscv": the ESP32-C3, C6 and C5, Wi-Fi
// wave 2's D2): the console's port as raw bytes, ChipSharp.Hardware.ConsolePort, in a program that uses Wifi or Net. The
// Xtensa chips' espidf_console_port.c with these chips' ports, which ESP-IDF's console writes too: UART0 (ESP-IDF's
// soc/<chip>/include/soc/uart_pins.h U0TXD_GPIO_NUM and U0RXD_GPIO_NUM: the C3's GPIO 21 and 20, the C6's 16 and 17, the
// C5's 11 and 12), ESP-IDF's console (CONFIG_ESP_CONSOLE_UART_NUM 0, at 115200 baud from start-up), and the USB
// Serial/JTAG port, its second output (CONFIG_ESP_CONSOLE_SECONDARY_USB_SERIAL_JTAG): what is written goes to both, and
// what arrives on either is read, as the S3's ConsolePort does with the same two. These chips' ESP-IDF build has no
// serial ports yet ("uart": 0 in their blocks), so UART0 is this file's alone rather than Uart's port 0: its bytes come in
// through its receive interrupt into a buffer of PORT_RECEIVE_SIZE bytes (Uart's port 0 buffer on the S3, 256 bytes),
// which holds what the 128-byte FIFO would lose while the program does not read.
//
// The USB port, through ESP-IDF's LL (esp_hal_usb's hal/usb_serial_jtag_ll.h), as espidf_console_port.c: its 64-byte
// FIFOs, EP1, a write ended with WR_DONE (a short packet, or a zero-length one after a full one), a PC there while its
// start-of-frame packets come (espidf_riscv.c's chipsharp_espidf_usb_host_there, the console's own test), the bytes from
// the OUT FIFO into a buffer of PORT_RECEIVE_SIZE bytes only while it has room (the PC then waits, NAK: nothing is lost),
// all polled, no interrupt.
//
//   ChipSharp_Runtime_ConsolePortOpen       UART0's receive interrupt on, ESP-IDF's log off; the USB port is up from reset
//   ChipSharp_Runtime_ConsolePortWrite      the bytes as they are, to UART0 then the USB port
//   ChipSharp_Runtime_ConsolePortRead       what has arrived, at most count bytes (the USB port's first); never waits
//   ChipSharp_Runtime_ConsolePortAvailable  how many bytes have arrived
//   ChipSharp_Runtime_ConsolePortFlush      waits until UART0 has sent its last byte's stop bit, and the PC has taken the
//                                           USB port's last packet (or there is no PC)
//   ChipSharp_Runtime_ConsolePortConnected  1 while a PC runs the USB port
//
// A program that owns the port gets only its own bytes on it, as on the S3 (espidf_console_port.c says how): the runtime's
// own text goes nowhere (espidf_program.c's chipsharp_failure_write), ESP-IDF's own log is turned off at the port's first
// use, and chipsharp check refuses Console in such a program (ConsolePortRules).

#include <stdint.h>
#include "sdkconfig.h"
#include "freertos/FreeRTOS.h"
#include "esp_intr_alloc.h"
#include "esp_log.h"
#include "soc/interrupts.h"
#include "hal/uart_ll.h"
#include "hal/usb_serial_jtag_ll.h"
#include "chipsharp_espidf.h"

#define PORT_RECEIVE_SIZE 256u // a power of two
#define PACKET_BYTES 64u       // EP1's FIFOs
#define PORT_UART (&UART0)

// UART0's receive interrupts, as espidf_riscv.c's console sets them: a byte in the RX FIFO, or the line quiet for 10 bits'
// time with bytes in it
#define UART_RECEIVE_INTERRUPTS (UART_INTR_RXFIFO_FULL | UART_INTR_RXFIFO_TOUT)

// espidf_riscv.c: true while a PC runs the USB port (a SOF less than 3 ms ago)
int chipsharp_espidf_usb_host_there(void);

static unsigned char console_port_opened;
static intr_handle_t uart_interrupt;

static unsigned char uart_buffer[PORT_RECEIVE_SIZE];
static volatile unsigned int uart_head; // bytes put in since the port opened; uart_head - uart_tail wait
static volatile unsigned int uart_tail;

static unsigned char usb_buffer[PORT_RECEIVE_SIZE];
static unsigned int usb_head;
static unsigned int usb_tail;
static unsigned int usb_full_sent; // the last packet sent was a full one: the transfer is not ended yet

static inline unsigned int interrupts_off(void)
{
    unsigned int status;
    __asm__ volatile("csrrci %0, mstatus, 8" : "=r"(status) : : "memory");
    return status & 8u;
}

static inline void interrupts_back(unsigned int was)
{
    if (was != 0)
    {
        __asm__ volatile("csrsi mstatus, 8" : : : "memory");
    }
}

// UART0's RX FIFO into the buffer while it has room (bytes past a full buffer stay in the FIFO, and those past the FIFO's
// 128 are lost, as on the freestanding chips' UART0); called with interrupts off, or from the interrupt
static void uart_take_in(void)
{
    while (uart_head - uart_tail < PORT_RECEIVE_SIZE && uart_ll_get_rxfifo_len(PORT_UART) != 0)
    {
        uint8_t byte;
        uart_ll_read_rxfifo(PORT_UART, &byte, 1);
        uart_buffer[uart_head % PORT_RECEIVE_SIZE] = byte;
        uart_head++;
    }
}

static void uart_received(void *argument)
{
    (void)argument;
    uart_take_in();
    uart_ll_clr_intsts_mask(PORT_UART, UART_RECEIVE_INTERRUPTS);
}

static void console_port_ready(void)
{
    if (console_port_opened)
    {
        return;
    }

    console_port_opened = 1;
    esp_log_level_set("*", ESP_LOG_NONE);
    uart_ll_set_rxfifo_full_thr(PORT_UART, 1);
    uart_ll_set_rx_tout(PORT_UART, 10);
    uart_ll_disable_intr_mask(PORT_UART, UART_RECEIVE_INTERRUPTS);
    if (!xPortInIsrContext()
        && esp_intr_alloc(ETS_UART0_INTR_SOURCE, ESP_INTR_FLAG_LEVEL1, uart_received, NULL, &uart_interrupt) == ESP_OK)
    {
        unsigned int was = interrupts_off();
        uart_ll_clr_intsts_mask(PORT_UART, UART_RECEIVE_INTERRUPTS);
        uart_ll_ena_intr_mask(PORT_UART, UART_RECEIVE_INTERRUPTS);
        interrupts_back(was);
    }
}

// Waits for room in the IN FIFO while a PC is there: true when there is room
static int usb_room(void)
{
    while (!usb_serial_jtag_ll_txfifo_writable())
    {
        if (!chipsharp_espidf_usb_host_there())
        {
            return 0;
        }
    }

    return 1;
}

// What the IN FIFO holds goes out as a packet (WR_DONE), the empty-FIFO flag cleared first
static void usb_write_done(void)
{
    usb_serial_jtag_ll_clr_intsts_mask(USB_SERIAL_JTAG_INTR_SERIAL_IN_EMPTY);
    usb_serial_jtag_ll_txfifo_flush();
}

static void usb_write(const chipsharp_u8 *data, chipsharp_i32 count)
{
    unsigned int pending = 0; // bytes in the FIFO that no packet has taken yet
    for (chipsharp_i32 i = 0; i < count; i++)
    {
        if (!usb_room())
        {
            return; // no PC: the rest is dropped, and nothing is owed
        }

        usb_serial_jtag_ll_write_txfifo(&data[i], 1);
        usb_full_sent = 0;
        if (++pending == PACKET_BYTES)
        {
            pending = 0; // the controller sends a full FIFO itself
            usb_full_sent = 1;
        }
    }

    if (pending != 0)
    {
        usb_write_done();
    }
    else if (usb_full_sent && usb_room())
    {
        usb_write_done(); // the zero-length packet that ends the transfer
        usb_full_sent = 0;
    }
}

// The OUT FIFO's bytes into the buffer, while it has room
static void usb_take_in(void)
{
    while (usb_head - usb_tail < PORT_RECEIVE_SIZE && usb_serial_jtag_ll_rxfifo_data_available())
    {
        uint8_t byte;
        usb_serial_jtag_ll_read_rxfifo(&byte, 1);
        usb_buffer[usb_head % PORT_RECEIVE_SIZE] = byte;
        usb_head++;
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
        while (uart_ll_get_txfifo_len(PORT_UART) == 0)
        {
        }

        uart_ll_write_txfifo(PORT_UART, &data[i], 1);
    }

    usb_write(data, count);
}

chipsharp_i32 ChipSharp_Runtime_ConsolePortRead(chipsharp_u8 *data, chipsharp_i32 count)
{
    console_port_ready();
    chipsharp_i32 moved = 0;
    usb_take_in();
    while (moved < count && usb_head != usb_tail)
    {
        data[moved++] = usb_buffer[usb_tail % PORT_RECEIVE_SIZE];
        usb_tail++;
        usb_take_in();
    }

    unsigned int was = interrupts_off();
    uart_take_in();
    while (moved < count && uart_head != uart_tail)
    {
        data[moved++] = uart_buffer[uart_tail % PORT_RECEIVE_SIZE];
        uart_tail++;
        uart_take_in();
    }

    interrupts_back(was);
    return moved;
}

chipsharp_i32 ChipSharp_Runtime_ConsolePortAvailable(void)
{
    console_port_ready();
    usb_take_in();
    unsigned int was = interrupts_off();
    uart_take_in();
    chipsharp_i32 count = (chipsharp_i32)(usb_head - usb_tail) + (chipsharp_i32)(uart_head - uart_tail);
    interrupts_back(was);
    return count;
}

// UART0's TX FIFO empty and its transmitter idle (hal/uart_ll.h uart_ll_is_tx_idle); then the PC's taking of the USB
// port's last packet (every write ended its transfer: the FIFO is free again once it has)
void ChipSharp_Runtime_ConsolePortFlush(void)
{
    console_port_ready();
    while (!uart_ll_is_tx_idle(PORT_UART))
    {
    }

    usb_room();
}

chipsharp_i32 ChipSharp_Runtime_ConsolePortConnected(void)
{
    return chipsharp_espidf_usb_host_there();
}
