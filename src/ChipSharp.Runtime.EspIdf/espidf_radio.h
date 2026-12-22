// The chip's one Wi-Fi radio shared by the station (ChipSharp.Hardware's Wifi), the access point (WifiAccessPoint) and
// ESP-NOW (EspNow), in a program built with ESP-IDF that uses WifiAccessPoint or EspNow (src/ChipSharp.Abstractions/
// EspIdfBuild.cs). Each starts and stops on its own, in any order, so none of them may set the driver's mode, start it
// or stop it by itself: espidf_radio.c does, for whoever uses the radio now. No other program has these files: a program
// that uses Wifi alone, or Wifi and Net, is built as before, byte for byte.
//
// Who includes it: espidf_radio.c, espidf_access_point.c, espidf_espnow.c, and espidf_wifi.c in such a program, whose
// text the runtime then starts with "#define CHIPSHARP_RADIO_SHARED 1" and this header (EspIdfXtensaRuntime.StationSource):
// the three calls of its start that would take the radio for the station alone become espidf_radio.c's (the end below).
#ifndef ESPIDF_RADIO_H
#define ESPIDF_RADIO_H

#include <stdint.h>
#include "chipsharp_hardware.h"

/// Stops the program with <message> ("System.InvalidOperationException: ...": espressif_failures.c).
__attribute__((noreturn)) void chipsharp_fail(const char *message);

/// True when the code running may wait: not an interrupt's handler, the interrupts not held off, the scheduler running
/// (espidf_xtensa.c's can_wait, which is that file's own and stays so for programs without the radio's files).
int chipsharp_radio_can_wait(void);

/// The first line of a member that waits for the radio: a program that holds its interrupts off stops with a message,
/// as Net's members do (chipsharp_net.c), instead of waiting for ever.
#define RADIO_WAITS(member)                                                                                            \
    do                                                                                                                 \
    {                                                                                                                  \
        if (!chipsharp_radio_can_wait())                                                                               \
        {                                                                                                              \
            chipsharp_fail("System.InvalidOperationException: " member " waits for the radio, which it cannot do "     \
                           "while Interrupts.Off holds the interrupts off: call it after Interrupts.Restore.");        \
        }                                                                                                              \
    } while (0)

#if CHIPSHARP_NET_wifi

#include "freertos/FreeRTOS.h"
#include "freertos/event_groups.h"
#include "esp_err.h"
#include "esp_wifi.h"

// Who uses the radio, a bit each. The station and ESP-NOW share the station's interface (WIFI_IF_STA): ESP-NOW's address
// is the station's, and both work at once.
#define RADIO_STATION 1u // Wifi: from the first Connect on, for good (Disconnect leaves the network, not the radio)
#define RADIO_POINT 2u   // WifiAccessPoint: from Start to Stop
#define RADIO_NOW 4u     // EspNow: from Start to Stop

/// ESP-IDF's result of a step: true for ESP_OK; else false, with a warning in ESP-IDF's log that names the step and the
/// error, never a network's name or password.
int chipsharp_radio_ok(const char *what, esp_err_t err);

/// The Wi-Fi driver there, not started: the event loop, NVS and esp_wifi_init, whichever is not there yet.
esp_err_t chipsharp_radio_init(void);

/// <user>'s interface up beside those in use, the driver started if it was not; the access point with its configuration
/// <point> (NULL for the others). When a step fails, what was up before is still up, and nothing more.
esp_err_t chipsharp_radio_add(unsigned user, wifi_config_t *point);

/// <user>'s interface down unless another uses it; the driver stopped when nobody does. True when ESP-IDF did it, so that
/// the interface's event comes; false when there was nothing to do, or ESP-IDF refused.
int chipsharp_radio_remove(unsigned user);

/// The driver's memory given back (esp_wifi_deinit) when nobody uses the radio.
void chipsharp_radio_release(void);

/// True while <user> has the radio.
int chipsharp_radio_uses(unsigned user);

/// True after a start that did not end: the driver's own lock is held then, so any call of it may wait for ever.
int chipsharp_radio_dead(void);

/// The ticks to wait for at least <milliseconds> from now.
uint64_t chipsharp_radio_ticks(int64_t milliseconds);

/// Waits for <bits> of <group>, at most <ticks> ticks: true when they came.
int chipsharp_radio_wait(EventGroupHandle_t group, EventBits_t bits, uint64_t ticks);

/// The access point's (espidf_access_point.c, a program that uses WifiAccessPoint alone has it): what the driver's new
/// access point is configured as until Start configures it.
void chipsharp_access_point_lock(void) __attribute__((weak));

#if CHIPSHARP_RADIO_SHARED
// espidf_wifi.c's start in such a program: the driver may be there already, started for the access point or ESP-NOW, and
// the station's mode is added to theirs. The rest of that file (the network joined, left and lost) is the station's alone
#define esp_wifi_init(config) ((void)(config), chipsharp_radio_init())
#define esp_wifi_set_mode(mode) ((void)(mode), ESP_OK)
#define esp_wifi_start() chipsharp_radio_add(RADIO_STATION, NULL)
#endif

#endif

#endif
