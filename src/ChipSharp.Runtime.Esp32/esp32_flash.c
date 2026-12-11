// ChipSharp runtime for the Espressif ESP32: a program too big for the SRAM, whose own code runs from the flash and
// whose constants are read from there, through the PRO CPU's cache (src/ChipSharp.Abstractions/CodeInFlashRuntime.cs).
// Esp32Runtime adds this file, and chipsharp_code_in_flash.h, to such a program's build only; every other program is
// built without them, its code and constants in IRAM and DRAM as the ROM loads them.
//
//   esp32_flash_start    (chipsharp_chip_init, first, the CPU on the crystal) the flash mapped and the cache on before
//                        anything of the program runs
//   esp32_flash_timing   SPI0's dummy cycles for the clock it runs at now (esp32_psram.c calls it again once the PSRAM's
//                        bring-up has put SPI0 at 40 MHz)
//
// The program's code is in IROM, from 0x400D0020 (the instruction bus' cache window, the IRAM0 entries of the MMU:
// 64 + the address' 64 KB page in 0x40000000-0x403FFFFF), and its constants in DROM, from 0x3F400020 (the data bus', the
// MMU's first 64 entries), where the linker script put them (targets/chip/esp32.json "link.flash"); the runtime, every
// interrupt's entry and handler among it, stays in IRAM, its variables and constants in DRAM. What runs while the cache
// is off (here, Storage's flash calls, the PSRAM's bring-up) is the runtime's alone.
//
// Who maps the flash. The ROM loads only the image's RAM segments (Name.rom.bin at 0x1000, its header counting those
// alone: espressif_flash_image.h): then this file maps the code and the constants, as ESP-IDF's second-stage bootloader
// maps an app's (bootloader_utility.c, set_cache_and_start_app, release v6.1; hal/esp32 mmu_ll.h and cache_ll.h): the
// cache off once idle (DPORT_PRO_DCACHE_DBUG0's PRO_CACHE_STATE 1, then PRO_CACHE_CTRL's PRO_CACHE_ENABLE cleared, as
// spi_flash_disable_cache does), every one of the PRO CPU's 384 flash entries invalid (bit 8: mmu_ll_unmap_all), the
// pages of each segment from the 64 KB page of its address on (an entry holds the flash's page number), the IRAM0 and
// DROM0 buses unmasked (PRO_CACHE_CTRL1's MASK_IRAM0 and MASK_DROM0 cleared: cache_ll_l1_enable_bus), the cache flushed
// (FLUSH_ENA set, FLUSH_DONE awaited) and on. Behind ESP-IDF's bootloader (Name.bin at 0x10000: Wokwi, a board with its
// factory bootloader) the app's flash segments are segments its header counts, and the bootloader has mapped them so
// before it jumped here: the mapping stays as it is.
//
// SPI0's reads, the cache's (ESP-IDF's bootloader_flash_config_esp32.c, which every ESP-IDF app's start runs through):
// the flash's data and CS pins through the GPIO matrix, its clock on GPIO6's IO MUX function, drive strength 2
// (bootloader_flash_gpio_config, for the D0WD packages whose flash is on the chip's own pins, eFuse SPI_PAD_CONFIG 0; the
// D2WD and PICO packages keep their pins, their clock on the IO MUX); CS held one clock before and after a command
// (bootloader_flash_cs_timing_config: CS_HOLD and CS_SETUP, HOLD_TIME 1, SETUP_TIME 0, on SPI0 and SPI1); and the dummy
// cycles of the read mode the ROM set from the header (bootloader_flash_dummy_config: dio, SPI0_R_DIO_DUMMY_CYCLELEN 1
// and a 28-bit address phase; qio 3; qout and dout 7) plus those the data's delay through the matrix takes at SPI0's
// clock (ESP_ROM_SPIFLASH_DUMMY_LEN_PLUS_*: 0 up to 26 MHz, 1 at 40, 2 at 80). The bootloader adds them for the header's
// speed with the APB at 80 MHz; this runtime runs the APB at the crystal's 40 MHz (Esp32Runtime.CheckClock), which halves
// SPI0's clock (its divider counts the APB's cycles: SPI_CLOCK), so the plus is taken for the clock SPI0 has, the APB
// over its divider (CLK_EQU_SYSCLK, or CLKDIV_PRE and CLKCNT_N): 20 MHz for the ESP32's "40m" header. Not tried on a
// board: the sequence is ESP-IDF's; Espressif's QEMU, which runs the ROM, maps the flash as the MMU says but does not
// model SPI0's timing.

#include "esp32_chip.h"
#include "esp32_bus.h"
#include "espressif_flash_image.h"

// The end of the image in the flash, which Storage's area starts after (espressif_storage.c): set here when the ROM
// loaded the program (the ROM-direct image's flash segments come after its RAM's checksum), 0 when ESP-IDF's bootloader
// did (Storage then finds the app's end from its header, which counts every segment).
unsigned int chipsharp_flash_image_end;

__attribute__((noreturn)) void chipsharp_halt_failure(void);

// The PRO CPU's MMU (TRM v5, Table 4.3-18: PID 0 and 1's flash entries from 0x3ff10000), 384 entries, bit 8 an invalid one
#define MMU_ENTRY(n) (*(volatile uint32_t *)(0x3ff10000u + 4u * (unsigned int)(n)))
#define MMU_ENTRIES 384u
#define MMU_INVALID 0x100u
#define PAGE 0x10000u
#define DROM0 0x3f400000u   // SOC_DROM0_CACHE_ADDRESS_LOW: entries 0-63
#define IRAM0 0x40000000u   // SOC_IRAM0_CACHE_ADDRESS_LOW: entries 64-127
#define IRAM0_ENTRY 64u
#define WINDOW_MASK 0x3fffffu // SOC_MMU_VADDR_MASK

// The flash's pins (ESP-IDF's spi_pins.h) and SPI0/1's signals in the GPIO matrix (gpio_sig_map.h)
#define FLASH_CLK 6
#define FLASH_Q 7
#define FLASH_D 8
#define FLASH_HD 9
#define FLASH_WP 10
#define FLASH_CS 11
#define SIGNAL_SPIQ 1u
#define SIGNAL_SPID 2u
#define SIGNAL_SPIHD 3u
#define SIGNAL_SPIWP 4u
#define SIGNAL_SPICS0 5u
#define IO_MUX_SPI 1u      // GPIO6's function 1, SPICLK (MSPI_FUNC_NUM)
#define CLOCK_DRIVE 2u     // the clock pad's drive strength below 80 MHz

// The packages whose flash pins the bootloader leaves (efuse_defs.h: ESP32D2WDQ5 2, U4WDH 4, PICOD4 5, PICOV302 6)
#define PACKAGE_D2WDQ5 2u
#define PACKAGE_U4WDH 4u
#define PACKAGE_PICOD4 5u
#define PACKAGE_PICOV302 6u

// SPI0's dummy cycles less one for each read mode (esp32/rom/spi_flash.h SPI0_R_*), DIO's address phase in bits less one
#define DIO_DUMMY 1u
#define QIO_DUMMY 3u
#define FAST_DUMMY 7u
#define DIO_ADDRESS_BITS 27u

// The APB the runtime runs at: the crystal (Esp32Runtime.CheckClock)
#define APB_HZ 40000000u

// The ROM's extra dummy cycles for SPI0's and SPI1's reads (esp32.rom.ld: g_rom_spiflash_dummy_len_plus)
#define ROM_DUMMY_LEN_PLUS ((volatile uint8_t *)0x3ffae290u)

// The cache off once idle (its state 1), as esp32_psram.c and ESP-IDF's spi_flash_disable_cache turn it off
static void cache_off(void)
{
    if ((DPORT_PRO_CACHE_CTRL & DPORT_PRO_CACHE_CTRL_PRO_CACHE_ENABLE_MASK) != 0)
    {
        while (((DPORT_PRO_DCACHE_DBUG0 & DPORT_PRO_DCACHE_DBUG0_PRO_CACHE_STATE_MASK)
            >> DPORT_PRO_DCACHE_DBUG0_PRO_CACHE_STATE_POS) != 1u)
        {
        }

        DPORT_PRO_CACHE_CTRL &= ~DPORT_PRO_CACHE_CTRL_PRO_CACHE_ENABLE_MASK;
    }
}

// The cache flushed and on
static void cache_on(void)
{
    DPORT_PRO_CACHE_CTRL &= ~DPORT_PRO_CACHE_CTRL_PRO_CACHE_FLUSH_ENA_MASK;
    DPORT_PRO_CACHE_CTRL |= DPORT_PRO_CACHE_CTRL_PRO_CACHE_FLUSH_ENA_MASK;
    while ((DPORT_PRO_CACHE_CTRL & DPORT_PRO_CACHE_CTRL_PRO_CACHE_FLUSH_DONE_MASK) == 0)
    {
    }

    DPORT_PRO_CACHE_CTRL &= ~DPORT_PRO_CACHE_CTRL_PRO_CACHE_FLUSH_ENA_MASK;
    DPORT_PRO_CACHE_CTRL |= DPORT_PRO_CACHE_CTRL_PRO_CACHE_ENABLE_MASK;
}

// bytes from vaddr mapped to the flash from offset flash on, each 64 KB page of the window to the flash's page
static void map(unsigned int vaddr, unsigned int flash, unsigned int bytes)
{
    unsigned int first = vaddr & ~(PAGE - 1u);
    unsigned int pages = (vaddr + bytes - first + PAGE - 1u) / PAGE;
    unsigned int entry = ((vaddr & ~WINDOW_MASK) == IRAM0 ? IRAM0_ENTRY : 0u) + ((first & WINDOW_MASK) / PAGE);
    for (unsigned int i = 0; i < pages; i++)
    {
        MMU_ENTRY(entry + i) = flash / PAGE + i;
    }
}

// The flash's pins as ESP-IDF's bootloader_flash_gpio_config leaves them (above)
static void flash_pins(void)
{
    uint32_t package = (EFUSE_BLK0_RDATA3 & EFUSE_BLK0_RDATA3_RD_CHIP_PACKAGE_MASK) >> EFUSE_BLK0_RDATA3_RD_CHIP_PACKAGE_POS;
    if ((EFUSE_BLK0_RDATA3 & EFUSE_BLK0_RDATA3_RD_CHIP_PACKAGE_4BIT_MASK) != 0)
    {
        package |= 8u;
    }

    const struct esp32_pad *clock = chipsharp_esp32_pad(FLASH_CLK);
    if (package != PACKAGE_D2WDQ5 && package != PACKAGE_U4WDH && package != PACKAGE_PICOD4 && package != PACKAGE_PICOV302)
    {
        if ((EFUSE_BLK0_RDATA5 & (EFUSE_BLK0_RDATA5_RD_SPI_PAD_CONFIG_CLK_MASK | EFUSE_BLK0_RDATA5_RD_SPI_PAD_CONFIG_Q_MASK
            | EFUSE_BLK0_RDATA5_RD_SPI_PAD_CONFIG_D_MASK | EFUSE_BLK0_RDATA5_RD_SPI_PAD_CONFIG_CS0_MASK)) != 0)
        {
            return; // the flash on other pins (eFuse SPI_PAD_CONFIG): as the ROM left them, as the bootloader leaves them
        }

        esp32_connect_output(FLASH_CS, SIGNAL_SPICS0);
        esp32_connect_output(FLASH_Q, SIGNAL_SPIQ);
        esp32_connect_input(FLASH_Q, SIGNAL_SPIQ);
        esp32_connect_output(FLASH_D, SIGNAL_SPID);
        esp32_connect_input(FLASH_D, SIGNAL_SPID);
        esp32_connect_output(FLASH_WP, SIGNAL_SPIWP);
        esp32_connect_input(FLASH_WP, SIGNAL_SPIWP);
        esp32_connect_output(FLASH_HD, SIGNAL_SPIHD);
        esp32_connect_input(FLASH_HD, SIGNAL_SPIHD);
        const int gpio[] = {FLASH_Q, FLASH_D, FLASH_HD, FLASH_WP, FLASH_CS};
        for (unsigned int i = 0; i < sizeof gpio / sizeof gpio[0]; i++)
        {
            const struct esp32_pad *pad = chipsharp_esp32_pad(gpio[i]);
            ESP32_IO_MUX(pad->iomux) = (ESP32_IO_MUX(pad->iomux) & ~IO_MUX_GPIO0_MCU_SEL_MASK)
                | IO_MUX_GPIO0_MCU_SEL(ESP32_IO_MUX_GPIO) | IO_MUX_GPIO0_FUN_IE_MASK;
        }
    }

    ESP32_IO_MUX(clock->iomux) = (ESP32_IO_MUX(clock->iomux) & ~(IO_MUX_GPIO0_MCU_SEL_MASK | IO_MUX_GPIO0_FUN_DRV_MASK))
        | IO_MUX_GPIO0_MCU_SEL(IO_MUX_SPI) | IO_MUX_GPIO0_FUN_DRV(CLOCK_DRIVE);
}

// The dummy cycles the data's way through the GPIO matrix takes at the clock an SPI's CLOCK register gives it: the APB,
// or the APB over (CLKDIV_PRE + 1) * (CLKCNT_N + 1) (SPI0's and SPI1's fields are the same)
static uint32_t dummy_plus(uint32_t clock)
{
    uint32_t hz = (clock & SPI0_CLOCK_CLK_EQU_SYSCLK_MASK) != 0
        ? APB_HZ
        : APB_HZ / (((clock & SPI0_CLOCK_CLKDIV_PRE_MASK) >> SPI0_CLOCK_CLKDIV_PRE_POS) + 1u)
            / (((clock & SPI0_CLOCK_CLKCNT_N_MASK) >> SPI0_CLOCK_CLKCNT_N_POS) + 1u);
    return hz >= 80000000u ? 2u : hz >= 40000000u ? 1u : 0u;
}

void esp32_flash_timing(void)
{
    uint32_t plus = dummy_plus(SPI0_CLOCK);

    // the read mode's dummy cycles (bootloader_flash_dummy_config)
    uint32_t mode = SPI0_CTRL;
    uint32_t dummy = 0;
    if ((mode & SPI0_CTRL_FASTRD_MODE_MASK) != 0)
    {
        if ((mode & SPI0_CTRL_FREAD_QIO_MASK) != 0)
        {
            dummy = QIO_DUMMY;
        }
        else if ((mode & SPI0_CTRL_FREAD_DIO_MASK) != 0)
        {
            dummy = DIO_DUMMY;
            SPI0_USER1 = (SPI0_USER1 & ~SPI0_USER1_USR_ADDR_BITLEN_MASK) | SPI0_USER1_USR_ADDR_BITLEN(DIO_ADDRESS_BITS);
        }
        else if ((mode & (SPI0_CTRL_FREAD_QUAD_MASK | SPI0_CTRL_FREAD_DUAL_MASK)) != 0)
        {
            dummy = FAST_DUMMY;
        }
    }

    SPI0_USER1 = (SPI0_USER1 & ~SPI0_USER1_USR_DUMMY_CYCLELEN_MASK) | SPI0_USER1_USR_DUMMY_CYCLELEN(dummy + plus);
}

void esp32_flash_start(void)
{
    esp_flash_image image;
    cache_off();
    // the ROM's reads (the image's headers below) with the dummy cycles of SPI1's clock now: behind ESP-IDF's bootloader
    // they are its 40 MHz one's, and this runtime's APB has halved the clock (espressif_storage.c says the same)
    ROM_DUMMY_LEN_PLUS[1] = (uint8_t)dummy_plus(SPI1_CLOCK);
    int found = esp_flash_image_find(&image);
    if (found < 0)
    {
        chipsharp_halt_failure(); // the program's image is there, but not its code: a flash written only in part
    }

    if (found > 0)
    {
        // the ROM-direct image: the code and the constants mapped here
        for (unsigned int i = 0; i < MMU_ENTRIES; i++)
        {
            MMU_ENTRY(i) = MMU_INVALID;
        }

        if (image.constants != 0u)
        {
            map((unsigned int)__chipsharp_flash_constants_start, image.constants,
                (unsigned int)(__chipsharp_flash_constants_end - __chipsharp_flash_constants_start));
        }

        if (image.code != 0u)
        {
            map((unsigned int)__chipsharp_flash_code_start, image.code,
                (unsigned int)(__chipsharp_flash_code_end - __chipsharp_flash_code_start));
        }

        DPORT_PRO_CACHE_CTRL1 &= ~(DPORT_PRO_CACHE_CTRL1_PRO_CACHE_MASK_IRAM0_MASK | DPORT_PRO_CACHE_CTRL1_PRO_CACHE_MASK_DROM0_MASK);
        chipsharp_flash_image_end = image.end;
        flash_pins();
    }

    // CS held a clock before and after each command, on SPI0 and SPI1 (bootloader_flash_cs_timing_config)
    SPI0_USER |= SPI0_USER_CS_HOLD_MASK | SPI0_USER_CS_SETUP_MASK;
    SPI0_CTRL2 = (SPI0_CTRL2 & ~(SPI0_CTRL2_HOLD_TIME_MASK | SPI0_CTRL2_SETUP_TIME_MASK)) | SPI0_CTRL2_HOLD_TIME(1u);
    SPI1_USER |= SPI1_USER_CS_HOLD_MASK | SPI1_USER_CS_SETUP_MASK;
    SPI1_CTRL2 = (SPI1_CTRL2 & ~(SPI1_CTRL2_HOLD_TIME_MASK | SPI1_CTRL2_SETUP_TIME_MASK)) | SPI1_CTRL2_HOLD_TIME(1u);
    esp32_flash_timing();
    cache_on();
}
