// ChipSharp runtime for the nRF52840: the console on the chip's own USB port, for a board whose "consolePort" is "usb"
// (the board "nrf52840-supermini-usb": the SuperMini's USB-C port is wired to the chip's D+ and D-, its dedicated pins,
// and the board has no USB-serial chip). Nrf52840Runtime builds this file in then, and only then. Not yet tried on a real
// board.
//
// The USB device is chipsharp_usb_cdc.c's CDC ACM function, the Pico's and the RP2350-Zero's, with the same descriptors
// (chipsharp_usb_descriptors.c, which the runtime writes); this file is its controller driver on Nordic's USBD and the
// chip's part. Written from the nRF52840 Product Specification v1.11 ("PS": "USBD", "POWER") and checked step by step
// against nrfx v4.7.1's driver (drivers/src/nrfx_usbd.c, nrfx_usbd_errata.h, bsp/stable/mdk/nrf52/nrf52_erratas.h;
// BSD-3-Clause) and TinyUSB 0.18.0's (src/portable/nordic/nrf5x/dcd_nrf5x.c; MIT), which Adafruit's nRF52 bootloader
// and its Arduino core run. Nothing of theirs is copied. What the ARMv7-M chips' USB files share is compiled in its object
// (armv7m_usb.h: the masks, the console's waits, the time, the system reset; armv7m_usb_console.h: the console's
// functions and the program's end).
//
//   nrf52840_usb_start      from chipsharp_chip_init, the 32 MHz crystal running (USBD needs HFXO: PS "USBD"): which of
//                           Nordic's workarounds the chip needs (below), POWER's USB events on (USBDETECTED, USBREMOVED,
//                           USBPWRRDY: IRQ 0, CLOCK_POWER, which the runtime uses for nothing else), then the power
//                           looked at once (power: the events may have come before the program, as the bootloader had USB)
//   power                   USBD kept in step with VBUS (POWER's USBREGSTATUS: VBUSDETECT, OUTPUTRDY): enabled only once
//                           VBUS is there (PS: "Enable USBD only after VBUS has been detected"), its pull-up on D+ only
//                           once USBD is ready (EVENTCAUSE's READY) and the USB regulator too (OUTPUTRDY, the USBPWRRDY
//                           event: PS, "USB power-up sequence"), when the PC sees a full-speed device; off again when
//                           VBUS goes (USBREMOVED). A board that never sees VBUS (on a battery) never enables USBD, and
//                           the program runs on: every wait below is bounded (in Renode, whose POWER shows VBUS but which
//                           has no USBD, USBD's READY never comes either)
//   chipsharp_isr_irq39,    USBD's interrupt and POWER's, and the console's polling (chipsharp_usb_poll), which also wake
//   chipsharp_isr_irq0      the console's waits: VBUS's changes, a bus reset, a SETUP, endpoint 0's data done, the
//                           function's endpoints' data (EPDATA)
//   chipsharp_console_write, chipsharp_failure_write, ChipSharp_Runtime_ConsoleRead
//                           the console's functions of the hardware contract, the USB console's (UARTE0 is then the
//                           program's serial port 0 alone, nrf52840_uarte.c; armv7m_usb_console.h's)
//   nrf52840_usb_before_halt  from chipsharp_before_halt (the program ended, or failed): what the console holds goes
//                           out, then the chip answers the PC for ever, its other interrupts off, so that the PC can still
//                           open the port at 1200 baud to reboot it into the bootloader (and a board plugged in only now
//                           still comes up): whether or not VBUS is there now; it returns at once only when USB was never
//                           set up, a failure before the start-up's end (armv7m_usb_console.h's, on USBD's and POWER's
//                           interrupts and this file's driver)
//   chipsharp_isr_hardfault a fault (a failure's breakpoint without a debugger is one too, ARMv7-M ARM B1.5.8): the
//                           outputs off (a program with PWM, nrf52840_pwm.c), then the controller polled for ever (no
//                           interrupt preempts a HardFault), so that the PC can still reboot the chip into the bootloader
//                           (armv7m_usb_console.h's)
//
// Endpoint 0 (PS "Control transfers"). USBD takes the SETUP's 8 bytes itself (EP0SETUP; BMREQUESTTYPE to WLENGTHH) and
// keeps endpoint 0's data toggles. SET_ADDRESS is the hardware's: "The USBD peripheral handles the SetAddress transfer by
// itself", and software "shall not process this command other than updating its state machine" nor "initiate a status
// stage" (PS): it is never passed to chipsharp_usb_setup (TinyUSB's dcd_int_handler filters it the same way), and
// chipsharp_usb_set_address does nothing. A control read: each packet copied into RAM, STARTEPIN[0], ENDEPIN[0]; the PC's
// ACK is EP0DATADONE, then the next packet, or after the last one EP0STATUS, which lets the status stage (the PC's empty
// OUT) through. A control write (SET_LINE_CODING): EP0RCVOUT lets the PC's OUT packet in, EP0DATADONE, SIZE.EPOUT[0]
// bytes moved into RAM (STARTEPOUT[0], ENDEPOUT[0]), then EP0STATUS. A request with no data: EP0STATUS. There is no
// event at the end of a status stage (TinyUSB: "The nRF doesn't interrupt on status transmit"), so
// chipsharp_usb_status_done is called right after EP0STATUS; the 1200-baud touch's reboot waits for the status stage
// itself (below). A request the device does not have: EP0STALL, which the next SETUP overrides (PS).
//
// The function's endpoints (Arduino's CDC function, as chipsharp_rp2_usb.c serves it): 0x81 interrupt IN, enabled and
// never started, so the PC's IN tokens are NAKed ("Until EasyDMA moves new data into USBD ... the hardware NAKs IN
// tokens", PS); 0x02 bulk OUT and 0x83 bulk IN, 64 bytes. EPINEN and EPOUTEN enable them at SET_CONFIGURATION, EPSTALL
// clears their halts and DTOGGLE (the endpoint selected by a write with VALUE Nop, then written Data0: TinyUSB's
// dcd_edpt_clear_stall) puts their toggles to DATA0 (USB 2.0 9.1.1.5, 9.4.5). The OUT endpoint NAKs "until the software
// writes any value to register SIZE.EPOUT[n]" (PS), which configure does once; a packet that comes is ACKed (EPDATA,
// EPDATASTATUS's EPOUT2) and kept in USBD's buffer, the next ones NAKed, until EasyDMA has moved it into RAM ("Only when
// the EasyDMA transfer is done (signalled by the ENDEPOUT[n] event)" does the endpoint take the next, PS; nrfx and TinyUSB
// write SIZE.EPOUT only to open the endpoint or drop its data). So a packet is moved only while a whole one fits in the
// console's receive buffer, else it waits in USBD (the PC NAKed meanwhile) until the console has taken bytes
// (chipsharp_usb_receive_ready): no byte is lost however long the program takes. The IN endpoint: a packet of what the
// console holds moved into USBD (STARTEPIN[3], ENDEPIN[3]), sent at the PC's next IN; EPDATA's EPIN3 says it was ACKed,
// and the next goes; a full packet that empties the console is followed by an empty one (MAXCNT 0), so that the PC's
// read ends (TinyUSB's cdc_device.c, Arduino's USB_Send).
//
// A program with other USB classes beside the console (chipsharp_usb_class.h is in its build then) has their endpoints
// too, chipsharp_usb_class.c's pipes, on endpoints 4 to 6 (USBD has 1 to 7 beside endpoint 0), each as
// the console's: a packet that comes waits in USBD until the class has room for it.
//
// EasyDMA (PS "USBD", EasyDMA): "Only a single EasyDMA transfer can take place in USBD at any time", from and to the
// Data RAM, the buffers "32-bit aligned in memory" (the descriptors are constants in flash: every packet goes through
// one 64-byte buffer in RAM). Each transfer here is started and waited for to its END event (a few microseconds for 64
// bytes) before anything else, with the runtime's interrupts masked or in the USB interrupt, as nrfx's
// usbd_dmareq_process does ("There is a lot of USBD registers that cannot be accessed during EasyDMA transfer"): so one
// buffer serves endpoint 0 and both bulk endpoints, and no task (EP0STATUS, EP0RCVOUT) is ever started during one.
//
// Nordic's anomalies (nrf52_erratas.h v4.7.1: the nRF52840 is FICR 0x10000130 == 8, its revision FICR 0x10000134, as
// nrf52840_runtime.c's workarounds read them; a chip that is not one, as a simulator's whose FICR reads 0, gets none):
//   171 "USBD might not reach its active state" (every revision) and 187 "USB cannot be enabled" (revision 1 on): around
//       ENABLE, until READY, the words nrfx's usbd_errata_171_begin/end and usbd_errata_187_211_begin/end write (behind
//       the key at 0x4006EC00 while it reads 0), in nrfx's usbd_enable order and TinyUSB's tusb_hal_nrf_power_event's
//   199 "USBD cannot receive tasks during DMA" (every revision): 0x82 at 0x40027C1C before each STARTEP task, 0 after its
//       END event (nrfx's usbd_dma_pending_set and usbd_dma_pending_clear)
//   nrfx_usbd_disable's even count: when VBUS goes and USBD is disabled after an odd number of bytes moved by EasyDMA in
//       all, one more byte is moved first ("Prevent invalid bus request after next USBD enable")
//   211 "Device remains in SUSPEND too long" (revision 1 on) only matters in LOWPOWER, which this file never enters:
//       suspend is not handled (no USBEVENT interrupt; the device draws what it draws, as on the RP2040's USB console);
//       166 "ISO double buffering not functional" is the isochronous endpoints', which the device has none of; 104, 154
//       and 200 are the engineering chips' (revision 0 only), not handled, as nrf52840_runtime.c handles none of revision
//       0's but SystemInit's; 223 is not the nRF52840's
//
// The reboot into the bootloader (the 1200-baud touch, chipsharp_usb_reboot): 5 ms for the status stage of the
// request (the hardware answers the PC's IN after EP0STATUS), the pull-up off (the PC sees the device go), 5 ms, then
// POWER's GPREGRET (a retained register) at 0x57 and a system reset (SCB's AIRCR: VECTKEY 0x05FA, SYSRESETREQ: ARMv7-M
// ARM B3.2.6; armv7m_usb_system_reset). Adafruit's nRF52 bootloader (0.6.0, src/main.c: DFU_MAGIC_UF2_RESET 0x57) then
// starts its USB drive and serial port ("with CDC and MSC interfaces"), clears GPREGRET, and restarts the program if USB
// is not enumerated within 3 s: chipsharp flash finds the drive NICENANO and copies the .uf2, as after a double tap of
// reset.
//
// Beside Bluetooth LE (Bluetooth LE step 5: a program that uses Ble, linked for Nordic's SoftDevice S140 6.1.1, whose
// build has nrf52840_ble.h): POWER is the SoftDevice's once it is enabled (S140 SoftDevice Specification, "Hardware
// peripherals": restricted, used through its API; its interrupt, IRQ 0, the SoftDevice's own: nrf_nvic.h's
// __NRF_NVIC_SD_IRQS_0). Until the program's first use of the radio enables it, this file drives POWER as above; then
// nrf52840_ble.c's enable hands it over (nrf52840_usb_handover: POWER's USB events and IRQ 0 off, as Adafruit's nRF52
// Arduino core releases POWER before sd_softdevice_enable), asks the SoftDevice for its USB events
// (sd_power_usbdetected_enable, _usbremoved_enable, _usbpwrrdy_enable) and passes each on with the USB regulator's status
// (sd_power_usbregstatus_get) to nrf52840_usb_vbus, which keeps USBD in step with VBUS as power does. GPREGRET's write
// for the 1200-baud touch goes through sd_power_gpregret_clr and _set meanwhile (nrf52840_ble_gpregret). Once nothing of
// the SoftDevice's can run (PRIMASK set: the program's end, whose answers to the PC follow it; or the HardFault), this
// file drives POWER itself again. USBD itself is none of the SoftDevice's peripherals, and its interrupt (IRQ 39) is the
// program's.

#include "nrf52840_chip.h"

#if __has_include("nrf52840_ble.h")
// a program that uses Ble: POWER through the SoftDevice once it is enabled
#include "nrf52840_ble.h"
#endif

#define REG(address) (*(volatile u32 *)(address))

#define ENDPOINT_ACM 0x81u
#define ENDPOINT_RECEIVE 0x02u
#define ENDPOINT_SEND 0x83u
#define PACKET 64u

// EPIN[n] and EPOUT[n]: PTR, MAXCNT and AMOUNT, 0x14 bytes apart (PS "USBD" registers: EPIN[0].PTR 0x600, EPIN[1].PTR
// 0x614, ...; EPOUT[0].PTR 0x700); the STARTEPIN[n], STARTEPOUT[n] tasks and ENDEPIN[n], ENDEPOUT[n] events a word apart
#define EP_STRIDE 0x14u

// The words nrfx's workarounds write, which the SVD does not name (nrfx v4.7.1 nrfx_usbd.c)
#define ERRATA_KEY_REGISTER 0x4006ec00u // reads 0 while locked; ERRATA_KEY opens it
#define ERRATA_KEY 0x9375u
#define ERRATA_171_REGISTER 0x4006ec14u
#define ERRATA_171_ON 0xc0u
#define ERRATA_187_REGISTER 0x4006ed14u
#define ERRATA_187_ON 0x3u
#define ERRATA_199_REGISTER 0x40027c1cu
#define ERRATA_199_ON 0x82u

// Which of them the chip needs
#define FIX_171 1u
#define FIX_187 2u
#define FIX_199 4u

// What GPREGRET says to Adafruit's bootloader: start the UF2 drive (src/main.c, DFU_MAGIC_UF2_RESET)
#define DFU_MAGIC_UF2_RESET 0x57u

// The longest waits, in microseconds: an EasyDMA transfer of 64 bytes takes a few; ENABLE's READY "a few us" (nrfx)
#define DMA_LIMIT 1000u
#define READY_LIMIT 10000u

// chipsharp_usb_setup's answers
#define USB_STALL 0
#define USB_SEND 1
#define USB_RECEIVE 2
#define USB_STATUS 3

#define SET_ADDRESS 5u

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
static void pipes_data(u32 status);
#endif

// Endpoint 0's stages
#define STAGE_IDLE 0
#define STAGE_DATA_IN 1
#define STAGE_DATA_OUT 2

static u8 buffer[PACKET] __attribute__((aligned(4))); // EasyDMA's, in RAM, every packet's
static u8 fixes;          // FIX_...
static u8 dma_odd;        // the bytes EasyDMA moved since ENABLE, odd (1) or even
static u8 monitoring;     // POWER's USB events are watched: nrf52840_usb_start has run
static u8 enabled;        // USBD is enabled
static u8 connected;      // and its pull-up on: the PC sees the device

static u8 stage;
static const u8 *ep0_from;
static u8 *ep0_to;
static u32 ep0_left;      // bytes of the data stage still to send or receive
static u32 ep0_room;      // bytes the request's buffer still takes (the PC's beyond them are dropped)
static u32 ep0_received;
static u8 ep0_short;      // the data stage is shorter than wLength: it ends with a short packet (an empty one after 64)
static u8 ep0_last;       // the packet sent is the data stage's last

static u8 configured;
static u8 receive_waiting, receive_halted;
static u8 send_busy, send_halted, send_empty_owed;
static u8 acm_halted;

// ---- EasyDMA -------------------------------------------------------------------------------------------------------

// A word of nrfx's workarounds: behind the key while the key's register reads 0 (nrfx's usbd_errata_171_begin).
static void errata_write(u32 address, u32 value)
{
    if (REG(ERRATA_KEY_REGISTER) == 0)
    {
        REG(ERRATA_KEY_REGISTER) = ERRATA_KEY;
        REG(address) = value;
        REG(ERRATA_KEY_REGISTER) = ERRATA_KEY;
    }
    else
    {
        REG(address) = value;
    }
}

// One EasyDMA transfer, started (its task) and waited for (its END event), anomaly 199's word around it.
static void dma(u32 task, u32 end)
{
    NRF_CLEAR(REG(end));
    if (fixes & FIX_199)
    {
        REG(ERRATA_199_REGISTER) = ERRATA_199_ON;
    }

    REG(task) = 1u;
    u32 since = (u32)armv7m_microseconds();
    while (REG(end) == 0 && (u32)armv7m_microseconds() - since < DMA_LIMIT)
    {
    }

    if (fixes & FIX_199)
    {
        REG(ERRATA_199_REGISTER) = 0;
    }

    NRF_CLEAR(REG(end));
}

// count bytes of the buffer into IN endpoint n's buffer in USBD (0 or 3), which sends them at the PC's next IN.
static void dma_in(u32 n, u32 count)
{
    REG(USBD_EPIN0_PTR_ADDRESS + EP_STRIDE * n) = (u32)(__UINTPTR_TYPE__)buffer;
    REG(USBD_EPIN0_MAXCNT_ADDRESS + EP_STRIDE * n) = count;
    dma(USBD_TASKS_STARTEPIN0_ADDRESS + 4u * n, USBD_EVENTS_ENDEPIN0_ADDRESS + 4u * n);
    dma_odd ^= (u8)(REG(USBD_EPIN0_AMOUNT_ADDRESS + EP_STRIDE * n) & 1u);
}

// The packet OUT endpoint n (0 or 2) received, count bytes, into the buffer.
static void dma_out(u32 n, u32 count)
{
    REG(USBD_EPOUT0_PTR_ADDRESS + EP_STRIDE * n) = (u32)(__UINTPTR_TYPE__)buffer;
    REG(USBD_EPOUT0_MAXCNT_ADDRESS + EP_STRIDE * n) = count;
    dma(USBD_TASKS_STARTEPOUT0_ADDRESS + 4u * n, USBD_EVENTS_ENDEPOUT0_ADDRESS + 4u * n);
    dma_odd ^= (u8)(REG(USBD_EPOUT0_AMOUNT_ADDRESS + EP_STRIDE * n) & 1u);
}

// ---- Endpoint 0 ----------------------------------------------------------------------------------------------------

// The next packet of the data stage to the PC: up to 64 bytes, through the buffer in RAM; the last one is short (an
// empty one when the stage is a whole number of packets shorter than wLength: USB 2.0 5.5.3).
static void ep0_send(void)
{
    u32 count = ep0_left > PACKET ? PACKET : ep0_left;
    for (u32 i = 0; i < count; i++)
    {
        buffer[i] = ep0_from[i];
    }

    ep0_from += count;
    ep0_left -= count;
    ep0_last = count < PACKET || (ep0_left == 0 && !ep0_short);
    if (ep0_left == 0 && count == PACKET)
    {
        ep0_short = 0; // the empty packet next, which is the last
    }

    dma_in(0, count);
}

// The status stage of a request with no data, or with data from the PC: the hardware answers the PC's IN with an empty
// packet; it says nothing when that is done, so the status stage counts as done now.
static void ep0_status(void)
{
    stage = STAGE_IDLE;
    NRF_TRIGGER(USBD_TASKS_EP0STATUS);
    chipsharp_usb_status_done();
}

static void setup_received(void)
{
    u8 setup[8];
    for (u32 i = 0; i < 8; i++)
    {
        setup[i] = (u8)REG(USBD_BMREQUESTTYPE_ADDRESS + 4u * i); // BMREQUESTTYPE, BREQUEST, WVALUEL ... WLENGTHH
    }

    stage = STAGE_IDLE;
    if ((setup[0] & 0x7fu) == 0 && setup[1] == SET_ADDRESS)
    {
        return; // the hardware's (PS): no status stage from here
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
        if (asked == 0)
        {
            chipsharp_usb_received(0);
            ep0_status();
            break;
        }

        ep0_to = receive;
        ep0_room = length; // at most length bytes are kept
        ep0_received = 0;
        ep0_left = asked;
        stage = STAGE_DATA_OUT;
        NRF_TRIGGER(USBD_TASKS_EP0RCVOUT);
        break;

    case USB_STATUS:
        ep0_status();
        break;

    default:
        NRF_TRIGGER(USBD_TASKS_EP0STALL);
        break;
    }
}

// EP0DATADONE: the PC ACKed a packet of the data stage, or sent one.
static void ep0_done(void)
{
    if (stage == STAGE_DATA_IN)
    {
        if (ep0_last)
        {
            stage = STAGE_IDLE;
            NRF_TRIGGER(USBD_TASKS_EP0STATUS); // the PC's empty OUT, the status stage, let through
        }
        else
        {
            ep0_send();
        }
    }
    else if (stage == STAGE_DATA_OUT)
    {
        u32 count = REG(USBD_SIZE_EPOUT0_ADDRESS);
        count = count > PACKET ? PACKET : count;
        dma_out(0, count);
        for (u32 i = 0; i < count && ep0_room > 0; i++, ep0_room--)
        {
            *ep0_to++ = buffer[i];
            ep0_received++;
        }

        ep0_left = count >= ep0_left ? 0 : ep0_left - count;
        if (ep0_left == 0 || count < PACKET)
        {
            chipsharp_usb_received(ep0_received);
            ep0_status();
        }
        else
        {
            NRF_TRIGGER(USBD_TASKS_EP0RCVOUT);
        }
    }
}

// ---- The function's endpoints --------------------------------------------------------------------------------------

// The packet USBD holds for the OUT endpoint, moved into the console's receive buffer while a whole one fits; until then
// it stays in USBD and the PC is NAKed.
static void receive_take(void)
{
    if (!configured || !receive_waiting || receive_halted || !chipsharp_usb_rx_room())
    {
        return;
    }

    u32 count = REG(USBD_SIZE_EPOUT2_ADDRESS);
    count = count > PACKET ? PACKET : count;
    receive_waiting = 0;
    dma_out(2, count);
    chipsharp_usb_rx_put(buffer, count);
}

// The IN endpoint sends what the console holds, a packet at a time; after a full one that emptied it, an empty one.
static void send_next(void)
{
    if (!configured || send_busy || send_halted)
    {
        return;
    }

    u32 count = chipsharp_usb_tx_take(buffer, PACKET);
    if (count == 0 && !send_empty_owed)
    {
        return;
    }

    send_empty_owed = count == PACKET;
    dma_in(3, count);
    send_busy = 1;
}

// An endpoint's data toggle back to DATA0: selected by a write with VALUE Nop, then written (TinyUSB's
// dcd_edpt_clear_stall). The endpoint's address is DTOGGLE's and EPSTALL's EP (bits 2-0) and IO (bit 7, IN) as it is.
static void toggle_data0(u32 endpoint)
{
    REG(USBD_DTOGGLE_ADDRESS) = endpoint;
    REG(USBD_DTOGGLE_ADDRESS) = USBD_DTOGGLE_VALUE_Data0 | endpoint;
}

// SET_CONFIGURATION: the function's endpoints on (1) or off (0), each afresh: no halt, DATA0, nothing started, the OUT
// endpoint open for the PC's first packet.
void chipsharp_usb_configure(u32 on)
{
    REG(USBD_EPINEN_ADDRESS) = USBD_EPINEN_IN0_MASK | (on ? USBD_EPINEN_IN1_MASK | USBD_EPINEN_IN3_MASK : 0);
    REG(USBD_EPOUTEN_ADDRESS) = USBD_EPOUTEN_OUT0_MASK | (on ? USBD_EPOUTEN_OUT2_MASK : 0);
    configured = (u8)on;
    receive_waiting = 0;
    receive_halted = 0;
    send_busy = 0;
    send_halted = 0;
    send_empty_owed = 0;
    acm_halted = 0;
    if (on)
    {
        REG(USBD_EPSTALL_ADDRESS) = USBD_EPSTALL_STALL_UnStall | ENDPOINT_ACM;
        REG(USBD_EPSTALL_ADDRESS) = USBD_EPSTALL_STALL_UnStall | ENDPOINT_SEND;
        REG(USBD_EPSTALL_ADDRESS) = USBD_EPSTALL_STALL_UnStall | ENDPOINT_RECEIVE;
        toggle_data0(ENDPOINT_ACM);
        toggle_data0(ENDPOINT_SEND);
        toggle_data0(ENDPOINT_RECEIVE);
        REG(USBD_SIZE_EPOUT2_ADDRESS) = 0; // any value: the PC's next packet is taken
    }
#if __has_include("chipsharp_usb_class.h")
    chipsharp_usb_class_open(on);
#endif
}

// SET_FEATURE (set) and CLEAR_FEATURE of ENDPOINT_HALT on one of the function's endpoints: a STALL (EPSTALL), or none and
// its data toggle DATA0 again (USB 2.0 9.4.5); 0 for an endpoint the function does not have, or while unconfigured.
int chipsharp_usb_halt(u32 endpoint, u32 set)
{
    if (!configured || (endpoint != ENDPOINT_ACM && endpoint != ENDPOINT_RECEIVE && endpoint != ENDPOINT_SEND))
    {
#if __has_include("chipsharp_usb_class.h")
        return chipsharp_usb_class_halt(endpoint, set); // 0 while unconfigured, too
#else
        return 0;
#endif
    }

    if (endpoint == ENDPOINT_RECEIVE && set)
    {
        receive_take(); // a packet USBD took before the halt, while it fits
    }

    if (!set)
    {
        toggle_data0(endpoint); // then the halt cleared, as TinyUSB's dcd_edpt_clear_stall
    }

    REG(USBD_EPSTALL_ADDRESS) = (set ? USBD_EPSTALL_STALL_Stall : USBD_EPSTALL_STALL_UnStall) | endpoint;
    if (endpoint == ENDPOINT_ACM)
    {
        acm_halted = (u8)set;
    }
    else if (endpoint == ENDPOINT_RECEIVE)
    {
        receive_halted = (u8)set;
        if (!set)
        {
            receive_waiting = 0;
            REG(USBD_SIZE_EPOUT2_ADDRESS) = 0; // what it still holds dropped, the endpoint open (nrfx's stall_clear)
        }
    }
    else
    {
        send_halted = (u8)set;
        send_busy = 0;
        send_next();
    }

    return 1;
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

// SET_ADDRESS: the hardware's, which never passes it on (above).
void chipsharp_usb_set_address(u32 address)
{
    (void)address;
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
    receive_take();
}

// ---- The other USB classes' endpoints --------------------------------------------------------------------------------
//
// chipsharp_usb_class.c's pipes, whose endpoints it says when to arm, send on and halt: what it asks of a controller.
// USBD takes an OUT packet by itself, armed or not, and NAKs the next until EasyDMA has moved it: "armed" is this
// file's, and the packet waits in USBD until then.

#if __has_include("chipsharp_usb_class.h")
extern const u8 chipsharp_usb_class_endpoints[];

#define PIPES 3u
#define PIPE_IN(p) chipsharp_usb_class_endpoints[4u * (p)]
#define PIPE_OUT(p) chipsharp_usb_class_endpoints[4u * (p) + 1u]

void chipsharp_usb_pipe_stall(u32 p, u32 in, u32 on);

static u8 pipe_armed[PIPES], pipe_waiting[PIPES];

void chipsharp_usb_pipe_open(u32 p, u32 on)
{
    pipe_armed[p] = 0;
    pipe_waiting[p] = 0;
    if (!on)
    {
        return; // chipsharp_usb_configure has just left the console's endpoints alone enabled
    }

    if (PIPE_IN(p) != 0)
    {
        REG(USBD_EPINEN_ADDRESS) |= 1u << PIPE_IN(p); // EPINEN's IN0 is bit 0, EPOUTEN's OUT0 too
        chipsharp_usb_pipe_stall(p, 1, 0);
    }

    if (PIPE_OUT(p) != 0)
    {
        REG(USBD_EPOUTEN_ADDRESS) |= 1u << PIPE_OUT(p);
        chipsharp_usb_pipe_stall(p, 0, 0);
    }
}

volatile u8 *chipsharp_usb_pipe_buffer(u32 p)
{
    (void)p;
    return buffer; // moved into USBD before anything else is sent
}

void chipsharp_usb_pipe_send(u32 p, u32 count)
{
    dma_in(PIPE_IN(p), count);
}

// The packet USBD holds for pipe p, moved to the class once it asked for one.
static void pipe_take(u32 p)
{
    if (!pipe_armed[p] || !pipe_waiting[p])
    {
        return;
    }

    u32 count = REG(USBD_SIZE_EPOUT0_ADDRESS + 4u * PIPE_OUT(p));
    count = count > PACKET ? PACKET : count;
    pipe_armed[p] = 0;
    pipe_waiting[p] = 0;
    dma_out(PIPE_OUT(p), count);
    chipsharp_usb_class_came(p, buffer, count);
}

void chipsharp_usb_pipe_receive(u32 p)
{
    pipe_armed[p] = 1;
    pipe_take(p);
}

void chipsharp_usb_pipe_stall(u32 p, u32 in, u32 on)
{
    u32 endpoint = in ? PIPE_IN(p) | 0x80u : PIPE_OUT(p);
    if (!on)
    {
        toggle_data0(endpoint);
    }

    REG(USBD_EPSTALL_ADDRESS) = (on ? USBD_EPSTALL_STALL_Stall : USBD_EPSTALL_STALL_UnStall) | endpoint;
    if (!in)
    {
        pipe_armed[p] = 0;
        if (!on)
        {
            pipe_waiting[p] = 0;
            REG(USBD_SIZE_EPOUT0_ADDRESS + 4u * endpoint) = 0; // what it still holds dropped, the endpoint open
        }
    }
}

// EPDATA of the pipes' endpoints: EPDATASTATUS has EPIN1 at bit 1 and EPOUT1 at bit 17.
static void pipes_data(u32 status)
{
    for (u32 p = 0; p < PIPES; p++)
    {
        if (PIPE_IN(p) != 0 && (status >> PIPE_IN(p) & 1u) != 0)
        {
            chipsharp_usb_class_sent(p);
        }

        if (PIPE_OUT(p) != 0 && (status >> (16u + PIPE_OUT(p)) & 1u) != 0)
        {
            pipe_waiting[p] = 1;
            pipe_take(p);
        }
    }
}
#endif

// ---- The bus and the power -----------------------------------------------------------------------------------------

// The device as after a bus reset: unconfigured, endpoint 0 idle, the port closed.
static void forget(void)
{
    chipsharp_usb_configure(0);
    stage = STAGE_IDLE;
    chipsharp_usb_bus_reset();
}

// USBD on (PS "USB power-up sequence"; nrfx's nrfx_usbd_enable and usbd_enable): READY's cause cleared, anomalies 187 and
// 171's words on, ENABLE, READY waited for, the words off again. One a bootloader left on is turned off first.
static void usb_enable(void)
{
    if (REG(USBD_ENABLE_ADDRESS) != 0)
    {
        REG(USBD_ENABLE_ADDRESS) = 0;
    }

    REG(USBD_EVENTCAUSE_ADDRESS) = USBD_EVENTCAUSE_READY_MASK; // write 1 to clear
    if (fixes & FIX_187)
    {
        errata_write(ERRATA_187_REGISTER, ERRATA_187_ON);
    }

    if (fixes & FIX_171)
    {
        errata_write(ERRATA_171_REGISTER, ERRATA_171_ON);
    }

    REG(USBD_ENABLE_ADDRESS) = 1u;
    u32 since = (u32)armv7m_microseconds();
    while ((REG(USBD_EVENTCAUSE_ADDRESS) & USBD_EVENTCAUSE_READY_MASK) == 0
        && (u32)armv7m_microseconds() - since < READY_LIMIT)
    {
    }

    REG(USBD_EVENTCAUSE_ADDRESS) = USBD_EVENTCAUSE_READY_MASK;
    if (fixes & FIX_171)
    {
        errata_write(ERRATA_171_REGISTER, 0);
    }

    if (fixes & FIX_187)
    {
        errata_write(ERRATA_187_REGISTER, 0);
    }

    dma_odd = 0;
    enabled = 1;
}

// The PC sees the device: USBD's interrupts (a bus reset, a SETUP, endpoint 0's data done, the endpoints' data) and IRQ
// 39 on, then the pull-up on D+, "only ... after USBD has been enabled through register ENABLE" (PS). No shortcut, no
// other interrupt and not LOWPOWER, whatever a bootloader left (their reset values).
static void usb_connect(void)
{
    forget();
    REG(USBD_SHORTS_ADDRESS) = 0;
    REG(USBD_LOWPOWER_ADDRESS) = USBD_LOWPOWER_LOWPOWER_ForceNormal;
    REG(USBD_INTENCLR_ADDRESS) = 0xffffffffu;
    NRF_CLEAR(USBD_EVENTS_USBRESET);
    NRF_CLEAR(USBD_EVENTS_EP0SETUP);
    NRF_CLEAR(USBD_EVENTS_EP0DATADONE);
    NRF_CLEAR(USBD_EVENTS_EPDATA);
    REG(USBD_EPDATASTATUS_ADDRESS) = REG(USBD_EPDATASTATUS_ADDRESS); // write 1 to clear
    REG(USBD_INTENSET_ADDRESS) = USBD_INTENSET_USBRESET_MASK | USBD_INTENSET_EP0SETUP_MASK | USBD_INTENSET_EP0DATADONE_MASK
        | USBD_INTENSET_EPDATA_MASK;
    ARMV7M_NVIC_ICPR[NRF52840_IRQ_USBD / 32u] = 1u << (NRF52840_IRQ_USBD % 32u);
    armv7m_enable_irq(NRF52840_IRQ_USBD);
    REG(USBD_USBPULLUP_ADDRESS) = USBD_USBPULLUP_CONNECT_Enabled;
    connected = 1;
}

// VBUS gone: the pull-up off, the interrupt off, USBD off (nrfx's nrfx_usbd_disable, its even count of bytes moved
// first), the device as after a bus reset.
static void usb_disable(void)
{
    REG(USBD_USBPULLUP_ADDRESS) = USBD_USBPULLUP_CONNECT_Disabled;
    armv7m_disable_irq(NRF52840_IRQ_USBD);
    REG(USBD_INTENCLR_ADDRESS) = 0xffffffffu;
    forget();
    if (dma_odd)
    {
        buffer[0] = 0;
        dma_in(0, 1);
    }

    REG(USBD_ENABLE_ADDRESS) = 0;
    connected = 0;
    enabled = 0;
}

// USBD in step with VBUS: the events cleared first, so that a change after the look at USBREGSTATUS makes them (and IRQ
// 0) again.
static void power(void)
{
    NRF_CLEAR(POWER_EVENTS_USBDETECTED);
    NRF_CLEAR(POWER_EVENTS_USBREMOVED);
    NRF_CLEAR(POWER_EVENTS_USBPWRRDY);
    u32 status = REG(POWER_USBREGSTATUS_ADDRESS);
    if ((status & POWER_USBREGSTATUS_VBUSDETECT_MASK) == 0)
    {
        if (enabled)
        {
            usb_disable();
        }

        return;
    }

    if (!enabled)
    {
        usb_enable();
    }

    if ((status & POWER_USBREGSTATUS_OUTPUTRDY_MASK) != 0 && !connected)
    {
        usb_connect();
    }
}

#if defined(NRF52840_BLE)
static u8 by_softdevice;  // POWER is the SoftDevice's: VBUS's changes come as its events (nrf52840_usb_vbus)
static u8 taken_back;     // and this file's again, once nothing of the SoftDevice's can run: its USB events on

// True while this file drives POWER itself: before the SoftDevice has it, and once nothing of the SoftDevice's can run
// (PRIMASK set, as at the program's end; or the HardFault, which no interrupt preempts: ARMv7-M ARM B1.5.4, IPSR 3).
static u32 power_mine(void)
{
    u32 primask;
    u32 ipsr;
    __asm__ volatile("mrs %0, primask" : "=r"(primask));
    __asm__ volatile("mrs %0, ipsr" : "=r"(ipsr));
    return !by_softdevice || (primask & 1u) != 0 || (ipsr & 0x1ffu) == 3u;
}

// Before sd_softdevice_enable (nrf52840_ble.c's enable): POWER's USB events and IRQ 0 off, nothing of IRQ 0 pending.
void nrf52840_usb_handover(void)
{
    u32 mask = armv7m_mask();
    REG(POWER_INTENCLR_ADDRESS) = POWER_INTENCLR_USBDETECTED_MASK | POWER_INTENCLR_USBREMOVED_MASK
        | POWER_INTENCLR_USBPWRRDY_MASK;
    armv7m_disable_irq(NRF52840_IRQ_CLOCK_POWER);
    ARMV7M_NVIC_ICPR[NRF52840_IRQ_CLOCK_POWER / 32u] = 1u << (NRF52840_IRQ_CLOCK_POWER % 32u);
    by_softdevice = 1;
    armv7m_unmask(mask);
}

// One of the SoftDevice's USB events (NRF_EVT_POWER_USB_DETECTED, _POWER_READY, _REMOVED), or the look after its enable,
// with the USB regulator's status (USBREGSTATUS, from sd_power_usbregstatus_get): USBD in step with VBUS, as power does
// (from SWI2, the SoftDevice's events for the program, or with the runtime's interrupts masked: never beside USBD's
// interrupt, whose priority is the same).
void nrf52840_usb_vbus(u32 status)
{
    if (!monitoring)
    {
        return;
    }

    if ((status & POWER_USBREGSTATUS_VBUSDETECT_MASK) == 0)
    {
        if (enabled)
        {
            usb_disable();
        }

        return;
    }

    if (!enabled)
    {
        usb_enable();
    }

    if ((status & POWER_USBREGSTATUS_OUTPUTRDY_MASK) != 0 && !connected)
    {
        usb_connect();
    }

    armv7m_wake();
}
#endif

// An event's register: 1 when it came, cleared then.
static u32 came(u32 event)
{
    if (REG(event) == 0)
    {
        return 0;
    }

    NRF_CLEAR(REG(event));
    return 1;
}

// USBD's interrupt and POWER's, and the console's polling (with the runtime's interrupts masked): VBUS's changes, then a
// bus reset, a SETUP (which ends what endpoint 0 did: an EP0DATADONE that came with it is the old transfer's), endpoint
// 0's data done, the endpoints' data.
static void usb_interrupt(void)
{
    if (!monitoring)
    {
        return;
    }

#if defined(NRF52840_BLE)
    if (by_softdevice && !taken_back && power_mine())
    {
        // the program's end (or a fault): POWER's USB events this file's again, so that they wake the answers' WFI
        taken_back = 1;
        REG(POWER_INTENSET_ADDRESS) = POWER_INTENSET_USBDETECTED_MASK | POWER_INTENSET_USBREMOVED_MASK
            | POWER_INTENSET_USBPWRRDY_MASK;
    }

    if (power_mine()
        && (REG(POWER_EVENTS_USBDETECTED_ADDRESS) | REG(POWER_EVENTS_USBREMOVED_ADDRESS) | REG(POWER_EVENTS_USBPWRRDY_ADDRESS)) != 0)
#else
    if ((REG(POWER_EVENTS_USBDETECTED_ADDRESS) | REG(POWER_EVENTS_USBREMOVED_ADDRESS) | REG(POWER_EVENTS_USBPWRRDY_ADDRESS)) != 0)
#endif
    {
        power();
    }

    if (!connected)
    {
        return;
    }

    u32 reset = came(USBD_EVENTS_USBRESET_ADDRESS);
    u32 setup = came(USBD_EVENTS_EP0SETUP_ADDRESS);
    u32 done = came(USBD_EVENTS_EP0DATADONE_ADDRESS);
    u32 data = came(USBD_EVENTS_EPDATA_ADDRESS);
    if (reset)
    {
        // the hardware disabled the data endpoints, cleared their halts and set the address to 0 (PS "USB reset")
        forget();
    }

    if (setup)
    {
        setup_received();
    }
    else if (done)
    {
        ep0_done();
    }

    if (data)
    {
        u32 status = REG(USBD_EPDATASTATUS_ADDRESS);
        REG(USBD_EPDATASTATUS_ADDRESS) = status; // write 1 to clear
        if ((status & USBD_EPDATASTATUS_EPIN3_MASK) != 0)
        {
            send_busy = 0;
            send_next();
        }

        if ((status & USBD_EPDATASTATUS_EPOUT2_MASK) != 0)
        {
            receive_waiting = 1;
            receive_take();
        }
#if __has_include("chipsharp_usb_class.h")
        pipes_data(status);
#endif
    }
}

void chipsharp_usb_poll(void)
{
    usb_interrupt();
}

void chipsharp_isr_irq39(void)
{
    usb_interrupt();
    armv7m_wake();
}

void chipsharp_isr_irq0(void)
{
    usb_interrupt();
    armv7m_wake();
}

// ---- Start-up ------------------------------------------------------------------------------------------------------

void nrf52840_usb_start(void)
{
    if (REG(NRF52840_FICR_VARIANT_ADDRESS) == NRF52840_ERRATA_PART)
    {
        fixes = FIX_171 | FIX_199 | (REG(NRF52840_FICR_REVISION_ADDRESS) != 0 ? FIX_187 : 0);
    }

    NRF_CLEAR(POWER_EVENTS_USBDETECTED);
    NRF_CLEAR(POWER_EVENTS_USBREMOVED);
    NRF_CLEAR(POWER_EVENTS_USBPWRRDY);
    REG(POWER_INTENSET_ADDRESS) = POWER_INTENSET_USBDETECTED_MASK | POWER_INTENSET_USBREMOVED_MASK
        | POWER_INTENSET_USBPWRRDY_MASK;
    monitoring = 1;
    armv7m_enable_irq(NRF52840_IRQ_CLOCK_POWER);
    u32 mask = armv7m_mask();
    power();
    armv7m_unmask(mask);
}

// ---- What the shared USB code asks of the chip -----------------------------------------------------------------------

// The masks, the console's waits and the time: the ARMv7-M base's (the time TIMER1's microseconds, nrf52840_runtime.c's
// armv7m_microseconds, the low 32 bits)
#include "armv7m_usb.h"

// The 1200-baud touch: the reboot into the bootloader (above).
__attribute__((noreturn)) void chipsharp_usb_reboot(void)
{
    nrf_pause(5000u);
    REG(USBD_USBPULLUP_ADDRESS) = USBD_USBPULLUP_CONNECT_Disabled;
    nrf_pause(5000u);
#if defined(NRF52840_BLE)
    // the SoftDevice's GPREGRET while it runs (POWER is its own); this file's once nothing of its can run
    if (power_mine() || !nrf52840_ble_gpregret(DFU_MAGIC_UF2_RESET))
#endif
    REG(POWER_GPREGRET_ADDRESS) = DFU_MAGIC_UF2_RESET;
    armv7m_usb_system_reset();
}

// ---- The console's functions of the hardware contract, the program's end -----------------------------------------------

// armv7m_usb_console.h's, on USBD's interrupt (IRQ 39) and POWER's (IRQ 0, VBUS's events) and this file's driver; the
// USB port started once POWER's USB events are watched
#define ARMV7M_USB_IRQ NRF52840_IRQ_USBD
#define ARMV7M_USB_VBUS_IRQ NRF52840_IRQ_CLOCK_POWER
#define ARMV7M_USB_POLL() usb_interrupt()
#define ARMV7M_USB_STARTED() monitoring
#define ARMV7M_USB_BEFORE_HALT nrf52840_usb_before_halt
#include "armv7m_usb_console.h"
