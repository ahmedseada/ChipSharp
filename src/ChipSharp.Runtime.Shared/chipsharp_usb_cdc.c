// ChipSharp runtime, shared by the chips whose console is their own USB port: the console as a USB CDC ACM device (a
// "USB Serial Device" that Windows 10 and 11 bind their own usbser.sys to, no driver to install), whatever USB
// controller the chip has. Today the RP2040's and the RP2350's (chipsharp_rp2_usb.c, their USBCTRL); the ATmega32U4's
// console (atmega32u4_usb.c) is the same device on the AVR's controller, with the same descriptors (the runtimes' shared
// UsbCdcConsole.Descriptors), and the requests, the line state and the 1200-baud touch handled as here. Not yet tried on
// a real board.
//
// Include-free, like every chipsharp_*.c file: what it needs of the chip's controller driver it declares below.
//
//   chipsharp_usb_setup           a SETUP packet on endpoint 0: the standard requests of enumeration (USB 2.0 9.4) and
//                                 CDC's (PSTN 1.2 6.3: SET_LINE_CODING, GET_LINE_CODING, SET_CONTROL_LINE_STATE,
//                                 SEND_BREAK), answered as Arduino's CDC.cpp and TinyUSB's cdc_device.c answer them: what
//                                 endpoint 0 sends or receives, or a STALL
//   chipsharp_usb_received        the data stage of a request from the host has come (SET_LINE_CODING's 7 bytes)
//   chipsharp_usb_status_done     the status stage has ended: SET_ADDRESS takes effect (USB 2.0 9.4.6: only then), and
//                                 the 1200-baud touch reboots the chip into its boot loader
//   chipsharp_usb_bus_reset       the bus was reset: unconfigured, the port closed
//   chipsharp_usb_write           the console's output (Console.Write): into the send buffer while the port is open
//   chipsharp_usb_flush           ... and out of it, for a failure's message (sent before the chip stops)
//   chipsharp_usb_read            Console.Read: the next char of the receive buffer, UTF-8 decoded as .NET decodes it
//   chipsharp_usb_key_available   Console.KeyAvailable: whether chipsharp_usb_read has input waiting; never waits
//   chipsharp_usb_port_...        ChipSharp.Hardware.ConsolePort: the same buffers as raw bytes (write, read,
//                                 available, flush), the write waiting for room while the port is open, no time limit
//   chipsharp_usb_tx_take, ...    the buffers' other ends, for the controller driver
//
// The descriptors are the target's: chipsharp_usb_descriptors.c, which the runtime writes for it (the device, Arduino's
// CDC function with an interface association, the strings).
//
// The console's output, as Arduino's Serial and pico-sdk's stdio_usb have it: bytes go out only while the port is open
// (SET_CONTROL_LINE_STATE has DTR or RTS on, which a terminal sets when it opens the port, as Arduino's lineState);
// before, they are dropped. They wait in a buffer of SEND_SIZE bytes, which the driver sends a packet of 64 at a time;
// when the PC takes nothing for SEND_LIMIT, the bytes are dropped, and the next ones are tried again only once it has
// taken some. The input waits in a buffer of RECEIVE_SIZE bytes; the driver takes a packet from the PC only while a whole
// one fits (the PC is told to wait, NAK, meanwhile), so no byte is lost however long the program takes.
//
// The 1200-baud touch, Arduino's (CDC.cpp, which atmega32u4_usb.c follows): SET_CONTROL_LINE_STATE with DTR off while
// the line coding is 1200 baud reboots the chip into its boot loader once the request's status stage has ended
// (chipsharp_usb_reboot: the RP2040's and RP2350's BOOTSEL drive). A PC's touch opens the port at 1200 baud and closes
// it, which clears DTR: the reboot comes at the close, never in the middle of an open. (Arduino-Pico's SerialUSB.cpp
// checks the same at SET_LINE_CODING too; pico-sdk's stdio_usb reboots on SET_LINE_CODING 1200 alone.)

typedef unsigned char u8;
typedef unsigned short u16;
typedef unsigned int u32;

// The descriptors (chipsharp_usb_descriptors.c): each one's length is in its own bytes
extern const u8 chipsharp_usb_device[];
extern const u8 chipsharp_usb_configuration[];
extern const u8 chipsharp_usb_languages[];
extern const u8 chipsharp_usb_manufacturer[];
extern const u8 chipsharp_usb_product[];

// The controller driver's (chipsharp_rp2_usb.c) and the chip's (rp2040_usb.c, rp2350_usb.c)
void chipsharp_usb_set_address(u32 address);
void chipsharp_usb_configure(u32 on);
int chipsharp_usb_halt(u32 endpoint, u32 set);
int chipsharp_usb_halted(u32 endpoint);
int chipsharp_usb_sending(void);
void chipsharp_usb_send_ready(void);
void chipsharp_usb_receive_ready(void);
void chipsharp_usb_poll(void);
u32 chipsharp_usb_mask(void);
void chipsharp_usb_unmask(u32 state);
void chipsharp_usb_wait_prepare(void);
void chipsharp_usb_wait(void);
u32 chipsharp_usb_microseconds(void);
__attribute__((noreturn)) void chipsharp_usb_reboot(void);

// A program with other USB classes beside the console (its build has chipsharp_usb_class.h): chipsharp_usb_class.c's, and
// the device it is then (chipsharp_usb_class_descriptors.c)
#if __has_include("chipsharp_usb_class.h")
extern const u8 chipsharp_usb_class_device[];
extern const u8 chipsharp_usb_class_configuration[];
int chipsharp_usb_class_setup(const u8 *setup, const u8 **data, u32 *length, u8 **receive);
void chipsharp_usb_class_received(u32 count);
void chipsharp_usb_class_configured(u32 on);
#define USB_DEVICE chipsharp_usb_class_device
#define USB_CONFIGURATION chipsharp_usb_class_configuration
#else
#define USB_DEVICE chipsharp_usb_device
#define USB_CONFIGURATION chipsharp_usb_configuration
#endif

// What chipsharp_usb_setup asks of endpoint 0
#define USB_STALL 0
#define USB_SEND 1
#define USB_RECEIVE 2
#define USB_STATUS 3

// The requests (USB 2.0 Table 9-4; PSTN 1.2 Table 13)
#define GET_STATUS 0
#define CLEAR_FEATURE 1
#define SET_FEATURE 3
#define SET_ADDRESS 5
#define GET_DESCRIPTOR 6
#define GET_CONFIGURATION 8
#define SET_CONFIGURATION 9
#define GET_INTERFACE 10
#define SET_INTERFACE 11
#define SET_LINE_CODING 0x20
#define GET_LINE_CODING 0x21
#define SET_CONTROL_LINE_STATE 0x22
#define SEND_BREAK 0x23
#define TYPE_MASK 0x60u
#define TYPE_STANDARD 0x00u
#define TYPE_CLASS 0x20u
#define RECIPIENT_MASK 0x1fu
#define RECIPIENT_DEVICE 0u
#define RECIPIENT_INTERFACE 1u
#define RECIPIENT_ENDPOINT 2u
#define TO_HOST 0x80u
#define ENDPOINT_HALT 0
#define DTR 0x01u
#define ACM_INTERFACE 0

#define SEND_SIZE 256u    // a power of two
#define RECEIVE_SIZE 256u // a power of two, at least two packets
#define PACKET 64u
#define SEND_LIMIT 100000u // microseconds the PC may take nothing before the bytes are dropped (atmega32u4_usb.c's)

// The waits SEND_LIMIT ends (chipsharp_usb_write's and chipsharp_usb_flush's) poll on the RP2040, the RP2350 and the
// nRF52840: a PC that has the port open and takes nothing raises no interrupt there (the start of frame's is off), and
// neither does the time, a timer that only counts, so a sleep might never end. The STM32s sleep: their time is SysTick's,
// whose interrupt comes every 131 ms or sooner (armv7m_systick.c).
#if __has_include("rp2040_usb_console.h") || __has_include("rp2350_usb_console.h") || __has_include("nrf52840_usb_console.h")
#define WAIT_IN_LIMIT()
#else
#define WAIT_IN_LIMIT() chipsharp_usb_wait()
#endif

static volatile u8 configuration; // SET_CONFIGURATION's value: 0 until the PC has configured the device
static volatile u8 line_state;    // SET_CONTROL_LINE_STATE's: bit 0 DTR, bit 1 RTS
// SET_LINE_CODING's 7 bytes (PSTN 1.2 Table 17): the speed, little-endian, stop bits, parity, data bits; 115200 8N1
// until the PC sets them (any speed but 1200 will do)
static u8 line_coding[7] = {0x00, 0xc2, 0x01, 0x00, 0, 0, 8};
static u8 answer[2];    // GET_STATUS's, GET_CONFIGURATION's, GET_INTERFACE's
static u8 after_status; // what the status stage of the request under way makes happen (AFTER_*)
static u8 new_address;

#define AFTER_NOTHING 0
#define AFTER_ADDRESS 1
#define AFTER_LINE_STATE 2

static u8 send_buffer[SEND_SIZE];
static volatile u32 send_head; // bytes put in since start-up; send_head - send_tail wait
static volatile u32 send_tail;
static volatile u8 send_stuck;  // the PC took nothing for SEND_LIMIT: dropped until it takes some
static u8 receive_buffer[RECEIVE_SIZE];
static volatile u32 receive_head;
static volatile u32 receive_tail;

// ---- Endpoint 0's requests -----------------------------------------------------------------------------------------

static u32 descriptor_length(const u8 *descriptor)
{
    return descriptor == USB_CONFIGURATION ? (u32)descriptor[2] | (u32)descriptor[3] << 8 : descriptor[0];
}

// GET_DESCRIPTOR: the device, the configuration (with its interfaces and endpoints), the strings 0-2; any other is a
// STALL (a full-speed device has no device qualifier: USB 2.0 9.6.2).
static const u8 *descriptor(u32 kind, u32 index)
{
    switch (kind << 8 | index)
    {
    case 0x100u:
        return USB_DEVICE;
    case 0x200u:
        return USB_CONFIGURATION;
    case 0x300u:
        return chipsharp_usb_languages;
    case 0x301u:
        return chipsharp_usb_manufacturer;
    case 0x302u:
        return chipsharp_usb_product;
    default:
        return 0;
    }
}

static int standard_request(u32 type, u32 request, u32 value, u32 index, const u8 **data, u32 *length)
{
    answer[0] = 0;
    answer[1] = 0;
    switch (request)
    {
    case GET_STATUS:
        // the device: bus-powered, no remote wake-up; an interface: 0; an endpoint: whether it is halted
        if ((type & RECIPIENT_MASK) == RECIPIENT_ENDPOINT && (index & 0x0fu) != 0)
        {
            int halted = chipsharp_usb_halted(index & 0xffu);
            if (halted < 0)
            {
                return USB_STALL;
            }

            answer[0] = (u8)halted;
        }

        *data = answer;
        *length = 2;
        return USB_SEND;

    case CLEAR_FEATURE:
    case SET_FEATURE:
        // ENDPOINT_HALT on the function's endpoints (USB 2.0 9.4.1, 9.4.9: CLEAR resets the data toggle); a device's
        // feature (remote wake-up) is accepted and nothing done, as Arduino's and TinyUSB's do
        if ((type & RECIPIENT_MASK) == RECIPIENT_ENDPOINT
            && (value != ENDPOINT_HALT || ((index & 0x0fu) != 0 && !chipsharp_usb_halt(index & 0xffu, request == SET_FEATURE))))
        {
            return USB_STALL;
        }

        return USB_STATUS;

    case SET_ADDRESS:
        // the new address after the status stage, which the host sends to address 0 (USB 2.0 9.4.6)
        new_address = (u8)(value & 0x7fu);
        after_status = AFTER_ADDRESS;
        return USB_STATUS;

    case GET_DESCRIPTOR:
        *data = descriptor(value >> 8, value & 0xffu);
        if (*data == 0)
        {
            return USB_STALL;
        }

        *length = descriptor_length(*data);
        return USB_SEND;

    case GET_CONFIGURATION:
        answer[0] = configuration;
        *data = answer;
        *length = 1;
        return USB_SEND;

    case SET_CONFIGURATION:
        if ((type & RECIPIENT_MASK) != RECIPIENT_DEVICE || value > 1u)
        {
            return USB_STALL;
        }

        // the endpoints set up afresh (data toggles DATA0: USB 2.0 9.1.1.5), the port closed until the PC opens it
#if __has_include("chipsharp_usb_class.h")
        chipsharp_usb_class_configured(value);
#endif
        chipsharp_usb_configure(value);
        configuration = (u8)value;
        line_state = 0;
        send_stuck = 0;
        return USB_STATUS;

    case GET_INTERFACE:
        *data = answer; // alternate setting 0
        *length = 1;
        return USB_SEND;

    case SET_INTERFACE:
        return value == 0 ? USB_STATUS : USB_STALL;

    default:
        return USB_STALL;
    }
}

// CDC's requests to the communications interface (PSTN 1.2 6.3.10-6.3.13), to the interface (bmRequestType 0x21, 0xA1)
// or, as TinyUSB's usbd.c forwards a class request to the device by its wIndex, to the device (0x20, 0xA0)
static int class_request(u32 type, u32 request, u32 value, u32 index, const u8 **data, u32 *length, u8 **receive)
{
    u32 recipient = type & RECIPIENT_MASK;
    if ((recipient != RECIPIENT_INTERFACE && recipient != RECIPIENT_DEVICE) || (index & 0xffu) != ACM_INTERFACE)
    {
        return USB_STALL;
    }

    if ((type & TO_HOST) != 0)
    {
        if (request != GET_LINE_CODING)
        {
            return USB_STALL;
        }

        *data = line_coding;
        *length = sizeof line_coding;
        return USB_SEND;
    }

    switch (request)
    {
    case SET_LINE_CODING:
        *receive = line_coding;
        *length = sizeof line_coding;
        return USB_RECEIVE;

    case SET_CONTROL_LINE_STATE:
        line_state = (u8)(value & 0x03u);
        send_stuck = 0;
        after_status = AFTER_LINE_STATE;
        return USB_STATUS;

    case SEND_BREAK:
        return USB_STATUS;

    default:
        return USB_STALL; // as LUFA and TinyUSB (Arduino's CDC_Setup accepts any)
    }
}

// A SETUP packet: what endpoint 0 does next (USB_SEND: *length bytes of *data, at most wLength; USB_RECEIVE: wLength
// bytes, at most *length, into *receive; USB_STATUS: the status stage alone; USB_STALL).
int chipsharp_usb_setup(const u8 *setup, const u8 **data, u32 *length, u8 **receive)
{
    u32 type = setup[0];
    u32 request = setup[1];
    u32 value = (u32)setup[2] | (u32)setup[3] << 8;
    u32 index = (u32)setup[4] | (u32)setup[5] << 8;
    after_status = AFTER_NOTHING;
    *length = 0;
#if __has_include("chipsharp_usb_class.h")
    int answered = chipsharp_usb_class_setup(setup, data, length, receive);
    if (answered >= 0)
    {
        return answered;
    }
#endif
    switch (type & TYPE_MASK)
    {
    case TYPE_STANDARD:
        return standard_request(type, request, value, index, data, length);
    case TYPE_CLASS:
        return class_request(type, request, value, index, data, length, receive);
    default:
        return USB_STALL;
    }
}

// The data stage of SET_LINE_CODING is in (count bytes of the 7).
void chipsharp_usb_received(u32 count)
{
#if __has_include("chipsharp_usb_class.h")
    chipsharp_usb_class_received(count);
#endif
    (void)count;
}

// The status stage of the request has ended: SET_ADDRESS's address now, the touch's reboot.
void chipsharp_usb_status_done(void)
{
    u8 after = after_status;
    after_status = AFTER_NOTHING;
    if (after == AFTER_ADDRESS)
    {
        chipsharp_usb_set_address(new_address);
    }
    else if (after == AFTER_LINE_STATE && (line_state & DTR) == 0)
    {
        u32 baud = (u32)line_coding[0] | (u32)line_coding[1] << 8 | (u32)line_coding[2] << 16 | (u32)line_coding[3] << 24;
        if (baud == 1200u)
        {
            chipsharp_usb_reboot();
        }
    }
}

// The bus was reset: address 0 (the driver's), unconfigured, the port closed.
void chipsharp_usb_bus_reset(void)
{
    configuration = 0;
    line_state = 0;
    after_status = AFTER_NOTHING;
    send_stuck = 0;
#if __has_include("chipsharp_usb_class.h")
    chipsharp_usb_class_configured(0);
#endif
}

// ---- The buffers' other ends, for the driver (with the runtime's interrupts masked, or in the USB interrupt) -------------

// True while the PC has the port open: configured, DTR or RTS on.
int chipsharp_usb_open(void)
{
    return configuration != 0 && line_state != 0;
}

// The next packet to send, at most max bytes, copied to the controller's buffer one byte at a time (to is the USB
// controller's RAM, which TinyUSB fills byte by byte too: rp2040_usb.c's unaligned_memcpy); how many. The PC took the
// one before: not stuck.
u32 chipsharp_usb_tx_take(volatile u8 *to, u32 max)
{
    u32 count = 0;
    while (count < max && send_tail != send_head)
    {
        to[count++] = send_buffer[send_tail % SEND_SIZE];
        send_tail++;
    }

    send_stuck = 0;
    return count;
}

// Room for another packet in the receive buffer.
int chipsharp_usb_rx_room(void)
{
    return RECEIVE_SIZE - (receive_head - receive_tail) >= PACKET;
}

// A packet the PC sent: count bytes of the controller's buffer (the driver takes one only while it fits).
void chipsharp_usb_rx_put(const volatile u8 *from, u32 count)
{
    for (u32 i = 0; i < count && receive_head - receive_tail < RECEIVE_SIZE; i++)
    {
        receive_buffer[receive_head % RECEIVE_SIZE] = from[i];
        receive_head++;
    }
}

// ---- The console ---------------------------------------------------------------------------------------------------

// count bytes to the console, as Arduino's Serial writes them (CDC.cpp, Serial_::write): dropped while the port is not
// open; else into the send buffer, which the driver empties a packet at a time; when it is full, the wait for room ends
// after SEND_LIMIT with nothing taken, and the bytes are dropped (until the PC takes some). The driver's events are
// handled here too while the wait polls, so that a write from an interrupt handler, or with interrupts off, still ends.
void chipsharp_usb_write(const char *bytes, u32 count)
{
    u32 i = 0;
    u32 since = chipsharp_usb_microseconds();
    while (i < count)
    {
        chipsharp_usb_wait_prepare();
        u32 state = chipsharp_usb_mask();
        if (!chipsharp_usb_open())
        {
            chipsharp_usb_unmask(state);
            return;
        }

        if (send_head - send_tail == SEND_SIZE)
        {
            chipsharp_usb_poll();
        }

        u32 moved = 0;
        while (i < count && send_head - send_tail < SEND_SIZE)
        {
            send_buffer[send_head % SEND_SIZE] = (u8)bytes[i++];
            send_head++;
            moved++;
        }

        if (moved != 0)
        {
            chipsharp_usb_send_ready();
        }

        u32 now = chipsharp_usb_microseconds();
        u32 stuck = send_stuck;
        chipsharp_usb_unmask(state);
        if (moved != 0)
        {
            since = now;
            continue;
        }

        if (stuck || now - since > SEND_LIMIT)
        {
            send_stuck = 1; // the PC is not reading: these bytes are dropped, and the next until it takes some
            return;
        }

        WAIT_IN_LIMIT();
    }
}

// Waits until what the console holds has gone (the port closed or the PC not reading ends it too): a failure's message
// is out before the chip stops.
void chipsharp_usb_flush(void)
{
    u32 since = chipsharp_usb_microseconds();
    u32 left = send_head - send_tail;
    for (;;)
    {
        chipsharp_usb_wait_prepare();
        u32 state = chipsharp_usb_mask();
        chipsharp_usb_poll();
        u32 now_left = send_head - send_tail;
        int busy = chipsharp_usb_open() && !send_stuck && (now_left != 0 || chipsharp_usb_sending());
        u32 now = chipsharp_usb_microseconds();
        chipsharp_usb_unmask(state);
        if (!busy)
        {
            return;
        }

        if (now_left != left)
        {
            left = now_left;
            since = now;
        }
        else if (now - since > SEND_LIMIT)
        {
            send_stuck = 1;
            return;
        }

        WAIT_IN_LIMIT();
    }
}

// The next byte the PC sent, waiting for it (asleep until an interrupt comes, or polling the driver when none can).
static u8 console_byte(void)
{
    for (;;)
    {
        chipsharp_usb_wait_prepare();
        u32 state = chipsharp_usb_mask();
        if (receive_head == receive_tail)
        {
            chipsharp_usb_poll();
        }

        int value = -1;
        if (receive_head != receive_tail)
        {
            value = receive_buffer[receive_tail % RECEIVE_SIZE];
            receive_tail++;
            chipsharp_usb_receive_ready();
        }

        chipsharp_usb_unmask(state);
        if (value >= 0)
        {
            return (u8)value;
        }

        chipsharp_usb_wait();
    }
}

// A byte read too far (not part of the char before it), which the next char starts with: 0x100 | the byte; 0 for none.
static u16 console_next;

// The second half (a low surrogate) of a char above U+FFFF, which the next Console.Read returns; 0 for none.
static u16 console_low_surrogate;

static u8 next_byte(void)
{
    if (console_next != 0)
    {
        u8 value = (u8)console_next;
        console_next = 0;
        return value;
    }

    return console_byte();
}

// Console.Read: the next char the PC sent, as .NET reads UTF-8 (the UART consoles' decoding): a char of one to three
// bytes, or the two halves of one of four bytes, and U+FFFD for each byte that is not part of a well-formed one. It never
// ends: a serial port has no end of input.
int chipsharp_usb_read(void)
{
    if (console_low_surrogate != 0)
    {
        u16 low = console_low_surrogate;
        console_low_surrogate = 0;
        return low;
    }

    u8 first = next_byte();
    u32 count;
    u32 value;
    u8 low = 0x80u; // the range the next byte must be in (the second one's is narrower after some firsts)
    u8 high = 0xbfu;
    if (first < 0x80u)
    {
        return first;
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

    for (u32 i = 0; i < count; i++)
    {
        u8 next = next_byte();
        if (next < low || next > high)
        {
            console_next = (u16)(0x100u | next);
            return 0xfffd;
        }

        value = (value << 6) | (next & 0x3fu);
        low = 0x80u;
        high = 0xbfu;
    }

    if (value >= 0x10000u)
    {
        value -= 0x10000u;
        console_low_surrogate = (u16)(0xdc00u | (value & 0x3ffu));
        return (int)(0xd800u | (value >> 10));
    }

    return (int)value;
}

// Console.KeyAvailable: 1 when chipsharp_usb_read has input waiting (the second half of a char it began, a byte it read
// too far, a byte in the receive buffer, polling the driver when it is empty as Console.Read does), else 0; never waits.
int chipsharp_usb_key_available(void)
{
    if (console_low_surrogate != 0 || console_next != 0)
    {
        return 1;
    }

    u32 state = chipsharp_usb_mask();
    if (receive_head == receive_tail)
    {
        chipsharp_usb_poll();
    }

    int waiting = receive_head != receive_tail;
    chipsharp_usb_unmask(state);
    return waiting;
}

// ---- The console's port as raw bytes (ChipSharp.Hardware.ConsolePort) ---------------------------------------------
//
// The same buffers, for a program that owns the port: no UTF-8, no line endings, and no time limit. A write waits for
// room for as long as the PC has the port open (its driver takes the packets as its program reads), and drops its bytes
// only while the port is closed; a read takes what the receive buffer holds and never waits. The PC's packets wait
// (NAK) while the receive buffer has no room for one, so no byte it sends is lost however long the program takes. Only
// the build of a program that uses it has this part (the build has chipsharp_console_port.h, ChipSharp.Abstractions'
// ConsolePortRuntime): every other program is compiled without it, to the byte.

#if __has_include("chipsharp_console_port.h")

// ConsolePort.Write: count bytes into the send buffer, as they are, waiting for room while the port is open (the
// driver's events handled while it polls, as in chipsharp_usb_write).
void chipsharp_usb_port_write(const u8 *bytes, u32 count)
{
    u32 i = 0;
    while (i < count)
    {
        chipsharp_usb_wait_prepare();
        u32 state = chipsharp_usb_mask();
        if (!chipsharp_usb_open())
        {
            chipsharp_usb_unmask(state);
            return;
        }

        if (send_head - send_tail == SEND_SIZE)
        {
            chipsharp_usb_poll();
        }

        u32 moved = 0;
        while (i < count && send_head - send_tail < SEND_SIZE)
        {
            send_buffer[send_head % SEND_SIZE] = bytes[i++];
            send_head++;
            moved++;
        }

        if (moved != 0)
        {
            chipsharp_usb_send_ready();
        }

        chipsharp_usb_unmask(state);
        if (moved == 0)
        {
            chipsharp_usb_wait();
        }
    }
}

// ConsolePort.Read: at most count bytes of the receive buffer into to; how many. The OUT endpoint takes the PC's next
// packet once there is room for it.
u32 chipsharp_usb_port_read(u8 *to, u32 count)
{
    u32 state = chipsharp_usb_mask();
    if (receive_head == receive_tail)
    {
        chipsharp_usb_poll();
    }

    u32 moved = 0;
    while (moved < count && receive_head != receive_tail)
    {
        to[moved++] = receive_buffer[receive_tail % RECEIVE_SIZE];
        receive_tail++;
    }

    if (moved != 0)
    {
        chipsharp_usb_receive_ready();
    }

    chipsharp_usb_unmask(state);
    return moved;
}

// ConsolePort.Available: how many bytes the receive buffer holds.
u32 chipsharp_usb_port_available(void)
{
    u32 state = chipsharp_usb_mask();
    if (receive_head == receive_tail)
    {
        chipsharp_usb_poll();
    }

    u32 count = receive_head - receive_tail;
    chipsharp_usb_unmask(state);
    return count;
}

// ConsolePort.Flush: waits until the PC has taken what the send buffer held, and the transfer has ended (the driver
// sends an empty packet after a full one that empties the buffer), for as long as the port is open.
void chipsharp_usb_port_flush(void)
{
    for (;;)
    {
        chipsharp_usb_wait_prepare();
        u32 state = chipsharp_usb_mask();
        chipsharp_usb_poll();
        int busy = chipsharp_usb_open() && (send_head != send_tail || chipsharp_usb_sending());
        chipsharp_usb_unmask(state);
        if (!busy)
        {
            return;
        }

        chipsharp_usb_wait();
    }
}
#endif
