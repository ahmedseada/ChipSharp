// ChipSharp runtime, shared by the chips whose console is their own USB port: a MIDI cable each way beside the console
// (ChipSharp.Hardware's UsbMidi). Only the build of a program that uses it has this file (chipsharp_usb_midi.h). Not yet
// tried on a real board.
//
// Include-free, like every chipsharp_*.c file. Written from the USB Device Class Definition for MIDI Devices, release 1.0
// ("MIDI 1.0" below; https://www.usb.org/sites/default/files/midi10.pdf); the descriptors are the runtime's
// (UsbClassDevice.cs, which cites each).
//
// What goes over its two bulk endpoints is events of 4 bytes (section 4): the cable (this device has cable 0 alone) and
// what the message is (the Code Index Number: Table 4-1), then the message's bytes, 0 where it has fewer than three.
// A channel message's number is its status byte's high four bits, 8 to 14.
//
//   to the PC    16 messages wait at most, and go three to a packet: 12 bytes in an endpoint of 16, so that each packet
//                is a short one, which ends the PC's read, and none ever needs an empty one after it. A message for which
//                there is no room waits for it, LIMIT at most; then the PC takes nothing (its driver is not reading) and
//                messages are dropped, until it takes some again
//   from the PC  a packet is taken only while there is room for all it can hold, else the PC is NAKed: none is lost.
//                It may send anything: only whole events of cable 0 whose number is the status byte's and whose data
//                bytes have bit 7 clear are kept, as channel messages; the rest (system messages, System Exclusive, other
//                cables, a last piece shorter than 4 bytes) is skipped
//
// When the program ends, All Notes Off (controller 123) goes to each channel it started a note on: a note that hangs
// would sound for as long as the board is plugged in.

typedef unsigned char u8;
typedef unsigned short u16;
typedef unsigned int u32;

// chipsharp_usb_class.c's, the driver's and the chip's
void chipsharp_usb_class_ready(u32 pipe);
void chipsharp_usb_poll(void);
u32 chipsharp_usb_mask(void);
void chipsharp_usb_unmask(u32 state);
u32 chipsharp_usb_microseconds(void);

#define PIPE_MIDI 1u
#define NO_PACKET 0xffffffffu

#define EVENTS 16u // that wait, each way: a power of two
#define EVENTS_TO_PC 3u  // in a packet
#define EVENTS_FROM_PC 4u // at most, in a packet of 16 bytes
#define NOTE_ON 9u
#define PITCH_BEND 14u
#define ALL_NOTES_OFF 0x7bb0u // Control Change, controller 123, value 0, as a message
#define LIMIT 100000u // microseconds the PC may take nothing before the program goes on (the console's SEND_LIMIT)

typedef struct
{
    u32 messages[EVENTS];
    u32 first, count;
} Queue;

static Queue to_pc, from_pc;
static volatile u8 configured;
static volatile u8 stuck; // the PC took nothing for LIMIT: the program does not wait again until it takes some
static u16 played;        // the channels a note was started on, a bit each

static void add(Queue *queue, u32 message)
{
    queue->messages[(queue->first + queue->count) % EVENTS] = message;
    queue->count++;
}

static u32 next(Queue *queue)
{
    u32 message = queue->messages[queue->first];
    queue->first = (queue->first + 1u) % EVENTS;
    queue->count--;
    return message;
}

// SET_CONFIGURATION (on is its value) and a bus reset (0): nothing waits, either way.
void chipsharp_usb_midi_configured(u32 on)
{
    to_pc.count = 0;
    from_pc.count = 0;
    stuck = 0;
    played = 0;
    configured = (u8)on;
}

// The bulk IN endpoint is free: its next packet.
u32 chipsharp_usb_midi_take(volatile u8 *to)
{
    u32 bytes = 0;
    stuck = 0;
    while (to_pc.count != 0 && bytes < 4u * EVENTS_TO_PC)
    {
        u32 message = next(&to_pc);
        to[bytes] = (u8)(message >> 4 & 15u); // cable 0, and the Code Index Number
        to[bytes + 1u] = (u8)message;
        to[bytes + 2u] = (u8)(message >> 8);
        to[bytes + 3u] = (u8)(message >> 16);
        bytes += 4u;
    }

    return bytes != 0 ? bytes : NO_PACKET;
}

int chipsharp_usb_midi_room(void)
{
    return from_pc.count <= EVENTS - EVENTS_FROM_PC;
}

// A packet of the bulk OUT endpoint: count bytes, at most 16, which there is room for.
void chipsharp_usb_midi_put(const volatile u8 *from, u32 count)
{
    for (u32 at = 0; at + 4u <= count && from_pc.count < EVENTS; at += 4u)
    {
        u32 number = from[at]; // the cable in bits 4-7: 0
        u32 status = from[at + 1u];
        u32 first = from[at + 2u];
        u32 second = from[at + 3u];
        if (number >= 8u && number <= PITCH_BEND && status >> 4 == number && (first | second) < 128u)
        {
            add(&from_pc, status | first << 8 | second << 16);
        }
    }
}

// The program ended: what still waits goes no more, then every channel it played on falls silent.
void chipsharp_usb_midi_release(void)
{
    u32 state = chipsharp_usb_mask();
    if (configured && played != 0)
    {
        to_pc.count = 0;
        for (u32 channel = 0; channel < 16u; channel++)
        {
            if ((played >> channel & 1u) != 0)
            {
                add(&to_pc, ALL_NOTES_OFF | channel);
            }
        }

        played = 0;
        chipsharp_usb_class_ready(PIPE_MIDI);
    }

    chipsharp_usb_unmask(state);
}

// ---- The hardware contract's functions (chipsharp_hardware.h, which says what each does; ChipSharp.Library has checked
// the message) ---------------------------------------------------------------------------------------------------------

void ChipSharp_Runtime_UsbMidiSend(int message)
{
    u32 since = chipsharp_usb_microseconds();
    for (;;)
    {
        u32 state = chipsharp_usb_mask();
        if (configured && to_pc.count == EVENTS)
        {
            chipsharp_usb_poll(); // no interrupt may come at all while the PC takes nothing
        }

        if (!configured || to_pc.count < EVENTS || stuck || chipsharp_usb_microseconds() - since > LIMIT)
        {
            if (configured && to_pc.count < EVENTS)
            {
                add(&to_pc, (u32)message);
                played |= ((u32)message >> 4 & 15u) == NOTE_ON ? (u16)(1u << ((u32)message & 15u)) : 0;
                chipsharp_usb_class_ready(PIPE_MIDI);
            }
            else
            {
                stuck = configured;
            }

            chipsharp_usb_unmask(state);
            return;
        }

        chipsharp_usb_unmask(state);
    }
}

int ChipSharp_Runtime_UsbMidiRead(void)
{
    u32 state = chipsharp_usb_mask();
    int message = -1;
    if (from_pc.count != 0)
    {
        message = (int)next(&from_pc);
        chipsharp_usb_class_ready(PIPE_MIDI); // room for a packet, perhaps
    }

    chipsharp_usb_unmask(state);
    return message;
}

int ChipSharp_Runtime_UsbMidiConnected(void)
{
    return configured != 0;
}
