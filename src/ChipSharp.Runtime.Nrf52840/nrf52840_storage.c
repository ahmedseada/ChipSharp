// ChipSharp runtime for the Nordic nRF52840: the storage area (ChipSharp.Hardware.Storage). Freestanding, like
// nrf52840_runtime.c; only a program that uses Storage is built with this file (Nrf52840Runtime's IStorageRuntime).
//
// The area: the flash after the program, from the first 4 KB page it leaves free to 0xF4000 (the linker script's
// __chipsharp_storage_start and _end): the program's region ends at 0xEA000, and the 40 KB after it, 0xEA000-0xF3FFF,
// are the area the board's UF2 bootloader (Adafruit's nRF52 bootloader) keeps for an application's data: a UF2 copy
// never writes there; the bootloader and its settings are above. Read where it is. Written through the NVMC (nRF52840
// product specification, 4.3 "NVMC - Non-volatile memory controller"), which the program drives itself: CONFIG's WEN 1
// (write) or 2 (erase), ERASEPAGE with the page's address, a word written as one
// 32-bit store, READY polled after each, CONFIG back to 0 (read only). A word takes only a write to bits that are 1, so
// Write checks first that its bytes read 0xFF, and reads them back after; Erase reads its pages back.
//
// In a program that uses Ble (linked for Nordic's SoftDevice S140 6.1.1: its build has nrf52840_ble.h), the NVMC is the
// SoftDevice's (S140 SoftDevice Specification, "Hardware peripherals": restricted, used through its API), so a write goes
// through sd_flash_write and an erase through sd_flash_page_erase instead (nrf52840_ble_flash_write and _erase, in
// nrf52840_ble.c, which wait for each operation's end), the same checks and read-backs around them. Bluetooth LE step 5.
//
// What runs meanwhile: the CPU halts while the NVMC writes or erases (the code is in this flash), its interrupts wait:
// a word's write takes up to 41 us, a page's erase up to 85 ms (the product specification's tWRITE and tERASEPAGE). With
// the SoftDevice enabled, it fits each operation between the radio's events, and the program sleeps until it is done.
//
//   ChipSharp_Runtime_StorageSize        __chipsharp_storage_end - __chipsharp_storage_start
//   ChipSharp_Runtime_StorageEraseSize   4096
//   ChipSharp_Runtime_StorageWriteSize   4
//   ChipSharp_Runtime_StorageRead        from the flash where it is
//   ChipSharp_Runtime_StorageWrite       a word at a time, then read back
//   ChipSharp_Runtime_StorageErase       page by page, then read back

#include "nrf52840_chip.h"

#if __has_include("nrf52840_ble.h")
// a program that uses Ble: the flash through the SoftDevice
#include "nrf52840_ble.h"
#endif

#if __has_include("nrf52840_thread.h")
// a program that uses ThreadNetwork: OpenThread's loop, an interrupt, writes its settings through the NVMC too, and leaves
// CONFIG read only, so it waits while one of the steps below has set it (its level is under the runtime's: armv7m_mask)
#include "nrf52840_thread.h"
#define NVMC_BEGIN u32 mask = armv7m_mask()
#define NVMC_END armv7m_unmask(mask)
#else
#define NVMC_BEGIN
#define NVMC_END
#endif

#define ERASE_UNIT 4096u
#define WRITE_UNIT 4u

#define CONFIG_READ 0u
#define CONFIG_WRITE 1u
#define CONFIG_ERASE 2u

static void wait_ready(void)
{
    while ((NVMC_READY & 1u) == 0)
    {
    }
}

// A word at address (a multiple of 4) from four bytes; true (a refused write shows in the read back).
static int program_unit(u32 address, const chipsharp_u8 *bytes)
{
    u32 word = (u32)bytes[0] | ((u32)bytes[1] << 8) | ((u32)bytes[2] << 16) | ((u32)bytes[3] << 24);
    NVMC_BEGIN;
    NVMC_CONFIG = CONFIG_WRITE;
    wait_ready();
    *(volatile u32 *)address = word;
    wait_ready();
    NVMC_CONFIG = CONFIG_READ;
    wait_ready();
    NVMC_END;
    return 1;
}

// The 4 KB page at address.
static int erase_unit(u32 address)
{
    NVMC_BEGIN;
    NVMC_CONFIG = CONFIG_ERASE;
    wait_ready();
    NVMC_ERASEPAGE = address;
    wait_ready();
    NVMC_CONFIG = CONFIG_READ;
    wait_ready();
    NVMC_END;
    return 1;
}

// After a write or an erase: nothing to do (the NVMC's cache holds instructions only).
static void after_change(void)
{
}

// ---- the area, from the linker script (only a program that refers to them has them) ---------------------------------

extern chipsharp_u8 __chipsharp_storage_start[];
extern chipsharp_u8 __chipsharp_storage_end[];

static u32 area_size(void)
{
    return (u32)(__chipsharp_storage_end - __chipsharp_storage_start);
}

// True when count bytes from offset are inside the area (ChipSharp.Library checked it already: this keeps a mistaken
// call from writing anywhere else).
static int inside(chipsharp_i32 offset, chipsharp_i32 count)
{
    return offset >= 0 && count >= 0 && (u32)offset <= area_size() && (u32)count <= area_size() - (u32)offset;
}

// True when every one of count bytes at at reads value.
static int all(const volatile chipsharp_u8 *at, u32 count, chipsharp_u8 value)
{
    for (u32 i = 0; i < count; i++)
    {
        if (at[i] != value)
        {
            return 0;
        }
    }

    return 1;
}

chipsharp_i32 ChipSharp_Runtime_StorageSize(void)
{
    return (chipsharp_i32)area_size();
}

chipsharp_i32 ChipSharp_Runtime_StorageEraseSize(void)
{
    return (chipsharp_i32)ERASE_UNIT;
}

chipsharp_i32 ChipSharp_Runtime_StorageWriteSize(void)
{
    return (chipsharp_i32)WRITE_UNIT;
}

chipsharp_i32 ChipSharp_Runtime_StorageRead(chipsharp_i32 offset, chipsharp_u8 *data, chipsharp_i32 count)
{
    if (!inside(offset, count))
    {
        return 0;
    }

    const volatile chipsharp_u8 *from = __chipsharp_storage_start + offset;
    for (chipsharp_i32 i = 0; i < count; i++)
    {
        data[i] = from[i];
    }

    return 1;
}

chipsharp_i32 ChipSharp_Runtime_StorageWrite(chipsharp_i32 offset, const chipsharp_u8 *data, chipsharp_i32 count)
{
    if (!inside(offset, count) || ((u32)offset & (WRITE_UNIT - 1u)) != 0 || ((u32)count & (WRITE_UNIT - 1u)) != 0)
    {
        return 0;
    }

    // erased first: a unit that is not erased cannot be programmed again
    const volatile chipsharp_u8 *to = __chipsharp_storage_start + offset;
    if (!all(to, (u32)count, 0xFFu))
    {
        return 0;
    }

#if defined(NRF52840_BLE)
    if (!nrf52840_ble_flash_write((u32)(__UINTPTR_TYPE__)to, data, (u32)count))
    {
        return 0;
    }
#else
    for (u32 done = 0; done < (u32)count; done += WRITE_UNIT)
    {
        if (!program_unit((u32)(to + done), data + done))
        {
            return 0;
        }
    }
#endif

    after_change();
    // read back: bytes the flash did not take (a worn or protected flash) are the write's failure
    for (chipsharp_i32 i = 0; i < count; i++)
    {
        if (to[i] != data[i])
        {
            return 0;
        }
    }

    return 1;
}

chipsharp_i32 ChipSharp_Runtime_StorageErase(chipsharp_i32 offset, chipsharp_i32 length)
{
    if (!inside(offset, length) || ((u32)offset & (ERASE_UNIT - 1u)) != 0 || ((u32)length & (ERASE_UNIT - 1u)) != 0)
    {
        return 0;
    }

    const volatile chipsharp_u8 *at = __chipsharp_storage_start + offset;
    for (u32 done = 0; done < (u32)length; done += ERASE_UNIT)
    {
#if defined(NRF52840_BLE)
        if (!nrf52840_ble_flash_erase((u32)(__UINTPTR_TYPE__)(at + done)))
#else
        if (!erase_unit((u32)(at + done)))
#endif
        {
            return 0;
        }
    }

    after_change();
    return all(at, (u32)length, 0xFFu);
}
