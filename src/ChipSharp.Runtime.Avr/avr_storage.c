// ChipSharp runtime for the AVRs: the storage area (ChipSharp.Hardware.Storage), the chip's data EEPROM. Freestanding,
// like avr_runtime.c; only a program that uses Storage is built with this file and the chip's header beside it
// (avr_storage_chip.h, which the chip's runtime writes: AvrRuntime.Storage): where EECR is (EEDR, EEARL and EEARH
// follow it, on the ATmega328P, the ATmega32U4 and the ATtiny85 alike) and how big the EEPROM is.
//
// The area is the whole EEPROM: an AVR writes its flash only with SPM run from its boot section, where the board's boot
// loader is (Optiboot, Caterina), so the program's data goes in the EEPROM, which the program writes itself (the
// datasheets' "EEPROM Data Memory": the ATmega328P's 8.4 and 8.6.3, the ATmega32U4's 5.3, the ATtiny85's 5.5). As the
// live loader does (atmega328p_live.c): a byte at a time, erased and written in one go (EECR's EEPM 00, 3.4 ms), EEMPE
// then EEPE within four cycles with the interrupts off for those two instructions only; a byte that holds already what
// is written is not written again (less wear, less time), and each is read back. Erase writes 0xFF. The program waits
// for each byte (EEPE), with the interrupts on.
//
//   ChipSharp_Runtime_StorageSize        the EEPROM's bytes
//   ChipSharp_Runtime_StorageEraseSize   1
//   ChipSharp_Runtime_StorageWriteSize   1
//   ChipSharp_Runtime_StorageRead        a byte at a time (EERE)
//   ChipSharp_Runtime_StorageWrite       the bytes that differ, each read back (from RAM, or from flash for an address
//                                        with bit 15 set: the program's constants)
//   ChipSharp_Runtime_StorageErase       0xFF into the bytes that are not, each read back

#include "chipsharp_hardware.h"
#include "avr_storage_chip.h"

typedef unsigned char u8;
typedef unsigned int u16;

#define REG(address) (*(volatile u8 *)(u16)(address))

#define SREG 0x5f
#define EEDR (AVR_EECR + 1)
#define EEARL (AVR_EECR + 2)
#define EEARH (AVR_EECR + 3)
#define EECR_EERE 0x01u
#define EECR_EEPE 0x02u

// The I/O address of EECR, for SBI (data addresses 0x20-0x3F are I/O 0x00-0x1F)
#define EECR_IO (AVR_EECR - 0x20)

static void eeprom_address(u16 address)
{
    while (REG(AVR_EECR) & EECR_EEPE)
    {
    }

    REG(EEARL) = (u8)address;
    REG(EEARH) = (u8)(address >> 8);
}

static u8 eeprom_read(u16 address)
{
    eeprom_address(address);
    REG(AVR_EECR) |= EECR_EERE;
    return REG(EEDR);
}

// value into the EEPROM at address, unless it holds it already; true when it reads back so.
static int eeprom_write(u16 address, u8 value)
{
    if (eeprom_read(address) == value)
    {
        return 1;
    }

    eeprom_address(address);
    REG(AVR_EECR) = 0; // EEPM 00: erase and write in one go
    REG(EEDR) = value;
    u8 sreg = REG(SREG);
    __asm__ volatile("cli\n\tsbi %0, 2\n\tsbi %0, 1" : : "I"(EECR_IO) : "memory"); // EEMPE, then EEPE within four cycles
    REG(SREG) = sreg;
    return eeprom_read(address) == value;
}

// True when count bytes from offset are inside the EEPROM (ChipSharp.Library checked it already).
static int inside(chipsharp_i32 offset, chipsharp_i32 count)
{
    return offset >= 0 && count >= 0 && offset <= AVR_EEPROM_SIZE && count <= AVR_EEPROM_SIZE - offset;
}

chipsharp_i32 ChipSharp_Runtime_StorageSize(void)
{
    return AVR_EEPROM_SIZE;
}

chipsharp_i32 ChipSharp_Runtime_StorageEraseSize(void)
{
    return 1;
}

chipsharp_i32 ChipSharp_Runtime_StorageWriteSize(void)
{
    return 1;
}

chipsharp_i32 ChipSharp_Runtime_StorageRead(chipsharp_i32 offset, chipsharp_u8 *data, chipsharp_i32 count)
{
    if (!inside(offset, count))
    {
        return 0;
    }

    for (chipsharp_i32 i = 0; i < count; i++)
    {
        data[i] = eeprom_read((u16)(offset + i));
    }

    return 1;
}

chipsharp_i32 ChipSharp_Runtime_StorageWrite(chipsharp_i32 offset, const chipsharp_u8 *data, chipsharp_i32 count)
{
    if (!inside(offset, count))
    {
        return 0;
    }

    chipsharp_i32 written = 1;
    for (chipsharp_i32 i = 0; i < count; i++)
    {
        // the program's constants are in flash: an address with bit 15 set (as ConsolePort.Write reads them)
        u16 bits = (u16)(data + i);
        u8 value = (bits & 0x8000u) != 0 ? *(const __flash u8 *)(bits & 0x7fffu) : data[i];
        written &= eeprom_write((u16)(offset + i), value);
    }

    return written;
}

chipsharp_i32 ChipSharp_Runtime_StorageErase(chipsharp_i32 offset, chipsharp_i32 length)
{
    if (!inside(offset, length))
    {
        return 0;
    }

    chipsharp_i32 erased = 1;
    for (chipsharp_i32 i = 0; i < length; i++)
    {
        erased &= eeprom_write((u16)(offset + i), 0xffu);
    }

    return erased;
}
