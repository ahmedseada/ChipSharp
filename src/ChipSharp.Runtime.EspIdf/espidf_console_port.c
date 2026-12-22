// ChipSharp runtime of an ESP-IDF build on the ESP32-S3 and the ESP32 (the runtime "espidf-xtensa"): the console's port as
// raw bytes, ChipSharp.Hardware.ConsolePort, in a program that uses Wifi (Wi-Fi wave 2, piece E3). The freestanding
// builds' (src/ChipSharp.Runtime.Espressif/espressif_usb_console.c's end on the S3, src/ChipSharp.Runtime.Esp32/
// esp32_console.c's end on the ESP32), with the same ports, buffers, waits and answers.
//
// The port is the console's: UART0 (the S3's GPIO 43 TX and 44 RX, the ESP32's GPIO 1 and 3: ESP-IDF's soc/<chip>/include/
// soc/uart_pins.h U0TXD_GPIO_NUM and U0RXD_GPIO_NUM), ESP-IDF's console (CONFIG_ESP_CONSOLE_UART_NUM 0), and on the S3 its
// USB Serial/JTAG port too, which ESP-IDF's console writes as its second output (CONFIG_ESP_CONSOLE_SECONDARY_USB_SERIAL_JTAG):
// what is written goes to both, and what arrives on either is read, as on the freestanding S3. UART0 is Uart's port 0
// (espidf_uart.c): Open opens it as Uart.Open(0, tx, rx, 115200) does, and the bytes go through port 0's functions and
// buffer (256 bytes, filled by its interrupt), so the two are one port (a later Uart.Open(0, ..., baud) changes its speed).
// The USB port, through ESP-IDF's LL (esp_hal_usb's hal/usb_serial_jtag_ll.h): its 64-byte FIFOs, EP1, a write ended with
// WR_DONE (a short packet, or a zero-length one after a full one), a PC there while its start-of-frame packets come
// (SOF_INT_RAW, at most PORT_HOST_GONE microseconds apart), the bytes from the OUT FIFO into a buffer of PORT_RECEIVE_SIZE
// bytes only while it has room (the PC then waits, NAK: nothing is lost), all polled, no interrupt: the freestanding
// S3's words for each (espressif_usb_console.c). ESP-IDF itself never reads the USB port (its second output only writes)
// and, in such a program, writes nothing there either (below).
//
//   ChipSharp_Runtime_ConsolePortOpen       UART0 opened as Uart's port 0 at 115200 baud, ESP-IDF's log off; the USB
//                                           port is up from reset
//   ChipSharp_Runtime_ConsolePortWrite      the bytes as they are, to UART0 then the USB port
//   ChipSharp_Runtime_ConsolePortRead       what has arrived, at most count bytes (the USB port's first); never waits
//   ChipSharp_Runtime_ConsolePortAvailable  how many bytes have arrived
//   ChipSharp_Runtime_ConsolePortFlush      waits until UART0 has sent its last byte's stop bit, and the PC has taken
//                                           the USB port's last packet (or there is no PC)
//   ChipSharp_Runtime_ConsolePortConnected  1 while a PC runs the USB port (the S3); 1 on UART0 alone (the ESP32)
//
// A program that owns the port gets only its own bytes on it:
//   - the runtime's own text goes nowhere: such a program's objects define chipsharp_failure_write as writing nothing
//     (espidf_program.c, compiled with the program, which has chipsharp_console_port.h then: ChipSharp.Abstractions'
//     ConsolePortRuntime), in place of espidf_xtensa.c's, which is weak for it: from start-up on, as on the freestanding
//     builds;
//   - ESP-IDF's own log (its warnings and errors: the toolchain's sdkconfig keeps ESP-IDF's log at those,
//     CONFIG_LOG_DEFAULT_LEVEL_WARN, so a sound start prints none) is turned off at the port's first use, every tag
//     (ESP-IDF's esp_log_level_set("*", ESP_LOG_NONE): components/log/include/esp_log_level.h, with the dynamic level
//     control of ESP-IDF's default CONFIG_LOG_DYNAMIC_LEVEL_CONTROL);
//   - not silenced, as on the freestanding builds: the ROM's boot messages; and ESP-IDF's own, which no program text is:
//     its bootloader's and start-up's warnings (none on a sound start) and a panic's report (a fault in ESP-IDF's code or
//     the glue's, which stops the chip: CONFIG_ESP_SYSTEM_PANIC_PRINT_HALT).
// chipsharp check refuses Console in a program that uses ConsolePort (ConsolePortRules), so nothing of the program's
// writes ESP-IDF's stdout either.

#include <stdint.h>
#include "sdkconfig.h"
#include "soc/soc_caps.h"
#include "soc/uart_pins.h"
#include "hal/uart_ll.h"
#include "esp_log.h"
#include "espidf_peripherals.h"
#if SOC_USB_SERIAL_JTAG_SUPPORTED
#include "hal/usb_serial_jtag_ll.h"
#endif

#define CONSOLE_PORT 0
#define CONSOLE_BAUD 115200

static unsigned char console_port_opened;

static void console_port_ready(void)
{
    if (!console_port_opened)
    {
        console_port_opened = 1;
        esp_log_level_set("*", ESP_LOG_NONE);
        ChipSharp_Runtime_UartOpen(CONSOLE_PORT, U0TXD_GPIO_NUM, U0RXD_GPIO_NUM, CONSOLE_BAUD);
    }
}

#if SOC_USB_SERIAL_JTAG_SUPPORTED
// ---- The S3's USB Serial/JTAG port (espressif_usb_console.c's port_* functions, through ESP-IDF's LL) -------------------

#define PORT_RECEIVE_SIZE 256u // a power of two
#define PORT_HOST_GONE 3000u   // microseconds without a SOF: no PC
#define PACKET_BYTES 64u       // EP1's FIFOs

static unsigned char port_buffer[PORT_RECEIVE_SIZE];
static unsigned int port_head; // bytes put in since start-up; port_head - port_tail wait
static unsigned int port_tail;
static unsigned int port_full_sent;    // the last packet sent was a full one: the transfer is not ended yet
static unsigned int port_sof_seen;     // a SOF has come since start-up
static unsigned long long port_sof_at; // when the last one was seen, in esp_timer's microseconds

// True while a PC runs the port: a SOF since the last look (cleared, its time kept), or one less than PORT_HOST_GONE ago.
static int port_host_there(void)
{
    unsigned long long now = (unsigned long long)esp_timer_get_time();
    if ((usb_serial_jtag_ll_get_intraw_mask() & USB_SERIAL_JTAG_INTR_SOF) != 0)
    {
        usb_serial_jtag_ll_clr_intsts_mask(USB_SERIAL_JTAG_INTR_SOF);
        port_sof_seen = 1;
        port_sof_at = now;
        return 1;
    }

    return port_sof_seen && now - port_sof_at < (unsigned long long)PORT_HOST_GONE;
}

// Waits for room in the IN FIFO while a PC is there: true when there is room.
static int port_room(void)
{
    while (!usb_serial_jtag_ll_txfifo_writable())
    {
        if (!port_host_there())
        {
            return 0;
        }
    }

    return 1;
}

// What the IN FIFO holds goes out as a packet (WR_DONE), the empty-FIFO flag cleared first as the freestanding S3 does
static void port_write_done(void)
{
    usb_serial_jtag_ll_clr_intsts_mask(USB_SERIAL_JTAG_INTR_SERIAL_IN_EMPTY);
    usb_serial_jtag_ll_txfifo_flush();
}

static void port_usb_write(const chipsharp_u8 *data, chipsharp_i32 count)
{
    unsigned int pending = 0; // bytes in the FIFO that no packet has taken yet
    for (chipsharp_i32 i = 0; i < count; i++)
    {
        if (!port_room())
        {
            return; // no PC: the rest is dropped, and nothing is owed
        }

        usb_serial_jtag_ll_write_txfifo(&data[i], 1);
        port_full_sent = 0;
        if (++pending == PACKET_BYTES)
        {
            pending = 0; // the controller sends a full FIFO itself
            port_full_sent = 1;
        }
    }

    if (pending != 0)
    {
        port_write_done();
    }
    else if (port_full_sent && port_room())
    {
        port_write_done(); // the zero-length packet that ends the transfer
        port_full_sent = 0;
    }
}

// The OUT FIFO's bytes into the buffer, while it has room.
static void port_take_in(void)
{
    while (port_head - port_tail < PORT_RECEIVE_SIZE && usb_serial_jtag_ll_rxfifo_data_available())
    {
        uint8_t byte;
        usb_serial_jtag_ll_read_rxfifo(&byte, 1);
        port_buffer[port_head % PORT_RECEIVE_SIZE] = byte;
        port_head++;
    }
}
#endif

void ChipSharp_Runtime_ConsolePortOpen(void)
{
    console_port_ready();
}

void ChipSharp_Runtime_ConsolePortWrite(const chipsharp_u8 *data, chipsharp_i32 count)
{
    console_port_ready();
    for (chipsharp_i32 i = 0; i < count; i++)
    {
        ChipSharp_Runtime_UartWriteByte(CONSOLE_PORT, data[i]);
    }

#if SOC_USB_SERIAL_JTAG_SUPPORTED
    port_usb_write(data, count);
#endif
}

chipsharp_i32 ChipSharp_Runtime_ConsolePortRead(chipsharp_u8 *data, chipsharp_i32 count)
{
    console_port_ready();
    chipsharp_i32 moved = 0;
#if SOC_USB_SERIAL_JTAG_SUPPORTED
    port_take_in();
    while (moved < count && port_head != port_tail)
    {
        data[moved++] = port_buffer[port_tail % PORT_RECEIVE_SIZE];
        port_tail++;
        port_take_in();
    }
#endif
    while (moved < count)
    {
        chipsharp_i32 value = ChipSharp_Runtime_UartReadByte(CONSOLE_PORT);
        if (value < 0)
        {
            break;
        }

        data[moved++] = (chipsharp_u8)value;
    }

    return moved;
}

chipsharp_i32 ChipSharp_Runtime_ConsolePortAvailable(void)
{
    console_port_ready();
    chipsharp_i32 count = 0;
#if SOC_USB_SERIAL_JTAG_SUPPORTED
    port_take_in();
    count = (chipsharp_i32)(port_head - port_tail);
#endif
    return count + ChipSharp_Runtime_UartAvailable(CONSOLE_PORT);
}

// UART0's TX FIFO empty and its transmitter idle (STATUS's TXFIFO_CNT and ST_UTX_OUT 0: hal/uart_ll.h uart_ll_is_tx_idle),
// read with this core's interrupts off as espidf_uart.c reads STATUS (the ESP32's errata UART-3.17); then, on the S3, the
// PC's taking of the USB port's last packet (every write ended its transfer: the FIFO is free again once it has)
void ChipSharp_Runtime_ConsolePortFlush(void)
{
    console_port_ready();
    for (;;)
    {
        unsigned int ps = espidf_interrupts_off();
        int idle = uart_ll_is_tx_idle(&UART0);
        espidf_interrupts_back(ps);
        if (idle)
        {
            break;
        }
    }

#if SOC_USB_SERIAL_JTAG_SUPPORTED
    port_room();
#endif
}

chipsharp_i32 ChipSharp_Runtime_ConsolePortConnected(void)
{
#if SOC_USB_SERIAL_JTAG_SUPPORTED
    return port_host_there();
#else
    return 1;
#endif
}
