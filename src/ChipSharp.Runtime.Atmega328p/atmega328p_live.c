// ChipSharp runtime for the ATmega328P: the live loader's hooks (chipsharp_live.h). Freestanding, like
// atmega328p_runtime.c.
//
// The store: the chip's 1 KB EEPROM, two slots of 512 bytes. Not the flash: an AVR writes its flash only with SPM run
// from the boot loader's section (datasheet 27, "Boot Loader Support - Read-While-Write Self-Programming": "the SPM
// instruction can only be executed from the Boot Loader section"), which on an Uno holds optiboot, and the optiboot
// Unos ship with (4.4) has no entry for the program to call (Optiboot 8's do_spm, at the boot section's start + 2, is
// one; flashing it is replacing the board's boot loader). The EEPROM the program writes itself (datasheet 8.4): a
// byte at a time, erase and write in one go (EEPM 00, 3.4 ms), EEMPE then EEPE within four cycles with interrupts off
// (8.6.3, its EEPROM_write); a byte that holds already what is written is not written again (less wear, less time).
// The EEPROM keeps the program when the power goes; the VM reads it from a copy in RAM (an AVR's EEPROM is not in its
// address space), CHIPSHARP_LIVE_AVR_RAM bytes, which is the largest program.
//
// The console's input: USART0's receive buffer (atmega328p_uart.c, chipsharp_console_receive), D0 at 115200 baud.

#include "chipsharp_live.h"

typedef unsigned char u8;
typedef unsigned int u16;

#define REG(address) (*(volatile u8 *)(u16)(address))

#define SREG 0x5f
#define EECR 0x3f
#define EEDR 0x40
#define EEARL 0x41
#define EEARH 0x42
#define EECR_EEPE 0x02u

#define SLOT 512u
#define UNIT 4u
#define HOLD 32u
#define CHUNK 64u

// The copy in RAM the VM reads the program from: the largest program the chip runs. A VM that needs more RAM for
// itself defines it smaller.
#ifndef CHIPSHARP_LIVE_AVR_RAM
#define CHIPSHARP_LIVE_AVR_RAM (SLOT - CHIPSHARP_LIVE_SLOT_HEADER)
#endif

void ChipSharp_Runtime_DelayMicroseconds(chipsharp_i32 microseconds);

// In atmega328p_uart.c: the next byte of USART0's input, or -1.
chipsharp_i32 chipsharp_console_receive(void);

const struct chipsharp_live_store chipsharp_live_store = {SLOT, HOLD, UNIT, CHUNK, CHIPSHARP_LIVE_KIND_EEPROM};

chipsharp_u8 chipsharp_live_hold[HOLD];
chipsharp_u8 chipsharp_live_unit[UNIT];
chipsharp_u8 chipsharp_live_frame[CHUNK + 4];

static chipsharp_u8 program[CHIPSHARP_LIVE_AVR_RAM];

static u8 eeprom_read(u16 address)
{
    while (REG(EECR) & EECR_EEPE)
    {
    }

    REG(EEARL) = (u8)address;
    REG(EEARH) = (u8)(address >> 8);
    __asm__ volatile("sbi 0x1f, 0" ::: "memory"); // EERE
    return REG(EEDR);
}

static void eeprom_write(u16 address, u8 value)
{
    if (eeprom_read(address) == value)
    {
        return;
    }

    REG(EEDR) = value;
    u8 sreg = REG(SREG);
    __asm__ volatile("cli\n\tsbi 0x1f, 2\n\tsbi 0x1f, 1" ::: "memory"); // EEMPE, then EEPE within four cycles
    REG(SREG) = sreg;
    while (REG(EECR) & EECR_EEPE)
    {
    }
}

static u16 slot_address(chipsharp_u8 slot)
{
    return (u16)slot * SLOT;
}

chipsharp_u8 chipsharp_live_store_clear(chipsharp_u8 slot)
{
    // the image's length 0: no start-up takes the slot
    for (u8 i = 4; i < 8; i++)
    {
        eeprom_write(slot_address(slot) + i, 0);
    }

    return 0;
}

chipsharp_u8 chipsharp_live_store_program(chipsharp_u8 slot, chipsharp_u32 offset, const chipsharp_u8 *bytes)
{
    u16 address = slot_address(slot) + (u16)offset;
    for (u8 i = 0; i < UNIT; i++)
    {
        eeprom_write(address + i, bytes[i]);
        if (eeprom_read(address + i) != bytes[i])
        {
            return 1;
        }
    }

    return 0;
}

void chipsharp_live_store_read(chipsharp_u8 slot, chipsharp_u32 offset, chipsharp_u8 *bytes, chipsharp_u16 count)
{
    u16 address = slot_address(slot) + (u16)offset;
    while (count-- != 0)
    {
        *bytes++ = eeprom_read(address++);
    }
}

const chipsharp_u8 *chipsharp_live_store_map(chipsharp_u8 slot, chipsharp_u32 length)
{
    chipsharp_live_store_read(slot, CHIPSHARP_LIVE_SLOT_HEADER, program, (chipsharp_u16)length);
    return program;
}

chipsharp_u32 chipsharp_live_capacity(void)
{
    return CHIPSHARP_LIVE_AVR_RAM;
}

chipsharp_i32 chipsharp_live_receive(void)
{
    return chipsharp_console_receive();
}

void chipsharp_live_tick(void)
{
    ChipSharp_Runtime_DelayMicroseconds(100);
}
