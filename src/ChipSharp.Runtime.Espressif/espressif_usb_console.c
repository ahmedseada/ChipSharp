// ChipSharp runtime for Espressif's chips (the shared peripheral layer, espressif.h): the console, on the chip's USB
// Serial/JTAG controller (the devkits' port marked "USB", USB-C on the C5's and Micro-USB on the S3's: the ESP32-C5's
// GPIO13 D- and GPIO14 D+, the ESP32-S3's GPIO19 and GPIO20, which the controller owns from reset: no pin or clock to set
// up). The controller is one design on both: EP1, EP1_CONF and the interrupt bits used here are the same registers and
// fields in both SVDs, and ESP-IDF's usb_serial_jtag_ll.h is the same for both (txfifo_writable, rxfifo_data_available,
// txfifo_flush). A chip whose header
// says ESP_CONSOLE_UART has the console on its UART0 too (the ESP32-S3's): what is written goes to both ports, and
// Console.Read reads whichever has a byte first. A chip whose header says ESP_CONSOLE_USB 0 has the console on UART0
// alone (the ESP32-C3's "consolePort" "uart0"): the USB port is then left as it is, never written nor waited for.
//
// A host that has the port open (a terminal on the serial port the devkit shows, 115200 or any speed: USB has none)
// reads what the program writes and writes what Console.Read returns.
//
//   chipsharp_console_write            where Console.Write and Console.WriteLine write (the text, with lines that end with
//                                      "\r\n" like .NET's on Windows, comes from chipsharp_console.c): the bytes go into
//                                      EP1's 64-byte IN FIFO, which WR_DONE sends as a packet when the write is over
//                                      (and a zero-length packet after a full one, below)
//   chipsharp_failure_write            the contract's failure output: the same place, so one terminal shows both (none
//                                      in a program that owns the port with ChipSharp.Hardware.ConsolePort)
//   chipsharp_before_halt              what runs before the program stops: sends what the FIFO still holds
//   ChipSharp_Runtime_ConsoleRead      Console.Read (and ReadLine, which reads with it): the next char of the host's
//                                      input, UTF-8 decoded as .NET decodes it; sleeps until a packet comes
//   ChipSharp_Runtime_ConsoleKeyAvailable  Console.KeyAvailable: whether Console.Read has input waiting; never waits
//   chipsharp_console_receive          the next byte of the host's input, or -1, for the live loader (esp32c5_live.c)
//
// Writing. EP1 takes a byte at a time while EP1_CONF's SERIAL_IN_EP_DATA_FREE is set; the FIFO is free again once the host
// has fetched the packet (an IN token, which the host sends as often as its driver polls: a millisecond or less). With no
// host at the other end (the port closed, or the board on a charger) the FIFO never empties: the first bytes fit in it
// and the next would wait for ever. So a write waits at most WAIT_MICROSECONDS (ESP-IDF's console waits as long) for room,
// and a port that did not take a packet in that time is taken as having no host: the bytes are dropped without waiting,
// until the FIFO has room again (the host came back). The console therefore never stops a program that nobody listens to.
//
// The end of a write. A FIFO that fills (64 bytes) is sent by the controller itself, and a WR_DONE right after it does
// nothing; but the host takes a packet of the endpoint's full size, 64 bytes, as a transfer that goes on, and keeps its
// bytes from the program that reads the port until a shorter packet ends it. So a write whose last packet was a full one
// waits for the host to take it (the FIFO free again) and then sends WR_DONE with the FIFO empty: a zero-length packet,
// which ends the transfer. That is ESP-IDF's (hal usb_serial_jtag_ll.h, usb_serial_jtag_ll_txfifo_flush: "a 64-byte
// packet will be interpreted as a not-complete USB transaction, you need to transfer either more data or a zero-length
// packet ... call usb_serial_jtag_ll_txfifo_flush() again when usb_serial_jtag_ll_txfifo_writable() returns true";
// esp_driver_usb_serial_jtag: usb_serial_jtag_wait_tx_done_no_driver, and the driver's SERIAL_IN_EMPTY handler).
//
// Reading. A packet from the host fills EP1's OUT FIFO (SERIAL_OUT_EP_DATA_AVAIL says it has bytes; reading EP1 takes
// one) and raises SERIAL_OUT_RECV_PKT, which is the interrupt source USB_SERIAL_JTAG (routed to the chip's
// ESP_LINE_USB_RECEIVE, whose handler ends the wait). The host sends its next packet as the FIFO empties, so no byte is
// lost while the program is busy.

#include "chipsharp_hardware.h"
#include "espressif.h"

#define WAIT_MICROSECONDS 50000u

#define PACKET_BYTES 64u

static unsigned int usb_listening = 1; // a packet was taken by the host (or none was sent yet): worth waiting for
static unsigned int usb_pending;       // the bytes in the FIFO that WR_DONE has not sent (it sends itself at 64)
static unsigned int usb_full_sent;     // the last packet was a full one, and no packet has ended its transfer yet

static int usb_free(void)
{
    return (USB_DEVICE_EP1_CONF & USB_DEVICE_EP1_CONF_SERIAL_IN_EP_DATA_FREE_MASK) != 0;
}

// Waits for room in the FIFO, as above: true when there is. (The FIFO has no room only while a packet waits for the
// host: one it sent itself when full, or one WR_DONE sent.)
static int usb_room(void)
{
    if (usb_free())
    {
        usb_listening = 1;
        return 1;
    }

    if (!usb_listening)
    {
        return 0;
    }

    unsigned long long end = chipsharp_esp_ticks() + (unsigned long long)WAIT_MICROSECONDS * ESP_TICKS_PER_MICROSECOND;
    while (!usb_free())
    {
        if (chipsharp_esp_ticks() >= end)
        {
            usb_listening = 0;
            return 0;
        }
    }

    return 1;
}

static void usb_write_done(void)
{
    USB_DEVICE_INT_CLR = USB_DEVICE_INT_CLR_SERIAL_IN_EMPTY_INT_CLR_MASK;
    USB_DEVICE_EP1_CONF = USB_DEVICE_EP1_CONF_WR_DONE_MASK;
}

// Ends the transfer: what the FIFO holds goes out as a packet shorter than 64 bytes, or, after a full packet, a
// zero-length one once the host has taken it (as above). With no host, nothing waits: the zero-length packet is still
// owed, and the next end of a write sends it.
static void usb_send(void)
{
    if (usb_pending)
    {
        usb_write_done();
        usb_pending = 0;
        usb_full_sent = 0;
    }
    else if (usb_full_sent && usb_room())
    {
        usb_write_done();
        usb_full_sent = 0;
    }
}

void chipsharp_esp_usb_write(const char *bytes, unsigned int count)
{
    for (unsigned int i = 0; i < count; i++)
    {
        if (!usb_room())
        {
            break; // nobody takes them: the rest is dropped
        }

        USB_DEVICE_EP1 = (unsigned char)bytes[i];
        usb_full_sent = 0;
        if (++usb_pending == PACKET_BYTES)
        {
            // the controller sends a full FIFO itself
            usb_pending = 0;
            usb_full_sent = 1;
        }
    }

    usb_send();
}

// Console.Write and Console.WriteLine (chipsharp_console.c) write here: text as the UTF-8 bytes of its literal.
void chipsharp_console_write(const char *bytes, chipsharp_count count)
{
#if ESP_CONSOLE_UART
    chipsharp_esp_uart_console_write(bytes, count);
#endif
#if ESP_CONSOLE_USB
    chipsharp_esp_usb_write(bytes, count);
#endif
}

// The hardware contract's failure output: the console, where espressif_failures.c's messages go; nowhere in a program
// that owns the console's port (ChipSharp.Hardware.ConsolePort, the end of this file: its build has
// chipsharp_console_port.h).
void chipsharp_failure_write(const char *text, chipsharp_count count)
{
#if __has_include("chipsharp_console_port.h")
    (void)text;
    (void)count;
#else
#if ESP_CONSOLE_UART
    chipsharp_esp_uart_console_write(text, count);
#endif
#if ESP_CONSOLE_USB
    chipsharp_esp_usb_write(text, count);
#endif
#endif
}

// The program stops (it ended, or failed): what the FIFO holds goes out (or the zero-length packet a full one owes), and
// the host takes it (SERIAL_IN_EMPTY), unless there is no host: the core then sleeps for good, and a debugger or the
// simulator sees the bytes taken. UART0, the second port, sends its last bytes first.
void chipsharp_before_halt(void)
{
#if ESP_CONSOLE_UART
    chipsharp_esp_uart_console_drain();
#endif
#if ESP_CONSOLE_USB
    usb_send();
    if (!usb_listening)
    {
        return;
    }

    unsigned long long end = chipsharp_esp_ticks() + (unsigned long long)WAIT_MICROSECONDS * ESP_TICKS_PER_MICROSECOND;
    while ((USB_DEVICE_INT_RAW & USB_DEVICE_INT_RAW_SERIAL_IN_EMPTY_INT_RAW_MASK) == 0 && chipsharp_esp_ticks() < end)
    {
    }
#endif
}

// ---- Console.Read ------------------------------------------------------------------------------------------------

// The next byte of the host's input, or -1; never waits: a byte of EP1's OUT FIFO, which the host fills again with its
// next packet once it is empty (so nothing is lost while the program is busy), or of UART0's. For the live loader
// (esp32c5_live.c), which reads the console's input for the host's frames.
chipsharp_i32 chipsharp_console_receive(void)
{
#if ESP_CONSOLE_USB
    if ((USB_DEVICE_EP1_CONF & USB_DEVICE_EP1_CONF_SERIAL_OUT_EP_DATA_AVAIL_MASK) != 0)
    {
        return (chipsharp_i32)(USB_DEVICE_EP1 & 0xffu);
    }
#endif

#if ESP_CONSOLE_UART
    chipsharp_i32 received = chipsharp_esp_uart_console_receive();
    if (received >= 0)
    {
        return received;
    }
#endif

#if ESP_CONSOLE_USB
    // what the program wrote waits for its host, who may be about to answer it
    usb_send();
#endif
    return -1;
}

volatile unsigned int chipsharp_esp_console_woken;
#if ESP_CONSOLE_USB
static unsigned int usb_receiving; // the interrupt for a packet from the host is routed and enabled

// A packet came from the host: the interrupt is cleared and the wait for it ends.
void ESP_HANDLER(ESP_LINE_USB_RECEIVE)(void)
{
    USB_DEVICE_INT_CLR = USB_DEVICE_INT_CLR_SERIAL_OUT_RECV_PKT_INT_CLR_MASK;
    esp_wake(&chipsharp_esp_console_woken);
}
#endif

// A byte read too far (not part of the char before it), which the next char starts with; -1 for none.
static int console_next = -1;

// The second half (a low surrogate) of a char above U+FFFF, which the next Console.Read returns; 0 for none.
static unsigned int console_low_surrogate;

// In a firmware for live upload, the live loader's (chipsharp_live.c), which reads the host's input itself: the next byte
// that is not a frame's, or -1. Without the loader, there is none (a weak reference: null).
__attribute__((weak)) chipsharp_i32 chipsharp_live_console_byte(void);

// The next byte of the host's input, asleep until a packet (or, on UART0, a byte) comes.
static unsigned int console_byte(void)
{
    if (console_next >= 0)
    {
        unsigned int value = (unsigned int)console_next;
        console_next = -1;
        return value;
    }

#if ESP_CONSOLE_USB
    if (!usb_receiving)
    {
        esp_route(ESP_SOURCE_USB_SERIAL_JTAG, ESP_LINE_USB_RECEIVE);
        esp_enable(ESP_LINE_USB_RECEIVE);
        USB_DEVICE_INT_CLR = USB_DEVICE_INT_CLR_SERIAL_OUT_RECV_PKT_INT_CLR_MASK;
        USB_DEVICE_INT_ENA |= USB_DEVICE_INT_ENA_SERIAL_OUT_RECV_PKT_INT_ENA_MASK;
        usb_receiving = 1;
    }
#endif

    for (;;)
    {
        chipsharp_esp_console_woken = 0;
        if (chipsharp_live_console_byte != 0)
        {
            // the live loader reads the input itself (its frames are its own): the program's bytes come from it
            int value = (int)chipsharp_live_console_byte();
            if (value >= 0)
            {
                return (unsigned int)value;
            }
        }
#if ESP_CONSOLE_USB
        else if ((USB_DEVICE_EP1_CONF & USB_DEVICE_EP1_CONF_SERIAL_OUT_EP_DATA_AVAIL_MASK) != 0)
        {
            return USB_DEVICE_EP1 & 0xffu;
        }
#endif
#if ESP_CONSOLE_UART
        else
        {
            // UART0's byte, or its interrupt on for the next one (then a look again: one may have come meanwhile)
            chipsharp_i32 received = chipsharp_esp_uart_console_receive();
            if (received < 0)
            {
                chipsharp_esp_uart_console_listen();
                received = chipsharp_esp_uart_console_receive();
            }

            if (received >= 0)
            {
                return (unsigned int)received;
            }
        }
#endif

#if ESP_CONSOLE_USB
        // what the program wrote waits for its host, who may be about to answer it
        usb_send();
#endif
        esp_sleep(&chipsharp_esp_console_woken);
    }
}

// Console.Read: the next char of the console's input, as .NET reads UTF-8: a char of one to three bytes, or the two
// halves of one of four bytes (a surrogate pair), and U+FFFD for each byte that is not part of a well-formed one. It
// never ends: a serial line has no end of input.
chipsharp_i32 ChipSharp_Runtime_ConsoleRead(void)
{
    if (console_low_surrogate != 0)
    {
        unsigned int low = console_low_surrogate;
        console_low_surrogate = 0;
        return (chipsharp_i32)low;
    }

    unsigned int first = console_byte();
    unsigned int count;
    unsigned int value;
    unsigned int low = 0x80u; // the range the next byte must be in (the second one's is narrower after some firsts)
    unsigned int high = 0xbfu;
    if (first < 0x80u)
    {
        return (chipsharp_i32)first;
    }
    else if (first >= 0xc2u && first <= 0xdfu)
    {
        count = 1;
        value = first & 0x1fu;
    }
    else if (first >= 0xe0u && first <= 0xefu)
    {
        count = 2;
        value = first & 0x0fu;
        low = first == 0xe0u ? 0xa0u : low;   // not an overlong form
        high = first == 0xedu ? 0x9fu : high; // not a surrogate
    }
    else if (first >= 0xf0u && first <= 0xf4u)
    {
        count = 3;
        value = first & 0x07u;
        low = first == 0xf0u ? 0x90u : low;   // not an overlong form
        high = first == 0xf4u ? 0x8fu : high; // not above U+10FFFF
    }
    else
    {
        return 0xfffd;
    }

    for (unsigned int i = 0; i < count; i++)
    {
        unsigned int next = console_byte();
        if (next < low || next > high)
        {
            console_next = (int)next;
            return 0xfffd;
        }

        value = (value << 6) | (next & 0x3fu);
        low = 0x80u;
        high = 0xbfu;
    }

    if (value >= 0x10000u)
    {
        value -= 0x10000u;
        console_low_surrogate = 0xdc00u | (value & 0x3ffu);
        return (chipsharp_i32)(0xd800u | (value >> 10));
    }

    return (chipsharp_i32)value;
}

// Console.KeyAvailable: 1 when Console.Read has input waiting, else 0; never waits. Input waits as the second half of a
// char it began or a byte it read too far, as a byte in EP1's OUT FIFO (SERIAL_OUT_EP_DATA_AVAIL: the host's packet,
// there whether the receive interrupt is on or not), or as a byte UART0 has received (where the console is on it too),
// which is read ahead here and which Console.Read then takes first; with the live loader, its next byte that is not a
// frame's, read ahead the same way.
chipsharp_i32 ChipSharp_Runtime_ConsoleKeyAvailable(void)
{
    if (console_low_surrogate != 0 || console_next >= 0)
    {
        return 1;
    }

    if (chipsharp_live_console_byte != 0)
    {
        console_next = (int)chipsharp_live_console_byte();
        return console_next >= 0;
    }

#if ESP_CONSOLE_USB
    if ((USB_DEVICE_EP1_CONF & USB_DEVICE_EP1_CONF_SERIAL_OUT_EP_DATA_AVAIL_MASK) != 0)
    {
        return 1;
    }
#endif
#if ESP_CONSOLE_UART
    console_next = (int)chipsharp_esp_uart_console_receive();
    if (console_next >= 0)
    {
        return 1;
    }
#endif
    return 0;
}

// ---- The console's port as raw bytes (ChipSharp.Hardware.ConsolePort) -----------------------------------------------
//
// Only the build of a program that uses it has this part (the build has chipsharp_console_port.h,
// ChipSharp.Abstractions' ConsolePortRuntime): every other program is compiled without it, to the byte. The port is
// wherever the chip's console is: the USB Serial/JTAG port (the ESP32-S3's, C3's, C5's and C6's "USB" port), and UART0
// too where the chip's header says ESP_CONSOLE_UART (the ESP32-S3's "UART" port; the C3's alone with "consolePort":
// "uart0"). As the console does (above), what is written goes to both ports, and what arrives on either is read. A
// program that calls these owns the port: its build has chipsharp_console_port.h, and this file's
// chipsharp_failure_write writes nothing then.
//
//   ChipSharp_Runtime_ConsolePortOpen       UART0 opened as Uart's port 0 at 115200 baud (where the console is on
//                                           it); the USB port is up from reset
//   ChipSharp_Runtime_ConsolePortWrite      the bytes as they are; on USB, the transfer ended after them (below)
//   ChipSharp_Runtime_ConsolePortRead       what has arrived, at most count bytes; never waits
//   ChipSharp_Runtime_ConsolePortAvailable  how many bytes have arrived
//   ChipSharp_Runtime_ConsolePortFlush      waits until the PC has taken the last packet, and UART0 has sent its
//                                           last byte
//   ChipSharp_Runtime_ConsolePortConnected  1 while a PC runs the USB port (its frames come); 1 on UART0 alone
//
// A PC at the other end. The controller says nothing of the CDC lines on the S3 and the C3 (no DTR or RTS a program can
// read; the C5's and C6's CHIP_RST bits are documented as reset flags, not the lines), but the PC's USB sends a start
// of frame (SOF) every millisecond to a device it runs, and SOF_INT_RAW records it. So a PC is there while SOFs come
// (HOST_GONE microseconds at most between two): the board is plugged into a PC that has enumerated it, whether or not a
// program on the PC has the port open. While a PC is there, a write waits for room as long as it takes (the PC's driver
// takes each packet as its program reads); with none (on a charger, the PC asleep), the bytes are dropped at once.
//
// Writing to USB. EP1 takes a byte at a time while SERIAL_IN_EP_DATA_FREE is set; a full FIFO (64 bytes) goes out by
// itself. At the end of each write what the FIFO holds goes out as a short packet (WR_DONE), or, after a full packet, a
// zero-length one once the PC has taken it: a CDC driver keeps the bytes of a transfer from the program that reads the
// port until a packet shorter than 64 bytes ends it (as in espressif_usb_console.c). So every write reaches the PC's
// program, and a write of a few bytes takes a USB packet of its own: a reply goes out faster as one Write than byte by
// byte.
//
// Reading from USB. A packet from the PC fills EP1's OUT FIFO (64 bytes), and the PC's next packet waits (NAK) until
// the FIFO is empty: no byte is lost however long the program takes. Read and Available move the FIFO's bytes into a
// buffer of RECEIVE_SIZE bytes (only while it has room: the rest stay in the FIFO), and take them from there; no
// interrupt is used. On UART0, the bytes go into Uart's port 0 buffer (256 bytes, its interrupt's), and those that come
// while it is full are lost (no flow control on the board's bridge).
//
// Not the runtime's, and not silenced: the ROM's boot messages, which every one of these chips prints at reset on UART0
// and on the USB Serial/JTAG port unless an eFuse (and a strapping pin) says not to.

#if __has_include("chipsharp_console_port.h")
#define PORT_RECEIVE_SIZE 256u // a power of two
#define PORT_HOST_GONE 3000u   // microseconds without a SOF: no PC

#if ESP_CONSOLE_USB
static unsigned char port_buffer[PORT_RECEIVE_SIZE];
static unsigned int port_head; // bytes put in since start-up; port_head - port_tail wait
static unsigned int port_tail;
static unsigned int port_full_sent;    // the last packet sent was a full one: the transfer is not ended yet
static unsigned int port_sof_seen;     // a SOF has come since start-up
static unsigned long long port_sof_at; // when the last one was seen, in SYSTIMER's ticks

// True while a PC runs the port: a SOF since the last look (cleared, its time kept), or one less than PORT_HOST_GONE ago.
static int port_host_there(void)
{
    unsigned long long now = chipsharp_esp_ticks();
    if ((USB_DEVICE_INT_RAW & USB_DEVICE_INT_RAW_SOF_INT_RAW_MASK) != 0)
    {
        USB_DEVICE_INT_CLR = USB_DEVICE_INT_CLR_SOF_INT_CLR_MASK;
        port_sof_seen = 1;
        port_sof_at = now;
        return 1;
    }

    return port_sof_seen && now - port_sof_at < (unsigned long long)PORT_HOST_GONE * ESP_TICKS_PER_MICROSECOND;
}

static int port_in_free(void)
{
    return (USB_DEVICE_EP1_CONF & USB_DEVICE_EP1_CONF_SERIAL_IN_EP_DATA_FREE_MASK) != 0;
}

// Waits for room in the IN FIFO while a PC is there: true when there is room.
static int port_room(void)
{
    while (!port_in_free())
    {
        if (!port_host_there())
        {
            return 0;
        }
    }

    return 1;
}

static void port_write_done(void)
{
    USB_DEVICE_INT_CLR = USB_DEVICE_INT_CLR_SERIAL_IN_EMPTY_INT_CLR_MASK;
    USB_DEVICE_EP1_CONF = USB_DEVICE_EP1_CONF_WR_DONE_MASK;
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

        USB_DEVICE_EP1 = data[i];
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
    while (port_head - port_tail < PORT_RECEIVE_SIZE
        && (USB_DEVICE_EP1_CONF & USB_DEVICE_EP1_CONF_SERIAL_OUT_EP_DATA_AVAIL_MASK) != 0)
    {
        port_buffer[port_head % PORT_RECEIVE_SIZE] = (unsigned char)(USB_DEVICE_EP1 & 0xffu);
        port_head++;
    }
}
#endif

#if ESP_CONSOLE_UART
static unsigned char console_port_opened;
#endif

void ChipSharp_Runtime_ConsolePortOpen(void)
{
#if ESP_CONSOLE_UART
    if (!console_port_opened)
    {
        console_port_opened = 1;
        ChipSharp_Runtime_UartOpen(0, ESP_CONSOLE_UART_TX, ESP_CONSOLE_UART_RX, 115200);
    }
#endif
}

void ChipSharp_Runtime_ConsolePortWrite(const chipsharp_u8 *data, chipsharp_i32 count)
{
    ChipSharp_Runtime_ConsolePortOpen();
#if ESP_CONSOLE_UART
    chipsharp_esp_uart_console_write((const char *)data, (unsigned int)count);
#endif
#if ESP_CONSOLE_USB
    port_usb_write(data, count);
#endif
}

chipsharp_i32 ChipSharp_Runtime_ConsolePortRead(chipsharp_u8 *data, chipsharp_i32 count)
{
    ChipSharp_Runtime_ConsolePortOpen();
    chipsharp_i32 moved = 0;
#if ESP_CONSOLE_USB
    unsigned int enabled = esp_interrupts_off();
    port_take_in();
    while (moved < count && port_head != port_tail)
    {
        data[moved++] = port_buffer[port_tail % PORT_RECEIVE_SIZE];
        port_tail++;
        port_take_in();
    }

    esp_interrupts_back(enabled);
#endif
#if ESP_CONSOLE_UART
    while (moved < count)
    {
        chipsharp_i32 value = ChipSharp_Runtime_UartReadByte(0);
        if (value < 0)
        {
            break;
        }

        data[moved++] = (chipsharp_u8)value;
    }
#endif
    return moved;
}

chipsharp_i32 ChipSharp_Runtime_ConsolePortAvailable(void)
{
    ChipSharp_Runtime_ConsolePortOpen();
    chipsharp_i32 count = 0;
#if ESP_CONSOLE_USB
    unsigned int enabled = esp_interrupts_off();
    port_take_in();
    count = (chipsharp_i32)(port_head - port_tail);
    esp_interrupts_back(enabled);
#endif
#if ESP_CONSOLE_UART
    count += ChipSharp_Runtime_UartAvailable(0);
#endif
    return count;
}

void ChipSharp_Runtime_ConsolePortFlush(void)
{
    ChipSharp_Runtime_ConsolePortOpen();
#if ESP_CONSOLE_UART
    chipsharp_esp_uart_console_drain();
#endif
#if ESP_CONSOLE_USB
    // every write ended its transfer: the FIFO is free again once the PC has taken the last packet
    port_room();
#endif
}

chipsharp_i32 ChipSharp_Runtime_ConsolePortConnected(void)
{
#if ESP_CONSOLE_USB
    unsigned int enabled = esp_interrupts_off();
    int there = port_host_there();
    esp_interrupts_back(enabled);
    return there;
#else
    return 1;
#endif
}
#endif
