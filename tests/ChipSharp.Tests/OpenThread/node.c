// A board of the OpenThread simulation tests (ThreadSimulationTests.cs): the shared Thread core
// (src/ChipSharp.Runtime.Shared/chipsharp_thread.c) and its OpenThread port (chipsharp_thread_openthread.c), as a chip has
// them, on OpenThread's simulated radio (its examples/platforms/simulation: the boards are programs of one PC, and the air
// between them is UDP on the PC's own loopback). It is a Linux program with a C library, and OpenThread runs in a thread of
// its own beside the program with a lock between them, as ESP-IDF runs it in a task of its own.
//
//   node [-s <speed>] <number>       board <number>, 1 to 33, whose flash is a file in ./tmp; OpenThread's clock <speed> times
//                                    as fast as the PC's
//
// Standard input has the commands, one a line, and each gives one line on standard output. The first word of most is what
// the function returned; bytes and addresses are hex digits.
//
//   has | state | error | address | leave | forget | close | export
//   create <name> <ms> | join <role> <ms> | code <code> <role> <ms> | import <hex> | open <port>
//   add <code> <ms>
//   send <address> <port> [hex]      the address, or "all" and "routers"
//   receive <ms>                     waits that long for a message: its length, address, port and bytes; -1 for none
//   wait <ms>                        lets that time pass on OpenThread's clock
//   until <state> <ms>               waits that long for the state: the state it is in at the end
//
// And what no ChipSharp program can do, for the other side of a test, with OpenThread's own functions:
//   admit <code>                     lets in every board with this joining code, as someone's app does, until the program ends
//   hurry                            becomes a router within a second when the network wants one (it takes up to two minutes)

#define _GNU_SOURCE
#include <fcntl.h>
#include <openthread-system.h>
#include <openthread/commissioner.h>
#include <openthread/dataset.h>
#include <openthread/instance.h>
#include <openthread/platform/alarm-milli.h>
#include <openthread/tasklet.h>
#include <openthread/thread_ftd.h>
#include <pthread.h>
#include <setjmp.h>
#include <signal.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/select.h>
#include <unistd.h>

// The core's functions, which ChipSharp.Library's ThreadNetwork calls.
int32_t ChipSharp_Runtime_ThreadHasNetwork(void);
int32_t ChipSharp_Runtime_ThreadCreate(const uint8_t *name, int32_t count, int32_t timeout);
int32_t ChipSharp_Runtime_ThreadJoin(int32_t role, int32_t timeout);
int32_t ChipSharp_Runtime_ThreadJoinWithCode(const uint8_t *code, int32_t count, int32_t role, int32_t timeout);
int32_t ChipSharp_Runtime_ThreadAddWithCode(const uint8_t *code, int32_t count, int32_t timeout);
int32_t ChipSharp_Runtime_ThreadImport(const uint8_t *credentials, int32_t count);
int32_t ChipSharp_Runtime_ThreadExport(uint8_t *credentials, int32_t count);
void ChipSharp_Runtime_ThreadLeave(void);
void ChipSharp_Runtime_ThreadForget(void);
int32_t ChipSharp_Runtime_ThreadState(void);
uint32_t ChipSharp_Runtime_ThreadAddress(int32_t part);
int32_t ChipSharp_Runtime_ThreadError(void);
void ChipSharp_Runtime_ThreadClose(void);
int32_t ChipSharp_Runtime_ThreadOpen(int32_t port);
int32_t ChipSharp_Runtime_ThreadSend(uint32_t to0, uint32_t to1, uint32_t to2, uint32_t to3, int32_t port,
                                     const uint8_t *data, int32_t count);
int32_t ChipSharp_Runtime_ThreadReceive(uint8_t *data, int32_t count);
uint32_t ChipSharp_Runtime_ThreadSender(int32_t part);
int32_t ChipSharp_Runtime_ThreadSenderPort(void);

// Of examples/platforms/simulation/system.c, which its header leaves out.
void otSysUpdateEvents(otInstance *instance, int *last, fd_set *reads, fd_set *writes, fd_set *errors,
                       struct timeval *timeout);
void otSysProcessEvents(otInstance *instance, const fd_set *reads, const fd_set *writes, const fd_set *errors);

static int argument_count;
static char **arguments;
static otInstance *instance;
static pthread_mutex_t mutex;
static pthread_t loop;
static int wake[2];                       // a byte here ends the loop's sleep

// What a ChipSharp program does where .NET would throw.
__attribute__((noreturn)) void chipsharp_fail(const char *message)
{
    printf("stopped %s\n", message);
    fflush(stdout);
    _exit(3);
}

// What the simulation's restart and its serial port want of a program: neither is used here.
jmp_buf gResetJump;

void otPlatUartSendDone(void)
{
}

void otPlatUartReceived(const uint8_t *data, uint16_t count)
{
    (void)data;
    (void)count;
}

// ---- The platform of chipsharp_thread_openthread.c ----------------------------------------------------------------------

void chipsharp_openthread_lock(void)
{
    pthread_mutex_lock(&mutex);
}

void chipsharp_openthread_unlock(void)
{
    pthread_mutex_unlock(&mutex);
}

// OpenThread's hook, for its loop and for what the program starts: as ESP-IDF's (components/openthread/src/
// esp_openthread_task_queue.c), one thing that ends the loop's sleep. A full pipe does already.
void otTaskletsSignalPending(otInstance *signalled)
{
    (void)signalled;
    ssize_t written = write(wake[1], "", 1);
    (void)written;
}

void chipsharp_openthread_wait(void)
{
    usleep(1000);
}

// ESP-IDF's loop (components/openthread/src/esp_openthread.cpp, esp_openthread_launch_mainloop): the lock is free while it
// sleeps.
static void *run(void *context)
{
    (void)context;
    for (;;)
    {
        fd_set reads, writes, errors;
        FD_ZERO(&reads);
        FD_ZERO(&writes);
        FD_ZERO(&errors);
        int last = -1;
        struct timeval timeout;
        pthread_mutex_lock(&mutex);
        otSysUpdateEvents(instance, &last, &reads, &writes, &errors, &timeout);
        pthread_mutex_unlock(&mutex);
        FD_SET(wake[0], &reads);
        if (select((last > wake[0] ? last : wake[0]) + 1, &reads, &writes, &errors, &timeout) < 0)
        {
            continue;
        }

        if (FD_ISSET(wake[0], &reads))
        {
            char bytes[64];
            ssize_t count = read(wake[0], bytes, sizeof bytes);
            (void)count;
        }

        pthread_mutex_lock(&mutex);
        otSysProcessEvents(instance, &reads, &writes, &errors);
        otTaskletsProcess(instance);
        pthread_mutex_unlock(&mutex);
    }

    return 0;
}

otInstance *chipsharp_openthread_begin(void)
{
    pthread_mutexattr_t attributes;
    pthread_mutexattr_init(&attributes);
    pthread_mutexattr_settype(&attributes, PTHREAD_MUTEX_RECURSIVE);
    pthread_mutex_init(&mutex, &attributes);
    if (pipe2(wake, O_NONBLOCK) != 0)
    {
        chipsharp_fail("no pipe");
    }

    pthread_mutex_lock(&mutex);
    otSysInit(argument_count, arguments);
    instance = otInstanceInitSingle();
    if (pthread_create(&loop, 0, run, 0) != 0)
    {
        chipsharp_fail("no thread");
    }

    // the simulation's clock is a signal, which must not end this thread's wait for a command
    sigset_t signals;
    sigfillset(&signals);
    pthread_sigmask(SIG_BLOCK, &signals, 0);
    pthread_mutex_unlock(&mutex);
    return instance;
}

// ---- The commands -------------------------------------------------------------------------------------------------------

static uint8_t bytes[4096];

static void result(int32_t ok)
{
    printf("%d %d\n", ok, ChipSharp_Runtime_ThreadError());
}

static int32_t number(const char *text)
{
    return text != 0 ? (int32_t)strtol(text, 0, 10) : 0;
}

static int32_t parse(const char *hex, uint8_t *to)
{
    int32_t count = 0;
    unsigned value;
    while (hex != 0 && sscanf(hex + 2 * count, "%2x", &value) == 1)
    {
        to[count++] = (uint8_t)value;
    }

    return count;
}

static void print(const uint8_t *data, int32_t count)
{
    for (int32_t i = 0; i < count; i++)
    {
        printf("%02x", data[i]);
    }
}

static void print_address(uint32_t (*part_of)(int32_t))
{
    for (int32_t part = 0; part < 4; part++) // in this order, as ThreadNetwork.Address asks for them
    {
        printf("%08x", part_of(part));
    }
}

static void pass(uint32_t milliseconds)
{
    uint32_t start = otPlatAlarmMilliGetNow();
    while (otPlatAlarmMilliGetNow() - start < milliseconds)
    {
        chipsharp_openthread_wait();
    }
}

static void send_message(const char *to, const char *port, const char *hex)
{
    uint32_t parts[4] = { 0 };
    if (strcmp(to, "all") == 0 || strcmp(to, "routers") == 0)
    {
        parts[0] = 0xFF030000u;           // Ipv6Address.AllNodes and AllRouters
        parts[3] = to[0] == 'a' ? 1 : 2;
    }
    else
    {
        sscanf(to, "%8x%8x%8x%8x", &parts[0], &parts[1], &parts[2], &parts[3]);
    }

    result(ChipSharp_Runtime_ThreadSend(parts[0], parts[1], parts[2], parts[3], number(port), bytes, parse(hex, bytes)));
}

static void receive_message(uint32_t milliseconds)
{
    uint32_t start = otPlatAlarmMilliGetNow();
    int32_t count;
    while ((count = ChipSharp_Runtime_ThreadReceive(bytes, sizeof bytes)) < 0
        && otPlatAlarmMilliGetNow() - start < milliseconds)
    {
        chipsharp_openthread_wait();
    }

    printf("%d", count);
    if (count >= 0)
    {
        printf(" ");
        print_address(ChipSharp_Runtime_ThreadSender);
        printf(" %d ", ChipSharp_Runtime_ThreadSenderPort());
        print(bytes, count);
    }

    printf("\n");
}

#if OPENTHREAD_FTD
static void admit(const char *code)
{
    chipsharp_openthread_lock();
    otError error = otCommissionerGetState(instance) == OT_COMMISSIONER_STATE_DISABLED
        ? otCommissionerStart(instance, 0, 0, 0)
        : OT_ERROR_NONE;
    otTaskletsSignalPending(instance);
    chipsharp_openthread_unlock();
    for (int32_t i = 0; i < 100 && error == OT_ERROR_NONE; i++)
    {
        chipsharp_openthread_lock();
        otCommissionerState state = otCommissionerGetState(instance);
        chipsharp_openthread_unlock();
        if (state == OT_COMMISSIONER_STATE_ACTIVE)
        {
            break;
        }

        pass(100);
    }

    chipsharp_openthread_lock();
    error = error == OT_ERROR_NONE ? otCommissionerAddJoiner(instance, 0, code, 600) : error;
    otTaskletsSignalPending(instance);
    chipsharp_openthread_unlock();
    printf("%d %d\n", error == OT_ERROR_NONE, (int)error);
}
#endif

static void command(char *line)
{
    char *words[5] = { 0 };
    int count = 0;
    for (char *word = strtok(line, " \r\n"); word != 0 && count < 5; word = strtok(0, " \r\n"))
    {
        words[count++] = word;
    }

    const char *name = count > 0 ? words[0] : "";
    if (strcmp(name, "has") == 0)
    {
        printf("%d\n", ChipSharp_Runtime_ThreadHasNetwork());
    }
    else if (strcmp(name, "state") == 0)
    {
        printf("%d\n", ChipSharp_Runtime_ThreadState());
    }
    else if (strcmp(name, "error") == 0)
    {
        printf("%d\n", ChipSharp_Runtime_ThreadError());
    }
    else if (strcmp(name, "address") == 0)
    {
        print_address(ChipSharp_Runtime_ThreadAddress);
        printf("\n");
    }
    else if (strcmp(name, "leave") == 0)
    {
        ChipSharp_Runtime_ThreadLeave();
        printf("done\n");
    }
    else if (strcmp(name, "forget") == 0)
    {
        ChipSharp_Runtime_ThreadForget();
        printf("done\n");
    }
    else if (strcmp(name, "close") == 0)
    {
        ChipSharp_Runtime_ThreadClose();
        printf("done\n");
    }
    else if (strcmp(name, "export") == 0)
    {
        int32_t length = ChipSharp_Runtime_ThreadExport(bytes, 254);
        printf("%d %d ", length, ChipSharp_Runtime_ThreadError());
        print(bytes, length);
        printf("\n");
    }
    else if (strcmp(name, "create") == 0 && count == 3)
    {
        result(ChipSharp_Runtime_ThreadCreate((const uint8_t *)words[1], (int32_t)strlen(words[1]), number(words[2])));
    }
    else if (strcmp(name, "join") == 0 && count == 3)
    {
        result(ChipSharp_Runtime_ThreadJoin(number(words[1]), number(words[2])));
    }
    else if (strcmp(name, "code") == 0 && count == 4)
    {
        result(ChipSharp_Runtime_ThreadJoinWithCode((const uint8_t *)words[1], (int32_t)strlen(words[1]), number(words[2]),
            number(words[3])));
    }
    else if (strcmp(name, "add") == 0 && count == 3)
    {
        result(ChipSharp_Runtime_ThreadAddWithCode((const uint8_t *)words[1], (int32_t)strlen(words[1]), number(words[2])));
    }
    else if (strcmp(name, "import") == 0 && count == 2)
    {
        result(ChipSharp_Runtime_ThreadImport(bytes, parse(words[1], bytes)));
    }
    else if (strcmp(name, "open") == 0 && count == 2)
    {
        result(ChipSharp_Runtime_ThreadOpen(number(words[1])));
    }
    else if (strcmp(name, "send") == 0 && count >= 3)
    {
        send_message(words[1], words[2], words[3]);
    }
    else if (strcmp(name, "receive") == 0 && count == 2)
    {
        receive_message((uint32_t)number(words[1]));
    }
    else if (strcmp(name, "wait") == 0 && count == 2)
    {
        pass((uint32_t)number(words[1]));
        printf("done\n");
    }
    else if (strcmp(name, "until") == 0 && count == 3)
    {
        uint32_t start = otPlatAlarmMilliGetNow();
        while (ChipSharp_Runtime_ThreadState() != number(words[1])
            && otPlatAlarmMilliGetNow() - start < (uint32_t)number(words[2]))
        {
            chipsharp_openthread_wait();
        }

        printf("%d\n", ChipSharp_Runtime_ThreadState());
    }
#if OPENTHREAD_FTD
    else if (strcmp(name, "admit") == 0 && count == 2)
    {
        admit(words[1]);
    }
    else if (strcmp(name, "hurry") == 0)
    {
        chipsharp_openthread_lock();
        otThreadSetRouterSelectionJitter(instance, 1);
        chipsharp_openthread_unlock();
        printf("done\n");
    }
#endif
    else
    {
        printf("unknown %s\n", name);
    }

    fflush(stdout);
}

int main(int count, char **values)
{
    argument_count = count;
    arguments = values;
    ChipSharp_Runtime_ThreadHasNetwork(); // OpenThread begins
    static char line[8192];
    while (fgets(line, sizeof line, stdin) != 0)
    {
        command(line);
    }

    fflush(stdout);
    _exit(0);
}
