// What lwIP 2.1.3's "arch/cc.h" must give, for ChipSharp's own IP stack (native Ethernet B, chipsharp_lwip.c): the
// compiler and the platform, as src/include/lwip/arch.h lists them. A build that compiles lwIP's files rewrites their
// #include "arch/cc.h" to this file; lwip/arch.h includes it before anything else of its own (line 48), and before
// lwipopts.h in a file that includes lwip/def.h first (def.h includes arch.h, then opt.h), so what arch.h calls "options
// of the lwIP port to your system" is here, not in lwipopts.h, which arch.h forbids for them ("must not be placed in
// lwipopts.h, but in arch/cc.h!").
//
// Freestanding: no C library (chipsharp_lwip_libc.h gives the few functions lwIP calls). Clang and GCC; little-endian
// chips (the Cortex-M7) and the PC's test (tests/ChipSharp.Tests/Ethernet/LwipPortHostTests.cs).
#ifndef CHIPSHARP_LWIP_ARCH_H
#define CHIPSHARP_LWIP_ARCH_H

// The byte order, from the compiler (arch.h defines LITTLE_ENDIAN and BIG_ENDIAN before it includes this file).
#if __BYTE_ORDER__ == __ORDER_LITTLE_ENDIAN__
#define BYTE_ORDER LITTLE_ENDIAN
#else
#define BYTE_ORDER BIG_ENDIAN
#endif

// No inttypes.h: the format macros of lwIP's debug messages (arch.h, "Define (sn)printf formatters"), from the
// compiler's own (clang's and GCC's inttypes.h make PRIu32 and the others of the same). lwIP prints nothing here
// (LWIP_PLATFORM_DIAG below), but its files name them.
#define LWIP_NO_INTTYPES_H 1
#define X8_F "02" __UINT8_FMTx__
#define U16_F __UINT16_FMTu__
#define S16_F __INT16_FMTd__
#define X16_F __UINT16_FMTx__
#define U32_F __UINT32_FMTu__
#define S32_F __INT32_FMTd__
#define X32_F __UINT32_FMTx__
#define SZT_F __SIZE_FMTu__

// No ctype.h: lwIP's own lwip_isdigit and the others (arch.h, LWIP_NO_CTYPE_H).
#define LWIP_NO_CTYPE_H 1

// No limits.h or unistd.h on a chip: lwIP needs only ssize_t from them (etharp_find_addr), which arch.h makes an int
// when SSIZE_MAX is not defined. The PC's test builds freestanding too, so the same holds there.
#if !__STDC_HOSTED__
#define LWIP_NO_LIMITS_H 1
#define LWIP_NO_UNISTD_H 1
#endif

// lwIP's byte swaps (def.h lets cc.h name them): the compiler's, one instruction on the Cortex-M7 (REV, REV16), so
// def.c's own are left out.
#if BYTE_ORDER == LITTLE_ENDIAN
#define lwip_htons(x) ((u16_t)__builtin_bswap16((u16_t)(x)))
#define lwip_htonl(x) ((u32_t)__builtin_bswap32((u32_t)(x)))
#endif

// lwIP's random numbers (arch.h, LWIP_RAND): its first local ports, DHCP's transaction IDs and DNS's query IDs and
// source ports (dns.c, LWIP_DNS_SECURE). The chip's runtime gives them (the STM32H743's RNG); the PC's test a stand-in.
__UINT32_TYPE__ chipsharp_lwip_random(void);
#define LWIP_RAND() ((u32_t)chipsharp_lwip_random())

// lwIP prints nothing: a program's console is its own.
#define LWIP_PLATFORM_DIAG(x) \
    do                        \
    {                         \
    } while (0)

// A check of lwIP's own that failed (LWIP_ASSERT) stops the program with ChipSharp's failure (chipsharp_lwip.c's
// chipsharp_lwip_assert, which writes lwIP's message through chipsharp_fail), as nothing can go on after one.
__attribute__((noreturn)) void chipsharp_lwip_assert(const char *message);
#define LWIP_PLATFORM_ASSERT(x) chipsharp_lwip_assert(x)

// Packed structures (lwIP's protocol headers): the GNU attribute, which clang and GCC both have.
#define PACK_STRUCT_BEGIN
#define PACK_STRUCT_END
#define PACK_STRUCT_STRUCT __attribute__((packed))
#define PACK_STRUCT_FIELD(x) x

#endif
