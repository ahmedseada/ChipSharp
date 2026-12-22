// ChipSharp runtime for the ATmega32U4: its USB device controller as the console, a CDC ACM serial port (a "USB serial
// device" Windows 10 and 11 give their own usbser.sys, no driver to install), as the Arduino Leonardo's Serial is; and
// the reset into the bootloader when the PC opens that port at 1200 baud and closes it. Not yet tried on a real board.
//
// Freestanding, like atmega32u4_runtime.c. Written from the datasheet (ATmega16U4/32U4, Atmel-7766J 04/2016: chapter 21
// "USB Controller" and 22 "USB Device Operating Modes", the registers in 21.13 and 22.18) and checked step by step
// against two USB stacks that run on real boards: Arduino's (ArduinoCore-avr, cores/arduino: USBCore.cpp, CDC.cpp,
// USBCore.h, USBAPI.h), which the Leonardo and the Pro Micro run, and LUFA's (abcminiuser/lufa: LUFA/Drivers/USB/Core/
// AVR8, DeviceStandardReq.c), which Caterina, the bootloader, is built on. Where they differ, the comment says which is
// followed and why.
//
//   chipsharp_usb_start          start-up (from chipsharp_chip_init, interrupts off): the pads' regulator, the PLL (16 MHz
//                                / 2 to its 8 MHz input, 48 MHz out, straight to the controller), the clock on, the pull-up
//                                on D+ (attached, full speed): Arduino's USB_ClockEnable and attach
//   __vector_10 (USB_GEN)        the end of a bus reset (endpoint 0 set up again) and the start of each frame, every
//                                millisecond while the console holds bytes not sent (they are sent then)
//   __vector_11 (USB_COM)        endpoint 0's SETUP packets: the standard requests of enumeration and CDC's, in the
//                                interrupt, as Arduino's USBCore.cpp does (a program may wait in a loop for ever)
//   chipsharp_usb_write          the console's output: into endpoint 3 (bulk IN), while the port is open
//   ChipSharp_Runtime_ConsoleRead Console.Read: the next char from endpoint 2 (bulk OUT), UTF-8 decoded
//   ChipSharp_Runtime_ConsoleKeyAvailable  Console.KeyAvailable: whether Console.Read has input waiting; never waits
//   chipsharp_usb_before_halt    the program's end: the bytes held go out, and the USB port stays on, answering the PC
//   ChipSharp_Runtime_ConsolePort...  ChipSharp.Hardware.ConsolePort: the same endpoints as raw bytes (at the end)
//
// The device (its descriptors are in atmega32u4_board.h, which the runtime writes from the target: Atmega32u4Runtime's
// UsbDescriptors): Arduino's CDC function, the same interfaces and endpoints, with an interface association (device class
// EF/02/01): interface 0 (communications, ACM) with endpoint 1, interrupt IN, 16 bytes; interface 1 (data) with
// endpoint 2, bulk OUT, and endpoint 3, bulk IN, 64 bytes each, two banks each (Arduino's EP_DOUBLE_64; endpoint 1 one
// bank of 16, the size its descriptor gives). The ids are the target's ("usb": 1209:0001, pid.codes' test id, unless a
// board gives its own).
//
// The console's output, as Arduino's Serial: bytes go out only while the port is open (SET_CONTROL_LINE_STATE has DTR or
// RTS on, which a terminal sets when it opens the port); before, they are dropped, "just like with a UART" (CDC.cpp).
// Bytes fill a bank of 64; a full bank goes at once, a part-filled one at the next start of frame (1 ms), and a full one
// that ends what was written is followed by an empty packet, so that the PC's read ends. When the PC takes nothing for
// 100 ms (both banks full) the bytes are dropped, and the next ones are tried again only once it has taken some.
//
// The reset into the bootloader, as Arduino's CDC.cpp does it: SET_CONTROL_LINE_STATE with DTR off while the line coding
// (SET_LINE_CODING) is 1200 baud writes the bootloader's key, 0x7777, and starts the watchdog at 120 ms (WDTO_120MS),
// whose reset starts the bootloader (Caterina reads the key after a watchdog reset). The key goes at 0x0800, where
// Caterina reads it (Arduino's and SparkFun's Caterina.c: bootKeyPtr = 0x0800; SparkFun's reads its low byte, 0x77),
// unless the word at FLASHEND - 1 (0x7ffe) is 0xDCFB, a newer LUFA bootloader's signature, which reads it at RAMEND - 1
// (0x0afe). Over the old place, what was at 0x0800 is kept at RAMEND - 1 first, and put back when the reset is
// cancelled: any other SET_CONTROL_LINE_STATE (DTR on again, another speed) stops the watchdog, puts back what it ran
// with, and takes the key away. RAMEND - 1 and RAMEND are not the program's (atmega32u4.json: RAM is 2558 bytes).
//
// What is left out (neither the console nor the reset needs it): suspend and resume (the clock is not frozen, the
// controller keeps running; Arduino's core does not freeze it either), remote wake-up (bmAttributes says none), VBUS
// detection (the pull-up is on from start-up, as Arduino's), a serial number string (Windows then keeps the port number
// by the USB socket), the notification endpoint's messages (SERIAL_STATE: never sent, as Arduino's never sends one).

#include "chipsharp_hardware.h"
#define ATMEGA32U4_USB_DESCRIPTORS 1
#include "atmega32u4_board.h"

typedef unsigned char u8;
typedef unsigned int u16;
typedef long i32;
typedef unsigned long u32;

#define REG(address) (*(volatile u8 *)(u16)(address))

#define SREG 0x5f
#define SMCR 0x53
#define SMCR_IDLE 0x01u // SE, sleep mode idle
#define WDTCSR 0x60

// The interrupt enables of what the program may have started, turned off when it ends (chipsharp_usb_before_halt).
#define EIMSK 0x3d
#define PCICR 0x68
#define TIMSK0 0x6e
#define TIMSK1 0x6f
#define TIMSK3 0x71
#define TIMSK4 0x72
#define UCSR1B 0xc9
#define UCSR1B_INTERRUPTS 0xe0u // RXCIE1, TXCIE1, UDRIE1

// The PLL (DS 6.11.5, 6.11.6).
#define PLLCSR 0x49
#define PLLCSR_PINDIV 0x10u // 16 MHz in, divided by 2 to the PLL's 8 MHz
#define PLLCSR_PLLE 0x02u
#define PLLCSR_PLOCK 0x01u
#define PLLFRQ 0x52
#define PLLFRQ_48MHZ 0x04u  // PDIV3:0 0100: 48 MHz out, PLLUSB 0 (not halved), PINMUX 0 (the system clock in)

// The USB controller (DS 21.13, 22.18).
#define UHWCON 0xd7
#define UHWCON_UVREGE 0x01u // the pads' regulator
#define USBCON 0xd8
#define USBCON_USBE 0x80u
#define USBCON_FRZCLK 0x20u
#define USBCON_OTGPADE 0x10u
#define UDCON 0xe0           // DETACH 0x01, RMWKUP 0x02, LSM 0x04, RSTCPU 0x08: all 0 is attached, full speed
#define UDINT 0xe1
#define UDINT_SOFI 0x04u
#define UDINT_EORSTI 0x08u
#define UDINT_WRITABLE 0x7du // bits 7 and 1 are reserved: never written 1
#define UDIEN 0xe2
#define UDIEN_SOFE 0x04u
#define UDIEN_EORSTE 0x08u
#define UDADDR 0xe3
#define UDADDR_ADDEN 0x80u
#define UEINTX 0xe8
#define FIFOCON 0x80u
#define RWAL 0x20u
#define RXSTPI 0x08u
#define RXOUTI 0x04u
#define TXINI 0x01u
#define UENUM 0xe9
#define UERST 0xea
#define UECONX 0xeb
#define UECONX_STALLRQ 0x20u
#define UECONX_STALLRQC 0x10u
#define UECONX_RSTDT 0x08u
#define UECONX_EPEN 0x01u
#define UECFG0X 0xec
#define UECFG1X 0xed
#define UEIENX 0xf0
#define UEIENX_RXSTPE 0x08u
#define UEDATX 0xf1
#define UEBCLX 0xf2

// UEINTX written whole, as Arduino's USBCore.cpp writes it. A flag is cleared by writing 0 and kept by writing 1, but
// bit 2 of an IN endpoint is KILLBK, which a 1 sets (it kills the last bank written: DS 22.18.2), so the IN endpoint's
// release writes it 0.
#define SETUP_DONE 0xf2u   // ~(RXSTPI | RXOUTI | TXINI): Arduino's ClearSetupInt, also the status stage's RXOUTI left
#define EP0_SEND 0xfeu     // ~TXINI: Arduino's ClearIN (endpoint 0, an OUT endpoint: bit 2 is RXOUTI there)
#define EP0_RECEIVED 0xfbu // ~RXOUTI: Arduino's ClearOUT
#define IN_RELEASE 0x3au   // FIFOCON and TXINI 0, KILLBK 0: Arduino's ReleaseTX
#define OUT_RELEASE 0x6bu  // FIFOCON and RXOUTI 0: Arduino's ReleaseRX

// The endpoints: their UECFG0X (type, direction) and UECFG1X (size, banks, ALLOC), Arduino's EP_TYPE_* and EP_*_64.
#define EP_CONTROL 0
#define EP_ACM 1             // interrupt IN, 16 bytes, one bank
#define EP_RECEIVE 2         // bulk OUT, 64 bytes, two banks
#define EP_SEND 3            // bulk IN, 64 bytes, two banks
#define CONTROL_TYPE 0x00u
#define CONTROL_SIZE 0x32u   // 64 bytes, one bank, ALLOC (EP_SINGLE_64)
#define ACM_TYPE 0xc1u       // interrupt, IN (EP_TYPE_INTERRUPT_IN)
#define ACM_SIZE 0x12u       // 16 bytes, one bank, ALLOC (EP_SINGLE_16)
#define RECEIVE_TYPE 0x80u   // bulk, OUT (EP_TYPE_BULK_OUT)
#define SEND_TYPE 0x81u      // bulk, IN (EP_TYPE_BULK_IN)
#define DATA_SIZE 0x36u      // 64 bytes, two banks, ALLOC (EP_DOUBLE_64)
#define PACKET 64u

// The requests (USB 2.0 chapter 9; CDC 1.1 6.2; Arduino's USBCore.h).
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
#define TO_HOST 0x80u
#define TYPE_MASK 0x60u
#define TYPE_STANDARD 0x00u
#define RECIPIENT_MASK 0x1fu
#define RECIPIENT_DEVICE 0x00u
#define RECIPIENT_ENDPOINT 0x02u
#define CLASS_INTERFACE_IN 0xa1u  // device to host, class, interface
#define CLASS_INTERFACE_OUT 0x21u // host to device, class, interface
#define ENDPOINT_HALT 0

// The reset into the bootloader (CDC.cpp, USBCore.h: MAGIC_KEY, MAGIC_KEY_POS, NEW_LUFA_SIGNATURE).
#define MAGIC_KEY 0x7777u
#define MAGIC_KEY_POS 0x0800u
#define RAMEND_KEY 0x0afeu        // RAMEND - 1
#define LUFA_SIGNATURE_AT 0x7ffeu // FLASHEND - 1
#define NEW_LUFA_SIGNATURE 0xdcfbu
#define WDT_CHANGE 0x18u          // WDCE, WDE
#define WDT_120MS 0x0bu           // WDE, WDP 0011: 16K cycles of the 128 kHz oscillator, 0.125 s (WDTO_120MS)

// Time limits, in half microseconds (Timer1's counts): how long the PLL may take to lock, how long a control transfer
// waits for the host, and how long the console waits for room before it drops its bytes.
#define PLL_LIMIT 20000u          // 10 ms ("several ms": DS 6.11.5)
#define SETTLE 2000u              // 1 ms after the lock, as Arduino's USB_ClockEnable waits (for macOS)
#define CONTROL_LIMIT 200000ul    // 100 ms
#define SEND_LIMIT 200000ul       // 100 ms

// In atmega32u4_runtime.c.
u16 chipsharp_timer1_count(void);

static u8 started;                // the controller is on (the PLL locked)
static volatile u8 configuration; // SET_CONFIGURATION's value: 0 until the PC has configured the device
static volatile u8 line_state;    // SET_CONTROL_LINE_STATE's: bit 0 DTR, bit 1 RTS
// SET_LINE_CODING's 7 bytes: the speed (little-endian), stop bits, parity, data bits; 115200 8N1 until the PC sets them
// (not Arduino's 57600 with no data bits: any speed but 1200 will do)
static u8 line_coding[7] = {0x00, 0xc2, 0x01, 0x00, 0, 0, 8};
static u8 watchdog_before; // WDTCSR before the reset started, for a cancel (Arduino's wdtcsr_save)
static volatile u8 send_pending; // SEND_PART: a bank part-filled; SEND_EMPTY: an empty packet is owed (the last was full)
static u8 send_stuck;            // the PC took nothing for SEND_LIMIT: bytes are dropped until it takes some

#define SEND_PART 0x01u
#define SEND_EMPTY 0x02u

static u8 interrupts_off(void)
{
    u8 sreg = REG(SREG);
    __asm__ volatile("cli" ::: "memory");
    return sreg;
}

static void interrupts_back(u8 sreg)
{
    __asm__ volatile("" ::: "memory");
    REG(SREG) = sreg;
}

// ---- Start-up ----------------------------------------------------------------------------------------------------

// Waits until count half microseconds have passed since Timer1's count was from, or until done() (when given) says so:
// 1 when it did, else 0.
static u8 wait_for(u16 count, u8 (*done)(void))
{
    u16 from = chipsharp_timer1_count();
    while ((u16)(chipsharp_timer1_count() - from) < count)
    {
        if (done != 0 && done())
        {
            return 1;
        }
    }

    return 0;
}

static u8 pll_locked(void)
{
    return (REG(PLLCSR) & PLLCSR_PLOCK) != 0;
}

// Arduino's USBDevice.attach (USB_ClockEnable, then the interrupts), with LUFA's first step: the controller off (USBE 0
// resets it, and the OTG pad off: LUFA's USB_Init does that for "bootloaders that fail to turn off the OTG pad before
// running the loaded application"), so that the program starts from the reset state whatever ran before it; LUFA's
// PLLFRQ (its reset value, written as LUFA writes it). Interrupts are still off: they come once the program starts.
void chipsharp_usb_start(void)
{
    REG(USBCON) = 0;
    REG(UHWCON) = UHWCON_UVREGE;
    REG(USBCON) = USBCON_USBE | USBCON_FRZCLK;
    REG(PLLFRQ) = PLLFRQ_48MHZ;
    REG(PLLCSR) = PLLCSR_PINDIV;
    REG(PLLCSR) = PLLCSR_PINDIV | PLLCSR_PLLE;
    if (!wait_for(PLL_LIMIT, pll_locked))
    {
        // no USB clock: the console has nowhere to go (its bytes are dropped), the board is reset by hand to flash it
        REG(PLLCSR) = 0;
        REG(USBCON) = 0;
        return;
    }

    wait_for(SETTLE, 0);
    REG(USBCON) = USBCON_USBE | USBCON_OTGPADE; // the clock on (FRZCLK 0), the VBUS pad on
    REG(UDCON) = 0;                             // attached (the pull-up on D+), full speed
    REG(UDINT) = 0;
    REG(UDIEN) = UDIEN_EORSTE;
    started = 1;
}

// ---- Endpoint 0 --------------------------------------------------------------------------------------------------

// Waits until endpoint 0's UEINTX has one of the flags of mask: those flags, or 0 when the transfer is over first (a new
// SETUP came, the bus was reset, or the host did not go on for CONTROL_LIMIT). Arduino's WaitIN and WaitOUT wait for
// ever; LUFA's give up when the device is detached: these give up as LUFA's do, on what this device can see.
static u8 ep0_wait(u8 mask)
{
    u16 last = chipsharp_timer1_count();
    u32 waited = 0;
    for (;;)
    {
        u8 flags = REG(UEINTX);
        if ((flags & mask) != 0)
        {
            return flags & mask;
        }

        if ((flags & RXSTPI) != 0 || (REG(UDINT) & UDINT_EORSTI) != 0)
        {
            return 0;
        }

        u16 now = chipsharp_timer1_count();
        waited += (u16)(now - last);
        last = now;
        if (waited > CONTROL_LIMIT)
        {
            return 0;
        }
    }
}

// The data stage of a request to the host: count bytes (from RAM, or from flash when flash is given), at most asked (the
// request's wLength), in packets of 64; an empty packet after a full one when what is sent is shorter than asked (USB 2.0
// 5.5.3). LUFA's Endpoint_Write_Control_Stream: each packet when the bank is free (TXINI), and an OUT (RXOUTI: the host
// has gone on to the status stage) ends it. The status stage itself, the host's empty OUT, is left to the next SETUP's
// SETUP_DONE, as Arduino's interrupt leaves it.
static void ep0_send(const u8 *ram, const __flash u8 *flash, u16 count, u16 asked)
{
    if (count > asked)
    {
        count = asked;
    }

    u16 sent = 0;
    u8 last = PACKET;
    while (sent < count || (last == PACKET && count < asked))
    {
        if (ep0_wait(TXINI | RXOUTI) != TXINI)
        {
            return;
        }

        u8 n = count - sent > PACKET ? PACKET : (u8)(count - sent);
        for (u8 i = 0; i < n; i++)
        {
            REG(UEDATX) = flash != 0 ? flash[sent + i] : ram[sent + i];
        }

        REG(UEINTX) = EP0_SEND;
        sent += n;
        last = n;
    }
}

// The status stage of a request from the host: an empty IN packet (LUFA's Endpoint_ClearStatusStage).
static void ep0_status(void)
{
    if (ep0_wait(TXINI) != 0)
    {
        REG(UEINTX) = EP0_SEND;
    }
}

// The data stage of a request from the host: up to count bytes of its one OUT packet (SET_LINE_CODING's 7), then its
// status stage. 0 when the host did not send it.
static u8 ep0_receive(u8 *bytes, u8 count)
{
    if (ep0_wait(RXOUTI) == 0)
    {
        return 0;
    }

    u8 n = REG(UEBCLX);
    for (u8 i = 0; i < n && i < count; i++)
    {
        bytes[i] = REG(UEDATX);
    }

    REG(UEINTX) = EP0_RECEIVED;
    ep0_status();
    return 1;
}

// SET_CONFIGURATION: endpoints 1, 2 and 3 set up in order (DS 21.9: the memory is allocated from endpoint 0 up), as
// Arduino's InitEndpoints, then reset (UERST), as it does. Each is disabled first, which resets its data toggle (DS
// 22.6), as LUFA's Endpoint_ConfigureEndpoint does: a configuration starts every endpoint at DATA0 (USB 2.0 9.1.1.5),
// also when the PC configures the device again without a bus reset (Arduino's leaves the toggles as they were).
static void configure(void)
{
    static const __flash u8 types[3] = {ACM_TYPE, RECEIVE_TYPE, SEND_TYPE};
    static const __flash u8 sizes[3] = {ACM_SIZE, DATA_SIZE, DATA_SIZE};
    for (u8 i = 0; i < 3; i++)
    {
        REG(UENUM) = (u8)(i + 1);
        REG(UECONX) = 0;
        REG(UECONX) = UECONX_EPEN;
        REG(UECFG0X) = types[i];
        REG(UECFG1X) = sizes[i];
    }

    REG(UERST) = 0x0e; // endpoints 1-3 (Arduino resets 1-6: 0x7e; 4-6 are not used here)
    REG(UERST) = 0;
    REG(UENUM) = EP_CONTROL;
}

// CLEAR_FEATURE and SET_FEATURE of ENDPOINT_HALT on endpoint 1-3, as LUFA's USB_Device_ClearSetFeature (Arduino's
// ignores them): SET stalls the endpoint; CLEAR stops the stall, empties the endpoint and resets its data toggle, as USB
// 2.0 9.4.5 wants (a host clears a halt to start a pipe afresh, and then sends DATA0). 0 for another endpoint.
static u8 endpoint_halt(u8 endpoint, u8 set)
{
    endpoint &= 0x0f;
    if (endpoint < EP_ACM || endpoint > EP_SEND)
    {
        return 0;
    }

    REG(UENUM) = endpoint;
    if (set)
    {
        REG(UECONX) = UECONX_STALLRQ | UECONX_EPEN;
    }
    else
    {
        REG(UECONX) = UECONX_STALLRQC | UECONX_EPEN;
        REG(UERST) = (u8)(1u << endpoint);
        REG(UERST) = 0;
        REG(UECONX) = UECONX_RSTDT | UECONX_EPEN;
        if (endpoint == EP_SEND)
        {
            send_pending = 0;
        }
    }

    REG(UENUM) = EP_CONTROL;
    return 1;
}

// The reset into the bootloader, on SET_CONTROL_LINE_STATE (CDC.cpp's CDC_Setup, step by step; see the top).
static void line_state_changed(void)
{
    volatile u16 *key = (volatile u16 *)MAGIC_KEY_POS;
    volatile u16 *saved = (volatile u16 *)RAMEND_KEY;
    if (*(const __flash u16 *)LUFA_SIGNATURE_AT == NEW_LUFA_SIGNATURE)
    {
        key = saved;
    }

    u32 baud = (u32)line_coding[0] | (u32)line_coding[1] << 8 | (u32)line_coding[2] << 16 | (u32)line_coding[3] << 24;
    if (baud == 1200 && (line_state & 0x01u) == 0)
    {
        if (key != saved && *key != MAGIC_KEY)
        {
            *saved = *key;
        }

        *key = MAGIC_KEY;
        watchdog_before = REG(WDTCSR);
        // avr-libc's wdt_enable(WDTO_120MS): WDR, then WDCE and WDE, then WDE and the time within 4 cycles (DS 8.11.1);
        // interrupts are off here (this is the USB_COM interrupt)
        __asm__ volatile(
            "wdr\n\t"
            "sts %[wdtcsr], %[change]\n\t"
            "sts %[wdtcsr], %[value]\n\t"
            :
            : [wdtcsr] "n"(WDTCSR), [change] "r"((u8)WDT_CHANGE), [value] "r"((u8)WDT_120MS)
            : "memory");
    }
    else if (*key == MAGIC_KEY)
    {
        // DTR on again (a PC may toggle it while it sets a port up) or another speed: the reset is cancelled
        u8 before = watchdog_before;
        __asm__ volatile(
            "wdr\n\t"
            "sts %[wdtcsr], %[change]\n\t"
            "sts %[wdtcsr], %[value]\n\t"
            :
            : [wdtcsr] "n"(WDTCSR), [change] "r"((u8)WDT_CHANGE), [value] "r"(before)
            : "memory");
        *key = key != saved ? *saved : 0;
    }
}

// A standard request (USB 2.0 9.4): 1 when it was answered, 0 for a STALL.
static u8 standard_request(u8 type, u8 request, u16 value, u16 index, u16 length)
{
    u8 two[2] = {0, 0};
    switch (request)
    {
    case GET_STATUS:
        // device: bus-powered, no remote wake-up (Arduino's _usbCurrentStatus, 0 here); an endpoint: its halt
        if ((type & RECIPIENT_MASK) == RECIPIENT_ENDPOINT && (u8)(index & 0x0f) >= EP_ACM && (u8)(index & 0x0f) <= EP_SEND)
        {
            REG(UENUM) = (u8)(index & 0x0f);
            two[0] = (REG(UECONX) & UECONX_STALLRQ) != 0;
            REG(UENUM) = EP_CONTROL;
        }

        ep0_send(two, 0, 2, length);
        return 1;

    case CLEAR_FEATURE:
    case SET_FEATURE:
        if ((type & RECIPIENT_MASK) == RECIPIENT_ENDPOINT && value == ENDPOINT_HALT
            && !endpoint_halt((u8)index, request == SET_FEATURE))
        {
            return 0;
        }

        ep0_status(); // a device feature (remote wake-up): accepted, as Arduino's, and nothing done
        return 1;

    case SET_ADDRESS:
        // DS 22.7: UADD first, ADDEN 0; the status stage's empty IN; then ADDEN ("ADDEN and UADD shall not be written at
        // the same time"), as LUFA's USB_Device_SetAddress (Arduino's writes both after the status stage)
        REG(UDADDR) = (u8)(value & 0x7f);
        ep0_status();
        if (ep0_wait(TXINI) != 0)
        {
            REG(UDADDR) = (u8)(value & 0x7f) | UDADDR_ADDEN;
        }

        return 1;

    case GET_DESCRIPTOR:
    {
        u8 kind = (u8)(value >> 8);
        u8 which = (u8)value;
        const __flash u8 *descriptor = 0;
        u16 size = 0;
        if (kind == 1)
        {
            descriptor = usb_device_descriptor;
            size = sizeof usb_device_descriptor;
        }
        else if (kind == 2 && which == 0)
        {
            descriptor = usb_configuration_descriptor;
            size = sizeof usb_configuration_descriptor;
        }
        else if (kind == 3 && which == 0)
        {
            descriptor = usb_string_languages;
            size = sizeof usb_string_languages;
        }
        else if (kind == 3 && which == 1)
        {
            descriptor = usb_string_manufacturer;
            size = sizeof usb_string_manufacturer;
        }
        else if (kind == 3 && which == 2)
        {
            descriptor = usb_string_product;
            size = sizeof usb_string_product;
        }
        else
        {
            return 0; // another descriptor (a full-speed device has no device qualifier: STALL, USB 2.0 9.6.2)
        }

        ep0_send(0, descriptor, size, length);
        return 1;
    }

    case GET_CONFIGURATION:
        two[0] = configuration;
        ep0_send(two, 0, 1, length);
        return 1;

    case SET_CONFIGURATION:
        if ((type & RECIPIENT_MASK) != RECIPIENT_DEVICE || (u8)value > 1)
        {
            return 0;
        }

        if ((u8)value != 0)
        {
            configure();
        }

        configuration = (u8)value;
        send_pending = 0;
        send_stuck = 0;
        ep0_status();
        return 1;

    case GET_INTERFACE:
        ep0_send(two, 0, 1, length); // alternate setting 0 (Arduino answers with no byte)
        return 1;

    case SET_INTERFACE:
        if (value != 0)
        {
            return 0;
        }

        ep0_status();
        return 1;

    default:
        return 0;
    }
}

// CDC's requests to interface 0 (CDC 1.1 6.2.12-6.2.15; Arduino's CDC_Setup).
static u8 class_request(u8 type, u8 request, u16 value, u16 index, u16 length)
{
    if ((u8)index != 0)
    {
        return 0;
    }

    if (type == CLASS_INTERFACE_IN && request == GET_LINE_CODING)
    {
        ep0_send(line_coding, 0, sizeof line_coding, length);
        return 1;
    }

    if (type != CLASS_INTERFACE_OUT)
    {
        return 0;
    }

    switch (request)
    {
    case SET_LINE_CODING:
        return ep0_receive(line_coding, sizeof line_coding);

    case SET_CONTROL_LINE_STATE:
        line_state = (u8)value;
        send_stuck = 0;
        line_state_changed();
        ep0_status();
        return 1;

    case SEND_BREAK:
        ep0_status();
        return 1;

    default:
        return 0; // LUFA stalls a request it does not know; Arduino's CDC_Setup accepts any from the host
    }
}

// USB_COM (DS Table 9-1, vector 12): only endpoint 0's RXSTPE is on, so a SETUP came (Arduino's ISR(USB_COM_vect)).
__attribute__((signal)) void __vector_11(void)
{
    REG(UENUM) = EP_CONTROL;
    if ((REG(UEINTX) & RXSTPI) == 0)
    {
        return;
    }

    u8 setup[8];
    for (u8 i = 0; i < 8; i++)
    {
        setup[i] = REG(UEDATX);
    }

    REG(UEINTX) = SETUP_DONE;
    u8 type = setup[0];
    u8 request = setup[1];
    u16 value = (u16)setup[3] << 8 | setup[2];
    u16 index = (u16)setup[5] << 8 | setup[4];
    u16 length = (u16)setup[7] << 8 | setup[6];
    u8 answered = (type & TYPE_MASK) == TYPE_STANDARD ? standard_request(type, request, value, index, length)
                                                       : class_request(type, request, value, index, length);
    if (!answered)
    {
        REG(UENUM) = EP_CONTROL;
        REG(UECONX) = UECONX_STALLRQ | UECONX_EPEN; // Arduino's Stall(); the next SETUP clears it (DS 22.11.1)
    }
}

// ---- The bus's events --------------------------------------------------------------------------------------------

// What the console holds goes out, with interrupts off: a part-filled bank, or the empty packet a full one owes; once
// nothing is left, the start-of-frame interrupt stops.
static void flush(void)
{
    REG(UENUM) = EP_SEND;
    if (REG(UEBCLX) != 0)
    {
        REG(UEINTX) = IN_RELEASE;
        send_pending = 0;
    }
    else if ((send_pending & SEND_EMPTY) != 0 && (REG(UEINTX) & RWAL) != 0)
    {
        REG(UEINTX) = IN_RELEASE;
        send_pending = 0;
    }
    else if ((send_pending & SEND_EMPTY) == 0)
    {
        send_pending = 0;
    }

    if (send_pending == 0)
    {
        REG(UDIEN) &= (u8)~UDIEN_SOFE;
    }
}

// USB_GEN (DS Table 9-1, vector 11): the end of a bus reset sets endpoint 0 up again (Arduino's InitEP(0,
// EP_TYPE_CONTROL, EP_SINGLE_64) and RXSTPE), the device unconfigured; a start of frame sends what the console holds
// (Arduino's USB_Flush in its SOF). Only the flags seen are cleared.
__attribute__((signal)) void __vector_10(void)
{
    u8 events = REG(UDINT) & (UDINT_EORSTI | UDINT_SOFI);
    REG(UDINT) = UDINT_WRITABLE & (u8)~events;
    if ((events & UDINT_EORSTI) != 0)
    {
        REG(UENUM) = EP_CONTROL;
        REG(UECONX) = UECONX_EPEN;
        REG(UECFG0X) = CONTROL_TYPE;
        REG(UECFG1X) = CONTROL_SIZE;
        REG(UEIENX) = UEIENX_RXSTPE;
        configuration = 0;
        line_state = 0;
        send_pending = 0;
        send_stuck = 0;
        REG(UDIEN) = UDIEN_EORSTE;
    }

    if ((events & UDINT_SOFI) != 0 && send_pending != 0)
    {
        flush();
    }
}

// ---- The console -------------------------------------------------------------------------------------------------

// A byte to send: in flash when its address has bit 15 set (0x8000 + its flash address, as the code generator gives its
// constants), in RAM otherwise; failure messages are in RAM.
static u8 byte_at(const char *address, u8 from_program)
{
    u16 bits = (u16)address;
    return from_program && (bits & 0x8000u) != 0 ? *(const __flash u8 *)(bits & 0x7fffu) : (u8)*address;
}

// count bytes to the console (endpoint 3), as Arduino's USB_Send: dropped while the port is not open (CDC.cpp's
// Serial_::write: lineState 0); else into the bank, a full bank sent at once (IN_RELEASE), a part-filled one left for
// the next start of frame. With interrupts off while endpoint 3 is selected (Arduino's LockEP), as the interrupts select
// endpoints of their own; a wait for room leaves them as they were.
void chipsharp_usb_write(const char *bytes, unsigned int count, u8 from_program)
{
    unsigned int i = 0;
    u16 last = chipsharp_timer1_count();
    u32 waited = 0;
    while (i < count)
    {
        u8 sreg = interrupts_off();
        if (!started || configuration == 0 || line_state == 0)
        {
            interrupts_back(sreg);
            return;
        }

        REG(UENUM) = EP_SEND;
        if ((REG(UEINTX) & RWAL) != 0)
        {
            do
            {
                REG(UEDATX) = byte_at(bytes + i, from_program);
                i++;
            } while (i < count && (REG(UEINTX) & RWAL) != 0);

            if ((REG(UEINTX) & RWAL) == 0)
            {
                REG(UEINTX) = IN_RELEASE; // full: sent now; it owes an empty packet if nothing follows
                send_pending = SEND_EMPTY;
            }
            else
            {
                send_pending = SEND_PART;
            }

            REG(UDIEN) |= UDIEN_SOFE;
            send_stuck = 0;
            waited = 0;
            interrupts_back(sreg);
            continue;
        }

        interrupts_back(sreg);
        u16 now = chipsharp_timer1_count();
        waited += (u16)(now - last);
        last = now;
        if (send_stuck || waited > SEND_LIMIT)
        {
            send_stuck = 1; // the PC is not reading: these bytes are dropped, and the next until it takes some
            return;
        }
    }
}

// The next byte from the console (endpoint 2), or -1: LUFA's CDC_Device_ReceiveByte (a packet in, RXOUTI, a byte of
// it; the bank freed when it is empty, which an empty packet is at once). The bytes wait in the endpoint's two banks
// (the PC is told to wait while both are full), so none is lost however long the program takes.
static i32 receive(void)
{
    i32 value = -1;
    u8 sreg = interrupts_off();
    if (started && configuration != 0)
    {
        REG(UENUM) = EP_RECEIVE;
        if ((REG(UEINTX) & RXOUTI) != 0)
        {
            if (REG(UEBCLX) != 0)
            {
                value = REG(UEDATX);
            }

            if (REG(UEBCLX) == 0)
            {
                REG(UEINTX) = OUT_RELEASE;
            }
        }
    }

    interrupts_back(sreg);
    return value;
}

// A byte read too far (not part of the char before it), which the next char starts with; -1 for none.
static i32 console_next = -1;

// The second half (a low surrogate) of a char above U+FFFF, which the next Console.Read returns; 0 for none.
static u16 console_low_surrogate;

// The next byte of the console's input, waiting for it (polling: a byte that comes raises no interrupt here).
static u8 console_byte(void)
{
    if (console_next >= 0)
    {
        u8 value = (u8)console_next;
        console_next = -1;
        return value;
    }

    for (;;)
    {
        i32 value = receive();
        if (value >= 0)
        {
            return (u8)value;
        }
    }
}

// Console.Read: the next char of the console's input, as .NET reads UTF-8 (the Uno's atmega328p_uart.c, the same
// decoding): a char of one to three bytes, or the two halves of one of four bytes, and U+FFFD for each byte that is not
// part of a well-formed one. It never ends: a serial port has no end of input.
i32 ChipSharp_Runtime_ConsoleRead(void)
{
    if (console_low_surrogate != 0)
    {
        u16 low = console_low_surrogate;
        console_low_surrogate = 0;
        return low;
    }

    u8 first = console_byte();
    u8 count;
    u32 value;
    u8 low = 0x80u;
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
        low = first == 0xe0u ? 0xa0u : low;
        high = first == 0xedu ? 0x9fu : high;
    }
    else if (first >= 0xf0u && first <= 0xf4u)
    {
        count = 3;
        value = first & 0x07u;
        low = first == 0xf0u ? 0x90u : low;
        high = first == 0xf4u ? 0x8fu : high;
    }
    else
    {
        return 0xfffd;
    }

    for (u8 i = 0; i < count; i++)
    {
        u8 next = console_byte();
        if (next < low || next > high)
        {
            console_next = next;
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
        return (i32)(0xd800u | (value >> 10));
    }

    return (i32)value;
}

// Console.KeyAvailable: 1 when Console.Read has input waiting (the second half of a char it began, a byte it read too
// far, a byte of a packet in endpoint 2, as receive looks: an empty packet's bank freed first, as receive frees it),
// else 0; never waits, and takes no byte.
i32 ChipSharp_Runtime_ConsoleKeyAvailable(void)
{
    if (console_low_surrogate != 0 || console_next >= 0)
    {
        return 1;
    }

    i32 waiting = 0;
    u8 sreg = interrupts_off();
    if (started && configuration != 0)
    {
        REG(UENUM) = EP_RECEIVE;
        if ((REG(UEINTX) & RXOUTI) != 0 && REG(UEBCLX) == 0)
        {
            REG(UEINTX) = OUT_RELEASE;
        }

        waiting = (REG(UEINTX) & RXOUTI) != 0 && REG(UEBCLX) != 0;
    }

    interrupts_back(sreg);
    return waiting;
}

// ---- The program's end -------------------------------------------------------------------------------------------

// The program ended or failed (chipsharp_before_halt): what the console holds goes out, the program's own interrupts
// stop (the external and pin change interrupts, the timers', USART1's), and the CPU sleeps between the USB port's
// interrupts for ever, so that the PC can still open the port at 1200 baud to reset the chip into its bootloader (on
// the Uno that reset is the USB chip's DTR, which needs no program). Returns at once when the port never started.
void chipsharp_usb_before_halt(void)
{
    if (!started)
    {
        return;
    }

    __asm__ volatile("cli" ::: "memory");
    REG(EIMSK) = 0;
    REG(PCICR) = 0;
    REG(TIMSK0) = 0;
    REG(TIMSK1) = 0;
    REG(TIMSK3) = 0;
    REG(TIMSK4) = 0;
    REG(UCSR1B) &= (u8)~UCSR1B_INTERRUPTS;
    if (send_pending != 0)
    {
        REG(UDIEN) |= UDIEN_SOFE;
    }

    REG(SMCR) = SMCR_IDLE;
    for (;;)
    {
        __asm__ volatile("sei\n\tsleep\n\tcli" ::: "memory");
    }
}

// ---- The console's port as raw bytes (ChipSharp.Hardware.ConsolePort) --------------------------------------------
//
// The same endpoints, for a program that owns the port (its build has chipsharp_console_port.h, and
// atmega32u4_runtime.c's chipsharp_failure_write writes nothing then): no UTF-8, no line endings, no time limit. A write
// waits for a bank with room for as long as the PC has the port open (DTR or RTS on), and drops its bytes only while it
// is closed; a part-filled bank goes at the next start of frame, as the console's. A read never waits: the bytes of
// endpoint 2's banks are moved into a buffer of PORT_RECEIVE_SIZE bytes (only while it has room: the rest stay in the
// banks, and the PC is told to wait while both are full), so no byte is lost however long the program takes, and
// Available counts what the buffer holds. The bytes written may be in flash (an address with bit 15 set, the program's
// constants), as Console.Write's. The 1200-baud touch still resets the chip into its bootloader. Only the build of a
// program that uses it has this part: every other program is compiled without it, to the byte.

#if __has_include("chipsharp_console_port.h")

#define UESTA0X 0xee
#define NBUSYBK 0x03u // the banks of the selected endpoint that hold a packet

#define PORT_RECEIVE_SIZE 64u // a power of two
static u8 port_buffer[PORT_RECEIVE_SIZE];
static u8 port_head; // bytes put in, wrapping at 256; port_head - port_tail wait
static u8 port_tail;

// Endpoint 2's bytes into the buffer while it has room, with interrupts off (they select endpoints of their own).
static void port_take_in(void)
{
    if (!started || configuration == 0)
    {
        return;
    }

    REG(UENUM) = EP_RECEIVE;
    while ((u8)(port_head - port_tail) < PORT_RECEIVE_SIZE && (REG(UEINTX) & RXOUTI) != 0)
    {
        if (REG(UEBCLX) != 0)
        {
            port_buffer[port_head % PORT_RECEIVE_SIZE] = REG(UEDATX);
            port_head++;
        }

        if (REG(UEBCLX) == 0)
        {
            REG(UEINTX) = OUT_RELEASE; // the bank free for the PC's next packet
        }
    }
}

void ChipSharp_Runtime_ConsolePortOpen(void)
{
}

void ChipSharp_Runtime_ConsolePortWrite(const chipsharp_u8 *data, chipsharp_i32 count)
{
    chipsharp_i32 i = 0;
    while (i < count)
    {
        u8 sreg = interrupts_off();
        if (!started || configuration == 0 || line_state == 0)
        {
            interrupts_back(sreg);
            return; // the port is closed: dropped
        }

        REG(UENUM) = EP_SEND;
        if ((REG(UEINTX) & RWAL) != 0)
        {
            do
            {
                u16 bits = (u16)(data + i);
                REG(UEDATX) = (bits & 0x8000u) != 0 ? *(const __flash u8 *)(bits & 0x7fffu) : data[i];
                i++;
            } while (i < count && (REG(UEINTX) & RWAL) != 0);

            if ((REG(UEINTX) & RWAL) == 0)
            {
                REG(UEINTX) = IN_RELEASE; // full: sent now; it owes an empty packet if nothing follows
                send_pending = SEND_EMPTY;
            }
            else
            {
                send_pending = SEND_PART;
            }

            REG(UDIEN) |= UDIEN_SOFE;
            send_stuck = 0;
        }

        interrupts_back(sreg);
    }
}

chipsharp_i32 ChipSharp_Runtime_ConsolePortRead(chipsharp_u8 *data, chipsharp_i32 count)
{
    chipsharp_i32 moved = 0;
    u8 sreg = interrupts_off();
    port_take_in();
    while (moved < count && port_head != port_tail)
    {
        data[moved++] = port_buffer[port_tail % PORT_RECEIVE_SIZE];
        port_tail++;
        port_take_in();
    }

    interrupts_back(sreg);
    return moved;
}

chipsharp_i32 ChipSharp_Runtime_ConsolePortAvailable(void)
{
    u8 sreg = interrupts_off();
    port_take_in();
    u8 count = (u8)(port_head - port_tail);
    interrupts_back(sreg);
    return count;
}

// Waits while the port is open until what was written has gone: a part-filled bank sent, the empty packet a full one
// owes sent, and no bank of endpoint 3 holding a packet the PC has not taken.
void ChipSharp_Runtime_ConsolePortFlush(void)
{
    for (;;)
    {
        u8 sreg = interrupts_off();
        if (!started || configuration == 0 || line_state == 0)
        {
            interrupts_back(sreg);
            return;
        }

        REG(UENUM) = EP_SEND;
        if ((send_pending & SEND_PART) != 0)
        {
            if (REG(UEBCLX) != 0)
            {
                REG(UEINTX) = IN_RELEASE; // the part-filled bank, now: a short packet, which ends the transfer
            }

            send_pending = 0;
        }
        else if ((send_pending & SEND_EMPTY) != 0)
        {
            if ((REG(UEINTX) & RWAL) != 0)
            {
                REG(UEINTX) = IN_RELEASE; // the empty packet that ends the transfer
                send_pending = 0;
            }
        }
        else if ((REG(UESTA0X) & NBUSYBK) == 0)
        {
            interrupts_back(sreg);
            return; // the PC has taken every packet
        }

        interrupts_back(sreg);
    }
}

chipsharp_i32 ChipSharp_Runtime_ConsolePortConnected(void)
{
    return started && configuration != 0 && line_state != 0;
}
#endif
