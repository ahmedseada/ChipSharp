// ChipSharp runtime for the STM32F103C8: the console on the chip's own USB port, for a board whose "consolePort" is
// "usb" (the board "bluepill-usb": the Blue Pill's USB port is wired to the chip's USB, PA11 D- and PA12 D+, and the
// board has no USB-serial chip). Stm32f103Runtime builds this file in then, and only then. Not yet tried on a real
// board.
//
// The USB device is chipsharp_usb_cdc.c's CDC ACM function (the same on every chip), on the chip's "USB full-speed device
// interface" (RM0008 Rev 21 chapter 23), which this file drives: the controller and what is the STM32F103's in one file,
// as it is the only chip of ChipSharp with this controller so far. Written from RM0008 and checked step by step against
// TinyUSB's driver of the same block (hathach/tinyusb 0.18.0, MIT: src/portable/st/stm32_fsdev/dcd_stm32_fsdev.c and
// fsdev_type.h); no code of it is copied. What the ARMv7-M chips' USB files share is compiled in its object
// (armv7m_usb.h: the masks, the console's waits, the time, the system reset; armv7m_usb_console.h: the console's
// functions and the program's end).
//
//   stm32f103_usb_start          from chipsharp_chip_init: D+ held low for 10 ms (below), then the peripheral's clock
//                                (RCC_APB1ENR.USBEN), its analog part on (CNTR's PDWN cleared, then tSTARTUP, 1 us at
//                                most: DS5319 Rev 20 Table 44), out of reset (FRES cleared), ISTR cleared, the buffer
//                                table at 0 (BTABLE), the interrupts of correct transfers and bus resets (CTRM, RESETM),
//                                and its interrupt in the NVIC (RM0008 23.4.2, "System and power-on reset")
//   chipsharp_isr_irq20          USB_LP_CAN_RX0 (RM0008 Table 63; the SVD names it CAN1_RX0): "USB low-priority interrupt
//                                (Channel 20): Triggered by all USB events" (23.3.1); IRQ 19 (USB_HP) is for isochronous
//                                and double-buffered endpoints, which the console has none of. It also wakes the console's
//                                waits. The CAN controller, which shares the packet memory and this interrupt, is unused
//   chipsharp_console_write,     Console.Write's bytes and the failures' messages (armv7m_console_failures.c), the
//   chipsharp_failure_write      latter sent before they return (armv7m_usb_console.h's)
//   ChipSharp_Runtime_ConsoleRead Console.Read: the next char the PC sent
//   stm32f103_usb_before_halt    from chipsharp_before_halt (the program ended, or failed): what the console holds goes
//                                out, then the chip answers the PC for ever, its other interrupts off, SysTick's too
//                                (SysTick counts on, the USB code's time), so that the PC can
//                                still open and close the port, and touch it at 1200 baud to restart the program
//                                (armv7m_usb_console.h's, on the USB interrupt and this file's driver)
//   chipsharp_isr_hardfault      a fault: the outputs off (a program with PWM, stm32f103_pwm.c), then the controller
//                                polled for ever (no interrupt preempts a HardFault; armv7m_usb_console.h's)
//
// The clock: the start-up already runs the PLL at 72 MHz with USBPRE (the SVD's OTGFSPRE, RCC_CFGR bit 22) 0, the PLL /
// 1.5 = 48 MHz, the USB's clock (stm32f103_runtime.c; RM0008 7.3.2: "must be valid before enabling the USB clock").
// APB1 runs at 36 MHz: above the 8 MHz the packet memory needs (RM0008 23.4.2, note), and above the 13 MHz under which
// COUNTn_RX reads one less (ES096 Rev 15 2.12.4). A GD32F103 clone's USBDPSC 00 is /1.5 too: it should work there.
//
// The D+ pull-up. The F103 has none of its own and nothing to switch one: the Blue Pill has R10 from PA12 to 3.3 V, fixed
// ("the USBDP (D+) pin must be pulled up with a 1.5 kOhm resistor": DS5319 Table 45, note; many boards carry 10 kOhm or
// 4.7 kOhm, which some PCs do not enumerate: docs/targets/bluepill.md says how to check and fix it). So the PC sees the
// device as soon as the board has power, before the program; after a reset (probe-rs's after a flash, the reset button,
// the 1200-baud touch) it would not know the device has started again. The start-up holds PA12 low (a push-pull
// output) for 10 ms before the peripheral is on, which the PC takes for a disconnect (USB 2.0 7.1.7.3: TDDIS, 2.5 us),
// then lets it go (a floating input, as at reset): the PC sees a new device and enumerates it.
//
// The packet memory (PMA): 512 bytes "structured as 256 words by 16 bits" (23.3.1), which the CPU sees at 0x40006000 as
// one half-word in each 32-bit word: a local address a is the CPU's 0x40006000 + 2 * a (23.5.3: "the actual memory
// location address must be multiplied by two"; TinyUSB's FSDEV_PMA_STRIDE 2), read and written a half-word at a time
// (TinyUSB's 16-bit access scheme for this size). The buffer table at local 0 has an entry of four half-words for each
// endpoint (ADDRn_TX, COUNTn_TX, ADDRn_RX, COUNTn_RX: 23.5.3). The buffers, none overlapping (a reception writes the
// data and its CRC16, or up to the buffer's end: 23.4.2 and ES096 2.12.3):
//
//   local 0x000  32 bytes  the buffer table, endpoints 0-3
//   local 0x040  64 bytes  endpoint 0's reception (COUNT0_RX 0x8400: BL_SIZE 1, NUM_BLOCK 1, two blocks of 32 bytes)
//   local 0x080  64 bytes  endpoint 0's transmission
//   local 0x0c0  16 bytes  endpoint 1's transmission (0x81, never filled)
//   local 0x100  64 bytes  endpoint 2's reception (0x02, COUNT2_RX 0x8400)
//   local 0x140  64 bytes  endpoint 3's transmission (0x83)
//
// A program with other USB classes beside the console (chipsharp_usb_class.h is in its build then) has their endpoints
// too, chipsharp_usb_class.c's pipes, on endpoints 4 to 6, a register each for both directions; what the layout above
// leaves holds all of them:
//
//   local 0x020  32 bytes  the buffer table, endpoints 4-7
//   local 0x0d0  16 bytes  the HID function's transmission
//   local 0x0e0  16 bytes  MIDI's transmission
//   local 0x0f0  16 bytes  MIDI's reception (COUNTn_RX 0x2000: BL_SIZE 0, 8 blocks of 2 bytes)
//   local 0x180  64 bytes  the drive's reception
//   local 0x1c0  64 bytes  the drive's transmission
//
// The registers are 16 bits wide, each at a 32-bit word, and taken a word at a time here, as the generated header has
// them (23.5: "The peripheral registers can be accessed by half-words (16-bit) or words (32-bit)").
//
// The endpoint registers (EPnR, 23.5.2): CTR_RX and CTR_TX are cleared by a 0 and kept by a 1; DTOG_RX, STAT_RX, DTOG_TX
// and STAT_TX toggle where a 1 is written; EP_TYPE, EP_KIND and EA are written as they are. ep_write reads the register
// and writes, at once, the toggles that make the fields asked for what they should be (TinyUSB's ep_change_status has
// the same idea). Register n is endpoint n: 0 the control endpoint, 1 the interrupt IN 0x81 (always NAK: the PC is never
// sent SERIAL_STATE, as Arduino's never is), 2 the bulk OUT 0x02, 3 the bulk IN 0x83, single-buffered.
//
// Endpoint 0. A SETUP is taken whatever STAT_RX says, unless CTR_RX is still set from before (then "the USB discards the
// SETUP transaction": 23.4.2, Control transfers), so its CTR_RX is cleared first thing. The hardware then has both
// directions NAK, DTOG_TX 1 and DTOG_RX 0, which the SETUP's DATA0 makes 1: the data stage starts at DATA1 either way,
// and the status stage is DATA1, by the hardware's own toggles (USB 2.0 8.5.3). Data to the host: a packet of up to 64
// bytes at a time, STAT_RX valid meanwhile, so that the host's status OUT (or an early one) ends the stage; data from the
// host: STAT_RX valid for each packet, then the status IN, an empty packet. SET_ADDRESS's address goes into DADDR only
// once its status IN has gone (chipsharp_usb_cdc.c's order: status_done, then chipsharp_usb_set_address; TinyUSB's
// dcd_edpt0_status_complete). A request the device does not have: both directions STALL, until the next SETUP. When
// idle, STAT_RX is valid and STAT_TX NAK ("sets STAT_RX to VALID (to accept a new command) and STAT_TX to NAK": 23.4.2).
//
// The function's endpoints, each DATA0 from SET_CONFIGURATION and CLEAR_FEATURE(ENDPOINT_HALT) on: the bulk OUT takes the
// PC's next packet only while a whole one fits in the console's receive buffer (STAT_RX valid; the PC is NAKed
// meanwhile); the bulk IN sends what the console holds, 64 bytes at a time, and after a full packet that emptied it an
// empty one, so that the PC's read ends (TinyUSB's cdc_device.c, Arduino's USB_Send). Both go through a 64-byte buffer in
// RAM, as chipsharp_usb_tx_take and chipsharp_usb_rx_put copy byte by byte and the packet memory takes half-words.
//
// The 1200-baud touch (chipsharp_usb_reboot): the program restarts. The peripheral off, D+ held low for 10 ms (the PC sees
// the device go), then a system reset (SCB's AIRCR, SYSRESETREQ: ARMv7-M ARM B3.2.6; PM0056 Rev 7 4.4.5;
// armv7m_usb_system_reset); the start-up holds D+ low again, and the PC enumerates the device anew. The F103 has no USB
// boot loader, and the board is flashed through the ST-LINK, which needs no touch.
//
// Left out, which the console does not need: suspend, resume and remote wake-up (no interrupt for them is on: ES096
// 2.12.1, a false wake-up before suspend, and 2.12.2, ESOF after resume, do not apply), double buffering and isochronous
// endpoints (IRQ 19), and the CAN controller, which would share the packet memory. Every hardware wait here is bounded
// by time: no host, or a peripheral an emulator does not model, never stops the program.

#include "stm32f103_chip.h"

// The packet memory: local address a at the CPU's PMA + 2 * a (RM0008 23.5.3); not in the SVD
#define PMA 0x40006000u
#define PMA_SIZE 512u

// The buffers, local addresses (above), and COUNTn_RX for 64 bytes: BL_SIZE (bit 15) 1, 32-byte blocks, NUM_BLOCK
// (bits 14:10) the blocks less one, 1 (RM0008 23.5.3, Table 177; TinyUSB's btable_set_rx_bufsize)
#define EP0_RX_BUFFER 0x040u
#define EP0_TX_BUFFER 0x080u
#define ACM_BUFFER 0x0c0u
#define RECEIVE_BUFFER 0x100u
#define SEND_BUFFER 0x140u
#define RX_64_BYTES 0x8400u
#define COUNT_RX_MASK 0x3ffu

// EPnR (RM0008 23.5.2, Tables 173-176), at USB_EP0R_ADDRESS + 4 * n
#define EPR(n) (*(volatile u32 *)(USB_EP0R_ADDRESS + 4u * (n)))
#define EP_CTR_RX USB_EP0R_CTR_RX_MASK
#define EP_DTOG_RX USB_EP0R_DTOG_RX_MASK
#define EP_STAT_RX USB_EP0R_STAT_RX_MASK
#define EP_SETUP USB_EP0R_SETUP_MASK
#define EP_CTR_TX USB_EP0R_CTR_TX_MASK
#define EP_DTOG_TX USB_EP0R_DTOG_TX_MASK
#define EP_STAT_TX USB_EP0R_STAT_TX_MASK
#define EP_BULK USB_EP0R_EP_TYPE(0u)
#define EP_CONTROL USB_EP0R_EP_TYPE(1u)
#define EP_INTERRUPT USB_EP0R_EP_TYPE(3u)
#define RX_STALL USB_EP0R_STAT_RX(1u)
#define RX_NAK USB_EP0R_STAT_RX(2u)
#define RX_VALID USB_EP0R_STAT_RX(3u)
#define TX_STALL USB_EP0R_STAT_TX(1u)
#define TX_NAK USB_EP0R_STAT_TX(2u)
#define TX_VALID USB_EP0R_STAT_TX(3u)
#define EP_ALL_TOGGLES (EP_DTOG_RX | EP_STAT_RX | EP_DTOG_TX | EP_STAT_TX)

#define STM32F103_IRQ_USB_LP 20u // STM32F103C8_IRQ_CAN1_RX0, RM0008 Table 63's USB_LP_CAN_RX0
#define DISCONNECT_US 10000u
#define STARTUP_US 2u // tSTARTUP, 1 us at most (DS5319 Table 44), and the microsecond being counted

#define ENDPOINT_ACM 0x81u
#define ENDPOINT_RECEIVE 0x02u
#define ENDPOINT_SEND 0x83u
#define PACKET 64u

// chipsharp_usb_setup's answers
#define USB_STALL 0
#define USB_SEND 1
#define USB_RECEIVE 2
#define USB_STATUS 3

// chipsharp_usb_cdc.c
int chipsharp_usb_setup(const u8 *setup, const u8 **data, u32 *length, u8 **receive);
void chipsharp_usb_received(u32 count);
void chipsharp_usb_status_done(void);
void chipsharp_usb_bus_reset(void);
u32 chipsharp_usb_tx_take(volatile u8 *to, u32 max);
int chipsharp_usb_rx_room(void);
void chipsharp_usb_rx_put(const volatile u8 *from, u32 count);

#if __has_include("chipsharp_usb_class.h")
// chipsharp_usb_class.c, whose pipes have endpoints of their own (below)
void chipsharp_usb_class_open(u32 on);
int chipsharp_usb_class_halt(u32 endpoint, u32 set);
int chipsharp_usb_class_halted(u32 endpoint);
void chipsharp_usb_class_sent(u32 pipe);
void chipsharp_usb_class_came(u32 pipe, const volatile u8 *from, u32 count);
static u32 pipe_kind(u32 n);
static void pipe_event(u32 n, u32 now);
#endif

// Endpoint 0's stages
#define STAGE_IDLE 0
#define STAGE_DATA_IN 1
#define STAGE_DATA_OUT 2
#define STAGE_STATUS_IN 3
#define STAGE_STATUS_OUT 4

static volatile u8 started;
static u8 stage;
static const u8 *ep0_from;
static u8 *ep0_to;
static u32 ep0_left;     // bytes of the data stage still to send or receive
static u32 ep0_room;     // bytes the request's buffer still takes (the host's beyond them are dropped)
static u32 ep0_received;
static u8 ep0_short;     // the data stage is shorter than wLength: it ends with a short packet (an empty one after 64)
static u8 ep0_last;      // the packet armed is the data stage's last

static u8 configured;
static u8 receive_armed, receive_halted;
static u8 send_busy, send_halted, send_empty_owed;
static u8 acm_halted;

// A packet's bytes on their way between the console's buffers (or a request's) and the packet memory
static u8 bounce[PACKET];

// ---- The packet memory and the endpoint registers -----------------------------------------------------------------

static volatile u16 *pma(u32 local)
{
    return (volatile u16 *)(PMA + 2u * local);
}

// count bytes into the packet memory at local, two to a half-word, the first the low byte (23.4.2, IN packets: "each
// word read from the packet buffer memory is transmitted over the USB bus starting from the least significant byte").
// It, pma_read, receive_arm and send_next stay functions of their own (noinline): each is called from several places,
// and a copy in each would make the driver 0.4 KB bigger.
__attribute__((noinline)) static void pma_write(u32 local, const u8 *from, u32 count)
{
    volatile u16 *to = pma(local);
    for (u32 i = 0; i < count; i += 2)
    {
        u32 pair = from[i];
        if (i + 1 < count)
        {
            pair |= (u32)from[i + 1] << 8;
        }

        to[i] = (u16)pair; // half-word i / 2, which is at 4 * (i / 2) = 2 * i bytes
    }
}

__attribute__((noinline)) static void pma_read(u32 local, u8 *to, u32 count)
{
    volatile u16 *from = pma(local);
    for (u32 i = 0; i < count; i += 2)
    {
        u32 pair = from[i];
        to[i] = (u8)pair;
        if (i + 1 < count)
        {
            to[i + 1] = (u8)(pair >> 8);
        }
    }
}

// The buffer table's half-word of endpoint n: 0 ADDRn_TX, 1 COUNTn_TX, 2 ADDRn_RX, 3 COUNTn_RX (BTABLE 0: 23.5.3).
static volatile u16 *table(u32 n, u32 which)
{
    return pma(8u * n + 2u * which);
}

// Endpoint n's type and address, the plain fields of its register: 0 control, 1 interrupt, 2 and 3 bulk.
static u32 ep_kind(u32 n)
{
#if __has_include("chipsharp_usb_class.h")
    if (n > 3u)
    {
        return pipe_kind(n) | n;
    }
#endif
    return (n == 0 ? EP_CONTROL : n == 1 ? EP_INTERRUPT : EP_BULK) | n;
}

// Endpoint n's register: the CTR bits in clear cleared (the other kept), the toggling fields in mask made value's (each
// written 1 where it must change), the others left as they are.
static void ep_write(u32 n, u32 clear, u32 mask, u32 value)
{
    u32 now = EPR(n);
    EPR(n) = ep_kind(n) | ((EP_CTR_RX | EP_CTR_TX) & ~clear) | ((now ^ value) & mask);
}

// ---- Endpoint 0 ----------------------------------------------------------------------------------------------------

// The next packet of the data stage to the host: up to 64 bytes; the last one is short (an empty one when the stage
// is a whole number of packets shorter than wLength: USB 2.0 5.5.3). The OUT direction stays valid for the status stage.
static void ep0_send(void)
{
    u32 count = ep0_left > PACKET ? PACKET : ep0_left;
    pma_write(EP0_TX_BUFFER, ep0_from, count);
    ep0_from += count;
    ep0_left -= count;
    ep0_last = count < PACKET || (ep0_left == 0 && !ep0_short);
    if (ep0_left == 0 && count == PACKET)
    {
        ep0_short = 0; // the empty packet next, which is the last
    }

    *table(0, 1) = (u16)count;
    ep_write(0, 0, EP_STAT_TX | EP_STAT_RX, TX_VALID | RX_VALID);
}

// The status stage of a request with no data, or with data from the host: an empty IN packet (DATA1, the hardware's).
static void ep0_status_in(void)
{
    stage = STAGE_STATUS_IN;
    *table(0, 1) = 0;
    ep_write(0, 0, EP_STAT_TX | EP_STAT_RX, TX_VALID | RX_VALID);
}

static void setup_received(void)
{
    u8 setup[8];
    u32 count = *table(0, 3) & COUNT_RX_MASK;
    pma_read(EP0_RX_BUFFER, setup, 8);
    ep_write(0, EP_CTR_RX, 0, 0); // a SETUP that comes after this one is taken (23.4.2)
    if (count != 8)
    {
        stage = STAGE_IDLE; // not a SETUP packet: wait for the next
        ep_write(0, 0, EP_STAT_RX, RX_VALID);
        return;
    }

    const u8 *data = 0;
    u8 *receive = 0;
    u32 length = 0;
    u32 asked = (u32)setup[6] | (u32)setup[7] << 8;
    switch (chipsharp_usb_setup(setup, &data, &length, &receive))
    {
    case USB_SEND:
        ep0_from = data;
        ep0_left = length < asked ? length : asked;
        ep0_short = ep0_left < asked;
        stage = STAGE_DATA_IN;
        ep0_send();
        break;

    case USB_RECEIVE:
        ep0_to = receive;
        ep0_room = length; // at most length bytes are kept
        ep0_received = 0;
        ep0_left = asked;
        if (asked == 0)
        {
            chipsharp_usb_received(0);
            ep0_status_in();
            break;
        }

        stage = STAGE_DATA_OUT;
        ep_write(0, 0, EP_STAT_RX | EP_STAT_TX, RX_VALID | TX_NAK);
        break;

    case USB_STATUS:
        ep0_status_in();
        break;

    default:
        // a request the device does not have: a STALL in both directions until the next SETUP (23.4.2)
        stage = STAGE_IDLE;
        ep_write(0, 0, EP_STAT_RX | EP_STAT_TX, RX_STALL | TX_STALL);
        break;
    }
}

// An IN packet of endpoint 0 has gone: the next of the data stage, or the status OUT next (its STAT_RX is valid), or the
// status IN of the request is done.
static void ep0_in_done(void)
{
    ep_write(0, EP_CTR_TX, 0, 0);
    if (stage == STAGE_DATA_IN)
    {
        if (ep0_last)
        {
            stage = STAGE_STATUS_OUT;
        }
        else
        {
            ep0_send();
        }
    }
    else if (stage == STAGE_STATUS_IN)
    {
        stage = STAGE_IDLE;
        chipsharp_usb_status_done();
    }
}

// An OUT packet of endpoint 0 has come: data of the request, or its status stage (the end of data to the host, early or
// not); then STAT_RX valid again.
static void ep0_out_done(void)
{
    u32 count = *table(0, 3) & COUNT_RX_MASK;
    ep_write(0, EP_CTR_RX, 0, 0);
    if (stage == STAGE_DATA_OUT)
    {
        count = count > PACKET ? PACKET : count;
        pma_read(EP0_RX_BUFFER, bounce, count);
        for (u32 i = 0; i < count && ep0_room > 0; i++, ep0_room--)
        {
            *ep0_to++ = bounce[i];
            ep0_received++;
        }

        ep0_left = count >= ep0_left ? 0 : ep0_left - count;
        if (ep0_left == 0 || count < PACKET)
        {
            chipsharp_usb_received(ep0_received);
            ep0_status_in();
            return;
        }
    }
    else if (stage == STAGE_DATA_IN || stage == STAGE_STATUS_OUT)
    {
        stage = STAGE_IDLE;
    }

    ep_write(0, 0, EP_STAT_RX, RX_VALID);
}

// ---- The function's endpoints --------------------------------------------------------------------------------------

// The OUT endpoint takes the PC's next packet only while a whole one fits in the receive buffer.
__attribute__((noinline)) static void receive_arm(void)
{
    if (!configured || receive_armed || receive_halted || !chipsharp_usb_rx_room())
    {
        return;
    }

    ep_write(2, 0, EP_STAT_RX, RX_VALID);
    receive_armed = 1;
}

static void receive_done(void)
{
    u32 count = *table(2, 3) & COUNT_RX_MASK;
    ep_write(2, EP_CTR_RX, 0, 0);
    count = count > PACKET ? PACKET : count;
    pma_read(RECEIVE_BUFFER, bounce, count);
    chipsharp_usb_rx_put(bounce, count);
    receive_armed = 0;
    receive_arm();
}

// The IN endpoint sends what the console holds, a packet at a time; after a full one that emptied it, an empty one.
__attribute__((noinline)) static void send_next(void)
{
    if (!configured || send_busy || send_halted)
    {
        return;
    }

    u32 count = chipsharp_usb_tx_take(bounce, PACKET);
    if (count == 0 && !send_empty_owed)
    {
        return;
    }

    send_empty_owed = count == PACKET;
    pma_write(SEND_BUFFER, bounce, count);
    *table(3, 1) = (u16)count;
    ep_write(3, 0, EP_STAT_TX, TX_VALID);
    send_busy = 1;
}

static void send_done(void)
{
    ep_write(3, EP_CTR_TX, 0, 0);
    send_busy = 0;
    send_next();
}

// SET_CONFIGURATION: the function's endpoints on (1) or off (0), each afresh: DATA0, the interrupt and bulk IN NAK, the
// bulk OUT NAK until it is armed (disabled, all three, when off); a transfer they had done is forgotten.
void chipsharp_usb_configure(u32 on)
{
    ep_write(1, EP_CTR_RX | EP_CTR_TX, EP_ALL_TOGGLES, on ? TX_NAK : 0);
    ep_write(2, EP_CTR_RX | EP_CTR_TX, EP_ALL_TOGGLES, on ? RX_NAK : 0);
    ep_write(3, EP_CTR_RX | EP_CTR_TX, EP_ALL_TOGGLES, on ? TX_NAK : 0);
    configured = (u8)on;
    receive_armed = 0;
    receive_halted = 0;
    send_busy = 0;
    send_halted = 0;
    send_empty_owed = 0;
    acm_halted = 0;
    receive_arm();
#if __has_include("chipsharp_usb_class.h")
    chipsharp_usb_class_open(on);
#endif
}

// SET_FEATURE (set) and CLEAR_FEATURE of ENDPOINT_HALT on one of the function's endpoints: a STALL, or none, and its data
// toggle DATA0 again (USB 2.0 9.4.5); 0 for an endpoint the function does not have.
int chipsharp_usb_halt(u32 endpoint, u32 set)
{
    if (!configured)
    {
        return 0;
    }

    switch (endpoint)
    {
    case ENDPOINT_ACM:
        ep_write(1, 0, EP_STAT_TX | EP_DTOG_TX, set ? TX_STALL : TX_NAK);
        acm_halted = (u8)set;
        return 1;

    case ENDPOINT_RECEIVE:
        ep_write(2, 0, EP_STAT_RX | EP_DTOG_RX, set ? RX_STALL : RX_NAK);
        receive_halted = (u8)set;
        receive_armed = 0;
        receive_arm();
        return 1;

    case ENDPOINT_SEND:
        ep_write(3, 0, EP_STAT_TX | EP_DTOG_TX, set ? TX_STALL : TX_NAK);
        send_halted = (u8)set;
        send_busy = 0;
        send_next();
        return 1;

    default:
#if __has_include("chipsharp_usb_class.h")
        return chipsharp_usb_class_halt(endpoint, set);
#else
        return 0;
#endif
    }
}

// GET_STATUS of an endpoint: 1 when it is halted, 0 when not, -1 for one the function does not have.
int chipsharp_usb_halted(u32 endpoint)
{
    if (!configured)
    {
        return -1;
    }

    switch (endpoint)
    {
    case ENDPOINT_ACM:
        return acm_halted;
    case ENDPOINT_RECEIVE:
        return receive_halted;
    case ENDPOINT_SEND:
        return send_halted;
    default:
#if __has_include("chipsharp_usb_class.h")
        return chipsharp_usb_class_halted(endpoint);
#else
        return -1;
#endif
    }
}

// SET_ADDRESS, after its status stage: the function's address, the function still on (DADDR's EF).
void chipsharp_usb_set_address(u32 address)
{
    USB_DADDR = USB_DADDR_EF_MASK | (address & USB_DADDR_ADD_MASK);
}

// The console's: bytes wait to go; a packet (or an empty one) is in the IN endpoint; room in the receive buffer.
void chipsharp_usb_send_ready(void)
{
    send_next();
}

int chipsharp_usb_sending(void)
{
    return send_busy;
}

void chipsharp_usb_receive_ready(void)
{
    receive_arm();
}

// ---- The other USB classes' endpoints --------------------------------------------------------------------------------
//
// chipsharp_usb_class.c's pipes, whose endpoints it says when to arm, send on and halt: what it asks of a controller. A
// pipe's IN and OUT endpoints have one number here, and one register (UsbClassRuntime.Layout gives them so).

#if __has_include("chipsharp_usb_class.h")
extern const u8 chipsharp_usb_class_endpoints[];

#define PIPES 3u
#define PIPE(p) chipsharp_usb_class_endpoints[4u * (p)]
#define PIPE_OUT(p) chipsharp_usb_class_endpoints[4u * (p) + 1u]
#define PIPE_TYPE(p) chipsharp_usb_class_endpoints[4u * (p) + 2u]
#define PIPE_PACKET(p) chipsharp_usb_class_endpoints[4u * (p) + 3u]

// Each pipe's transmission and reception buffers (the packet memory's layout, above), and COUNTn_RX for its packet:
// 16 bytes for MIDI, 64 for the drive
static const u16 pipe_buffers[PIPES][2] = {{0x0d0, 0}, {0x0e0, 0x0f0}, {0x1c0, 0x180}};
#define RX_16_BYTES 0x2000u

static u32 pipe_with(u32 n)
{
    u32 p = 0;
    while (p < PIPES - 1u && PIPE(p) != n)
    {
        p++;
    }

    return p;
}

static u32 pipe_kind(u32 n)
{
    return PIPE_TYPE(pipe_with(n)) == 3u ? EP_INTERRUPT : EP_BULK; // USB 2.0 Table 9-13's types
}

void chipsharp_usb_pipe_open(u32 p, u32 on)
{
    u32 n = PIPE(p);
    if (n == 0)
    {
        return;
    }

    *table(n, 0) = pipe_buffers[p][0];
    *table(n, 1) = 0;
    *table(n, 2) = pipe_buffers[p][1];
    *table(n, 3) = PIPE_PACKET(p) > 16u ? RX_64_BYTES : RX_16_BYTES;
    ep_write(n, EP_CTR_RX | EP_CTR_TX, EP_ALL_TOGGLES, on ? TX_NAK | (PIPE_OUT(p) != 0 ? RX_NAK : 0) : 0);
}

volatile u8 *chipsharp_usb_pipe_buffer(u32 p)
{
    (void)p;
    return bounce; // copied to the packet memory before anything else is sent
}

void chipsharp_usb_pipe_send(u32 p, u32 count)
{
    pma_write(pipe_buffers[p][0], bounce, count);
    *table(PIPE(p), 1) = (u16)count;
    ep_write(PIPE(p), 0, EP_STAT_TX, TX_VALID);
}

void chipsharp_usb_pipe_receive(u32 p)
{
    ep_write(PIPE(p), 0, EP_STAT_RX, RX_VALID);
}

void chipsharp_usb_pipe_stall(u32 p, u32 in, u32 on)
{
    if (in)
    {
        ep_write(PIPE(p), 0, EP_STAT_TX | EP_DTOG_TX, on ? TX_STALL : TX_NAK);
    }
    else
    {
        ep_write(PIPE(p), 0, EP_STAT_RX | EP_DTOG_RX, on ? RX_STALL : RX_NAK);
    }
}

// A correct transfer of endpoint n, none of the console's: now is its register, with what came or went.
static void pipe_event(u32 n, u32 now)
{
    u32 p = pipe_with(n);
    ep_write(n, now & (EP_CTR_RX | EP_CTR_TX), 0, 0);
    if (PIPE(p) != n)
    {
        return;
    }

    if ((now & EP_CTR_RX) != 0)
    {
        u32 count = *table(n, 3) & COUNT_RX_MASK;
        count = count > PIPE_PACKET(p) ? PIPE_PACKET(p) : count;
        pma_read(pipe_buffers[p][1], bounce, count);
        chipsharp_usb_class_came(p, bounce, count);
    }

    if ((now & EP_CTR_TX) != 0)
    {
        chipsharp_usb_class_sent(p);
    }
}
#endif

// ---- The bus -------------------------------------------------------------------------------------------------------

// A bus reset (ISTR's RESET): the peripheral has left every endpoint disabled and the address 0 (23.4.2, "USB reset"):
// the buffer table, endpoint 0 (control, ready for a SETUP), the function's endpoints off, the function on at address 0,
// within the 10 ms the manual gives.
static void bus_reset(void)
{
    USB_ISTR = ~USB_ISTR_RESET_MASK & 0xffffu; // rc_w0: a 0 clears it, a 1 leaves the others
    *table(0, 0) = EP0_TX_BUFFER;
    *table(0, 1) = 0;
    *table(0, 2) = EP0_RX_BUFFER;
    *table(0, 3) = RX_64_BYTES;
    *table(1, 0) = ACM_BUFFER;
    *table(1, 1) = 0;
    *table(2, 2) = RECEIVE_BUFFER;
    *table(2, 3) = RX_64_BYTES;
    *table(3, 0) = SEND_BUFFER;
    *table(3, 1) = 0;
    chipsharp_usb_configure(0);
    ep_write(0, EP_CTR_RX | EP_CTR_TX, EP_ALL_TOGGLES, RX_VALID | TX_NAK);
    USB_DADDR = USB_DADDR_EF_MASK;
    stage = STAGE_IDLE;
    chipsharp_usb_bus_reset();
}

// The USB interrupt, and the console's polling (with the runtime's interrupts masked): a bus reset, then each endpoint's
// correct transfers, endpoint 0's IN before its OUT (a status IN that has gone comes before the SETUP after it), until
// ISTR's CTR says none is left.
static void interrupt(void)
{
    if (!started)
    {
        return;
    }

    if ((USB_ISTR & USB_ISTR_RESET_MASK) != 0)
    {
        bus_reset();
        return;
    }

    for (u32 round = 0; round < 16u && (USB_ISTR & USB_ISTR_CTR_MASK) != 0; round++)
    {
        u32 n = USB_ISTR & USB_ISTR_EP_ID_MASK;
        u32 now = EPR(n);
        if (n == 0)
        {
            if ((now & EP_CTR_TX) != 0)
            {
                ep0_in_done();
            }

            if ((now & EP_CTR_RX) != 0)
            {
                if ((now & EP_SETUP) != 0)
                {
                    setup_received();
                }
                else
                {
                    ep0_out_done();
                }
            }
        }
        else if (n == 2 && (now & EP_CTR_RX) != 0)
        {
            receive_done();
        }
        else if (n == 3 && (now & EP_CTR_TX) != 0)
        {
            send_done();
        }
#if __has_include("chipsharp_usb_class.h")
        else if (n > 3u)
        {
            pipe_event(n, now);
        }
#endif
        else
        {
            ep_write(n, now & (EP_CTR_RX | EP_CTR_TX), 0, 0); // nothing the console asked for: cleared
        }
    }
}

void chipsharp_usb_poll(void)
{
    interrupt();
}

void chipsharp_isr_irq20(void)
{
    interrupt();
    armv7m_wake();
}

// ---- Start-up ------------------------------------------------------------------------------------------------------

static void pause(u32 microseconds)
{
    u64 since = armv7m_microseconds();
    while (armv7m_microseconds() - since < microseconds)
    {
    }
}

// D+ (PA12) driven low for 10 ms, a push-pull output, then a floating input again (its state after reset, RM0008 9.1):
// the PC sees the device go. GPIOA's clock is on (chipsharp_chip_init); the USB peripheral is off meanwhile.
static void disconnect(void)
{
    STM32_BRR(STM32F103C8_USBDP_PIN) = STM32_MASK(STM32F103C8_USBDP_PIN);
    stm32_configure(STM32F103C8_USBDP_PIN, STM32_CFG_OUTPUT);
    pause(DISCONNECT_US);
    stm32_configure(STM32F103C8_USBDP_PIN, STM32_CFG_FLOATING);
}

void stm32f103_usb_start(void)
{
    disconnect();
    u32 mask = armv7m_mask();
    RCC_APB1ENR |= RCC_APB1ENR_USBEN_MASK;
    armv7m_unmask(mask);
    USB_CNTR = USB_CNTR_FRES_MASK | USB_CNTR_PDWN_MASK; // its value at reset
    USB_CNTR = USB_CNTR_FRES_MASK;                      // the transceiver on, still in reset
    pause(STARTUP_US);
    USB_CNTR = 0;
    USB_ISTR = 0; // no spurious event left
    USB_BTABLE = 0;
    USB_CNTR = USB_CNTR_CTRM_MASK | USB_CNTR_RESETM_MASK;
    stage = STAGE_IDLE;
    started = 1;
    armv7m_enable_irq(STM32F103_IRQ_USB_LP);
}

// ---- What the shared USB code asks of the chip -----------------------------------------------------------------------

// The masks, the console's waits and the time: the ARMv7-M base's
#include "armv7m_usb.h"

// The 1200-baud touch: the program restarts (above).
__attribute__((noreturn)) void chipsharp_usb_reboot(void)
{
    USB_CNTR = USB_CNTR_FRES_MASK | USB_CNTR_PDWN_MASK;
    RCC_APB1ENR &= ~RCC_APB1ENR_USBEN_MASK;
    disconnect();
    armv7m_usb_system_reset();
}

// ---- The console's functions of the hardware contract, the program's end -----------------------------------------------

// armv7m_usb_console.h's, on the USB interrupt (USB_LP, IRQ 20) and this file's driver; SysTick's interrupt off at the
// end (SysTick counts the time), as on the STM32F411 and the STM32H743, so that the loop sleeps between the PC's requests
#define ARMV7M_USB_IRQ STM32F103_IRQ_USB_LP
#define ARMV7M_USB_POLL() interrupt()
#define ARMV7M_USB_STARTED() started
#define ARMV7M_USB_BEFORE_HALT stm32f103_usb_before_halt
#define ARMV7M_USB_QUIET_SYSTICK 1
#include "armv7m_usb_console.h"
