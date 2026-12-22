// ChipSharp runtime for the Raspberry Pi RP2040 and RP2350: their USB controller (USBCTRL) in device mode, as the USB
// console's (chipsharp_usb_cdc.c) endpoints. The two chips have the same block at the same addresses (the registers at
// 0x50110000, its 4 KB of dual-port RAM at 0x50100000: RP2040 datasheet 4.1, RP2350 datasheet 12.7; both SVDs); what
// differs (its reset bit, its interrupt, the clocks, the RP2350's PHY isolation, which a write of MAIN_CTRL clears)
// is in the chip's own file, rp2040_usb.c or rp2350_usb.c, which starts the clock and the block and then this. Not yet
// tried on a real board.
//
// Include-free, like every chipsharp_*.c file. Written from the datasheets (RP2040 4.1.2 and 4.1.4, the DPRAM's layout
// and the registers; RP2350 12.7) and checked step by step against TinyUSB's driver of the block, which pico-sdk's
// stdio_usb runs (hathach/tinyusb 0.18.0, src/portable/raspberrypi/rp2040: dcd_rp2040.c, rp2040_usb.c):
//
//   chipsharp_rp2_usb_start      the controller set up as TinyUSB's dcd_init does: the DPRAM's endpoint registers
//                                cleared, the PHY (USB_MUXING TO_PHY, SOFTCON), VBUS forced present (USB_PWR: the Pico
//                                and the RP2350-Zero wire VBUS to no pin of the block), device mode on, a BUFF_STATUS
//                                bit for each buffer of endpoint 0, the interrupts of buffers done, SETUP packets and bus
//                                resets
//   chipsharp_rp2_usb_connect    the pull-up on D+ (SIE_CTRL.PULLUP_EN): the PC sees the device
//   chipsharp_rp2_usb_interrupt  USBCTRL_IRQ, and the console's polling: buffers done (BUFF_STATUS), then a SETUP, then a
//                                bus reset, TinyUSB's order
//
// Endpoint 0: one 64-byte buffer at DPRAM 0x100 for both directions (DPRAM's ep0_buf_a), single-buffered, its buffer
// control registers at 0x80 (IN) and 0x84 (OUT). A SETUP (always DATA0, the controller's) starts a transfer at DATA1: the
// data stage's packets alternate from DATA1, the status stage is DATA1 (USB 2.0 8.5.3). A STALL is armed in EP_STALL_ARM
// and the buffer controls, and the next SETUP clears it (the controller clears EP_STALL_ARM). A SETUP that comes while
// endpoint 0 has a buffer armed (the PC gave up a transfer) aborts it first with EP_ABORT, as TinyUSB's reset_ep0 does
// (RP2040-E2: EP_ABORT works from the RP2040's B2 on, chipsharp_rp2_usb_can_abort).
//
// The function's endpoints (the descriptors' order: Arduino's CDC function, atmega32u4_usb.c's): 0x81 interrupt IN (16
// bytes, never sent: the PC is NAKed, as Arduino's never sends SERIAL_STATE), 0x02 bulk OUT and 0x83 bulk IN, 64 bytes,
// single-buffered (TinyUSB's device OUT endpoints are too: "host could send < 64 bytes and cause short packet on
// buffer0"), their buffers at 0x180, 0x1c0 and 0x200, an interrupt for each buffer done. Each keeps its data toggle,
// DATA0 from SET_CONFIGURATION and CLEAR_FEATURE(ENDPOINT_HALT) on. A full IN packet that ends what the console holds is
// followed by an empty one, so that the PC's read ends (TinyUSB's cdc_device.c, Arduino's USB_Send).
//
// A program with other USB classes beside the console (chipsharp_usb_class.h is in its build then) has their endpoints
// too, the "pipes" of chipsharp_usb_class.c, on endpoints 4 and up: single-buffered as the console's, each buffer 64
// bytes of the DPRAM after the console's, from 0x240 on (4.1.2.3: buffers are 64-byte aligned).
//
// A buffer is handed to the controller as the datasheet's 4.1.2.5.1 asks: its buffer control written without AVAILABLE
// first, then, a few clk_usb cycles later, with it (TinyUSB waits 12 clk_sys cycles: "should be good for 48*12Mhz").
//
// Left out, which the console does not need: suspend and resume (no interrupt for them is on; the device draws what it
// draws), remote wake-up, VBUS detection (VBUS is forced present, as TinyUSB's FORCE_VBUS_DETECT), double buffering,
// RP2040-E5's enumeration fix (pico-sdk 2.2.0 runs it only on a B0 or B1 chip: rp2040_usb_device_enumeration.c,
// rp2040_chip_version() == 1) and RP2040-E15's (a late IN before a SOF from a Raspberry Pi 4's hub: pico-sdk's
// PICO_RP2040_USB_DEVICE_UFRAME_FIX).

typedef unsigned char u8;
typedef unsigned short u16;
typedef unsigned int u32;

#define REG(address) (*(volatile u32 *)(address))

// The DPRAM (RP2040 datasheet 4.1.4.1, Table 395; RP2350 12.7.5)
#define DPRAM 0x50100000u
#define SETUP_PACKET_LOW (DPRAM + 0x00u)
#define SETUP_PACKET_HIGH (DPRAM + 0x04u)
#define EP_IN_CONTROL(n) (DPRAM + 0x08u + 8u * ((n) - 1u))
#define EP_OUT_CONTROL(n) (DPRAM + 0x0cu + 8u * ((n) - 1u))
#define EP_IN_BUFFER_CONTROL(n) (DPRAM + 0x80u + 8u * (n))
#define EP_OUT_BUFFER_CONTROL(n) (DPRAM + 0x84u + 8u * (n))
#define EP0_BUFFER 0x100u
#define ACM_BUFFER 0x180u
#define RECEIVE_BUFFER 0x1c0u
#define SEND_BUFFER 0x200u

// EPn_x_CONTROL
#define EP_ENABLE (1u << 31)
#define EP_INTERRUPT_PER_BUFFER (1u << 29)
#define EP_TYPE_BULK (2u << 26)
#define EP_TYPE_INTERRUPT (3u << 26)

// EPn_x_BUFFER_CONTROL, buffer 0
#define BUFFER_FULL (1u << 15)
#define BUFFER_LAST (1u << 14)
#define BUFFER_DATA1 (1u << 13)
#define BUFFER_STALL (1u << 11)
#define BUFFER_AVAILABLE (1u << 10)
#define BUFFER_LENGTH 0x3ffu

// The registers (RP2040 4.1.4.2; RP2350 12.7.6)
#define USBCTRL 0x50110000u
#define USB_ADDR_ENDP (USBCTRL + 0x00u)
#define USB_MAIN_CTRL (USBCTRL + 0x40u)
#define USB_SIE_CTRL (USBCTRL + 0x4cu)
#define USB_SIE_STATUS (USBCTRL + 0x50u)
#define USB_BUFF_STATUS (USBCTRL + 0x58u)
#define USB_EP_ABORT (USBCTRL + 0x60u)
#define USB_EP_ABORT_DONE (USBCTRL + 0x64u)
#define USB_EP_STALL_ARM (USBCTRL + 0x68u)
#define USB_USB_MUXING (USBCTRL + 0x74u)
#define USB_USB_PWR (USBCTRL + 0x78u)
#define USB_INTE (USBCTRL + 0x90u)
#define USB_INTS (USBCTRL + 0x98u)

#define MAIN_CTRL_CONTROLLER_EN (1u << 0) // and HOST_NDEVICE 0: device; on the RP2350 PHY_ISO (bit 2) 0: the PHY not isolated
#define SIE_CTRL_EP0_INT_1BUF (1u << 29)
#define SIE_CTRL_PULLUP_EN (1u << 16)
#define SIE_STATUS_BUS_RESET (1u << 19)   // write 1 to clear
#define SIE_STATUS_SETUP_REC (1u << 17)   // write 1 to clear
#define MUXING_TO_PHY (1u << 0)
#define MUXING_SOFTCON (1u << 3)
#define PWR_VBUS_DETECT (1u << 2)
#define PWR_VBUS_DETECT_OVERRIDE_EN (1u << 3)
#define INT_BUFF_STATUS (1u << 4)
#define INT_BUS_RESET (1u << 12)
#define INT_SETUP_REQ (1u << 16)
#define EP0_BOTH 0x3u                     // EP0_IN (bit 0) and EP0_OUT (bit 1) of EP_ABORT, EP_ABORT_DONE, EP_STALL_ARM
#define DONE_EP0_IN (1u << 0)             // BUFF_STATUS: endpoint n IN is bit 2n, OUT 2n + 1
#define DONE_EP0_OUT (1u << 1)
#define DONE_RECEIVE (1u << 5)            // EP2 OUT
#define DONE_SEND (1u << 6)               // EP3 IN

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

// The chip's (rp2040_usb.c, rp2350_usb.c): 1 when EP_ABORT works (RP2040-E2)
int chipsharp_rp2_usb_can_abort(void);
u32 chipsharp_usb_microseconds(void);

// Endpoint 0's stages
#define STAGE_IDLE 0
#define STAGE_DATA_IN 1
#define STAGE_DATA_OUT 2
#define STAGE_STATUS_IN 3
#define STAGE_STATUS_OUT 4

static volatile u8 started;
static u8 stage;
static u8 ep0_data1;     // the next packet's DATA1 (1) or DATA0
static const u8 *ep0_from;
static u8 *ep0_to;
static u32 ep0_left;     // bytes of the data stage still to send or receive
static u32 ep0_room;     // bytes the request's buffer still takes (the host's beyond them are dropped)
static u32 ep0_received;
static u8 ep0_short;     // the data stage is shorter than wLength: it ends with a short packet (an empty one after 64)
static u8 ep0_last;      // the packet armed is the data stage's last

static u8 configured;
static u8 receive_data1, receive_armed, receive_halted;
static u8 send_data1, send_busy, send_halted, send_empty_owed;
static u8 acm_halted;

#if __has_include("chipsharp_usb_class.h")
static void pipes_configure(u32 on);
static int pipe_halt(u32 endpoint, u32 set);
static int pipe_halted(u32 endpoint);
static void pipes_done(u32 done);
#endif

// ---- Buffers -------------------------------------------------------------------------------------------------------

// A buffer handed to the controller: its control without AVAILABLE, then with it (datasheet 4.1.2.5.1).
static void arm(u32 control, u32 value)
{
    REG(control) = value;
    __asm__ volatile("nop\n\tnop\n\tnop\n\tnop\n\tnop\n\tnop\n\tnop\n\tnop\n\tnop\n\tnop\n\tnop\n\tnop" ::: "memory");
    REG(control) = value | BUFFER_AVAILABLE;
}

static volatile u8 *dpram(u32 offset)
{
    return (volatile u8 *)(DPRAM + offset);
}

// ---- Endpoint 0 ----------------------------------------------------------------------------------------------------

// The next packet of the data stage to the host: up to 64 bytes; the last one is short (an empty one when the stage
// is a whole number of packets shorter than wLength: USB 2.0 5.5.3).
static void ep0_send(void)
{
    u32 count = ep0_left > PACKET ? PACKET : ep0_left;
    volatile u8 *to = dpram(EP0_BUFFER);
    for (u32 i = 0; i < count; i++)
    {
        to[i] = ep0_from[i];
    }

    ep0_from += count;
    ep0_left -= count;
    ep0_last = count < PACKET || (ep0_left == 0 && !ep0_short);
    if (ep0_left == 0 && count == PACKET)
    {
        ep0_short = 0; // the empty packet next, which is the last
    }

    arm(EP_IN_BUFFER_CONTROL(0), count | BUFFER_FULL | (ep0_last ? BUFFER_LAST : 0) | (ep0_data1 ? BUFFER_DATA1 : 0));
    ep0_data1 ^= 1u;
}

static void ep0_receive_next(void)
{
    arm(EP_OUT_BUFFER_CONTROL(0), PACKET | (ep0_data1 ? BUFFER_DATA1 : 0));
    ep0_data1 ^= 1u;
}

// The status stage of a request with no data, or with data from the host: an empty IN packet, DATA1.
static void ep0_status_in(void)
{
    stage = STAGE_STATUS_IN;
    arm(EP_IN_BUFFER_CONTROL(0), BUFFER_FULL | BUFFER_LAST | BUFFER_DATA1);
}

// The status stage after data to the host: the host's empty OUT packet, DATA1.
static void ep0_status_out(void)
{
    stage = STAGE_STATUS_OUT;
    arm(EP_OUT_BUFFER_CONTROL(0), BUFFER_DATA1);
}

// Endpoint 0 back to idle for a new SETUP: what it had armed revoked (EP_ABORT, then EP_ABORT_DONE when the buffer
// controls may be written: datasheet 4.1.4.2, EP_ABORT), its next packet DATA1.
static void ep0_reset(void)
{
    if (stage != STAGE_IDLE && chipsharp_rp2_usb_can_abort())
    {
        REG(USB_EP_ABORT) = EP0_BOTH;
        u32 since = chipsharp_usb_microseconds();
        while ((REG(USB_EP_ABORT_DONE) & EP0_BOTH) != EP0_BOTH && chipsharp_usb_microseconds() - since < 1000u)
        {
        }

        REG(EP_IN_BUFFER_CONTROL(0)) = 0;
        REG(EP_OUT_BUFFER_CONTROL(0)) = 0;
        REG(USB_EP_ABORT_DONE) = EP0_BOTH; // write 1 to clear
        REG(USB_EP_ABORT) = 0;
    }
    else
    {
        REG(EP_IN_BUFFER_CONTROL(0)) = 0;
        REG(EP_OUT_BUFFER_CONTROL(0)) = 0;
    }

    stage = STAGE_IDLE;
    ep0_data1 = 1;
}

static void setup_received(void)
{
    u32 low = REG(SETUP_PACKET_LOW);
    u32 high = REG(SETUP_PACKET_HIGH);
    u8 setup[8] = {(u8)low, (u8)(low >> 8), (u8)(low >> 16), (u8)(low >> 24),
                   (u8)high, (u8)(high >> 8), (u8)(high >> 16), (u8)(high >> 24)};
    REG(USB_SIE_STATUS) = SIE_STATUS_SETUP_REC;
    ep0_reset();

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
        ep0_receive_next();
        break;

    case USB_STATUS:
        ep0_status_in();
        break;

    default:
        // a request the device does not have: a STALL in both directions until the next SETUP (datasheet 4.1.2.5.4:
        // EP_STALL_ARM with the buffer controls' STALL)
        REG(USB_EP_STALL_ARM) = EP0_BOTH;
        REG(EP_IN_BUFFER_CONTROL(0)) = BUFFER_STALL;
        REG(EP_OUT_BUFFER_CONTROL(0)) = BUFFER_STALL;
        stage = STAGE_IDLE;
        break;
    }
}

static void ep0_in_done(void)
{
    if (stage == STAGE_DATA_IN)
    {
        if (ep0_last)
        {
            ep0_status_out();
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

static void ep0_out_done(void)
{
    if (stage == STAGE_DATA_OUT)
    {
        u32 count = REG(EP_OUT_BUFFER_CONTROL(0)) & BUFFER_LENGTH;
        volatile u8 *from = dpram(EP0_BUFFER);
        for (u32 i = 0; i < count && ep0_room > 0; i++, ep0_room--)
        {
            *ep0_to++ = from[i];
            ep0_received++;
        }

        ep0_left = count >= ep0_left ? 0 : ep0_left - count;
        if (ep0_left == 0 || count < PACKET)
        {
            chipsharp_usb_received(ep0_received);
            ep0_status_in();
        }
        else
        {
            ep0_receive_next();
        }
    }
    else if (stage == STAGE_STATUS_OUT)
    {
        stage = STAGE_IDLE;
    }
}

// ---- The function's endpoints --------------------------------------------------------------------------------------

// The OUT endpoint takes the PC's next packet only while a whole one fits in the receive buffer.
static void receive_arm(void)
{
    if (!configured || receive_armed || receive_halted || !chipsharp_usb_rx_room())
    {
        return;
    }

    arm(EP_OUT_BUFFER_CONTROL(2), PACKET | BUFFER_LAST | (receive_data1 ? BUFFER_DATA1 : 0));
    receive_data1 ^= 1u;
    receive_armed = 1;
}

static void receive_done(void)
{
    u32 count = REG(EP_OUT_BUFFER_CONTROL(2)) & BUFFER_LENGTH;
    chipsharp_usb_rx_put(dpram(RECEIVE_BUFFER), count > PACKET ? PACKET : count);
    receive_armed = 0;
    receive_arm();
}

// The IN endpoint sends what the console holds, a packet at a time; after a full one that emptied it, an empty one.
static void send_next(void)
{
    if (!configured || send_busy || send_halted)
    {
        return;
    }

    u32 count = chipsharp_usb_tx_take(dpram(SEND_BUFFER), PACKET);
    if (count == 0 && !send_empty_owed)
    {
        return;
    }

    send_empty_owed = count == PACKET;
    arm(EP_IN_BUFFER_CONTROL(3), count | BUFFER_FULL | BUFFER_LAST | (send_data1 ? BUFFER_DATA1 : 0));
    send_data1 ^= 1u;
    send_busy = 1;
}

static void send_done(void)
{
    send_busy = 0;
    send_next();
}

// SET_CONFIGURATION: the function's endpoints on (1) or off (0), each afresh: DATA0, nothing armed but the OUT endpoint.
void chipsharp_usb_configure(u32 on)
{
    for (u32 n = 1; n <= 3; n++)
    {
        REG(EP_IN_BUFFER_CONTROL(n)) = 0;
        REG(EP_OUT_BUFFER_CONTROL(n)) = 0;
    }

    REG(EP_IN_CONTROL(1)) = on ? EP_ENABLE | EP_INTERRUPT_PER_BUFFER | EP_TYPE_INTERRUPT | ACM_BUFFER : 0;
    REG(EP_OUT_CONTROL(2)) = on ? EP_ENABLE | EP_INTERRUPT_PER_BUFFER | EP_TYPE_BULK | RECEIVE_BUFFER : 0;
    REG(EP_IN_CONTROL(3)) = on ? EP_ENABLE | EP_INTERRUPT_PER_BUFFER | EP_TYPE_BULK | SEND_BUFFER : 0;
    configured = (u8)on;
    receive_data1 = 0;
    receive_armed = 0;
    receive_halted = 0;
    send_data1 = 0;
    send_busy = 0;
    send_halted = 0;
    send_empty_owed = 0;
    acm_halted = 0;
    receive_arm();
#if __has_include("chipsharp_usb_class.h")
    pipes_configure(on);
#endif
}

// SET_FEATURE (set) and CLEAR_FEATURE of ENDPOINT_HALT on one of the function's endpoints: a STALL, or none and its data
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
        REG(EP_IN_BUFFER_CONTROL(1)) = set ? BUFFER_STALL : 0;
        acm_halted = (u8)set;
        return 1;

    case ENDPOINT_RECEIVE:
        REG(EP_OUT_BUFFER_CONTROL(2)) = set ? BUFFER_STALL : 0;
        receive_halted = (u8)set;
        receive_armed = 0;
        receive_data1 = 0;
        receive_arm();
        return 1;

    case ENDPOINT_SEND:
        REG(EP_IN_BUFFER_CONTROL(3)) = set ? BUFFER_STALL : 0;
        send_halted = (u8)set;
        send_busy = 0;
        send_data1 = 0;
        send_next();
        return 1;

    default:
#if __has_include("chipsharp_usb_class.h")
        return pipe_halt(endpoint, set);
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
        return pipe_halted(endpoint);
#else
        return -1;
#endif
    }
}

// SET_ADDRESS, after its status stage.
void chipsharp_usb_set_address(u32 address)
{
    REG(USB_ADDR_ENDP) = address & 0x7fu;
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
// For each pipe of chipsharp_usb_class_endpoints (4 bytes: the IN endpoint, the OUT endpoint, 0 for none, the transfer
// type, the packet's size), what the console's endpoints do above: an IN packet as soon as the class has one, an OUT
// packet only while the class has room for it, each endpoint's data toggle, and its STALL.

#if __has_include("chipsharp_usb_class.h")
extern const u8 chipsharp_usb_class_endpoints[];
u32 chipsharp_usb_class_take(u32 pipe, volatile u8 *to);
int chipsharp_usb_class_room(u32 pipe);
void chipsharp_usb_class_put(u32 pipe, const volatile u8 *from, u32 count);
void chipsharp_usb_class_cleared(u32 pipe);

#define PIPES 3u
#define PIPE_IN(p) chipsharp_usb_class_endpoints[4u * (p)]
#define PIPE_OUT(p) chipsharp_usb_class_endpoints[4u * (p) + 1u]
#define PIPE_TYPE(p) ((u32)chipsharp_usb_class_endpoints[4u * (p) + 2u] << 26)
#define PIPE_PACKET(p) chipsharp_usb_class_endpoints[4u * (p) + 3u]
#define PIPE_IN_BUFFER(p) (0x240u + 0x80u * (p))
#define PIPE_OUT_BUFFER(p) (0x280u + 0x80u * (p))
#define NO_PACKET 0xffffffffu
#define STALL_NOW 0xfffffffeu // chipsharp_usb_class_take: the endpoint halts now
#define ROOM_STALL 2          // chipsharp_usb_class_room: the same

static struct
{
    u8 in_data1, in_busy, in_halted, out_data1, out_armed, out_halted;
} pipes[PIPES];

static void pipe_receive_arm(u32 p)
{
    if (!configured || PIPE_OUT(p) == 0 || pipes[p].out_armed || pipes[p].out_halted)
    {
        return;
    }

    int room = chipsharp_usb_class_room(p);
    if (room == ROOM_STALL)
    {
        pipes[p].out_halted = 1;
        REG(EP_OUT_BUFFER_CONTROL(PIPE_OUT(p))) = BUFFER_STALL;
    }
    else if (room != 0)
    {
        arm(EP_OUT_BUFFER_CONTROL(PIPE_OUT(p)), PIPE_PACKET(p) | BUFFER_LAST | (pipes[p].out_data1 ? BUFFER_DATA1 : 0));
        pipes[p].out_data1 ^= 1u;
        pipes[p].out_armed = 1;
    }
}

static void pipe_send_next(u32 p)
{
    if (!configured || PIPE_IN(p) == 0 || pipes[p].in_busy || pipes[p].in_halted)
    {
        return;
    }

    u32 count = chipsharp_usb_class_take(p, dpram(PIPE_IN_BUFFER(p)));
    if (count == STALL_NOW)
    {
        pipes[p].in_halted = 1;
        REG(EP_IN_BUFFER_CONTROL(PIPE_IN(p))) = BUFFER_STALL;
    }
    else if (count != NO_PACKET)
    {
        arm(EP_IN_BUFFER_CONTROL(PIPE_IN(p)), count | BUFFER_FULL | BUFFER_LAST | (pipes[p].in_data1 ? BUFFER_DATA1 : 0));
        pipes[p].in_data1 ^= 1u;
        pipes[p].in_busy = 1;
    }
}

// A class has something new for its pipe: a packet to send, room for one, or a STALL.
void chipsharp_usb_class_ready(u32 pipe)
{
    pipe_send_next(pipe);
    pipe_receive_arm(pipe);
}

static void pipes_configure(u32 on)
{
    for (u32 p = 0; p < PIPES; p++)
    {
        u32 in = PIPE_IN(p);
        u32 out = PIPE_OUT(p);
        if (in != 0)
        {
            REG(EP_IN_BUFFER_CONTROL(in)) = 0;
            REG(EP_IN_CONTROL(in)) = on ? EP_ENABLE | EP_INTERRUPT_PER_BUFFER | PIPE_TYPE(p) | PIPE_IN_BUFFER(p) : 0;
        }

        if (out != 0)
        {
            REG(EP_OUT_BUFFER_CONTROL(out)) = 0;
            REG(EP_OUT_CONTROL(out)) = on ? EP_ENABLE | EP_INTERRUPT_PER_BUFFER | PIPE_TYPE(p) | PIPE_OUT_BUFFER(p) : 0;
        }

        pipes[p].in_data1 = 0;
        pipes[p].in_busy = 0;
        pipes[p].in_halted = 0;
        pipes[p].out_data1 = 0;
        pipes[p].out_armed = 0;
        pipes[p].out_halted = 0;
        pipe_receive_arm(p);
    }
}

// SET_FEATURE and CLEAR_FEATURE of ENDPOINT_HALT on a pipe's endpoint, as chipsharp_usb_halt; once it is cleared, what
// the class has next goes (or its STALL again).
static int pipe_halt(u32 endpoint, u32 set)
{
    for (u32 p = 0; p < PIPES; p++)
    {
        if (PIPE_IN(p) != 0 && endpoint == (PIPE_IN(p) | 0x80u))
        {
            REG(EP_IN_BUFFER_CONTROL(PIPE_IN(p))) = set ? BUFFER_STALL : 0;
            pipes[p].in_halted = (u8)set;
            pipes[p].in_busy = 0;
            pipes[p].in_data1 = 0;
            if (!set)
            {
                chipsharp_usb_class_cleared(p);
            }

            pipe_send_next(p);
            return 1;
        }

        if (PIPE_OUT(p) != 0 && endpoint == PIPE_OUT(p))
        {
            REG(EP_OUT_BUFFER_CONTROL(PIPE_OUT(p))) = set ? BUFFER_STALL : 0;
            pipes[p].out_halted = (u8)set;
            pipes[p].out_armed = 0;
            pipes[p].out_data1 = 0;
            pipe_receive_arm(p);
            return 1;
        }
    }

    return 0;
}

static int pipe_halted(u32 endpoint)
{
    for (u32 p = 0; p < PIPES; p++)
    {
        if (PIPE_IN(p) != 0 && endpoint == (PIPE_IN(p) | 0x80u))
        {
            return pipes[p].in_halted;
        }

        if (PIPE_OUT(p) != 0 && endpoint == PIPE_OUT(p))
        {
            return pipes[p].out_halted;
        }
    }

    return -1;
}

// The pipes' part of BUFF_STATUS: endpoint n IN is bit 2n, OUT 2n + 1.
static void pipes_done(u32 done)
{
    for (u32 p = 0; p < PIPES; p++)
    {
        int went = PIPE_IN(p) != 0 && (done & 1u << 2u * PIPE_IN(p)) != 0;
        int came = PIPE_OUT(p) != 0 && (done & 2u << 2u * PIPE_OUT(p)) != 0 && pipes[p].out_armed;
        if (came)
        {
            u32 count = REG(EP_OUT_BUFFER_CONTROL(PIPE_OUT(p))) & BUFFER_LENGTH;
            pipes[p].out_armed = 0;
            chipsharp_usb_class_put(p, dpram(PIPE_OUT_BUFFER(p)), count > PIPE_PACKET(p) ? PIPE_PACKET(p) : count);
        }

        if (went)
        {
            pipes[p].in_busy = 0;
        }

        if (went || came)
        {
            chipsharp_usb_class_ready(p); // a packet that came may have made an answer, and one that went room
        }
    }
}
#endif

// ---- The bus -------------------------------------------------------------------------------------------------------

// The end of a bus reset: address 0, the function's endpoints off, endpoint 0 idle (TinyUSB's order: the address, the
// endpoints, then BUS_RESET cleared).
static void bus_reset(void)
{
    REG(USB_ADDR_ENDP) = 0;
    chipsharp_usb_configure(0);
    REG(EP_IN_BUFFER_CONTROL(0)) = 0;
    REG(EP_OUT_BUFFER_CONTROL(0)) = 0;
    stage = STAGE_IDLE;
    chipsharp_usb_bus_reset();
    REG(USB_SIE_STATUS) = SIE_STATUS_BUS_RESET;
}

// USBCTRL_IRQ, and the console's polling (with the runtime's interrupts masked): the buffers done, a SETUP, a bus reset.
void chipsharp_rp2_usb_interrupt(void)
{
    if (!started)
    {
        return;
    }

    u32 status = REG(USB_INTS);
    if ((status & INT_BUFF_STATUS) != 0)
    {
        u32 done = REG(USB_BUFF_STATUS);
        REG(USB_BUFF_STATUS) = done; // write 1 to clear, each seen
        if ((done & DONE_EP0_IN) != 0)
        {
            ep0_in_done();
        }

        if ((done & DONE_EP0_OUT) != 0)
        {
            ep0_out_done();
        }

        if ((done & DONE_RECEIVE) != 0)
        {
            receive_done();
        }

        if ((done & DONE_SEND) != 0)
        {
            send_done();
        }

#if __has_include("chipsharp_usb_class.h")
        pipes_done(done);
#endif
    }

    if ((status & INT_SETUP_REQ) != 0)
    {
        setup_received();
    }

    if ((status & INT_BUS_RESET) != 0)
    {
        bus_reset();
    }
}

void chipsharp_usb_poll(void)
{
    chipsharp_rp2_usb_interrupt();
}

// ---- Start-up ------------------------------------------------------------------------------------------------------

// The controller, its clock running and out of reset (the chip's file): TinyUSB's rp2040_usb_init and dcd_init, every
// register written whole (no read-modify-write).
void chipsharp_rp2_usb_start(void)
{
    for (u32 offset = 0; offset < EP0_BUFFER; offset += 4)
    {
        REG(DPRAM + offset) = 0; // the setup packet, the endpoints' controls and buffer controls
    }

    REG(USB_USB_MUXING) = MUXING_TO_PHY | MUXING_SOFTCON;
    REG(USB_USB_PWR) = PWR_VBUS_DETECT | PWR_VBUS_DETECT_OVERRIDE_EN;
    REG(USB_MAIN_CTRL) = MAIN_CTRL_CONTROLLER_EN;
    REG(USB_SIE_CTRL) = SIE_CTRL_EP0_INT_1BUF;
    REG(USB_INTE) = INT_BUFF_STATUS | INT_BUS_RESET | INT_SETUP_REQ;
    stage = STAGE_IDLE;
    ep0_data1 = 1;
    started = 1;
}

// The pull-up on D+ (the PC sees a full-speed device), or off (it sees the device go).
void chipsharp_rp2_usb_connect(void)
{
    REG(USB_SIE_CTRL) = SIE_CTRL_EP0_INT_1BUF | SIE_CTRL_PULLUP_EN;
}

void chipsharp_rp2_usb_disconnect(void)
{
    REG(USB_SIE_CTRL) = SIE_CTRL_EP0_INT_1BUF;
}

int chipsharp_rp2_usb_started(void)
{
    return started;
}
