// The few C library functions lwIP 2.1.3's files call, for a build with no C library (-ffreestanding): a build that
// compiles lwIP rewrites each #include <string.h>, <stdlib.h>, <stdio.h>, <errno.h>, <ctype.h>, <limits.h>, <unistd.h>
// and <inttypes.h> in lwIP's files to this file (it keeps <stddef.h>, <stdint.h> and <stdarg.h>, which the compiler
// gives freestanding).
//
// What the files the build compiles call (src/core: def.c, dns.c, inet_chksum.c, init.c, ip.c, mem.c, memp.c, netif.c,
// pbuf.c, stats.c, sys.c, tcp.c, tcp_in.c, tcp_out.c, timeouts.c, udp.c; src/core/ipv4: dhcp.c, etharp.c, icmp.c, ip4.c,
// ip4_addr.c, ip4_frag.c; src/netif/ethernet.c), and the compiler's own copies of structures: memcpy (lwIP's MEMCPY and
// SMEMCPY, opt.h), memmove (def.c's lwip_itoa), memset, memcmp (prot/ethernet.h's eth_addr_cmp), strlen (dns.c, def.c,
// pbuf.c, dhcp.c), strcmp (dns.c), strncmp (def.c's lwip_strnstr), strstr (dns.c, pbuf.c's pbuf_strstr) and atoi
// (netif.c's netif_find). The ARM runtimes have the first four (armv7m_helpers.c); chipsharp_lwip_libc.c has the rest.
// Nothing here prints, allocates or sets errno: lwIP's printf (LWIP_PLATFORM_DIAG) and assert are chipsharp_lwip_arch.h's,
// its heap its own (MEM_LIBC_MALLOC 0).
#ifndef CHIPSHARP_LWIP_LIBC_H
#define CHIPSHARP_LWIP_LIBC_H

#include <stddef.h>

void *memcpy(void *target, const void *source, size_t count);
void *memmove(void *target, const void *source, size_t count);
void *memset(void *target, int value, size_t count);
int memcmp(const void *a, const void *b, size_t count);

size_t strlen(const char *text);
int strcmp(const char *a, const char *b);
int strncmp(const char *a, const char *b, size_t count);
char *strstr(const char *text, const char *part);
int atoi(const char *text);

#endif
