// ChipSharp runtime, shared by the chips with Synopsys' DWC2 USB OTG core: the STM32F411's OTG_FS and the STM32H743's
// OTG2 (its USB on PA11 and PA12, RM0433's "OTG_HS2", full speed with its internal PHY), in device mode, as the USB
// console's (chipsharp_usb_cdc.c) endpoints. The two chips have the same core at different addresses, with different
// FIFO RAM and a few different bits (the VBUS sensing, the PHY's power): what differs is in the chip's own file,
// stm32f411_usb.c or stm32h743_usb.c, which starts the clocks, the pins and the PHY, then this through its start
// function, with the core's address, its FIFO RAM and the options below. Not yet tried on a real board.
//
// Include-free, like every chipsharp_*.c file. Slave mode (the CPU moves every byte through the FIFOs, no DMA), device
// only, full speed. Written from ST's manuals of the core, RM0383 Rev 4 chapter 22 (OTG_FS: 22.13.1 the FIFO RAM, 22.16
// the registers, 22.17.1 core initialization, 22.17.3 device initialization, 22.17.5 the device programming model,
// 22.17.6 the operational model) and RM0433 Rev 9 chapter 57 (OTG_HS: 57.11 the FIFOs, 57.14 the registers, 57.15 the
// programming model), which describe the same core, register for register; checked step by step against TinyUSB's
// driver of the core (hathach/tinyusb 0.18.0, src/portable/synopsys/dwc2: dcd_dwc2.c, dwc2_common.c, dwc2_stm32.h;
// MIT):
//
//   chipsharp_dwc2_usb_reset      the core through its soft reset (GRSTCTL's CSRST), the full-speed PHY selected first
//                                 (GUSBCFG's PHYSEL), as TinyUSB's phy_fs_init and ST's USB_CoreInit do; the chip's file
//                                 then powers the PHY and sets the VBUS sensing (GCCFG, GOTGCTL: the soft reset clears
//                                 GOTGCTL, not GCCFG: RM0433 57.14.5, CSRST)
//   chipsharp_dwc2_usb_start      the core in device mode (GUSBCFG's FDMOD), at full speed (DCFG), its interrupts: a bus
//                                 reset, the end of one, a packet in the receive FIFO, an IN or OUT endpoint's event;
//                                 still disconnected (DCTL's SDIS) until chipsharp_dwc2_usb_connect
//   chipsharp_dwc2_usb_connect    the internal pull-up on D+ (DCTL's SDIS cleared): the PC sees a full-speed device
//   chipsharp_dwc2_usb_interrupt  the core's interrupt, and the console's polling: a bus reset (USBRST), its end
//                                 (ENUMDNE), the receive FIFO (RXFLVL), then the OUT and IN endpoints' events, TinyUSB's
//                                 order
//
// The FIFO RAM, in 32-bit words (RM0383 22.13.1 "Device mode": the receive FIFO takes at least one packet of endpoint 0
// and 2 words of its status, and 10 words of SETUP packets; each transmit FIFO at least one packet of its endpoint, and
// 16 words): the receive FIFO, shared by every OUT endpoint, 64 words from 0; endpoint 0's transmit FIFO 16 words at
// 64; 0x81's 16 at 80 (never filled); endpoint 2's 16 at 96 (it has no IN, but its FIFO is programmed so that none
// overlaps); 0x83's 32 at 112: 144 words, 576 bytes, of the STM32F411's 1.25 KB (RM0383 22.2) and the STM32H743's 4 KB
// (RM0433 57.3, Table 517). A packet goes in or out of a FIFO through its window, 0x1000 bytes a FIFO from the core's
// 0x1000 (any of them pops the receive FIFO), a 32-bit word at a time (RM0383 22.16.1, RM0433 57.13.1).
//
// Endpoint 0: a SETUP packet is taken whatever endpoint 0 is doing (DOEPTSIZ0's STUPCNT 3: up to three back to back,
// the last one counts); its 8 bytes come through the receive FIFO (RXFLVL, packet status 6), and the core says the SETUP
// stage is over (DOEPINT0's STUP) once the "SETUP done" entry is popped (RM0383 22.17.6, "SETUP transactions"). Each
// packet of a data stage is armed alone (DIEPTSIZ0 or DOEPTSIZ0: one packet), its end an XFRC. SET_ADDRESS writes
// DCFG's address at once, before the status stage (RM0383 22.17.5, "Endpoint initialization on SetAddress command": the
// address, then the status IN; TinyUSB's dcd_set_address), unlike the RP2's, which takes it after: the CDC layer's
// chipsharp_usb_set_address, after the status stage, writes the same address again. A STALL is DIEPCTL0's and
// DOEPCTL0's STALL, which the core clears at the next SETUP.
//
// The function's endpoints (the descriptors' order: Arduino's CDC function): 0x81 interrupt IN (16 bytes, active, never
// armed: the PC is NAKed, as Arduino's never sends SERIAL_STATE), 0x02 bulk OUT and 0x83 bulk IN, 64 bytes, each a
// packet at a time. The OUT endpoint is armed only while a whole packet fits in the console's receive buffer (the PC is
// NAKed meanwhile, no byte lost); a packet's bytes come through the receive FIFO, and go to the console at its XFRC. An
// IN packet is pushed into its FIFO right after it is armed (RM0383 22.17.6, "Generic non-periodic IN data transfers":
// DIEPTSIZ, then EPENA and CNAK, then the data): one packet at a time, into a FIFO that holds a whole one and that the
// packet before has left (its XFRC came), so it always has room. A full IN packet that ends what the console holds is
// followed by an empty one, so that the PC's read ends (TinyUSB's cdc_device.c, Arduino's USB_Send). Each endpoint
// keeps its data toggle, DATA0 from SET_CONFIGURATION and CLEAR_FEATURE(ENDPOINT_HALT) on (SD0PID).
//
// A program with other USB classes beside the console (chipsharp_usb_class.h is in its build then) has their endpoints
// too, chipsharp_usb_class.c's pipes, each as the console's. On the STM32H743 they are endpoints 4 to 6, with a transmit
// FIFO of 16 words each after the console's (a whole packet of 64 bytes): 192 words in all. The STM32F411 has 3 endpoints
// beside endpoint 0 (RM0383 22.2), so one function alone fits, on what the console leaves: endpoint 2 IN, whose FIFO
// is laid out above, and endpoint 1 OUT. The receive FIFO's 64 words hold their packets too: the core NAKs a packet
// there is no room for (RM0383 22.17.6).
//
// Errata the design meets: the transmit FIFO is corrupted if its write sequence is interrupted by accesses to the
// endpoints' registers (ES0287 Rev 6 2.12.1, ES0392 Rev 16 2.25.2): this file runs only in the USB interrupt or with
// the runtime's interrupts masked, and every runtime interrupt has one priority, so nothing comes in between. DCFG's
// address and frame interval may read back wrong just after a write (ES0287 2.12.6): DCFG is kept in RAM (usb.dcfg) and
// written whole, never read. On the STM32H743 an empty IN packet may go out as another one (ES0392 2.25.7, every
// revision): with DWC2_ZLP_WORKAROUND, each is armed as the erratum's device-mode workaround says. The OTG and ID-change
// interrupts stay masked (ES0392 2.25.5, 2.25.6: a false CIDSCHG after reset, a hidden one behind CIDSCHGM).
//
// Every wait for the core is bounded (WAIT_LIMIT): a core that does not answer (one an emulator does not model, or a
// PHY without its clock) never stops the program.
//
// Left out, which the console does not need: suspend and resume (no interrupt for them is on; the device draws what it
// draws), remote wake-up, SOF, VBUS detection (the chip's file turns it off), DMA, isochronous endpoints, high speed.

typedef unsigned char u8;
typedef unsigned short u16;
typedef unsigned int u32;

// A register of the core, from the local copy of its address each function takes (a copy the core's own writes cannot
// change: the compiler need not read the address again after each of them)
#define REG(offset) (*(volatile u32 *)(core + (offset)))
#define CORE() u32 core = usb.core

// The core's registers, from its base (RM0383 22.16.6 Table 134, RM0433 57.14.68 Table 530)
#define GOTGINT 0x004u
#define GAHBCFG 0x008u
#define GUSBCFG 0x00cu
#define GRSTCTL 0x010u
#define GINTSTS 0x014u
#define GINTMSK 0x018u
#define GRXSTSP 0x020u
#define GRXFSIZ 0x024u
#define DIEPTXF0 0x028u // in host mode HNPTXFSIZ
#define DIEPTXF1 0x104u // DIEPTXFn at 0x104 + 4 * (n - 1) (RM0433 57.14.20)
#define DCFG 0x800u
#define DCTL 0x804u
#define DIEPMSK 0x810u
#define DOEPMSK 0x814u
#define DAINT 0x818u
#define DAINTMSK 0x81cu
#define DIEPCTL0 0x900u // endpoint n's IN registers 0x20 * n further: DIEPCTLn, DIEPINTn, DIEPTSIZn
#define DIEPINT0 0x908u
#define DIEPTSIZ0 0x910u
#define DOEPCTL0 0xb00u // and its OUT registers: DOEPCTLn, DOEPINTn, DOEPTSIZn
#define DOEPINT0 0xb08u
#define DOEPTSIZ0 0xb10u
#define PCGCCTL 0xe00u
#define FIFO0 0x1000u   // endpoint n's FIFO window 0x1000 * n further
#define IN_STEP 0x20u
#define FIFO_STEP 0x1000u

#define DIEPCTL(n) (DIEPCTL0 + IN_STEP * (n))
#define DIEPINT(n) (DIEPINT0 + IN_STEP * (n))
#define DIEPTSIZ(n) (DIEPTSIZ0 + IN_STEP * (n))
#define DOEPCTL(n) (DOEPCTL0 + IN_STEP * (n))
#define DOEPINT(n) (DOEPINT0 + IN_STEP * (n))
#define DOEPTSIZ(n) (DOEPTSIZ0 + IN_STEP * (n))
#define FIFO(n) (FIFO0 + FIFO_STEP * (n))
#define DIEPTXF(n) (DIEPTXF1 + 4u * ((n) - 1u))

// GAHBCFG, GUSBCFG, GRSTCTL (RM0383 22.16.2; RM0433 57.14.3-57.14.5)
#define GAHBCFG_GINT (1u << 0)        // the core's interrupt line on
#define GUSBCFG_PHYSEL (1u << 6)      // the full-speed serial transceiver (read-only 1 on the STM32F411)
#define GUSBCFG_FHMOD (1u << 29)      // host mode, whatever the ID pin says: never
#define GUSBCFG_FDMOD (1u << 30)      // device mode, whatever the ID pin says
#define GUSBCFG_TRDT_MASK (0xfu << 10)
#define GRSTCTL_CSRST (1u << 0)
#define GRSTCTL_RXFFLSH (1u << 4)
#define GRSTCTL_TXFFLSH (1u << 5)
#define GRSTCTL_TXFNUM_ALL (0x10u << 6) // TXFNUM 10000: every transmit FIFO
#define GRSTCTL_TXFNUM_SHIFT 6u
#define GRSTCTL_AHBIDL (1u << 31)

// GINTSTS and GINTMSK (RM0383 22.16.2; RM0433 57.14.6, 57.14.7)
#define GINT_RXFLVL (1u << 4)
#define GINT_USBRST (1u << 12)
#define GINT_ENUMDNE (1u << 13)
#define GINT_IEPINT (1u << 18)
#define GINT_OEPINT (1u << 19)

// GRXSTSP's fields (RM0383 22.16.2 "OTG_FS Receive status debug read/OTG status read and pop registers")
#define RXSTS_EPNUM 0xfu
#define RXSTS_BCNT_SHIFT 4u
#define RXSTS_BCNT 0x7ffu
#define RXSTS_PKTSTS_SHIFT 17u
#define RXSTS_PKTSTS 0xfu
#define PKTSTS_OUT_DATA 2u   // an OUT data packet: BCNT bytes follow
#define PKTSTS_SETUP_DATA 6u // a SETUP packet: 8 bytes follow

// DCFG, DCTL (RM0383 22.16.4; RM0433 57.14.40, 57.14.41)
#define DCFG_DSPD_FULL 3u     // DSPD 11: full speed, the internal PHY, 48 MHz
#define DCFG_NZLSOHSK (1u << 2) // a status OUT stage with data is STALLed (TinyUSB's dcd_init sets it)
#define DCFG_DAD_SHIFT 4u
#define DCFG_DAD (0x7fu << 4)
#define DCFG_FIELDS 0x1ff7u    // DSPD, NZLSOHSK, DAD and PFIVL: the rest reserved, "kept at reset value" (0x02200000)
#define DCTL_SDIS (1u << 1)
#define DCTL_CGINAK (1u << 8)

// DIEPMSK, DOEPMSK, DAINT (RM0383 22.16.4)
#define DIEPMSK_XFRCM (1u << 0)
#define DIEPMSK_TOM (1u << 3)
#define DOEPMSK_XFRCM (1u << 0)
#define DOEPMSK_STUPM (1u << 3)
#define DAINT_IN(n) (1u << (n))
#define DAINT_OUT(n) (1u << (16u + (n)))

// DIEPCTLn and DOEPCTLn (RM0383 22.16.4; RM0433 57.14.55, 57.14.61, 57.14.65)
#define EPCTL_MPSIZ0 3u         // endpoint 0's: 00 is 64 bytes
#define EPCTL_USBAEP (1u << 15)
#define EPCTL_EPTYP_BULK (2u << 18)
#define EPCTL_EPTYP_INTERRUPT (3u << 18)
#define EPCTL_STALL (1u << 21)
#define EPCTL_TXFNUM_SHIFT 22u
#define EPCTL_CNAK (1u << 26)
#define EPCTL_SNAK (1u << 27)
#define EPCTL_SD0PID (1u << 28)
#define EPCTL_EPDIS (1u << 30)
#define EPCTL_EPENA (1u << 31)

// DIEPINTn and DOEPINTn (write 1 to clear)
#define EPINT_XFRC (1u << 0)
#define EPINT_EPDISD (1u << 1)
#define DOEPINT_STUP (1u << 3)
#define DIEPINT_INEPNE (1u << 6)
#define DOEPINT_STPKTRX (1u << 15) // OTG_HS's "setup packet received" (RM0433 57.14.62); reserved, 0, on the STM32F411

// DIEPTSIZn and DOEPTSIZn: XFRSIZ from bit 0, PKTCNT from 19; DOEPTSIZ0's STUPCNT at 29
#define TSIZ_ONE_PACKET (1u << 19)
#define TSIZ_SETUPS (3u << 29) // STUPCNT 3: up to three back-to-back SETUP packets
#define SETUP_BYTES 24u        // XFRSIZ: three SETUP packets of 8 bytes, as TinyUSB and ST's HAL arm it

// The FIFO RAM, in words (above)
#define RX_FIFO_WORDS 64u
#define TX0_WORDS 16u
#define TX_WORDS 16u
#define SEND_FIFO_WORDS 32u
#define FIFO_WORDS (RX_FIFO_WORDS + TX0_WORDS + 2u * TX_WORDS + SEND_FIFO_WORDS)

// chipsharp_dwc2_usb_start's options (the chip's file gives them): the turnaround time (GUSBCFG's TRDT, in its place:
// the chip's manual's table for its AHB clock), and ES0392 2.25.7's empty IN packets
#define DWC2_TRDT(value) ((value) << 10)
#define DWC2_ZLP_WORKAROUND (1u << 0)

#define WAIT_LIMIT 1000u     // microseconds a wait for the core may take before it is given up
#define RESET_LIMIT 10000u   // the soft reset's
#define DEVICE_MODE_US 25000u // FDMOD "must wait at least 25 ms before the change takes effect" (RM0383 22.16.2 GUSBCFG)

#define ENDPOINT_ACM 0x81u
#define ENDPOINT_RECEIVE 0x02u
#define ENDPOINT_SEND 0x83u
#define ACM_PACKET 16u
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

// The chip's (stm32f411_usb.c, stm32h743_usb.c)
u32 chipsharp_usb_microseconds(void);

// Endpoint 0's stages
#define STAGE_IDLE 0
#define STAGE_DATA_IN 1
#define STAGE_DATA_OUT 2
#define STAGE_STATUS_IN 3
#define STAGE_STATUS_OUT 4

#if __has_include("chipsharp_usb_class.h")
// chipsharp_usb_class.c, whose pipes have endpoints of their own (below)
void chipsharp_usb_class_open(u32 on);
int chipsharp_usb_class_halt(u32 endpoint, u32 set);
int chipsharp_usb_class_halted(u32 endpoint);
void chipsharp_usb_class_sent(u32 pipe);
void chipsharp_usb_class_came(u32 pipe, const volatile u8 *from, u32 count);
static void pipes_reset(void);
static u8 *pipe_receive_buffer(u32 endpoint, u32 *count);
static void pipe_event(u32 endpoint, u32 in);
#define ENDPOINTS 8u
#else
#define ENDPOINTS 4u
#endif

// The loops below run as written, not unrolled: the driver's size matters more than its speed (a packet is 64 bytes)
#define NO_UNROLL _Pragma("clang loop unroll(disable)")

// The driver's state, together, so that the code reaches each field from one address
static struct
{
    u32 core;            // the core's registers: 0 until chipsharp_dwc2_usb_start
    u32 options;
    u32 dcfg;            // DCFG as last written (ES0287 2.12.6: never read back)
    u32 setup[2];        // the last SETUP packet the receive FIFO gave
    const u8 *ep0_from;
    u8 *ep0_to;
    u32 ep0_left;        // bytes of the data stage still to send or receive
    u32 ep0_room;        // bytes the request's buffer still takes (the host's beyond them are dropped)
    u32 ep0_received;
    u32 ep0_packet;      // the bytes of the OUT packet that came last
    u32 receive_count;   // the bytes of the OUT packet in receive_words
    u32 receive_words[PACKET / 4u];
    u32 send_words[PACKET / 4u];
    u8 started;
    u8 stage;
    u8 ep0_short;        // the data stage is shorter than wLength: it ends with a short packet (an empty one after 64)
    u8 ep0_last;         // the packet armed is the data stage's last
    u8 configured;
    u8 receive_armed, receive_halted;
    u8 send_busy, send_halted, send_empty_owed;
    u8 acm_halted;
} usb;

// ---- The core ------------------------------------------------------------------------------------------------------

// Waits until the register's bits are value, at most limit microseconds.
__attribute__((noinline)) static void wait_for(u32 offset, u32 bits, u32 value, u32 limit)
{
    CORE();
    u32 since = chipsharp_usb_microseconds();
    while ((REG(offset) & bits) != value && chipsharp_usb_microseconds() - since <= limit)
    {
    }
}

// A transmit FIFO emptied (TXFNUM: n, or 0x10, every one), or the receive FIFO (RXFFLSH), once the core has done it
// (eight clocks: RM0433 57.14.5, TXFFLSH and RXFFLSH).
__attribute__((noinline)) static void flush(u32 command)
{
    CORE();
    REG(GRSTCTL) = command;
    wait_for(GRSTCTL, GRSTCTL_TXFFLSH | GRSTCTL_RXFFLSH, 0, WAIT_LIMIT);
}

#define FLUSH_TX(fifo) ((fifo) << GRSTCTL_TXFNUM_SHIFT | GRSTCTL_TXFFLSH)

// count bytes into endpoint n's transmit FIFO, a word at a time, little-endian (the last word's spare bytes 0).
__attribute__((noinline)) static void push(u32 n, const u8 *from, u32 count)
{
    CORE();
    NO_UNROLL
    for (u32 i = 0; i < count; i += 4u)
    {
        u32 word = 0;
        for (u32 j = 0; j < 4u && i + j < count; j++)
        {
            word |= (u32)from[i + j] << (8u * j);
        }

        REG(FIFO(n)) = word;
    }
}

// count bytes out of the receive FIFO into to (at most room of them; the rest popped and dropped): what reading BCNT
// bytes as words takes (RM0383 22.17.6, "Packet read").
__attribute__((noinline)) static void pop(u8 *to, u32 count, u32 room)
{
    CORE();
    NO_UNROLL
    for (u32 i = 0; i < count; i += 4u)
    {
        u32 word = REG(FIFO(0));
        for (u32 j = 0; j < 4u && i + j < room; j++)
        {
            to[i + j] = (u8)(word >> (8u * j));
        }
    }
}

// IN endpoint n armed for count bytes (one packet), which are then pushed into its FIFO: DIEPTSIZn, EPENA and CNAK, the
// data. An empty packet on a core with ES0392 2.25.7 is armed as its device-mode workaround says: SNAK, 20 AHB cycles,
// EPENA, 15 AHB cycles, CNAK. Each read of the core's GUSBCFG takes at least one AHB cycle, whatever the CPU's clock,
// so 20 and 15 of them wait that long.
__attribute__((noinline)) static void in_send(u32 n, const u8 *from, u32 count)
{
    CORE();
    REG(DIEPTSIZ(n)) = TSIZ_ONE_PACKET | count;
    if (count == 0 && (usb.options & DWC2_ZLP_WORKAROUND) != 0)
    {
        REG(DIEPCTL(n)) |= EPCTL_SNAK;
        for (u32 i = 0; i < 35u; i++)
        {
            if (i == 20u)
            {
                REG(DIEPCTL(n)) |= EPCTL_EPENA;
            }

            (void)REG(GUSBCFG);
        }

        REG(DIEPCTL(n)) |= EPCTL_CNAK;
        return;
    }

    REG(DIEPCTL(n)) |= EPCTL_EPENA | EPCTL_CNAK;
    push(n, from, count);
}

// IN endpoint n stopped with what it had armed, and its FIFO emptied (RM0383 22.17.6, "IN endpoint disable": NAK, then
// INEPNE; EPDIS, then EPDISD; the FIFO flushed).
__attribute__((noinline)) static void in_disable(u32 n)
{
    CORE();
    if ((REG(DIEPCTL(n)) & EPCTL_EPENA) != 0)
    {
        REG(DIEPCTL(n)) |= EPCTL_SNAK;
        wait_for(DIEPINT(n), DIEPINT_INEPNE, DIEPINT_INEPNE, WAIT_LIMIT);
        REG(DIEPCTL(n)) |= EPCTL_EPDIS | EPCTL_SNAK;
        wait_for(DIEPINT(n), EPINT_EPDISD, EPINT_EPDISD, WAIT_LIMIT);
        REG(DIEPINT(n)) = DIEPINT_INEPNE | EPINT_EPDISD;
    }

    flush(FLUSH_TX(n));
}

// DCFG with its address field, written whole from the RAM copy.
static void set_address(u32 address)
{
    CORE();
    usb.dcfg = (usb.dcfg & ~DCFG_DAD) | ((address & 0x7fu) << DCFG_DAD_SHIFT);
    REG(DCFG) = usb.dcfg;
}

// ---- Endpoint 0 ----------------------------------------------------------------------------------------------------

// The next packet of the data stage to the host: up to 64 bytes; the last one is short (an empty one when the stage
// is a whole number of packets shorter than wLength: USB 2.0 5.5.3).
static void ep0_send(void)
{
    u32 count = usb.ep0_left > PACKET ? PACKET : usb.ep0_left;
    in_send(0, usb.ep0_from, count);
    usb.ep0_from += count;
    usb.ep0_left -= count;
    usb.ep0_last = count < PACKET || (usb.ep0_left == 0 && !usb.ep0_short);
    if (usb.ep0_left == 0 && count == PACKET)
    {
        usb.ep0_short = 0; // the empty packet next, which is the last
    }
}

// Endpoint 0's OUT side armed for a packet (of the data stage, or the empty one of the status stage), SETUPs still taken.
static void ep0_receive_next(void)
{
    CORE();
    REG(DOEPTSIZ(0)) = TSIZ_SETUPS | TSIZ_ONE_PACKET | PACKET;
    REG(DOEPCTL(0)) |= EPCTL_EPENA | EPCTL_CNAK;
}

// The status stage of a request with no data, or with data from the host: an empty IN packet.
static void ep0_status_in(void)
{
    usb.stage = STAGE_STATUS_IN;
    in_send(0, 0, 0);
}

// DOEPINT0's STUP: the SETUP stage is over, its packet the last the receive FIFO gave.
static void setup_received(void)
{
    CORE();
    const u8 *setup = (const u8 *)usb.setup;
    REG(DOEPTSIZ(0)) = TSIZ_SETUPS | TSIZ_ONE_PACKET | SETUP_BYTES; // the next SETUPs
    usb.stage = STAGE_IDLE;

    const u8 *data = 0;
    u8 *receive = 0;
    u32 length = 0;
    u32 asked = (u32)setup[6] | (u32)setup[7] << 8;
    switch (chipsharp_usb_setup(setup, &data, &length, &receive))
    {
    case USB_SEND:
        usb.ep0_from = data;
        usb.ep0_left = length < asked ? length : asked;
        usb.ep0_short = usb.ep0_left < asked;
        usb.stage = STAGE_DATA_IN;
        ep0_send();
        break;

    case USB_RECEIVE:
        usb.ep0_to = receive;
        usb.ep0_room = length; // at most length bytes are kept
        usb.ep0_received = 0;
        usb.ep0_left = asked;
        if (asked == 0)
        {
            chipsharp_usb_received(0);
            ep0_status_in();
            break;
        }

        usb.stage = STAGE_DATA_OUT;
        ep0_receive_next();
        break;

    case USB_STATUS:
        // SET_ADDRESS (a standard request to the device, 5): the address now, then the status stage (RM0383 22.17.5)
        if (setup[0] == 0x00u && setup[1] == 5u)
        {
            set_address(setup[2]);
        }

        ep0_status_in();
        break;

    default:
        // a request the device does not have: a STALL in both directions until the next SETUP, which clears it
        REG(DIEPCTL(0)) |= EPCTL_STALL;
        REG(DOEPCTL(0)) |= EPCTL_STALL;
        break;
    }
}

static void ep0_in_done(void)
{
    if (usb.stage == STAGE_DATA_IN)
    {
        if (usb.ep0_last)
        {
            usb.stage = STAGE_STATUS_OUT; // the host's empty OUT packet
            ep0_receive_next();
        }
        else
        {
            ep0_send();
        }
    }
    else if (usb.stage == STAGE_STATUS_IN)
    {
        usb.stage = STAGE_IDLE;
        chipsharp_usb_status_done();
    }
}

static void ep0_out_done(void)
{
    if (usb.stage == STAGE_DATA_OUT)
    {
        u32 count = usb.ep0_packet;
        usb.ep0_packet = 0;
        usb.ep0_left = count >= usb.ep0_left ? 0 : usb.ep0_left - count;
        if (usb.ep0_left == 0 || count < PACKET)
        {
            chipsharp_usb_received(usb.ep0_received);
            ep0_status_in();
        }
        else
        {
            ep0_receive_next();
        }
    }
    else if (usb.stage == STAGE_STATUS_OUT)
    {
        usb.stage = STAGE_IDLE;
    }
}

// ---- The function's endpoints --------------------------------------------------------------------------------------

// The OUT endpoint takes the PC's next packet only while a whole one fits in the receive buffer.
static void receive_arm(void)
{
    CORE();
    if (!usb.configured || usb.receive_armed || usb.receive_halted || !chipsharp_usb_rx_room())
    {
        return;
    }

    REG(DOEPTSIZ(2)) = TSIZ_ONE_PACKET | PACKET;
    REG(DOEPCTL(2)) |= EPCTL_EPENA | EPCTL_CNAK;
    usb.receive_armed = 1;
}

// The IN endpoint sends what the console holds, a packet at a time; after a full one that emptied it, an empty one.
static void send_next(void)
{
    if (!usb.configured || usb.send_busy || usb.send_halted)
    {
        return;
    }

    u32 count = chipsharp_usb_tx_take((volatile u8 *)usb.send_words, PACKET);
    if (count == 0 && !usb.send_empty_owed)
    {
        return;
    }

    usb.send_empty_owed = count == PACKET;
    in_send(3, (const u8 *)usb.send_words, count);
    usb.send_busy = 1;
}

// SET_CONFIGURATION: the function's endpoints on (1) or off (0), each afresh (RM0383 22.17.5, "Endpoint activation"):
// its size, type and FIFO, DATA0 (SD0PID), NAKing (SNAK) until armed; an IN packet still armed from before is dropped,
// its FIFO emptied. An OUT packet armed stays armed (its stop would need the global OUT NAK and the receive FIFO popped
// meanwhile, RM0383 22.17.6 "OUT endpoint disable"): it fits in the receive buffer, which took it.
void chipsharp_usb_configure(u32 on)
{
    CORE();
    u32 active = on ? EPCTL_USBAEP : 0;
    in_disable(1);
    in_disable(3);
    REG(DIEPCTL(1)) = active | EPCTL_EPTYP_INTERRUPT | ACM_PACKET | (1u << EPCTL_TXFNUM_SHIFT) | EPCTL_SD0PID | EPCTL_SNAK;
    REG(DIEPCTL(3)) = active | EPCTL_EPTYP_BULK | PACKET | (3u << EPCTL_TXFNUM_SHIFT) | EPCTL_SD0PID | EPCTL_SNAK;
    usb.receive_armed = (REG(DOEPCTL(2)) & EPCTL_EPENA) != 0;
    REG(DOEPCTL(2)) = active | EPCTL_EPTYP_BULK | PACKET | EPCTL_SD0PID | (usb.receive_armed ? EPCTL_CNAK : EPCTL_SNAK);
    REG(DAINTMSK) = DAINT_IN(0) | DAINT_OUT(0) | (on ? DAINT_IN(1) | DAINT_IN(3) | DAINT_OUT(2) : 0u);
    usb.configured = (u8)on;
    usb.receive_halted = 0;
    usb.send_busy = 0;
    usb.send_halted = 0;
    usb.send_empty_owed = 0;
    usb.acm_halted = 0;
    receive_arm();
#if __has_include("chipsharp_usb_class.h")
    chipsharp_usb_class_open(on);
#endif
}

// An endpoint's STALL on (DxEPCTLn's STALL), or off with its data toggle DATA0 again (SD0PID).
static void stall(u32 control, u32 set)
{
    CORE();
    REG(control) = set ? REG(control) | EPCTL_STALL : (REG(control) & ~EPCTL_STALL) | EPCTL_SD0PID;
}

// SET_FEATURE (set) and CLEAR_FEATURE of ENDPOINT_HALT on one of the function's endpoints: a STALL, or none and its data
// toggle DATA0 again (USB 2.0 9.4.5); 0 for an endpoint the function does not have. A STALLed IN endpoint drops the
// packet it had armed (RM0383 22.17.6, "Stalling non-isochronous IN endpoints": disabled with STALL, its FIFO flushed);
// an OUT one keeps its arming, STALL taking precedence over it ("Stalling a non-isochronous OUT endpoint").
int chipsharp_usb_halt(u32 endpoint, u32 set)
{
    if (!usb.configured)
    {
        return 0;
    }

    switch (endpoint)
    {
    case ENDPOINT_ACM:
        stall(DIEPCTL(1), set);
        usb.acm_halted = (u8)set;
        return 1;

    case ENDPOINT_RECEIVE:
        stall(DOEPCTL(2), set);
        usb.receive_halted = (u8)set;
        receive_arm();
        return 1;

    case ENDPOINT_SEND:
        if (set)
        {
            in_disable(3);
            usb.send_busy = 0;
        }

        stall(DIEPCTL(3), set);
        usb.send_halted = (u8)set;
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
    if (!usb.configured)
    {
        return -1;
    }

    switch (endpoint)
    {
    case ENDPOINT_ACM:
        return usb.acm_halted;
    case ENDPOINT_RECEIVE:
        return usb.receive_halted;
    case ENDPOINT_SEND:
        return usb.send_halted;
    default:
#if __has_include("chipsharp_usb_class.h")
        return chipsharp_usb_class_halted(endpoint);
#else
        return -1;
#endif
    }
}

// SET_ADDRESS, after its status stage: the address setup_received wrote before it, again.
void chipsharp_usb_set_address(u32 address)
{
    set_address(address);
}

// The console's: bytes wait to go; a packet (or an empty one) is in the IN endpoint; room in the receive buffer.
void chipsharp_usb_send_ready(void)
{
    send_next();
}

int chipsharp_usb_sending(void)
{
    return usb.send_busy;
}

void chipsharp_usb_receive_ready(void)
{
    receive_arm();
}

// ---- The other USB classes' endpoints --------------------------------------------------------------------------------
//
// chipsharp_usb_class.c's pipes, whose endpoints it says when to arm, send on and halt: what it asks of a controller.

#if __has_include("chipsharp_usb_class.h")
extern const u8 chipsharp_usb_class_endpoints[];

#define PIPES 3u
#define PIPE_IN(p) chipsharp_usb_class_endpoints[4u * (p)]
#define PIPE_OUT(p) chipsharp_usb_class_endpoints[4u * (p) + 1u]
#define PIPE_CONTROL(p, on) (((on) ? EPCTL_USBAEP : 0u) | (u32)chipsharp_usb_class_endpoints[4u * (p) + 2u] << 18 \
    | PIPE_PACKET(p) | EPCTL_SD0PID) // DxEPCTLn's EPTYP is USB 2.0 Table 9-13's transfer type
#define PIPE_PACKET(p) chipsharp_usb_class_endpoints[4u * (p) + 3u]

// The OUT packet of each pipe with an OUT endpoint (HID, pipe 0, has none) that came last, and its bytes
static u32 pipe_words[PIPES - 1u][PACKET / 4u];
static u32 pipe_counts[PIPES - 1u];

void chipsharp_usb_pipe_open(u32 p, u32 on)
{
    CORE();
    u32 in = PIPE_IN(p);
    u32 out = PIPE_OUT(p);
    if (in != 0)
    {
        in_disable(in);
        REG(DIEPCTL(in)) = PIPE_CONTROL(p, on) | in << EPCTL_TXFNUM_SHIFT | EPCTL_SNAK;
        REG(DAINTMSK) |= on ? DAINT_IN(in) : 0u; // chipsharp_usb_configure has just written the console's
    }

    if (out != 0)
    {
        REG(DOEPCTL(out)) = PIPE_CONTROL(p, on) | EPCTL_SNAK; // armed still, when it was: as the console's
        REG(DAINTMSK) |= on ? DAINT_OUT(out) : 0u;
    }
}

volatile u8 *chipsharp_usb_pipe_buffer(u32 p)
{
    (void)p;
    return (volatile u8 *)usb.send_words; // pushed into the FIFO before anything else is sent
}

void chipsharp_usb_pipe_send(u32 p, u32 count)
{
    in_send(PIPE_IN(p), (const u8 *)usb.send_words, count);
}

void chipsharp_usb_pipe_receive(u32 p)
{
    CORE();
    u32 out = PIPE_OUT(p);
    if ((REG(DOEPCTL(out)) & EPCTL_EPENA) == 0) // its size is not to be written once it is armed (RM0383 22.16.4)
    {
        REG(DOEPTSIZ(out)) = TSIZ_ONE_PACKET | PIPE_PACKET(p);
    }

    REG(DOEPCTL(out)) |= EPCTL_EPENA | EPCTL_CNAK;
}

void chipsharp_usb_pipe_stall(u32 p, u32 in, u32 on)
{
    if (in)
    {
        in_disable(PIPE_IN(p));
    }

    stall(in ? DIEPCTL(PIPE_IN(p)) : DOEPCTL(PIPE_OUT(p)), on);
}

// A bus reset: the pipes' endpoints as the console's in bus_reset, and a transmit FIFO for those past the console's.
static void pipes_reset(void)
{
    CORE();
    NO_UNROLL
    for (u32 p = 0; p < PIPES; p++)
    {
        u32 in = PIPE_IN(p);
        if (PIPE_OUT(p) != 0)
        {
            REG(DOEPCTL(PIPE_OUT(p))) |= EPCTL_SNAK;
        }

        if (in != 0 && (REG(DIEPCTL(in)) & EPCTL_EPENA) != 0)
        {
            REG(DIEPCTL(in)) |= EPCTL_SNAK | EPCTL_EPDIS;
        }

        if (in > 3u)
        {
            REG(DIEPTXF(in)) = TX_WORDS << 16 | (FIFO_WORDS + TX_WORDS * p);
        }
    }
}

// Where a packet of count bytes on OUT endpoint goes, and how many of them are kept; none for an endpoint no pipe has.
static u8 *pipe_receive_buffer(u32 endpoint, u32 *count)
{
    for (u32 p = 1; p < PIPES; p++)
    {
        if (endpoint != 0 && endpoint == PIPE_OUT(p))
        {
            *count = *count > PIPE_PACKET(p) ? PIPE_PACKET(p) : *count;
            pipe_counts[p - 1u] = *count;
            return (u8 *)pipe_words[p - 1u];
        }
    }

    *count = 0;
    return 0;
}

// An XFRC of an endpoint that is none of the console's: a pipe's IN packet taken, or its OUT packet come.
static void pipe_event(u32 endpoint, u32 in)
{
    for (u32 p = 0; p < PIPES; p++)
    {
        if (in && endpoint == PIPE_IN(p))
        {
            chipsharp_usb_class_sent(p);
        }
        else if (!in && p != 0 && endpoint == PIPE_OUT(p))
        {
            u32 count = pipe_counts[p - 1u];
            pipe_counts[p - 1u] = 0;
            chipsharp_usb_class_came(p, (const volatile u8 *)pipe_words[p - 1u], count);
        }
    }
}
#endif

// ---- The bus -------------------------------------------------------------------------------------------------------

// USBRST, the start of a bus reset (RM0383 22.17.5, "Endpoint initialization on USB reset"; TinyUSB's handle_bus_reset):
// every OUT endpoint NAKing, an IN endpoint still armed disabled; endpoint 0's interrupts; the FIFO RAM laid out and
// emptied; address 0; endpoint 0 taking SETUPs. The core itself deactivates every endpoint but 0 (USBAEP).
static void bus_reset(void)
{
    CORE();
    NO_UNROLL
    for (u32 n = 0; n < 4u; n++)
    {
        REG(DOEPCTL(n)) |= EPCTL_SNAK;
        if ((REG(DIEPCTL(n)) & EPCTL_EPENA) != 0)
        {
            REG(DIEPCTL(n)) |= EPCTL_SNAK | EPCTL_EPDIS;
        }
    }

    REG(DAINTMSK) = DAINT_IN(0) | DAINT_OUT(0);
    REG(DOEPMSK) = DOEPMSK_STUPM | DOEPMSK_XFRCM;
    REG(DIEPMSK) = DIEPMSK_XFRCM | DIEPMSK_TOM;
    REG(GRXFSIZ) = RX_FIFO_WORDS;
    REG(DIEPTXF0) = TX0_WORDS << 16 | RX_FIFO_WORDS;
    REG(DIEPTXF(1)) = TX_WORDS << 16 | (RX_FIFO_WORDS + TX0_WORDS);
    REG(DIEPTXF(2)) = TX_WORDS << 16 | (RX_FIFO_WORDS + TX0_WORDS + TX_WORDS);
    REG(DIEPTXF(3)) = SEND_FIFO_WORDS << 16 | (RX_FIFO_WORDS + TX0_WORDS + 2u * TX_WORDS);
#if __has_include("chipsharp_usb_class.h")
    pipes_reset();
#endif
    flush(GRSTCTL_TXFNUM_ALL | GRSTCTL_TXFFLSH);
    flush(GRSTCTL_RXFFLSH);
    set_address(0);
    REG(DOEPTSIZ(0)) = TSIZ_SETUPS | TSIZ_ONE_PACKET | SETUP_BYTES;

    usb.configured = 0;
    usb.receive_armed = 0;
    usb.receive_halted = 0;
    usb.receive_count = 0;
    usb.send_busy = 0;
    usb.send_halted = 0;
    usb.send_empty_owed = 0;
    usb.acm_halted = 0;
    usb.stage = STAGE_IDLE;
    usb.ep0_packet = 0;
    chipsharp_usb_bus_reset();
}

// One entry of the receive FIFO (RM0383 22.17.6, "Packet read"): a SETUP packet's 8 bytes kept for its STUP; an OUT
// packet's bytes to the request's buffer (endpoint 0's data stage) or to the bulk OUT endpoint's, which its XFRC hands
// to the console; any other entry (SETUP done, OUT done, global OUT NAK) has no bytes, and its endpoint's interrupt is
// what counts (Renode's model of the core may not give those entries).
static void receive_fifo(void)
{
    CORE();
    u32 status = REG(GRXSTSP);
    u32 endpoint = status & RXSTS_EPNUM;
    u32 count = (status >> RXSTS_BCNT_SHIFT) & RXSTS_BCNT;
    u32 kind = (status >> RXSTS_PKTSTS_SHIFT) & RXSTS_PKTSTS;
    if (kind == PKTSTS_SETUP_DATA)
    {
        usb.setup[0] = REG(FIFO(0));
        usb.setup[1] = REG(FIFO(0));
    }
    else if (kind == PKTSTS_OUT_DATA)
    {
        if (endpoint == 0 && usb.stage == STAGE_DATA_OUT)
        {
            u32 kept = count < usb.ep0_room ? count : usb.ep0_room;
            pop(usb.ep0_to, count, kept);
            usb.ep0_to += kept;
            usb.ep0_room -= kept;
            usb.ep0_received += kept;
            usb.ep0_packet = count;
        }
        else if (endpoint == 2)
        {
            usb.receive_count = count > PACKET ? PACKET : count;
            pop((u8 *)usb.receive_words, count, usb.receive_count);
        }
        else
        {
#if __has_include("chipsharp_usb_class.h")
            u32 kept = count;
            u8 *to = pipe_receive_buffer(endpoint, &kept);
            pop(to, count, kept);
#else
            pop(0, count, 0);
#endif
        }
    }
}

// The core's interrupt, and the console's polling (with the runtime's interrupts masked): a bus reset, its end, the
// receive FIFO's entries, then each OUT and IN endpoint's events (DAINT's bits: an endpoint's clears when its DOEPINTn
// or DIEPINTn is cleared).
void chipsharp_dwc2_usb_interrupt(void)
{
    if (!usb.started)
    {
        return;
    }

    CORE();
    u32 status = REG(GINTSTS) & REG(GINTMSK);
    if ((status & GINT_USBRST) != 0)
    {
        REG(GINTSTS) = GINT_USBRST; // write 1 to clear
        bus_reset();
    }

    // ENUMDNE, the end of the bus reset (RM0383 22.17.5, "Endpoint initialization on enumeration completion"):
    // endpoint 0's packets of 64 bytes (DIEPCTL0's MPSIZ 00: a full-speed device's), the global IN NAK cleared, as ST's
    // HAL does
    if ((status & GINT_ENUMDNE) != 0)
    {
        REG(GINTSTS) = GINT_ENUMDNE;
        REG(DIEPCTL(0)) &= ~EPCTL_MPSIZ0;
        REG(DCTL) |= DCTL_CGINAK;
    }

    // at most a FIFO's worth of entries a call: the interrupt comes again for more. Popping "SETUP done" or "OUT done"
    // is what raises the endpoint's STUP or XFRC, so the endpoints' flags are read after
    for (u32 entries = 0; entries < RX_FIFO_WORDS && (REG(GINTSTS) & GINT_RXFLVL) != 0; entries++)
    {
        receive_fifo();
    }

    u32 daint = REG(DAINT) & REG(DAINTMSK);
    NO_UNROLL
    for (u32 n = 0; n < ENDPOINTS; n++)
    {
        if ((daint & DAINT_OUT(n)) != 0)
        {
            u32 events = REG(DOEPINT(n));
            REG(DOEPINT(n)) = events;
            if (n == 0 && (events & DOEPINT_STUP) != 0)
            {
                setup_received(); // a new request: whatever endpoint 0 was doing is over (TinyUSB's handle_epout_slave)
            }
            else if ((events & EPINT_XFRC) != 0 && (events & DOEPINT_STPKTRX) == 0)
            {
                // (an XFRC with STPKTRX is a SETUP packet's, which a core of version 3 may raise as the packet is popped,
                // before its STUP: TinyUSB's handle_epout_slave skips it the same way)
                if (n == 0)
                {
                    ep0_out_done();
                }
                else if (n == 2)
                {
                    // the bulk OUT endpoint's packet to the console
                    chipsharp_usb_rx_put((const volatile u8 *)usb.receive_words, usb.receive_count);
                    usb.receive_count = 0;
                    usb.receive_armed = 0;
                    receive_arm();
                }
#if __has_include("chipsharp_usb_class.h")
                else
                {
                    pipe_event(n, 0);
                }
#endif
            }
        }

        if ((daint & DAINT_IN(n)) != 0)
        {
            u32 events = REG(DIEPINT(n));
            REG(DIEPINT(n)) = events;
            if ((events & EPINT_XFRC) != 0)
            {
                if (n == 0)
                {
                    ep0_in_done();
                }
                else if (n == 3)
                {
                    usb.send_busy = 0; // the bulk IN endpoint's packet taken
                    send_next();
                }
#if __has_include("chipsharp_usb_class.h")
                else
                {
                    pipe_event(n, 1);
                }
#endif
            }
        }
    }
}

void chipsharp_usb_poll(void)
{
    chipsharp_dwc2_usb_interrupt();
}

// ---- Start-up ------------------------------------------------------------------------------------------------------

// The core through its soft reset, its clock running and its pins set (the chip's file), the full-speed PHY selected
// first (TinyUSB's phy_fs_init: "Reset core after selecting PHY"; ST's USB_CoreInit): the AHB master idle, then CSRST
// until the core clears it (RM0433 57.14.5). Each wait bounded: Renode's model reads AHBIDL 1 and takes no notice of
// CSRST.
void chipsharp_dwc2_usb_reset(u32 base)
{
    usb.core = base;
    CORE();
    REG(GUSBCFG) |= GUSBCFG_PHYSEL;
    wait_for(GRSTCTL, GRSTCTL_AHBIDL, GRSTCTL_AHBIDL, RESET_LIMIT);
    REG(GRSTCTL) = GRSTCTL_CSRST;
    wait_for(GRSTCTL, GRSTCTL_CSRST, 0, RESET_LIMIT);
    wait_for(GRSTCTL, GRSTCTL_AHBIDL, GRSTCTL_AHBIDL, RESET_LIMIT);
}

// The core as a device, after chipsharp_dwc2_usb_reset and the chip's PHY and VBUS settings (RM0383 22.17.1 "Core
// initialization", 22.17.3 "Device initialization"; TinyUSB's dcd_init): device mode, not host mode, the PHY, the
// turnaround time (options' TRDT); its clocks not gated (PCGCCTL 0); full speed, a status OUT with data STALLed, address
// 0 (DCFG); disconnected meanwhile (DCTL's SDIS); every interrupt flag cleared, those of a bus reset, its end, the
// receive FIFO and the endpoints unmasked, the core's interrupt line on (GAHBCFG). Then the 25 ms FDMOD asks for before
// the PC is let in. fifo_bytes is the chip's FIFO RAM: a core with less than the layout above is not started (then
// nothing of USB happens, and the program runs on).
void chipsharp_dwc2_usb_start(u32 base, u32 fifo_bytes, u32 options)
{
    usb.core = base;
    usb.options = options;
    if (fifo_bytes < 4u * FIFO_WORDS)
    {
        return;
    }

    CORE();
    REG(GUSBCFG) = (REG(GUSBCFG) & ~(GUSBCFG_FHMOD | GUSBCFG_TRDT_MASK)) | GUSBCFG_FDMOD | GUSBCFG_PHYSEL
        | (options & GUSBCFG_TRDT_MASK);
    u32 since = chipsharp_usb_microseconds();
    REG(PCGCCTL) = 0;
    usb.dcfg = (REG(DCFG) & ~DCFG_FIELDS) | DCFG_DSPD_FULL | DCFG_NZLSOHSK; // its reserved bits as the reset left them
    REG(DCFG) = usb.dcfg;
    REG(DCTL) = DCTL_SDIS;
    REG(GINTMSK) = 0;
    REG(GINTSTS) = 0xffffffffu; // write 1 to clear, each
    REG(GOTGINT) = 0xffffffffu;
    REG(GINTMSK) = GINT_USBRST | GINT_ENUMDNE | GINT_RXFLVL | GINT_IEPINT | GINT_OEPINT;
    REG(GAHBCFG) = GAHBCFG_GINT;
    usb.stage = STAGE_IDLE;
    usb.started = 1;
    while (chipsharp_usb_microseconds() - since < DEVICE_MODE_US)
    {
    }
}

// The internal pull-up on D+ (the PC sees a full-speed device: DCTL's SDIS cleared), or off (it sees the device go).
void chipsharp_dwc2_usb_connect(void)
{
    CORE();
    if (usb.started)
    {
        REG(DCTL) = 0;
    }
}

void chipsharp_dwc2_usb_disconnect(void)
{
    CORE();
    if (usb.started)
    {
        REG(DCTL) = DCTL_SDIS;
    }
}

int chipsharp_dwc2_usb_started(void)
{
    return usb.started;
}
