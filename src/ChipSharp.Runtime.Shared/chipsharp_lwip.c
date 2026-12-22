// ChipSharp's own IP stack over a chip's Ethernet MAC (native Ethernet B: the STM32H743's ETH): lwIP 2.1.3 with no OS
// (NO_SYS 1, lwipopts.h) and its raw API, under the two things a program uses:
//   - Net: the port of the shared core (src/ChipSharp.Runtime.Shared/chipsharp_net.c, whose top says what a port is),
//     the 17 chipsharp_net_port_ functions; espidf_net.c, the port over lwIP's sockets, is the model of what each gives
//   - Ethernet: the hardware contract's Ethernet section (chipsharp_hardware.h), as espidf_ethernet.c gives it on ESP-IDF
// and over the MAC driver of chipsharp_eth.h (src/ChipSharp.Runtime.Stm32h743/stm32h743_eth.c; on the PC a test's
// stand-in, tests/ChipSharp.Tests/Ethernet/LwipPortHostTests.cs).
//
// Freestanding: lwIP's headers and chipsharp_eth.h, no C library; no heap of ChipSharp's (lwIP's own heap and pools,
// static arrays: lwipopts.h). Clean under -Wall -Wextra -Werror with clang. Sources: lwIP 2.1.3 (src/core, src/include):
// the functions named below, by file, and doc/NO_SYS_SampleCode.c, the shape of a port with no OS that this one keeps
// (frames into PBUF_POOL buffers, the link polled, sys_check_timeouts in the program's own loop, a chain copied into one
// frame for the MAC).
//
// ---- When lwIP runs -------------------------------------------------------------------------------------------------
//
// Only inside the program's own calls (NO_SYS: lwIP must never be entered from two places at once, and no interrupt
// touches it). The service point, chipsharp_lwip_service, runs at each turn of every wait (Net's port's wait and
// resolve, the Connects) and first in each call that reads or sends (the port's accept, send, recv, available, sendto,
// recvfrom; Ethernet's IsConnected and Address):
//   - the link: chipsharp_eth_link_up polled, lwIP told of each change (netif_set_link_up, _down: netif.c; the up starts
//     DHCP again, dhcp_network_changed, so a cable put back brings the address back by itself)
//   - the frames that came: each copied by the driver into a pool buffer (PBUF_POOL, one whole frame:
//     PBUF_POOL_BUFSIZE) and given to lwIP (netif->input, ethernet_input: ethernet.c), at most FRAMES_PER_SERVICE a turn
//   - the loopback: what the board sent to itself (netif_poll: netif.c; LWIP_NETIF_LOOPBACK)
//   - lwIP's timers (sys_check_timeouts: timeouts.c; TCP's, ARP's, DHCP's and DNS's), on sys_now, the driver's clock
// A wait is a loop of service points until what it waits for is there or its time has run out: the program does nothing
// else meanwhile, as with every waiting call of ChipSharp. lwIP's callbacks (below) only note what happened in this
// file's tables; they never run the service again (in_service), nor does a frame's sending.
//
// ---- The interface ------------------------------------------------------------------------------------------------
//
// One Ethernet interface, the default (netif_add, netif_set_default: netif.c), added at the first Connect after
// lwip_init (init.c): ARP and broadcast (NETIF_FLAG_ETHARP, _ETHERNET, _BROADCAST), MTU 1500, the MAC address
// chipsharp_eth_start writes. A frame lwIP sends (linkoutput) goes to chipsharp_eth_send whole: a chain of buffers is
// copied into one frame first; while the MAC has no free descriptor the send is tried again for SEND_WAIT_MS, then the
// frame is dropped with ERR_MEM (TCP keeps its segment and sends it again: tcp_output; Net.Send hears it and waits).
//
// ---- Net ----------------------------------------------------------------------------------------------------------
//
// A static table of handles (HANDLES: Net's sockets and the connections waiting for Accept), each a TCP connection, a
// listener or a UDP socket around its pcb; the core's handle is the handle's address. What each keeps:
//   - a connection: whether it is made (tcp_connect's callback, or accepted), the peer's FIN (tcp_recv with no buffer),
//     the error that ended it (tcp_err: ERR_RST, a reset; ERR_ABRT, lwIP gave up or the address went; the pcb is freed
//     then: tcp.h), and the bytes that came and were not read, a chain. The bytes are copied into lwIP's heap as they
//     come (pbuf_clone), so the pool buffers go back at once: a connection the program does not read holds heap, not
//     the buffers every frame needs. When the heap is full the bytes are refused (ERR_MEM) and lwIP offers them again
//     (tcp_in.c, refused_data). The window opens by what Read takes (tcp_recved), so a peer sends at most TCP_WND
//     unread bytes. Write copies (TCP_WRITE_FLAG_COPY) as many as the send buffer takes (tcp_sndbuf, tcp_sndqueuelen)
//     and sends them (tcp_output); none fit: 0, and the core waits for room
//   - a listener: its pcb (tcp_listen_with_backlog_and_err frees the one before, tcp.c), SOF_REUSEADDR set, and the
//     connections accepted by lwIP that wait for Net.Accept, at most CHIPSHARP_LWIP_BACKLOG of all listeners together.
//     Each one is a handle from the start, so bytes that come before Accept are kept; it stays in the backlog
//     (tcp_backlog_delayed) until Accept takes it (tcp_backlog_accepted), as lwIP's netconn does (api_msg.c). Past
//     that lwIP drops the SYN (tcp_listen_input) or, with no handle left, the accept callback's error resets it
//     (tcp_in.c, SYN_RCVD)
//   - a UDP socket: its pcb bound to every address (udp_bind), and the datagrams that came, at most DATAGRAMS, the
//     oldest first, each copied into the heap with its sender (one past that is dropped, as a full socket buffer drops)
// Close: a connection's callbacks are cleared and it is closed (tcp_close: a FIN after what was written; a RST when
// bytes that came were not read, as lwIP's sockets do; tcp_abort when lwIP has no memory to close it), its unread bytes
// freed; a listener's waiting connections are closed with it; a UDP pcb is removed (udp_remove).
// Errors, from lwIP's err_t (net_error): ERR_RTE Unreachable, ERR_USE InUse, ERR_MEM and ERR_BUF NoSocket (the stack
// has none left), ERR_ABRT, ERR_RST, ERR_CLSD and ERR_CONN Closed, a connect's ERR_RST Refused and ERR_ABRT Timeout
// (lwIP's SYNs ran out), ERR_IF NoNetwork, the others Failed.
// Names (Resolve, only the names the core does not read as dotted numbers): lwIP's DNS client (dns_gethostbyname:
// dns.c) with a callback that keeps the answer of the query asked last (a late answer to one whose time ran out is
// dropped); the cache answers at once; no name server: NotFound; no answer in the time: Timeout.
// No network until a Connect returned true and since no Disconnect (started): begin and open say NoNetwork, so do
// Send and Resolve; the core asks begin only until its first success, so these ask themselves.
//
// ---- Ethernet -----------------------------------------------------------------------------------------------------
//
// As espidf_ethernet.c: Connect (DHCP: dhcp_start, dhcp.c, the client's state in this file, dhcp_set_struct) and the
// fixed form (netif_set_addr; the name server, dns_setserver) each leave first when started, start the MAC
// (chipsharp_eth_start: 0, no PHY, is false at once), bring the interface up and wait, at most the program's
// milliseconds on the driver's clock (its whole milliseconds, and one more, as the one now in had begun before the
// call), for the link and an address from DHCP (dhcp_supplied_address), or for the link alone; the time runs out:
// stopped, false. IsConnected: a Connect gave true, no Disconnect since, the link up and an address held (a cable back
// makes it true again by itself, lwIP's DHCP asking again at the link's return). IsConnected and Address run the
// service too, so a program that polls IsConnected keeps lwIP going; from an interrupt's handler or inside
// Interrupts.Off (chipsharp_eth_can_wait 0) they only read. Disconnect: DHCP's lease released (dhcp_release_and_stop:
// a DHCPRELEASE, the address cleared), the address cleared (lwIP aborts the connections over it:
// tcp_netif_ip_addr_changed, tcp.c), the interface down, the MAC stopped (chipsharp_eth_stop). The Connects and
// Disconnect stop the program with a message inside Interrupts.Off, as Net's waiting calls do (the core's ready).
// An address is a u32 with its first byte in the highest 8 bits; lwIP's ip4_addr_t keeps it in network order
// (lwip_htonl).

#include "lwip/init.h"
#include "lwip/netif.h"
#include "lwip/pbuf.h"
#include "lwip/ip_addr.h"
#include "lwip/tcp.h"
#include "lwip/udp.h"
#include "lwip/dns.h"
#include "lwip/dhcp.h"
#include "lwip/etharp.h"
#include "lwip/timeouts.h"
#include "netif/ethernet.h"
#include "chipsharp_eth.h"

__attribute__((noreturn)) void chipsharp_fail(const char *message);

// The service point (the top): run at every call of Ethernet and Net, and each turn of their waits.
void chipsharp_lwip_service(void);

// The core's port (chipsharp_net.c, the same declarations).
s32_t chipsharp_net_port_begin(void);
u32_t chipsharp_net_port_now(void);
s32_t chipsharp_net_port_can_wait(void);
s32_t chipsharp_net_port_resolve(const u8_t *name, s32_t count, u32_t *address, s32_t timeout);
s32_t chipsharp_net_port_open(s32_t udp, uintptr_t *handle);
s32_t chipsharp_net_port_connect(uintptr_t handle, u32_t address, s32_t port);
s32_t chipsharp_net_port_wait(uintptr_t handle, s32_t what, s32_t timeout);
s32_t chipsharp_net_port_result(uintptr_t handle);
s32_t chipsharp_net_port_listen(uintptr_t handle, s32_t port);
s32_t chipsharp_net_port_accept(uintptr_t handle, uintptr_t *accepted, u32_t *address, s32_t *port);
s32_t chipsharp_net_port_send(uintptr_t handle, const u8_t *data, s32_t count);
s32_t chipsharp_net_port_recv(uintptr_t handle, u8_t *data, s32_t count, s32_t peek);
s32_t chipsharp_net_port_available(uintptr_t handle);
s32_t chipsharp_net_port_bind(uintptr_t handle, s32_t port);
s32_t chipsharp_net_port_sendto(uintptr_t handle, u32_t address, s32_t port, const u8_t *data, s32_t count);
s32_t chipsharp_net_port_recvfrom(uintptr_t handle, u8_t *data, s32_t count, u32_t *address, s32_t *port);
void chipsharp_net_port_close(uintptr_t handle);

// NetError's numbers (chipsharp_net.c).
#define NET_TIMEOUT 1
#define NET_NOT_FOUND 2
#define NET_REFUSED 3
#define NET_UNREACHABLE 4
#define NET_CLOSED 5
#define NET_NO_NETWORK 6
#define NET_NO_SOCKET 7
#define NET_IN_USE 8
#define NET_FAILED 10

// What chipsharp_net_port_wait waits for (chipsharp_net.c).
#define WAIT_READ 1
#define WAIT_WRITE 2

// A handle's kinds.
#define KIND_FREE 0
#define KIND_TCP 1
#define KIND_LISTENER 2
#define KIND_UDP 3

// Net's sockets and the connections waiting for Accept (lwipopts.h).
#define HANDLES (CHIPSHARP_NET_SOCKETS + CHIPSHARP_LWIP_BACKLOG)

#define DATAGRAMS 4           // the datagrams a UDP socket keeps until Receive
#define NAME_BYTES 253        // the most bytes of a host's name (ChipSharp.Library's limit)
#define FRAMES_PER_SERVICE 8  // the frames one service point gives lwIP: then its timers have their turn
#define SEND_WAIT_MS 3        // how long a frame waits for the MAC's room (at least 2 ms: a whole frame at 10 Mbit/s)
#define FRAME_BYTES 1514      // an Ethernet frame without its FCS, the most linkoutput sends (MTU 1500 and 14)

// The Connects' and Disconnect's message inside Interrupts.Off (the core's, for Net).
#define CANNOT_WAIT(member)                                                                                            \
    "System.InvalidOperationException: " member " waits for the network, which it cannot do while Interrupts.Off "    \
    "holds the interrupts off: call it after Interrupts.Restore."

typedef struct
{
    struct pbuf *p;  // the bytes, in lwIP's heap
    u32_t address;   // the sender
    u16_t port;
} datagram;

typedef struct entry entry;
struct entry
{
    u8_t kind;
    u8_t connected;   // a connection is made: tcp_connect's callback came, or lwIP accepted it
    u8_t peer_closed; // a connection's peer sent its FIN: once its bytes are read, Read gives the end
    u8_t waiting;     // a connection lwIP accepted that waits in a listener's queue for Net.Accept
    err_t error;      // what ended a connection (tcp_err), its pcb gone; ERR_OK while none
    union
    {
        struct tcp_pcb *tcp; // a connection's or a listener's; NULL once lwIP ended it
        struct udp_pcb *udp;
    } pcb;
    union
    {
        struct pbuf *received; // a connection: the bytes not read yet, a chain in lwIP's heap
        struct
        {
            datagram queue[DATAGRAMS];
            u8_t first;
            u8_t count;
        } udp;
        struct
        {
            entry *queue[CHIPSHARP_LWIP_BACKLOG];
            u8_t count;
        } listener;
    } in;
    u32_t remote_address; // an accepted connection's peer, kept for Accept
    u16_t remote_port;
};

static entry entries[HANDLES];
static u8_t waiting_total; // the connections waiting for Accept, of every listener

static struct netif netif;
static struct dhcp dhcp_state;    // DHCP's client, static rather than from lwIP's heap (dhcp_set_struct)
static struct pbuf *spare;        // the pool buffer the next frame comes into
static u8_t frame[FRAME_BYTES];   // a frame lwIP gave as a chain, in one piece for the MAC
static u8_t initialized;          // lwip_init ran and the interface is added
static u8_t started;              // the MAC started and the interface up: from a Connect to its leave
static u8_t wanted;               // a Connect gave 1, and no Disconnect or Connect came since
static u8_t in_service;           // inside chipsharp_lwip_service

// The answer of the query asked last (chipsharp_net_port_resolve).
static u32_t dns_query;
static u8_t dns_done;
static u32_t dns_answer;

// ---- Addresses ------------------------------------------------------------------------------------------------------

// The contract's order (the first byte highest) to lwIP's (network order in memory), and back.
static void to_lwip(ip4_addr_t *lwip, u32_t address)
{
    ip4_addr_set_u32(lwip, lwip_htonl(address));
}

static u32_t from_lwip(const ip4_addr_t *lwip)
{
    return lwip_ntohl(ip4_addr_get_u32(lwip));
}

// ---- Failures -------------------------------------------------------------------------------------------------------

// LWIP_PLATFORM_ASSERT (chipsharp_lwip_arch.h): lwIP's message after ChipSharp's start.
__attribute__((noreturn)) void chipsharp_lwip_assert(const char *message)
{
    static const char start[] = "System.InvalidOperationException: lwIP's own check failed: ";
    static char text[sizeof start + 120];
    unsigned int n = 0;
    for (const char *c = start; *c != 0; c++)
    {
        text[n++] = *c;
    }

    for (; message != 0 && *message != 0 && n < sizeof text - 1; message++)
    {
        text[n++] = *message;
    }

    text[n] = 0;
    chipsharp_fail(text);
}

// lwIP's sys_now (sys.h): the driver's milliseconds, for lwIP's timers.
u32_t sys_now(void)
{
    return chipsharp_eth_milliseconds();
}

// ---- The interface ------------------------------------------------------------------------------------------------

// linkoutput (netif.h): one frame to the MAC, whole (see the top).
static err_t link_output(struct netif *n, struct pbuf *p)
{
    (void)n;
    const u8_t *bytes = (const u8_t *)p->payload;
    if (p->len != p->tot_len)
    {
        if (p->tot_len > FRAME_BYTES)
        {
            return ERR_BUF;
        }

        pbuf_copy_partial(p, frame, p->tot_len, 0);
        bytes = frame;
    }

    u32_t began = chipsharp_eth_milliseconds();
    while (!chipsharp_eth_send(bytes, p->tot_len))
    {
        if (chipsharp_eth_milliseconds() - began >= SEND_WAIT_MS)
        {
            return ERR_MEM; // the MAC kept every descriptor: dropped
        }
    }

    return ERR_OK;
}

// netif_add's init (netif.h): what the interface is; the MAC address comes from each chipsharp_eth_start.
static err_t interface_init(struct netif *n)
{
    n->name[0] = 'e';
    n->name[1] = 't';
    n->output = etharp_output;
    n->linkoutput = link_output;
    n->mtu = 1500;
    n->hwaddr_len = ETH_HWADDR_LEN;
    n->flags = NETIF_FLAG_BROADCAST | NETIF_FLAG_ETHARP | NETIF_FLAG_ETHERNET;
    return ERR_OK;
}

void chipsharp_lwip_service(void)
{
    if (!initialized || in_service)
    {
        return;
    }

    in_service = 1;
    if (started)
    {
        if (chipsharp_eth_link_up())
        {
            if (!netif_is_link_up(&netif))
            {
                netif_set_link_up(&netif);
            }
        }
        else if (netif_is_link_up(&netif))
        {
            netif_set_link_down(&netif);
        }

        for (int i = 0; i < FRAMES_PER_SERVICE; i++)
        {
            if (spare == NULL)
            {
                // no pool buffer free: the frames wait in the MAC's descriptors
                spare = pbuf_alloc(PBUF_RAW, PBUF_POOL_BUFSIZE, PBUF_POOL);
                if (spare == NULL)
                {
                    break;
                }
            }

            chipsharp_i32 count = chipsharp_eth_receive((chipsharp_u8 *)spare->payload, spare->len);
            if (count <= 0)
            {
                break;
            }

            struct pbuf *p = spare;
            spare = NULL;
            pbuf_realloc(p, (u16_t)count);
            if (netif.input(p, &netif) != ERR_OK)
            {
                pbuf_free(p);
            }
        }
    }

    netif_poll(&netif);
    sys_check_timeouts();
    in_service = 0;
}

// ---- Net: the handles -----------------------------------------------------------------------------------------------

static entry *new_entry(u8_t kind)
{
    for (int i = 0; i < HANDLES; i++)
    {
        if (entries[i].kind == KIND_FREE)
        {
            entry *h = &entries[i];
            *h = (entry){0};
            h->kind = kind;
            return h;
        }
    }

    return NULL;
}

// lwIP's err_t as NetError's number, negated (see the top).
static s32_t net_error(err_t err)
{
    switch (err)
    {
        case ERR_OK:
            return 0;
        case ERR_MEM:
        case ERR_BUF:
            return -NET_NO_SOCKET;
        case ERR_TIMEOUT:
        case ERR_WOULDBLOCK:
            return -NET_TIMEOUT;
        case ERR_RTE:
            return -NET_UNREACHABLE;
        case ERR_USE:
            return -NET_IN_USE;
        case ERR_ABRT:
        case ERR_RST:
        case ERR_CLSD:
        case ERR_CONN:
            return -NET_CLOSED;
        case ERR_IF:
            return -NET_NO_NETWORK;
        default:
            return -NET_FAILED;
    }
}

// tcp_connect's callback (tcp.h: err is always ERR_OK).
static err_t on_connected(void *argument, struct tcp_pcb *pcb, err_t err)
{
    (void)pcb, (void)err;
    entry *h = (entry *)argument;
    h->connected = 1;
    return ERR_OK;
}

// tcp_err's callback: lwIP freed the pcb before it (tcp.h).
static void on_failed(void *argument, err_t err)
{
    entry *h = (entry *)argument;
    h->pcb.tcp = NULL;
    h->error = err;
}

// tcp_recv's callback: the bytes kept in lwIP's heap, the pool buffer given back; no buffer is the peer's FIN.
static err_t on_received(void *argument, struct tcp_pcb *pcb, struct pbuf *p, err_t err)
{
    (void)pcb, (void)err;
    entry *h = (entry *)argument;
    if (p == NULL)
    {
        h->peer_closed = 1;
        return ERR_OK;
    }

    struct pbuf *copy = pbuf_clone(PBUF_RAW, PBUF_RAM, p);
    if (copy == NULL)
    {
        return ERR_MEM; // the heap is full: lwIP keeps p and offers it again
    }

    pbuf_free(p);
    if (h->in.received == NULL)
    {
        h->in.received = copy;
    }
    else
    {
        pbuf_cat(h->in.received, copy);
    }

    return ERR_OK;
}

// tcp_accept's callback: a connection lwIP accepted, a handle of its own until Net.Accept takes it (see the top).
static err_t on_accepted(void *argument, struct tcp_pcb *pcb, err_t err)
{
    entry *listener = (entry *)argument;
    if (err != ERR_OK || pcb == NULL)
    {
        return ERR_VAL; // lwIP had no pcb for a SYN (tcp_listen_input): nothing came
    }

    entry *h = waiting_total < CHIPSHARP_LWIP_BACKLOG && listener->in.listener.count < CHIPSHARP_LWIP_BACKLOG
        ? new_entry(KIND_TCP)
        : NULL;
    if (h == NULL)
    {
        return ERR_MEM; // lwIP resets it
    }

    h->pcb.tcp = pcb;
    h->connected = 1;
    h->waiting = 1;
    h->remote_address = from_lwip(ip_2_ip4(&pcb->remote_ip));
    h->remote_port = pcb->remote_port;
    tcp_arg(pcb, h);
    tcp_err(pcb, on_failed);
    tcp_recv(pcb, on_received);
    tcp_backlog_delayed(pcb);
    listener->in.listener.queue[listener->in.listener.count++] = h;
    waiting_total++;
    return ERR_OK;
}

// udp_recv's callback: the datagram kept in lwIP's heap with its sender, or dropped when the queue is full.
static void on_datagram(void *argument, struct udp_pcb *pcb, struct pbuf *p, const ip_addr_t *from, u16_t port)
{
    (void)pcb;
    entry *h = (entry *)argument;
    struct pbuf *copy = h->in.udp.count < DATAGRAMS ? pbuf_clone(PBUF_RAW, PBUF_RAM, p) : NULL;
    pbuf_free(p);
    if (copy == NULL)
    {
        return;
    }

    datagram *d = &h->in.udp.queue[(h->in.udp.first + h->in.udp.count) % DATAGRAMS];
    d->p = copy;
    d->address = from_lwip(ip_2_ip4(from));
    d->port = port;
    h->in.udp.count++;
}

// Closes a connection's pcb, its callbacks cleared first, and frees its unread bytes; the handle is free after.
static void close_connection(entry *h)
{
    struct tcp_pcb *pcb = h->pcb.tcp;
    if (pcb != NULL)
    {
        tcp_arg(pcb, NULL);
        tcp_recv(pcb, NULL);
        tcp_err(pcb, NULL);
        if (h->waiting)
        {
            tcp_backlog_accepted(pcb);
        }

        if (tcp_close(pcb) != ERR_OK)
        {
            tcp_abort(pcb);
        }
    }

    if (h->in.received != NULL)
    {
        pbuf_free(h->in.received);
    }

    h->kind = KIND_FREE;
}

// Is <h> ready for <what> (WAIT_READ, WAIT_WRITE)? A connection lwIP ended is ready either way: the next call says how.
static int ready_for(const entry *h, s32_t what)
{
    switch (h->kind)
    {
        case KIND_TCP:
            if (h->pcb.tcp == NULL)
            {
                return 1;
            }

            if (what == WAIT_READ)
            {
                return h->in.received != NULL || h->peer_closed;
            }

            // a connect that finished, or room to send
            return h->connected && tcp_sndbuf(h->pcb.tcp) > 0 && tcp_sndqueuelen(h->pcb.tcp) < TCP_SND_QUEUELEN;
        case KIND_LISTENER:
            return h->in.listener.count > 0;
        case KIND_UDP:
            return what == WAIT_READ ? h->in.udp.count > 0 : 1;
        default:
            return 1;
    }
}

// ---- Net: the port ------------------------------------------------------------------------------------------------

s32_t chipsharp_net_port_begin(void)
{
    return started ? 0 : -NET_NO_NETWORK;
}

u32_t chipsharp_net_port_now(void)
{
    return chipsharp_eth_milliseconds();
}

s32_t chipsharp_net_port_can_wait(void)
{
    return chipsharp_eth_can_wait();
}

// dns_gethostbyname's callback: the answer kept when it is the last query's.
static void on_found(const char *name, const ip_addr_t *found, void *argument)
{
    (void)name;
    if ((u32_t)(uintptr_t)argument != dns_query)
    {
        return;
    }

    dns_answer = found != NULL ? from_lwip(ip_2_ip4(found)) : 0;
    dns_done = 1;
}

s32_t chipsharp_net_port_resolve(const u8_t *name, s32_t count, u32_t *address, s32_t timeout)
{
    if (!started)
    {
        return -NET_NO_NETWORK;
    }

    char text[NAME_BYTES + 1];
    if (count < 1 || count > NAME_BYTES)
    {
        return -NET_NOT_FOUND;
    }

    for (s32_t i = 0; i < count; i++)
    {
        text[i] = (char)name[i];
    }

    text[count] = 0;
    u32_t query = ++dns_query;
    dns_done = 0;
    ip_addr_t found;
    err_t err = dns_gethostbyname(text, &found, on_found, (void *)(uintptr_t)query);
    if (err == ERR_OK)
    {
        *address = from_lwip(ip_2_ip4(&found)); // the cache, or a number lwIP reads
        return *address != 0 ? 0 : -NET_NOT_FOUND;
    }

    if (err != ERR_INPROGRESS)
    {
        // ERR_VAL: no name server; ERR_ARG: not a name lwIP can ask; ERR_MEM: every query in use
        return err == ERR_VAL || err == ERR_ARG ? -NET_NOT_FOUND : -NET_FAILED;
    }

    u32_t began = chipsharp_eth_milliseconds();
    for (;;)
    {
        if (dns_done)
        {
            *address = dns_answer;
            return dns_answer != 0 ? 0 : -NET_NOT_FOUND;
        }

        if (chipsharp_eth_milliseconds() - began >= (u32_t)timeout)
        {
            dns_query++; // the answer, if it comes, is dropped
            return -NET_TIMEOUT;
        }

        chipsharp_lwip_service();
    }
}

s32_t chipsharp_net_port_open(s32_t udp, uintptr_t *out)
{
    if (!started)
    {
        return -NET_NO_NETWORK;
    }

    entry *h = new_entry(udp ? KIND_UDP : KIND_TCP);
    if (h == NULL)
    {
        return -NET_NO_SOCKET;
    }

    if (udp)
    {
        h->pcb.udp = udp_new();
        if (h->pcb.udp == NULL)
        {
            h->kind = KIND_FREE;
            return -NET_NO_SOCKET;
        }

        udp_recv(h->pcb.udp, on_datagram, h);
    }
    else
    {
        h->pcb.tcp = tcp_new();
        if (h->pcb.tcp == NULL)
        {
            h->kind = KIND_FREE;
            return -NET_NO_SOCKET;
        }

        tcp_arg(h->pcb.tcp, h);
        tcp_err(h->pcb.tcp, on_failed);
        tcp_recv(h->pcb.tcp, on_received);
    }

    *out = (uintptr_t)h;
    return 0;
}

s32_t chipsharp_net_port_connect(uintptr_t handle, u32_t address, s32_t port)
{
    entry *h = (entry *)handle;
    ip_addr_t to;
    to_lwip(ip_2_ip4(&to), address);
    err_t err = tcp_connect(h->pcb.tcp, &to, (u16_t)port, on_connected);
    return err == ERR_OK ? 1 : net_error(err); // the SYN is on its way: the core waits until it is writable
}

s32_t chipsharp_net_port_wait(uintptr_t handle, s32_t what, s32_t timeout)
{
    entry *h = (entry *)handle;
    u32_t began = chipsharp_eth_milliseconds();
    for (;;)
    {
        chipsharp_lwip_service();
        if (ready_for(h, what))
        {
            return 1;
        }

        if (chipsharp_eth_milliseconds() - began >= (u32_t)timeout)
        {
            return 0;
        }
    }
}

s32_t chipsharp_net_port_result(uintptr_t handle)
{
    entry *h = (entry *)handle;
    if (h->connected)
    {
        return 0;
    }

    if (h->pcb.tcp != NULL)
    {
        return 1; // still on its way
    }

    // a SYN answered with a RST: refused; lwIP's SYNs ran out (tcp_slowtmr): a timeout
    return h->error == ERR_RST ? -NET_REFUSED : h->error == ERR_ABRT ? -NET_TIMEOUT : net_error(h->error);
}

s32_t chipsharp_net_port_listen(uintptr_t handle, s32_t port)
{
    entry *h = (entry *)handle;
    ip_set_option(h->pcb.tcp, SOF_REUSEADDR); // a port whose last connections wait (TIME_WAIT)
    err_t err = tcp_bind(h->pcb.tcp, IP_ANY_TYPE, (u16_t)port);
    if (err != ERR_OK)
    {
        return net_error(err);
    }

    struct tcp_pcb *listening = tcp_listen_with_backlog_and_err(h->pcb.tcp, CHIPSHARP_LWIP_BACKLOG, &err);
    if (listening == NULL)
    {
        return net_error(err); // the pcb before is kept: the core closes it
    }

    h->kind = KIND_LISTENER;
    h->pcb.tcp = listening;
    h->in.listener.count = 0;
    tcp_arg(listening, h);
    tcp_accept(listening, on_accepted);
    return 0;
}

s32_t chipsharp_net_port_accept(uintptr_t handle, uintptr_t *accepted, u32_t *address, s32_t *port)
{
    entry *listener = (entry *)handle;
    chipsharp_lwip_service();
    if (listener->in.listener.count == 0)
    {
        return -NET_TIMEOUT;
    }

    entry *h = listener->in.listener.queue[0];
    listener->in.listener.count--;
    for (int i = 0; i < listener->in.listener.count; i++)
    {
        listener->in.listener.queue[i] = listener->in.listener.queue[i + 1];
    }

    waiting_total--;
    h->waiting = 0;
    if (h->pcb.tcp != NULL)
    {
        tcp_backlog_accepted(h->pcb.tcp);
    }

    *accepted = (uintptr_t)h;
    *address = h->remote_address;
    *port = h->remote_port;
    return 0;
}

s32_t chipsharp_net_port_send(uintptr_t handle, const u8_t *data, s32_t count)
{
    entry *h = (entry *)handle;
    chipsharp_lwip_service();
    struct tcp_pcb *pcb = h->pcb.tcp;
    if (pcb == NULL)
    {
        return -NET_CLOSED;
    }

    u32_t room = tcp_sndbuf(pcb);
    if (room == 0 || tcp_sndqueuelen(pcb) >= TCP_SND_QUEUELEN)
    {
        return 0;
    }

    u16_t n = (u16_t)((u32_t)count < room ? (u32_t)count : room);
    err_t err = tcp_write(pcb, data, n, TCP_WRITE_FLAG_COPY);
    if (err == ERR_MEM)
    {
        tcp_output(pcb); // no memory for it now: what is queued goes, and the core waits
        return 0;
    }

    if (err != ERR_OK)
    {
        return net_error(err);
    }

    tcp_output(pcb);
    return n;
}

s32_t chipsharp_net_port_recv(uintptr_t handle, u8_t *data, s32_t count, s32_t peek)
{
    entry *h = (entry *)handle;
    chipsharp_lwip_service();
    struct pbuf *p = h->in.received;
    if (p != NULL)
    {
        u16_t n = pbuf_copy_partial(p, data, (u16_t)((u32_t)count < p->tot_len ? (u32_t)count : p->tot_len), 0);
        if (!peek)
        {
            h->in.received = pbuf_free_header(p, n);
            if (h->pcb.tcp != NULL)
            {
                tcp_recved(h->pcb.tcp, n); // the window opens by what was read
            }
        }

        return n;
    }

    if (h->peer_closed)
    {
        return 0;
    }

    return h->pcb.tcp == NULL ? -NET_CLOSED : -NET_TIMEOUT;
}

s32_t chipsharp_net_port_available(uintptr_t handle)
{
    entry *h = (entry *)handle;
    chipsharp_lwip_service();
    if (h->kind == KIND_UDP)
    {
        s32_t count = 0;
        for (int i = 0; i < h->in.udp.count; i++)
        {
            count += h->in.udp.queue[(h->in.udp.first + i) % DATAGRAMS].p->tot_len;
        }

        return count;
    }

    return h->kind == KIND_TCP && h->in.received != NULL ? h->in.received->tot_len : 0;
}

s32_t chipsharp_net_port_bind(uintptr_t handle, s32_t port)
{
    entry *h = (entry *)handle;
    return net_error(udp_bind(h->pcb.udp, IP_ANY_TYPE, (u16_t)port));
}

s32_t chipsharp_net_port_sendto(uintptr_t handle, u32_t address, s32_t port, const u8_t *data, s32_t count)
{
    entry *h = (entry *)handle;
    chipsharp_lwip_service();
    if (!started)
    {
        return -NET_NO_NETWORK;
    }

    struct pbuf *p = pbuf_alloc(PBUF_TRANSPORT, (u16_t)count, PBUF_RAM);
    if (p == NULL)
    {
        return -NET_TIMEOUT; // no memory now: the core waits a while and tries again
    }

    if (count > 0)
    {
        pbuf_take(p, data, (u16_t)count);
    }

    ip_addr_t to;
    to_lwip(ip_2_ip4(&to), address);
    err_t err = udp_sendto(h->pcb.udp, p, &to, (u16_t)port);
    pbuf_free(p);
    return err == ERR_OK ? count : err == ERR_MEM ? -NET_TIMEOUT : net_error(err);
}

s32_t chipsharp_net_port_recvfrom(uintptr_t handle, u8_t *data, s32_t count, u32_t *address, s32_t *port)
{
    entry *h = (entry *)handle;
    chipsharp_lwip_service();
    if (h->in.udp.count == 0)
    {
        return -NET_TIMEOUT;
    }

    // the oldest, cut to count, the rest dropped
    datagram *d = &h->in.udp.queue[h->in.udp.first];
    u16_t n = pbuf_copy_partial(d->p, data, (u16_t)((u32_t)count < d->p->tot_len ? (u32_t)count : d->p->tot_len), 0);
    *address = d->address;
    *port = d->port;
    pbuf_free(d->p);
    d->p = NULL;
    h->in.udp.first = (u8_t)((h->in.udp.first + 1) % DATAGRAMS);
    h->in.udp.count--;
    return n;
}

void chipsharp_net_port_close(uintptr_t handle)
{
    entry *h = (entry *)handle;
    switch (h->kind)
    {
        case KIND_TCP:
            close_connection(h);
            break;
        case KIND_LISTENER:
            for (int i = 0; i < h->in.listener.count; i++)
            {
                close_connection(h->in.listener.queue[i]);
                waiting_total--;
            }

            tcp_arg(h->pcb.tcp, NULL);
            tcp_accept(h->pcb.tcp, NULL);
            tcp_close(h->pcb.tcp); // a listener's close cannot fail (tcp_close_shutdown)
            break;
        case KIND_UDP:
            udp_remove(h->pcb.udp);
            for (int i = 0; i < h->in.udp.count; i++)
            {
                pbuf_free(h->in.udp.queue[(h->in.udp.first + i) % DATAGRAMS].p);
            }

            break;
        default:
            break;
    }

    h->kind = KIND_FREE;
}

// ---- Ethernet -----------------------------------------------------------------------------------------------------

// A Connect's and Disconnect's first check: the driver's clock and polling need the interrupts.
static void can_wait(const char *message)
{
    if (!chipsharp_eth_can_wait())
    {
        chipsharp_fail(message);
    }
}

// Stops the port when it is started: DHCP's lease released, the address cleared, the interface down, the MAC stopped.
static void leave(void)
{
    wanted = 0;
    if (!started)
    {
        return;
    }

    started = 0;
    dhcp_release_and_stop(&netif);
    netif_set_addr(&netif, IP4_ADDR_ANY4, IP4_ADDR_ANY4, IP4_ADDR_ANY4);
    netif_set_link_down(&netif);
    netif_set_down(&netif);
    chipsharp_eth_stop();
}

// lwIP's start and the interface's, once; then the MAC, at each Connect, its address into the interface. 1 when the MAC
// started.
static int start(void)
{
    if (!initialized)
    {
        lwip_init();
        netif_add(&netif, IP4_ADDR_ANY4, IP4_ADDR_ANY4, IP4_ADDR_ANY4, NULL, interface_init, ethernet_input);
        netif_set_default(&netif);
        dhcp_set_struct(&netif, &dhcp_state);
        initialized = 1;
    }

    if (!chipsharp_eth_start(netif.hwaddr))
    {
        return 0;
    }

    started = 1;
    return 1;
}

// Waits until the link is up (and, with DHCP, an address came), at most <timeout> milliseconds from <began>: 1, and the
// port is the program's; 0, and stopped, when the time ran out first.
static chipsharp_i32 wait_up(u32_t began, chipsharp_i32 timeout, int dhcp)
{
    do
    {
        chipsharp_lwip_service();
        if (netif_is_link_up(&netif) && (!dhcp || dhcp_supplied_address(&netif)))
        {
            wanted = 1;
            return 1;
        }
    } while (chipsharp_eth_milliseconds() - began <= (u32_t)timeout);

    leave();
    return 0;
}

chipsharp_i32 ChipSharp_Runtime_EthernetConnect(chipsharp_i32 timeout)
{
    can_wait(CANNOT_WAIT("Ethernet.Connect"));
    u32_t began = chipsharp_eth_milliseconds();
    leave(); // a Connect while started stops first
    if (!start())
    {
        return 0;
    }

    // the name servers are DHCP's (dhcp.c sets those its server names)
    dns_setserver(0, NULL);
    dns_setserver(1, NULL);
    netif_set_up(&netif);
    if (dhcp_start(&netif) != ERR_OK)
    {
        leave();
        return 0;
    }

    return wait_up(began, timeout, 1);
}

chipsharp_i32 ChipSharp_Runtime_EthernetUseAddress(chipsharp_u32 address, chipsharp_u32 subnet_mask,
    chipsharp_u32 gateway, chipsharp_u32 name_server, chipsharp_i32 timeout)
{
    can_wait(CANNOT_WAIT("Ethernet.Connect"));
    u32_t began = chipsharp_eth_milliseconds();
    leave();
    if (!start())
    {
        return 0;
    }

    ip4_addr_t a, m, g;
    to_lwip(&a, address);
    to_lwip(&m, subnet_mask);
    to_lwip(&g, gateway);
    netif_set_addr(&netif, &a, &m, &g);
    ip_addr_t server;
    to_lwip(ip_2_ip4(&server), name_server);
    dns_setserver(0, name_server != 0 ? &server : NULL);
    dns_setserver(1, NULL);
    netif_set_up(&netif);
    return wait_up(began, timeout, 0);
}

chipsharp_i32 ChipSharp_Runtime_EthernetConnected(void)
{
    if (chipsharp_eth_can_wait())
    {
        chipsharp_lwip_service();
    }

    return wanted && started && netif_is_link_up(&netif) && !ip4_addr_isany_val(*netif_ip4_addr(&netif));
}

chipsharp_u32 ChipSharp_Runtime_EthernetAddress(void)
{
    return ChipSharp_Runtime_EthernetConnected() ? from_lwip(netif_ip4_addr(&netif)) : 0;
}

void ChipSharp_Runtime_EthernetDisconnect(void)
{
    if (!started)
    {
        wanted = 0;
        return;
    }

    can_wait(CANNOT_WAIT("Ethernet.Disconnect"));
    leave();
}
