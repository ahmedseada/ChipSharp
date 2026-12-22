// lwIP 2.1.3's options for ChipSharp's own IP stack (native Ethernet B: the STM32H743's ETH; chipsharp_lwip.c is the
// port, whose top says how lwIP runs). Each option is lwIP's (src/include/lwip/opt.h, which says what each does and
// gives the default of those not set here); the reason for each choice is beside it. What lwIP calls the port's own
// (the byte order, LWIP_RAND, LWIP_PLATFORM_ASSERT, the LWIP_NO_..._H headers) is in chipsharp_lwip_arch.h, as
// lwip/arch.h asks.
//
// In short: no OS (NO_SYS), the raw API only, IPv4 with ARP, ICMP, UDP, TCP, DHCP and DNS, no IPv6; every byte static
// (lwIP's own heap and pools, no malloc); sized for Net's socket table (CHIPSHARP_NET_SOCKETS, 8).
#ifndef CHIPSHARP_LWIPOPTS_H
#define CHIPSHARP_LWIPOPTS_H

// Net's socket table (chipsharp_net.c's CHIPSHARP_NET_SOCKETS, the same default): the pools below count from it.
#ifndef CHIPSHARP_NET_SOCKETS
#define CHIPSHARP_NET_SOCKETS 8
#endif

// The connections that may wait for Net.Accept, of every listener together (chipsharp_lwip.c's handles beyond the
// table's); also each listener's backlog (tcp_listen_with_backlog).
#define CHIPSHARP_LWIP_BACKLOG 4

// ---- The system: none ---------------------------------------------------------------------------------------------

// No OS: lwIP runs only inside the program's own calls of Ethernet and Net (opt.h: "Use this mode if you do not run an
// OS on your system"); its timers run from sys_check_timeouts, which the port calls (LWIP_TIMERS is on by default then).
#define NO_SYS 1

// No interrupt touches lwIP (chipsharp_eth.h: the MAC driver polls), so it needs no critical sections.
#define SYS_LIGHTWEIGHT_PROT 0

// The raw API only: netconn and sockets need threads (NO_SYS 0), and Net's core is over the raw API.
#define LWIP_NETCONN 0
#define LWIP_SOCKET 0

// No raw IP sockets: Net has none.
#define LWIP_RAW 0

// No counters: nothing reads them, and they cost RAM and time.
#define LWIP_STATS 0

// ---- Memory: lwIP's own, static -------------------------------------------------------------------------------------

// lwIP's heap is its own array (mem.c), not the C library's malloc: there is none, and ChipSharp's heap is the program's.
#define MEM_LIBC_MALLOC 0

// The pools are lwIP's static arrays (memp.c), not taken from the heap: what fits is known when the program links.
#define MEMP_MEM_MALLOC 0

// What lwIP keeps its heap's and pools' blocks on (they hold pointers): a pointer's size, the Cortex-M7's word (4); 8
// in the PC's test.
#define MEM_ALIGNMENT __SIZEOF_POINTER__

// The heap: the bytes TCP sends until they are acknowledged (tcp_write with TCP_WRITE_FLAG_COPY), the bytes and
// datagrams that came and wait for Read and Receive (the port copies them out of the pool buffers), each datagram UDP
// sends, DHCP's and DNS's messages, and the loopback's copies (netif_loop_output). 24 KB holds two connections' send
// buffers and windows at once; when it is full a write waits (Net.Write's timeout) until acknowledgements free some,
// and bytes that come wait in lwIP until a Read frees some (tcp_in.c's refused_data).
#define MEM_SIZE (24 * 1024)

// The frames that come: each one whole in one pool buffer (chipsharp_eth_receive copies a frame into one place), 1514
// bytes at most without the FCS, rounded up. The port gives each buffer back as soon as lwIP has handled its frame
// (it copies what waits for the program into the heap), so the pool holds only frames on their way in, TCP's
// out-of-order segments (TCP_OOSEQ_MAX_PBUFS) and bytes the heap had no room for; a frame that finds no buffer free
// waits in the MAC's descriptors, and past those it is dropped and TCP sends it again. 12 hold two windows
// (init.c asks for one at least).
#define PBUF_POOL_SIZE 12
#define PBUF_POOL_BUFSIZE 1536

// The protocol control blocks. UDP: one per Net socket, DHCP's, and DNS's source ports (dns.c: DNS_MAX_SOURCE_PORTS,
// one per query, DNS_TABLE_SIZE). TCP: one per Net socket and per connection waiting for Accept, and 4 more for
// connections the program closed whose ends lwIP still finishes (FIN_WAIT, TIME_WAIT; tcp_alloc takes those first
// when it needs one). Listeners: one per Net socket.
#define MEMP_NUM_UDP_PCB (CHIPSHARP_NET_SOCKETS + 1 + DNS_TABLE_SIZE)
#define MEMP_NUM_TCP_PCB (CHIPSHARP_NET_SOCKETS + CHIPSHARP_LWIP_BACKLOG + 4)
#define MEMP_NUM_TCP_PCB_LISTEN CHIPSHARP_NET_SOCKETS

// TCP's segments, of every connection together: two connections' full send queues (init.c asks for one at least).
#define MEMP_NUM_TCP_SEG (2 * TCP_SND_QUEUELEN)

// ---- IP -------------------------------------------------------------------------------------------------------------

#define LWIP_IPV4 1
#define LWIP_IPV6 0

// No fragments either way: Net's datagrams are at most 1472 bytes (ChipSharp.Library checks it), one Ethernet frame
// with their headers, and TCP's segments are TCP_MSS at most; a datagram that comes in pieces is dropped. Saves the
// reassembly's buffers and timer.
#define IP_REASSEMBLY 0
#define IP_FRAG 0

// The board answers ping.
#define LWIP_ICMP 1

// ---- Ethernet and ARP -----------------------------------------------------------------------------------------------

#define LWIP_ARP 1
#define LWIP_ETHERNET 1

// ---- The interface ------------------------------------------------------------------------------------------------

// A packet to the board's own address (or to 127.0.0.1) goes back in through the interface (ip4.c's
// netif_loop_output, delivered when the port calls netif_poll): a program may talk to itself, as on the PC, and the
// PC's test needs no network. With no loop interface of its own (LWIP_HAVE_LOOPIF 0) the Ethernet interface carries
// 127.0.0.1 too (ip4_route, ip4_input_accept); and loopback is delivered by the port's own call (no thread to post to).
#define LWIP_NETIF_LOOPBACK 1
#define LWIP_HAVE_LOOPIF 0
#define LWIP_NETIF_LOOPBACK_MULTITHREADING 0

// The link is polled (chipsharp_eth_link_up at each service point) and the address read when asked: no callbacks.
#define LWIP_NETIF_LINK_CALLBACK 0
#define LWIP_NETIF_STATUS_CALLBACK 0

// ---- UDP and TCP --------------------------------------------------------------------------------------------------

#define LWIP_UDP 1
#define LWIP_TCP 1

// Ethernet's 1500 bytes less IP's and TCP's headers (20 each).
#define TCP_MSS 1460

// Four segments in flight each way per connection: a window that keeps a 100 Mbit/s link busy over a LAN.
#define TCP_WND (4 * TCP_MSS)
#define TCP_SND_BUF (4 * TCP_MSS)

// A listener keeps at most its backlog of connections not yet accepted (tcp_listen_input drops a SYN past it): the
// port marks each one it queues (tcp_backlog_delayed) until Net.Accept takes it (tcp_backlog_accepted), as lwIP's own
// netconn does (api_msg.c accept_function, lwip_netconn_do_accepted).
#define TCP_LISTEN_BACKLOG 1

// A port may be listened on again while its last connections wait out TIME_WAIT (the port sets SOF_REUSEADDR on a
// listener, as espidf_net.c sets SO_REUSEADDR); two listeners on one port are still refused (tcp_listen: ERR_USE).
#define SO_REUSE 1

// Out-of-order segments are kept (the default), at most 4 pool buffers' worth per connection, so that one
// connection's lost segment cannot take every pool buffer.
#define TCP_QUEUE_OOSEQ 1
#define TCP_OOSEQ_MAX_PBUFS 4

// ---- DHCP and DNS -------------------------------------------------------------------------------------------------

// The address from the network's DHCP server (Ethernet.Connect); it checks with ARP that nobody holds it first
// (DHCP_DOES_ARP_CHECK, on by default) and takes the name servers the server names (LWIP_DHCP_MAX_DNS_SERVERS).
#define LWIP_DHCP 1

// Names (Net.Resolve): lwIP's DNS client, a query at a time per name, its IDs and source ports random (LWIP_DNS_SECURE,
// the default). Four names remembered or asked at once, two name servers.
#define LWIP_DNS 1
#define DNS_TABLE_SIZE 4
#define DNS_MAX_SERVERS 2

#endif
