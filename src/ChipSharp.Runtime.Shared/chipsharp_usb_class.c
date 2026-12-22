// ChipSharp runtime, shared by the chips whose console is their own USB port: the other device classes a program has
// beside that console, in one composite device (ChipSharp.Hardware's UsbKeyboard, UsbMouse and UsbGamepad). Only the
// build of a program that uses one has this file (chipsharp_usb_class.h). Not yet tried on a real board.
//
// Include-free, like every chipsharp_*.c file. It stands between three others:
//
//   chipsharp_usb_cdc.c          endpoint 0 and the console: each SETUP packet comes here first (chipsharp_usb_class_setup),
//                                and what is not for a class's interface goes on to the console's code, as before
//   the controller's driver      (chipsharp_rp2_usb.c, chipsharp_dwc2_usb.c, stm32f103_usb.c, nrf52840_usb.c) moves the
//                                packets of the classes' "pipes", each a function's IN endpoint, OUT endpoint or both
//   the classes' own files       chipsharp_usb_hid.c, whose sign is its header of the same name
//
// The pipes are numbered as chipsharp_usb_class_endpoints lists them (the runtime writes it for the target:
// chipsharp_usb_class_descriptors.c): 0 HID, 1 MIDI, 2 the drive. The driver asks for a pipe's next IN packet when its
// endpoint is free (chipsharp_usb_class_take), asks whether an OUT packet may come (chipsharp_usb_class_room) and hands
// it over (chipsharp_usb_class_put), all with the runtime's interrupts masked or in the USB interrupt; a class that has
// something new for a pipe says so (chipsharp_usb_class_ready, the driver's).

typedef unsigned char u8;
typedef unsigned int u32;

// Written for the target (chipsharp_usb_class_descriptors.c)
extern const u8 chipsharp_usb_class_interfaces[];

// chipsharp_usb_class_take's answer when there is no packet to send, and chipsharp_usb_class_room's answers
#define NO_PACKET 0xffffffffu
#define ROOM_NONE 0

#define PIPE_HID 0u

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

// The interface whose request's data stage is under way, + 1; 0 for none of the classes'
static u8 receiving;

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
#if HID
    chipsharp_usb_hid_configured(on);
#endif
    (void)on;
}

// The next packet of pipe's IN endpoint, which is free, copied to the controller's buffer (byte by byte, as
// chipsharp_usb_tx_take); how many bytes, at most the endpoint's packet, or NO_PACKET.
u32 chipsharp_usb_class_take(u32 pipe, volatile u8 *to)
{
#if HID
    if (pipe == PIPE_HID)
    {
        return chipsharp_usb_hid_take(to);
    }
#endif
    (void)pipe;
    (void)to;
    return NO_PACKET;
}

// Whether pipe's OUT endpoint may take a packet now.
int chipsharp_usb_class_room(u32 pipe)
{
    (void)pipe;
    return ROOM_NONE;
}

// A packet of pipe's OUT endpoint: count bytes, at most the endpoint's packet.
void chipsharp_usb_class_put(u32 pipe, const volatile u8 *from, u32 count)
{
    (void)pipe;
    (void)from;
    (void)count;
}

// The PC cleared pipe's IN endpoint (CLEAR_FEATURE of ENDPOINT_HALT): a packet that waited there is gone.
void chipsharp_usb_class_cleared(u32 pipe)
{
#if HID
    if (pipe == PIPE_HID)
    {
        chipsharp_usb_hid_again();
    }
#endif
    (void)pipe;
}

// The program ended, failed or stopped at a fault: nothing of it stays held on the PC (a key held down would repeat for
// as long as the board is plugged in). It does not wait: the driver sends it as the chip goes on answering the PC.
void chipsharp_usb_class_release(void)
{
#if HID
    chipsharp_usb_hid_release();
#endif
}
