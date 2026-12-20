// ChipSharp runtime for the nRF52840: the marker of a build linked for Nordic's SoftDevice S140 6.1.1, a program that
// uses ChipSharp.Hardware.Ble (Nrf52840Runtime adds this header, with nrf52840_ble.c and the shared chipsharp_ble.c, to
// such a build alone: src/ChipSharp.Abstractions/SoftDeviceBuild.cs). nrf52840_runtime.c looks for it
// (__has_include): its start-up then checks the SoftDevice below the program before it turns any interrupt on.

#ifndef NRF52840_BLE_H
#define NRF52840_BLE_H

#define NRF52840_BLE 1 // the build's marker of the SoftDevice (only such a build has this header)

// The SoftDevice's information structure at 0x3000 says S140 6.1.1, ending at 0x26000; else the console says what the
// board has, in one line, and the program stops (chipsharp_halt_failure) before any call of the SoftDevice's.
void nrf52840_ble_check_softdevice(void);

#endif
