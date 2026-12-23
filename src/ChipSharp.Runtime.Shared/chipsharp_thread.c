// ChipSharp runtime, shared by every runtime with a Thread radio: the core of ChipSharp.Hardware's ThreadNetwork, what
// ChipSharp.Library's ChipRuntime.Thread... functions are on a target whose file says "thread": true. The radio and Thread's
// own software are a small layer of each runtime's own under it (the port, below): OpenThread on a chip
// (chipsharp_thread_openthread.c), on the PC the stand-in with its scripted network
// (src/ChipSharp.Runtime.Windows/chipsharp_thread_windows.c). Every port runs this same file, so what the PC's tests
// show of it is what each chip does.
//
// Freestanding: no headers and no C library; no heap (the queue below is static), so a program without a heap has it all. A
// program that never uses ThreadNetwork links none of it (each function and variable is in a section of its own, which the
// linker drops when nothing uses it).
//
// ---- What it keeps --------------------------------------------------------------------------------------------------
//
//   the state              what the board is in the network (ThreadNetworkState's number) and its address there, as the port
//                          last said; the role the program asked for
//   the one network        a board keeps one: Create, JoinWithCode and Import give 0 while it keeps a network, so a program
//                          that starts with one of them never replaces it after a restart
//   the waits              Create, Join and JoinWithCode look at the state again and again until it is what they wait for
//                          or their time is over, and AddWithCode at what became of its code; the port says what the time
//                          is and how to wait
//   the credentials        an active operational dataset's TLVs, 254 bytes at most (OpenThread's include/openthread/dataset.h,
//                          OT_OPERATIONAL_DATASET_MAX_LENGTH), checked here as far as OpenThread's own IsCommissioned and
//                          ValidateTlvs do (src/core/meshcop/dataset_manager.cpp, dataset.cpp): each record whole, none
//                          twice, and a channel, a PAN ID, an extended PAN ID, a name and a network key among them. The port
//                          has the last word on them. No message and no trace ever shows their bytes
//   the messages waiting   a ring of 2048 bytes: each message takes its bytes and 20 more (its sender's address, port and its
//                          length); one that finds no room pushes the oldest out
//   the error              why the last function that can fail gave 0 (ThreadError's number); 0 after one that did not
//
// ---- The port: what each radio layer gives this core ----------------------------------------------------------------
//
// A port defines these functions; the core calls them from the program's own code, never while it holds the lock, and never
// from an interrupt handler (check refuses every member there). The bytes the core passes are lent for the call.
//
//   chipsharp_thread_port_begin()             the program's first call of a member of ThreadNetwork: the port gets ready, and
//                                             knows from then on whether the board keeps a network
//   chipsharp_thread_port_poll()              State, IsConnected and Receive, before they answer: the port takes in what
//                                             happened (the PC moves its clock 1 ms and plays the steps due; a chip, whose
//                                             radio software runs beside the program, has nothing to do)
//   chipsharp_thread_port_wait()              the same while the core waits: a moment passes (1 ms of the PC's clock; a chip
//                                             lets its other tasks run for a few milliseconds)
//   chipsharp_thread_port_now()               the milliseconds since some moment; it may wrap around
//   chipsharp_thread_port_credentials(data)   the credentials the board keeps, copied to data (room for 254): how many bytes,
//                                             0 when it keeps none; data 0 only asks
//   chipsharp_thread_port_create(name, n)     a new network of this name, with keys from the random generator, kept: 1; 0 when
//                                             it could not
//   chipsharp_thread_port_import(data, n)     these credentials kept: 1; 0 when they are not a whole network's after all
//   chipsharp_thread_port_forget()            the credentials erased (the radio is off)
//   chipsharp_thread_port_start(role)         the radio on, and into the network the board keeps, in this role (0 a sleepy end
//                                             device, 1 an end device, 2 a router); again: the new role. 1, or 0 when the
//                                             radio did not start
//   chipsharp_thread_port_stop()              out of the network, the radio off
//   chipsharp_thread_port_admit(code, n)      the radio on, and looking for a network that takes this joining code, until it
//                                             answers (chipsharp_thread_admitted) or chipsharp_thread_port_admit_stop: 1, or 0
//                                             when the radio did not start
//   chipsharp_thread_port_admit_stop()        that search over, the radio off
//   chipsharp_thread_port_add(code, n)        in the network: a board with this joining code is let into it from now on, until
//                                             chipsharp_thread_port_add_stop: 1, or 0 when that did not start. What comes of
//                                             it, chipsharp_thread_added says
//   chipsharp_thread_port_add_stop()          no board is let in any more. One that just got the credentials gets the rest of
//                                             its answers first
//   chipsharp_thread_port_open(port)          messages to this UDP port come from now on: 1, or 0 when it is not free
//   chipsharp_thread_port_close()             they do not any more
//   chipsharp_thread_port_send(to, port,      these bytes from the open port to that address (16 bytes) and port: 1 once they
//       data, count)                          are on their way, 0 with no memory for them now
//   chipsharp_thread_port_lock()              a critical section around the state and the queue, which the radio's events
//   chipsharp_thread_port_unlock()            change from their own context: nothing on the PC
//
// And the port tells the core what happened, from its own context (each takes the lock itself and waits for nothing):
//
//   chipsharp_thread_changed(state, address)  the board is that in the network now, and its address there (16 bytes; not
//                                             looked at while it is not connected)
//   chipsharp_thread_admitted(taken)          the network answered the joining code: 1, and the board keeps the credentials it
//                                             got; or 0, it did not take it
//   chipsharp_thread_added(what)              between chipsharp_thread_port_add and its stop: 1, a board with the code got the
//                                             network's credentials; 2, one came and did not get them, its code is another
//                                             one; 3, the network does not let this board add any, another one does
//   chipsharp_thread_received(from, port,     a message came to the open port from that address (16 bytes) and port
//       data, count)

typedef __UINT8_TYPE__ u8;
typedef __INT32_TYPE__ s32;
typedef __UINT32_TYPE__ u32;

__attribute__((noreturn)) void chipsharp_fail(const char *message);

// The port's functions (see the top).
void chipsharp_thread_port_begin(void);
void chipsharp_thread_port_poll(void);
void chipsharp_thread_port_wait(void);
u32 chipsharp_thread_port_now(void);
s32 chipsharp_thread_port_credentials(u8 *data);
s32 chipsharp_thread_port_create(const u8 *name, s32 count);
s32 chipsharp_thread_port_import(const u8 *data, s32 count);
void chipsharp_thread_port_forget(void);
s32 chipsharp_thread_port_start(s32 role);
void chipsharp_thread_port_stop(void);
s32 chipsharp_thread_port_admit(const u8 *code, s32 count);
void chipsharp_thread_port_admit_stop(void);
s32 chipsharp_thread_port_add(const u8 *code, s32 count);
void chipsharp_thread_port_add_stop(void);
s32 chipsharp_thread_port_open(s32 port);
void chipsharp_thread_port_close(void);
s32 chipsharp_thread_port_send(const u8 *to, s32 port, const u8 *data, s32 count);
void chipsharp_thread_port_lock(void);
void chipsharp_thread_port_unlock(void);

// ThreadNetworkState's numbers.
#define STATE_OFF 0
#define STATE_SEARCHING 1
#define STATE_CHILD 2
#define STATE_LEADER 4

// ThreadRole's.
#define ROLE_NONE (-1)
#define ROLE_ROUTER 2

// ThreadError's.
#define ERROR_NONE 0
#define ERROR_TIMEOUT 1
#define ERROR_NO_NETWORK 2
#define ERROR_ALREADY_HAS_NETWORK 3
#define ERROR_BAD_CREDENTIALS 4
#define ERROR_BAD_CODE 5
#define ERROR_CODE_REFUSED 6
#define ERROR_NOT_CONNECTED 7
#define ERROR_IN_USE 8
#define ERROR_BUSY 9
#define ERROR_FAILED 10

// What chipsharp_thread_added says.
#define ADDED_NONE 0
#define ADDED_ONE 1
#define ADDED_REFUSED 2
#define ADDED_BUSY 3

#define ADDRESS_BYTES 16
#define CREDENTIAL_BYTES 254
// The longest message that can come: IPv6's 1280 (OpenThread's OPENTHREAD_CONFIG_IP6_MAX_DATAGRAM_LENGTH), less 40 for its
// header and 8 for UDP's. ThreadNetwork.Send stops at 1224 (MaxMessage): one to all boards has 8 bytes more of headers (its
// multicast option, RFC 7731), and OpenThread drops a longer one without a word.
#define MESSAGE_BYTES 1232
#define CODE_MINIMUM 6            // OpenThread's src/core/meshcop/meshcop.hpp, JoinerPskd
#define CODE_MAXIMUM 32

// The UDP ports of Thread's own messages: its routing and management (OpenThread's src/core/thread/mle_types.hpp and tmf.hpp).
#define PORT_MLE 19788
#define PORT_MANAGEMENT 61631

// The records of an operational dataset (include/openthread/dataset.h, OT_MESHCOP_TLV_...): a type, a length, that many bytes.
#define TLV_CHANNEL 0
#define TLV_PAN_ID 1
#define TLV_EXTENDED_PAN_ID 2
#define TLV_NETWORK_NAME 3
#define TLV_NETWORK_KEY 5
#define TLV_EXTENDED_LENGTH 255   // a length that more bytes follow, which a dataset does not have

// The messages waiting: a power of two, so that a place wraps around with a mask.
#define QUEUE_BYTES 2048u
#define HEADER_BYTES 20u          // the sender's address (16), its port (2) and the message's length (2)

static s32 begun;                 // the port is ready
static s32 role = ROLE_NONE;      // the one asked for; none while the radio is off
static s32 open_port;             // 0 with none open
static s32 error;

// The port may write these three from another task while the program reads them: only with __atomic_load_n and __atomic_store_n.
static s32 state;                 // as the port last said
static s32 answer;                // to the joining code: 0 none yet, 1 taken, 2 refused
static s32 added;                 // what came of adding a board: 0 nothing yet, or what chipsharp_thread_added said last
static u8 address[ADDRESS_BYTES];
static u8 shown[ADDRESS_BYTES];   // the address as it was when the program asked for its part 0

static u8 queue[QUEUE_BYTES];
static u32 queue_first;           // where the oldest message starts
static u32 queue_used;            // the bytes in use from there on
static u8 sender[ADDRESS_BYTES];  // the last message's that ThreadNetwork.Receive gave
static s32 sender_port;

// ---- Helpers ----------------------------------------------------------------------------------------------------------

static void begin(void)
{
    if (!begun)
    {
        begun = 1;
        chipsharp_thread_port_begin();
    }
}

// The result of a function that can fail: 1 and no error, or 0 and why.
static s32 done(s32 why)
{
    error = why;
    return why == ERROR_NONE;
}

static s32 connected(void)
{
    return __atomic_load_n(&state, __ATOMIC_RELAXED) >= STATE_CHILD;
}

static u32 part_of(const u8 *bytes, s32 part)
{
    const u8 *p = bytes + (part & 3) * 4;
    return (u32)p[0] << 24 | (u32)p[1] << 16 | (u32)p[2] << 8 | p[3];
}

static s32 time_is_over(u32 start, s32 timeout)
{
    return chipsharp_thread_port_now() - start >= (u32)timeout;
}

// Into the network the board keeps, in this role, until <timeout> milliseconds after <start>.
static s32 join(s32 wanted, u32 start, s32 timeout)
{
    if (role != wanted)
    {
        if (!chipsharp_thread_port_start(wanted))
        {
            return done(ERROR_FAILED);
        }

        role = wanted;
    }

    while (!connected())
    {
        if (time_is_over(start, timeout))
        {
            return done(ERROR_TIMEOUT); // it goes on looking
        }

        chipsharp_thread_port_wait();
    }

    return done(ERROR_NONE);
}

static void leave(void)
{
    if (role != ROLE_NONE)
    {
        role = ROLE_NONE;
        chipsharp_thread_port_stop();
    }
}

// True when these bytes are a network's credentials (see the top): whole records, none twice, and those a board needs.
static s32 is_dataset(const u8 *data, s32 count)
{
    u8 seen[256 / 8] = { 0 };
    s32 at = 0;
    while (at < count)
    {
        if (count - at < 2 || data[at + 1] == TLV_EXTENDED_LENGTH || count - at - 2 < data[at + 1])
        {
            return 0;
        }

        s32 type = data[at];
        s32 length = data[at + 1];
        if ((seen[type >> 3] >> (type & 7) & 1) != 0
            || (type == TLV_CHANNEL && length < 3) || (type == TLV_PAN_ID && length < 2)
            || (type == TLV_EXTENDED_PAN_ID && length < 8) || (type == TLV_NETWORK_NAME && (length < 1 || length > 16)))
        {
            return 0;
        }

        seen[type >> 3] |= (u8)(1 << (type & 7));
        at += 2 + length;
    }

    // types 0 to 7 are in the first byte
    const u8 needed = 1 << TLV_CHANNEL | 1 << TLV_PAN_ID | 1 << TLV_EXTENDED_PAN_ID | 1 << TLV_NETWORK_NAME
        | 1 << TLV_NETWORK_KEY;
    return (seen[0] & needed) == needed;
}

// ---- The queue: with the lock held ------------------------------------------------------------------------------------

// Bytes into the ring after what is in it.
static void queue_put(const u8 *data, u32 count)
{
    for (u32 i = 0; i < count; i++)
    {
        queue[(queue_first + queue_used++) & (QUEUE_BYTES - 1u)] = data[i];
    }
}

// The byte <at> places after the ring's first.
static u8 queue_byte(u32 at)
{
    return queue[(queue_first + at) & (QUEUE_BYTES - 1u)];
}

static u32 queue_length(void)
{
    return (u32)queue_byte(18) << 8 | queue_byte(19);
}

static void queue_drop_oldest(void)
{
    u32 size = HEADER_BYTES + queue_length();
    queue_first = (queue_first + size) & (QUEUE_BYTES - 1u);
    queue_used -= size;
}

// ---- The network ------------------------------------------------------------------------------------------------------

s32 ChipSharp_Runtime_ThreadHasNetwork(void)
{
    begin();
    return chipsharp_thread_port_credentials(0) > 0;
}

s32 ChipSharp_Runtime_ThreadCreate(const u8 *name, s32 name_count, s32 timeout)
{
    begin();
    if (chipsharp_thread_port_credentials(0) > 0)
    {
        return done(ERROR_ALREADY_HAS_NETWORK);
    }

    if (!chipsharp_thread_port_create(name, name_count))
    {
        return done(ERROR_FAILED);
    }

    return join(ROLE_ROUTER, chipsharp_thread_port_now(), timeout);
}

s32 ChipSharp_Runtime_ThreadJoin(s32 wanted, s32 timeout)
{
    begin();
    if (chipsharp_thread_port_credentials(0) == 0)
    {
        return done(ERROR_NO_NETWORK);
    }

    return join(wanted, chipsharp_thread_port_now(), timeout);
}

s32 ChipSharp_Runtime_ThreadJoinWithCode(const u8 *code, s32 code_count, s32 wanted, s32 timeout)
{
    begin();
    if (chipsharp_thread_port_credentials(0) > 0)
    {
        return done(ERROR_ALREADY_HAS_NETWORK);
    }

    if (code_count < CODE_MINIMUM || code_count > CODE_MAXIMUM)
    {
        return done(ERROR_BAD_CODE);
    }

    u32 start = chipsharp_thread_port_now();
    __atomic_store_n(&answer, 0, __ATOMIC_RELAXED);
    if (!chipsharp_thread_port_admit(code, code_count))
    {
        return done(ERROR_FAILED);
    }

    while (__atomic_load_n(&answer, __ATOMIC_RELAXED) == 0 && !time_is_over(start, timeout))
    {
        chipsharp_thread_port_wait();
    }

    chipsharp_thread_port_admit_stop();
    s32 given = __atomic_load_n(&answer, __ATOMIC_RELAXED);
    if (given != 1)
    {
        return done(given == 0 ? ERROR_TIMEOUT : ERROR_CODE_REFUSED);
    }

    return join(wanted, start, timeout);
}

s32 ChipSharp_Runtime_ThreadAddWithCode(const u8 *code, s32 code_count, s32 timeout)
{
    begin();
    if (chipsharp_thread_port_credentials(0) == 0)
    {
        return done(ERROR_NO_NETWORK);
    }

    if (!connected())
    {
        return done(ERROR_NOT_CONNECTED);
    }

    if (code_count < CODE_MINIMUM || code_count > CODE_MAXIMUM)
    {
        return done(ERROR_BAD_CODE);
    }

    u32 start = chipsharp_thread_port_now();
    __atomic_store_n(&added, ADDED_NONE, __ATOMIC_RELAXED);
    if (!chipsharp_thread_port_add(code, code_count))
    {
        return done(ERROR_FAILED);
    }

    // a board with another code ends nothing: the one that is meant may still come
    s32 what = ADDED_NONE;
    s32 inside = 1;
    while (what != ADDED_ONE && what != ADDED_BUSY && inside && !time_is_over(start, timeout))
    {
        chipsharp_thread_port_wait();
        inside = connected();
        what = __atomic_load_n(&added, __ATOMIC_RELAXED);
    }

    chipsharp_thread_port_add_stop();
    what = __atomic_load_n(&added, __ATOMIC_RELAXED); // the last word: a board may have come in the last moment
    return done(what == ADDED_ONE ? ERROR_NONE
        : what == ADDED_BUSY ? ERROR_BUSY
        : !inside ? ERROR_NOT_CONNECTED
        : what == ADDED_REFUSED ? ERROR_CODE_REFUSED : ERROR_TIMEOUT);
}

s32 ChipSharp_Runtime_ThreadImport(const u8 *credentials, s32 count)
{
    begin();
    if (chipsharp_thread_port_credentials(0) > 0)
    {
        return done(ERROR_ALREADY_HAS_NETWORK);
    }

    if (count <= 0 || count > CREDENTIAL_BYTES || !is_dataset(credentials, count)
        || !chipsharp_thread_port_import(credentials, count))
    {
        return done(ERROR_BAD_CREDENTIALS);
    }

    return done(ERROR_NONE);
}

s32 ChipSharp_Runtime_ThreadExport(u8 *credentials, s32 count)
{
    begin();
    s32 length = count >= CREDENTIAL_BYTES ? chipsharp_thread_port_credentials(credentials) : 0;
    done(length > 0 ? ERROR_NONE : ERROR_NO_NETWORK);
    return length;
}

void ChipSharp_Runtime_ThreadLeave(void)
{
    begin();
    leave();
}

void ChipSharp_Runtime_ThreadForget(void)
{
    begin();
    leave();
    if (chipsharp_thread_port_credentials(0) > 0)
    {
        chipsharp_thread_port_forget();
    }
}

s32 ChipSharp_Runtime_ThreadState(void)
{
    begin();
    chipsharp_thread_port_poll();
    return __atomic_load_n(&state, __ATOMIC_RELAXED);
}

u32 ChipSharp_Runtime_ThreadAddress(s32 part)
{
    // the four parts are of one address: part 0, which the program asks for first, takes it
    if (part == 0)
    {
        // connected only once the port has begun: nothing to begin here
        s32 has = connected();
        if (has)
        {
            chipsharp_thread_port_lock();
        }

        for (s32 i = 0; i < ADDRESS_BYTES; i++)
        {
            shown[i] = has ? address[i] : 0;
        }

        if (has)
        {
            chipsharp_thread_port_unlock();
        }
    }

    return part_of(shown, part);
}

s32 ChipSharp_Runtime_ThreadError(void)
{
    return error;
}

// ---- The messages -----------------------------------------------------------------------------------------------------

void ChipSharp_Runtime_ThreadClose(void)
{
    if (open_port != 0)
    {
        open_port = 0;
        chipsharp_thread_port_close();
        chipsharp_thread_port_lock();
        queue_first = 0;
        queue_used = 0;
        chipsharp_thread_port_unlock();
    }
}

s32 ChipSharp_Runtime_ThreadOpen(s32 port)
{
    begin();
    ChipSharp_Runtime_ThreadClose();
    if (port == PORT_MLE || port == PORT_MANAGEMENT || !chipsharp_thread_port_open(port))
    {
        return done(ERROR_IN_USE);
    }

    open_port = port;
    return done(ERROR_NONE);
}

s32 ChipSharp_Runtime_ThreadSend(u32 to0, u32 to1, u32 to2, u32 to3, s32 port, const u8 *data, s32 count)
{
    if (open_port == 0)
    {
        chipsharp_fail("System.InvalidOperationException: ThreadNetwork.Send sends from the open port, and none is open: call "
            "ThreadNetwork.Open first.");
    }

    if (!connected())
    {
        return done(ERROR_NOT_CONNECTED);
    }

    const u32 parts[4] = { to0, to1, to2, to3 };
    u8 to[ADDRESS_BYTES];
    for (s32 i = 0; i < ADDRESS_BYTES; i++)
    {
        to[i] = (u8)(parts[i >> 2] >> (24 - (i & 3) * 8));
    }

    return done(chipsharp_thread_port_send(to, port, data, count) ? ERROR_NONE : ERROR_BUSY);
}

s32 ChipSharp_Runtime_ThreadReceive(u8 *data, s32 count)
{
    begin();
    chipsharp_thread_port_poll();
    s32 length = -1;
    chipsharp_thread_port_lock();
    if (queue_used > 0)
    {
        for (u32 i = 0; i < ADDRESS_BYTES; i++)
        {
            sender[i] = queue_byte(i);
        }

        sender_port = queue_byte(16) << 8 | queue_byte(17);
        length = (s32)queue_length();
        if (length > count)
        {
            length = count;
        }

        for (s32 i = 0; i < length; i++)
        {
            data[i] = queue_byte(HEADER_BYTES + (u32)i);
        }

        queue_drop_oldest();
    }

    chipsharp_thread_port_unlock();
    return length;
}

u32 ChipSharp_Runtime_ThreadSender(s32 part)
{
    return part_of(sender, part);
}

s32 ChipSharp_Runtime_ThreadSenderPort(void)
{
    return sender_port;
}

// ---- What the port tells (see the top) --------------------------------------------------------------------------------

void chipsharp_thread_changed(s32 now, const u8 *own)
{
    chipsharp_thread_port_lock();
    if (now >= STATE_CHILD)
    {
        for (s32 i = 0; i < ADDRESS_BYTES; i++)
        {
            address[i] = own[i];
        }
    }

    __atomic_store_n(&state, now, __ATOMIC_RELAXED);
    chipsharp_thread_port_unlock();
}

void chipsharp_thread_admitted(s32 taken)
{
    __atomic_store_n(&answer, taken ? 1 : 2, __ATOMIC_RELAXED);
}

void chipsharp_thread_added(s32 what)
{
    __atomic_store_n(&added, what, __ATOMIC_RELAXED);
}

void chipsharp_thread_received(const u8 *from, s32 port, const u8 *data, s32 count)
{
    if (count < 0 || count > MESSAGE_BYTES)
    {
        return;
    }

    chipsharp_thread_port_lock();
    while (QUEUE_BYTES - queue_used < HEADER_BYTES + (u32)count)
    {
        queue_drop_oldest();
    }

    const u8 rest[4] = { (u8)(port >> 8), (u8)port, (u8)(count >> 8), (u8)count };
    queue_put(from, ADDRESS_BYTES);
    queue_put(rest, 4);
    queue_put(data, (u32)count);
    chipsharp_thread_port_unlock();
}
