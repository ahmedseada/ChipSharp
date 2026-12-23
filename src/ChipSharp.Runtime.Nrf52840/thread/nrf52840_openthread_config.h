// OpenThread's settings in a program that uses ThreadNetwork on the nRF52840 (OPENTHREAD_PROJECT_CORE_CONFIG_FILE): the
// chip's own, as ot-nrf528xx's src/nrf52840/openthread-core-nrf52840-config.h has them (BSD-3-Clause), less what
// ThreadNetwork has no member for, as the ESP32-C6's build has it (src/ChipSharp.Runtime.EspIdf/sdkconfig.thread).
#ifndef NRF52840_OPENTHREAD_CONFIG_H
#define NRF52840_OPENTHREAD_CONFIG_H

#define OPENTHREAD_CONFIG_THREAD_VERSION OT_THREAD_VERSION_1_4
#define OPENTHREAD_CONFIG_PLATFORM_INFO "NRF52840"
#define OPENTHREAD_CONFIG_STACK_VENDOR_OUI 0xf4ce36 // Nordic's, as that file has it

// no log: the console is the program's
#define OPENTHREAD_CONFIG_LOG_OUTPUT OPENTHREAD_CONFIG_LOG_OUTPUT_NONE
#define OPENTHREAD_CONFIG_LOG_LEVEL OT_LOG_LEVEL_NONE

// what the driver leaves to OpenThread, and the times it needs before and after a frame, in microseconds
#define OPENTHREAD_CONFIG_MAC_SOFTWARE_RETRANSMIT_ENABLE 1
#define OPENTHREAD_CONFIG_MAC_SOFTWARE_TX_SECURITY_ENABLE 1
#define OPENTHREAD_CONFIG_MAC_SOFTWARE_TX_TIMING_ENABLE 1
#define OPENTHREAD_CONFIG_MAC_SOFTWARE_RX_TIMING_ENABLE 1
#define OPENTHREAD_CONFIG_MIN_RECEIVE_ON_AHEAD 104
#define OPENTHREAD_CONFIG_MIN_RECEIVE_ON_AFTER 0
#define OPENTHREAD_CONFIG_CSL_RECEIVE_TIME_AHEAD 2000
#define OPENTHREAD_CONFIG_PLATFORM_USEC_TIMER_ENABLE 1

// the settings in the flash through OpenThread's own code (flash.c, flash_nosd.c under it)
#define OPENTHREAD_CONFIG_PLATFORM_FLASH_API_ENABLE 1

// what no member of ThreadNetwork asks for
#define OPENTHREAD_CONFIG_TCP_ENABLE 0
#define OPENTHREAD_CONFIG_TLS_ENABLE 0
#define OPENTHREAD_CONFIG_DNS_CLIENT_ENABLE 0
#define OPENTHREAD_CONFIG_SRP_CLIENT_ENABLE 0
#define OPENTHREAD_CONFIG_ECDSA_ENABLE 0

// JoinWithCode's part, in a program that calls it
#define OPENTHREAD_CONFIG_JOINER_ENABLE CHIPSHARP_THREAD_CODES

// AddWithCode's part, in a program that calls it: a call lets one board in, so one code is enough
#define OPENTHREAD_CONFIG_COMMISSIONER_ENABLE CHIPSHARP_THREAD_ADDS
#define OPENTHREAD_CONFIG_COMMISSIONER_MAX_JOINER_ENTRIES 1

#endif
