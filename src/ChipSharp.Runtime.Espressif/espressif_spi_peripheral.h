// ChipSharp runtime for the Espressif ESP32 and ESP32-S3: what espressif_spi_peripheral.c shares with each chip's half of
// ChipSharp.Hardware.SpiPeripheral, esp32_device.h or esp32s3_device.h, which defines:
//
//   SPI_CHIP, SPI_PINS_TEXT, SPI_RX_PINS_TEXT   the chip's name, and its pins, as the messages have them
//   SPI_MOST                                    the bytes of the longest transfer it takes
//   SPI_PERIPHERAL_HANDLER                      the handler of the core's interrupt the select pins raise
//   device_interrupts_off, _back                the runtime's interrupts off, and back as they were
//   device_drives(pin), device_reads(pin)       whether the chip has the pin, and can drive it
//   device_check_buffer(buffer)                 stops the program when the controller cannot reach a buffer
//   device_start(bus, mode), device_end(bus)    the controller through a reset as a peripheral; at rest again
//   device_connect(bus, peripheral)             SCK and RX to the controller's signals, TX high (or let go, its pull-up on)
//   device_cut(bus, peripheral)                 the controller sees no select, and TX is as device_connect left it
//   device_join(bus, peripheral)                it sees the select pin
//   device_talk(bus, peripheral)                and TX is its own
//   device_arm(bus, peripheral)                 afresh for the next transfer: the reply and filler to send, the received
//                                               buffer to fill (peripheral->receiving) or nothing kept
//   device_stop(bus)                            nothing reads the reply buffer from here on (the select is cut)
//   device_came(bus, peripheral, lost)          the bytes the transfer that ended left in the received buffer; 1 in lost
//                                               when it had some that are not there
//   device_watch(select), device_unwatch        the pin's rising edge raises the interrupt, or nothing does
//   device_select_low(select)                   its level
//   device_select_pending(select)               an edge has come that device_select_rose has not said yet
//   device_select_rose(select)                  1 once for each rising edge, in the handler

#ifndef ESPRESSIF_SPI_PERIPHERAL_H
#define ESPRESSIF_SPI_PERIPHERAL_H

#include "chipsharp_hardware.h"

typedef unsigned char u8;
typedef unsigned int u32;

#define SPI_BUSES 2
#define FILLER 0xffu

struct spi_peripheral
{
    // the program's buffers, from Open to Close; received is 0 on a bus that is not open
    u8 *volatile received;
    u8 *reply;
    u32 received_size;
    u32 reply_size;
    int sck;
    int tx;
    int rx;
    int select;

    u32 count;       // the transfer's bytes in received
    u32 reply_count; // the reply's bytes in reply, for the next transfer
    u8 receiving;    // this transfer's bytes are kept: no transfer waits
    u8 waits;        // a transfer is over, and waits for Read; the next one's bytes are dropped
    u8 spoiled;      // the transfer began before the controller was ready: not one for the program
    u8 telling;      // the program's method runs for a transfer, and the controller is set up after it
};

#endif
