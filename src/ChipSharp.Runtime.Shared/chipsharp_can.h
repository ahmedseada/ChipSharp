// ChipSharp runtime: what every chip's CAN file shares (ChipSharp.Hardware.Can, chipsharp_hardware.h's "CAN"): a bus's
// receive buffer, its filters and their check, the search for a bit timing, a frame's checks and its packing, and the
// messages of a program's mistakes. A build adds it, and the chip's CAN file that includes it, to a program that calls
// Can only (src/ChipSharp.Abstractions/CanRuntime.cs): one C file includes it, so everything here is static.
//
// Before including it, the chip's file defines how its messages name the chip, its buses and its bitrates:
//
//   CAN_CHIP_NAME       "ESP32-C3"
//   CAN_BUSES_TEXT      "one CAN bus, bus 0 (TWAI)"
//   CAN_BITRATES_TEXT   "10000, 20000, 50000, 100000, 125000, 250000, 500000, 800000 and 1000000"
//
// The frames. A frame is its id (11 bits, or 29 in an extended frame), its kind and remote bits, and 0 to 8 data bytes
// (ISO 11898-1:2015, 10.4.2: a data frame's DLC 0 to 8, a remote frame's DLC the length it asks for, no data). It is
// kept here as id | CAN_EXTENDED | CAN_REMOTE, as ChipSharp.Library's Can.Receive takes it (bits 29 and 30), the length
// beside it.
//
// The receive buffer. From Open on, the chip's receive interrupt takes each frame out of the controller (its FIFO, its
// mailboxes, its message RAM) and puts it here when the bus's filters let it through (chipsharp_can_put): 16 frames a
// bus. When the buffer is full, the frame is lost and counted (Can.Lost), as the controller's own overruns are. The
// interrupt is the one producer; Receive takes with the interrupts off, as a program's main code and its handlers may
// both take.
//
// The filters. Up to 8 a bus (Can.FilterCount), each an id, a mask and a kind (standard or extended): a frame passes one
// when it is of its kind and its id has the id's bits where the mask has a 1. A bus without a filter takes every frame.
// Where the controller's own filters say exactly the same (the bxCAN's and FDCAN's banks: stm32f103_can.c,
// stm32h743_can.c) the chip's file sets them and the frames that reach the interrupt have passed already; where they
// cannot (the TWAI's one acceptance filter, which knows no kind), the interrupt checks each frame here too.
//
// The bit timing (ISO 11898-1:2015, 11.3.1). A bit is 1 + seg1 + seg2 time quanta of prescaler clock cycles: the
// synchronization segment, the propagation and phase segment 1 (one setting on every controller here: TSEG1, TS1,
// NTSEG1), and phase segment 2; the bus is sampled between seg1 and seg2. chipsharp_can_timing finds a prescaler and
// segments that make the bitrate from the controller's clock exactly, with 25 time quanta a bit at most (classic CAN's
// usual 8 to 25), the sample point near the one CiA 301 (v4.2.0, 7.4.3, Table 4) recommends: 75% at 1 Mbit/s, 80% at
// 800 kbit/s, 87.5% below. Of the timings within 2.5 points of it, the one with the most time quanta (the finest
// resynchronization); with none so near, the nearest. The resynchronization jump width is seg2, at most 4 and at most
// the controller's own limit. Only the standard
// bitrates are taken (CiA 301's table: 10, 20, 50, 125, 250, 500, 800 and 1000 kbit/s, and 100 kbit/s, which CiA 102 and
// most tools list too), as far as the chip's clock makes them exactly: chipsharp check holds a constant bitrate to the
// target's "can.bitrates", the same list.

#ifndef CHIPSHARP_CAN_H
#define CHIPSHARP_CAN_H

#include "chipsharp_hardware.h"

#if !defined(CAN_CHIP_NAME) || !defined(CAN_BUSES_TEXT) || !defined(CAN_BITRATES_TEXT)
#error "Define CAN_CHIP_NAME, CAN_BUSES_TEXT and CAN_BITRATES_TEXT before including chipsharp_can.h."
#endif

#define CAN_FILTERS 8u
#define CAN_BUFFER 16u // frames a bus; a power of two
#define CAN_MAX_STANDARD 2047u
#define CAN_MAX_EXTENDED 536870911u
#define CAN_EXTENDED (1u << 29)
#define CAN_REMOTE (1u << 30)
#define CAN_ID_MASK CAN_MAX_EXTENDED
#define CAN_MAX_LENGTH 8

// Can.Send's flags (ChipSharp.Library's Can): 1 extended, 2 remote
#define CAN_FLAG_EXTENDED 1
#define CAN_FLAG_REMOTE 2

// CanMode
#define CAN_MODE_NORMAL 0
#define CAN_MODE_LOOPBACK 1
#define CAN_MODE_LISTEN_ONLY 2

// CanState (Can.State): from the error counters as ISO 11898-1:2015, 12.1.4 has them, and the warning at 96 that every
// controller here flags (the TWAI's ERR_WARNING_LIMIT reset value 96, the bxCAN's EWGF, FDCAN's EW)
#define CAN_STATE_ACTIVE 0
#define CAN_STATE_WARNING 1
#define CAN_STATE_PASSIVE 2
#define CAN_STATE_BUS_OFF 3

// Send waits for a free transmit buffer at most as long as 16 frames of 160 bits (an extended frame of 8 bytes, 131 bits,
// with the most stuff bits it can have) take at the bitrate, in microseconds: 2.56 ms at 1 Mbit/s, 256 ms at 10 kbit/s
#define CAN_SEND_WAIT_BITS 2560000000u

struct chipsharp_can_frame
{
    unsigned int id; // the id | CAN_EXTENDED | CAN_REMOTE
    unsigned char length;
    unsigned char data[CAN_MAX_LENGTH];
};

struct chipsharp_can_filter
{
    unsigned int id;
    unsigned int mask;
    unsigned int kind; // 0 none, else 1 + extended (CAN_KIND_STANDARD, CAN_KIND_EXTENDED)
};

#define CAN_KIND_NONE 0u
#define CAN_KIND_STANDARD 1u
#define CAN_KIND_EXTENDED 2u

struct chipsharp_can_bus
{
    // frames received, counted since Open: the interrupt adds at head, Receive takes at tail, each wrapping round the
    // buffer; head - tail wait
    volatile unsigned int head;
    volatile unsigned int tail;
    volatile unsigned int lost;
    unsigned int open;
    unsigned int mode;
    unsigned int bitrate;
    unsigned int filtered; // how many filters are set
    struct chipsharp_can_filter filters[CAN_FILTERS];
    struct chipsharp_can_frame frames[CAN_BUFFER];
};

// ---- The program's mistakes ----------------------------------------------------------------------------------------

static inline void chipsharp_can_check_bus(chipsharp_i32 bus, chipsharp_i32 count)
{
    if (bus < 0 || bus >= count)
    {
        chipsharp_hardware_failure("System.ArgumentException: CAN bus {0} does not exist: the " CAN_CHIP_NAME " has "
            CAN_BUSES_TEXT ". (Parameter 'bus')", bus, 0, 0, 0);
    }
}

static inline void chipsharp_can_check_open(const struct chipsharp_can_bus *state, chipsharp_i32 bus)
{
    if (!state->open)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: CAN bus {0} is not open: call Can.Open first.",
            bus, 0, 0, 0);
    }
}

static inline void chipsharp_can_check_mode(chipsharp_i32 mode)
{
    if (mode < CAN_MODE_NORMAL || mode > CAN_MODE_LISTEN_ONLY)
    {
        chipsharp_hardware_failure("System.ArgumentException: CAN mode {0} does not exist: it is CanMode.Normal (0), "
            "CanMode.Loopback (1) or CanMode.ListenOnly (2). (Parameter 'mode')", mode, 0, 0, 0);
    }
}

static inline void chipsharp_can_bad_bitrate(chipsharp_i32 bitrate)
{
    chipsharp_hardware_failure("System.ArgumentException: The " CAN_CHIP_NAME " makes no CAN bitrate of {0} bits per "
        "second: it makes " CAN_BITRATES_TEXT ". (Parameter 'bitrate')", bitrate, 0, 0, 0);
}

// The id of a frame, or of a filter, against its kind's bits.
static inline void chipsharp_can_check_id(chipsharp_i32 id, int extended)
{
    if (extended)
    {
        if (id < 0 || (unsigned int)id > CAN_MAX_EXTENDED)
        {
            chipsharp_hardware_failure("System.ArgumentOutOfRangeException: CAN id {0} is not an extended frame's: its 29 "
                "bits hold 0 to 536870911. (Parameter 'id')", id, 0, 0, 0);
        }
    }
    else if (id < 0 || (unsigned int)id > CAN_MAX_STANDARD)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: CAN id {0} is not a standard frame's: its 11 bits "
            "hold 0 to 2047; Can.SendExtended (or CanFrame.Extended, Can.FilterExtended) takes a 29-bit id. "
            "(Parameter 'id')", id, 0, 0, 0);
    }
}

// What Send was given: the id for its kind, 0 to 8 bytes, flags 0 to 3. The frame as it is kept (id | kind | remote).
static inline unsigned int chipsharp_can_check_frame(chipsharp_i32 id, chipsharp_i32 flags, chipsharp_i32 count)
{
    if (flags < 0 || flags > (CAN_FLAG_EXTENDED | CAN_FLAG_REMOTE))
    {
        chipsharp_hardware_failure("System.ArgumentException: CAN frame flags {0} do not exist: 1 is extended, 2 remote. "
            "(Parameter 'flags')", flags, 0, 0, 0);
    }

    chipsharp_can_check_id(id, (flags & CAN_FLAG_EXTENDED) != 0);
    if (count < 0 || count > CAN_MAX_LENGTH)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: A CAN frame has 0 to 8 data bytes, not {0}. "
            "(Parameter 'data')", count, 0, 0, 0);
    }

    return (unsigned int)id | ((flags & CAN_FLAG_EXTENDED) ? CAN_EXTENDED : 0u)
        | ((flags & CAN_FLAG_REMOTE) ? CAN_REMOTE : 0u);
}

static inline void chipsharp_can_check_filter(chipsharp_i32 filter, chipsharp_i32 id, chipsharp_i32 mask, chipsharp_i32 extended)
{
    if (filter < 0 || (unsigned int)filter >= CAN_FILTERS)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: CAN filter {0} does not exist: a bus has filters 0 "
            "to 7. (Parameter 'filter')", filter, 0, 0, 0);
    }

    chipsharp_can_check_id(id, extended != 0);
    if (extended != 0 ? mask < 0 || (unsigned int)mask > CAN_MAX_EXTENDED : mask < 0 || (unsigned int)mask > CAN_MAX_STANDARD)
    {
        chipsharp_hardware_failure(extended != 0
            ? "System.ArgumentOutOfRangeException: CAN filter mask {0} is not an extended id's: 0 to 536870911, a 1 for "
                "each bit the id must match. (Parameter 'mask')"
            : "System.ArgumentOutOfRangeException: CAN filter mask {0} is not a standard id's: 0 to 2047, a 1 for each bit "
                "the id must match. (Parameter 'mask')",
            mask, 0, 0, 0);
    }
}

// ---- The buffer and the filters ------------------------------------------------------------------------------------

// The bus as Open leaves it: nothing received, nothing lost, no filter.
static inline void chipsharp_can_start(struct chipsharp_can_bus *state, unsigned int mode, unsigned int bitrate)
{
    state->head = 0;
    state->tail = 0;
    state->lost = 0;
    state->mode = mode;
    state->bitrate = bitrate;
    state->filtered = 0;
    for (unsigned int i = 0; i < CAN_FILTERS; i++)
    {
        state->filters[i].kind = CAN_KIND_NONE;
    }
}

// True when the bus's filters let the frame (id | kind | remote) through: always without a filter.
static inline int chipsharp_can_accepts(const struct chipsharp_can_bus *state, unsigned int frame)
{
    if (state->filtered == 0)
    {
        return 1;
    }

    unsigned int kind = (frame & CAN_EXTENDED) ? CAN_KIND_EXTENDED : CAN_KIND_STANDARD;
    unsigned int id = frame & CAN_ID_MASK;
    for (unsigned int i = 0; i < CAN_FILTERS; i++)
    {
        const struct chipsharp_can_filter *filter = &state->filters[i];
        if (filter->kind == kind && ((id ^ filter->id) & filter->mask) == 0)
        {
            return 1;
        }
    }

    return 0;
}

// Sets (or changes) a filter; the bus's count of them follows.
static inline void chipsharp_can_set_filter(struct chipsharp_can_bus *state, unsigned int filter, unsigned int id,
    unsigned int mask, int extended)
{
    state->filters[filter].id = id & mask;
    state->filters[filter].mask = mask;
    state->filters[filter].kind = extended ? CAN_KIND_EXTENDED : CAN_KIND_STANDARD;
    unsigned int count = 0;
    for (unsigned int i = 0; i < CAN_FILTERS; i++)
    {
        count += state->filters[i].kind != CAN_KIND_NONE;
    }

    state->filtered = count;
}

static inline void chipsharp_can_clear_filters(struct chipsharp_can_bus *state)
{
    for (unsigned int i = 0; i < CAN_FILTERS; i++)
    {
        state->filters[i].kind = CAN_KIND_NONE;
    }

    state->filtered = 0;
}

// The receive interrupt's: the frame into the buffer, or lost when it is full. The caller has checked the filters.
static inline void chipsharp_can_put(struct chipsharp_can_bus *state, unsigned int frame, unsigned int length,
    const unsigned char *data)
{
    if (state->head - state->tail >= CAN_BUFFER)
    {
        state->lost++;
        return;
    }

    struct chipsharp_can_frame *slot = &state->frames[state->head % CAN_BUFFER];
    slot->id = frame;
    slot->length = (unsigned char)length;
    for (unsigned int i = 0; i < CAN_MAX_LENGTH; i++)
    {
        slot->data[i] = (frame & CAN_REMOTE) == 0 && i < length ? data[i] : 0u;
    }

    state->head++;
}

// Receive's: the oldest frame out of the buffer, its bytes into data (count bytes of room), packed as
// ChipSharp.Library's Can.Receive takes it; -1 when none waits. The caller has the interrupts off.
static inline chipsharp_i64 chipsharp_can_take(struct chipsharp_can_bus *state, chipsharp_u8 *data, chipsharp_i32 count)
{
    if (state->head == state->tail)
    {
        return -1;
    }

    const struct chipsharp_can_frame *slot = &state->frames[state->tail % CAN_BUFFER];
    for (chipsharp_i32 i = 0; i < count; i++)
    {
        data[i] = i < CAN_MAX_LENGTH ? slot->data[i] : 0u;
    }

    chipsharp_i64 packed = (chipsharp_i64)slot->id | ((chipsharp_i64)slot->length << 32);
    state->tail++;
    return packed;
}

static inline chipsharp_i32 chipsharp_can_available(const struct chipsharp_can_bus *state)
{
    return (chipsharp_i32)(state->head - state->tail);
}

// The state from the error counters and the controller's own bus-off flag.
static inline chipsharp_i32 chipsharp_can_state(unsigned int transmit_errors, unsigned int receive_errors, int bus_off)
{
    if (bus_off)
    {
        return CAN_STATE_BUS_OFF;
    }

    if (transmit_errors >= 128u || receive_errors >= 128u)
    {
        return CAN_STATE_PASSIVE;
    }

    return transmit_errors >= 96u || receive_errors >= 96u ? CAN_STATE_WARNING : CAN_STATE_ACTIVE;
}

// The microseconds Send waits for a free transmit buffer at the bus's bitrate.
static inline unsigned int chipsharp_can_send_wait(const struct chipsharp_can_bus *state)
{
    return CAN_SEND_WAIT_BITS / state->bitrate;
}

// ---- The bit timing -------------------------------------------------------------------------------------------------

// The most time quanta a bit, and how near the recommended sample point (per mille of the bit) a timing must be to win
// on its quanta (above)
#define CAN_MOST_QUANTA 25u
#define CAN_SAMPLE_BAND 25u

struct chipsharp_can_timing
{
    unsigned int prescaler; // the controller's clock cycles a time quantum
    unsigned int seg1;      // the propagation and phase segment 1, in time quanta
    unsigned int seg2;      // phase segment 2
    unsigned int sjw;       // the resynchronization jump width
};

// What a controller's bit timing can be: its prescaler from prescaler_min to prescaler_max in steps of prescaler_step
// (the TWAI's even ones), its segments from 1 to seg1_max and seg2_max, its jump width to sjw_max.
struct chipsharp_can_limits
{
    unsigned int prescaler_min;
    unsigned int prescaler_max;
    unsigned int prescaler_step;
    unsigned int seg1_max;
    unsigned int seg2_max;
    unsigned int sjw_max;
};

// True for the standard bitrates (above).
static inline int chipsharp_can_standard(chipsharp_i32 bitrate)
{
    switch (bitrate)
    {
    case 10000: case 20000: case 50000: case 100000: case 125000: case 250000: case 500000: case 800000: case 1000000:
        return 1;
    default:
        return 0;
    }
}

// The bit timing that makes bitrate from clock_hz exactly within limits (above): true and the timing, or false when the
// bitrate is not a standard one, or the clock makes it with no prescaler and segments the controller has.
static inline int chipsharp_can_timing(unsigned int clock_hz, chipsharp_i32 bitrate, const struct chipsharp_can_limits *limits,
    struct chipsharp_can_timing *timing)
{
    if (!chipsharp_can_standard(bitrate))
    {
        return 0;
    }

    unsigned int rate = (unsigned int)bitrate;
    unsigned int target = rate > 800000u ? 750u : rate > 500000u ? 800u : 875u; // per mille of the bit
    unsigned int most = 1u + limits->seg1_max + limits->seg2_max;
    most = most > CAN_MOST_QUANTA ? CAN_MOST_QUANTA : most;
    unsigned int best_error = 1001u;
    int found = 0;
    for (unsigned int quanta = most; quanta >= 4u; quanta--)
    {
        unsigned int cycles = rate * quanta;
        if (clock_hz % cycles != 0)
        {
            continue;
        }

        unsigned int prescaler = clock_hz / cycles;
        if (prescaler < limits->prescaler_min || prescaler > limits->prescaler_max
            || (prescaler - limits->prescaler_min) % limits->prescaler_step != 0)
        {
            continue;
        }

        unsigned int seg2 = (quanta * (1000u - target) + 500u) / 1000u;
        seg2 = seg2 < 1u ? 1u : seg2 > limits->seg2_max ? limits->seg2_max : seg2;
        unsigned int seg1 = quanta - 1u - seg2;
        if (seg1 > limits->seg1_max)
        {
            seg1 = limits->seg1_max;
            seg2 = quanta - 1u - seg1;
        }

        if (seg1 < 1u || seg2 < 1u || seg2 > limits->seg2_max)
        {
            continue;
        }

        unsigned int point = (1u + seg1) * 1000u / quanta;
        unsigned int error = point > target ? point - target : target - point;
        // quanta count down: the first within the band has the most; outside it, a nearer one wins
        if (best_error > CAN_SAMPLE_BAND && error < best_error)
        {
            best_error = error;
            timing->prescaler = prescaler;
            timing->seg1 = seg1;
            timing->seg2 = seg2;
            unsigned int sjw = seg2 < 4u ? seg2 : 4u;
            timing->sjw = sjw < limits->sjw_max ? sjw : limits->sjw_max;
            found = 1;
        }
    }

    return found;
}

#endif
