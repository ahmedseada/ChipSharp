// ChipSharp runtime for the Espressif ESP32-S3: the heap in the board's octal PSRAM (the ESP32-S3-WROOM-1 N16R8's 8 MB,
// an ESP32-S3R8 in the module), for a board whose "link.heap" is a memory region at 0x3c000000, the start of the window
// the data cache maps external memory to (ESP-IDF's soc/esp32s3 ext_mem_defs.h: 0x3c000000-0x3dffffff, 32 MB in 512
// pages of 64 KB). Esp32s3Runtime adds this file to such a board's programs that use the heap; no other board's program
// has it, and a program that makes no object never brings the PSRAM up.
//
//   chipsharp_heap_memory   brings the PSRAM up (below), then gives the linker script's heap region
//                           (__chipsharp_heap_start to _end, in the window). It takes the place of the Xtensa runtime's,
//                           which gives the region alone: xtensa_heap.c leaves its own out of a build that has
//                           xtensa_heap_memory.h, which Esp32s3Runtime adds with this file. chipsharp_heap_initialize calls
//                           it first thing in a program that makes objects, after chipsharp_chip_init has started the
//                           console. The garbage collector's mark stack and bitmaps and all the objects are then in the
//                           PSRAM; the static fields and the stack stay in SRAM1.
//   chipsharp_heap_optional in its place, for a board whose modules may have no PSRAM (the DevKitC-1, its "link.heap"
//                           the SRAM's regions, then the PSRAM's): the same bring-up, and the PSRAM joins the heap only
//                           when it answers (at the end of this file).
//
// Sources: ESP-IDF (release v6.1), whose steps are taken here again in this runtime's words: the octal PSRAM driver
// (esp_psram/esp32s3/esp_psram_impl_octal.c: esp_psram_impl_enable, s_init_psram_pins, s_set_psram_cs_timing,
// s_init_psram_mode_reg, s_check_psram_connected, s_get_psram_mode_reg, s_config_psram_spi_phases), the MSPI's pins
// and clocks (spi_flash/flash_ops.c esp_mspi_pin_init; esp_hal_mspi/esp32s3 mspi_ll.h; esp_hw_support/mspi
// mspi_timing_tuning.c and port/esp32s3 mspi_timing_config.c, mspi_timing_tuning_configs.h; clk_utils.c), the cache and
// its MMU (esp_system/port/cpu_start.c ext_mem_init; hal/esp32s3 cache_ll.h, mmu_ll.h; esp_rom/patches
// esp_rom_cache_esp32s2_esp32s3.c) and the ROM's functions (esp_rom/esp32s3/ld/esp32s3.rom.ld, their arguments in
// esp_rom/esp32s3/include/esp32s3/rom opi_flash.h and cache.h); the registers are Espressif's SVD's
// (esp32s3_registers.h). The PSRAM's commands (AP Memory's APS6408L, the ESP32-S3R8's): 16 bits, the same byte twice,
// then a 32-bit address, all on eight lines, both clock edges: 0x4040 reads mode registers, 0xC0C0 writes them, 0x0000
// reads memory, 0x8080 writes it. MR0 has the drive strength (bits 1-0), the read latency code (4-2) and the latency
// type (5, 1 fixed); MR1 the vendor (bits 4-0: 0x0D AP Memory, 0x1A UniIC); MR2 the density (bits 2-0: 1 4 MB, 3 8 MB,
// 5 16 MB, 7 32 MB) and the good-die bit (7).
//
// The clock. The MSPI's clock (SPI0's and SPI1's: the flash's and the PSRAM's) comes from the CPU's: the 40 MHz crystal,
// where this runtime keeps the CPU (ESP-IDF's clk_utils.c: "the clock source of MSPI is same as the CPU"; its MSPI then
// goes to its low speed, the crystal over 4). An octal PSRAM in DDR takes a divider of 2 or more (mspi_timing_tuning_
// configs.h: DTR takes the core clock over 2), so the PSRAM runs at 20 MHz, 40 MB/s: below ESP-IDF's 40 MHz, which
// needs no timing tuning either (tuning is for DDR above 40 MHz). 40 MHz and 80 MHz need the CPU on the PLL, which this
// runtime does not do yet (Esp32s3Runtime.CheckClock), and 80 MHz ESP-IDF's tuning on top.
//
// The bring-up, with the interrupts masked (a few hundred microseconds), from SRAM1 like the rest of the program:
//   1. The data cache suspended (the ROM's Cache_Suspend_DCache, then a wait for it to be idle: ESP-IDF's patch of the
//      ROM's), so that nothing reaches the PSRAM through SPI0 while its clocks and modes change.
//   2. The pins (ESP-IDF's esp_mspi_pin_init and s_init_psram_pins): the ROM's esp_rom_opiflash_pin_config, which puts
//      the PSRAM's four other data lines and its DQS on their MSPI functions (GPIO 33-37 by default, else where the eFuses
//      say); drive strength 3 on the MSPI's pads (GPIO 27, 28, 31-37) and on its clock for both memories (SPI0's DATE
//      register); CS1 on GPIO26's IO MUX function 0, SPICS1, drive 3.
//   3. SPI0's PSRAM timing, which SPI1 shares (SPI_SMEM_AC): CS setup 3 and hold 3 clocks, CS high 2 between accesses.
//      ECC off (APB_CTRL's SRAM_ACE0_ATTR bit 8, as it resets).
//   4. The clocks: SPI0's PSRAM clock the crystal over 2 (SRAM_CLK: N 1, H 0, L 1), the core clock's selector 0 (it
//      selects among the PLL's clocks, unused while the CPU is on the crystal); SPI1's clock, which its commands to the
//      PSRAM use, the crystal over 4 (ESP-IDF's low speed, at which it writes the mode registers).
//   5. SPI1 in variable-dummy mode (DDR's FMEM_VAR_DUMMY), no data swap in DDR (the ROM's esp_rom_spi_set_dtr_swap_mode);
//      then, through the ROM's esp_rom_opiflash_exec_cmd in OPI DTR mode on CS1: MR0 read and written back with fixed
//      latency, latency code 2 (10 clocks) and full drive; a word written to the PSRAM's address 0 and read back (a
//      PSRAM that does not keep it: the program stops, saying what it read); MR0-MR1 and MR2-MR3 read: the vendor, the
//      size (one the runtime does not know, or smaller than the heap: the program stops, saying so). SPI1's registers
//      that this changed are put back as they were (CTRL, CLOCK, USER, USER1, USER2, MISC, CACHE_FCTRL, DDR), so the
//      ROM's flash functions find SPI1 as the ROM left it.
//   6. SPI0's commands for the cache (s_config_psram_spi_phases): read 0x0000 and write 0x8080, 16 bits; a 32-bit
//      address (CACHE_USR_SCMD_4BYTE); 18 and 8 dummy half-clocks before the data (2 x (10 - 1) and 2 x (5 - 1)),
//      variable dummy; DDR on, no swap; command, address, data in and out on eight lines, the dummy driven (SDUMMY_OUT);
//      SRAM_OCT.
//   7. The data cache: 32 KB, 8 ways, 32-byte lines (ESP-IDF's defaults: the ROM's rom_config_data_cache_mode, as
//      ext_mem_init does), in the upper half of SRAM2, which the program does not use. The MMU's entries 0 to n-1 of the
//      shared table (0x600c5000, 4 bytes each), one per 64 KB page of the heap: page n of the PSRAM, bit 15 set (the
//      PSRAM's), bit 14 clear (valid); entries n to 127 (the rest of the first 8 MB) invalid. Core 0's data bus to the
//      cache on (EXTMEM_DCACHE_CTRL1's two SHUT bits clear; core 1 stays in reset), the cache resumed and every line of
//      it invalidated (the ROM's Cache_Invalidate_DCache_All: behind ESP-IDF's bootloader it may still hold the flash's
//      bytes at these addresses).
//   8. A check through the cache: sixteen words 4 KB apart, which fall in one set of the cache's eight ways, so the last
//      eight push the first eight out to the PSRAM, and each read back comes from it. A difference: the program stops,
//      saying where.
//
// Not done: 40 and 80 MHz (the CPU stays on the crystal); ECC; the PSRAM's half-sleep. Nothing in this runtime gives
// the PSRAM to DMA: the SPI buses, the UARTs and I2C move their bytes with the CPU. Whatever uses SPI1 for the flash later
// (the flash storage) must first suspend the data cache (Cache_Suspend_DCache keeps its lines, dirty ones too), with the
// interrupts masked, and give the ROM's flash functions buffers in SRAM, not heap objects: SPI0 and SPI1 share the
// MSPI's lines, and no object can be read while the cache is suspended.

#include "esp32s3_chip.h"

extern char __chipsharp_heap_start[];
extern char __chipsharp_heap_end[];

// espressif_failures.c: a fatal error's whole line on the console, then the failure stop
__attribute__((noreturn)) void chipsharp_fatal(const char *message);

// The window and its MMU: 64 KB pages, the table shared by the instruction and data buses (512 entries, the window's 32
// MB), bit 15 an entry of the PSRAM's, bit 14 one that maps nothing (ESP-IDF's ext_mem_defs.h, mmu_ll.h)
#define WINDOW 0x3c000000u
#define PAGE 0x10000u
#define MMU_ENTRY(n) (*(volatile uint32_t *)(0x600c5000u + 4u * (unsigned int)(n)))
#define MMU_PSRAM 0x8000u
#define MMU_INVALID 0x4000u
#define FIRST_8MB_PAGES 128u

// The ROM's functions (esp32s3.rom.ld), as ESP-IDF declares them. The data cache: rom_Cache_Suspend_DCache (ESP-IDF
// patches it to wait for the cache to be idle after it, below), Cache_Resume_DCache, rom_config_data_cache_mode (size,
// ways, line size), Cache_Invalidate_DCache_All. The MSPI: esp_rom_opiflash_pin_config, esp_rom_spi_set_dtr_swap_mode
// (spi, swap on write, swap on read), esp_rom_opiflash_exec_cmd (spi, mode, command and its bits, address and its bits,
// dummy bits, out data and its bits, in data and its bits, CS mask, a write or erase of the flash)
typedef uint32_t (*rom_suspend_dcache)(void);
typedef void (*rom_resume_dcache)(uint32_t autoload);
typedef void (*rom_config_dcache)(uint32_t size, uint8_t ways, uint8_t line_size);
typedef void (*rom_invalidate_dcache)(void);
typedef void (*rom_pin_config)(void);
typedef void (*rom_dtr_swap)(int spi, _Bool write_swap, _Bool read_swap);
typedef void (*rom_exec_cmd)(int spi, int mode, uint32_t command, int command_bits, uint32_t address, int address_bits,
    int dummy_bits, uint8_t *out, int out_bits, uint8_t *in, int in_bits, uint32_t cs_mask, _Bool write_or_erase);
#define ROM_SUSPEND_DCACHE ((rom_suspend_dcache)0x400018b4u)
#define ROM_RESUME_DCACHE ((rom_resume_dcache)0x400018c0u)
#define ROM_CONFIG_DCACHE ((rom_config_dcache)0x40001a28u)
#define ROM_INVALIDATE_DCACHE ((rom_invalidate_dcache)0x400016e0u)
#define ROM_OPI_PIN_CONFIG ((rom_pin_config)0x40000894u)
#define ROM_DTR_SWAP ((rom_dtr_swap)0x4000093cu)
#define ROM_EXEC_CMD ((rom_exec_cmd)0x400008b8u)

// esp_rom_spiflash_read_mode_t's ESP_ROM_SPIFLASH_OPI_DTR_MODE (esp_rom_spiflash.h), SPI1, CS1 (ESP-IDF's BIT(1))
#define OPI_DTR 7
#define SPI1_NUMBER 1
#define CS1 2u

// The data cache's mode (ESP-IDF's Kconfig defaults: CONFIG_ESP32S3_DATA_CACHE_32KB, _8WAYS, _LINE_32B)
#define DCACHE_SIZE 0x8000u
#define DCACHE_WAYS 8u
#define DCACHE_LINE 32u

// The PSRAM's commands, their dummy half-clocks, and the word the check writes (esp_psram_impl_octal.c's)
#define READ_REGISTER 0x4040u
#define WRITE_REGISTER 0xc0c0u
#define READ_MEMORY 0x0000u
#define WRITE_MEMORY 0x8080u
#define READ_REGISTER_DUMMY 8
#define READ_DUMMY 18
#define WRITE_DUMMY 8
#define CHECK_WORD 0x5a6b7c8du

// MR0: fixed latency (bit 5), latency code 2 (bits 4-2), drive strength 0 (bits 1-0, full)
#define MR0_SETTINGS_MASK 0x3fu
#define MR0_SETTINGS 0x28u

// GPIO26, SPICS1 (IO MUX function 0), and the MSPI's pads whose drive strength ESP-IDF sets (mspi_timing_ll_set_all_pin_drive)
#define CS1_PIN 26
#define CS1_FUNCTION 0u
#define DRIVE 3u
#define PAD(pin) (*(volatile uint32_t *)(IO_MUX_GPIO0_ADDRESS + 4u * (unsigned int)(pin)))
static const unsigned char mspi_pads[] = {27, 28, 31, 32, 33, 34, 35, 36, 37};

// SPI_SMEM_AC's CS times (ESP-IDF's OCT_PSRAM_CS_SETUP_TIME, _HOLD_TIME, _HOLD_DELAY) and APB_CTRL_SRAM_ACE0_ATTR's ECC bit
#define CS_SETUP 3u
#define CS_HOLD 3u
#define CS_HOLD_DELAY 2u
#define ECC_ENABLE 0x100u

// What stopped the bring-up, and the number the message says
enum
{
    PSRAM_READY,
    PSRAM_NO_ANSWER,
    PSRAM_UNKNOWN_SIZE,
    PSRAM_TOO_SMALL,
    PSRAM_NOT_KEPT,
};

// A divider of the MSPI's core clock for SPI_MEM_CLOCK and SPI_MEM_SRAM_CLK (their N, H and L fields at the same bits:
// mspi_ll.h's mspi_timing_ll_set_flash_clock and _psram_clock)
static uint32_t divider(uint32_t by)
{
    return ((by - 1u) << 16) | ((by / 2u - 1u) << 8) | (by - 1u);
}

// One command to the PSRAM through SPI1 on CS1, eight lines, both edges (ESP-IDF's calls of esp_rom_opiflash_exec_cmd)
static void psram_command(uint32_t command, uint32_t address, int dummy, uint8_t *out, int out_bits, uint8_t *in,
    int in_bits)
{
    ROM_EXEC_CMD(SPI1_NUMBER, OPI_DTR, command, 16, address, 32, dummy, out, out_bits, in, in_bits, CS1, 0);
}

// The PSRAM's size in bytes from MR2's density, or 0 for one this runtime does not know (esp_psram_impl_enable's table)
static uint32_t psram_size(uint32_t mr2)
{
    switch (mr2 & 7u)
    {
    case 1u:
        return 4u << 20;
    case 3u:
        return 8u << 20;
    case 5u:
        return 16u << 20;
    case 7u:
        return 32u << 20;
    default:
        return 0;
    }
}

// Steps 4 and 5 (above), SPI1 put back as it was whatever they found: PSRAM_READY, or what stopped them, with the number
// its message says in *detail.
static unsigned int talk(uint32_t heap_bytes, uint32_t *detail)
{
    // SPI1's registers that the ROM's commands change, as the ROM left them
    const uint32_t ctrl = SPI1_CTRL, clock = SPI1_CLOCK, user = SPI1_USER, user1 = SPI1_USER1, user2 = SPI1_USER2;
    const uint32_t misc = SPI1_MISC, cache_fctrl = SPI1_CACHE_FCTRL, ddr = SPI1_DDR;

    // 4. the clocks
    SPI0_CORE_CLK_SEL = SPI0_CORE_CLK_SEL_CORE_CLK_SEL(0);
    SPI0_SRAM_CLK = divider(2);
    SPI1_CLOCK = divider(4);

    // 5. SPI1 in variable-dummy mode, no swap; MR0 as ESP-IDF sets it
    SPI1_DDR |= SPI1_DDR_SPI_FMEM_VAR_DUMMY_MASK;
    ROM_DTR_SWAP(SPI1_NUMBER, 0, 0);
    uint8_t registers[2] = {0, 0};
    psram_command(READ_REGISTER, 0, READ_REGISTER_DUMMY, 0, 0, registers, 16);
    registers[0] = (uint8_t)((registers[0] & ~MR0_SETTINGS_MASK) | MR0_SETTINGS);
    psram_command(WRITE_REGISTER, 0, 0, registers, 16, 0, 0);

    // a word to the PSRAM's address 0 and back
    uint32_t word = CHECK_WORD;
    psram_command(WRITE_MEMORY, 0, WRITE_DUMMY, (uint8_t *)&word, 32, 0, 0);
    word = 0;
    psram_command(READ_MEMORY, 0, READ_DUMMY, 0, 0, (uint8_t *)&word, 32);

    unsigned int outcome = PSRAM_READY;
    if (word != CHECK_WORD)
    {
        *detail = word;
        outcome = PSRAM_NO_ANSWER;
    }
    else
    {
        // MR2 (and MR3): the size
        psram_command(READ_REGISTER, 2, READ_REGISTER_DUMMY, 0, 0, registers, 16);
        uint32_t size = psram_size(registers[0]);
        if (size == 0)
        {
            *detail = registers[0];
            outcome = PSRAM_UNKNOWN_SIZE;
        }
        else if (size < heap_bytes)
        {
            *detail = size;
            outcome = PSRAM_TOO_SMALL;
        }
    }

    SPI1_CTRL = ctrl;
    SPI1_CLOCK = clock;
    SPI1_USER = user;
    SPI1_USER1 = user1;
    SPI1_USER2 = user2;
    SPI1_MISC = misc;
    SPI1_CACHE_FCTRL = cache_fctrl;
    SPI1_DDR = ddr;
    return outcome;
}

// Steps 1-8 (above), for a heap of heap_bytes from the window's start. Returns PSRAM_READY, or what stopped it, with the
// number its message says in *detail; the data cache resumed either way.
static unsigned int bring_up(uint32_t heap_bytes, uint32_t *detail)
{
    // 1. the data cache suspended, once idle
    ROM_SUSPEND_DCACHE();
    while ((EXTMEM_CACHE_STATE & EXTMEM_CACHE_STATE_DCACHE_STATE_MASK) != EXTMEM_CACHE_STATE_DCACHE_STATE(1))
    {
    }

    // 2. the pins
    ROM_OPI_PIN_CONFIG();
    SPI0_DATE = (SPI0_DATE & ~(SPI0_DATE_SPI_SMEM_SPICLK_FUN_DRV_MASK | SPI0_DATE_SPI_FMEM_SPICLK_FUN_DRV_MASK))
        | SPI0_DATE_SPI_SPICLK_PAD_DRV_CTL_EN_MASK | SPI0_DATE_SPI_SMEM_SPICLK_FUN_DRV(DRIVE)
        | SPI0_DATE_SPI_FMEM_SPICLK_FUN_DRV(DRIVE);
    for (unsigned int i = 0; i < sizeof mspi_pads; i++)
    {
        PAD(mspi_pads[i]) = (PAD(mspi_pads[i]) & ~IO_MUX_GPIO0_FUN_DRV_MASK) | IO_MUX_GPIO0_FUN_DRV(DRIVE);
    }

    PAD(CS1_PIN) = (PAD(CS1_PIN) & ~(IO_MUX_GPIO0_MCU_SEL_MASK | IO_MUX_GPIO0_FUN_DRV_MASK))
        | IO_MUX_GPIO0_MCU_SEL(CS1_FUNCTION) | IO_MUX_GPIO0_FUN_DRV(DRIVE);

    // 3. CS timing, ECC off
    SPI0_SPI_SMEM_AC = (SPI0_SPI_SMEM_AC & ~(SPI0_SPI_SMEM_AC_SPI_SMEM_CS_SETUP_TIME_MASK
        | SPI0_SPI_SMEM_AC_SPI_SMEM_CS_HOLD_TIME_MASK | SPI0_SPI_SMEM_AC_SPI_SMEM_CS_HOLD_DELAY_MASK))
        | SPI0_SPI_SMEM_AC_SPI_SMEM_CS_SETUP_MASK | SPI0_SPI_SMEM_AC_SPI_SMEM_CS_HOLD_MASK
        | SPI0_SPI_SMEM_AC_SPI_SMEM_CS_SETUP_TIME(CS_SETUP) | SPI0_SPI_SMEM_AC_SPI_SMEM_CS_HOLD_TIME(CS_HOLD)
        | SPI0_SPI_SMEM_AC_SPI_SMEM_CS_HOLD_DELAY(CS_HOLD_DELAY);
    APB_CTRL_SRAM_ACE0_ATTR &= ~ECC_ENABLE;

    // 4 and 5. the clocks, and the PSRAM through SPI1
    unsigned int outcome = talk(heap_bytes, detail);
    if (outcome != PSRAM_READY)
    {
        ROM_RESUME_DCACHE(0);
        return outcome;
    }

    // 6. SPI0's commands for the cache
    SPI0_SRAM_DRD_CMD = SPI0_SRAM_DRD_CMD_CACHE_SRAM_USR_RD_CMD_BITLEN(15u)
        | SPI0_SRAM_DRD_CMD_CACHE_SRAM_USR_RD_CMD_VALUE(READ_MEMORY);
    SPI0_SRAM_DWR_CMD = SPI0_SRAM_DWR_CMD_CACHE_SRAM_USR_WR_CMD_BITLEN(15u)
        | SPI0_SRAM_DWR_CMD_CACHE_SRAM_USR_WR_CMD_VALUE(WRITE_MEMORY);
    SPI0_CACHE_SCTRL = (SPI0_CACHE_SCTRL & ~(SPI0_CACHE_SCTRL_SRAM_ADDR_BITLEN_MASK
        | SPI0_CACHE_SCTRL_SRAM_RDUMMY_CYCLELEN_MASK | SPI0_CACHE_SCTRL_SRAM_WDUMMY_CYCLELEN_MASK))
        | SPI0_CACHE_SCTRL_CACHE_SRAM_USR_WCMD_MASK | SPI0_CACHE_SCTRL_CACHE_SRAM_USR_RCMD_MASK
        | SPI0_CACHE_SCTRL_SRAM_ADDR_BITLEN(31u) | SPI0_CACHE_SCTRL_CACHE_USR_SCMD_4BYTE_MASK
        | SPI0_CACHE_SCTRL_USR_RD_SRAM_DUMMY_MASK | SPI0_CACHE_SCTRL_USR_WR_SRAM_DUMMY_MASK
        | SPI0_CACHE_SCTRL_SRAM_RDUMMY_CYCLELEN(READ_DUMMY - 1) | SPI0_CACHE_SCTRL_SRAM_WDUMMY_CYCLELEN(WRITE_DUMMY - 1)
        | SPI0_CACHE_SCTRL_SRAM_OCT_MASK;
    SPI0_SPI_SMEM_DDR = (SPI0_SPI_SMEM_DDR & ~(SPI0_SPI_SMEM_DDR_WDAT_SWP_MASK | SPI0_SPI_SMEM_DDR_RDAT_SWP_MASK))
        | SPI0_SPI_SMEM_DDR_SPI_SMEM_VAR_DUMMY_MASK | SPI0_SPI_SMEM_DDR_EN_MASK;
    SPI0_SRAM_CMD |= SPI0_SRAM_CMD_SDUMMY_OUT_MASK | SPI0_SRAM_CMD_SCMD_OCT_MASK | SPI0_SRAM_CMD_SADDR_OCT_MASK
        | SPI0_SRAM_CMD_SDOUT_OCT_MASK | SPI0_SRAM_CMD_SDIN_OCT_MASK;

    // 7. the data cache's mode, the MMU's entries, core 0's bus, the cache resumed and emptied
    ROM_CONFIG_DCACHE(DCACHE_SIZE, DCACHE_WAYS, DCACHE_LINE);
    uint32_t pages = (heap_bytes + PAGE - 1u) / PAGE;
    for (uint32_t page = 0; page < pages || page < FIRST_8MB_PAGES; page++)
    {
        MMU_ENTRY(page) = page < pages ? (page | MMU_PSRAM) : MMU_INVALID;
    }

    EXTMEM_DCACHE_CTRL1 &= ~(EXTMEM_DCACHE_CTRL1_DCACHE_SHUT_CORE0_BUS_MASK | EXTMEM_DCACHE_CTRL1_DCACHE_SHUT_CORE1_BUS_MASK);
    ROM_RESUME_DCACHE(0);
    ROM_INVALIDATE_DCACHE();

    // 8. sixteen words 4 KB apart (one set of the cache's), through the PSRAM and back
    volatile uint32_t *window = (volatile uint32_t *)WINDOW;
    for (uint32_t i = 0; i < 16u; i++)
    {
        window[i * 1024u] = CHECK_WORD ^ (i * 0x01010101u);
    }

    for (uint32_t i = 0; i < 16u; i++)
    {
        if (window[i * 1024u] != (CHECK_WORD ^ (i * 0x01010101u)))
        {
            *detail = WINDOW + i * 0x1000u;
            return PSRAM_NOT_KEPT;
        }
    }

    return PSRAM_READY;
}

#if __has_include("chipsharp_heap_optional.h")
// A board whose modules may have no PSRAM (the ESP32-S3-DevKitC-1: N8 none, N8R2 a quad one, N8R8, N16R8 and N32R8 an
// octal one): its "link.heap" lists the PSRAM after the SRAM, Esp32s3Runtime adds chipsharp_heap_optional.h, and the heap
// (chipsharp_heap.c) calls this for that region, start to end, in the window. The same bring-up (above), and what it
// found decides, without an error: a PSRAM that answers joins the heap, as much of it as the region takes (a smaller one,
// MR2's size less than the region: the bring-up again for that size); none, one of a size the runtime does not know, or
// one that does not keep what is written, and the heap is the SRAM alone. A quad PSRAM (the N8R2's) does not answer the
// octal commands: it is not used. What the bring-up set that a program could see is put back (SPI1, which the ROM's flash
// functions use; the data cache, resumed); the pins it gave the MSPI (GPIO 26 and 33-37) are never a program's on these
// boards. chipsharp_psram_joined says which, for the flash storage (espressif_storage.c), which then stops the cache
// around the ROM's calls only when the PSRAM is in the heap.
#include "chipsharp_heap_optional.h"

volatile unsigned char chipsharp_psram_joined;

// the PSRAM's place in "link.heap", for the heap (chipsharp_heap.c)
const unsigned char chipsharp_heap_optional_region = CHIPSHARP_HEAP_OPTIONAL;

char *chipsharp_heap_optional(char *start, char *end)
{
    uint32_t bytes = (uint32_t)(end - start);
    uint32_t detail = 0;
    unsigned int ps = esp_interrupts_off();
    unsigned int outcome = bring_up(bytes, &detail);
    if (outcome == PSRAM_TOO_SMALL)
    {
        bytes = detail;
        outcome = bring_up(bytes, &detail);
    }

    esp_interrupts_back(ps);
    chipsharp_psram_joined = outcome == PSRAM_READY;
    return outcome == PSRAM_READY ? start + bytes : start;
}
#else
// Stops the program with a fatal error: before, number (in hex with digits digits, else in decimal), after, on one line
// (chipsharp_fatal: the console, then the failure stop)
__attribute__((noreturn)) static void fail(const char *before, uint32_t number, unsigned int digits, const char *after)
{
    char line[320];
    unsigned int count = 0;
    while (*before != 0 && count < 200u)
    {
        line[count++] = *before++;
    }

    if (digits != 0)
    {
        line[count++] = '0';
        line[count++] = 'x';
        for (unsigned int shift = 4u * digits; shift != 0; shift -= 4u)
        {
            line[count++] = "0123456789abcdef"[(number >> (shift - 4u)) & 15u];
        }
    }
    else
    {
        char decimal[10];
        unsigned int length = 0;
        do
        {
            decimal[length++] = (char)('0' + number % 10u);
            number /= 10u;
        } while (number != 0);

        while (length != 0)
        {
            line[count++] = decimal[--length];
        }
    }

    while (*after != 0 && count < sizeof line - 1u)
    {
        line[count++] = *after++;
    }

    line[count] = 0;
    chipsharp_fatal(line);
}

void chipsharp_heap_memory(char **start, char **end)
{
    uint32_t heap_bytes = (uint32_t)(__chipsharp_heap_end - (char *)WINDOW);
    uint32_t detail = 0;
    unsigned int ps = esp_interrupts_off();
    unsigned int outcome = bring_up(heap_bytes, &detail);
    esp_interrupts_back(ps);
    switch (outcome)
    {
    case PSRAM_NO_ANSWER:
        fail("Fatal error. The heap is in the board's PSRAM, but the PSRAM did not answer: a word written to it read back ",
            detail, 8, ". Is there an octal PSRAM on CS1 (GPIO26), as in an ESP32-S3R8 or a module whose name ends in R8?");
    case PSRAM_UNKNOWN_SIZE:
        fail("Fatal error. The heap is in the board's PSRAM, but its size is not one the runtime knows (its MR2 register "
            "reads ", detail, 2, ").");
    case PSRAM_TOO_SMALL:
        fail("Fatal error. The board's heap needs more PSRAM than there is: the PSRAM has ", detail >> 20, 0, " MB.");
    case PSRAM_NOT_KEPT:
        fail("Fatal error. The board's PSRAM answered, but did not keep what was written at ", detail, 8,
            ": the heap cannot be there.");
    default:
        break;
    }

    *start = __chipsharp_heap_start;
    *end = __chipsharp_heap_end;
}
#endif
