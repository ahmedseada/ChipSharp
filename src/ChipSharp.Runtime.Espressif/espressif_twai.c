// ChipSharp runtime for Espressif's chips: ChipSharp.Hardware.Can on the TWAI controllers (Two-Wire Automotive
// Interface), CAN 2.0, shared by the ESP32, the ESP32-S3, the ESP32-C3 and the ESP32-C6 (the C5's TWAI is another
// controller, CAN FD's: esp32c5_twai.c). A build adds it, with the chip's half (espressif_twai_chip.h, below) and
// chipsharp_can.h, to a program that calls Can only (src/ChipSharp.Abstractions/CanRuntime.cs).
//
//   ChipSharp_Runtime_CanOpen          Can.Open: the controller reset and set up (bit timing, mode), its pins through the GPIO
//                                      matrix, its receive interrupt on
//   ChipSharp_Runtime_CanSend          Can.Send: a frame into the transmit buffer, once it is free (polled, with a time limit)
//   ChipSharp_Runtime_CanReceive, ...  Can.Receive and Available: the bus's buffer (chipsharp_can.h), which the interrupt
//                                      fills; Filter, AcceptAll: the bus's filters, checked by the interrupt
//   ChipSharp_Runtime_CanState, ...    Can.State, TransmitErrors, ReceiveErrors, Lost: the status and counter registers
//   ChipSharp_Runtime_CanRecover       Can.Recover: a bus-off controller out of reset mode, so that it recovers
//   ChipSharp_Runtime_CanClose         Can.Close: the controller in reset mode and its clock off, the pins inputs
//
// The controller (ESP32 TRM v5, chapter 21 "Two-wire Automotive Interface"; ESP32-S3 TRM v1.6, chapter 32; ESP32-C3 TRM
// v1.1, chapter 29; ESP32-C6 TRM v1.1, chapter 31; ESP-IDF v6.1.1's components/esp_hal_twai/<chip>/include/hal/
// twai_ll.h and twai_hal_v1.c) is an SJA1000 in its PeliCAN mode, register for register, each register a word (the
// SJA1000's byte n at offset 4n): MODE, CMD, STATUS, INT_RAW (reading it clears it, but its receive bit, which stays set
// while the receive FIFO holds a frame), INT_ENA, BUS_TIMING_0 and _1, ERR_CODE_CAP, ERR_WARNING_LIMIT, RX_ERR_CNT,
// TX_ERR_CNT, the 13 frame registers DATA_0-12 (in reset mode DATA_0-3 are the acceptance code and DATA_4-7 its mask),
// RX_MESSAGE_CNT and CLOCK_DIVIDER. The chips differ in their clocks and resets, their GPIO matrix signals and interrupt
// sources, BUS_TIMING_0's prescaler width (the ESP32's 6 bits, the others' 13: the prescaler is 2 * (BAUD_PRESC + 1),
// 2 to 128 or to 16384, and 32768 on the C6) and where its jump width is (bits 7-6 on the ESP32, 15-14 on the others),
// and CLOCK_DIVIDER's layout (the ESP32's CM bit 7 picks the PeliCAN layout of the registers, ESP-IDF's
// twai_ll_enable_extended_reg_layout; the newer chips have only that one): the chip's half has them.
//
// The settings (in reset mode, as ESP-IDF's twai_hal_init and twai_hal_configure write them): CLOCK_DIVIDER's CLKOUT off;
// the bit timing that chipsharp_can.h finds for the controller's clock (the ESP32's, S3's and C3's APB, 40 MHz while the
// CPU is on the crystal, as the start-up keeps it; the C6's crystal, its TWAI function clock's default source, 40 MHz),
// sampled once (TIME_SAMP 0); the acceptance filter open (single filter mode, the mask all "don't care": the TWAI's one
// filter cannot hold the bus's eight nor tell standard frames from extended ones, so the interrupt checks the bus's
// filters itself, as ESP-IDF's driver checks the frame's kind after its hardware filter: twai_hal_configure_mask_filter's
// sja1000_filter_id_type); the error warning limit at 96; both error counters 0; then MODE without RESET_MODE, with
// LISTEN_ONLY_MODE (listen only) or SELF_TEST_MODE (loopback: no acknowledgement needed) as the mode says.
//
// Loopback. CanMode.Loopback is the self test mode with every frame sent by a self reception request (CMD's
// SELF_RX_REQ: the controller sends it and receives it at once, ESP-IDF's twai_ll_set_cmd_self_rx_request), and the
// receive signal read from the TX pin itself through the GPIO matrix (the pad's input buffer sees what the pad drives),
// so that no transceiver and no wire is needed: the RX pin is left alone.
//
// Listen only. LISTEN_ONLY_MODE still sends a dominant error frame when the controller sees an error (ESP-IDF's
// TWAI_LL_HAS_LOM_DOM_ISSUE, every chip here): as ESP-IDF's twai_hal_start does, the receive error counter starts at
// 128, which makes the controller error-passive (it sends only recessive bits), and listen only freezes the counters
// there. Such a bus's State says Passive.
//
// Receiving: the receive interrupt (INT_ENA's RX_INT_ENA) runs the handler, which takes every frame the FIFO holds
// (STATUS's RX_BUF_ST): its 13 bytes from DATA_0-12, then CMD's RELEASE_BUF; the frames the bus's filters let through go
// into its buffer. A FIFO that overran (STATUS's OVERRUN_ST) counts as one frame lost, and CMD's CLR_OVERRUN clears it.
// The ESP32's own errata (TWAI_LL_HAS_RX_FIFO_ISSUE: a FIFO that overran to 64 frames cannot be read again;
// TWAI_LL_HAS_RX_FRAME_ISSUE: after a bus error in a received frame's data or CRC the next frame's data may be wrong):
// as ESP-IDF does, the controller is then reset and set up again (TWAI_ERRATA_RESET, the ESP32's half), the frames the
// FIFO held counted as lost.
//
// Sending: the frame's 13 bytes into DATA_0-12 once STATUS's TX_BUF_ST says the buffer is free, then CMD's TX_REQ (or
// SELF_RX_REQ in loopback). The buffer holds one frame: Send waits while it is full (chipsharp_can.h's time limit), and
// a bus-off controller (STATUS's BUS_OFF_ST) takes none.
//
// The frame (each TRM's "Frame Format" tables; ESP-IDF's twai_ll_format_frame_buffer): DATA_0 the frame information
// (bit 7 extended, bit 6 remote, bits 3-0 the DLC), then the id, the highest bits first: a standard id in DATA_1 (bits
// 10-3) and DATA_2's bits 7-5 (bits 2-0), its data in DATA_3-10; an extended id in DATA_1-3 (bits 28-5) and DATA_4's
// bits 7-3 (bits 4-0), its data in DATA_5-12.
//
// Bus-off: the controller sets RESET_MODE itself (SJA1000's bus-off), and stays off until Can.Recover clears it; it
// then recovers after 128 times 11 recessive bits, its transmit counter counting down (ESP-IDF's
// twai_hal_start_bus_recovery). On the ESP32 the receive counter may not be 0 then, which keeps it from recovering
// (TWAI_LL_HAS_BUSOFF_REC_ISSUE): as ESP-IDF does, the transmit counter is set to 0 and then 255 first, which enters
// bus-off again with both counters cleared (TWAI_BUSOFF_FIX, the ESP32's half).
//
// The chip's half, espressif_twai_chip.h (esp32_twai.h, esp32s3_twai.h, esp32c3_twai.h, esp32c6_twai.h), defines:
//   CAN_CHIP_NAME, CAN_BUSES_TEXT, CAN_BITRATES_TEXT   the messages' names (chipsharp_can.h)
//   TWAI_BUSES                 how many controllers
//   TWAI_BASE(bus)             a controller's first register, MODE
//   TWAI_CLOCK_HZ              the controller's clock
//   TWAI_PRESCALER_MAX         the highest prescaler, 2 * (BAUD_PRESC's highest + 1)
//   TWAI_SJW_POS               where BUS_TIMING_0's jump width is
//   TWAI_CLOCK_DIVIDER         what CLOCK_DIVIDER holds: CLKOUT off (and the ESP32's PeliCAN layout)
//   TWAI_PINS_TEXT             the pins a bus's TX and RX can be, for the messages
//   twai_tx_pin(pin), twai_rx_pin(pin)      whether a pin can be TX (drive) or RX
//   twai_clock_on(bus), twai_clock_off(bus) the controller's clocks on, through a reset; off, held in reset
//   twai_connect(bus, tx, rx, loopback)     the pins to the controller's signals (rx not touched in loopback)
//   twai_release(bus, tx, rx, loopback)     the pins back to plain inputs, the signals no longer theirs
//   twai_interrupt(bus, on)    the controller's interrupt source routed to TWAI_LINE (and the line enabled), or to none
//   TWAI_HANDLER               the handler of TWAI_LINE, chipsharp_isr_irq<line>
//   twai_interrupts_off(), twai_interrupts_back(state)   around what a handler must not see half done
//   twai_microseconds()        a microsecond count, for Send's time limit
//   TWAI_ERRATA_RESET, TWAI_BUSOFF_FIX      1 on the ESP32 (above)
//
// Freestanding, like the layer's other files.

#include "chipsharp_hardware.h"
#include "espressif_twai_chip.h"
#include "chipsharp_can.h"

// The registers' offsets from a controller's MODE (each TRM's register summary; the same in every chip's SVD)
#define TWAI_MODE 0x00u
#define TWAI_CMD 0x04u
#define TWAI_STATUS 0x08u
#define TWAI_INT_RAW 0x0cu
#define TWAI_INT_ENA 0x10u
#define TWAI_BUS_TIMING_0 0x18u
#define TWAI_BUS_TIMING_1 0x1cu
#define TWAI_ERR_CODE_CAP 0x30u
#define TWAI_ERR_WARNING_LIMIT 0x34u
#define TWAI_RX_ERR_CNT 0x38u
#define TWAI_TX_ERR_CNT 0x3cu
#define TWAI_DATA_0 0x40u
#define TWAI_RX_MESSAGE_CNT 0x74u
#define TWAI_CLOCK_DIVIDER 0x7cu

#define TWAI(bus, offset) (*(volatile uint32_t *)(__UINTPTR_TYPE__)(TWAI_BASE(bus) + (offset)))
#define TWAI_DATA(bus, n) TWAI(bus, TWAI_DATA_0 + 4u * (unsigned int)(n))

// MODE
#define MODE_RESET 0x1u
#define MODE_LISTEN_ONLY 0x2u
#define MODE_SELF_TEST 0x4u
#define MODE_SINGLE_FILTER 0x8u

// CMD
#define CMD_TX_REQ 0x01u
#define CMD_ABORT_TX 0x02u
#define CMD_RELEASE_BUF 0x04u
#define CMD_CLR_OVERRUN 0x08u
#define CMD_SELF_RX_REQ 0x10u

// STATUS
#define STATUS_RX_BUF 0x01u
#define STATUS_OVERRUN 0x02u
#define STATUS_TX_BUF 0x04u
#define STATUS_BUS_OFF 0x80u

// INT_RAW and INT_ENA: the receive interrupt, and the bus error interrupt (the ESP32's RX frame erratum)
#define INT_RX 0x01u
#define INT_BUS_ERR 0x80u

// ERR_CODE_CAP: the segment (bits 4-0), the direction (bit 5, 1 receiving), the type (bits 7-6; 3 "other")
#define ECC_SEGMENT 0x1fu
#define ECC_RECEIVING 0x20u
#define ECC_TYPE_POS 6u
#define ECC_TYPE_OTHER 3u
#define ECC_SEGMENT_CRC 8u          // CRC sequence (ESP-IDF's TWAI_LL_ERR_SEG_CRC_SEQ)
#define ECC_SEGMENT_DATA 10u        // data field (TWAI_LL_ERR_SEG_DATA)
#define ECC_SEGMENT_ACK_DELIM 27u   // acknowledge delimiter (TWAI_LL_ERR_SEG_ACK_DELIM)

// The frame information byte, DATA_0
#define INFO_EXTENDED 0x80u
#define INFO_REMOTE 0x40u
#define INFO_DLC 0x0fu

// The error warning limit, ESP-IDF's TWAI_HAL_INIT_EWL (and the register's reset value)
#define WARNING_LIMIT 96u

// The ESP32's RX FIFO erratum comes at 64 frames: ESP-IDF resets at 62 (TWAI_RX_FIFO_CORRUPT_THRESH)
#define FIFO_CORRUPT_FRAMES 62u

static struct chipsharp_can_bus buses[TWAI_BUSES];
static struct
{
    signed char tx;
    signed char rx;
    unsigned int timing0; // BUS_TIMING_0 and _1 as Open set them, for a reset (the ESP32's errata)
    unsigned int timing1;
} pins[TWAI_BUSES];

static const struct chipsharp_can_limits limits = { 2u, TWAI_PRESCALER_MAX, 2u, 16u, 8u, 4u };

// ---- Mistakes in the program -------------------------------------------------------------------------------------

// TX must be a pin that drives, RX any pin but TX; in loopback RX is not used, so not checked.
static void check_pins(chipsharp_i32 bus, chipsharp_i32 tx, chipsharp_i32 rx, int loopback)
{
    if (!twai_tx_pin(tx))
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} cannot be CAN bus {1}'s TX: it is any of " TWAI_PINS_TEXT
            ". (Parameter 'tx')", tx, bus, 0, 0);
    }

    if (!loopback && (!twai_rx_pin(rx) || rx == tx))
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} cannot be CAN bus {1}'s RX: it is any pin of the "
            CAN_CHIP_NAME "'s but its TX (in CanMode.Loopback the RX pin is not used). (Parameter 'rx')", rx, bus, 0, 0);
    }
}

static struct chipsharp_can_bus *open_bus(chipsharp_i32 bus)
{
    chipsharp_can_check_bus(bus, TWAI_BUSES);
    chipsharp_can_check_open(&buses[bus], bus);
    return &buses[bus];
}

// ---- The controller ----------------------------------------------------------------------------------------------

// The controller set up from reset as Open leaves it (above): in reset mode, then running. The clocks are on.
static void configure(chipsharp_i32 bus)
{
    unsigned int mode = buses[bus].mode;
    TWAI(bus, TWAI_MODE) = MODE_RESET | MODE_LISTEN_ONLY; // reset mode, the receive counter frozen (twai_hal_init)
    TWAI(bus, TWAI_CLOCK_DIVIDER) = TWAI_CLOCK_DIVIDER;
    TWAI(bus, TWAI_BUS_TIMING_0) = pins[bus].timing0;
    TWAI(bus, TWAI_BUS_TIMING_1) = pins[bus].timing1;
    // the acceptance filter open: any code, every bit "don't care" (single filter mode, set with the mode below)
    for (unsigned int n = 0; n < 4u; n++)
    {
        TWAI_DATA(bus, n) = 0;
        TWAI_DATA(bus, 4u + n) = 0xffu;
    }

    TWAI(bus, TWAI_ERR_WARNING_LIMIT) = WARNING_LIMIT;
    TWAI(bus, TWAI_TX_ERR_CNT) = 0;
    TWAI(bus, TWAI_RX_ERR_CNT) = mode == CAN_MODE_LISTEN_ONLY ? 128u : 0u; // the listen-only erratum (above)
    TWAI(bus, TWAI_INT_ENA) = INT_RX | (TWAI_ERRATA_RESET ? INT_BUS_ERR : 0u);
    (void)TWAI(bus, TWAI_INT_RAW); // what was latched, cleared
    unsigned int running = MODE_SINGLE_FILTER | (mode == CAN_MODE_LISTEN_ONLY ? MODE_LISTEN_ONLY : 0u)
        | (mode == CAN_MODE_LOOPBACK ? MODE_SELF_TEST : 0u);
    TWAI(bus, TWAI_MODE) = MODE_RESET | running;
    TWAI(bus, TWAI_MODE) = running;
}

#if TWAI_ERRATA_RESET
// The ESP32's errata (above): the frames the FIFO holds counted as lost, the controller reset through its clock's reset
// and set up again as it was. In the handler.
static void restart(chipsharp_i32 bus)
{
    buses[bus].lost += TWAI(bus, TWAI_RX_MESSAGE_CNT) & 0x7fu;
    TWAI(bus, TWAI_MODE) = MODE_RESET;
    twai_clock_on(bus);
    configure(bus);
}
#endif

// A frame's 13 bytes out of the receive FIFO, into the bus's buffer when its filters let it through. In the handler.
static void take_frame(chipsharp_i32 bus)
{
    unsigned int info = TWAI_DATA(bus, 0) & 0xffu;
    unsigned int length = info & INFO_DLC;
    length = length > CAN_MAX_LENGTH ? CAN_MAX_LENGTH : length; // a DLC of 9 to 15 is 8 bytes (ISO 11898-1, 8.4.2.4)
    unsigned int frame;
    unsigned int first;
    if (info & INFO_EXTENDED)
    {
        frame = ((TWAI_DATA(bus, 1) & 0xffu) << 21) | ((TWAI_DATA(bus, 2) & 0xffu) << 13)
            | ((TWAI_DATA(bus, 3) & 0xffu) << 5) | ((TWAI_DATA(bus, 4) & 0xffu) >> 3) | CAN_EXTENDED;
        first = 5;
    }
    else
    {
        frame = ((TWAI_DATA(bus, 1) & 0xffu) << 3) | ((TWAI_DATA(bus, 2) & 0xffu) >> 5);
        first = 3;
    }

    if (info & INFO_REMOTE)
    {
        frame |= CAN_REMOTE;
    }

    unsigned char data[CAN_MAX_LENGTH];
    for (unsigned int i = 0; i < CAN_MAX_LENGTH; i++)
    {
        data[i] = (unsigned char)(TWAI_DATA(bus, first + i) & 0xffu);
    }

    TWAI(bus, TWAI_CMD) = CMD_RELEASE_BUF;
    if (chipsharp_can_accepts(&buses[bus], frame))
    {
        chipsharp_can_put(&buses[bus], frame, length, data);
    }
}

static void serve(chipsharp_i32 bus)
{
    if (!buses[bus].open)
    {
        return;
    }

    unsigned int raw = TWAI(bus, TWAI_INT_RAW); // read clears it (but the receive bit)
#if TWAI_ERRATA_RESET
    if (raw & INT_BUS_ERR)
    {
        unsigned int ecc = TWAI(bus, TWAI_ERR_CODE_CAP) & 0xffu;
        unsigned int segment = ecc & ECC_SEGMENT;
        if ((ecc & ECC_RECEIVING) && (segment == ECC_SEGMENT_DATA || segment == ECC_SEGMENT_CRC
            || (segment == ECC_SEGMENT_ACK_DELIM && (ecc >> ECC_TYPE_POS) == ECC_TYPE_OTHER)))
        {
            restart(bus);
            return;
        }
    }

    if ((TWAI(bus, TWAI_RX_MESSAGE_CNT) & 0x7fu) >= FIFO_CORRUPT_FRAMES)
    {
        restart(bus);
        return;
    }
#else
    (void)raw;
#endif

    while (TWAI(bus, TWAI_STATUS) & STATUS_RX_BUF)
    {
        take_frame(bus);
    }

    if (TWAI(bus, TWAI_STATUS) & STATUS_OVERRUN)
    {
        buses[bus].lost++;
        TWAI(bus, TWAI_CMD) = CMD_CLR_OVERRUN;
    }
}

// The controllers' interrupt (each chip's half routes their sources to it)
void TWAI_HANDLER(void)
{
    for (chipsharp_i32 bus = 0; bus < TWAI_BUSES; bus++)
    {
        serve(bus);
    }
}

// ---- Open and Close ----------------------------------------------------------------------------------------------

// The controller off and its pins inputs, its state as before Open. Interrupts are off.
static void stop(chipsharp_i32 bus)
{
    if (!buses[bus].open)
    {
        return;
    }

    twai_interrupt(bus, 0);
    TWAI(bus, TWAI_INT_ENA) = 0;
    TWAI(bus, TWAI_MODE) = MODE_RESET;
    twai_release(bus, pins[bus].tx, pins[bus].rx, buses[bus].mode == CAN_MODE_LOOPBACK);
    twai_clock_off(bus);
    buses[bus].open = 0;
    buses[bus].head = 0;
    buses[bus].tail = 0;
}

void ChipSharp_Runtime_CanOpen(chipsharp_i32 bus, chipsharp_i32 tx, chipsharp_i32 rx, chipsharp_i32 bitrate, chipsharp_i32 mode)
{
    chipsharp_can_check_bus(bus, TWAI_BUSES);
    chipsharp_can_check_mode(mode);
    check_pins(bus, tx, rx, mode == CAN_MODE_LOOPBACK);

    struct chipsharp_can_timing timing;
    if (!chipsharp_can_timing(TWAI_CLOCK_HZ, bitrate, &limits, &timing))
    {
        chipsharp_can_bad_bitrate(bitrate);
    }

    unsigned int state = twai_interrupts_off();
    stop(bus);
    chipsharp_can_start(&buses[bus], (unsigned int)mode, (unsigned int)bitrate);
    pins[bus].tx = (signed char)tx;
    pins[bus].rx = (signed char)rx;
    pins[bus].timing0 = (timing.prescaler / 2u - 1u) | ((timing.sjw - 1u) << TWAI_SJW_POS);
    pins[bus].timing1 = (timing.seg1 - 1u) | ((timing.seg2 - 1u) << 4);
    twai_clock_on(bus);
    configure(bus);
    // the pins once the controller drives its TX recessive (high), so that the bus sees no dominant glitch
    twai_connect(bus, tx, rx, mode == CAN_MODE_LOOPBACK);
    buses[bus].open = 1;
    twai_interrupt(bus, 1);
    twai_interrupts_back(state);
}

void ChipSharp_Runtime_CanClose(chipsharp_i32 bus)
{
    chipsharp_can_check_bus(bus, TWAI_BUSES);
    unsigned int state = twai_interrupts_off();
    stop(bus);
    twai_interrupts_back(state);
}

// ---- Sending and receiving ---------------------------------------------------------------------------------------

chipsharp_i32 ChipSharp_Runtime_CanSend(chipsharp_i32 bus, chipsharp_i32 id, chipsharp_i32 flags, const chipsharp_u8 *data,
    chipsharp_i32 count)
{
    struct chipsharp_can_bus *state = open_bus(bus);
    unsigned int frame = chipsharp_can_check_frame(id, flags, count);
    if (state->mode == CAN_MODE_LISTEN_ONLY)
    {
        return 0;
    }

    unsigned int bytes[13];
    unsigned int extended = (frame & CAN_EXTENDED) != 0;
    unsigned int value = frame & CAN_ID_MASK;
    bytes[0] = (extended ? INFO_EXTENDED : 0u) | ((frame & CAN_REMOTE) ? INFO_REMOTE : 0u) | (unsigned int)count;
    unsigned int first;
    if (extended)
    {
        bytes[1] = (value >> 21) & 0xffu;
        bytes[2] = (value >> 13) & 0xffu;
        bytes[3] = (value >> 5) & 0xffu;
        bytes[4] = (value << 3) & 0xf8u;
        first = 5;
    }
    else
    {
        bytes[1] = (value >> 3) & 0xffu;
        bytes[2] = (value << 5) & 0xe0u;
        first = 3;
    }

    for (unsigned int i = 0; i < CAN_MAX_LENGTH && first + i < 13u; i++)
    {
        bytes[first + i] = (frame & CAN_REMOTE) == 0 && i < (unsigned int)count ? data[i] : 0u;
    }

    unsigned int command = state->mode == CAN_MODE_LOOPBACK ? CMD_SELF_RX_REQ : CMD_TX_REQ;
    unsigned long long from = twai_microseconds();
    unsigned int wait = chipsharp_can_send_wait(state);
    for (;;)
    {
        unsigned int interrupts = twai_interrupts_off();
        unsigned int status = TWAI(bus, TWAI_STATUS);
        if ((status & STATUS_BUS_OFF) || (TWAI(bus, TWAI_MODE) & MODE_RESET))
        {
            twai_interrupts_back(interrupts);
            return 0;
        }

        if (status & STATUS_TX_BUF)
        {
            for (unsigned int n = 0; n < 13u; n++)
            {
                TWAI_DATA(bus, n) = bytes[n];
            }

            TWAI(bus, TWAI_CMD) = command;
            twai_interrupts_back(interrupts);
            return 1;
        }

        twai_interrupts_back(interrupts);
        if (twai_microseconds() - from > wait)
        {
            return 0;
        }
    }
}

chipsharp_i64 ChipSharp_Runtime_CanReceive(chipsharp_i32 bus, chipsharp_u8 *data, chipsharp_i32 count)
{
    struct chipsharp_can_bus *state = open_bus(bus);
    unsigned int interrupts = twai_interrupts_off();
    chipsharp_i64 frame = chipsharp_can_take(state, data, count);
    twai_interrupts_back(interrupts);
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
    unsigned int interrupts = twai_interrupts_off();
    chipsharp_can_set_filter(state, (unsigned int)filter, (unsigned int)id, (unsigned int)mask, extended != 0);
    twai_interrupts_back(interrupts);
}

void ChipSharp_Runtime_CanAcceptAll(chipsharp_i32 bus)
{
    struct chipsharp_can_bus *state = open_bus(bus);
    unsigned int interrupts = twai_interrupts_off();
    chipsharp_can_clear_filters(state);
    twai_interrupts_back(interrupts);
}

// ---- The bus's state ---------------------------------------------------------------------------------------------

chipsharp_i32 ChipSharp_Runtime_CanState(chipsharp_i32 bus)
{
    open_bus(bus);
    return chipsharp_can_state(TWAI(bus, TWAI_TX_ERR_CNT) & 0xffu, TWAI(bus, TWAI_RX_ERR_CNT) & 0xffu,
        (TWAI(bus, TWAI_STATUS) & STATUS_BUS_OFF) != 0);
}

chipsharp_i32 ChipSharp_Runtime_CanTransmitErrors(chipsharp_i32 bus)
{
    open_bus(bus);
    return (chipsharp_i32)(TWAI(bus, TWAI_TX_ERR_CNT) & 0xffu);
}

chipsharp_i32 ChipSharp_Runtime_CanReceiveErrors(chipsharp_i32 bus)
{
    open_bus(bus);
    return (chipsharp_i32)(TWAI(bus, TWAI_RX_ERR_CNT) & 0xffu);
}

chipsharp_i32 ChipSharp_Runtime_CanLost(chipsharp_i32 bus)
{
    return (chipsharp_i32)open_bus(bus)->lost;
}

void ChipSharp_Runtime_CanRecover(chipsharp_i32 bus)
{
    open_bus(bus);
    unsigned int interrupts = twai_interrupts_off();
    if ((TWAI(bus, TWAI_STATUS) & STATUS_BUS_OFF) && (TWAI(bus, TWAI_MODE) & MODE_RESET))
    {
#if TWAI_BUSOFF_FIX
        TWAI(bus, TWAI_TX_ERR_CNT) = 0;
        TWAI(bus, TWAI_TX_ERR_CNT) = 255u;
        (void)TWAI(bus, TWAI_INT_RAW);
#endif
        TWAI(bus, TWAI_MODE) = TWAI(bus, TWAI_MODE) & ~MODE_RESET;
    }

    twai_interrupts_back(interrupts);
}
