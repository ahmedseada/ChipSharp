// ChipSharp runtime for the nRF52840: the marker of a build linked for Nordic's SoftDevice S140 6.1.1, a program that
// uses ChipSharp.Hardware.Ble (Nrf52840Runtime adds this header, with nrf52840_ble.c and the shared chipsharp_ble.c, to
// such a build alone: src/ChipSharp.Abstractions/SoftDeviceBuild.cs). nrf52840_runtime.c looks for it
// (__has_include): its start-up then checks the SoftDevice below the program before it turns any interrupt on. And the
// files that drove a peripheral the SoftDevice keeps (Bluetooth LE step 5) look for it too: nrf52840_storage.c (the
// NVMC), nrf52840_saadc.c (TEMP) and nrf52840_usb.c (POWER) go through the SoftDevice's calls below in such a build.

#ifndef NRF52840_BLE_H
#define NRF52840_BLE_H

#define NRF52840_BLE 1 // the build's marker of the SoftDevice (only such a build has this header)

// The SoftDevice's information structure at 0x3000 says S140 6.1.1, ending at 0x26000; else the console says what the
// board has, in one line, and the program stops (chipsharp_halt_failure) before any call of the SoftDevice's.
void nrf52840_ble_check_softdevice(void);

// count bytes (a multiple of 4) to the flash at address (a multiple of 4, in erased flash), through sd_flash_write; and
// the 4 KB page at address erased, through sd_flash_page_erase. Each waits for its operation's end when the SoftDevice is
// enabled (its SoC event), and tries again when the SoftDevice could not fit it between the radio's events. 1 done, 0 not.
int nrf52840_ble_flash_write(__UINT32_TYPE__ address, const __UINT8_TYPE__ *bytes, __UINT32_TYPE__ count);
int nrf52840_ble_flash_erase(__UINT32_TYPE__ address);

// The die's temperature in 0.25 degrees Celsius into *quarters, through sd_temp_get, and 1; 0 (nothing measured) while
// the SoftDevice is not enabled, when TEMP is the program's to read.
int nrf52840_ble_temperature(__INT32_TYPE__ *quarters);

// POWER's GPREGRET made value, through sd_power_gpregret_clr and _set, and 1; 0 (nothing written) while the SoftDevice is
// not enabled. Only where an SVC can run: not with PRIMASK set, nor in the HardFault.
int nrf52840_ble_gpregret(__UINT32_TYPE__ value);

#endif
