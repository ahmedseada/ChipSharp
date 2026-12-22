// ChipSharp runtime, shared by every runtime with a Zigbee radio: the core of ChipSharp.Hardware's Zigbee, what
// ChipSharp.Library's ChipRuntime.Zigbee... functions are on a target whose file says "zigbee": true. The radio and Zigbee's
// own software are a small layer of each runtime's own under it (the port, below): on the PC the stand-in with its scripted
// network (src/ChipSharp.Runtime.Windows/chipsharp_zigbee_windows.c). Every port runs this same file, so what the PC's tests
// show of it is what each chip does.
//
// Freestanding: no headers and no C library; no heap, so a program without a heap has it all. A program that never uses Zigbee
// links none of it (each function and variable is in a section of its own, which the linker drops when nothing uses it).
//
// ---- What it keeps --------------------------------------------------------------------------------------------------
//
//   the devices            1 to 8, numbered from 1: each one's kind (ZigbeeDevice's number), its values, and which of them the
//                          network changed since the program last looked. They are fixed once the board first joined, as
//                          Zigbee's software takes them before it starts and a network asks for them once
//   the values             what a device's attributes are now, whoever changed them last. No queue: a change is a mark on the
//                          value, so the program always gets the newest and nothing is ever full. A value starts as off, the
//                          brightest level, or no temperature (VALUE_UNKNOWN, which is the number Zigbee has for that)
//   the state              what the port last said (ZigbeeState's number), and the role the program asked for
//   the waits              Join and JoinWithCode look at the state again and again until the board is in the network or their
//                          time is over; the port says what the time is and how to wait
//   the error              why the last function that can fail gave 0 (ZigbeeError's number); 0 after one that did not
//
// An install code is 6, 8, 12 or 16 bytes and their checksum of 2, checked here before the radio is on: the Base Device
// Behavior specification's (CRC-16 with the polynomial x^16 + x^12 + x^5 + 1, each byte's lowest bit first, starting at all
// ones and inverted at the end, its low byte first). No message and no trace ever shows a code's bytes.
//
// ---- The port: what each radio layer gives this core ----------------------------------------------------------------
//
// A port defines these functions; the core calls them from the program's own code, without the lock unless it says so, and
// never from an interrupt handler (check refuses every member there). The bytes the core passes are lent for the call.
//
//   chipsharp_zigbee_port_begin()             the program's first call of a member of Zigbee: the port gets ready, and knows
//                                             from then on whether the board keeps a network
//   chipsharp_zigbee_port_poll()              State, IsConnected and TryReadChange, before they answer: the port takes in what
//                                             happened (the PC moves its clock 1 ms and plays the steps due; a chip, whose
//                                             radio software runs beside the program, has nothing to do)
//   chipsharp_zigbee_port_wait()              the same while the core waits: a moment passes (1 ms of the PC's clock; a chip
//                                             lets its other tasks run for a few milliseconds)
//   chipsharp_zigbee_port_now()               the milliseconds since some moment; it may wrap around
//   chipsharp_zigbee_port_has_network()       1 when the board keeps a network
//   chipsharp_zigbee_port_start(role,         the radio on, in this role (0 a sleepy end device, 1 an end device, 2 a router),
//       code, count)                          with the devices and values this core has (chipsharp_zigbee_device_count, _kind,
//                                             _has and _value), and into the network the board keeps. When it keeps none: into
//                                             one that knows this install code, or with a count of 0 one that is open to new
//                                             devices, again and again until it is in one or stopped; it keeps that one. Only
//                                             while the radio is off. 1, after it told the state (searching at least), or 0
//                                             when the radio did not start
//   chipsharp_zigbee_port_stop()              the radio off, the network kept; the code is forgotten. It may be off already
//   chipsharp_zigbee_port_forget()            the board keeps no network any more; a board that is in it tells it first that
//                                             it goes. The core stops the radio after it
//   chipsharp_zigbee_port_report(device,      with the lock held: the device's attribute has this value now. The radio may be
//       attribute, value, send)               off (nothing to do: the next start reads the values). With send 1 the board is
//                                             connected and the port reports the value too: 1 once that is on its way, 0 with
//                                             no memory for it now; with send 0 always 1
//   chipsharp_zigbee_port_random(data,        that many bytes from the chip's random generator (the PC: always the same)
//       count)
//   chipsharp_zigbee_port_address(data)       the board's own address, 8 bytes in the order it is written
//   chipsharp_zigbee_port_lock()              a critical section around the values, which the radio's software changes from
//   chipsharp_zigbee_port_unlock()            its own context: Zigbee's own lock on a chip, so that a value the program reports
//                                             and one the network changes never cross; nothing on the PC
//
// And the port tells the core what happened, from its own context (none of these waits for anything):
//
//   chipsharp_zigbee_changed(state)           the board's state is that now: off (the network removed it, and the board keeps
//                                             none any more), searching (it lost its parent, say) or connected
//   chipsharp_zigbee_refused()                a network was found, and it did not take the install code
//   chipsharp_zigbee_set(device, attribute,   with the lock held: the network changed that value
//       value)

typedef __UINT8_TYPE__ u8;
typedef __INT32_TYPE__ s32;
typedef __UINT32_TYPE__ u32;

__attribute__((noreturn)) void chipsharp_fail(const char *message);

// The port's functions (see the top).
void chipsharp_zigbee_port_begin(void);
void chipsharp_zigbee_port_poll(void);
void chipsharp_zigbee_port_wait(void);
u32 chipsharp_zigbee_port_now(void);
s32 chipsharp_zigbee_port_has_network(void);
s32 chipsharp_zigbee_port_start(s32 role, const u8 *code, s32 count);
void chipsharp_zigbee_port_stop(void);
void chipsharp_zigbee_port_forget(void);
s32 chipsharp_zigbee_port_report(s32 device, s32 attribute, s32 value, s32 send);
void chipsharp_zigbee_port_random(u8 *data, s32 count);
void chipsharp_zigbee_port_address(u8 *data);
void chipsharp_zigbee_port_lock(void);
void chipsharp_zigbee_port_unlock(void);

// What a port asks of this core (at the end of the file).
s32 chipsharp_zigbee_is_code(const u8 *code, s32 count);
s32 chipsharp_zigbee_device_count(void);
s32 chipsharp_zigbee_kind(s32 device);
s32 chipsharp_zigbee_has(s32 device, s32 attribute);
s32 chipsharp_zigbee_value(s32 device, s32 attribute);

// ZigbeeState's numbers.
#define STATE_OFF 0
#define STATE_CONNECTED 2

#define ROLE_NONE (-1)            // the radio is off; ZigbeeRole's numbers start at 0

// ZigbeeError's.
#define ERROR_NONE 0
#define ERROR_TIMEOUT 1
#define ERROR_ALREADY_HAS_NETWORK 2
#define ERROR_BAD_CODE 3
#define ERROR_CODE_REFUSED 4
#define ERROR_NOT_CONNECTED 5
#define ERROR_BUSY 6
#define ERROR_FAILED 7

// ZigbeeAttribute's.
#define ATTRIBUTE_ON_OFF 0
#define ATTRIBUTE_LEVEL 1
#define ATTRIBUTE_TEMPERATURE 2
#define ATTRIBUTES 3

#define MOST_DEVICES 8
#define LEVEL_MAXIMUM 254         // the Zigbee Cluster Library's CurrentLevel; 255 is no level there
#define VALUE_UNKNOWN (-32768)    // its MeasuredValue of a temperature that was not measured
#define CODE_BYTES 18             // the longest install code: 16 and the checksum's 2

// Which attributes a device of each kind (ZigbeeDevice's numbers) has, a bit each.
static const u8 attributes_of[] = {
    1 << ATTRIBUTE_ON_OFF,
    1 << ATTRIBUTE_ON_OFF | 1 << ATTRIBUTE_LEVEL,
    1 << ATTRIBUTE_ON_OFF,
    1 << ATTRIBUTE_TEMPERATURE,
};

static s32 begun;                 // the port is ready
static s32 fixed;                 // the board joined, or tried to: no more devices
static s32 role = ROLE_NONE;      // the one asked for; none while the program has the radio off
static s32 error;

static s32 devices;               // how many
static u8 kinds[MOST_DEVICES];
static s32 turn;                  // the device TryReadChange looks at first, so that a busy one does not hide the others
static s32 told;                  // the value of the change it gave last

// With the lock held: the port changes these from another task.
static s32 values[MOST_DEVICES][ATTRIBUTES];
static u8 changed[MOST_DEVICES];  // the values the network changed and the program has not seen, a bit each

// The port writes these two from another task while the program reads them: only with __atomic_load_n and __atomic_store_n.
static s32 state;                 // as the port last said
static s32 refused;               // the network did not take the code

// ---- Helpers ----------------------------------------------------------------------------------------------------------

static void begin(void)
{
    if (!begun)
    {
        begun = 1;
        chipsharp_zigbee_port_begin();
    }
}

// The result of a function that can fail: 1 and no error, or 0 and why.
static s32 done(s32 why)
{
    error = why;
    return why == ERROR_NONE;
}

static s32 state_now(void)
{
    return __atomic_load_n(&state, __ATOMIC_RELAXED);
}

static void leave(void)
{
    if (role != ROLE_NONE)
    {
        role = ROLE_NONE;
        chipsharp_zigbee_port_stop();
    }
}

// The checksum of an install code's bytes (see the top).
static u32 checksum(const u8 *data, s32 count)
{
    u32 crc = 0xFFFFu;
    for (s32 i = 0; i < count; i++)
    {
        crc ^= data[i];
        for (s32 bit = 0; bit < 8; bit++)
        {
            crc = (crc & 1u) != 0 ? crc >> 1 ^ 0x8408u : crc >> 1; // the polynomial, its bits in reverse
        }
    }

    return crc ^ 0xFFFFu;
}

// The start of Join and JoinWithCode, whatever comes of them: the devices are fixed from here on, and there is one.
static void begin_join(void)
{
    if (devices == 0)
    {
        chipsharp_fail("System.InvalidOperationException: A board joins a Zigbee network as a device, and this one has none: "
            "call Zigbee.AddDevice first.");
    }

    fixed = 1;
    begin();
}

// Into a network in this role: the one the board keeps, or a new one by this code or with none.
static s32 join(s32 wanted, const u8 *code, s32 count, s32 timeout)
{
    u32 start = chipsharp_zigbee_port_now();
    if (role != wanted || state_now() == STATE_OFF)
    {
        leave();
        __atomic_store_n(&refused, 0, __ATOMIC_RELAXED);
        if (!chipsharp_zigbee_port_start(wanted, code, count))
        {
            return done(ERROR_FAILED);
        }

        role = wanted;
    }

    for (;;)
    {
        s32 now = state_now();
        if (now == STATE_CONNECTED)
        {
            return done(ERROR_NONE);
        }

        if (__atomic_load_n(&refused, __ATOMIC_RELAXED))
        {
            leave();
            return done(ERROR_CODE_REFUSED);
        }

        if (now == STATE_OFF)
        {
            leave();
            return done(ERROR_NOT_CONNECTED); // the network it kept removed it meanwhile
        }

        if (chipsharp_zigbee_port_now() - start >= (u32)timeout)
        {
            if (!chipsharp_zigbee_port_has_network())
            {
                leave(); // it goes on looking for its own network only
            }

            return done(ERROR_TIMEOUT);
        }

        chipsharp_zigbee_port_wait();
    }
}

// ---- The network ------------------------------------------------------------------------------------------------------

s32 ChipSharp_Runtime_ZigbeeHasNetwork(void)
{
    begin();
    return chipsharp_zigbee_port_has_network() != 0;
}

s32 ChipSharp_Runtime_ZigbeeJoin(s32 wanted, s32 timeout)
{
    begin_join();
    return join(wanted, 0, 0, timeout);
}

s32 ChipSharp_Runtime_ZigbeeJoinWithCode(const u8 *code, s32 code_count, s32 wanted, s32 timeout)
{
    begin_join();
    if (chipsharp_zigbee_port_has_network())
    {
        return done(ERROR_ALREADY_HAS_NETWORK);
    }

    if (!chipsharp_zigbee_is_code(code, code_count))
    {
        return done(ERROR_BAD_CODE);
    }

    return join(wanted, code, code_count, timeout);
}

s32 ChipSharp_Runtime_ZigbeeCreateCode(u8 *code, s32 count)
{
    begin();
    if (count < CODE_BYTES)
    {
        return 0;
    }

    chipsharp_zigbee_port_random(code, CODE_BYTES - 2);
    u32 crc = checksum(code, CODE_BYTES - 2);
    code[CODE_BYTES - 2] = (u8)crc;
    code[CODE_BYTES - 1] = (u8)(crc >> 8);
    return CODE_BYTES;
}

u32 ChipSharp_Runtime_ZigbeeAddress(s32 part)
{
    u8 address[8];
    begin();
    chipsharp_zigbee_port_address(address);
    const u8 *p = address + (part & 1) * 4;
    return (u32)p[0] << 24 | (u32)p[1] << 16 | (u32)p[2] << 8 | p[3];
}

void ChipSharp_Runtime_ZigbeeLeave(void)
{
    begin();
    leave();
}

void ChipSharp_Runtime_ZigbeeForget(void)
{
    begin();
    if (chipsharp_zigbee_port_has_network())
    {
        chipsharp_zigbee_port_forget();
    }

    leave();
}

s32 ChipSharp_Runtime_ZigbeeState(void)
{
    begin();
    chipsharp_zigbee_port_poll();
    return state_now();
}

s32 ChipSharp_Runtime_ZigbeeError(void)
{
    return error;
}

// ---- The devices ------------------------------------------------------------------------------------------------------

s32 ChipSharp_Runtime_ZigbeeAddDevice(s32 kind)
{
    if (fixed)
    {
        chipsharp_fail("System.InvalidOperationException: Zigbee.AddDevice adds a device before the first Join: a network asks "
            "a board only once what it is.");
    }

    if (devices == MOST_DEVICES)
    {
        chipsharp_fail("System.InvalidOperationException: A board has at most 8 Zigbee devices (Zigbee.MaxDevices).");
    }

    kinds[devices] = (u8)kind;
    values[devices][ATTRIBUTE_LEVEL] = LEVEL_MAXIMUM;
    values[devices][ATTRIBUTE_TEMPERATURE] = VALUE_UNKNOWN;
    return ++devices;
}

s32 ChipSharp_Runtime_ZigbeeReport(s32 device, s32 attribute, s32 value)
{
    if (!chipsharp_zigbee_has(device, attribute))
    {
        chipsharp_fail(device < 1 || device > devices
            ? "System.ArgumentException: The board has no Zigbee device with this number: Zigbee.AddDevice gives a device's. "
              "(Parameter 'device')"
            : "System.ArgumentException: This Zigbee device does not have this value: a light and an outlet have OnOff, a "
              "dimmable light Level too, a temperature sensor Temperature. (Parameter 'attribute')");
    }

    begin();
    s32 connected = state_now() == STATE_CONNECTED;
    chipsharp_zigbee_port_lock();
    values[device - 1][attribute] = value;
    changed[device - 1] &= (u8)~(1 << attribute); // the newest value counts
    s32 sent = chipsharp_zigbee_port_report(device, attribute, value, connected);
    chipsharp_zigbee_port_unlock();
    return done(!connected ? ERROR_NOT_CONNECTED : sent ? ERROR_NONE : ERROR_BUSY);
}

s32 ChipSharp_Runtime_ZigbeeReadChange(void)
{
    begin();
    chipsharp_zigbee_port_poll();
    s32 which = 0;
    chipsharp_zigbee_port_lock();
    for (s32 i = 0; i < devices && which == 0; i++)
    {
        s32 device = (turn + i) % devices;
        for (s32 attribute = 0; attribute < ATTRIBUTES && which == 0; attribute++)
        {
            if ((changed[device] >> attribute & 1) != 0)
            {
                changed[device] &= (u8)~(1 << attribute);
                told = values[device][attribute];
                which = (device + 1) << 8 | attribute;
                turn = changed[device] != 0 ? device : device + 1;
            }
        }
    }

    chipsharp_zigbee_port_unlock();
    return which;
}

s32 ChipSharp_Runtime_ZigbeeChangeValue(void)
{
    return told;
}

// ---- What the port asks and tells (see the top) -------------------------------------------------------------------------

// 1 when these bytes are an install code: one of its lengths, and the checksum right.
s32 chipsharp_zigbee_is_code(const u8 *code, s32 count)
{
    return (count == 8 || count == 10 || count == 14 || count == CODE_BYTES)
        && checksum(code, count - 2) == ((u32)code[count - 2] | (u32)code[count - 1] << 8);
}

s32 chipsharp_zigbee_device_count(void)
{
    return devices;
}

// ZigbeeDevice's number of a device, 1 to the count.
s32 chipsharp_zigbee_kind(s32 device)
{
    return kinds[device - 1];
}

// 1 when there is this device, and it has this attribute.
s32 chipsharp_zigbee_has(s32 device, s32 attribute)
{
    return device >= 1 && device <= devices && (attributes_of[kinds[device - 1]] >> attribute & 1) != 0;
}

// With the lock held: the value of an attribute the device has.
s32 chipsharp_zigbee_value(s32 device, s32 attribute)
{
    return values[device - 1][attribute];
}

void chipsharp_zigbee_changed(s32 now)
{
    __atomic_store_n(&state, now, __ATOMIC_RELAXED);
}

void chipsharp_zigbee_refused(void)
{
    __atomic_store_n(&refused, 1, __ATOMIC_RELAXED);
}

void chipsharp_zigbee_set(s32 device, s32 attribute, s32 value)
{
    if (chipsharp_zigbee_has(device, attribute) && values[device - 1][attribute] != value)
    {
        values[device - 1][attribute] = value;
        changed[device - 1] |= (u8)(1 << attribute);
    }
}
