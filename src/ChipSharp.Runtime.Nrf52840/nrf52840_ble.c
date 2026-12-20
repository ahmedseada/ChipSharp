// ChipSharp runtime for the nRF52840: Bluetooth LE through Nordic's SoftDevice S140 6.1.1, the radio layer ("port") under
// the core every radio shares (src/ChipSharp.Runtime.Shared/chipsharp_ble.c, whose first comment describes the port's
// eleven functions). Only a program that uses ChipSharp.Hardware.Ble has this file: such a program is linked for the
// SoftDevice (src/ChipSharp.Abstractions/SoftDeviceBuild.cs), on the same board, the nRF52840 SuperMini, whose Adafruit UF2
// bootloader keeps Nordic's MBR at 0x0 and S140 6.1.1 at 0x1000-0x26000. Bluetooth LE step 3: the beacon.
//
// Freestanding: no header of Nordic's. The SVC numbers, the structures and the values below are those of S140 6.1.1's API
// headers (s140_nrf52_6.1.1_API/include, as TinyGo's bluetooth repository carries them: softdevice/s140_nrf52_6.1.1/),
// named where each is used, and declared here in ChipSharp's own words; the SoftDevice itself is the board's, never
// ChipSharp's. A call of the SoftDevice is an SVC instruction whose number names the function, its arguments and result
// in r0-r3 as for any function (nrf_svc.h's SVCALL: "svc number", "bx r14"); the MBR passes it on to the SoftDevice.
//
//   nrf52840_ble_check_softdevice    the start-up's check (nrf52840_runtime.c calls it before it turns any interrupt
//                                    on): the SoftDevice's information structure at 0x3000 (nrf_sdm.h's
//                                    SOFTDEVICE_INFO_STRUCT_OFFSET 0x2000 past nrf_mbr.h's MBR_SIZE 0x1000) says S140
//                                    6.1.1 ending at 0x26000, or the console says what the board has, in one line, and the
//                                    program stops (chipsharp_halt_failure) before any SVC. With no SoftDevice the MBR
//                                    would forward the interrupts into erased flash, so the check comes first
//   chipsharp_ble_port_advertise     the first time: the SoftDevice enabled (sd_softdevice_enable, the board's 32.768 kHz
//                                    crystal as the low-frequency clock), the crystal HFCLK kept on
//                                    (sd_clock_hfclk_request), the BLE stack's roles set (sd_ble_cfg_set) and the stack
//                                    enabled with the program's RAM start (sd_ble_enable: short of RAM, the console says
//                                    where the RAM has to start, and the program stops). Then each time: the name
//                                    (sd_ble_gap_device_name_set, no phone may write it), the advertising bytes copied into
//                                    one of two static buffers, the one the SoftDevice does not read, and the set
//                                    configured with them (sd_ble_gap_adv_set_configure: non-connectable every 100 ms, then
//                                    sd_ble_gap_adv_start; while advertising, the new bytes alone)
//   chipsharp_ble_port_stop          sd_ble_gap_adv_stop; the SoftDevice stays enabled (Advertise starts the same set again)
//   chipsharp_ble_port_lock, unlock  BASEPRI at the runtime's priority (armv7m_mask): nothing of the SoftDevice's is
//                                    masked, as its levels 0, 1 and 4 are above it
//   chipsharp_ble_port_begin, poll   nothing yet: a beacon has no events to take in (the SWI2 event pump is step 4's)
//   ..._service, _characteristic,    the peripheral's, step 4's: a program that reaches them stops saying the nRF52840
//   _value, _notify, _flush          runs beacons so far (chipsharp check refuses the members that call them)
//
// What the SoftDevice keeps (S140 SoftDevice Specification, "Hardware peripherals"; nrf_nvic.h's __NRF_NVIC_SD_IRQS_0):
// RADIO, TIMER0, RTC0, CCM and AAR, EGU5/SWI5 blocked; CLOCK, POWER, TEMP, RNG, ECB, NVMC and the NVIC's use restricted to
// its own calls; interrupt priority levels 0, 1 and 4 its own ("Interrupt priority levels"). The runtime's TIMER1, GPIOTE,
// UARTE0, TWIM0, SPIM2, the SAADC and PWM0-PWM3 are none of them, and its interrupts are at level 7. In such a build the
// start-up leaves VTOR at the MBR's table (the MBR forwards each interrupt to the SoftDevice, which forwards the program's
// to its table at 0x26000) and gives SVCall the SoftDevice's level 4 ("Level 4 is used by ... the API functions executed
// as SVC interrupts", "The priorities of the interrupts reserved by the SoftDevice cannot be changed. This includes the
// SVC interrupt."): armv7m_config.h's CHIPSHARP_ARMV7M_VECTORS_FORWARDED and CHIPSHARP_ARMV7M_SVCALL_PRIORITY. check
// refuses Storage.Write, Storage.Erase and Adc.Temperature beside Ble (the NVMC and TEMP; through sd_flash_write and
// sd_temp_get in a later step), and the USB console board (POWER's interrupt, IRQ 0). The program's end turns every
// interrupt off (chipsharp_halt), the SoftDevice's too: the radio stops with it.

#include "nrf52840_chip.h"
#include "nrf52840_ble.h"

typedef __INT32_TYPE__ s32;

__attribute__((noreturn)) void chipsharp_halt_failure(void);

// The program's RAM starts here (the linker script's .data, at the chip file's "ble.ramStart"): APP_RAM_BASE, below which
// the RAM is the SoftDevice's
extern unsigned int __chipsharp_data_start[];

// ---- S140 6.1.1's API ------------------------------------------------------------------------------------------------

// The SVC numbers: nrf_sdm.h's SDM_SVC_BASE 0x10 (SD_SOFTDEVICE_ENABLE first); nrf_soc.h's SOC_SVC_BASE_NOT_AVAILABLE 0x2C
// (SD_CLOCK_HFCLK_REQUEST + 22); ble_ranges.h's BLE_SVC_BASE 0x60 (ble.h: SD_BLE_ENABLE first, SD_BLE_CFG_SET + 9) and
// BLE_GAP_SVC_BASE 0x6C (ble_gap.h: SD_BLE_GAP_ADV_SET_CONFIGURE + 6, _ADV_START + 7, _ADV_STOP + 8, _DEVICE_NAME_SET + 16)
#define SD_SOFTDEVICE_ENABLE 0x10
#define SD_CLOCK_HFCLK_REQUEST 0x42
#define SD_BLE_ENABLE 0x60
#define SD_BLE_CFG_SET 0x69
#define SD_BLE_GAP_ADV_SET_CONFIGURE 0x72
#define SD_BLE_GAP_ADV_START 0x73
#define SD_BLE_GAP_ADV_STOP 0x74
#define SD_BLE_GAP_DEVICE_NAME_SET 0x7C

// What they return (nrf_error.h: NRF_ERROR_BASE_NUM 0; NRF_ERROR_SDM_BASE_NUM 0x1000, nrf_error_sdm.h; ble_err.h's on
// NRF_ERROR_STK_BASE_NUM 0x3000)
#define NRF_SUCCESS 0u
#define NRF_ERROR_NO_MEM 4u

// nrf_sdm.h's nrf_clock_lf_cfg_t: the low-frequency clock's source (NRF_CLOCK_LF_SRC_XTAL 1), the RC oscillator's
// calibration intervals (0 for a crystal), its accuracy (NRF_CLOCK_LF_ACCURACY_250_PPM 0)
typedef struct
{
    u8 source;
    u8 rc_ctiv;
    u8 rc_temp_ctiv;
    u8 accuracy;
} lf_clock;

// ble_types.h's ble_data_t: a buffer the SoftDevice reads, and its length
typedef struct
{
    u8 *bytes;
    u16 count;
} data;

// ble_gap.h's ble_gap_adv_data_t: the advertising data, and the scan response's (none: a beacon is not scannable)
typedef struct
{
    data advertising;
    data scan_response;
} advertising_data;

// ble_gap.h's ble_gap_adv_params_t: properties (ble_gap_adv_properties_t: type, then the bits anonymous and
// include_tx_power), the peer's address (none), the interval in 625 us units, the duration in 10 ms units (0: until
// stopped), the most advertising events (0: no limit), the channel mask (ble_gap_ch_mask_t, 5 bytes: none masked), the
// filter policy (0: any), the primary and secondary PHYs (BLE_GAP_PHY_AUTO 0: 1 Mbps), the set id and the scan request
// notification (bits 0-3 and 4)
typedef struct
{
    u8 type;
    u8 properties;
    const void *peer_address;
    u32 interval;
    u16 duration;
    u8 max_events;
    u8 channel_mask[5];
    u8 filter_policy;
    u8 primary_phy;
    u8 secondary_phy;
    u8 set_id;
} advertising_parameters;

_Static_assert(sizeof(advertising_parameters) == 24, "ble_gap_adv_params_t is 24 bytes");
_Static_assert(sizeof(advertising_data) == 16, "ble_gap_adv_data_t is 16 bytes");

// ble_gap.h: BLE_GAP_ADV_TYPE_NONCONNECTABLE_NONSCANNABLE_UNDIRECTED 0x05, BLE_GAP_ADV_SET_HANDLE_NOT_SET 0xFF; ble.h's
// BLE_CONN_CFG_TAG_DEFAULT 0; 100 ms in 625 us units
#define ADV_TYPE_NONCONNECTABLE 0x05u
#define ADV_SET_HANDLE_NOT_SET 0xFFu
#define CONN_CFG_TAG_DEFAULT 0u
#define ADV_INTERVAL_100MS 160u

// ble_gap.h's BLE_GAP_CFG_ROLE_COUNT (BLE_GAP_CFG_BASE 0x40, ble_ranges.h) and its ble_gap_cfg_role_count_t, the first
// member of ble_cfg_t's gap_cfg: one advertising set, one peripheral link (for step 4), no central and none of its SMP
// instances, no QoS channel survey. The SoftDevice reads the member its id names; the rest of the union is zeros
#define BLE_GAP_CFG_ROLE_COUNT 0x40u
typedef struct
{
    u8 adv_set_count;
    u8 periph_role_count;
    u8 central_role_count;
    u8 central_sec_count;
    u8 qos_channel_survey_role_available;
    u8 rest[11];
} role_count;

// The SVC functions, as nrf_svc.h's SVCALL makes them: the arguments stay in r0-r3, the result comes back in r0.
#define SVC(number, name, ...)                                                                                         \
    __attribute__((naked, noinline, used)) static u32 name(__VA_ARGS__)                                                \
    {                                                                                                                  \
        __asm__ volatile("svc %0\n\tbx lr" : : "I"(number) : "r0");                                                    \
    }

typedef void (*fault_handler)(u32 id, u32 pc, u32 info);

SVC(SD_SOFTDEVICE_ENABLE, sd_softdevice_enable, const lf_clock *clock, fault_handler handler)
SVC(SD_CLOCK_HFCLK_REQUEST, sd_clock_hfclk_request, void)
SVC(SD_BLE_CFG_SET, sd_ble_cfg_set, u32 id, const void *config, u32 app_ram_base)
SVC(SD_BLE_ENABLE, sd_ble_enable, u32 *app_ram_base)
SVC(SD_BLE_GAP_DEVICE_NAME_SET, sd_ble_gap_device_name_set, const u8 *write_permission, const u8 *name, u16 count)
SVC(SD_BLE_GAP_ADV_SET_CONFIGURE, sd_ble_gap_adv_set_configure, u8 *handle, const advertising_data *bytes,
    const advertising_parameters *parameters)
SVC(SD_BLE_GAP_ADV_START, sd_ble_gap_adv_start, u32 handle, u32 conn_cfg_tag)
SVC(SD_BLE_GAP_ADV_STOP, sd_ble_gap_adv_stop, u32 handle)

// ---- The messages ----------------------------------------------------------------------------------------------------

static unsigned int length(const char *text)
{
    unsigned int count = 0;
    while (text[count] != 0)
    {
        count++;
    }

    return count;
}

static void say(const char *text)
{
    chipsharp_failure_write(text, length(text));
}

// value in hex, upper case: digits of them at least (8 for an address, fewer leading zeros dropped with 1)
static void say_hex(u32 value, unsigned int digits)
{
    char text[8];
    unsigned int n = 0;
    do
    {
        unsigned int digit = value & 0xFu;
        text[n++] = (char)(digit < 10u ? '0' + digit : 'A' + digit - 10u);
        value >>= 4;
    } while ((value != 0 || n < digits) && n < 8u);

    char reversed[8];
    for (unsigned int i = 0; i < n; i++)
    {
        reversed[i] = text[n - 1u - i];
    }

    chipsharp_failure_write(reversed, n);
}

static void say_decimal(u32 value)
{
    char text[10];
    unsigned int n = 0;
    do
    {
        text[n++] = (char)('0' + value % 10u);
        value /= 10u;
    } while (value != 0);

    char reversed[10];
    for (unsigned int i = 0; i < n; i++)
    {
        reversed[i] = text[n - 1u - i];
    }

    chipsharp_failure_write(reversed, n);
}

// A call the SoftDevice refused, which ChipSharp's port does not expect: its result, and the stop.
__attribute__((noreturn)) static void refused(const char *call, u32 result)
{
    say("Bluetooth LE: Nordic's SoftDevice S140 6.1.1 refused ");
    say(call);
    say(" with 0x");
    say_hex(result, 8);
    say(" (nrf_error.h's codes; 0x1001 is an interrupt of the SoftDevice's on, or one at its priority levels 0, 1 or 4). "
        "This is a bug in ChipSharp: please report it, with the program.\r\n");
    chipsharp_halt_failure();
}

static void check(const char *call, u32 result)
{
    if (result != NRF_SUCCESS)
    {
        refused(call, result);
    }
}

// What a member that is not a beacon's says, should a program reach one (check refuses them: their port is step 4's).
__attribute__((noreturn)) static void not_yet(void)
{
    say("Unhandled exception. System.PlatformNotSupportedException: The nRF52840 runs Bluetooth LE beacons so far "
        "(Ble.Advertise and Ble.Stop): its peripheral and BleSerial come later (docs/hardware/ble.md).\r\n");
    chipsharp_halt_failure();
}

// The SoftDevice's fault handler (nrf_sdm.h's nrf_fault_handler_t, in HardFault's context: no SVC there): what it says,
// and the stop. NRF_FAULT_ID_SD_ASSERT 0x1, the SoftDevice's own assertion; NRF_FAULT_ID_APP_MEMACC 0x1001, the program
// wrote RAM or a peripheral the SoftDevice protects (info: 0 for its RAM, else the PREGION[0] sub-region it wrote).
static void fault(u32 id, u32 pc, u32 info)
{
    say(id == 0x1001u
            ? "Bluetooth LE: Nordic's SoftDevice S140 6.1.1 stopped the program, which wrote its RAM or a peripheral it "
              "keeps"
            : "Bluetooth LE: Nordic's SoftDevice S140 6.1.1 stopped with a fault of its own");
    say(" (fault id 0x");
    say_hex(id, 1);
    say(" at 0x");
    say_hex(pc, 8);
    say(", info 0x");
    say_hex(info, 1);
    say(").\r\n");
    chipsharp_halt_failure();
}

// ---- The start-up's check --------------------------------------------------------------------------------------------

// The SoftDevice's information structure (nrf_sdm.h: SD_INFO_STRUCT_SIZE_GET, SD_SIZE_GET, SD_FWID_GET, SD_ID_GET,
// SD_VERSION_GET at MBR_SIZE + SOFTDEVICE_INFO_STRUCT_OFFSET + 0x00, 0x08, 0x0C, 0x10, 0x14), and at + 0x04 the magic number
// Adafruit's bootloader compares before it reads the rest (lib/sdk11/components/libraries/bootloader_dfu/dfu_types.h:
// SD_MAGIC_NUMBER 0x51B1E5DB; is_sd_existed() reads SOFTDEVICE_INFO_STRUCT_ADDRESS + 4)
#define INFO 0x3000u
#define INFO_BYTE(offset) (*(volatile const u8 *)(INFO + (offset)))
#define INFO_WORD(offset) (*(volatile const u32 *)(INFO + (offset)))
#define INFO_HALF(offset) (*(volatile const u16 *)(INFO + (offset)))
#define SD_MAGIC_NUMBER 0x51B1E5DBu

// S140 6.1.1's (nrf_sdm.h 6.1.1: SD_VARIANT_ID 140, SD_VERSION 6001001; its firmware id 0xB6 and its end, the
// program's first address, 0x26000, as Nordic's s140_nrf52_6.1.1_softdevice.hex has them at 0x300C and 0x3008)
#define S140_ID 140u
#define S140_VERSION 6001001u
#define S140_FWID 0xB6u
#define S140_END 0x26000u

void nrf52840_ble_check_softdevice(void)
{
    u32 magic = INFO_WORD(0x04);
    u32 size = INFO_BYTE(0x00);
    u32 end = INFO_WORD(0x08);
    u32 fwid = INFO_HALF(0x0C);
    u32 id = size > 0x10u ? INFO_WORD(0x10) : 0;      // SD_ID_GET: 0 (SDM_INFO_FIELD_INVALID) in a shorter structure
    u32 version = size > 0x14u ? INFO_WORD(0x14) : 0; // SD_VERSION_GET
    if (magic == SD_MAGIC_NUMBER && id == S140_ID && version == S140_VERSION && end == S140_END && fwid == S140_FWID)
    {
        return;
    }

    say("Bluetooth LE needs Nordic's SoftDevice S140 6.1.1 in the flash at 0x1000-0x26000, and this board has ");
    if (magic != SD_MAGIC_NUMBER)
    {
        say("none there");
    }
    else
    {
        // as INFO_UF2.TXT names it (Adafruit's ghostfat.c: "S" + SD_ID_GET, SD_VERSION_GET as major.minor.bugfix)
        say("S");
        say_decimal(id);
        say(" ");
        say_decimal(version / 1000000u);
        say(".");
        say_decimal(version / 1000u % 1000u);
        say(".");
        say_decimal(version % 1000u);
        if (fwid != S140_FWID && id == S140_ID && version == S140_VERSION)
        {
            say(" with firmware id 0x");
            say_hex(fwid, 4);
        }

        say(" at 0x1000-0x");
        say_hex(end, 1);
    }

    say(". Its bootloader's drive says which one it has (INFO_UF2.TXT's \"SoftDevice:\" line); docs/hardware/ble.md says "
        "how to put S140 6.1.1 on it, or build the program without Ble.\r\n");
    chipsharp_halt_failure();
}

// ---- The port --------------------------------------------------------------------------------------------------------

#define ADVERTISING_BYTES 31u // ble_gap.h's BLE_GAP_ADV_SET_DATA_SIZE_MAX, legacy advertising's

static u8 enabled;          // the SoftDevice and its BLE stack are enabled (once: Stop leaves them so)
static u8 advertising;      // the set advertises (between sd_ble_gap_adv_start and sd_ble_gap_adv_stop)
static u8 handle = ADV_SET_HANDLE_NOT_SET; // the advertising set's, which the SoftDevice gives at its first configuration
static u8 reading = 1;      // the buffer the SoftDevice reads (it keeps reading it while it advertises): the next is the other

// Two buffers in the program's RAM ("The memory shall reside in application RAM", ble_gap.h's
// sd_ble_gap_adv_set_configure; "In order to update advertising data while advertising, new advertising buffers must
// be provided"): the core's bytes are lent for the call only, so they are copied into the one the SoftDevice does not read.
static u8 buffers[2][ADVERTISING_BYTES];

// The SoftDevice and its BLE stack, at the first Advertise.
static void enable(void)
{
    // the SuperMini's 32.768 kHz crystal on P0.00 and P0.01 (targets/board/nrf52840-supermini.json), 250 ppm, as TinyGo
    // gives it (nrf528xx.go's clockConfigXtal); a board whose crystal does not start stays in this call
    static const lf_clock crystal = { 1u, 0u, 0u, 0u };
    check("sd_softdevice_enable", sd_softdevice_enable(&crystal, fault));

    // the 32 MHz crystal (started at reset, nrf52840_runtime.c) kept on now that the SoftDevice runs the clocks, so that
    // TIMER1's microseconds and UARTE0's speed stay the crystal's (nrf_soc.h: sd_clock_hfclk_request)
    check("sd_clock_hfclk_request", sd_clock_hfclk_request());

    u32 base = (u32)(__UINTPTR_TYPE__)__chipsharp_data_start;
    static const role_count roles = { 1u, 1u, 0u, 0u, 0u, { 0 } };
    check("sd_ble_cfg_set", sd_ble_cfg_set(BLE_GAP_CFG_ROLE_COUNT, &roles, base));

    // ble.h's sd_ble_enable: on return *app_ram_base is the least APP_RAM_BASE the SoftDevice needs for these settings;
    // NRF_ERROR_NO_MEM when the program's RAM starts below it
    u32 need = base;
    u32 result = sd_ble_enable(&need);
    if (result == NRF_ERROR_NO_MEM)
    {
        say("Bluetooth LE: Nordic's SoftDevice S140 6.1.1 needs the RAM below 0x");
        say_hex(need, 8);
        say(" for ChipSharp's settings, and the program's RAM starts at 0x");
        say_hex(base, 8);
        say(". Make the \"ramStart\" of \"ble\" in targets/chip/nrf52840.json 0x");
        say_hex(need, 8);
        say(" and build again.\r\n");
        chipsharp_halt_failure();
    }

    check("sd_ble_enable", result);
    enabled = 1;
}

void chipsharp_ble_port_begin(void)
{
}

void chipsharp_ble_port_poll(void)
{
}

void chipsharp_ble_port_advertise(s32 connectable, const u8 *name, s32 name_count, const u8 *bytes, s32 count)
{
    if (connectable)
    {
        not_yet();
    }

    if (!enabled)
    {
        enable();
    }

    // the GAP Device Name a phone reads: the program's, no phone may write it (ble_gap.h's
    // BLE_GAP_CONN_SEC_MODE_SET_NO_ACCESS: ble_gap_conn_sec_mode_t's sm 0, lv 0)
    static const u8 no_access = 0;
    check("sd_ble_gap_device_name_set", sd_ble_gap_device_name_set(&no_access, name, (u16)name_count));

    u8 next = (u8)(reading ^ 1u);
    for (s32 i = 0; i < count; i++)
    {
        buffers[next][i] = bytes[i];
    }

    advertising_data data_set = { { buffers[next], (u16)count }, { 0, 0 } };
    if (advertising)
    {
        // the new bytes alone (no parameters: ble_gap.h, "while advertising")
        check("sd_ble_gap_adv_set_configure", sd_ble_gap_adv_set_configure(&handle, &data_set, 0));
    }
    else
    {
        advertising_parameters parameters = { 0 };
        parameters.type = ADV_TYPE_NONCONNECTABLE;
        parameters.interval = ADV_INTERVAL_100MS;
        check("sd_ble_gap_adv_set_configure", sd_ble_gap_adv_set_configure(&handle, &data_set, &parameters));
        check("sd_ble_gap_adv_start", sd_ble_gap_adv_start(handle, CONN_CFG_TAG_DEFAULT));
        advertising = 1;
    }

    reading = next;
}

void chipsharp_ble_port_stop(void)
{
    if (advertising)
    {
        check("sd_ble_gap_adv_stop", sd_ble_gap_adv_stop(handle));
        advertising = 0;
    }
}

void chipsharp_ble_port_service(const u8 *uuid, s32 uuid_count)
{
    (void)uuid;
    (void)uuid_count;
    not_yet();
}

void chipsharp_ble_port_characteristic(s32 index, const u8 *uuid, s32 uuid_count, s32 access, s32 max_length)
{
    (void)index;
    (void)uuid;
    (void)uuid_count;
    (void)access;
    (void)max_length;
    not_yet();
}

void chipsharp_ble_port_value(s32 index, const u8 *bytes, s32 count)
{
    (void)index;
    (void)bytes;
    (void)count;
    not_yet();
}

void chipsharp_ble_port_notify(s32 index, const u8 *bytes, s32 count)
{
    (void)index;
    (void)bytes;
    (void)count;
    not_yet();
}

void chipsharp_ble_port_flush(void)
{
    not_yet();
}

// The core's state, which the radio's events will change from the SoftDevice's SWI2 (step 4): the runtime's interrupts
// masked, at level 7 (BASEPRI), the SoftDevice's levels 0, 1 and 4 not.
static u32 masked;
static u32 depth;

void chipsharp_ble_port_lock(void)
{
    u32 before = armv7m_mask();
    if (depth++ == 0)
    {
        masked = before;
    }
}

void chipsharp_ble_port_unlock(void)
{
    if (--depth == 0)
    {
        armv7m_unmask(masked);
    }
}
