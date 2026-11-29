// ChipSharp's live loader, the same on every chip: the protocol, the checks and the two slots chipsharp_live.h
// describes, on the chip's hooks (<chip>_live.c). Freestanding, no C library; clang and SDCC compile it. With SDCC
// (CHIPSHARP_MODULES) the file is two modules of the program's library, the loader and the VM's defaults, so that a
// VM that defines chipsharp_live_abi and chipsharp_live_accepts itself links no defaults.
//
// Every number in a frame and in a slot is little-endian, read and written a byte at a time (the STM8 is big-endian,
// and an AVR or the STM8 reads a word at any address, the others only at a multiple of its size).

#include "chipsharp_live.h"

typedef chipsharp_u8 u8;
typedef chipsharp_u16 u16;
typedef chipsharp_u32 u32;
typedef chipsharp_i32 i32;

// Offsets and lengths in a slot: 16 bits on an 8-bit chip (its slots are far smaller than 64 KB; 32-bit arithmetic is
// a run of instructions there, and the loader's code half again as large), else 32.
#if defined(__SDCC) || defined(__AVR__)
typedef chipsharp_u16 span;
#else
typedef chipsharp_u32 span;
#endif

//@module loader
#define NONE 0xFFu

// Kept out of line: inlined in every caller, the little helpers cost the CH32V003 400 bytes of its 16 KB of flash.
#if defined(__SDCC)
#define OUT_OF_LINE
#else
#define OUT_OF_LINE __attribute__((noinline))
#endif

// The phases of an upload.
#define IDLE 0u
#define RECEIVING 1u
#define VERIFIED 2u

// How long a frame's next byte may take before the frame is given up: TIMEOUT_TICKS of chipsharp_live_tick (50 ms).
#define TIMEOUT_TICKS 500u

// Bytes of the console's input kept for the program (Console.Read) while the loader reads ahead for frames.
#define CONSOLE_BYTES 16u

// The slot of the uploaded program (NONE: none), the one an upload goes to, and the upload's phase.
static u8 active = NONE;
static u8 staging = NONE;
static u8 phase;

// The upload: the image's length, the bytes received, the write before (taken again without writing it twice), the
// unit being filled (its slot offset, and how many bytes it has), the generation it gets.
static span upload_length;
static span received;
static span last_offset;
static u16 last_count;
static span unit_offset;
static u16 unit_fill;
static u32 generation;

// The firmware's stamp, the program to run and where it came from (0 none, 1 uploaded, 2 built in), the built-in one.
static u32 stamp;
static const u8 *program;
static span program_length;
static u8 program_from;
static const u8 *built_in;
static span built_in_length;

// The host stopped the program; what the frames read since the last poll said (GO_ON, HALT, RESTART).
static u8 stopped;
static u8 outcome;

// How many of the frame start's bytes the input has matched.
static u8 matched;
static const u8 start_bytes[4] = {CHIPSHARP_LIVE_START0, CHIPSHARP_LIVE_START1, CHIPSHARP_LIVE_START2,
                                  CHIPSHARP_LIVE_START3};

// The program's input: a ring of CONSOLE_BYTES, head - tail waiting.
static u8 console_bytes[CONSOLE_BYTES];
static u8 console_head;
static u8 console_tail;

OUT_OF_LINE static u32 get32(const u8 *at)
{
    return (u32)at[0] | ((u32)at[1] << 8) | ((u32)at[2] << 16) | ((u32)at[3] << 24);
}

OUT_OF_LINE static void put32(u8 *at, u32 value)
{
    at[0] = (u8)value;
    at[1] = (u8)(value >> 8);
    at[2] = (u8)(value >> 16);
    at[3] = (u8)(value >> 24);
}

// CRC-32 (IEEE 802.3: reflected, polynomial 0xEDB88320, from and to all ones, as zlib's crc32), a bit at a time: no
// table, which would take 1 KB of flash (or RAM).
static u32 crc_add(u32 crc, const u8 *bytes, u16 count)
{
    while (count-- != 0)
    {
        u8 bit;
        crc ^= *bytes++;
        for (bit = 0; bit < 8; bit++)
        {
            crc = (crc >> 1) ^ (0xEDB88320ul & (0ul - (crc & 1ul)));
        }
    }

    return crc;
}

// ---- Answers ------------------------------------------------------------------------------------------------------

OUT_OF_LINE static void send(u8 type, u8 seq, const u8 *payload, u16 length)
{
    u8 head[8];
    u8 tail[4];
    head[0] = CHIPSHARP_LIVE_START0;
    head[1] = CHIPSHARP_LIVE_START1;
    head[2] = CHIPSHARP_LIVE_START2;
    head[3] = CHIPSHARP_LIVE_START3;
    head[4] = type;
    head[5] = seq;
    head[6] = (u8)length;
    head[7] = (u8)(length >> 8);
    put32(tail, ~crc_add(crc_add(0xFFFFFFFFul, head + 4, 4), payload, length));
    chipsharp_console_write((const char *)head, 8);
    if (length != 0)
    {
        chipsharp_console_write((const char *)payload, length);
    }

    chipsharp_console_write((const char *)tail, 4);
}

static void ack(u8 seq)
{
    send(CHIPSHARP_LIVE_ACK, seq, 0, 0);
}

static void ack_number(u8 seq, u32 number)
{
    u8 payload[4];
    put32(payload, number);
    send(CHIPSHARP_LIVE_ACK, seq, payload, 4);
}

static void nak(u8 seq, u8 reason, u32 number)
{
    u8 payload[5];
    payload[0] = reason;
    put32(payload + 1, number);
    send(CHIPSHARP_LIVE_NAK, seq, payload, 5);
}

static void info(u8 seq)
{
    u8 payload[24];
    u8 i;
    for (i = 0; i < 24; i++)
    {
        payload[i] = 0;
    }

    payload[0] = CHIPSHARP_LIVE_PROTOCOL;
    payload[1] = chipsharp_live_store.kind;
    payload[2] = (u8)chipsharp_live_store.chunk;
    payload[3] = (u8)(chipsharp_live_store.chunk >> 8);
    put32(payload + 4, chipsharp_live_capacity());
    put32(payload + 8, chipsharp_live_abi());
    if (program != 0)
    {
        payload[12] = stopped ? 2 : 1;
        payload[13] = program_from;
        put32(payload + 16, program_length);
        put32(payload + 20, get32(program + CHIPSHARP_LIVE_HEADER_CRC));
    }

    send(CHIPSHARP_LIVE_INFO, seq, payload, 24);
}

// ---- The store ------------------------------------------------------------------------------------------------------

// count bytes from slot offset offset on: those still in the hold (an upload's, before run writes it) from there, the
// others from the store.
static void slot_read(u8 slot, span offset, u8 *bytes, u16 count, u8 from_hold)
{
    while (count != 0 && from_hold && offset < chipsharp_live_store.hold)
    {
        *bytes++ = chipsharp_live_hold[offset++];
        count--;
    }

    if (count != 0)
    {
        chipsharp_live_store_read(slot, offset, bytes, count);
    }
}

// The CRC-32 of the image's bytes after its header, length bytes in all, in the slot (or the hold).
static u32 image_crc(u8 slot, span length, u8 from_hold)
{
    u8 block[16];
    u32 crc = 0xFFFFFFFFul;
    span offset = CHIPSHARP_LIVE_HEADER;
    while (offset < length)
    {
        u16 count = length - offset < sizeof block ? (u16)(length - offset) : (u16)sizeof block;
        slot_read(slot, CHIPSHARP_LIVE_SLOT_HEADER + offset, block, count, from_hold);
        crc = crc_add(crc, block, count);
        offset += count;
    }

    return ~crc;
}

// 0 when the slot holds a program for this firmware: its slot header's stamp, a length the chip takes, the image's
// magic and length, its CRC; then *length and *made are the slot's.
static u8 check_slot(u8 slot, span *length, u32 *made)
{
    u8 header[CHIPSHARP_LIVE_SLOT_HEADER + CHIPSHARP_LIVE_HEADER];
    chipsharp_live_store_read(slot, 0, header, sizeof header);
    u32 whole = get32(header + 4);
    *made = get32(header + 8);
    if (get32(header) != stamp || whole < CHIPSHARP_LIVE_HEADER || whole > chipsharp_live_capacity())
    {
        return 1;
    }

    *length = (span)whole;

    const u8 *image = header + CHIPSHARP_LIVE_SLOT_HEADER;
    if (image[0] != 'C' || image[1] != 'S' || image[2] != 'B' || image[3] != 'C'
        || get32(image + CHIPSHARP_LIVE_HEADER_LENGTH) != *length)
    {
        return 1;
    }

    return image_crc(slot, *length, 0) == get32(image + CHIPSHARP_LIVE_HEADER_CRC) ? 0 : 1;
}

// Puts a byte of the upload at slot offset offset: in the hold, or the unit, which is programmed once full. 0 when
// done, else the nak's reason.
static u8 put_byte(span offset, u8 value)
{
    if (offset < chipsharp_live_store.hold)
    {
        chipsharp_live_hold[offset] = value;
        return 0;
    }

    chipsharp_live_unit[unit_fill++] = value;
    if (unit_fill < chipsharp_live_store.unit)
    {
        return 0;
    }

    unit_fill = 0;
    unit_offset += chipsharp_live_store.unit;
    return chipsharp_live_store_program(staging, unit_offset - chipsharp_live_store.unit, chipsharp_live_unit)
        ? CHIPSHARP_LIVE_NAK_STORE
        : 0;
}

// ---- Commands -------------------------------------------------------------------------------------------------------

static void begin(u8 seq, const u8 *payload, u16 length)
{
    u16 i;
    if (length != 4)
    {
        nak(seq, CHIPSHARP_LIVE_NAK_SIZE, 4);
        return;
    }

    u32 image = get32(payload);
    phase = IDLE;
    if (image > chipsharp_live_capacity())
    {
        nak(seq, CHIPSHARP_LIVE_NAK_TOO_BIG, chipsharp_live_capacity());
        return;
    }

    if (image < CHIPSHARP_LIVE_HEADER)
    {
        nak(seq, CHIPSHARP_LIVE_NAK_LENGTH, image);
        return;
    }

    staging = active == 0 ? 1 : 0;
    if (chipsharp_live_store_clear(staging))
    {
        nak(seq, CHIPSHARP_LIVE_NAK_STORE, 0);
        return;
    }

    for (i = 0; i < chipsharp_live_store.hold; i++)
    {
        chipsharp_live_hold[i] = 0xFF;
    }

    generation = 1;
    if (active != NONE)
    {
        u8 header[CHIPSHARP_LIVE_SLOT_HEADER];
        chipsharp_live_store_read(active, 0, header, sizeof header);
        generation = get32(header + 8) + 1;
    }

    put32(chipsharp_live_hold, stamp);
    put32(chipsharp_live_hold + 4, image);
    put32(chipsharp_live_hold + 8, generation);
    upload_length = (span)image;
    received = 0;
    last_count = 0;
    unit_offset = chipsharp_live_store.hold;
    unit_fill = 0;
    phase = RECEIVING;
    ack(seq);
}

static void write_bytes(u8 seq, const u8 *payload, u16 length)
{
    u16 i;
    if (phase != RECEIVING)
    {
        nak(seq, CHIPSHARP_LIVE_NAK_ORDER, 0);
        return;
    }

    if (length < 4)
    {
        nak(seq, CHIPSHARP_LIVE_NAK_SIZE, chipsharp_live_store.chunk);
        return;
    }

    u32 at = get32(payload);
    span offset = (span)at;
    u16 count = length - 4;
    if (last_count != 0 && at == last_offset && count == last_count)
    {
        ack_number(seq, received); // the write before again: its answer was lost
        return;
    }

    if (at != received || count > upload_length - received)
    {
        nak(seq, CHIPSHARP_LIVE_NAK_OFFSET, received);
        return;
    }

    for (i = 0; i < count; i++)
    {
        if (put_byte(CHIPSHARP_LIVE_SLOT_HEADER + offset + i, payload[4 + i]) != 0)
        {
            phase = IDLE;
            nak(seq, CHIPSHARP_LIVE_NAK_STORE, CHIPSHARP_LIVE_SLOT_HEADER + offset + i);
            return;
        }
    }

    received += count;
    last_offset = offset;
    last_count = count;
    ack_number(seq, received);
}

static u16 read16(span offset)
{
    u8 bytes[2];
    chipsharp_live_read(offset, bytes, 2);
    return (u16)(bytes[0] | ((u16)bytes[1] << 8));
}

static u32 read32(span offset)
{
    u8 bytes[4];
    chipsharp_live_read(offset, bytes, 4);
    return get32(bytes);
}

// The info block's field number field: a u16 in a SMALL (narrow) image, else a u32.
static u32 info_field(u8 narrow, u8 field)
{
    return narrow ? read16(CHIPSHARP_LIVE_HEADER + 2u * field) : read32(CHIPSHARP_LIVE_HEADER + 4u * field);
}

// 0 when the firmware can run the verified upload (length bytes) as far as the loader can tell: a format version it
// reads, with an info block; the firmware's ABI or an earlier one (the stable lists only grow at their ends, so an
// index of an earlier version means what it meant then); every external in the ABI, and (unless the firmware's ABI is
// 0) in the firmware with the image's signature. Else the refusal's number.
static u32 compatible(span length)
{
    u16 i;
    u16 version = read16(CHIPSHARP_LIVE_HEADER_VERSION);
    u8 narrow = (read16(CHIPSHARP_LIVE_HEADER_FLAGS) & CHIPSHARP_LIVE_FLAG_SMALL) != 0;
    span at = CHIPSHARP_LIVE_HEADER + (narrow ? 2u * CHIPSHARP_LIVE_INFO_FIELDS : 4u * CHIPSHARP_LIVE_INFO_FIELDS);
    u32 format = CHIPSHARP_LIVE_REFUSED_FORMAT | ((u32)version << 16);
    if (version != CHIPSHARP_LIVE_FORMAT || length < at)
    {
        return format;
    }

    u32 abi = info_field(narrow, CHIPSHARP_LIVE_INFO_ABI);
    u32 firmware = chipsharp_live_abi();
    if (firmware != 0 && (abi > firmware || abi == 0))
    {
        return CHIPSHARP_LIVE_REFUSED_ABI | (abi << 16);
    }

    // the externals' table, after the methods' (6 or 12 bytes an entry, the externals' 6: shifts and adds, as an
    // 8-bit chip multiplies 32 bits with a library's function), inside the image
    u32 methods = info_field(narrow, CHIPSHARP_LIVE_INFO_METHOD_COUNT);
    u32 count = info_field(narrow, CHIPSHARP_LIVE_INFO_EXTERNAL_COUNT);
    if (methods > length || count > length)
    {
        return format;
    }

    at += (span)(narrow ? (methods << 2) + (methods << 1) : (methods << 3) + (methods << 2));
    if ((u32)at + (count << 2) + (count << 1) > length)
    {
        return format;
    }

    for (i = 0; i < (u16)count; i++, at += CHIPSHARP_LIVE_EXTERNAL_SIZE)
    {
        span entry = at;
        u16 index = read16(entry);
        if (index == CHIPSHARP_LIVE_NOT_IN_ABI)
        {
            return CHIPSHARP_LIVE_REFUSED_EXTERNAL | ((u32)i << 16);
        }

        if (firmware == 0)
        {
            continue;
        }

        u32 signature = chipsharp_live_signature(index);
        if (signature == CHIPSHARP_LIVE_NO_EXTERNAL)
        {
            return CHIPSHARP_LIVE_REFUSED_MISSING | ((u32)index << 16);
        }

        if (read32(entry + 2) != signature)
        {
            return CHIPSHARP_LIVE_REFUSED_SIGNATURE | ((u32)index << 16);
        }
    }

    return 0;
}

static void verify(u8 seq)
{
    if (phase != RECEIVING || received != upload_length)
    {
        nak(seq, CHIPSHARP_LIVE_NAK_ORDER, received);
        return;
    }

    // what the last unit has, the rest of it erased bytes
    if (unit_fill != 0)
    {
        while (unit_fill < chipsharp_live_store.unit)
        {
            chipsharp_live_unit[unit_fill++] = 0xFF;
        }

        unit_fill = 0;
        if (chipsharp_live_store_program(staging, unit_offset, chipsharp_live_unit))
        {
            phase = IDLE;
            nak(seq, CHIPSHARP_LIVE_NAK_STORE, unit_offset);
            return;
        }

        unit_offset += chipsharp_live_store.unit;
    }

    phase = IDLE;
    const u8 *image = chipsharp_live_hold + CHIPSHARP_LIVE_SLOT_HEADER;
    if (image[0] != 'C' || image[1] != 'S' || image[2] != 'B' || image[3] != 'C')
    {
        nak(seq, CHIPSHARP_LIVE_NAK_MAGIC, 0);
        return;
    }

    u32 length = get32(image + CHIPSHARP_LIVE_HEADER_LENGTH);
    if (length != upload_length)
    {
        nak(seq, CHIPSHARP_LIVE_NAK_LENGTH, length);
        return;
    }

    u32 crc = image_crc(staging, upload_length, 1);
    if (crc != get32(image + CHIPSHARP_LIVE_HEADER_CRC))
    {
        nak(seq, CHIPSHARP_LIVE_NAK_CRC, crc);
        return;
    }

    phase = VERIFIED;
    u32 refused = compatible(upload_length);
    if (refused == 0)
    {
        refused = chipsharp_live_accepts(upload_length);
    }

    if (refused != 0)
    {
        phase = IDLE;
        nak(seq, CHIPSHARP_LIVE_NAK_REFUSED, refused);
        return;
    }

    ack(seq);
}

// Run: the upload verified goes into its slot for good (its hold bytes written, the old slot cleared) and starts; with
// none, the program there is starts again.
static void run(u8 seq)
{
    u16 offset;
    if (phase == VERIFIED)
    {
        for (offset = 0; offset < chipsharp_live_store.hold; offset += chipsharp_live_store.unit)
        {
            if (chipsharp_live_store_program(staging, offset, chipsharp_live_hold + offset))
            {
                nak(seq, CHIPSHARP_LIVE_NAK_STORE, offset);
                return;
            }
        }

        // the new slot is whole; the old one goes (if this does not happen, start-up takes the later generation)
        if (active != NONE)
        {
            chipsharp_live_store_clear(active);
        }

        active = staging;
        staging = NONE;
        phase = IDLE;
        program_length = upload_length;
        program = chipsharp_live_store_map(active, program_length);
        program_from = 1;
    }
    else if (program == 0)
    {
        nak(seq, CHIPSHARP_LIVE_NAK_NOTHING, 0);
        return;
    }

    stopped = 0;
    outcome = CHIPSHARP_LIVE_RESTART;
    ack(seq);
}

// ---- Frames ---------------------------------------------------------------------------------------------------------

// The next byte of a frame, waiting for it as long as TIMEOUT_TICKS; -1 when none came (an int: a byte or -1 needs no
// more, and an 8-bit chip handles 32 bits in many instructions).
static int frame_byte(void)
{
    u16 ticks = TIMEOUT_TICKS;
    for (;;)
    {
        int value = (int)chipsharp_live_receive();
        if (value >= 0 || ticks-- == 0)
        {
            return value;
        }

        chipsharp_live_tick();
    }
}

// A frame whose start the input just matched: the rest of it, its CRC, then the command. A frame that stops coming
// is dropped (the host sends it again when no answer comes).
OUT_OF_LINE static void frame(void)
{
    u8 head[4];
    u8 tail[4];
    u8 i;
    u16 at;
    for (i = 0; i < 4; i++)
    {
        int value = frame_byte();
        if (value < 0)
        {
            return;
        }

        head[i] = (u8)value;
    }

    u8 type = head[0];
    u8 seq = head[1];
    u16 length = (u16)(head[2] | ((u16)head[3] << 8));
    u16 room = chipsharp_live_store.chunk + 4;
    // the payload (dropped when it is longer than the loader takes), then the CRC
    for (at = 0; at != length; at++)
    {
        int value = frame_byte();
        if (value < 0)
        {
            return;
        }

        if (length <= room)
        {
            chipsharp_live_frame[at] = (u8)value;
        }
    }

    for (i = 0; i < 4; i++)
    {
        int value = frame_byte();
        if (value < 0)
        {
            return;
        }

        tail[i] = (u8)value;
    }

    if (length > room)
    {
        nak(seq, CHIPSHARP_LIVE_NAK_SIZE, chipsharp_live_store.chunk);
        return;
    }

    if (~crc_add(crc_add(0xFFFFFFFFul, head, 4), chipsharp_live_frame, length) != get32(tail))
    {
        nak(seq, CHIPSHARP_LIVE_NAK_FRAME, 0);
        return;
    }

    switch (type)
    {
    case CHIPSHARP_LIVE_HELLO:
        info(seq);
        break;
    case CHIPSHARP_LIVE_BEGIN:
        begin(seq, chipsharp_live_frame, length);
        break;
    case CHIPSHARP_LIVE_WRITE:
        write_bytes(seq, chipsharp_live_frame, length);
        break;
    case CHIPSHARP_LIVE_VERIFY:
        verify(seq);
        break;
    case CHIPSHARP_LIVE_RUN:
        run(seq);
        break;
    case CHIPSHARP_LIVE_STOP:
        stopped = 1;
        if (outcome != CHIPSHARP_LIVE_RESTART)
        {
            outcome = CHIPSHARP_LIVE_HALT;
        }

        ack(seq);
        break;
    default:
        nak(seq, CHIPSHARP_LIVE_NAK_COMMAND, type);
        break;
    }
}

// A byte of the input for the program, when its ring has room (as a UART's buffer, it drops what it cannot keep).
static void keep(u8 value)
{
    if ((u8)(console_head - console_tail) < CONSOLE_BYTES)
    {
        console_bytes[console_head % CONSOLE_BYTES] = value;
        console_head++;
    }
}

// Reads all the input there is: frames are the loader's, the rest the program's.
static void drain(void)
{
    for (;;)
    {
        int value = (int)chipsharp_live_receive();
        u8 i;
        if (value < 0)
        {
            return;
        }

        if ((u8)value == start_bytes[matched])
        {
            if (++matched == 4)
            {
                matched = 0;
                frame();
            }

            continue;
        }

        // not a frame after all: what matched is the program's, and this byte, unless a start begins with it
        for (i = 0; i < matched; i++)
        {
            keep(start_bytes[i]);
        }

        matched = 0;
        if ((u8)value == CHIPSHARP_LIVE_START0)
        {
            matched = 1;
        }
        else
        {
            keep((u8)value);
        }
    }
}

// ---- For the VM -----------------------------------------------------------------------------------------------------

void chipsharp_live_start(const chipsharp_u8 *built_in_program, chipsharp_u32 length, chipsharp_u32 firmware_stamp)
{
    span lengths[2];
    u32 made[2];
    u8 valid0;
    u8 valid1;
    stamp = firmware_stamp;
    built_in = built_in_program;
    built_in_length = built_in_program == 0 ? 0 : (span)length;
    valid0 = check_slot(0, &lengths[0], &made[0]) == 0;
    valid1 = check_slot(1, &lengths[1], &made[1]) == 0;
    active = NONE;
    if (valid0 && valid1)
    {
        active = (u32)(made[1] - made[0]) < 0x80000000ul ? 1 : 0;
    }
    else if (valid0 || valid1)
    {
        active = valid0 ? 0 : 1;
    }

    if (active != NONE)
    {
        program_length = lengths[active];
        program = chipsharp_live_store_map(active, program_length);
        program_from = 1;
    }
    else if (built_in != 0)
    {
        program = built_in;
        program_length = built_in_length;
        program_from = 2;
    }

    // the console's input from now on, so that the host's first frame is not lost
    drain();
    outcome = CHIPSHARP_LIVE_GO_ON;
}

const chipsharp_u8 *chipsharp_live_program(chipsharp_u32 *length)
{
    *length = program == 0 ? 0 : program_length;
    return program;
}

chipsharp_u8 chipsharp_live_poll(void)
{
    drain();
    u8 result = outcome;
    outcome = CHIPSHARP_LIVE_GO_ON;
    return result == CHIPSHARP_LIVE_GO_ON && stopped ? CHIPSHARP_LIVE_HALT : result;
}

chipsharp_u8 chipsharp_live_wait(void)
{
    for (;;)
    {
        if (chipsharp_live_poll() == CHIPSHARP_LIVE_RESTART && program != 0)
        {
            return CHIPSHARP_LIVE_RESTART;
        }
    }
}

chipsharp_i32 chipsharp_live_console_byte(void)
{
    if (console_head == console_tail)
    {
        drain();
        if (console_head == console_tail)
        {
            return -1;
        }
    }

    return console_bytes[console_tail++ % CONSOLE_BYTES];
}

chipsharp_u8 chipsharp_live_console_waiting(void)
{
    if (console_head == console_tail)
    {
        drain();
    }

    return console_head != console_tail;
}

void chipsharp_live_read(chipsharp_u32 offset, chipsharp_u8 *bytes, chipsharp_u16 count)
{
    slot_read(staging, (span)(CHIPSHARP_LIVE_SLOT_HEADER + offset), bytes, count, 1);
}

//@module defaults
// The VM's hooks, for a VM that does not define them: ABI 0, every image taken, no external. Weak with clang; with SDCC
// a module of its own, which the VM's definitions take the place of.
#if defined(__SDCC)
#define WEAK
#else
#define WEAK __attribute__((weak))
#endif

WEAK chipsharp_u32 chipsharp_live_abi(void)
{
    return 0;
}

WEAK chipsharp_u32 chipsharp_live_signature(chipsharp_u16 index)
{
    (void)index;
    return CHIPSHARP_LIVE_NO_EXTERNAL;
}

WEAK chipsharp_u32 chipsharp_live_accepts(chipsharp_u32 length)
{
    (void)length;
    return 0;
}
