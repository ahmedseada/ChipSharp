// ChipSharp runtime for the nRF52840: Bluetooth LE through Nordic's SoftDevice S140 6.1.1, the radio layer ("port") under
// the core every radio shares (src/ChipSharp.Runtime.Shared/chipsharp_ble.c, whose first comment describes the port's
// eleven functions). Only a program that uses ChipSharp.Hardware.Ble has this file: such a program is linked for the
// SoftDevice (src/ChipSharp.Abstractions/SoftDeviceBuild.cs), on the same board, the nRF52840 SuperMini, whose Adafruit UF2
// bootloader keeps Nordic's MBR at 0x0 and S140 6.1.1 at 0x1000-0x26000. Bluetooth LE step 3, the beacon; step 4, the
// GATT peripheral; step 5, what the SoftDevice keeps, through its own calls, for the runtime's other files (the flash
// for Storage, TEMP for Adc.Temperature, POWER's USB events for the USB console); step 6, BleSerial: the core adds the
// Nordic UART Service last in the table (its service, RX the phone writes with or without a response, TX the chip
// notifies), which this port adds as it adds the program's characteristics (RX and TX in its last two slots), its
// writes to RX and CCCD of TX told to the core as the others'.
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
//   enable                           the first time the radio is wanted (a beacon's first advertise, a peripheral's table):
//                                    the SoftDevice enabled (sd_softdevice_enable, the board's 32.768 kHz crystal as the
//                                    low-frequency clock), the crystal HFCLK kept on (sd_clock_hfclk_request), the BLE
//                                    stack's roles set (sd_ble_cfg_set) and the stack enabled with the program's RAM start
//                                    (sd_ble_enable: short of RAM, the console says where the RAM has to start, and the
//                                    program stops). On the USB console's board, POWER handed to the SoftDevice first
//                                    (nrf52840_usb_handover: IRQ 0 off, which sd_softdevice_enable refuses on), then its
//                                    USB events asked for (sd_power_usbdetected_enable, sd_power_usbremoved_enable,
//                                    sd_power_usbpwrrdy_enable), the event pump on, and VBUS looked at once
//                                    (sd_power_usbregstatus_get: it may have come before), as Adafruit's nRF52 Arduino core
//                                    does around sd_softdevice_enable (Bluefruit52Lib's bluefruit.cpp:
//                                    usb_softdevice_pre_enable, "NRF_POWER is restricted prph used by Softdevice, must be
//                                    release before enable SD", then usb_softdevice_post_enable)
//   nrf52840_ble_flash_write,        Storage's writes and erases (nrf52840_storage.c, in such a build): the NVMC is the
//   nrf52840_ble_flash_erase         SoftDevice's, so through sd_flash_write (from a word-aligned buffer in RAM, 256 bytes
//                                    at a time) and sd_flash_page_erase; with the SoftDevice enabled each one ends with its
//                                    SoC event, NRF_EVT_FLASH_OPERATION_SUCCESS or _ERROR, which the event pump takes and the
//                                    call waits for (an ERROR, the SoftDevice found no time between the radio's events, is
//                                    tried again, 8 times in all, as Nordic's fstorage tries again: its
//                                    NRF_FSTORAGE_SD_MAX_RETRIES);
//                                    before it is enabled the call does the work and returns, no event ("If the SoftDevice is
//                                    not enabled no event will be generated, and this call will return NRF_SUCCESS when the
//                                    write has been completed", nrf_soc.h)
//   nrf52840_ble_temperature         Adc.Temperature (nrf52840_saadc.c): TEMP is the SoftDevice's once it is enabled, so
//                                    sd_temp_get then (in 0.25 degrees Celsius, as TEMP's register); before, the SAADC's
//                                    file reads TEMP itself (sd_temp_get is one of the calls "not available when the
//                                    SoftDevice is disabled", nrf_soc.h's SOC_SVC_BASE_NOT_AVAILABLE)
//   nrf52840_ble_gpregret            the USB console's 1200-baud touch (nrf52840_usb.c): GPREGRET, in POWER, through
//                                    sd_power_gpregret_clr and sd_power_gpregret_set while the SoftDevice runs
//   chipsharp_ble_port_advertise     the name (sd_ble_gap_device_name_set, no phone may write it), the advertising bytes
//                                    copied into one of two static buffers, the one the SoftDevice does not read, and the
//                                    set configured with them (sd_ble_gap_adv_set_configure: every 100 ms, a beacon
//                                    non-connectable, a peripheral connectable and scannable; then sd_ble_gap_adv_start;
//                                    while advertising, the new bytes alone)
//   chipsharp_ble_port_service,      the GATT table, the first time a peripheral starts (the SoftDevice keeps it while it
//   _characteristic                  is enabled, so Ble.Start after Ble.Stop adds nothing): each service
//                                    (sd_ble_gatts_service_add, primary), each characteristic in the last service added
//                                    (sd_ble_gatts_characteristic_add: its properties from its access, its value in the
//                                    SoftDevice's memory, variable in length up to maxLength, its first value the core's,
//                                    open to any phone; a CCCD, open, when it notifies). A 128-bit UUID is a base the
//                                    SoftDevice holds (sd_ble_uuid_vs_add: the UUID but its bytes 12 and 13, which are its
//                                    16-bit part) and that 16-bit part
//   chipsharp_ble_port_value         sd_ble_gatts_value_set: the value a phone reads from now on (none before the table is
//                                    in the SoftDevice: it takes the core's value when its characteristic is added)
//   chipsharp_ble_port_notify        sd_ble_gatts_hvx, a notification to the connected phone; while the SoftDevice's queue
//                                    is full (NRF_ERROR_RESOURCES) it waits for a notification to go out
//                                    (BLE_GATTS_EVT_HVN_TX_COMPLETE) and tries again; nothing when the phone went or turned
//                                    notifications off since the core looked
//   chipsharp_ble_port_flush         waits until every notification given has gone out, or the phone went
//   chipsharp_ble_port_stop          no advertising (sd_ble_gap_adv_stop), the phone dropped (sd_ble_gap_disconnect) and
//                                    waited for; the SoftDevice stays enabled (the call that started it starts the same
//                                    set again)
//   chipsharp_isr_irq22              the event pump: SWI2, which the SoftDevice raises when it has events for the program
//                                    (nrf_soc.h: SD_EVT_IRQn is SWI2_IRQn), on at the runtime's priority once a peripheral
//                                    starts. It takes every BLE event (sd_ble_evt_get) and tells the core what the phone did:
//                                    connected (chipsharp_ble_connected), disconnected (chipsharp_ble_disconnected, then
//                                    advertising again by itself unless Ble.Stop came), wrote a value
//                                    (chipsharp_ble_written) or a CCCD (chipsharp_ble_subscribed); and answers what the
//                                    SoftDevice asks the program to: the system attributes (sd_ble_gatts_sys_attr_set,
//                                    none kept), the phone's ATT MTU (sd_ble_gatts_exchange_mtu_reply, 23), its PHY
//                                    (sd_ble_gap_phy_update, the SoftDevice's choice) and data length
//                                    (sd_ble_gap_data_length_update, the SoftDevice's choice), pairing (not supported:
//                                    open characteristics, no pairing), memory for a long write (none), an ATT timeout
//                                    (the phone dropped). Then the SoC's events (sd_evt_get): a flash operation's end
//                                    (the flash calls above wait for it) and, on the USB console's board, VBUS's changes
//                                    (the USB console's driver kept in step with sd_power_usbregstatus_get:
//                                    nrf52840_usb_vbus); the rest are dropped. On from the first start of a peripheral,
//                                    the first flash operation with the SoftDevice enabled, or the enable on the USB
//                                    console's board
//   chipsharp_ble_port_lock, unlock  BASEPRI at the runtime's priority (armv7m_mask), SWI2's: the event pump waits while
//                                    the core changes its state; nothing of the SoftDevice's is masked, as its levels 0, 1
//                                    and 4 are above it, and its SVCs run inside
//   chipsharp_ble_port_begin, poll   nothing: the events come in SWI2
//
// What the SoftDevice keeps (S140 SoftDevice Specification, "Hardware peripherals"; nrf_nvic.h's __NRF_NVIC_SD_IRQS_0):
// RADIO, TIMER0, RTC0, CCM and AAR, EGU5/SWI5 blocked; CLOCK, POWER, TEMP, RNG, ECB, NVMC and the NVIC's use restricted to
// its own calls; interrupt priority levels 0, 1 and 4 its own ("Interrupt priority levels"). The runtime's TIMER1, GPIOTE,
// UARTE0, TWIM0, SPIM2, the SAADC, PWM0-PWM3 and SWI2 (the program's events, "SD_EVT_IRQn") are none of them, and its
// interrupts are at level 7. In such a build the start-up leaves VTOR at the MBR's table (the MBR forwards each interrupt
// to the SoftDevice, which forwards the program's to its table at 0x26000) and gives SVCall the SoftDevice's level 4
// ("Level 4 is used by ... the API functions executed as SVC interrupts", "The priorities of the interrupts reserved by
// the SoftDevice cannot be changed. This includes the SVC interrupt."): armv7m_config.h's
// CHIPSHARP_ARMV7M_VECTORS_FORWARDED and CHIPSHARP_ARMV7M_SVCALL_PRIORITY. What the runtime's other files drove of the
// SoftDevice's peripherals goes through its calls (above): the NVMC (Storage), TEMP (Adc.Temperature), POWER (the USB
// console's VBUS events and GPREGRET). The program's end turns every interrupt off
// (chipsharp_halt), the SoftDevice's too: the radio stops with it, and the USB console's answers after the end drive
// POWER themselves again (nothing of the SoftDevice's can run then).

#include "nrf52840_chip.h"
#include "nrf52840_ble.h"

typedef __INT32_TYPE__ s32;

__attribute__((noreturn)) void chipsharp_halt_failure(void);

// The core's functions for its port (chipsharp_ble.c)
void chipsharp_ble_connected(void);
void chipsharp_ble_disconnected(void);
void chipsharp_ble_subscribed(s32 index, s32 on);
void chipsharp_ble_written(s32 index, const u8 *data, s32 count);
s32 chipsharp_ble_value(s32 index, u8 *data);

// The port's lock (below), which the port takes itself too
void chipsharp_ble_port_lock(void);
void chipsharp_ble_port_unlock(void);

// The program's characteristics the core's table holds (chipsharp_ble.c's CHIPSHARP_BLE_CHARACTERISTICS, the same
// default), then BleSerial's RX (-1) and TX (-2)
#ifndef CHIPSHARP_BLE_CHARACTERISTICS
#define CHIPSHARP_BLE_CHARACTERISTICS 8
#endif
#define CHIPSHARP_BLE_RX (-1)
#define CHIPSHARP_BLE_TX (-2)
#define SLOTS (CHIPSHARP_BLE_CHARACTERISTICS + 2)

#define ACCESS_READ 1
#define ACCESS_WRITE 2
#define ACCESS_NOTIFY 4

// The program's RAM starts here (the linker script's .data, at the chip file's "ble.ramStart"): APP_RAM_BASE, below which
// the RAM is the SoftDevice's
extern unsigned int __chipsharp_data_start[];

// ---- S140 6.1.1's API ------------------------------------------------------------------------------------------------

// The SVC numbers: nrf_sdm.h's SDM_SVC_BASE 0x10 (SD_SOFTDEVICE_ENABLE first); nrf_soc.h's SOC_SVC_BASE_NOT_AVAILABLE 0x2C
// (SD_CLOCK_HFCLK_REQUEST + 22, SD_EVT_GET + 31); ble_ranges.h's BLE_SVC_BASE 0x60 (ble.h: SD_BLE_ENABLE first,
// SD_BLE_EVT_GET + 1, SD_BLE_UUID_VS_ADD + 2, SD_BLE_USER_MEM_REPLY + 6, SD_BLE_CFG_SET + 9), BLE_GAP_SVC_BASE 0x6C
// (ble_gap.h: SD_BLE_GAP_ADV_SET_CONFIGURE + 6, _ADV_START + 7, _ADV_STOP + 8, _DISCONNECT + 10, _DEVICE_NAME_SET + 16,
// _SEC_PARAMS_REPLY + 19, _PHY_UPDATE + 35, _DATA_LENGTH_UPDATE + 36) and BLE_GATTS_SVC_BASE 0xA8 (ble_gatts.h:
// SD_BLE_GATTS_SERVICE_ADD first, _CHARACTERISTIC_ADD + 2, _VALUE_SET + 4, _HVX + 6, _SYS_ATTR_SET + 9,
// _EXCHANGE_MTU_REPLY + 13)
#define SD_SOFTDEVICE_ENABLE 0x10
#define SD_CLOCK_HFCLK_REQUEST 0x42
#define SD_EVT_GET 0x4B

// Step 5's, the SoC's (nrf_soc.h's NRF_SOC_SVCS): SOC_SVC_BASE 0x20, "available when the SoftDevice is disabled"
// (SD_FLASH_PAGE_ERASE + 8, SD_FLASH_WRITE + 9), and on SOC_SVC_BASE_NOT_AVAILABLE 0x2C SD_POWER_GPREGRET_SET + 16,
// _GPREGRET_CLR + 17, SD_TEMP_GET + 32, SD_POWER_USBPWRRDY_ENABLE + 33, _USBDETECTED_ENABLE + 34, _USBREMOVED_ENABLE + 35,
// _USBREGSTATUS_GET + 36
#define SD_FLASH_PAGE_ERASE 0x28
#define SD_FLASH_WRITE 0x29
#define SD_POWER_GPREGRET_SET 0x3C
#define SD_POWER_GPREGRET_CLR 0x3D
#define SD_TEMP_GET 0x4C
#define SD_POWER_USBPWRRDY_ENABLE 0x4D
#define SD_POWER_USBDETECTED_ENABLE 0x4E
#define SD_POWER_USBREMOVED_ENABLE 0x4F
#define SD_POWER_USBREGSTATUS_GET 0x50
#define SD_BLE_ENABLE 0x60
#define SD_BLE_EVT_GET 0x61
#define SD_BLE_UUID_VS_ADD 0x62
#define SD_BLE_USER_MEM_REPLY 0x66
#define SD_BLE_CFG_SET 0x69
#define SD_BLE_GAP_ADV_SET_CONFIGURE 0x72
#define SD_BLE_GAP_ADV_START 0x73
#define SD_BLE_GAP_ADV_STOP 0x74
#define SD_BLE_GAP_DISCONNECT 0x76
#define SD_BLE_GAP_DEVICE_NAME_SET 0x7C
#define SD_BLE_GAP_SEC_PARAMS_REPLY 0x7F
#define SD_BLE_GAP_PHY_UPDATE 0x8F
#define SD_BLE_GAP_DATA_LENGTH_UPDATE 0x90
#define SD_BLE_GATTS_SERVICE_ADD 0xA8
#define SD_BLE_GATTS_CHARACTERISTIC_ADD 0xAA
#define SD_BLE_GATTS_VALUE_SET 0xAC
#define SD_BLE_GATTS_HVX 0xAE
#define SD_BLE_GATTS_SYS_ATTR_SET 0xB1
#define SD_BLE_GATTS_EXCHANGE_MTU_REPLY 0xB5

// What they return (nrf_error.h: NRF_ERROR_BASE_NUM 0; NRF_ERROR_SDM_BASE_NUM 0x1000, nrf_error_sdm.h; ble_err.h's on
// NRF_ERROR_STK_BASE_NUM 0x3000: BLE_ERROR_INVALID_CONN_HANDLE 0x3002, BLE_ERROR_GATTS_SYS_ATTR_MISSING 0x3401)
#define NRF_SUCCESS 0u
#define NRF_ERROR_NO_MEM 4u
#define NRF_ERROR_NOT_FOUND 5u
#define NRF_ERROR_INVALID_STATE 8u
#define NRF_ERROR_RESOURCES 19u
#define BLE_ERROR_INVALID_CONN_HANDLE 0x3002u
#define BLE_ERROR_GATTS_SYS_ATTR_MISSING 0x3401u

// The SoC's events (nrf_soc.h's NRF_SOC_EVTS, from 0: NRF_EVT_HFCLKSTARTED, NRF_EVT_POWER_FAILURE_WARNING,
// NRF_EVT_FLASH_OPERATION_SUCCESS 2, NRF_EVT_FLASH_OPERATION_ERROR 3, the radio's timeslots 4-8,
// NRF_EVT_POWER_USB_POWER_READY 9, NRF_EVT_POWER_USB_DETECTED 10, NRF_EVT_POWER_USB_REMOVED 11)
#define EVT_FLASH_OPERATION_SUCCESS 2u
#define EVT_FLASH_OPERATION_ERROR 3u
#define EVT_POWER_USB_POWER_READY 9u
#define EVT_POWER_USB_DETECTED 10u
#define EVT_POWER_USB_REMOVED 11u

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

// ble_gap.h's ble_gap_adv_data_t: the advertising data, and the scan response's (none)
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

// ble_gap.h: BLE_GAP_ADV_TYPE_CONNECTABLE_SCANNABLE_UNDIRECTED 0x01, BLE_GAP_ADV_TYPE_NONCONNECTABLE_NONSCANNABLE_UNDIRECTED
// 0x05, BLE_GAP_ADV_SET_HANDLE_NOT_SET 0xFF; ble.h's BLE_CONN_CFG_TAG_DEFAULT 0; 100 ms in 625 us units
#define ADV_TYPE_CONNECTABLE 0x01u
#define ADV_TYPE_NONCONNECTABLE 0x05u
#define ADV_SET_HANDLE_NOT_SET 0xFFu
#define CONN_CFG_TAG_DEFAULT 0u
#define ADV_INTERVAL_100MS 160u

// ble_gap.h's BLE_GAP_CFG_ROLE_COUNT (BLE_GAP_CFG_BASE 0x40, ble_ranges.h) and its ble_gap_cfg_role_count_t, the first
// member of ble_cfg_t's gap_cfg: one advertising set, one peripheral link (the GATT peripheral's), no central and none of
// its SMP instances, no QoS channel survey. The SoftDevice reads the member its id names; the rest of the union is zeros.
// Every other setting is the SoftDevice's default (ble.h, ble_gatt.h, ble_gatts.h): ATT MTU 23
// (BLE_GATT_ATT_MTU_DEFAULT), one notification queued (BLE_GATTS_HVN_TX_QUEUE_SIZE_DEFAULT), 10 bases of 128-bit UUIDs
// (BLE_UUID_VS_COUNT_DEFAULT), an attribute table of 1408 bytes (BLE_GATTS_ATTR_TAB_SIZE_DEFAULT)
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

// ble_types.h's ble_uuid_t (the 16-bit UUID, or the 16-bit part of a 128-bit one, and its type: BLE_UUID_TYPE_BLE 1 for
// the Bluetooth SIG's, BLE_UUID_TYPE_VENDOR_BEGIN 2 and up for a base sd_ble_uuid_vs_add gave) and ble_uuid128_t
typedef struct
{
    u16 uuid;
    u8 type;
} uuid;

#define UUID_TYPE_BLE 1u

typedef struct
{
    u8 bytes[16];
} uuid128;

// ble_gatts.h's ble_gatts_attr_md_t: read and write permissions (ble_gap_conn_sec_mode_t, sm in the low 4 bits, lv in
// the high: 1 and 1 is "open", BLE_GAP_CONN_SEC_MODE_SET_OPEN; 0 and 0 "no access"), then the bits vlen (0), vloc (1-2:
// BLE_GATTS_VLOC_STACK 1, the value in the SoftDevice's memory), rd_auth (3) and wr_auth (4)
typedef struct
{
    u8 read_permission;
    u8 write_permission;
    u8 bits;
} attribute_md;

#define SEC_OPEN 0x11u
#define SEC_NO_ACCESS 0x00u
#define MD_VLEN 0x01u
#define MD_VLOC_STACK 0x02u

// ble_gatts.h's ble_gatts_char_md_t: the properties (ble_gatt_char_props_t's bits: broadcast 0, read 1, write_wo_resp 2,
// write 3, notify 4, indicate 5, auth_signed_wr 6), the extended properties (none), no user description, no presentation
// format, the CCCD's metadata (null for none: only a characteristic that notifies has one), no SCCD
typedef struct
{
    u8 properties;
    u8 extended_properties;
    const u8 *user_description;
    u16 user_description_max;
    u16 user_description_count;
    const void *presentation_format;
    const attribute_md *user_description_md;
    const attribute_md *cccd_md;
    const attribute_md *sccd_md;
} characteristic_md;

#define PROPERTY_READ 0x02u
#define PROPERTY_WRITE_WITHOUT_RESPONSE 0x04u
#define PROPERTY_WRITE 0x08u
#define PROPERTY_NOTIFY 0x10u

// ble_gatts.h's ble_gatts_attr_t: the value's UUID and metadata, its first length and offset, its most length, its first
// bytes (copied: the value is in the SoftDevice's memory)
typedef struct
{
    const uuid *type;
    const attribute_md *md;
    u16 initial_count;
    u16 initial_offset;
    u16 max_count;
    const u8 *initial;
} attribute;

// ble_gatts.h's ble_gatts_char_handles_t, ble_gatts_value_t and ble_gatts_hvx_params_t (type BLE_GATT_HVX_NOTIFICATION
// 1, ble_gatt.h)
typedef struct
{
    u16 value;
    u16 user_description;
    u16 cccd;
    u16 sccd;
} characteristic_handles;

typedef struct
{
    u16 count;
    u16 offset;
    const u8 *bytes;
} attribute_value;

typedef struct
{
    u16 handle;
    u8 type;
    u16 offset;
    u16 *count;
    const u8 *bytes;
} hvx_parameters;

#define HVX_NOTIFICATION 1u

_Static_assert(sizeof(characteristic_md) == 28, "ble_gatts_char_md_t is 28 bytes");
_Static_assert(sizeof(attribute) == 20, "ble_gatts_attr_t is 20 bytes");
_Static_assert(sizeof(uuid) == 4, "ble_uuid_t is 4 bytes");
_Static_assert(sizeof(attribute_value) == 8, "ble_gatts_value_t is 8 bytes");
_Static_assert(sizeof(hvx_parameters) == 16, "ble_gatts_hvx_params_t is 16 bytes");

// ble_gatts.h: BLE_GATTS_SRVC_TYPE_PRIMARY 1; ble_types.h: BLE_CONN_HANDLE_INVALID 0xFFFF; ble_gatt.h:
// BLE_GATT_ATT_MTU_DEFAULT 23; ble_gap.h: BLE_GAP_PHY_AUTO 0, BLE_GAP_SEC_STATUS_PAIRING_NOT_SUPP 0x85; ble_hci.h:
// BLE_HCI_REMOTE_USER_TERMINATED_CONNECTION 0x13
#define SERVICE_PRIMARY 1u
#define CONN_HANDLE_INVALID 0xFFFFu
#define ATT_MTU_DEFAULT 23u
#define PHY_AUTO 0u
#define PAIRING_NOT_SUPPORTED 0x85u
#define REMOTE_USER_TERMINATED 0x13u

// The events (ble.h's ble_evt_t: ble_evt_hdr_t's evt_id and evt_len, then the union at offset 4), their ids (ble.h's
// BLE_EVT_USER_MEM_REQUEST, BLE_EVT_BASE 0x01; ble_gap.h's on BLE_GAP_EVT_BASE 0x10; ble_gatts.h's on BLE_GATTS_EVT_BASE
// 0x50) and where their fields are, from the event's first byte: ble_gap_evt_t and ble_common_evt_t have conn_handle at 4
// and their params at 8 (a union with pointers in it: 4-byte aligned), ble_gatts_evt_t conn_handle at 4 and its params at
// 6 (a union of 16-bit fields). The longest event with ChipSharp's settings is BLE_EVT_LEN_MAX(BLE_GATT_ATT_MTU_DEFAULT),
// 52 bytes (ble.h), and the buffer is aligned to BLE_EVT_PTR_ALIGNMENT, 4 ("This buffer must be aligned")
#define EVT_USER_MEM_REQUEST 0x01u
#define EVT_CONNECTED 0x10u
#define EVT_DISCONNECTED 0x11u
#define EVT_SEC_PARAMS_REQUEST 0x13u
#define EVT_PHY_UPDATE_REQUEST 0x21u
#define EVT_DATA_LENGTH_UPDATE_REQUEST 0x23u
#define EVT_WRITE 0x50u
#define EVT_SYS_ATTR_MISSING 0x52u
#define EVT_EXCHANGE_MTU_REQUEST 0x55u
#define EVT_GATTS_TIMEOUT 0x56u
#define EVT_HVN_TX_COMPLETE 0x57u
#define EVENT_BYTES 52u

#define AT_ID 0u            // ble_evt_hdr_t's evt_id
#define AT_CONNECTION 4u    // every event's conn_handle
#define AT_WRITE_HANDLE 6u  // ble_gatts_evt_write_t's handle, then uuid (8), op (12), auth_required (13), offset (14),
#define AT_WRITE_OP 12u     //   len (16) and data (18)
#define AT_WRITE_COUNT 16u
#define AT_WRITE_DATA 18u
#define AT_TX_COUNT 6u      // ble_gatts_evt_hvn_tx_complete_t's count

// ble_gatts.h's BLE_GATTS_OPS: a Write Request (1) and a Write Command (2) carry the bytes written
#define OP_WRITE_REQUEST 1u
#define OP_WRITE_COMMAND 2u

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
SVC(SD_EVT_GET, sd_evt_get, u32 *id)
SVC(SD_BLE_EVT_GET, sd_ble_evt_get, u8 *event, u16 *count)
SVC(SD_BLE_UUID_VS_ADD, sd_ble_uuid_vs_add, const uuid128 *base, u8 *type)
SVC(SD_BLE_USER_MEM_REPLY, sd_ble_user_mem_reply, u32 connection, const void *block)
SVC(SD_BLE_GAP_DISCONNECT, sd_ble_gap_disconnect, u32 connection, u32 hci_status)
SVC(SD_BLE_GAP_SEC_PARAMS_REPLY, sd_ble_gap_sec_params_reply, u32 connection, u32 status, const void *parameters,
    const void *keys)
SVC(SD_BLE_GAP_PHY_UPDATE, sd_ble_gap_phy_update, u32 connection, const u8 *phys)
SVC(SD_BLE_GAP_DATA_LENGTH_UPDATE, sd_ble_gap_data_length_update, u32 connection, const void *parameters,
    void *limitation)
SVC(SD_BLE_GATTS_SERVICE_ADD, sd_ble_gatts_service_add, u32 type, const uuid *service, u16 *handle)
SVC(SD_BLE_GATTS_CHARACTERISTIC_ADD, sd_ble_gatts_characteristic_add, u32 service, const characteristic_md *md,
    const attribute *value, characteristic_handles *handles)
SVC(SD_BLE_GATTS_VALUE_SET, sd_ble_gatts_value_set, u32 connection, u32 handle, const attribute_value *value)
SVC(SD_BLE_GATTS_HVX, sd_ble_gatts_hvx, u32 connection, const hvx_parameters *parameters)
SVC(SD_BLE_GATTS_SYS_ATTR_SET, sd_ble_gatts_sys_attr_set, u32 connection, const u8 *attributes, u32 count, u32 flags)
SVC(SD_BLE_GATTS_EXCHANGE_MTU_REPLY, sd_ble_gatts_exchange_mtu_reply, u32 connection, u32 server_rx_mtu)
SVC(SD_FLASH_PAGE_ERASE, sd_flash_page_erase, u32 page)
SVC(SD_FLASH_WRITE, sd_flash_write, u32 *to, const u32 *from, u32 words)
SVC(SD_POWER_GPREGRET_SET, sd_power_gpregret_set, u32 id, u32 mask)
SVC(SD_POWER_GPREGRET_CLR, sd_power_gpregret_clr, u32 id, u32 mask)
SVC(SD_TEMP_GET, sd_temp_get, s32 *quarters)
SVC(SD_POWER_USBPWRRDY_ENABLE, sd_power_usbpwrrdy_enable, u32 on)
SVC(SD_POWER_USBDETECTED_ENABLE, sd_power_usbdetected_enable, u32 on)
SVC(SD_POWER_USBREMOVED_ENABLE, sd_power_usbremoved_enable, u32 on)
SVC(SD_POWER_USBREGSTATUS_GET, sd_power_usbregstatus_get, u32 *status)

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

// ---- The radio -------------------------------------------------------------------------------------------------------

#define ADVERTISING_BYTES 31u // ble_gap.h's BLE_GAP_ADV_SET_DATA_SIZE_MAX, legacy advertising's

static u8 enabled;          // the SoftDevice and its BLE stack are enabled (once: Stop leaves them so)
static volatile u8 advertising; // the set advertises (sd_ble_gap_adv_start until sd_ble_gap_adv_stop or a connection)
static u8 handle = ADV_SET_HANDLE_NOT_SET; // the advertising set's, which the SoftDevice gives at its first configuration
static u8 reading = 1;      // the buffer the SoftDevice reads (it keeps reading it while it advertises): the next is the other

// Two buffers in the program's RAM ("The memory shall reside in application RAM", ble_gap.h's
// sd_ble_gap_adv_set_configure; "In order to update advertising data while advertising, new advertising buffers must
// be provided"): the core's bytes are lent for the call only, so they are copied into the one the SoftDevice does not read.
static u8 buffers[2][ADVERTISING_BYTES];

#if __has_include("nrf52840_usb_console.h")
// The board's console is the chip's USB port (nrf52840_usb.c, in such a build): POWER, whose USB events it watches, is
// the SoftDevice's once it is enabled
#define USB_CONSOLE 1
void nrf52840_usb_handover(void);
void nrf52840_usb_vbus(u32 status);
#endif

static void events_on(void);

// The SoftDevice and its BLE stack, the first time the radio is wanted.
static void enable(void)
{
#if defined(USB_CONSOLE)
    // POWER's interrupt (IRQ 0, the SoftDevice's: nrf_nvic.h's __NRF_NVIC_SD_IRQS_0) off, and its USB events, which the
    // USB console watched itself until now: sd_softdevice_enable refuses with an interrupt of its own on
    // (NRF_ERROR_SDM_INCORRECT_INTERRUPT_CONFIGURATION)
    nrf52840_usb_handover();
#endif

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
#if defined(USB_CONSOLE)
    // VBUS's changes as the SoftDevice's SoC events from now on (nrf_soc.h: NRF_EVT_POWER_USB_DETECTED, _POWER_READY,
    // _REMOVED), which the event pump takes; then VBUS as it is now, which may have come before (with the pump held off,
    // so that one of those events does not come in the middle)
    check("sd_power_usbdetected_enable", sd_power_usbdetected_enable(1u));
    check("sd_power_usbremoved_enable", sd_power_usbremoved_enable(1u));
    check("sd_power_usbpwrrdy_enable", sd_power_usbpwrrdy_enable(1u));
    events_on();
    chipsharp_ble_port_lock();
    u32 status = 0;
    check("sd_power_usbregstatus_get", sd_power_usbregstatus_get(&status));
    nrf52840_usb_vbus(status);
    chipsharp_ble_port_unlock();
#endif
}

// ---- The peripheral's state ------------------------------------------------------------------------------------------

static u8 events;           // SWI2, the SoftDevice's events for the program, is on (a peripheral started)
static u8 table;            // the GATT table is in the SoftDevice (added once: it keeps it while it is enabled)
static u16 service;         // the last service added: sd_ble_gatts_characteristic_add adds to it
static volatile u8 wanted;  // a peripheral's radio is on: advertise again after a disconnect (Ble.Stop clears it)
static volatile u16 connection = CONN_HANDLE_INVALID; // the phone's link, or none
static volatile u8 coming;  // a connection is on its way (Ble.Stop found the set stopped by one): its event is to come
static volatile u8 dropping; // sd_ble_gap_disconnect asked for the phone's link: its event is to come
static volatile s32 sending; // notifications the SoftDevice has, not sent yet (BLE_GATTS_EVT_HVN_TX_COMPLETE counts them)
static volatile u32 woken;  // an event came (the pump sets it): a wait looks again

// The handles of each characteristic's value and CCCD (0 for none), by slot: the program's 0, 1, ..., then RX, then TX
static u16 values[SLOTS];
static u16 cccds[SLOTS];

static s32 slot(s32 index)
{
    return index == CHIPSHARP_BLE_RX ? CHIPSHARP_BLE_CHARACTERISTICS
           : index == CHIPSHARP_BLE_TX ? CHIPSHARP_BLE_CHARACTERISTICS + 1
                                       : index;
}

static s32 index_of(s32 s)
{
    return s == CHIPSHARP_BLE_CHARACTERISTICS ? CHIPSHARP_BLE_RX
           : s == CHIPSHARP_BLE_CHARACTERISTICS + 1 ? CHIPSHARP_BLE_TX
                                                    : s;
}

static u16 half(const u8 *bytes)
{
    return (u16)(bytes[0] | (bytes[1] << 8));
}

// What the event pump tells the core (chipsharp_ble.c's chipsharp_ble_connected, _disconnected, _subscribed and _written),
// through tell: set once the program's table or its polls need the core's peripheral state, so that a beacon, whose
// program links the pump (SWI2's entry in the vector table) but never Ble.Start, links none of that state.
#define TELL_CONNECTED 0u
#define TELL_DISCONNECTED 1u
#define TELL_SUBSCRIBED 2u
#define TELL_WRITTEN 3u

static void (*volatile tell)(u32 what, s32 index, const u8 *bytes, s32 count);

static void tell_core(u32 what, s32 index, const u8 *bytes, s32 count)
{
    if (what == TELL_CONNECTED)
    {
        chipsharp_ble_connected();
    }
    else if (what == TELL_DISCONNECTED)
    {
        chipsharp_ble_disconnected();
    }
    else if (what == TELL_SUBSCRIBED)
    {
        chipsharp_ble_subscribed(index, count);
    }
    else
    {
        chipsharp_ble_written(index, bytes, count);
    }
}

static void tell_pump(u32 what, s32 index, const u8 *bytes, s32 count)
{
    void (*to)(u32, s32, const u8 *, s32) = tell;
    if (to != 0)
    {
        to(what, index, bytes, count);
    }
}

// The core told from now on, and of a phone connected already (a peripheral without characteristics whose first poll
// comes after the phone).
static void core_on(void)
{
    if (tell == 0)
    {
        chipsharp_ble_port_lock();
        tell = tell_core;
        if (connection != CONN_HANDLE_INVALID && !dropping)
        {
            chipsharp_ble_connected();
        }

        chipsharp_ble_port_unlock();
    }
}

// The radio enabled, and the core told what the phone does.
static void peripheral(void)
{
    if (!enabled)
    {
        enable();
    }

    core_on();
}

// A UUID as the SoftDevice takes it: one of 2 bytes, the Bluetooth SIG's; one of 16, a base the SoftDevice holds (the
// UUID but its bytes 12 and 13: sd_ble_uuid_vs_add gives the base's type, the same one for the same base) and those two
// bytes, its 16-bit part (ble.h: "Bytes 12 and 13 of the provided UUID will not be used internally, since those are
// always replaced by the 16-bit uuid field in ble_uuid_t").
static uuid uuid_of(const u8 *bytes, s32 count)
{
    uuid result;
    if (count == 2)
    {
        result.uuid = half(bytes);
        result.type = UUID_TYPE_BLE;
        return result;
    }

    uuid128 base;
    for (s32 i = 0; i < 16; i++)
    {
        base.bytes[i] = i == 12 || i == 13 ? 0 : bytes[i];
    }

    u8 type = 0;
    u32 added = sd_ble_uuid_vs_add(&base, &type);
    if (added == NRF_ERROR_NO_MEM)
    {
        // BLE_UUID_VS_COUNT_DEFAULT (ble.h): the SoftDevice's settings are its defaults
        say("Bluetooth LE: Nordic's SoftDevice S140 6.1.1 holds 10 bases of 128-bit UUIDs, and the program's services "
            "and characteristics have more. A UUID's base is all of it but its 5th to 8th hex digits, its 16-bit part: "
            "give the UUIDs of your own one base and their own 16-bit parts (6E7C0001-2B5E-..., 6E7C0002-2B5E-...).\r\n");
        chipsharp_halt_failure();
    }

    check("sd_ble_uuid_vs_add", added);
    result.uuid = half(bytes + 12);
    result.type = type;
    return result;
}

// What the SoftDevice says when the table is more than it holds: the attribute table's 1408 bytes
// (BLE_GATTS_ATTR_TAB_SIZE_DEFAULT, ble_gatts.h), which the characteristics' values share.
static void check_table(const char *call, u32 result)
{
    if (result == NRF_ERROR_NO_MEM)
    {
        say("Bluetooth LE: the program's GATT table is more than Nordic's SoftDevice S140 6.1.1 holds with ChipSharp's "
            "settings (its attribute table's 1408 bytes, which every service, characteristic and value shares): give the "
            "characteristics smaller maxLengths, or fewer of them.\r\n");
        chipsharp_halt_failure();
    }

    check(call, result);
}

void chipsharp_ble_port_begin(void)
{
}

void chipsharp_ble_port_poll(void)
{
    core_on(); // a program that polls has a peripheral's state, characteristics or not
}

void chipsharp_ble_port_service(const u8 *bytes, s32 count)
{
    if (table)
    {
        return; // the table again after Ble.Stop: the SoftDevice has it
    }

    peripheral();
    uuid type = uuid_of(bytes, count);
    check_table("sd_ble_gatts_service_add", sd_ble_gatts_service_add(SERVICE_PRIMARY, &type, &service));
}

void chipsharp_ble_port_characteristic(s32 index, const u8 *bytes, s32 count, s32 access, s32 max_length)
{
    if (table)
    {
        return;
    }

    peripheral();
    uuid type = uuid_of(bytes, count);

    // open to any phone (no pairing): read and written as its access says, its value in the SoftDevice's memory, of any
    // length up to maxLength; a CCCD that any phone writes when it notifies (its value must be the SoftDevice's)
    attribute_md cccd = { SEC_OPEN, SEC_OPEN, MD_VLOC_STACK };
    attribute_md md = {
        (access & ACCESS_READ) != 0 ? SEC_OPEN : SEC_NO_ACCESS,
        (access & ACCESS_WRITE) != 0 ? SEC_OPEN : SEC_NO_ACCESS,
        MD_VLEN | MD_VLOC_STACK,
    };
    characteristic_md character = { 0 };
    character.properties = (u8)(((access & ACCESS_READ) != 0 ? PROPERTY_READ : 0u)
                                | ((access & ACCESS_WRITE) != 0 ? PROPERTY_WRITE | PROPERTY_WRITE_WITHOUT_RESPONSE : 0u)
                                | ((access & ACCESS_NOTIFY) != 0 ? PROPERTY_NOTIFY : 0u));
    character.cccd_md = (access & ACCESS_NOTIFY) != 0 ? &cccd : 0;

    // its first value: what the program wrote before Ble.Start (chipsharp_ble_value), or none
    u8 initial[20];
    s32 initial_count = chipsharp_ble_value(index, initial);
    attribute value = { &type, &md, (u16)initial_count, 0, (u16)max_length, initial };
    characteristic_handles handles = { 0, 0, 0, 0 };
    check_table("sd_ble_gatts_characteristic_add", sd_ble_gatts_characteristic_add(service, &character, &value, &handles));
    s32 s = slot(index);
    if (s >= 0 && s < SLOTS)
    {
        values[s] = handles.value;
        cccds[s] = handles.cccd;
    }
}

void chipsharp_ble_port_advertise(s32 connectable, const u8 *name, s32 name_count, const u8 *bytes, s32 count)
{
    if (connectable)
    {
        // the events on (also for a peripheral with no characteristics: it answers the phone's requests and advertises
        // again after a disconnect), and the table the core gave before this the SoftDevice's from now on
        if (!enabled)
        {
            enable();
        }

        events_on();
        table = 1;
    }
    else if (!enabled)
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
        // the new bytes alone (no parameters: ble_gap.h, "while advertising"); a beacon's, as the core starts a peripheral
        // once until Ble.Stop
        check("sd_ble_gap_adv_set_configure", sd_ble_gap_adv_set_configure(&handle, &data_set, 0));
    }
    else
    {
        advertising_parameters parameters = { 0 };
        parameters.type = connectable ? ADV_TYPE_CONNECTABLE : ADV_TYPE_NONCONNECTABLE;
        parameters.interval = ADV_INTERVAL_100MS;
        check("sd_ble_gap_adv_set_configure", sd_ble_gap_adv_set_configure(&handle, &data_set, &parameters));
        wanted = (u8)(connectable != 0);

        // with the event pump held off, so that a phone that connects at once finds advertising on, and its event turns
        // it off (the SVC runs inside: the SoftDevice's level 4 is above the lock's)
        chipsharp_ble_port_lock();
        u32 result = sd_ble_gap_adv_start(handle, CONN_CFG_TAG_DEFAULT);
        advertising = result == NRF_SUCCESS;
        chipsharp_ble_port_unlock();
        check("sd_ble_gap_adv_start", result);
    }

    reading = next;
}

static void nrf52840_ble_events(void);

// The SoftDevice's next events, for a wait that has cleared woken and then found it must wait: asleep until an interrupt
// (armv7m_sleep: one that came since woken was cleared wakes it at once), SWI2's handler taking the events; where the
// runtime's interrupts are masked (Interrupts.Off) SWI2 cannot come, so they are taken here every 100 microseconds.
static void await_events(void)
{
    if (!armv7m_masked())
    {
        armv7m_sleep(&woken);
    }
    else if (events)
    {
        nrf_pause(100);
        nrf52840_ble_events();
    }
}

// Until *flag is 0 (the pump clears it).
static void wait_while(volatile u8 *flag)
{
    for (;;)
    {
        woken = 0;
        if (!*flag)
        {
            return;
        }

        await_events();
    }
}

void chipsharp_ble_port_stop(void)
{
    // with the event pump held off, so that the set's state is the one the SoftDevice had when it was looked at
    chipsharp_ble_port_lock();
    wanted = 0;
    u32 result = NRF_SUCCESS;
    if (advertising)
    {
        result = sd_ble_gap_adv_stop(handle);
        advertising = 0;
        if (result == NRF_ERROR_INVALID_STATE && events)
        {
            // the set stopped by itself: a phone connected (a connectable set stops for nothing else, its duration being
            // 0), and its event, not taken yet, is on its way; the pump drops it, wanted being 0
            coming = 1;
            result = NRF_SUCCESS;
        }
    }

    chipsharp_ble_port_unlock();
    check("sd_ble_gap_adv_stop", result);

    // a phone connected: dropped, and waited for, so that the next start finds the link free
    wait_while(&coming);
    if (connection != CONN_HANDLE_INVALID)
    {
        chipsharp_ble_port_lock();
        if (connection != CONN_HANDLE_INVALID && !dropping)
        {
            dropping = 1;
            (void)sd_ble_gap_disconnect(connection, REMOTE_USER_TERMINATED); // refused: the link is going already
        }

        chipsharp_ble_port_unlock();
        wait_while(&dropping);
    }
}

void chipsharp_ble_port_value(s32 index, const u8 *bytes, s32 count)
{
    s32 s = slot(index);
    if (s < 0 || s >= SLOTS || values[s] == 0)
    {
        return; // not in the SoftDevice yet: its characteristic takes the core's value when it is added
    }

    // copied: the SoftDevice reads RAM ("The memory shall reside in application RAM"), and a span may be in flash
    u8 copy[20];
    for (s32 i = 0; i < count && i < 20; i++)
    {
        copy[i] = bytes[i];
    }

    attribute_value value = { (u16)count, 0, copy };
    check("sd_ble_gatts_value_set", sd_ble_gatts_value_set(CONN_HANDLE_INVALID, values[s], &value));
}

void chipsharp_ble_port_notify(s32 index, const u8 *bytes, s32 count)
{
    s32 s = slot(index);
    if (s < 0 || s >= SLOTS || values[s] == 0)
    {
        return;
    }

    u8 copy[20];
    for (s32 i = 0; i < count && i < 20; i++)
    {
        copy[i] = bytes[i];
    }

    for (;;)
    {
        // with the pump held off: a notification counted before its BLE_GATTS_EVT_HVN_TX_COMPLETE can come
        chipsharp_ble_port_lock();
        u16 link = connection;
        s32 queued = sending;
        u32 result = NRF_ERROR_INVALID_STATE;
        if (link != CONN_HANDLE_INVALID && !dropping)
        {
            u16 sent = (u16)count;
            hvx_parameters parameters = { values[s], HVX_NOTIFICATION, 0, &sent, copy };
            result = sd_ble_gatts_hvx(link, &parameters);
            if (result == NRF_SUCCESS)
            {
                sending++;
            }
        }

        chipsharp_ble_port_unlock();
        if (result != NRF_ERROR_RESOURCES)
        {
            // sent; or the phone went, or turned notifications off, since the core looked (the SoftDevice's
            // NRF_ERROR_INVALID_STATE, BLE_ERROR_INVALID_CONN_HANDLE, BLE_ERROR_GATTS_SYS_ATTR_MISSING): nothing to send to
            if (result != NRF_SUCCESS && result != NRF_ERROR_INVALID_STATE && result != BLE_ERROR_INVALID_CONN_HANDLE
                && result != BLE_ERROR_GATTS_SYS_ATTR_MISSING)
            {
                refused("sd_ble_gatts_hvx", result);
            }

            return;
        }

        // the SoftDevice's queue is full of the program's notifications: until one of them goes out (or, with none
        // counted, until the next event), or the phone goes
        for (u8 first = 1;; first = 0)
        {
            chipsharp_ble_port_lock();
            u8 waiting = connection == link && !dropping && (queued > 0 ? sending >= queued : first || woken == 0);
            woken = 0;
            chipsharp_ble_port_unlock();
            if (!waiting)
            {
                break;
            }

            await_events();
        }
    }
}

void chipsharp_ble_port_flush(void)
{
    for (;;)
    {
        chipsharp_ble_port_lock();
        u8 pending = sending > 0 && connection != CONN_HANDLE_INVALID;
        woken = 0;
        chipsharp_ble_port_unlock();
        if (!pending)
        {
            return;
        }

        await_events();
    }
}

// ---- What the SoftDevice keeps, for the runtime's other files --------------------------------------------------------

// A flash operation the SoftDevice has, until its SoC event (the pump clears it), and whether that event said it failed
static volatile u8 flashing;
static volatile u8 flash_failed;

// The words sd_flash_write reads: "p_src" word-aligned (else NRF_ERROR_INVALID_ADDR), and left as they are until the
// operation's event (nrf_soc.h); Storage's bytes may be anywhere, so they are copied here, 256 bytes at a time (a write is
// at most a page's words, 1024: nrf_soc.h)
#define FLASH_WORDS 64u
static u32 flash_words[FLASH_WORDS];

// An operation the SoftDevice gives up on (NRF_EVT_FLASH_OPERATION_ERROR: it found no time for it between the radio's
// events) is tried again, this many times in all
#define FLASH_TRIES 8u

// One flash operation: with words 0 an erase of the page at address (sd_flash_page_erase takes its number), else words
// words from flash_words to address (sd_flash_write). Before the SoftDevice is enabled the call does it and returns; after, it starts
// it, and its SoC event says how it went: until then the program sleeps (SWI2 on, the pump takes the event), or, where
// the runtime's interrupts are masked, takes the events itself. 1 done, 0 refused (an address the SoftDevice does not let
// the program write: NRF_ERROR_INVALID_ADDR, _FORBIDDEN) or failed every time.
static int flash(u32 address, u32 words)
{
    for (u32 tries = 0; tries < FLASH_TRIES; tries++)
    {
        u8 on = enabled;
        if (on)
        {
            events_on();
        }

        flashing = on;
        flash_failed = 0;
        u32 result = words == 0 ? sd_flash_page_erase(address / 4096u)
                                : sd_flash_write((u32 *)(__UINTPTR_TYPE__)address, flash_words, words);
        if (result != NRF_SUCCESS)
        {
            flashing = 0;
            return 0;
        }

        wait_while(&flashing);
        if (!flash_failed)
        {
            return 1;
        }
    }

    return 0;
}

int nrf52840_ble_flash_write(u32 address, const u8 *bytes, u32 count)
{
    for (u32 done = 0; done < count;)
    {
        u32 piece = count - done < 4u * FLASH_WORDS ? count - done : 4u * FLASH_WORDS;
        u8 *to = (u8 *)flash_words;
        for (u32 i = 0; i < piece; i++)
        {
            to[i] = bytes[done + i];
        }

        if (!flash(address + done, piece / 4u))
        {
            return 0;
        }

        done += piece;
    }

    return 1;
}

int nrf52840_ble_flash_erase(u32 address)
{
    return flash(address, 0);
}

int nrf52840_ble_temperature(s32 *quarters)
{
    if (!enabled)
    {
        return 0;
    }

    check("sd_temp_get", sd_temp_get(quarters));
    return 1;
}

int nrf52840_ble_gpregret(u32 value)
{
    if (!enabled)
    {
        return 0;
    }

    // GPREGRET is 8 bits (PS "POWER"): cleared, then the value's bits set, as a write of it does
    check("sd_power_gpregret_clr", sd_power_gpregret_clr(0, 0xFFu));
    check("sd_power_gpregret_set", sd_power_gpregret_set(0, value));
    return 1;
}

// A SoC event (the pump's): a flash operation's end; on the USB console's board VBUS's changes, the USB console kept in
// step with the USB regulator's status; the rest (NRF_EVT_HFCLKSTARTED after sd_clock_hfclk_request) dropped.
static void soc_event(u32 id)
{
    if (id == EVT_FLASH_OPERATION_SUCCESS || id == EVT_FLASH_OPERATION_ERROR)
    {
        flash_failed = id == EVT_FLASH_OPERATION_ERROR;
        flashing = 0;
    }
#if defined(USB_CONSOLE)
    else if (id == EVT_POWER_USB_DETECTED || id == EVT_POWER_USB_POWER_READY || id == EVT_POWER_USB_REMOVED)
    {
        u32 status = 0;
        check("sd_power_usbregstatus_get", sd_power_usbregstatus_get(&status));
        nrf52840_usb_vbus(status);
    }
#endif
}

// ---- The event pump --------------------------------------------------------------------------------------------------

// The events' buffer: BLE_EVT_LEN_MAX(BLE_GATT_ATT_MTU_DEFAULT) bytes, 4-byte aligned (ble.h's BLE_EVT_PTR_ALIGNMENT)
static union
{
    u32 align;
    u8 bytes[EVENT_BYTES];
} event;

// A phone wrote: the bytes to the core, by the characteristic whose value or CCCD it wrote.
static void written(const u8 *bytes)
{
    u16 at = half(bytes + AT_WRITE_HANDLE);
    u8 op = bytes[AT_WRITE_OP];
    u16 count = half(bytes + AT_WRITE_COUNT);
    const u8 *written_bytes = bytes + AT_WRITE_DATA;
    if ((op != OP_WRITE_REQUEST && op != OP_WRITE_COMMAND) || at == 0)
    {
        return;
    }

    for (s32 s = 0; s < SLOTS; s++)
    {
        if (values[s] == at)
        {
            tell_pump(TELL_WRITTEN, index_of(s), written_bytes, count);
            return;
        }

        if (cccds[s] == at)
        {
            // the Client Characteristic Configuration (Bluetooth Core Specification v5.4, Vol 3, Part G, 3.3.3.3): bit 0
            // notifications on
            tell_pump(TELL_SUBSCRIBED, index_of(s), 0, count > 0 && (written_bytes[0] & 1u) != 0);
            return;
        }
    }
}

// One event: what it says to the core, and what it asks of the program. A reply the SoftDevice refuses (the link went
// meanwhile) ends its procedure, not the program; advertising again does not fail.
static void handle_event(const u8 *bytes)
{
    u16 link = half(bytes + AT_CONNECTION);
    switch (half(bytes + AT_ID))
    {
    case EVT_CONNECTED:
        advertising = 0; // a connection ends the connectable set's advertising (ble_gap.h, BLE_GAP_EVT_CONNECTED)
        connection = link;
        coming = 0;
        if (!wanted)
        {
            // Ble.Stop came as the phone connected: dropped
            dropping = 1;
            (void)sd_ble_gap_disconnect(link, REMOTE_USER_TERMINATED);
        }
        else
        {
            tell_pump(TELL_CONNECTED, 0, 0, 0);
        }
        break;

    case EVT_DISCONNECTED:
        connection = CONN_HANDLE_INVALID;
        dropping = 0;
        sending = 0;
        tell_pump(TELL_DISCONNECTED, 0, 0, 0);
        if (wanted)
        {
            // the same set, as it was configured: a peripheral advertises again by itself
            check("sd_ble_gap_adv_start", sd_ble_gap_adv_start(handle, CONN_CFG_TAG_DEFAULT));
            advertising = 1;
        }
        break;

    case EVT_SEC_PARAMS_REQUEST:
        // no pairing: every characteristic is open (ble_gap.h, BLE_GAP_SEC_STATUS_PAIRING_NOT_SUPP)
        (void)sd_ble_gap_sec_params_reply(link, PAIRING_NOT_SUPPORTED, 0, 0);
        break;

    case EVT_PHY_UPDATE_REQUEST:
    {
        // ble_gap_phys_t's tx_phys and rx_phys: BLE_GAP_PHY_AUTO, the SoftDevice's choice from the phone's wishes, as
        // Nordic's examples answer
        u8 phys[2] = { PHY_AUTO, PHY_AUTO };
        (void)sd_ble_gap_phy_update(link, phys);
        break;
    }

    case EVT_DATA_LENGTH_UPDATE_REQUEST:
        // null parameters: the SoftDevice's choice ("Set to NULL to use automatic values for all members", ble_gap.h)
        (void)sd_ble_gap_data_length_update(link, 0, 0);
        break;

    case EVT_WRITE:
        written(bytes);
        break;

    case EVT_SYS_ATTR_MISSING:
        // none kept (no bonding): the system attributes as for a new phone ("If the pointer is NULL, the system attribute
        // info is initialized, assuming that the application does not have any previously saved system attribute data
        // for this device", ble_gatts.h)
        (void)sd_ble_gatts_sys_attr_set(link, 0, 0, 0);
        break;

    case EVT_EXCHANGE_MTU_REQUEST:
        // the default ATT MTU, 23: a value has at most 20 bytes
        (void)sd_ble_gatts_exchange_mtu_reply(link, ATT_MTU_DEFAULT);
        break;

    case EVT_GATTS_TIMEOUT:
        // the phone did not answer an ATT request in time: the link is no use any more (ble_gatts.h)
        dropping = 1;
        (void)sd_ble_gap_disconnect(link, REMOTE_USER_TERMINATED);
        break;

    case EVT_HVN_TX_COMPLETE:
        sending = sending > bytes[AT_TX_COUNT] ? sending - bytes[AT_TX_COUNT] : 0;
        break;

    case EVT_USER_MEM_REQUEST:
        // no memory for a long write (queued writes): a value fits one write of the default MTU
        (void)sd_ble_user_mem_reply(link, 0);
        break;

    default:
        // the connection's parameters, PHY or data length now in use, the advertising set's end and the rest: nothing
        break;
    }
}

// Every event the SoftDevice has: the BLE stack's, then the SoC's. Then a wait looks again.
static void nrf52840_ble_events(void)
{
    for (;;)
    {
        u16 count = EVENT_BYTES;
        u32 result = sd_ble_evt_get(event.bytes, &count);
        if (result == NRF_ERROR_NOT_FOUND)
        {
            break;
        }

        check("sd_ble_evt_get", result);
        handle_event(event.bytes);
    }

    u32 id;
    while (sd_evt_get(&id) == NRF_SUCCESS)
    {
        soc_event(id);
    }

    woken = 1;
}

// SWI2 (nrf_soc.h's SD_EVT_IRQn), which the SoftDevice raises when it has events for the program.
void chipsharp_isr_irq22(void)
{
    nrf52840_ble_events();
}

// SWI2 on, at the runtime's priority (the start-up gave every interrupt that one: armv7m_startup.c), once a peripheral
// starts; one the SoftDevice raised before (the HFCLK's start) comes at once.
static void events_on(void)
{
    if (!events)
    {
        events = 1;
        armv7m_enable_irq(NRF52840_IRQ_EGU2_SWI2);
    }
}

// The core's state, which the radio's events change from the SoftDevice's SWI2: the runtime's interrupts masked, at
// level 7 (BASEPRI), the SoftDevice's levels 0, 1 and 4 not.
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
