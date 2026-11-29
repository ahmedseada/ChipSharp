// ChipSharp runtime for Windows x64 programs: Wi-Fi (ChipSharp.Hardware.Wifi), what ChipSharp.Library's
// ChipRuntime.Wifi... functions are on a PC, the target's "wifi" capability. A PC joins no network for a program: its
// Wi-Fi is the PC's own network connection.
//
// Freestanding: no headers and no C runtime; the target's "link.imports" lists the kernel32 and iphlpapi functions.
//
//   ChipSharp_Runtime_WifiConnect     Wifi.Connect: the network's name and password are not used (ChipSharp.Library
//                                     checked them); 1 as soon as the PC has a working connection (a primary address,
//                                     below), looked for every 250 ms until the timeout has passed; else 0
//   ChipSharp_Runtime_WifiConnected   Wifi.IsConnected: a Connect gave 1 and no Disconnect came since, and the PC still
//                                     has its connection (looked for again)
//   ChipSharp_Runtime_WifiAddress     Wifi.Address: then the PC's primary IPv4 address (looked for again), else 0
//   ChipSharp_Runtime_WifiDisconnect  Wifi.Disconnect: the program forgets its connection; the PC's own stays as it is
//
// The PC's primary IPv4 address: of the network adapters GetAdaptersAddresses lists (for IPv4), those that are up with
// an IPv4 default gateway and an IPv4 address in use (DAD state preferred), the one with the lowest IPv4 metric (the
// first of those equal): the adapter Windows' default route goes through. Its first such address, the first byte in
// the highest 8 bits (192.168.1.42 is 0xC0A8012A); 0 when no adapter has one (no network, or only the loopback).

typedef int BOOL;
typedef unsigned char BYTE;
typedef unsigned short USHORT;
typedef unsigned long ULONG;
typedef unsigned long long ULONG64;

// iptypes.h and ws2def.h of the Windows SDK, as far as they are read here, with the offsets of x64 (checked below)
typedef struct
{
    USHORT sa_family;
    BYTE sa_data[14];
} SOCKADDR;

typedef struct
{
    USHORT sin_family;
    USHORT sin_port;
    BYTE sin_addr[4];      // the address's bytes in their order: 192, 168, 1, 42
    BYTE sin_zero[8];
} SOCKADDR_IN;

typedef struct
{
    SOCKADDR *lpSockaddr;
    int iSockaddrLength;
} SOCKET_ADDRESS;

typedef struct UNICAST_ADDRESS
{
    ULONG64 Alignment;     // Length and Flags
    struct UNICAST_ADDRESS *Next;
    SOCKET_ADDRESS Address;
    int PrefixOrigin;
    int SuffixOrigin;
    int DadState;          // IpDadStatePreferred: in use
} UNICAST_ADDRESS;

typedef struct GATEWAY_ADDRESS
{
    ULONG64 Alignment;     // Length and Reserved
    struct GATEWAY_ADDRESS *Next;
    SOCKET_ADDRESS Address;
} GATEWAY_ADDRESS;

typedef struct ADAPTER_ADDRESSES
{
    ULONG64 Alignment;     // Length and IfIndex
    struct ADAPTER_ADDRESSES *Next;
    char *AdapterName;
    UNICAST_ADDRESS *FirstUnicastAddress;
    void *FirstAnycastAddress;
    void *FirstMulticastAddress;
    void *FirstDnsServerAddress;
    unsigned short *DnsSuffix;
    unsigned short *Description;
    unsigned short *FriendlyName;
    BYTE PhysicalAddress[8];
    ULONG PhysicalAddressLength;
    ULONG Flags;
    ULONG Mtu;
    ULONG IfType;
    int OperStatus;        // IfOperStatusUp: it passes packets
    ULONG Ipv6IfIndex;
    ULONG ZoneIndices[16];
    void *FirstPrefix;
    ULONG64 TransmitLinkSpeed;
    ULONG64 ReceiveLinkSpeed;
    void *FirstWinsServerAddress;
    GATEWAY_ADDRESS *FirstGatewayAddress;
    ULONG Ipv4Metric;
} ADAPTER_ADDRESSES;

_Static_assert(__builtin_offsetof(ADAPTER_ADDRESSES, FirstUnicastAddress) == 24, "IP_ADAPTER_ADDRESSES_LH");
_Static_assert(__builtin_offsetof(ADAPTER_ADDRESSES, OperStatus) == 104, "IP_ADAPTER_ADDRESSES_LH");
_Static_assert(__builtin_offsetof(ADAPTER_ADDRESSES, FirstGatewayAddress) == 208, "IP_ADAPTER_ADDRESSES_LH");
_Static_assert(__builtin_offsetof(ADAPTER_ADDRESSES, Ipv4Metric) == 216, "IP_ADAPTER_ADDRESSES_LH");
_Static_assert(__builtin_offsetof(UNICAST_ADDRESS, DadState) == 40, "IP_ADAPTER_UNICAST_ADDRESS_LH");
_Static_assert(__builtin_offsetof(GATEWAY_ADDRESS, Address) == 16, "IP_ADAPTER_GATEWAY_ADDRESS_LH");
_Static_assert(__builtin_offsetof(SOCKADDR_IN, sin_addr) == 4, "sockaddr_in");

__declspec(dllimport) ULONG __stdcall GetAdaptersAddresses(ULONG family, ULONG flags, void *reserved,
                                                           ADAPTER_ADDRESSES *addresses, ULONG *size);
__declspec(dllimport) void __stdcall Sleep(ULONG milliseconds);
__declspec(dllimport) unsigned long long __stdcall GetTickCount64(void);
__declspec(dllimport) void *__stdcall VirtualAlloc(void *address, unsigned long long size, ULONG type, ULONG protect);
__declspec(dllimport) BOOL __stdcall VirtualFree(void *address, unsigned long long size, ULONG type);

#define AF_INET 2u
#define GAA_FLAG_SKIP_ANYCAST 0x2u
#define GAA_FLAG_SKIP_MULTICAST 0x4u
#define GAA_FLAG_SKIP_DNS_SERVER 0x8u
#define GAA_FLAG_SKIP_FRIENDLY_NAME 0x20u
#define GAA_FLAG_INCLUDE_GATEWAYS 0x80u
#define ERROR_SUCCESS 0u
#define ERROR_BUFFER_OVERFLOW 111u
#define IF_OPER_STATUS_UP 1
#define IP_DAD_STATE_PREFERRED 4
#define MEM_COMMIT 0x1000u
#define MEM_RESERVE 0x2000u
#define MEM_RELEASE 0x8000u
#define PAGE_READWRITE 0x04u

// How often Connect looks for the PC's connection while it waits.
#define WIFI_POLL_MILLISECONDS 250u

// The list GetAdaptersAddresses writes: 32 KB here (Microsoft's advice is to start at 15 KB), else the memory it asked
// for, from Windows, kept for the next time.
static ULONG64 adapters_here[4096];
static void *adapters_memory;
static ULONG adapters_memory_size;

// 1 from a Connect that gave 1 until Disconnect (or the next Connect).
static int wifi_joined;

// The IPv4 address of a sockaddr, the first byte in the highest 8 bits; 0 for one that is not IPv4.
static unsigned int ipv4_of(const SOCKET_ADDRESS *address)
{
    const SOCKADDR_IN *in = (const SOCKADDR_IN *)address->lpSockaddr;
    if (in == 0 || address->iSockaddrLength < (int)sizeof(SOCKADDR_IN) || in->sin_family != AF_INET)
    {
        return 0;
    }

    return (unsigned int)in->sin_addr[0] << 24 | (unsigned int)in->sin_addr[1] << 16 | (unsigned int)in->sin_addr[2] << 8
        | in->sin_addr[3];
}

// The adapters' list, or 0 when Windows gives none (no adapter, or no memory for the list).
static ADAPTER_ADDRESSES *adapters(void)
{
    const ULONG flags = GAA_FLAG_SKIP_ANYCAST | GAA_FLAG_SKIP_MULTICAST | GAA_FLAG_SKIP_DNS_SERVER
        | GAA_FLAG_SKIP_FRIENDLY_NAME | GAA_FLAG_INCLUDE_GATEWAYS;

    // the list may grow between asking its size and asking for it: a few tries
    for (int tries = 0; tries < 4; tries++)
    {
        void *buffer = adapters_memory != 0 ? adapters_memory : (void *)adapters_here;
        ULONG size = adapters_memory != 0 ? adapters_memory_size : (ULONG)sizeof adapters_here;
        ULONG result = GetAdaptersAddresses(AF_INET, flags, 0, (ADAPTER_ADDRESSES *)buffer, &size);
        if (result == ERROR_SUCCESS)
        {
            return (ADAPTER_ADDRESSES *)buffer;
        }

        if (result != ERROR_BUFFER_OVERFLOW)
        {
            return 0;
        }

        // more than there is room for: memory of the size it asked for, and a page more
        if (adapters_memory != 0)
        {
            VirtualFree(adapters_memory, 0, MEM_RELEASE);
        }

        adapters_memory_size = (size + 0x1FFFu) & ~0xFFFu;
        adapters_memory = VirtualAlloc(0, adapters_memory_size, MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
        if (adapters_memory == 0)
        {
            adapters_memory_size = 0;
            return 0;
        }
    }

    return 0;
}

// The PC's primary IPv4 address (see the top); 0 when it has none.
static unsigned int primary_address(void)
{
    unsigned int best = 0;
    ULONG best_metric = 0;
    for (const ADAPTER_ADDRESSES *adapter = adapters(); adapter != 0; adapter = adapter->Next)
    {
        if (adapter->OperStatus != IF_OPER_STATUS_UP || (best != 0 && adapter->Ipv4Metric >= best_metric))
        {
            continue;
        }

        int gateway = 0;
        for (const GATEWAY_ADDRESS *g = adapter->FirstGatewayAddress; g != 0 && !gateway; g = g->Next)
        {
            gateway = ipv4_of(&g->Address) != 0;
        }

        for (const UNICAST_ADDRESS *u = adapter->FirstUnicastAddress; gateway && u != 0; u = u->Next)
        {
            unsigned int address = ipv4_of(&u->Address);
            if (address != 0 && u->DadState == IP_DAD_STATE_PREFERRED)
            {
                best = address;
                best_metric = adapter->Ipv4Metric;
                break;
            }
        }
    }

    return best;
}

int ChipSharp_Runtime_WifiConnect(const unsigned char *name, int name_count, const unsigned char *password,
                                  int password_count, int timeout)
{
    (void)name;
    (void)name_count;
    (void)password;
    (void)password_count;

    // a Connect while connected leaves that network first: here, forgets it
    wifi_joined = 0;
    unsigned long long start = GetTickCount64();
    unsigned long long limit = timeout > 0 ? (unsigned long long)timeout : 0;
    for (;;)
    {
        if (primary_address() != 0)
        {
            wifi_joined = 1;
            return 1;
        }

        unsigned long long waited = GetTickCount64() - start;
        if (waited >= limit)
        {
            return 0;
        }

        unsigned long long left = limit - waited;
        Sleep(left < WIFI_POLL_MILLISECONDS ? (ULONG)left : WIFI_POLL_MILLISECONDS);
    }
}

int ChipSharp_Runtime_WifiConnected(void)
{
    return wifi_joined && primary_address() != 0;
}

unsigned int ChipSharp_Runtime_WifiAddress(void)
{
    return wifi_joined ? primary_address() : 0;
}

void ChipSharp_Runtime_WifiDisconnect(void)
{
    wifi_joined = 0;
}
