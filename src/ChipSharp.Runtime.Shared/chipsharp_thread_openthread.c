// ChipSharp runtime, shared by every runtime whose Thread radio runs OpenThread: the port of the shared core
// (src/ChipSharp.Runtime.Shared/chipsharp_thread.c, whose top says what a port is) over OpenThread's own public functions
// (its include/openthread/*.h) and nothing else of the chip or its SDK. What it does was read in OpenThread's sources and
// tried on them: ESP-IDF 6.1.1's copy, github.com/espressif/openthread at 43cc05a9, on OpenThread's simulated radio
// (tests/ChipSharp.Tests/OpenThread).
//
// Nothing here is static but a message's bytes and a few numbers; OpenThread has its own memory.
//
// ---- The platform: what each chip's small file gives this one ---------------------------------------------------------
//
//   chipsharp_openthread_begin()     the radio and OpenThread set up and OpenThread's loop running, its network and its IPv6
//                                    still off: OpenThread's instance. Once, before every other function here
//   chipsharp_openthread_lock()      OpenThread for this task alone. The same task may take it again inside (OpenThread calls
//   chipsharp_openthread_unlock()    the functions below with it held). It guards the core's state and messages as well
//   chipsharp_openthread_wait()      a few milliseconds pass, in which OpenThread's loop runs; never with the lock held
//   otTaskletsSignalPending()        OpenThread's own hook: ends the sleep of its loop, which then looks again at how long it
//                                    may sleep. A timer that is started here does not (ESP-IDF's loop sleeps up to 10
//                                    seconds), so what starts something calls it. ESP-IDF has it; OpenThread's own does
//                                    nothing
//
// And CHIPSHARP_THREAD_CODES, which a platform defines as 0 for a program that never calls JoinWithCode, when its OpenThread
// is built without a joiner (OPENTHREAD_CONFIG_JOINER_ENABLE, which no public header tells).
//
// ---- What OpenThread does that a reader may not expect -----------------------------------------------------------------
//
//   - A board that joined by code keeps only a key, a channel and a PAN ID until it is in the network, whose router then
//     gives it the rest. Such a board keeps a network (it joins again after a restart), but there is nothing whole to export.
//   - The joiner gives up after one look around when nobody lets the board in yet, so the wait starts it again.
//   - Erasing what a board keeps leaves in memory what it was in the old network. The next network overwrites that, but a
//     former leader first looks for its old one: Create takes about 15 seconds then, and 7 on a new board.
//   - It says a message to all boards is on its way and then drops it when it has more than 1224 bytes (its multicast option
//     makes it longer than an IPv6 message may be): ThreadNetwork.MaxMessage is that.
//   - Credentials with no active timestamp (a hand-made dataset; every network's own have one) join a network, and never
//     lead one.

#include <openthread/dataset.h>
#include <openthread/dataset_ftd.h>
#include <openthread/instance.h>
#include <openthread/ip6.h>
#include <openthread/joiner.h>
#include <openthread/link.h>
#include <openthread/message.h>
#include <openthread/platform/alarm-milli.h>
#include <openthread/tasklet.h>
#include <openthread/thread.h>
#include <openthread/thread_ftd.h>
#include <openthread/udp.h>
#include <string.h>

typedef __UINT8_TYPE__ u8;
typedef __UINT16_TYPE__ u16;
typedef __INT32_TYPE__ s32;
typedef __UINT32_TYPE__ u32;

// The platform's functions (see the top).
otInstance *chipsharp_openthread_begin(void);
void chipsharp_openthread_lock(void);
void chipsharp_openthread_unlock(void);
void chipsharp_openthread_wait(void);

// The shared core's functions for its port (chipsharp_thread.c).
void chipsharp_thread_changed(s32 state, const u8 *address);
void chipsharp_thread_admitted(s32 taken);
void chipsharp_thread_received(const u8 *from, s32 port, const u8 *data, s32 count);

#ifndef CHIPSHARP_THREAD_CODES
#define CHIPSHARP_THREAD_CODES 1
#endif

// ThreadRole's numbers.
#define ROLE_SLEEPY 0
#define ROLE_ROUTER 2

// ThreadNetworkState's numbers are OpenThread's own.
_Static_assert(OT_DEVICE_ROLE_DISABLED == 0 && OT_DEVICE_ROLE_DETACHED == 1 && OT_DEVICE_ROLE_CHILD == 2
    && OT_DEVICE_ROLE_ROUTER == 3 && OT_DEVICE_ROLE_LEADER == 4, "ThreadNetworkState has other numbers");

#define MESSAGE_BYTES 1232        // the longest that can come: the core's
#define CODE_MAXIMUM 32

// How often a sleepy end device asks its router for messages, in milliseconds: what ESP-IDF's sleepy examples ask
// (examples/openthread/ot_sleepy_device). OpenThread's own is close to four minutes.
#define SLEEPY_POLL 3000

static otInstance *thread;
static otUdpSocket own_socket;
static u8 taken[MESSAGE_BYTES];           // the message being taken, only ever with the lock held
#if CHIPSHARP_THREAD_CODES
static char joining_code[CODE_MAXIMUM + 1]; // and these two
static s32 admitting;                     // a code is being tried: 1 the joiner runs, 2 it found nobody and starts again
#endif

// The lock given back after something was started or stopped: OpenThread's loop has work now, or sleeps for another time.
static void unlock_and_wake(void)
{
    otTaskletsSignalPending(thread);
    chipsharp_openthread_unlock();
}

// ---- What OpenThread tells: with the lock held --------------------------------------------------------------------------

static void tell_state(void)
{
    chipsharp_thread_changed((s32)otThreadGetDeviceRole(thread), otThreadGetMeshLocalEid(thread)->mFields.m8);
}

static void on_changed(otChangedFlags flags, void *context)
{
    (void)context;
    if (flags & (OT_CHANGED_THREAD_ROLE | OT_CHANGED_THREAD_ML_ADDR))
    {
        tell_state();
    }
}

static void on_message(void *context, otMessage *message, const otMessageInfo *info)
{
    (void)context;
    s32 count = otMessageGetLength(message) - otMessageGetOffset(message);
    if (count >= 0 && count <= MESSAGE_BYTES
        && otMessageRead(message, otMessageGetOffset(message), taken, (u16)count) == count)
    {
        chipsharp_thread_received(info->mPeerAddr.mFields.m8, info->mPeerPort, taken, count);
    }
}

#if CHIPSHARP_THREAD_CODES
static void on_joiner(otError result, void *context)
{
    (void)context;
    if (admitting == 0)
    {
        return; // stopped
    }

    if (result == OT_ERROR_NONE || result == OT_ERROR_SECURITY)
    {
        admitting = 0;
        chipsharp_thread_admitted(result == OT_ERROR_NONE);
        return;
    }

    admitting = 2; // nobody lets it in yet, or an answer got lost
}
#endif

// ---- The network ------------------------------------------------------------------------------------------------------

void chipsharp_thread_port_begin(void)
{
    thread = chipsharp_openthread_begin();
    chipsharp_openthread_lock();
    (void)otSetStateChangedCallback(thread, on_changed, 0);
    chipsharp_openthread_unlock();
}

void chipsharp_thread_port_poll(void)
{
    // OpenThread's loop runs beside the program
}

#if CHIPSHARP_THREAD_CODES
static s32 start_joiner(void)
{
    admitting = 1;
    if (otJoinerStart(thread, joining_code, 0, 0, 0, 0, 0, on_joiner, 0) == OT_ERROR_NONE)
    {
        return 1;
    }

    admitting = 0;
    return 0;
}
#endif

void chipsharp_thread_port_wait(void)
{
#if CHIPSHARP_THREAD_CODES
    chipsharp_openthread_lock();
    if (admitting == 2)
    {
        if (start_joiner())
        {
            otTaskletsSignalPending(thread);
        }
        else
        {
            admitting = 2; // at the next wait
        }
    }

    chipsharp_openthread_unlock();
#endif
    chipsharp_openthread_wait();
}

u32 chipsharp_thread_port_now(void)
{
    return otPlatAlarmMilliGetNow();
}

s32 chipsharp_thread_port_credentials(u8 *data)
{
    otOperationalDatasetTlvs kept;
    chipsharp_openthread_lock();
    s32 count = otDatasetGetActiveTlvs(thread, &kept) == OT_ERROR_NONE ? kept.mLength : 0;
    if (data != 0)
    {
        // whole ones only (see the top)
        count = count > 0 && otDatasetIsCommissioned(thread) ? count : 0;
        memcpy(data, kept.mTlvs, (size_t)count);
    }

    chipsharp_openthread_unlock();
    return count;
}

s32 chipsharp_thread_port_create(const u8 *name, s32 count)
{
#if OPENTHREAD_FTD
    otOperationalDataset made;
    if (count < 1 || count > OT_NETWORK_NAME_MAX_SIZE)
    {
        return 0;
    }

    chipsharp_openthread_lock();
    s32 ok = otDatasetCreateNewNetwork(thread, &made) == OT_ERROR_NONE;
    if (ok)
    {
        memset(&made.mNetworkName, 0, sizeof made.mNetworkName);
        memcpy(made.mNetworkName.m8, name, (size_t)count);
        made.mComponents.mIsNetworkNamePresent = true;
        ok = otDatasetSetActive(thread, &made) == OT_ERROR_NONE && otDatasetIsCommissioned(thread);
    }

    chipsharp_openthread_unlock();
    return ok;
#else
    // the smaller OpenThread for end devices cannot lead a network; a program that calls Create is built with the other
    (void)name;
    (void)count;
    return 0;
#endif
}

s32 chipsharp_thread_port_import(const u8 *data, s32 count)
{
    otOperationalDatasetTlvs given;
    if (count < 1 || count > (s32)sizeof given.mTlvs)
    {
        return 0;
    }

    memset(&given, 0, sizeof given);
    memcpy(given.mTlvs, data, (size_t)count);
    given.mLength = (u8)count;
    chipsharp_openthread_lock();
    s32 ok = otDatasetSetActiveTlvs(thread, &given) == OT_ERROR_NONE && otDatasetIsCommissioned(thread);
    chipsharp_openthread_unlock();
    return ok;
}

void chipsharp_thread_port_forget(void)
{
    chipsharp_openthread_lock();
    (void)otInstanceErasePersistentInfo(thread);
    unlock_and_wake();
}

s32 chipsharp_thread_port_start(s32 role)
{
    otLinkModeConfig mode;
    memset(&mode, 0, sizeof mode);
    mode.mRxOnWhenIdle = role != ROLE_SLEEPY;
    mode.mDeviceType = role == ROLE_ROUTER;
    mode.mNetworkData = role == ROLE_ROUTER;
    chipsharp_openthread_lock();
    s32 ok = otLinkSetPollPeriod(thread, role == ROLE_SLEEPY ? SLEEPY_POLL : 0) == OT_ERROR_NONE
        && otThreadSetLinkMode(thread, mode) == OT_ERROR_NONE
        && otIp6SetEnabled(thread, true) == OT_ERROR_NONE
        && otThreadSetEnabled(thread, true) == OT_ERROR_NONE;

    // at once, not when OpenThread's loop tells: a change of role may have taken the board out of the network
    tell_state();
    unlock_and_wake();
    return ok;
}

void chipsharp_thread_port_stop(void)
{
    chipsharp_openthread_lock();
    (void)otThreadSetEnabled(thread, false);
    (void)otIp6SetEnabled(thread, false);
    tell_state();
    unlock_and_wake();
}

#if CHIPSHARP_THREAD_CODES
s32 chipsharp_thread_port_admit(const u8 *code, s32 count)
{
    if (count < 1 || count > CODE_MAXIMUM)
    {
        return 0;
    }

    chipsharp_openthread_lock();
    memcpy(joining_code, code, (size_t)count);
    joining_code[count] = 0;
    s32 ok = otIp6SetEnabled(thread, true) == OT_ERROR_NONE && start_joiner();
    unlock_and_wake();
    return ok;
}

void chipsharp_thread_port_admit_stop(void)
{
    chipsharp_openthread_lock();
    admitting = 0;
    otJoinerStop(thread);
    (void)otIp6SetEnabled(thread, false);
    memset(joining_code, 0, sizeof joining_code);
    unlock_and_wake();
}
#else
// the core has these two for JoinWithCode alone
s32 chipsharp_thread_port_admit(const u8 *code, s32 count)
{
    (void)code;
    (void)count;
    return 0;
}

void chipsharp_thread_port_admit_stop(void)
{
}
#endif

// ---- The messages -----------------------------------------------------------------------------------------------------

s32 chipsharp_thread_port_open(s32 port)
{
    otSockAddr own;
    memset(&own, 0, sizeof own);
    own.mPort = (u16)port;
    chipsharp_openthread_lock();
    s32 ok = !otUdpIsPortInUse(thread, (u16)port) && otUdpOpen(thread, &own_socket, on_message, 0) == OT_ERROR_NONE;
    if (ok && otUdpBind(thread, &own_socket, &own, OT_NETIF_THREAD_INTERNAL) != OT_ERROR_NONE)
    {
        (void)otUdpClose(thread, &own_socket);
        ok = 0;
    }

    chipsharp_openthread_unlock();
    return ok;
}

void chipsharp_thread_port_close(void)
{
    chipsharp_openthread_lock();
    (void)otUdpClose(thread, &own_socket);
    chipsharp_openthread_unlock();
}

s32 chipsharp_thread_port_send(const u8 *to, s32 port, const u8 *data, s32 count)
{
    otMessageInfo info;
    memset(&info, 0, sizeof info);
    memcpy(info.mPeerAddr.mFields.m8, to, sizeof info.mPeerAddr.mFields.m8);
    info.mPeerPort = (u16)port;
    chipsharp_openthread_lock();
    otMessage *message = otUdpNewMessage(thread, 0);
    s32 ok = message != 0 && otMessageAppend(message, data, (u16)count) == OT_ERROR_NONE
        && otUdpSend(thread, &own_socket, message, &info) == OT_ERROR_NONE;
    if (!ok && message != 0)
    {
        otMessageFree(message); // otUdpSend keeps only what it sends
    }

    unlock_and_wake();
    return ok;
}

// ---- The core's lock --------------------------------------------------------------------------------------------------

void chipsharp_thread_port_lock(void)
{
    chipsharp_openthread_lock();
}

void chipsharp_thread_port_unlock(void)
{
    chipsharp_openthread_unlock();
}
