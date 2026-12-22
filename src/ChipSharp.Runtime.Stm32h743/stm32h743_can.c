// ChipSharp runtime for the STM32H743: ChipSharp.Hardware.Can on the chip's FDCAN1 (bus 0) and FDCAN2 (bus 1), in classic
// CAN mode (CAN 2.0B). A build adds it, with chipsharp_can.h, to a program that calls Can only
// (src/ChipSharp.Abstractions/CanRuntime.cs; Stm32h743Runtime's Can). The controller is Bosch's M_CAN (RM0433 Rev 8,
// chapter 56 "Controller area network with flexible data rate (FDCAN)"; its register map, 56.5); the facts are named
// where each is used.
//
//   ChipSharp_Runtime_CanOpen          Can.Open: the FDCAN block's clock on (and, the first time, reset), the instance set up
//                                      in initialization mode (bit timing, mode, its part of the message RAM, filters), its
//                                      pins, its interrupt line 0 on, then running
//   ChipSharp_Runtime_CanSend          Can.Send: a frame into the transmit FIFO (polled while it is full, with a time limit)
//   ChipSharp_Runtime_CanReceive, ...  Can.Receive and Available: the bus's buffer (chipsharp_can.h), which the interrupt
//                                      fills; Filter, AcceptAll: the filter elements in the message RAM
//   ChipSharp_Runtime_CanState, ...    Can.State, TransmitErrors, ReceiveErrors (ECR, PSR), Lost
//   ChipSharp_Runtime_CanRecover       Can.Recover: CCCR's INIT cleared, which starts the bus-off recovery
//   ChipSharp_Runtime_CanClose         Can.Close: the instance in initialization mode, its pins inputs (and, the last one,
//                                      the block's clock off)
//
// The clock: the FDCAN block's kernel clock is RCC_D2CCIP1R's FDCANSEL (the SVD's FDCANSRC), 00 the HSE after reset
// (RM0433 8.7.31), the WeAct
// board's 25 MHz crystal, which the start-up turns on for PLL1 (stm32h743_runtime.c) and which this keeps: a time quantum
// is NBRP + 1 of its cycles, a bit 1 + (NTSEG1 + 1) + (NTSEG2 + 1) quanta (NBTP, 56.5.6); chipsharp_can.h finds them,
// every standard bitrate but 800000 (25 MHz / 800 kHz is 31.25 cycles a bit). The block's bus clock is RCC_APB1HENR's
// FDCANEN, its reset RCC_APB1HRSTR's FDCANRST, one each for both instances (8.7.41, 8.7.32): the block is reset only when
// neither bus is open, and its clock goes off only when both are closed.
//
// The set-up (56.4.1 "Operating modes", "Software initialization"): CCCR's INIT set and read back as set, then CCE (the
// protected registers writable): NBTP; CCCR's DAR 0 (a frame is sent again until it goes), FDOE 0 (classic frames only);
// for loopback, internal loop back mode (56.4.1, "Test modes": CCCR's TEST and MON and TEST's LBCK: the frames stay inside
// the chip, FDCAN_TX recessive); for listen only, bus monitoring mode (CCCR's MON); GFC rejecting every frame no filter
// element takes (ANFS and ANFE 10), so that the filters are the message RAM's alone; the message RAM's sections (SIDFC,
// XIDFC, XIDAM all ones, RXF0C, RXESC and TXESC's 8-byte elements, TXBC's FIFO of 8, no event FIFO); interrupt line 0 for
// a new message in Rx FIFO 0 and for one lost (IE's RF0NE and RF0LE, ILS 0, ILE's EINT0). Then INIT cleared: the instance
// joins the bus once it has seen 11 recessive bits (not waited for).
//
// The message RAM (56.3.3, Figure 676; 10 KB at 0x4000AC00, shared by the two instances, each section's start address a
// word's byte offset in it): each bus has 128 words of it, bus 0 from word 0 and bus 1 from word 128, laid out as 8
// standard filter elements (a word each), 8 extended ones (two words), Rx FIFO 0 of 16 elements and the Tx FIFO of 8
// (four words each: two of header, 8 data bytes).
//
// The filters (56.4.5 "Acceptance filtering"; the elements' formats, 56.3.3, Figures 680 and 681): filter i is standard
// element i (SFT 10 classic, SFEC 001 store in Rx FIFO 0, SFID1 the id, SFID2 the mask) or extended element i (EFEC 001,
// EFID1 the id; EFT 10 classic, EFID2 the mask); the others SFEC and EFEC 000, off. With no filter, standard element 0 and
// extended element 0 take every frame (their masks 0). The elements are the message RAM's, changed while the instance
// runs.
//
// Receiving: interrupt line 0 (FDCAN1_IT0 19, FDCAN2_IT0 20) takes each element out of Rx FIFO 0 (RXF0S's fill level
// and get index; the element at it, 56.3.3 Figure 679: R0's XTD, RTR and ID, R1's DLC, then the data; RXF0A's index
// acknowledged), into the bus's buffer; IR's RF0L (a message lost to a full FIFO) counts one lost.
//
// Sending: the frame into the Tx FIFO's element at TXFQS's put index (56.3.3 Figure 682: T0's XTD, RTR and ID, T1's DLC,
// then the data), then TXBAR's bit for it. Send waits while the FIFO is full (TXFQS's TFQF) and gives up on bus-off
// (PSR's BO) or after chipsharp_can.h's time limit; Recover and Close cancel what waits (TXBCR).
//
// The pins (DS12110 Rev 11, Table 10, AF9): FDCAN1's RX on PB8 or PD0 and TX on PB9 or PD1, FDCAN2's RX on PB5 or PB12 and
// TX on PB6 or PB13, any RX with any TX of its bus; PA11 and PA12 (FDCAN1's too) are the WeAct boards' USB port and not
// taken. TX is the controller's push-pull output, RX an input with its pull-up (a bus with no transceiver reads
// recessive). On the WeAct board PB6 is the QUADSPI flash's NCS: a program with ExternalFlash puts bus 1 on PB12 and PB13.

#include "stm32h743_chip.h"

#define CAN_CHIP_NAME "STM32H743"
#define CAN_BUSES_TEXT "two CAN buses, bus 0 (FDCAN1) and bus 1 (FDCAN2)"
#define CAN_BITRATES_TEXT "10000, 20000, 50000, 100000, 125000, 250000, 500000 and 1000000 (from the 25 MHz crystal)"
#include "chipsharp_can.h"

#define BUSES 2

// An instance's register: FDCAN2's 0x400 after FDCAN1's (RM0433 2.3.2, the memory map)
#define FDCAN(bus, reg) (*(volatile u32 *)(FDCAN1_FDCAN_##reg##_ADDRESS + 0x400u * (u32)(bus)))

// The message RAM and each bus's part of it, in words
#define MESSAGE_RAM 0x4000ac00u
#define PART_WORDS 128u
#define STANDARD_FILTERS 0u      // 8 elements of one word
#define EXTENDED_FILTERS 8u      // 8 elements of two words
#define RX_FIFO 24u              // 16 elements of four words
#define RX_ELEMENTS 16u
#define TX_FIFO 88u              // 8 elements of four words
#define TX_ELEMENTS 8u
#define ELEMENT_WORDS 4u
#define RAM(bus, word) (*(volatile u32 *)(MESSAGE_RAM + 4u * (PART_WORDS * (u32)(bus) + (word))))
#define BYTES(bus, word) ((PART_WORDS * (u32)(bus) + (word)) * 4u) // a section's start address

// CCCR (56.5.5)
#define CCCR_INIT 0x1u
#define CCCR_CCE 0x2u
#define CCCR_MON 0x20u
#define CCCR_DAR 0x40u
#define CCCR_TEST 0x80u
#define CCCR_FDOE 0x100u
#define CCCR_BRSE 0x200u

// TEST's LBCK
#define TEST_LBCK 0x10u

// ECR: TEC, REC; PSR: EP, EW, BO
#define ECR_REC_POS 8u
#define ECR_RP 0x8000u
#define PSR_BO 0x80u

// IR and IE: Rx FIFO 0's new message and message lost
#define IR_RF0N 0x1u
#define IR_RF0L 0x8u

// GFC: ANFS and ANFE 10 (reject what no element takes)
#define GFC_REJECT ((2u << 4) | (2u << 2))

// RXF0S: fill level, get index; TXFQS: put index, full
#define RXF0S_FILL 0x7fu
#define RXF0S_GET_POS 8u
#define TXFQS_PUT_POS 16u
#define TXFQS_FULL (1u << 21)

// The elements' header bits (R0 and T0: ESI 31, XTD 30, RTR 29, the id: a standard one at bits 28-18)
#define ELEMENT_XTD (1u << 30)
#define ELEMENT_RTR (1u << 29)
#define ELEMENT_STANDARD_POS 18u
#define ELEMENT_DLC_POS 16u

// A filter element's type and configuration: classic (id and mask), store in Rx FIFO 0
#define SFT_CLASSIC (2u << 30)
#define SFEC_FIFO0 (1u << 27)
#define EFEC_FIFO0 (1u << 29)
#define EFT_CLASSIC (2u << 30)

// How long an instance may take to say it is in initialization mode, in microseconds
#define INIT_WAIT_US 10000u

static struct chipsharp_can_bus buses[BUSES];
static signed char tx_pins[BUSES];
static signed char rx_pins[BUSES];

static const struct chipsharp_can_limits limits = { 1u, 512u, 1u, 256u, 128u, 128u };

// ---- Mistakes in the program -------------------------------------------------------------------------------------

static struct chipsharp_can_bus *open_bus(chipsharp_i32 bus)
{
    chipsharp_can_check_bus(bus, BUSES);
    chipsharp_can_check_open(&buses[bus], bus);
    return &buses[bus];
}

static void check_pins(chipsharp_i32 bus, chipsharp_i32 tx, chipsharp_i32 rx, int loopback)
{
    int tx_ok = bus == 0 ? tx == STM32H743VI_PIN_PB9 || tx == STM32H743VI_PIN_PD1
        : tx == STM32H743VI_PIN_PB6 || tx == STM32H743VI_PIN_PB13;
    if (!tx_ok)
    {
        chipsharp_hardware_failure(bus == 0
            ? "System.ArgumentException: Pin {0} cannot be CAN bus 0's TX (FDCAN1): it is 25 (PB9) or 49 (PD1). "
                "(Parameter 'tx')"
            : "System.ArgumentException: Pin {0} cannot be CAN bus 1's TX (FDCAN2): it is 22 (PB6) or 29 (PB13). "
                "(Parameter 'tx')",
            tx, 0, 0, 0);
    }

    int rx_ok = bus == 0 ? rx == STM32H743VI_PIN_PB8 || rx == STM32H743VI_PIN_PD0
        : rx == STM32H743VI_PIN_PB5 || rx == STM32H743VI_PIN_PB12;
    if (!loopback && !rx_ok)
    {
        chipsharp_hardware_failure(bus == 0
            ? "System.ArgumentException: Pin {0} cannot be CAN bus 0's RX (FDCAN1): it is 24 (PB8) or 48 (PD0). "
                "(Parameter 'rx')"
            : "System.ArgumentException: Pin {0} cannot be CAN bus 1's RX (FDCAN2): it is 21 (PB5) or 28 (PB12). "
                "(Parameter 'rx')",
            rx, 0, 0, 0);
    }
}

// ---- FDCAN -------------------------------------------------------------------------------------------------------

// Initialization mode, with the protected registers writable: INIT set and read back as set (56.4.1: "Due to the
// synchronization mechanism between the two clock domains, there may be a delay until the value written to INIT can be
// read back"), then CCE.
static void configuration(chipsharp_i32 bus)
{
    FDCAN(bus, CCCR) |= CCCR_INIT;
    u64 from = armv7m_microseconds();
    while ((FDCAN(bus, CCCR) & CCCR_INIT) == 0)
    {
        if (armv7m_microseconds() - from > INIT_WAIT_US)
        {
            chipsharp_hardware_failure("System.InvalidOperationException: CAN bus {0}'s FDCAN did not enter its "
                "initialization mode.", bus, 0, 0, 0);
        }
    }

    FDCAN(bus, CCCR) |= CCCR_CCE;
}

// The filter elements from the bus's filters (above).
static void set_elements(chipsharp_i32 bus)
{
    const struct chipsharp_can_bus *state = &buses[bus];
    for (u32 i = 0; i < CAN_FILTERS; i++)
    {
        const struct chipsharp_can_filter *filter = &state->filters[i];
        u32 standard = 0;
        u32 extended0 = 0;
        u32 extended1 = 0;
        if (state->filtered == 0 ? i == 0 : filter->kind == CAN_KIND_STANDARD)
        {
            standard = SFT_CLASSIC | SFEC_FIFO0
                | (state->filtered == 0 ? 0u : (filter->id << 16) | filter->mask);
        }

        if (state->filtered == 0 ? i == 0 : filter->kind == CAN_KIND_EXTENDED)
        {
            extended0 = EFEC_FIFO0 | (state->filtered == 0 ? 0u : filter->id);
            extended1 = EFT_CLASSIC | (state->filtered == 0 ? 0u : filter->mask);
        }

        RAM(bus, STANDARD_FILTERS + i) = standard;
        RAM(bus, EXTENDED_FILTERS + 2u * i) = extended0;
        RAM(bus, EXTENDED_FILTERS + 2u * i + 1u) = extended1;
    }
}

// Rx FIFO 0's elements into the bus's buffer, and its lost messages counted. In the instance's interrupt.
static void serve(chipsharp_i32 bus)
{
    struct chipsharp_can_bus *state = &buses[bus];
    FDCAN(bus, IR) = IR_RF0N;
    u32 status;
    while (((status = FDCAN(bus, RXF0S)) & RXF0S_FILL) != 0)
    {
        u32 index = (status >> RXF0S_GET_POS) & 0x3fu;
        u32 word = RX_FIFO + ELEMENT_WORDS * index;
        u32 r0 = RAM(bus, word);
        u32 r1 = RAM(bus, word + 1u);
        u32 low = RAM(bus, word + 2u);
        u32 high = RAM(bus, word + 3u);
        FDCAN(bus, RXF0A) = index;
        u32 frame = (r0 & ELEMENT_XTD) ? (r0 & CAN_MAX_EXTENDED) | CAN_EXTENDED
            : (r0 >> ELEMENT_STANDARD_POS) & CAN_MAX_STANDARD;
        if (r0 & ELEMENT_RTR)
        {
            frame |= CAN_REMOTE;
        }

        u32 length = (r1 >> ELEMENT_DLC_POS) & 0xfu;
        unsigned char data[CAN_MAX_LENGTH];
        for (u32 i = 0; i < 4u; i++)
        {
            data[i] = (unsigned char)(low >> (8u * i));
            data[4u + i] = (unsigned char)(high >> (8u * i));
        }

        if (state->open && chipsharp_can_accepts(state, frame))
        {
            chipsharp_can_put(state, frame, length > CAN_MAX_LENGTH ? CAN_MAX_LENGTH : length, data);
        }
    }

    if (FDCAN(bus, IR) & IR_RF0L)
    {
        state->lost++;
        FDCAN(bus, IR) = IR_RF0L;
    }
}

void chipsharp_isr_irq19(void)
{
    serve(0);
}

void chipsharp_isr_irq20(void)
{
    serve(1);
}

static u32 irq_of(chipsharp_i32 bus)
{
    return bus == 0 ? STM32H743VI_IRQ_FDCAN1_IT0 : STM32H743VI_IRQ_FDCAN2_IT0;
}

// ---- Open and Close ----------------------------------------------------------------------------------------------

// The instance in initialization mode, what it was sending cancelled, its interrupt off, its pins inputs, and the block's
// clock off when the other bus is closed too. The runtime's interrupts are masked.
static void stop(chipsharp_i32 bus)
{
    if (!buses[bus].open)
    {
        return;
    }

    armv7m_disable_irq(irq_of(bus));
    FDCAN(bus, TXBCR) = (1u << TX_ELEMENTS) - 1u;
    FDCAN(bus, ILE) = 0;
    FDCAN(bus, CCCR) |= CCCR_INIT;
    ChipSharp_Runtime_PinInput(tx_pins[bus]);
    if (buses[bus].mode != CAN_MODE_LOOPBACK)
    {
        ChipSharp_Runtime_PinInput(rx_pins[bus]);
    }

    buses[bus].open = 0;
    buses[bus].head = 0;
    buses[bus].tail = 0;
    if (!buses[1 - bus].open)
    {
        RCC_APB1HENR &= ~RCC_APB1HENR_FDCANEN_MASK;
    }
}

void ChipSharp_Runtime_CanOpen(chipsharp_i32 bus, chipsharp_i32 tx, chipsharp_i32 rx, chipsharp_i32 bitrate, chipsharp_i32 mode)
{
    chipsharp_can_check_bus(bus, BUSES);
    chipsharp_can_check_mode(mode);
    check_pins(bus, tx, rx, mode == CAN_MODE_LOOPBACK);
    struct chipsharp_can_timing timing;
    if (!chipsharp_can_timing(25000000u, bitrate, &limits, &timing))
    {
        chipsharp_can_bad_bitrate(bitrate);
    }

    u32 mask = armv7m_mask();
    stop(bus);
    chipsharp_can_start(&buses[bus], (unsigned int)mode, (unsigned int)bitrate);
    if (!buses[1 - bus].open)
    {
        // the block's kernel clock the HSE (FDCANSEL 00, as after reset), its bus clock on, the block reset
        RCC_D2CCIP1R &= ~RCC_D2CCIP1R_FDCANSRC_MASK;
        RCC_APB1HENR |= RCC_APB1HENR_FDCANEN_MASK;
        (void)RCC_APB1HENR;
        RCC_APB1HRSTR |= RCC_APB1HRSTR_FDCANRST_MASK;
        RCC_APB1HRSTR &= ~RCC_APB1HRSTR_FDCANRST_MASK;
    }

    configuration(bus);
    u32 control = FDCAN(bus, CCCR) & ~(CCCR_MON | CCCR_DAR | CCCR_TEST | CCCR_FDOE | CCCR_BRSE);
    if (mode == CAN_MODE_LOOPBACK)
    {
        FDCAN(bus, CCCR) = control | CCCR_TEST | CCCR_MON;
        FDCAN(bus, TEST) = TEST_LBCK;
    }
    else
    {
        FDCAN(bus, CCCR) = control | (mode == CAN_MODE_LISTEN_ONLY ? CCCR_MON : 0u);
    }

    FDCAN(bus, NBTP) = ((timing.sjw - 1u) << 25) | ((timing.prescaler - 1u) << 16) | ((timing.seg1 - 1u) << 8)
        | (timing.seg2 - 1u);
    FDCAN(bus, GFC) = GFC_REJECT;
    FDCAN(bus, SIDFC) = (CAN_FILTERS << 16) | BYTES(bus, STANDARD_FILTERS);
    FDCAN(bus, XIDFC) = (CAN_FILTERS << 16) | BYTES(bus, EXTENDED_FILTERS);
    FDCAN(bus, XIDAM) = CAN_MAX_EXTENDED;
    FDCAN(bus, RXF0C) = (RX_ELEMENTS << 16) | BYTES(bus, RX_FIFO);
    FDCAN(bus, RXF1C) = 0;
    FDCAN(bus, RXBC) = 0;
    FDCAN(bus, RXESC) = 0; // 8-byte data fields
    FDCAN(bus, TXBC) = (TX_ELEMENTS << 24) | BYTES(bus, TX_FIFO);
    FDCAN(bus, TXESC) = 0;
    FDCAN(bus, TXEFC) = 0;
    set_elements(bus);
    FDCAN(bus, IR) = 0xffffffffu;
    FDCAN(bus, IE) = IR_RF0N | IR_RF0L;
    FDCAN(bus, ILS) = 0;
    FDCAN(bus, ILE) = 1u; // EINT0

    // the pins: TX the controller's (recessive, high, while the instance is in initialization mode), RX pulled up
    stm32_alternate(tx, 9u, 0, STM32_SPEED_HIGH, STM32_PULL_NONE);
    if (mode != CAN_MODE_LOOPBACK)
    {
        stm32_alternate(rx, 9u, 0, STM32_SPEED_HIGH, STM32_PULL_UP);
    }

    tx_pins[bus] = (signed char)tx;
    rx_pins[bus] = (signed char)rx;
    buses[bus].open = 1;
    armv7m_enable_irq(irq_of(bus));
    FDCAN(bus, CCCR) &= ~CCCR_INIT; // CCE goes with it
    armv7m_unmask(mask);
}

void ChipSharp_Runtime_CanClose(chipsharp_i32 bus)
{
    chipsharp_can_check_bus(bus, BUSES);
    u32 mask = armv7m_mask();
    stop(bus);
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

    u32 t0 = (frame & CAN_EXTENDED) ? (frame & CAN_ID_MASK) | ELEMENT_XTD : (frame & CAN_ID_MASK) << ELEMENT_STANDARD_POS;
    if (frame & CAN_REMOTE)
    {
        t0 |= ELEMENT_RTR;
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
        if ((FDCAN(bus, PSR) & PSR_BO) != 0)
        {
            armv7m_unmask(mask);
            return 0;
        }

        u32 queue = FDCAN(bus, TXFQS);
        if ((queue & TXFQS_FULL) == 0)
        {
            u32 index = (queue >> TXFQS_PUT_POS) & 0x1fu;
            u32 word = TX_FIFO + ELEMENT_WORDS * index;
            RAM(bus, word) = t0;
            RAM(bus, word + 1u) = (u32)count << ELEMENT_DLC_POS;
            RAM(bus, word + 2u) = low;
            RAM(bus, word + 3u) = high;
            FDCAN(bus, TXBAR) = 1u << index;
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
    set_elements(bus);
    armv7m_unmask(masked);
}

void ChipSharp_Runtime_CanAcceptAll(chipsharp_i32 bus)
{
    struct chipsharp_can_bus *state = open_bus(bus);
    u32 mask = armv7m_mask();
    chipsharp_can_clear_filters(state);
    set_elements(bus);
    armv7m_unmask(mask);
}

// ---- The bus's state ---------------------------------------------------------------------------------------------

// ECR's REC is 7 bits, and RP (bit 15) says it has reached 128, the error-passive level (56.5.10)
static u32 receive_errors(chipsharp_i32 bus)
{
    u32 ecr = FDCAN(bus, ECR);
    return ((ecr >> ECR_REC_POS) & 0x7fu) | ((ecr & ECR_RP) != 0 ? 128u : 0u);
}

chipsharp_i32 ChipSharp_Runtime_CanState(chipsharp_i32 bus)
{
    open_bus(bus);
    return chipsharp_can_state(FDCAN(bus, ECR) & 0xffu, receive_errors(bus), (FDCAN(bus, PSR) & PSR_BO) != 0);
}

chipsharp_i32 ChipSharp_Runtime_CanTransmitErrors(chipsharp_i32 bus)
{
    open_bus(bus);
    return (chipsharp_i32)(FDCAN(bus, ECR) & 0xffu);
}

chipsharp_i32 ChipSharp_Runtime_CanReceiveErrors(chipsharp_i32 bus)
{
    open_bus(bus);
    return (chipsharp_i32)receive_errors(bus);
}

chipsharp_i32 ChipSharp_Runtime_CanLost(chipsharp_i32 bus)
{
    return (chipsharp_i32)open_bus(bus)->lost;
}

// Bus-off sets CCCR's INIT (56.4.1, "Bus off"): clearing it starts the recovery, 129 times 11 recessive bits. What waits
// in the Tx FIFO is cancelled first.
void ChipSharp_Runtime_CanRecover(chipsharp_i32 bus)
{
    open_bus(bus);
    u32 mask = armv7m_mask();
    if ((FDCAN(bus, PSR) & PSR_BO) != 0)
    {
        FDCAN(bus, TXBCR) = (1u << TX_ELEMENTS) - 1u;
        FDCAN(bus, CCCR) &= ~CCCR_INIT;
    }

    armv7m_unmask(mask);
}
