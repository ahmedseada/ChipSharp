// ChipSharp runtime for the Espressif ESP32 and ESP32-S3: ChipSharp.Hardware.SpiPeripheral, the chip as a device (a
// peripheral, "slave" in the manuals) on an SPI bus, on SPI2 and SPI3, buses 0 and 1 as Spi's. The two chips' controllers
// are of two generations: what each does with a transfer's bytes, and its pins, are in esp32_device.h and esp32s3_device.h
// (the ESP32's 64 bytes of data registers, the ESP32-S3's DMA). Only a program that uses SpiPeripheral has these files
// (ChipSharp.Abstractions' DeviceModeRuntime).
//
//   ChipSharp_Runtime_SpiPeripheralOpen    the controller set up as a peripheral with the program's two buffers
//   ChipSharp_Runtime_SpiPeripheralRead    the transfer that waits
//   ChipSharp_Runtime_SpiPeripheralReply   what the next transfer gets
//   ChipSharp_Runtime_SpiPeripheralClose   off the bus
//
// The controller moves the bytes of a transfer without the program: they are set up before it, in both directions, the
// reply with filler after it. One interrupt a transfer does the rest, when the select pin goes high: it takes what came,
// calls the program's [Interrupt(Event.SpiPeripheral)] method (SPI_PERIPHERAL_EVENT; a weak one that does nothing without
// it), and sets up the next with what the method left.
//
// The select pin's edge is what ends a transfer here, not the controllers' own flag for it, as that one cannot say that a
// transfer went by while the controller was not ready, or that one has begun. It is the GPIO block's second interrupt
// output, GPIO_NMI in both chips, which the interrupt matrix takes to an ordinary interrupt of level 1 as any other source
// (it can be masked there like the rest, whatever its name): the pin event's handler, on the first one, never sees it, and
// needs no change.
//
// The controller sees the select through the GPIO matrix, which can give it a constant high level instead ("cut" below:
// ESP-IDF's driver does the same around a transfer, spi_slave.c's freeze_cs). It is cut from a transfer's end until the
// controller is set up again, and stays so when another transfer has begun meanwhile. So a transfer is seen whole or not at
// all, and the TX line is high while it is cut: one that is not seen reads filler.
//
// Every interrupt of the runtime has level 1, so this one waits while another handler runs. The transfer it is for is
// safe: the controller has no room for a second one (each chip's header says why). What comes before the controller is
// ready again is lost whole. Hence the pause between two transfers.
//
// Built, and run against models of these registers written from the same manuals; not yet tried on a real board.

#if __has_include("esp32_device.h")
#include "esp32_device.h"
#else
#include "esp32s3_device.h"
#endif

// The program's [Interrupt(Event.SpiPeripheral)] method, by the number of the chip file's "interrupts" table: past the
// core's 32 interrupts, so no interrupt runs it but this file's
#define SPI_PERIPHERAL_EVENT chipsharp_isr_irq33

static struct spi_peripheral peripherals[SPI_BUSES];

void SPI_PERIPHERAL_EVENT(void);

__attribute__((weak)) void SPI_PERIPHERAL_EVENT(void)
{
}

// ---- The transfers -----------------------------------------------------------------------------------------------

// A transfer is under way, or is over with its interrupt still to come.
static u32 busy(const struct spi_peripheral *peripheral)
{
    return device_select_low(peripheral->select) || device_select_pending(peripheral->select);
}

// The controller afresh, with the reply (or filler) to send, and the received buffer to fill when no transfer waits in it.
// One that began meanwhile is spoiled, and the controller does not see it. Interrupts are off.
//
// The look at the pin that counts is the one after the controller has been given it: high then, whatever begins later is
// seen from its first clock on. Low, the transfer may have begun before, with a clock or two gone by, so it is cut again:
// the program never gets one with its beginning missing. TX is the controller's only after that look, so what is cut has
// read nothing but filler.
static void get_ready(int bus)
{
    struct spi_peripheral *peripheral = &peripherals[bus];
    device_cut(bus, peripheral);
    peripheral->receiving = !peripheral->waits;
    device_arm(bus, peripheral);
    u32 spoiled = busy(peripheral);
    if (!spoiled)
    {
        device_join(bus, peripheral);
        spoiled = device_select_low(peripheral->select);
        if (!spoiled)
        {
            device_talk(bus, peripheral);
        }
        else
        {
            device_cut(bus, peripheral);
        }
    }

    peripheral->spoiled = (u8)spoiled;
}

// The select pin went high: the transfer is over.
static void ended(int bus)
{
    struct spi_peripheral *peripheral = &peripherals[bus];
    device_cut(bus, peripheral);
    u32 lost = peripheral->spoiled;
    u32 came = 0;
    if (!lost && peripheral->receiving)
    {
        came = device_came(bus, peripheral, &lost);
    }

    if (came != 0 || lost)
    {
        peripheral->reply_count = 0; // sent once
    }

    device_stop(bus);
    if (came != 0)
    {
        peripheral->count = came;
        peripheral->waits = 1;
        peripheral->telling = 1; // Read and Reply leave the controller to this function
        SPI_PERIPHERAL_EVENT();
        peripheral->telling = 0;
        if (peripheral->received == 0)
        {
            return; // the method has closed it
        }
    }

    get_ready(bus);
}

void SPI_PERIPHERAL_HANDLER(void);

void SPI_PERIPHERAL_HANDLER(void)
{
    for (int bus = 0; bus < SPI_BUSES; bus++)
    {
        if (peripherals[bus].received != 0 && device_select_rose(peripherals[bus].select))
        {
            ended(bus);
        }
    }
}

// ---- The program's functions -------------------------------------------------------------------------------------

static void check_bus(chipsharp_i32 bus)
{
    if (bus < 0 || bus >= SPI_BUSES)
    {
        chipsharp_hardware_failure("System.ArgumentException: SPI bus {0} does not exist: the " SPI_CHIP " has buses 0 (SPI2) "
            "and 1 (SPI3). (Parameter 'bus')", bus, 0, 0, 0);
    }
}

static struct spi_peripheral *opened(chipsharp_i32 bus)
{
    check_bus(bus);
    if (peripherals[bus].received == 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: SPI{0} is not open as a peripheral: call "
            "SpiPeripheral.Open({0}, sck, tx, rx, select, mode, received, reply) first.", bus, 0, 0, 0);
    }

    return &peripherals[bus];
}

static void check_pins(chipsharp_i32 sck, chipsharp_i32 tx, chipsharp_i32 rx, chipsharp_i32 select)
{
    if (!device_drives(sck))
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is not an SCK pin: SCK is any of " SPI_PINS_TEXT ". "
            "(Parameter 'sck')", sck, 0, 0, 0);
    }

    if (!device_drives(tx) || tx == sck)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is not a TX pin: TX (MISO, which a peripheral sends on) "
            "is any of " SPI_PINS_TEXT ", but SCK. (Parameter 'tx')", tx, 0, 0, 0);
    }

    if (!device_reads(rx) || rx == sck || rx == tx)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is not an RX pin: RX (MOSI, which a peripheral receives "
            "on) is any of " SPI_RX_PINS_TEXT ", but SCK and TX. (Parameter 'rx')", rx, 0, 0, 0);
    }

    if (!device_drives(select) || select == sck || select == tx || select == rx)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} is not a select pin: the select is any of "
            SPI_PINS_TEXT ", but SCK, TX and RX. (Parameter 'select')", select, 0, 0, 0);
    }
}

void ChipSharp_Runtime_SpiPeripheralOpen(chipsharp_i32 bus, chipsharp_i32 sck, chipsharp_i32 tx, chipsharp_i32 rx,
    chipsharp_i32 select, chipsharp_i32 mode, chipsharp_u8 *received, chipsharp_i32 received_count, chipsharp_u8 *reply,
    chipsharp_i32 reply_count)
{
    check_bus(bus);
    check_pins(sck, tx, rx, select);
    if (mode < 0 || mode > 3)
    {
        chipsharp_hardware_failure("System.ArgumentException: SPI mode {0} does not exist: the mode is 0, 1, 2 or 3. "
            "(Parameter 'mode')", mode, 0, 0, 0);
    }

    if (received_count <= 0 || reply_count <= 0)
    {
        chipsharp_hardware_failure("System.ArgumentException: SpiPeripheral.Open's received and reply buffers need a byte or "
            "more each: they have {0} and {1}.", received_count, reply_count, 0, 0);
    }

    if (received_count > (chipsharp_i32)SPI_MOST || reply_count > (chipsharp_i32)SPI_MOST)
    {
        chipsharp_hardware_failure("System.ArgumentException: SpiPeripheral.Open's received and reply buffers have {0} and {1} "
            "bytes: the " SPI_CHIP " takes transfers of {2} bytes at the most as a peripheral.", received_count, reply_count,
            (chipsharp_i32)SPI_MOST, 0);
    }

    device_check_buffer(received);
    device_check_buffer(reply);

    ChipSharp_Runtime_SpiPeripheralClose(bus); // open already: afresh
    unsigned int before = device_interrupts_off();
    struct spi_peripheral *peripheral = &peripherals[bus];
    peripheral->reply = reply;
    peripheral->received_size = (u32)received_count;
    peripheral->reply_size = (u32)reply_count;
    peripheral->sck = sck;
    peripheral->tx = tx;
    peripheral->rx = rx;
    peripheral->select = select;
    peripheral->count = 0;
    peripheral->reply_count = 0;
    peripheral->waits = 0;
    peripheral->telling = 0;
    peripheral->received = received;

    // the select's pull-up on, so that nothing is selected while no controller is there
    ChipSharp_Runtime_PinInput(sck);
    ChipSharp_Runtime_PinInput(rx);
    ChipSharp_Runtime_PinInputPull(select, 1);
    device_start(bus, mode);
    device_connect(bus, peripheral);
    device_watch(select);
    get_ready(bus);
    device_interrupts_back(before);
}

chipsharp_i32 ChipSharp_Runtime_SpiPeripheralRead(chipsharp_i32 bus, chipsharp_u8 *data, chipsharp_i32 count)
{
    struct spi_peripheral *peripheral = opened(bus);
    unsigned int before = device_interrupts_off();
    u32 given = 0;
    if (peripheral->waits)
    {
        while (given < peripheral->count && (chipsharp_i32)given < count)
        {
            data[given] = peripheral->received[given];
            given++;
        }

        peripheral->count = 0;
        peripheral->waits = 0;
        if (busy(peripheral))
        {
            peripheral->spoiled = 1; // another is under way, whose bytes were dropped so far: lost whole
        }
        else if (!peripheral->telling)
        {
            get_ready(bus);
        }
    }

    device_interrupts_back(before);
    return (chipsharp_i32)given;
}

chipsharp_i32 ChipSharp_Runtime_SpiPeripheralReply(chipsharp_i32 bus, const chipsharp_u8 *data, chipsharp_i32 count)
{
    struct spi_peripheral *peripheral = opened(bus);
    if (count < 0 || (u32)count > peripheral->reply_size)
    {
        chipsharp_hardware_failure("System.ArgumentException: A reply of {0} bytes is longer than the reply buffer "
            "SpiPeripheral.Open was given ({1} bytes). (Parameter 'data')", count, (chipsharp_i32)peripheral->reply_size, 0, 0);
    }

    // between two transfers only, and never while the controller may be sending from the buffer: a transfer that begins
    // while the bytes are copied is not seen, and gets nothing of either reply
    unsigned int before = device_interrupts_off();
    u32 taken = !peripheral->waits && !busy(peripheral);
    if (taken)
    {
        device_cut(bus, peripheral);
        if (busy(peripheral))
        {
            peripheral->spoiled = 1; // it began just before the cut
            taken = 0;
        }
        else
        {
            device_stop(bus);
            for (chipsharp_i32 i = 0; i < count; i++)
            {
                peripheral->reply[i] = data[i];
            }

            peripheral->reply_count = (u32)count;
            if (!peripheral->telling)
            {
                get_ready(bus);
                taken = !peripheral->spoiled;
            }
        }
    }

    device_interrupts_back(before);
    return (chipsharp_i32)taken;
}

void ChipSharp_Runtime_SpiPeripheralClose(chipsharp_i32 bus)
{
    check_bus(bus);
    unsigned int before = device_interrupts_off();
    struct spi_peripheral *peripheral = &peripherals[bus];
    if (peripheral->received != 0)
    {
        device_unwatch(peripheral->select);
        device_cut(bus, peripheral);
        device_stop(bus);
        device_end(bus);
        ChipSharp_Runtime_PinInput(peripheral->tx);
        ChipSharp_Runtime_PinInput(peripheral->sck);
        ChipSharp_Runtime_PinInput(peripheral->rx);
        ChipSharp_Runtime_PinInput(peripheral->select);
        peripheral->received = 0;
    }

    device_interrupts_back(before);
}
