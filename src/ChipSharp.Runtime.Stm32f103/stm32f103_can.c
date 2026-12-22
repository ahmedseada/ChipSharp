// ChipSharp runtime for the STM32F103C8: ChipSharp.Hardware.Can on the chip's bxCAN (CAN1), bus 0, CAN 2.0B. A build adds
// it, with chipsharp_can.h, to a program that calls Can only (src/ChipSharp.Abstractions/CanRuntime.cs; Stm32f103Runtime's
// Can). The facts are ST's RM0008 Rev 21, chapter 24 "Controller area network (bxCAN)", and DS5319 Rev 20, named where
// each is used.
//
//   ChipSharp_Runtime_CanOpen          Can.Open: bxCAN reset, out of sleep, set up in initialization mode (bit timing,
//                                      mode, filters), its pins (AFIO's remap), its FIFO 0 interrupt on, then normal mode
//   ChipSharp_Runtime_CanSend          Can.Send: a frame into an empty transmit mailbox (polled, with a time limit)
//   ChipSharp_Runtime_CanReceive, ...  Can.Receive and Available: the bus's buffer (chipsharp_can.h), which the interrupt
//                                      fills; Filter, AcceptAll: the filter banks
//   ChipSharp_Runtime_CanState, ...    Can.State, TransmitErrors, ReceiveErrors (ESR), Lost
//   ChipSharp_Runtime_CanRecover       Can.Recover: initialization mode in and out, which starts the bus-off recovery
//   ChipSharp_Runtime_CanClose         Can.Close: bxCAN reset and its clock off, the pins inputs
//
// The pins (RM0008 9.3.10, Table 26; AFIO_MAPR's CAN_REMAP, 9.4.2; DS5319 Table 5): CAN_RX on PA11 and CAN_TX on PA12
// (remap 00), or CAN_RX on PB8 and CAN_TX on PB9 (remap 10); the third pair, PD0 and PD1, is the board's crystal. TX is an
// alternate-function push-pull output at 50 MHz, RX an input with its pull-up (so a bus with no transceiver reads
// recessive). AFIO_MAPR's SWJ_CFG is write-only (9.4.2): the register is written whole, SWJ_CFG as the start-up set it
// (stm32f103_runtime.c), CAN_REMAP with it, nothing else of it remapped. The Blue Pill's USB port is on PA11 and PA12 too:
// on the board "bluepill" they are the program's (its USB is not used); on "bluepill-usb" chipsharp check refuses Can
// ("can.usbConsole": bxCAN and USB share their 512 bytes of SRAM and cannot run together, RM0008 24.1).
//
// The clock: bxCAN is on APB1, PCLK1, 36 MHz (stm32f103_chip.h); a time quantum is BRP + 1 of its cycles (1 to 1024), a bit
// 1 + (TS1 + 1) + (TS2 + 1) quanta, TS1 + 1 up to 16, TS2 + 1 up to 8, the jump width SJW + 1 up to 4 (BTR, 24.9.2;
// 24.7.7 "Bit timing"): chipsharp_can.h finds them, all nine standard bitrates exactly.
//
// The set-up (24.4.1, 24.7.1): bxCAN leaves reset asleep (MSR's SLAK); MCR's SLEEP cleared and INRQ set, then MSR's INAK
// waited for (with a time limit: a bxCAN without its clock never answers). In initialization mode: BTR (the timing, and
// for loopback LBKM and SILM, "silent loopback", 24.5.4: the frames stay inside the chip and CAN_TX stays recessive; for
// listen only SILM, silent mode, 24.5.2), MCR's TXFP (the mailboxes sent in the order they were filled, as the other
// controllers' one buffer or FIFO), ABOM 0 (bus-off is left by software: Can.Recover), NART 0 (a frame is sent again until
// it goes), RFLM 0. Then INRQ cleared: bxCAN joins the bus once it has seen 11 recessive bits (not waited for).
//
// The filters (24.7.4; FMR, FM1R, FS1R, FFA1R, FA1R and the banks' FiR1 and FiR2, 24.9.5): the F103 has 14 banks, the
// bus's 8 filters are banks 0-7, each one 32-bit identifier and mask (FS1R 1, FM1R 0), to FIFO 0 (FFA1R 0). A bank's
// layout is RI0R's (Figure 230): a standard id at bits 31-21, an extended id at bits 31-3, IDE bit 2, RTR bit 1; the mask
// has the id's bits and IDE, so a filter takes its own kind alone, as chipsharp_can.h's do. With no filter, bank 0 takes
// every frame (its mask 0). They are changed in filter initialization mode (FMR's FINIT), which the rest of bxCAN goes on
// running through (24.7.4: "reception is deactivated" for that time).
//
// Receiving: FIFO 0's interrupt, USB_LP_CAN_RX0 (20, IER's FMPIE0: a message pending, 24.8), takes each message out of
// the FIFO's mailbox (RI0R, RDT0R, RDL0R, RDH0R, then RF0R's RFOM0), into the bus's buffer; RF0R's FOVR0 (a message lost
// to a full FIFO) counts one lost.
//
// Sending (24.7.1, "Transmission handling"): the frame into the empty mailbox TSR's CODE names (TIxR without TXRQ, TDTxR's
// DLC, TDLxR and TDHxR, the first byte lowest), then TIxR's TXRQ. Three mailboxes: Send waits while none is empty (TSR's
// TME0-2) or bxCAN is bus-off (ESR's BOFF), with chipsharp_can.h's time limit. Recover and Close abort what waits (TSR's
// ABRQ0-2).

#include "stm32f103_chip.h"

#define CAN_CHIP_NAME "STM32F103C8"
#define CAN_BUSES_TEXT "one CAN bus, bus 0 (bxCAN: TX 12 and RX 11, PA12 and PA11, or TX 25 and RX 24, PB9 and PB8)"
#define CAN_BITRATES_TEXT "10000, 20000, 50000, 100000, 125000, 250000, 500000, 800000 and 1000000"
#include "chipsharp_can.h"

#define BUSES 1

// MCR (24.9.2)
#define MCR_INRQ 0x1u
#define MCR_SLEEP 0x2u
#define MCR_TXFP 0x4u

// MSR
#define MSR_INAK 0x1u
#define MSR_SLAK 0x2u

// TSR: the mailboxes' ABRQ, TME and CODE
#define TSR_ABRQ_ALL ((1u << 7) | (1u << 15) | (1u << 23))
#define TSR_TME_ALL (7u << 26)
#define TSR_CODE_POS 24u

// RF0R
#define RF0R_FMP 0x3u
#define RF0R_FULL 0x8u
#define RF0R_FOVR 0x10u
#define RF0R_RFOM 0x20u

// IER: FIFO 0's message pending
#define IER_FMPIE0 0x2u

// ESR: the error counters, BOFF
#define ESR_BOFF 0x4u
#define ESR_TEC_POS 16u
#define ESR_REC_POS 24u

// BTR: the segments and jump width (each one less), the prescaler (one less), loopback, silent
#define BTR_LBKM (1u << 30)
#define BTR_SILM (1u << 31)

// TIxR and RIxR (and a filter bank): the standard id's place, the extended id's, IDE, RTR, TXRQ
#define ID_STANDARD_POS 21u
#define ID_EXTENDED_POS 3u
#define ID_IDE 0x4u
#define ID_RTR 0x2u
#define ID_TXRQ 0x1u

// FMR's FINIT
#define FMR_FINIT 0x1u

// A transmit mailbox's four registers, 16 bytes apart from mailbox 0's (24.9.3)
#define MAILBOX(n, reg) (*(volatile u32 *)(CAN_CAN_##reg##0R_ADDRESS + 0x10u * (u32)(n)))

// A filter bank's two registers: bank i's FiR1 at 0x40006640 + 8i (24.9.5)
#define BANK(i, r) (*(volatile u32 *)(CAN_F0R1_ADDRESS + 8u * (u32)(i) + 4u * ((u32)(r) - 1u)))

// The pairs: TX, RX, and AFIO_MAPR's CAN_REMAP for them
#define PA12 STM32F103C8_PIN_PA12
#define PA11 STM32F103C8_PIN_PA11
#define PB9 STM32F103C8_PIN_PB9
#define PB8 STM32F103C8_PIN_PB8
#define REMAP_PA 0u
#define REMAP_PB 2u

// How long bxCAN may take to answer an initialization request, in microseconds
#define INIT_WAIT_US 10000u

static struct chipsharp_can_bus bus0;
static signed char tx_pin;
static signed char rx_pin;

static const struct chipsharp_can_limits limits = { 1u, 1024u, 1u, 16u, 8u, 4u };

// ---- Mistakes in the program -------------------------------------------------------------------------------------

static struct chipsharp_can_bus *open_bus(chipsharp_i32 bus)
{
    chipsharp_can_check_bus(bus, BUSES);
    chipsharp_can_check_open(&bus0, bus);
    return &bus0;
}

// The remap of the pair tx and rx (in loopback, of tx alone: RX is not used); a pair the chip does not have stops the
// program.
static u32 remap_of(chipsharp_i32 tx, chipsharp_i32 rx, int loopback)
{
    if (tx == PA12 && (loopback || rx == PA11))
    {
        return REMAP_PA;
    }

    if (tx == PB9 && (loopback || rx == PB8))
    {
        return REMAP_PB;
    }

    chipsharp_hardware_failure(tx != PA12 && tx != PB9
        ? "System.ArgumentException: Pin {0} cannot be CAN bus 0's TX: it is 12 (PA12) or 25 (PB9). (Parameter 'tx')"
        : "System.ArgumentException: Pins {0} and {1} are not a pair of CAN bus 0's: TX 12 (PA12) goes with RX 11 (PA11), "
            "TX 25 (PB9) with RX 24 (PB8), as AFIO's remap moves both. (Parameter 'rx')",
        tx, rx, 0, 0);
}

// ---- bxCAN -------------------------------------------------------------------------------------------------------

// Initialization mode in (on) or out, out of sleep; entering waits for INAK, with a time limit.
static void initialization(int on)
{
    if (!on)
    {
        CAN_CAN_MCR &= ~MCR_INRQ;
        return;
    }

    CAN_CAN_MCR = (CAN_CAN_MCR & ~MCR_SLEEP) | MCR_INRQ;
    u64 from = armv7m_microseconds();
    while ((CAN_CAN_MSR & MSR_INAK) == 0 || (CAN_CAN_MSR & MSR_SLAK) != 0)
    {
        if (armv7m_microseconds() - from > INIT_WAIT_US)
        {
            chipsharp_hardware_failure("System.InvalidOperationException: CAN bus {0}'s bxCAN did not enter its "
                "initialization mode.", 0, 0, 0, 0);
        }
    }
}

// The filter banks from the bus's filters: bank i for filter i, or bank 0 taking every frame when there is none.
static void set_banks(void)
{
    CAN_CAN_FMR |= FMR_FINIT;
    CAN_CAN_FA1R = 0;
    CAN_CAN_FM1R = 0;          // mask mode
    CAN_CAN_FS1R = 0x3fffu;    // 32 bits, the 14 banks
    CAN_CAN_FFA1R = 0;         // FIFO 0
    u32 active = 0;
    if (bus0.filtered == 0)
    {
        BANK(0, 1) = 0;
        BANK(0, 2) = 0;
        active = 1u;
    }
    else
    {
        for (u32 i = 0; i < CAN_FILTERS; i++)
        {
            const struct chipsharp_can_filter *filter = &bus0.filters[i];
            if (filter->kind == CAN_KIND_NONE)
            {
                continue;
            }

            u32 pos = filter->kind == CAN_KIND_EXTENDED ? ID_EXTENDED_POS : ID_STANDARD_POS;
            u32 ide = filter->kind == CAN_KIND_EXTENDED ? ID_IDE : 0u;
            BANK(i, 1) = (filter->id << pos) | ide;
            BANK(i, 2) = (filter->mask << pos) | ID_IDE;
            active |= 1u << i;
        }
    }

    CAN_CAN_FA1R = active;
    CAN_CAN_FMR &= ~FMR_FINIT;
}

// AFIO_MAPR written whole: SWJ_CFG as the start-up writes it, and CAN_REMAP
static void remap(u32 value)
{
    AFIO_MAPR = AFIO_MAPR_SWJ_CFG(STM32F103_SWJ_SWD_ONLY) | AFIO_MAPR_CAN_REMAP(value);
}

// FIFO 0's interrupt: every message it holds, into the bus's buffer when the filters let it through.
void chipsharp_isr_irq20(void)
{
    while ((CAN_CAN_RF0R & RF0R_FMP) != 0)
    {
        u32 identifier = CAN_CAN_RI0R;
        u32 length = CAN_CAN_RDT0R & 0xfu;
        u32 low = CAN_CAN_RDL0R;
        u32 high = CAN_CAN_RDH0R;
        CAN_CAN_RF0R = RF0R_RFOM;
        u32 frame = (identifier & ID_IDE)
            ? ((identifier >> ID_EXTENDED_POS) & CAN_MAX_EXTENDED) | CAN_EXTENDED
            : (identifier >> ID_STANDARD_POS) & CAN_MAX_STANDARD;
        if (identifier & ID_RTR)
        {
            frame |= CAN_REMOTE;
        }

        unsigned char data[CAN_MAX_LENGTH];
        for (u32 i = 0; i < 4u; i++)
        {
            data[i] = (unsigned char)(low >> (8u * i));
            data[4u + i] = (unsigned char)(high >> (8u * i));
        }

        if (bus0.open && chipsharp_can_accepts(&bus0, frame))
        {
            chipsharp_can_put(&bus0, frame, length > CAN_MAX_LENGTH ? CAN_MAX_LENGTH : length, data);
        }
    }

    if (CAN_CAN_RF0R & RF0R_FOVR)
    {
        bus0.lost++;
        CAN_CAN_RF0R = RF0R_FOVR | RF0R_FULL;
    }
}

// ---- Open and Close ----------------------------------------------------------------------------------------------

// bxCAN reset and its clock off, the pins inputs, the remap back to none. The runtime's interrupts are masked.
static void stop(void)
{
    if (!bus0.open)
    {
        return;
    }

    armv7m_disable_irq(STM32F103C8_IRQ_CAN1_RX0);
    CAN_CAN_IER = 0;
    CAN_CAN_TSR = TSR_ABRQ_ALL;
    RCC_APB1RSTR |= RCC_APB1RSTR_CANRST_MASK;
    RCC_APB1RSTR &= ~RCC_APB1RSTR_CANRST_MASK;
    RCC_APB1ENR &= ~RCC_APB1ENR_CANEN_MASK;
    ChipSharp_Runtime_PinInput(tx_pin);
    if (bus0.mode != CAN_MODE_LOOPBACK)
    {
        ChipSharp_Runtime_PinInput(rx_pin);
    }

    remap(REMAP_PA);
    bus0.open = 0;
    bus0.head = 0;
    bus0.tail = 0;
}

void ChipSharp_Runtime_CanOpen(chipsharp_i32 bus, chipsharp_i32 tx, chipsharp_i32 rx, chipsharp_i32 bitrate, chipsharp_i32 mode)
{
    chipsharp_can_check_bus(bus, BUSES);
    chipsharp_can_check_mode(mode);
    u32 pins = remap_of(tx, rx, mode == CAN_MODE_LOOPBACK);
    struct chipsharp_can_timing timing;
    if (!chipsharp_can_timing(STM32_PCLK1_HZ, bitrate, &limits, &timing))
    {
        chipsharp_can_bad_bitrate(bitrate);
    }

    u32 mask = armv7m_mask();
    stop();
    chipsharp_can_start(&bus0, (unsigned int)mode, (unsigned int)bitrate);
    RCC_APB1ENR |= RCC_APB1ENR_CANEN_MASK;
    RCC_APB1RSTR |= RCC_APB1RSTR_CANRST_MASK;
    RCC_APB1RSTR &= ~RCC_APB1RSTR_CANRST_MASK;
    initialization(1);
    CAN_CAN_MCR = (CAN_CAN_MCR & ~(CAN_CAN_MCR_TTCM_MASK | CAN_CAN_MCR_ABOM_MASK | CAN_CAN_MCR_AWUM_MASK
        | CAN_CAN_MCR_NART_MASK | CAN_CAN_MCR_RFLM_MASK)) | MCR_TXFP;
    CAN_CAN_BTR = ((timing.sjw - 1u) << 24) | ((timing.seg2 - 1u) << 20) | ((timing.seg1 - 1u) << 16)
        | (timing.prescaler - 1u)
        | (mode == CAN_MODE_LOOPBACK ? BTR_LBKM | BTR_SILM : mode == CAN_MODE_LISTEN_ONLY ? BTR_SILM : 0u);
    set_banks();

    // the pins: TX the controller's push-pull output (recessive, high, while bxCAN is in initialization mode), RX an input
    // pulled up
    remap(pins);
    stm32_configure(tx, STM32_CFG_ALTERNATE_FAST);
    if (mode != CAN_MODE_LOOPBACK)
    {
        STM32_BSRR(rx) = STM32_MASK(rx);
        stm32_configure(rx, STM32_CFG_PULL);
    }

    tx_pin = (signed char)tx;
    rx_pin = (signed char)rx;
    CAN_CAN_RF0R = RF0R_FOVR | RF0R_FULL;
    CAN_CAN_IER = IER_FMPIE0;
    bus0.open = 1;
    armv7m_enable_irq(STM32F103C8_IRQ_CAN1_RX0);
    initialization(0);
    armv7m_unmask(mask);
}

void ChipSharp_Runtime_CanClose(chipsharp_i32 bus)
{
    chipsharp_can_check_bus(bus, BUSES);
    u32 mask = armv7m_mask();
    stop();
    armv7m_unmask(mask);
}

// ---- Sending and receiving ---------------------------------------------------------------------------------------

chipsharp_i32 ChipSharp_Runtime_CanSend(chipsharp_i32 bus, chipsharp_i32 id, chipsharp_i32 flags, const chipsharp_u8 *data,
    chipsharp_i32 count)
{
    struct chipsharp_can_bus *state = open_bus(bus);
    u32 frame = chipsharp_can_check_frame(id, flags, count);
    if (state->mode == CAN_MODE_LISTEN_ONLY)
    {
        return 0;
    }

    u32 identifier = (frame & CAN_EXTENDED)
        ? ((frame & CAN_ID_MASK) << ID_EXTENDED_POS) | ID_IDE
        : (frame & CAN_ID_MASK) << ID_STANDARD_POS;
    if (frame & CAN_REMOTE)
    {
        identifier |= ID_RTR;
    }

    u32 low = 0;
    u32 high = 0;
    for (u32 i = 0; (frame & CAN_REMOTE) == 0 && i < (u32)count; i++)
    {
        if (i < 4u)
        {
            low |= (u32)data[i] << (8u * i);
        }
        else
        {
            high |= (u32)data[i] << (8u * (i - 4u));
        }
    }

    u64 from = armv7m_microseconds();
    u32 wait = chipsharp_can_send_wait(state);
    for (;;)
    {
        u32 mask = armv7m_mask();
        u32 status = CAN_CAN_TSR;
        if ((CAN_CAN_ESR & ESR_BOFF) != 0)
        {
            armv7m_unmask(mask);
            return 0;
        }

        if ((status & TSR_TME_ALL) != 0)
        {
            u32 mailbox = (status >> TSR_CODE_POS) & 3u;
            MAILBOX(mailbox, TI) = identifier;
            MAILBOX(mailbox, TDT) = (u32)count;
            MAILBOX(mailbox, TDL) = low;
            MAILBOX(mailbox, TDH) = high;
            MAILBOX(mailbox, TI) = identifier | ID_TXRQ;
            armv7m_unmask(mask);
            return 1;
        }

        armv7m_unmask(mask);
        if (armv7m_microseconds() - from > wait)
        {
            return 0;
        }
    }
}

chipsharp_i64 ChipSharp_Runtime_CanReceive(chipsharp_i32 bus, chipsharp_u8 *data, chipsharp_i32 count)
{
    struct chipsharp_can_bus *state = open_bus(bus);
    u32 mask = armv7m_mask();
    chipsharp_i64 frame = chipsharp_can_take(state, data, count);
    armv7m_unmask(mask);
    return frame;
}

chipsharp_i32 ChipSharp_Runtime_CanAvailable(chipsharp_i32 bus)
{
    return chipsharp_can_available(open_bus(bus));
}

void ChipSharp_Runtime_CanFilter(chipsharp_i32 bus, chipsharp_i32 filter, chipsharp_i32 id, chipsharp_i32 mask,
    chipsharp_i32 extended)
{
    struct chipsharp_can_bus *state = open_bus(bus);
    chipsharp_can_check_filter(filter, id, mask, extended);
    u32 masked = armv7m_mask();
    chipsharp_can_set_filter(state, (unsigned int)filter, (unsigned int)id, (unsigned int)mask, extended != 0);
    set_banks();
    armv7m_unmask(masked);
}

void ChipSharp_Runtime_CanAcceptAll(chipsharp_i32 bus)
{
    struct chipsharp_can_bus *state = open_bus(bus);
    u32 mask = armv7m_mask();
    chipsharp_can_clear_filters(state);
    set_banks();
    armv7m_unmask(mask);
}

// ---- The bus's state ---------------------------------------------------------------------------------------------

chipsharp_i32 ChipSharp_Runtime_CanState(chipsharp_i32 bus)
{
    open_bus(bus);
    u32 esr = CAN_CAN_ESR;
    return chipsharp_can_state((esr >> ESR_TEC_POS) & 0xffu, (esr >> ESR_REC_POS) & 0xffu, (esr & ESR_BOFF) != 0);
}

chipsharp_i32 ChipSharp_Runtime_CanTransmitErrors(chipsharp_i32 bus)
{
    open_bus(bus);
    return (chipsharp_i32)((CAN_CAN_ESR >> ESR_TEC_POS) & 0xffu);
}

chipsharp_i32 ChipSharp_Runtime_CanReceiveErrors(chipsharp_i32 bus)
{
    open_bus(bus);
    return (chipsharp_i32)((CAN_CAN_ESR >> ESR_REC_POS) & 0xffu);
}

chipsharp_i32 ChipSharp_Runtime_CanLost(chipsharp_i32 bus)
{
    return (chipsharp_i32)open_bus(bus)->lost;
}

// Bus-off with ABOM 0 (24.7.6, "Bus-Off recovery"): "the software must initiate the recovering sequence by requesting
// bxCAN to enter and to leave initialization mode"; it then waits for 128 times 11 recessive bits. What waits in the
// mailboxes is dropped first.
void ChipSharp_Runtime_CanRecover(chipsharp_i32 bus)
{
    open_bus(bus);
    u32 mask = armv7m_mask();
    if ((CAN_CAN_ESR & ESR_BOFF) != 0)
    {
        CAN_CAN_TSR = TSR_ABRQ_ALL;
        initialization(1);
        initialization(0);
    }

    armv7m_unmask(mask);
}
