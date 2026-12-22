// ChipSharp runtime, shared by the chips whose console is their own USB port: a keyboard, a mouse and a gamepad beside
// the console (ChipSharp.Hardware's UsbKeyboard, UsbMouse and UsbGamepad), one HID interface with a report for each.
// Only the build of a program that uses one has this file (chipsharp_usb_hid.h). Not yet tried on a real board.
//
// Include-free, like every chipsharp_*.c file. Written from the USB Device Class Definition for Human Interface Devices,
// version 1.11 (https://www.usb.org/sites/default/files/hid1_11.pdf); the report descriptor is the runtime's
// (UsbClassDevice.cs, which cites each part of it), and says what the reports below hold.
//
// A report is the whole state of its device (the keys held, the buttons held, the sticks), so that a change is a new
// state sent; the mouse's movement alone is relative, and is 0 again once sent. A program's change waits until the state
// before it has gone to the USB controller, so that the PC sees each one (a key pressed and released at once is seen as
// both). It waits LIMIT at most: a PC that is asleep, or whose driver does not poll, takes nothing, and the program goes
// on; then the state still changes, and the last one goes out when the PC polls again, so that no key stays held there.
// Movement of the mouse is dropped meanwhile. While no PC has configured the device, nothing is held and nothing kept.
//
// The requests to the interface (7.1, 7.2), from a PC that may send anything:
//
//   GET_DESCRIPTOR     the report descriptor and the HID descriptor (7.1.1)
//   GET_REPORT         an input report as it is now, or the keyboard's lights (7.2.1)
//   SET_REPORT         the keyboard's lights alone: an output report of exactly its 2 bytes, the ID first (7.2.2)
//   SET_IDLE, GET_IDLE an indefinite duration alone, 0 (7.2.4: "only reporting when a change is detected"), which PCs ask
//                      for: reports are not repeated here, so any other is a STALL rather than a promise not kept
//                      (Appendix C asks a keyboard for the other rates too: a deviation)
//   the boot protocol's (7.2.5, 7.2.6) and any other: a STALL, as this is no boot interface

typedef unsigned char u8;
typedef unsigned int u32;

// Written for the target (chipsharp_usb_class_descriptors.c)
extern const u8 chipsharp_usb_hid_descriptor[];
extern const u8 chipsharp_usb_hid_reports[];
extern const u8 chipsharp_usb_hid_report[];

// chipsharp_usb_class.c's, the driver's and the chip's
void chipsharp_usb_class_ready(u32 pipe);
void chipsharp_usb_poll(void);
u32 chipsharp_usb_mask(void);
void chipsharp_usb_unmask(u32 state);
u32 chipsharp_usb_microseconds(void);

#define PIPE_HID 0u
#define NO_PACKET 0xffffffffu

// chipsharp_usb_setup's answers
#define USB_STALL 0
#define USB_SEND 1
#define USB_RECEIVE 2
#define USB_STATUS 3

#define TYPE_MASK 0xe0u
#define TYPE_STANDARD_IN 0x80u
#define TYPE_CLASS_IN 0xa0u
#define TYPE_CLASS_OUT 0x20u
#define GET_DESCRIPTOR 6u
#define DESCRIPTOR_HID 0x21u
#define DESCRIPTOR_REPORT 0x22u
#define GET_REPORT 0x01u
#define GET_IDLE 0x02u
#define SET_REPORT 0x09u
#define SET_IDLE 0x0au
#define REPORT_INPUT 1u
#define REPORT_OUTPUT 2u

// The reports: their bits in chipsharp_usb_hid_reports and waiting; their IDs are 1, 2 and 3
#define KEYBOARD 1u
#define MOUSE 2u
#define GAMEPAD 4u

#define KEYBOARD_BYTES 9u // the ID, the modifiers, a constant, 6 keys
#define MOUSE_BYTES 7u    // the ID, the buttons, x and y in 16 bits, the wheel
#define GAMEPAD_BYTES 8u  // the ID, the buttons in 16 bits, the two sticks' x and y, the hat switch
#define KEYS 3u           // the first key of the keyboard's report
#define FIRST_MODIFIER 224u
#define LEFT_SHIFT 0x02u

#define LIMIT 100000u // microseconds the PC may take nothing before the program goes on (the console's SEND_LIMIT)

static u8 keyboard[KEYBOARD_BYTES] = {1};
static u8 mouse[MOUSE_BYTES] = {2};
static u8 gamepad[GAMEPAD_BYTES] = {3};
static volatile u8 lights;     // the keyboard's output report: Num Lock, Caps Lock, Scroll Lock, Compose, Kana
static volatile u8 waiting;    // the reports whose state is newer than the last one sent
static volatile u8 stuck;      // the PC took nothing for LIMIT: the program does not wait again until it takes some
static volatile u8 configured;
static u8 incoming[2];         // SET_REPORT's data stage
static u8 answer[KEYBOARD_BYTES];

// ---- Requests ------------------------------------------------------------------------------------------------------

static u32 copy(volatile u8 *to, const u8 *from, u32 count)
{
    for (u32 i = 0; i < count; i++)
    {
        to[i] = from[i];
    }

    return count;
}

// The input report whose ID is id, as it is now, into answer; its bytes, 0 for one the device does not have.
static u32 input_report(u32 id)
{
    u32 has = chipsharp_usb_hid_reports[0];
    if (id == 1u && (has & KEYBOARD) != 0)
    {
        return copy(answer, keyboard, KEYBOARD_BYTES);
    }

    if (id == 2u && (has & MOUSE) != 0)
    {
        // the buttons; movement goes once, on the interrupt endpoint
        for (u32 i = 0; i < MOUSE_BYTES; i++)
        {
            answer[i] = i < 2u ? mouse[i] : 0;
        }

        return MOUSE_BYTES;
    }

    return id == 3u && (has & GAMEPAD) != 0 ? copy(answer, gamepad, GAMEPAD_BYTES) : 0;
}

// A request to the interface: chipsharp_usb_setup's answers, or -1 for a standard one the console's code answers for any
// interface (GET_STATUS, GET_INTERFACE, SET_INTERFACE).
int chipsharp_usb_hid_setup(const u8 *setup, const u8 **data, u32 *length, u8 **receive)
{
    u32 type = setup[0] & TYPE_MASK;
    u32 request = setup[1];
    u32 low = setup[2];  // wValue: a report's ID, a descriptor's index
    u32 high = setup[3]; // a report's type, a descriptor's type, the idle duration
    u32 asked = (u32)setup[6] | (u32)setup[7] << 8;
    if (type == TYPE_STANDARD_IN && request == GET_DESCRIPTOR)
    {
        if (low != 0)
        {
            return USB_STALL;
        }

        if (high == DESCRIPTOR_REPORT)
        {
            *data = chipsharp_usb_hid_report;
            *length = (u32)chipsharp_usb_hid_descriptor[7] | (u32)chipsharp_usb_hid_descriptor[8] << 8;
            return USB_SEND;
        }

        *data = chipsharp_usb_hid_descriptor;
        *length = chipsharp_usb_hid_descriptor[0];
        return high == DESCRIPTOR_HID ? USB_SEND : USB_STALL;
    }

    if (type == TYPE_CLASS_IN)
    {
        *data = answer;
        if (request == GET_REPORT && high == REPORT_INPUT)
        {
            *length = input_report(low);
        }
        else if (request == GET_REPORT && high == REPORT_OUTPUT && low == 1u && (chipsharp_usb_hid_reports[0] & KEYBOARD) != 0)
        {
            answer[0] = 1;
            answer[1] = lights;
            *length = 2;
        }
        else if (request == GET_IDLE)
        {
            answer[0] = 0; // indefinite
            *length = 1;
        }

        return *length != 0 ? USB_SEND : USB_STALL;
    }

    if (type == TYPE_CLASS_OUT)
    {
        if (request == SET_IDLE)
        {
            return high == 0 ? USB_STATUS : USB_STALL;
        }

        if (request == SET_REPORT && high == REPORT_OUTPUT && low == 1u && asked == sizeof incoming
            && (chipsharp_usb_hid_reports[0] & KEYBOARD) != 0)
        {
            *receive = incoming;
            *length = sizeof incoming;
            return USB_RECEIVE;
        }

        return USB_STALL;
    }

    return -1;
}

// SET_REPORT's data: the ID and the lights. A short one changes nothing.
void chipsharp_usb_hid_received(u32 count)
{
    if (count == sizeof incoming && incoming[0] == 1u)
    {
        lights = incoming[1] & 0x1fu;
    }
}

// Every key and button up, the sticks and the hat switch in the middle, no movement; the reports that changed.
static u32 clear(void)
{
    u32 changed = 0;
    for (u32 i = 1; i < KEYBOARD_BYTES; i++)
    {
        changed |= keyboard[i] != 0 ? KEYBOARD : 0;
        keyboard[i] = 0;
    }

    for (u32 i = 1; i < MOUSE_BYTES; i++)
    {
        changed |= mouse[i] != 0 ? MOUSE : 0;
        mouse[i] = 0;
    }

    for (u32 i = 1; i < GAMEPAD_BYTES; i++)
    {
        changed |= gamepad[i] != 0 ? GAMEPAD : 0;
        gamepad[i] = 0;
    }

    return changed;
}

void chipsharp_usb_hid_configured(u32 on)
{
    clear();
    configured = (u8)on;
    waiting = 0;
    stuck = 0;
    lights = 0;
}

// The next report that waits, for the interrupt IN endpoint.
u32 chipsharp_usb_hid_take(volatile u8 *to)
{
    u32 now = waiting;
    stuck = 0; // the endpoint is free: the PC has taken what it held
    if ((now & KEYBOARD) != 0)
    {
        waiting = (u8)(now & ~KEYBOARD);
        return copy(to, keyboard, KEYBOARD_BYTES);
    }

    if ((now & MOUSE) != 0)
    {
        waiting = (u8)(now & ~MOUSE);
        copy(to, mouse, MOUSE_BYTES);
        for (u32 i = 2; i < MOUSE_BYTES; i++)
        {
            mouse[i] = 0;
        }

        return MOUSE_BYTES;
    }

    if ((now & GAMEPAD) != 0)
    {
        waiting = (u8)(now & ~GAMEPAD);
        return copy(to, gamepad, GAMEPAD_BYTES);
    }

    return NO_PACKET;
}

// A report that waited in the endpoint is gone: every state goes again, so that a key let go does not stay held there.
void chipsharp_usb_hid_again(void)
{
    waiting = chipsharp_usb_hid_reports[0];
}

void chipsharp_usb_hid_release(void)
{
    u32 state = chipsharp_usb_mask();
    u32 changed = clear();
    if (configured && changed != 0)
    {
        waiting |= (u8)changed;
        chipsharp_usb_class_ready(PIPE_HID);
    }

    chipsharp_usb_unmask(state);
}

// ---- Changes -------------------------------------------------------------------------------------------------------

// Waits until the state of report before this change has gone to the controller, LIMIT at most; then the runtime's
// interrupts are masked, for change's end (their state before). It polls rather than sleeps: no interrupt may come at all
// while the PC takes nothing.
static u32 begin(u32 report)
{
    u32 since = chipsharp_usb_microseconds();
    for (;;)
    {
        u32 state = chipsharp_usb_mask();
        if ((waiting & report) != 0)
        {
            chipsharp_usb_poll();
        }

        if ((waiting & report) == 0 || !configured || stuck)
        {
            return state;
        }

        if (chipsharp_usb_microseconds() - since > LIMIT)
        {
            stuck = 1;
            return state;
        }

        chipsharp_usb_unmask(state);
    }
}

// The change is made: its report goes as soon as the endpoint is free.
static void end(u32 report, u32 state)
{
    if (configured)
    {
        waiting |= (u8)report;
        chipsharp_usb_class_ready(PIPE_HID);
    }
    else
    {
        clear();
    }

    chipsharp_usb_unmask(state);
}

// A key held (down) or not, by its usage on the Keyboard/Keypad page: a modifier's bit, or a place among the six keys
// (the order says nothing: HID 1.11 Appendix C). A seventh key finds none and is left out.
static void key(u32 usage, u32 down)
{
    if (usage >= FIRST_MODIFIER)
    {
        u8 bit = (u8)(1u << (usage & 7u));
        keyboard[1] = (u8)(down ? keyboard[1] | bit : keyboard[1] & ~bit);
        return;
    }

    u32 place = KEYBOARD_BYTES;
    for (u32 i = KEYS; i < KEYBOARD_BYTES; i++)
    {
        if (keyboard[i] == usage)
        {
            place = i;
            break;
        }

        if (down && keyboard[i] == 0 && place == KEYBOARD_BYTES)
        {
            place = i;
        }
    }

    if (place != KEYBOARD_BYTES)
    {
        keyboard[place] = down ? (u8)usage : 0;
    }
}

// ---- The hardware contract's functions (chipsharp_hardware.h, which says what each does; ChipSharp.Library has checked
// their arguments) -----------------------------------------------------------------------------------------------------

void ChipSharp_Runtime_UsbKeyboardKey(int usage, int down)
{
    u32 state = begin(KEYBOARD);
    key((u32)usage & 0xffu, down != 0);
    end(KEYBOARD, state);
}

void ChipSharp_Runtime_UsbKeyboardTap(int usage, int shift)
{
    u32 state = begin(KEYBOARD);
    u8 held = keyboard[1];
    key((u32)usage & 0xffu, 1);
    keyboard[1] |= shift ? LEFT_SHIFT : 0;
    end(KEYBOARD, state);

    state = begin(KEYBOARD);
    key((u32)usage & 0xffu, 0);
    if (shift && (held & LEFT_SHIFT) == 0)
    {
        keyboard[1] &= (u8)~LEFT_SHIFT;
    }

    end(KEYBOARD, state);
}

void ChipSharp_Runtime_UsbKeyboardRelease(void)
{
    u32 state = begin(KEYBOARD);
    for (u32 i = 1; i < KEYBOARD_BYTES; i++)
    {
        keyboard[i] = 0;
    }

    end(KEYBOARD, state);
}

int ChipSharp_Runtime_UsbKeyboardLights(void)
{
    return lights;
}

int ChipSharp_Runtime_UsbKeyboardConnected(void)
{
    return configured != 0;
}

void ChipSharp_Runtime_UsbMouseMove(int x, int y, int wheel)
{
    u32 state = begin(MOUSE);
    if ((waiting & MOUSE) == 0) // else the PC takes nothing: this movement is dropped
    {
        mouse[2] = (u8)x;
        mouse[3] = (u8)((u32)x >> 8);
        mouse[4] = (u8)y;
        mouse[5] = (u8)((u32)y >> 8);
        mouse[6] = (u8)wheel;
    }

    end(MOUSE, state);
}

void ChipSharp_Runtime_UsbMouseButton(int button, int down)
{
    u32 state = begin(MOUSE);
    u8 bit = (u8)(1u << ((u32)button & 7u));
    mouse[1] = (u8)(down ? mouse[1] | bit : mouse[1] & ~bit);
    end(MOUSE, state);
}

int ChipSharp_Runtime_UsbMouseConnected(void)
{
    return configured != 0;
}

void ChipSharp_Runtime_UsbGamepadButton(int button, int down)
{
    u32 state = begin(GAMEPAD);
    u8 *place = &gamepad[((u32)button & 8u) != 0 ? 2 : 1];
    u8 bit = (u8)(1u << ((u32)button & 7u));
    *place = (u8)(down ? *place | bit : *place & ~bit);
    end(GAMEPAD, state);
}

void ChipSharp_Runtime_UsbGamepadStick(int stick, int x, int y)
{
    u32 state = begin(GAMEPAD);
    u8 *place = &gamepad[stick != 0 ? 5 : 3];
    place[0] = (u8)x;
    place[1] = (u8)y;
    end(GAMEPAD, state);
}

void ChipSharp_Runtime_UsbGamepadHat(int direction)
{
    u32 state = begin(GAMEPAD);
    gamepad[7] = (u8)direction;
    end(GAMEPAD, state);
}

int ChipSharp_Runtime_UsbGamepadConnected(void)
{
    return configured != 0;
}
