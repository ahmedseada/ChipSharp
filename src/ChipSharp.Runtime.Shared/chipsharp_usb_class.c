// ChipSharp runtime, shared by the chips whose console is their own USB port: the other device classes a program has
// beside that console, in one composite device (ChipSharp.Hardware's UsbKeyboard, UsbMouse, UsbGamepad, UsbMidi and
// UsbDisk). Only the build of a program that uses one has this file (chipsharp_usb_class.h). Not yet tried on a real board.
//
// Include-free, like every chipsharp_*.c file. It stands between three others:
//
//   chipsharp_usb_cdc.c          endpoint 0 and the console: each SETUP packet comes here first (chipsharp_usb_class_setup),
//                                and what is not for a class's interface goes on to the console's code, as before
//   the controller's driver      (chipsharp_rp2_usb.c, chipsharp_dwc2_usb.c, stm32f103_usb.c, nrf52840_usb.c) moves the
//                                packets of the classes' "pipes", each a function's IN endpoint, OUT endpoint or both
//   the classes' own files       chipsharp_usb_hid.c, chipsharp_usb_midi.c and chipsharp_usb_disk.c, whose signs are their
//                                headers of the same names
//
// The pipes are numbered as chipsharp_usb_class_endpoints lists them (the runtime writes it for the target:
// chipsharp_usb_class_descriptors.c): 0 HID, 1 MIDI, 2 the drive. This file says what each does next, as each driver does
// for the console's: an IN packet as soon as the class has one and the endpoint is free, an OUT packet only while the
// class has room for it (the PC is NAKed meanwhile), a STALL when the PC sets the endpoint's halt or the class asks for
// one. A class that has something new for its pipe says so (chipsharp_usb_class_ready). All of it runs with the runtime's
// interrupts masked, or in the USB interrupt.

typedef unsigned char u8;
typedef unsigned int u32;

// Written for the target (chipsharp_usb_class_descriptors.c)
extern const u8 chipsharp_usb_class_interfaces[];

extern const u8 chipsharp_usb_class_endpoints[]; // 4 bytes a pipe: the IN endpoint, the OUT one, the type, the packet

// The controller's driver: a pipe's endpoints on, each at DATA0 with nothing to send or take, or off; where the bytes of
// its next IN packet go; that packet of count bytes sent; the PC's next OUT packet taken; the IN endpoint's (in) or the
// OUT endpoint's STALL on, or off: at DATA0 again (USB 2.0 9.4.5), with nothing to send or take
void chipsharp_usb_pipe_open(u32 pipe, u32 on);
volatile u8 *chipsharp_usb_pipe_buffer(u32 pipe);
void chipsharp_usb_pipe_send(u32 pipe, u32 count);
void chipsharp_usb_pipe_receive(u32 pipe);
void chipsharp_usb_pipe_stall(u32 pipe, u32 in, u32 on);

#define PIPES 3u
#define PIPE_HID 0u
#define PIPE_MIDI 1u
#define PIPE_DISK 2u
#define PIPE_IN(p) chipsharp_usb_class_endpoints[4u * (p)]
#define PIPE_OUT(p) chipsharp_usb_class_endpoints[4u * (p) + 1u]
#define PIPE_PACKET(p) chipsharp_usb_class_endpoints[4u * (p) + 3u]

// What a class answers for its next IN packet beside a packet's length, and for its next OUT packet
#define NO_PACKET 0xffffffffu
#define STALL_NOW 0xfffffffeu
#define ROOM_NONE 0
#define ROOM_STALL 2

#define RECIPIENT_MASK 0x1fu
#define RECIPIENT_INTERFACE 1u

#if __has_include("chipsharp_usb_hid.h")
#define HID 1
int chipsharp_usb_hid_setup(const u8 *setup, const u8 **data, u32 *length, u8 **receive);
void chipsharp_usb_hid_received(u32 count);
void chipsharp_usb_hid_configured(u32 on);
u32 chipsharp_usb_hid_take(volatile u8 *to);
void chipsharp_usb_hid_again(void);
void chipsharp_usb_hid_release(void);
#else
#define HID 0
#endif

#if __has_include("chipsharp_usb_midi.h")
#define MIDI 1
void chipsharp_usb_midi_configured(u32 on);
u32 chipsharp_usb_midi_take(volatile u8 *to);
int chipsharp_usb_midi_room(void);
void chipsharp_usb_midi_put(const volatile u8 *from, u32 count);
void chipsharp_usb_midi_release(void);
#else
#define MIDI 0
#endif

#if __has_include("chipsharp_usb_disk.h")
#define DISK 1
int chipsharp_usb_disk_setup(const u8 *setup, const u8 **data, u32 *length);
void chipsharp_usb_disk_configured(u32 on);
u32 chipsharp_usb_disk_take(volatile u8 *to);
int chipsharp_usb_disk_room(void);
void chipsharp_usb_disk_put(const volatile u8 *from, u32 count);
void chipsharp_usb_disk_again(void);
void chipsharp_usb_disk_release(void);
#else
#define DISK 0
#endif

// The interface whose request's data stage is under way, + 1; 0 for none of the classes'
static u8 receiving;

static struct
{
    u8 in_busy, in_halted, out_armed, out_halted;
} pipes[PIPES];

static u8 open;

// ---- Requests ------------------------------------------------------------------------------------------------------

// A SETUP packet, before the console's code sees it: what endpoint 0 does (chipsharp_usb_setup's answers), or -1 when it
// is not a request to one of the classes' interfaces. wIndex is the interface (USB 2.0 9.3.4), compared whole.
int chipsharp_usb_class_setup(const u8 *setup, const u8 **data, u32 *length, u8 **receive)
{
    u32 interface = (u32)setup[4] | (u32)setup[5] << 8;
    receiving = 0;
    if ((setup[0] & RECIPIENT_MASK) != RECIPIENT_INTERFACE)
    {
        return -1;
    }

#if HID
    if (interface == chipsharp_usb_class_interfaces[PIPE_HID])
    {
        receiving = PIPE_HID + 1u;
        return chipsharp_usb_hid_setup(setup, data, length, receive);
    }
#endif
#if DISK
    if (interface == chipsharp_usb_class_interfaces[PIPE_DISK])
    {
        return chipsharp_usb_disk_setup(setup, data, length); // none with data from the PC
    }
#endif

    return -1;
}

// The data stage of a request a class took has come: count bytes, at most the *length it gave.
void chipsharp_usb_class_received(u32 count)
{
    u32 from = receiving;
    receiving = 0;
#if HID
    if (from == PIPE_HID + 1u)
    {
        chipsharp_usb_hid_received(count);
    }
#endif
    (void)from;
    (void)count;
}

// SET_CONFIGURATION (on is its value) and a bus reset (0): each class as at start-up, before the driver sets its
// endpoints up.
void chipsharp_usb_class_configured(u32 on)
{
    receiving = 0;
    open = 0; // until the driver opens the pipes
#if HID
    chipsharp_usb_hid_configured(on);
#endif
#if MIDI
    chipsharp_usb_midi_configured(on);
#endif
#if DISK
    chipsharp_usb_disk_configured(on);
#endif
    (void)on;
}

// ---- The pipes -----------------------------------------------------------------------------------------------------

// The next packet of pipe's IN endpoint, which is free, copied to the controller's buffer (byte by byte, as
// chipsharp_usb_tx_take): how many bytes, at most the endpoint's packet, or NO_PACKET, or STALL_NOW: the endpoint halts.
static u32 take(u32 pipe, volatile u8 *to)
{
#if HID
    if (pipe == PIPE_HID)
    {
        return chipsharp_usb_hid_take(to);
    }
#endif
#if MIDI
    if (pipe == PIPE_MIDI)
    {
        return chipsharp_usb_midi_take(to);
    }
#endif
#if DISK
    if (pipe == PIPE_DISK)
    {
        return chipsharp_usb_disk_take(to);
    }
#endif
    (void)pipe;
    (void)to;
    return NO_PACKET;
}

// Whether pipe's OUT endpoint may take a packet now, or ROOM_STALL: the endpoint halts.
static int room(u32 pipe)
{
#if MIDI
    if (pipe == PIPE_MIDI)
    {
        return chipsharp_usb_midi_room();
    }
#endif
#if DISK
    if (pipe == PIPE_DISK)
    {
        return chipsharp_usb_disk_room();
    }
#endif
    (void)pipe;
    return ROOM_NONE;
}

// A packet of pipe's OUT endpoint: count bytes, at most the endpoint's packet.
static void put(u32 pipe, const volatile u8 *from, u32 count)
{
#if MIDI
    if (pipe == PIPE_MIDI)
    {
        chipsharp_usb_midi_put(from, count);
    }
#endif
#if DISK
    if (pipe == PIPE_DISK)
    {
        chipsharp_usb_disk_put(from, count);
    }
#endif
    (void)pipe;
    (void)from;
    (void)count;
}

// The PC cleared pipe's IN endpoint's halt: a packet that waited there (waited) is gone.
static void cleared(u32 pipe, u32 waited)
{
#if HID
    if (pipe == PIPE_HID)
    {
        chipsharp_usb_hid_again();
    }
#endif
#if DISK
    if (pipe == PIPE_DISK && waited)
    {
        chipsharp_usb_disk_again();
    }
#endif
    (void)pipe;
    (void)waited;
}

// A class has something new for its pipe: a packet to send, room for one, or a STALL.
void chipsharp_usb_class_ready(u32 pipe)
{
    if (open && PIPE_IN(pipe) != 0 && !pipes[pipe].in_busy && !pipes[pipe].in_halted)
    {
        u32 count = take(pipe, chipsharp_usb_pipe_buffer(pipe));
        if (count == STALL_NOW)
        {
            pipes[pipe].in_halted = 1;
            chipsharp_usb_pipe_stall(pipe, 1, 1);
        }
        else if (count != NO_PACKET)
        {
            pipes[pipe].in_busy = 1;
            chipsharp_usb_pipe_send(pipe, count);
        }
    }

    if (open && PIPE_OUT(pipe) != 0 && !pipes[pipe].out_armed && !pipes[pipe].out_halted)
    {
        int may = room(pipe);
        if (may == ROOM_STALL)
        {
            pipes[pipe].out_halted = 1;
            chipsharp_usb_pipe_stall(pipe, 0, 1);
        }
        else if (may != ROOM_NONE)
        {
            pipes[pipe].out_armed = 1;
            chipsharp_usb_pipe_receive(pipe);
        }
    }
}

// The driver's chipsharp_usb_configure: the pipes' endpoints on, afresh, or off.
void chipsharp_usb_class_open(u32 on)
{
    open = (u8)on;
    for (u32 p = 0; p < PIPES; p++)
    {
        pipes[p].in_busy = 0;
        pipes[p].in_halted = 0;
        pipes[p].out_armed = 0;
        pipes[p].out_halted = 0;
        chipsharp_usb_pipe_open(p, on);
        chipsharp_usb_class_ready(p);
    }
}

// The pipe with endpoint (its number, bit 7 for IN), or PIPES.
static u32 pipe_with(u32 endpoint)
{
    u32 p = 0;
    while (p < PIPES && ((endpoint & 0x7fu) == 0 || endpoint != ((endpoint & 0x80u) != 0 ? PIPE_IN(p) | 0x80u : PIPE_OUT(p))))
    {
        p++;
    }

    return p;
}

// SET_FEATURE (set) and CLEAR_FEATURE of ENDPOINT_HALT on a pipe's endpoint, as the driver's chipsharp_usb_halt, which
// calls it for an endpoint that is not the console's; once the halt is cleared, what the class has next goes (or its STALL
// again). 0 for an endpoint no pipe has.
int chipsharp_usb_class_halt(u32 endpoint, u32 set)
{
    u32 p = pipe_with(endpoint);
    if (!open || p == PIPES)
    {
        return 0;
    }

    if ((endpoint & 0x80u) != 0)
    {
        u32 waited = pipes[p].in_busy;
        pipes[p].in_busy = 0;
        pipes[p].in_halted = (u8)set;
        chipsharp_usb_pipe_stall(p, 1, set);
        if (!set)
        {
            cleared(p, waited);
        }
    }
    else
    {
        pipes[p].out_armed = 0;
        pipes[p].out_halted = (u8)set;
        chipsharp_usb_pipe_stall(p, 0, set);
    }

    chipsharp_usb_class_ready(p);
    return 1;
}

// GET_STATUS of a pipe's endpoint, as the driver's chipsharp_usb_halted: 1 halted, 0 not, -1 for an endpoint no pipe has.
int chipsharp_usb_class_halted(u32 endpoint)
{
    u32 p = pipe_with(endpoint);
    return !open || p == PIPES ? -1 : (endpoint & 0x80u) != 0 ? pipes[p].in_halted : pipes[p].out_halted;
}

// The PC has taken pipe's IN packet.
void chipsharp_usb_class_sent(u32 pipe)
{
    pipes[pipe].in_busy = 0;
    chipsharp_usb_class_ready(pipe);
}

// An OUT packet of pipe's has come: count bytes at from, as the controller says. One that no room was made for (a halt
// came between) is dropped; what it makes, or the room after it, goes at once.
void chipsharp_usb_class_came(u32 pipe, const volatile u8 *from, u32 count)
{
    if (pipes[pipe].out_armed)
    {
        pipes[pipe].out_armed = 0;
        put(pipe, from, count > PIPE_PACKET(pipe) ? PIPE_PACKET(pipe) : count);
    }

    chipsharp_usb_class_ready(pipe);
}

// ---- The program's end -----------------------------------------------------------------------------------------------

// The program ended, failed or stopped at a fault: nothing of it stays held on the PC (a key held down would repeat, a
// note sound, for as long as the board is plugged in), and a drive has no medium any more. It does not wait: the driver
// sends it as the chip goes on answering the PC.
void chipsharp_usb_class_release(void)
{
#if HID
    chipsharp_usb_hid_release();
#endif
#if MIDI
    chipsharp_usb_midi_release();
#endif
#if DISK
    chipsharp_usb_disk_release();
#endif
}
