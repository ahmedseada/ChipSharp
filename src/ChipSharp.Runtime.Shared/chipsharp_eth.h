// What a chip's Ethernet MAC driver gives the lwIP port (chipsharp_lwip.c), native Ethernet B: the STM32H743's ETH
// (src/ChipSharp.Runtime.Stm32h743/stm32h743_eth.c), and on the PC a test's stand-in. lwIP runs with NO_SYS=1 (lwIP's
// "Use this mode if you do not run an OS on your system"): everything here is called from the program's own calls of
// Ethernet and Net and their waits, never from an interrupt (lwIP: "not from interrupt context"), so the driver polls its
// DMA descriptors and needs no interrupt of its own.
#ifndef CHIPSHARP_ETH_H
#define CHIPSHARP_ETH_H

#include "chipsharp_hardware.h"

// Powers the PHY, starts the MAC and its DMA, and writes the board's 6-byte MAC address into mac (a locally administered
// address made from the chip's unique ID, where the chip has none of its own). 1 when it started; 0 when it could not
// (no PHY answered on MDIO), and then nothing runs. A start after a start starts again.
chipsharp_i32 chipsharp_eth_start(chipsharp_u8 *mac);

// Stops the MAC and its DMA (the PHY keeps its link); frames neither go nor come until the next start.
void chipsharp_eth_stop(void);

// 1 while the PHY says the link is up, after the MAC was set to the link's speed and duplex; 0 otherwise. Polled: each
// call reads the PHY (a few microseconds on MDIO).
chipsharp_i32 chipsharp_eth_link_up(void);

// Hands one whole frame (destination address on, without the FCS, which the MAC adds), count bytes, to the MAC. 1 when it
// took it (copied: frame may be reused at once); 0 when it has no room now (every transmit descriptor still the MAC's).
chipsharp_i32 chipsharp_eth_send(const chipsharp_u8 *frame, chipsharp_i32 count);

// Copies the next frame the MAC received (without its FCS) into frame, at most capacity bytes, and gives its descriptor
// back to the MAC. Its length; 0 when none has come; a frame longer than capacity or received with an error is dropped.
chipsharp_i32 chipsharp_eth_receive(chipsharp_u8 *frame, chipsharp_i32 capacity);

// The milliseconds since the start, for lwIP's sys_now (wraps after 49 days, which lwIP's timeouts allow).
chipsharp_u32 chipsharp_eth_milliseconds(void);

// 1 when the program may wait here (the polling and the time need the interrupts: not inside Interrupts.Off, not in an
// interrupt's handler); 0 otherwise, and then Ethernet's and Net's waiting calls stop the program with a message.
chipsharp_i32 chipsharp_eth_can_wait(void);

#endif
