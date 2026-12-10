// ChipSharp runtime for the STM32H743VI (the WeAct board): the board's external flash (ChipSharp.Hardware.ExternalFlash),
// a W25Q64 (8 MB) on QUADSPI bank 1, mapped into memory at 0x90000000. Freestanding, like stm32h743_runtime.c; only a
// program that uses ExternalFlash is built with this file (Stm32h743Runtime's IExternalFlashRuntime): every other
// program is built from the same files as before.
//
// Sources: RM0433 (rev 8), 23 "Quad-SPI interface (QUADSPI)": 23.3.3-23.3.8 the command phases, 23.3.10 indirect mode
// (when a command starts: the write to CCR, AR or DR its phases need), 23.3.12 memory-mapped mode, 23.5 the registers;
// ES0392 (rev 16) 2.7, the QUADSPI's errata (below); DS12110 Table 9, the pins' alternate functions
// (chips/stm32h743vi.json: QUADSPI_CLK PB2 AF9, QUADSPI_BK1_NCS PB6 AF10, QUADSPI_BK1_IO0-IO3 PD11, PD12, PE2, PD13 AF9);
// Winbond's W25Q64JV datasheet (rev L): 8.1.2 the instruction set (9Fh, 05h, 35h, 31h, 06h, 02h, 20h, D8h, 0Bh, EBh, 66h,
// 99h), 7.1 the status registers (BUSY, WEL; QE, SR2 bit 1), 8.2.9 Fast Read Quad I/O (M7-0, then 4 dummy clocks; "It is
// recommended to input FFh on IO0 for the next instruction (8 clocks), to ensure M4 = 1 and return the device to normal
// operation"), 8.2.46 the software reset (tRST 30 us), 9.6 the AC timings (tSHSL 10/50 ns, tPP 3 ms, tSE 400 ms, tBE2
// 2000 ms, tW 15 ms, all at most); and WeAct's own QSPI example for this board (github.com/WeActStudio/MiniSTM32H7xx,
// SDK/HAL/STM32H743/06-SPIFlash_Test: Core/Src/quadspi.c, the clock at HCLK / 2 of 120 MHz, half-cycle sample shift,
// clock mode 3; Drivers/BSP/W25QXX/w25qxx_qspi.c, QE set through 35h and 31h, EBh with its alternate byte for the
// memory-mapped mode), whose steps are taken here, at this runtime's clock (none of its code).
//
// The bring-up, on the first call of any of ExternalFlash's members:
//   1. The pins: PB2, PB6, PD11, PD12, PE2, PD13 to QUADSPI (very high speed; pull-ups on NCS, IO2 and IO3, which are the
//      flash's /WP and /HOLD until QE is set). A pin the program uses already for something else (an output, I2C bus 0's
//      SCL on PB6, TIM4's PWM on PD12 and PD13) stops the program with a message, now and on every later call.
//   2. QUADSPI's clock (RCC_AHB3ENR QSPIEN), its kernel clock left at rcc_hclk3, 200 MHz; ES0392 2.7.4's sequence;
//      then CR: PRESCALER 3, so the flash's clock is 200 / 4 = 50 MHz (an even ratio, 50% duty: ES0392 2.7.6; WeAct's
//      example runs it at 60 MHz), SSHIFT (sampled half a cycle late), FTHRES 0 (FTF with one byte); DCR: CKMODE 1 (mode 3,
//      as WeAct's), CSHT 3 (NCS high 4 clocks, 80 ns, between commands: tSHSL is 50 ns at most), FSIZE 23 (16 MB) for now.
//   3. The flash back to plain SPI, whatever a program before left it in: 66h and 99h on four lines (a reset, if it was
//      in QPI mode), FFh on one line (out of continuous read mode, 8.2.9), 66h and 99h on one line, then 30 us (tRST).
//   4. 9Fh, its JEDEC ID: a manufacturer that is neither 00h nor FFh and a capacity code from 11h (128 KB) to 18h (16 MB,
//      the most 24-bit addresses reach) make Size 2^code; anything else, no flash: Size 0, and every member says so
//      (Read, Write and Erase false, Address 0). FSIZE then the next power of two above the flash (ES0392 2.7.5: a
//      memory-mapped read of the last byte of FSIZE's region gives 0 and stalls the bus at the next one; it is never
//      the flash's then).
//   5. Quad reads where they can be: a Winbond flash (EFh) with QE clear in SR2 gets it set (06h, 31h, up to 15 ms; it
//      stays set, in the flash). With QE set the mapped mode reads with EBh (instruction on one line, address and mode
//      byte FFh on four, 4 dummy clocks, data on four); without (another maker, or QE that would not set), with 0Bh (all
//      on one line, 8 dummy clocks).
//   6. Memory-mapped mode (CCR's FMODE 11): from then on the flash reads at 0x90000000 like memory, for the CPU and for
//      every bus master (Registers.Read too), until a Write or an Erase, and again after it.
//
// The errata (ES0392 2.7, all revisions), and what this file does about them:
//   2.7.1 an indirect write with dummy cycles loses its first nibble: no write here has dummy cycles
//   2.7.2 an indirect read with only a data phase hangs: every read here has an instruction
//   2.7.3 CCR written 0 hangs the QUADSPI: no write here is 0 (the mapped mode's and every command's have FMODE or an
//         instruction mode)
//   2.7.4 the "internal timing criticality": ST's sequence (CR 0, CR 0xFF000001, CCR 0x20000000 twice, CR 0, each done
//         within 127 kernel clocks of the first CCR write: interrupts masked meanwhile) after reset and on each switch
//         from memory-mapped mode to another
//   2.7.5 the last byte of FSIZE's region: FSIZE is one bit wider than the flash (above)
//   2.7.6 HCLK undivided as the flash's clock has no 50% duty cycle: the prescaler divides by 4
//
// Writes and erases (indirect mode, 23.3.10): abort the mapped mode (CR's ABORT), 2.7.4's sequence, CR and DCR again,
// then each page program (02h, 256-byte pages, data on one line) or erase (20h, 4 KB; D8h, 64 KB where a whole aligned
// one fits) after a write enable (06h, WEL checked in SR1), SR1's BUSY polled until clear or its datasheet maximum
// passes (tPP, tSE, tBE2; then false); then the mapped mode again and the bytes read back through it. Write first checks
// that every byte it writes reads 0xFF, and writes nothing otherwise. The commands run with interrupts on: timer events
// and serial bytes come meanwhile (an erase of 4 KB takes 45 ms, 400 at most); only a handler must not read the window
// while one runs, and chipsharp check keeps handlers from calling ExternalFlash at all.
//
// The D-cache is off (stm32h743_runtime.c turns on the I-cache only), so a read through the window after a write sees
// the flash, not a cache; the QUADSPI's own prefetch is dropped by the abort. Code can run from the window (it is
// executable in the Cortex-M7's default memory map: external RAM, 0x60000000-0x9FFFFFFF), but ChipSharp puts none there.
//
//   ChipSharp_Runtime_ExternalFlashSize      the flash's bytes, from its JEDEC ID; 0 when none answers
//   ChipSharp_Runtime_ExternalFlashAddress   0x90000000, where it is mapped; 0 when none answers
//   ChipSharp_Runtime_ExternalFlashRead      copied from the window
//   ChipSharp_Runtime_ExternalFlashWrite     page by page, then read back
//   ChipSharp_Runtime_ExternalFlashErase     4 KB sectors and 64 KB blocks, then read back

#include "stm32h743_chip.h"

#define WINDOW 0x90000000u
#define PAGE 256u
#define SECTOR 0x1000u
#define BLOCK 0x10000u

// the flash's instructions (W25Q64JV 8.1.2)
#define WRITE_ENABLE 0x06u
#define READ_STATUS1 0x05u
#define READ_STATUS2 0x35u
#define WRITE_STATUS2 0x31u
#define PAGE_PROGRAM 0x02u
#define SECTOR_ERASE 0x20u
#define BLOCK_ERASE 0xd8u
#define JEDEC_ID 0x9fu
#define FAST_READ 0x0bu
#define FAST_READ_QUAD_IO 0xebu
#define RESET_ENABLE 0x66u
#define RESET 0x99u
#define MODE_BIT_RESET 0xffu
#define WINBOND 0xefu
#define STATUS1_BUSY 0x01u
#define STATUS1_WEL 0x02u
#define STATUS2_QE 0x02u

// the datasheet's longest times (9.6), in microseconds
#define PAGE_US 3000u
#define SECTOR_US 400000u
#define BLOCK_US 2000000u
#define STATUS_US 15000u

// CCR's fields (RM0433 23.5.6)
#define LINES_NONE 0u
#define LINES_1 1u
#define LINES_4 3u
#define FMODE_WRITE 0u
#define FMODE_READ 1u
#define FMODE_MAPPED 3u
#define CCR(fmode, imode, admode, abmode, dcyc, dmode, instruction) \
    (QUADSPI_CCR_FMODE(fmode) | QUADSPI_CCR_DMODE(dmode) | QUADSPI_CCR_DCYC(dcyc) | QUADSPI_CCR_ABMODE(abmode) \
     | QUADSPI_CCR_ADSIZE(2u) | QUADSPI_CCR_ADMODE(admode) | QUADSPI_CCR_IMODE(imode) | QUADSPI_CCR_INSTRUCTION(instruction))

#define QUADSPI_DR_BYTE (*(volatile u8 *)&QUADSPI_DR)

// the six pins and their alternate functions (DS12110 Table 9; chips/stm32h743vi.json)
static const u8 external_flash_pins[6] = {
    STM32H743VI_QUADSPI_CLK__AF9__PIN, STM32H743VI_QUADSPI_BK1_NCS__AF10__PIN, STM32H743VI_QUADSPI_BK1_IO0__AF9__PIN,
    STM32H743VI_QUADSPI_BK1_IO1__AF9__PIN, STM32H743VI_QUADSPI_BK1_IO2__AF9__PIN, STM32H743VI_QUADSPI_BK1_IO3__AF9__PIN,
};
static const u8 external_flash_functions[6] = {9u, 10u, 9u, 9u, 9u, 9u};

// 0: not brought up yet; 1: up, mapped between calls; 2: no flash answered
static u8 external_flash_state;
static u8 external_flash_quad;
static u32 external_flash_size;

static u32 af_of(chipsharp_i32 pin)
{
    return (STM32_AFR(pin) >> (4u * (STM32_BIT(pin) & 7u))) & 15u;
}

static u32 mode_of(chipsharp_i32 pin)
{
    return (STM32_MODER(pin) >> (2u * STM32_BIT(pin))) & 3u;
}

static void pin_taken(chipsharp_i32 pin)
{
    chipsharp_hardware_failure("System.InvalidOperationException: Pin {0} carries the board's external flash (QUADSPI), "
        "and the program uses it for something else (a Pin output, I2C bus 0's SCL on pin 22, PWM on pins 60 and 61): "
        "ExternalFlash needs pins 18, 22, 59, 60, 61 and 66 for itself.", pin, 0, 0, 0);
}

// Each pin still QUADSPI's: an output, I2C or PWM put on one since stops the program.
static void check_pins(void)
{
    for (u32 i = 0; i < 6u; i++)
    {
        chipsharp_i32 pin = external_flash_pins[i];
        if (mode_of(pin) != STM32_MODE_ALTERNATE || af_of(pin) != external_flash_functions[i])
        {
            pin_taken(pin);
        }
    }
}

static void wait_idle(void)
{
    while (QUADSPI_SR & QUADSPI_SR_BUSY_MASK)
    {
    }
}

// CR and DCR as the file uses them (2.); FSIZE as given.
static void configure(u32 fsize)
{
    QUADSPI_DCR = QUADSPI_DCR_FSIZE(fsize) | QUADSPI_DCR_CSHT(3u) | QUADSPI_DCR_CKMODE_MASK;
    QUADSPI_CR = QUADSPI_CR_PRESCALER(3u) | QUADSPI_CR_SSHIFT_MASK | QUADSPI_CR_FTHRES(0u) | QUADSPI_CR_EN_MASK;
}

// ES0392 2.7.4's sequence, then CR and DCR again.
static void settle(u32 fsize)
{
    u32 mask = armv7m_mask();
    QUADSPI_CR = 0;
    wait_idle();
    QUADSPI_CR = 0xff000001u;
    QUADSPI_CCR = 0x20000000u;
    QUADSPI_CCR = 0x20000000u;
    QUADSPI_CR = 0;
    wait_idle();
    armv7m_unmask(mask);
    configure(fsize);
}

static u32 fsize_bits(void)
{
    // one bit wider than the flash (2.7.5): 2^(FSIZE + 1) bytes is twice its size
    u32 bits = 0;
    while ((1u << bits) < external_flash_size)
    {
        bits++;
    }

    return bits;
}

// One command in indirect mode: the instruction on `lines`, then a 24-bit address on one line when `address` is not
// ~0, then count bytes on one line, read into `in` or written from `out`.
static void command(u32 lines, u32 instruction, u32 address, u8 *in, const u8 *out, u32 count)
{
    int has_address = address != 0xffffffffu;
    wait_idle();
    QUADSPI_FCR = QUADSPI_FCR_CTCF_MASK | QUADSPI_FCR_CTEF_MASK;
    if (count != 0)
    {
        QUADSPI_DLR = count - 1u;
    }

    u32 data_lines = count != 0 ? LINES_1 : LINES_NONE;
    // a read starts at CCR (no address) or AR; a write with data at its first byte in DR (23.3.10)
    QUADSPI_CCR = CCR(in != 0 ? FMODE_READ : FMODE_WRITE, lines, has_address ? LINES_1 : LINES_NONE, LINES_NONE, 0u,
        data_lines, instruction);
    if (has_address)
    {
        QUADSPI_AR = address;
    }

    for (u32 i = 0; i < count; i++)
    {
        while ((QUADSPI_SR & QUADSPI_SR_FTF_MASK) == 0)
        {
        }

        if (in != 0)
        {
            in[i] = QUADSPI_DR_BYTE;
        }
        else
        {
            QUADSPI_DR_BYTE = out[i];
        }
    }

    while ((QUADSPI_SR & QUADSPI_SR_TCF_MASK) == 0)
    {
    }

    QUADSPI_FCR = QUADSPI_FCR_CTCF_MASK;
}

static u8 read_register(u32 instruction)
{
    u8 value = 0;
    command(LINES_1, instruction, 0xffffffffu, &value, 0, 1u);
    return value;
}

// SR1's BUSY until clear: true, or false once `microseconds` have passed.
static int wait_ready(u32 microseconds)
{
    u64 start = armv7m_microseconds();
    for (;;)
    {
        if ((read_register(READ_STATUS1) & STATUS1_BUSY) == 0)
        {
            return 1;
        }

        if (armv7m_microseconds() - start > microseconds)
        {
            return 0;
        }
    }
}

static int write_enable(void)
{
    command(LINES_1, WRITE_ENABLE, 0xffffffffu, 0, 0, 0);
    return (read_register(READ_STATUS1) & STATUS1_WEL) != 0;
}

static void map(void)
{
    wait_idle();
    __asm__ volatile("dsb" ::: "memory");
    if (external_flash_quad)
    {
        // EBh: instruction on one line, address and the mode byte FFh (no continuous read) on four, 4 dummy clocks
        QUADSPI_ABR = 0xffu;
        QUADSPI_CCR = CCR(FMODE_MAPPED, LINES_1, LINES_4, LINES_4, 4u, LINES_4, FAST_READ_QUAD_IO);
    }
    else
    {
        QUADSPI_CCR = CCR(FMODE_MAPPED, LINES_1, LINES_1, LINES_NONE, 8u, LINES_1, FAST_READ);
    }

    __asm__ volatile("dsb\n\tisb" ::: "memory");
}

// Out of the mapped mode: every read of the window done first (DSB), then ABORT; the abort is over when BUSY clears
// (RM0433 23.3.14; the abort bit clears itself too, which Renode's model does not), and 2.7.4's sequence writes CR anew.
static void unmap(void)
{
    __asm__ volatile("dsb" ::: "memory");
    QUADSPI_CR |= QUADSPI_CR_ABORT_MASK;
    wait_idle();
    settle(fsize_bits());
}

static int bring_up(void)
{
    if (external_flash_state != 0)
    {
        if (external_flash_state == 1)
        {
            check_pins();
        }

        return external_flash_state == 1;
    }

    // 1. the pins: free (input or analog, as at reset), or already QUADSPI's
    for (u32 i = 0; i < 6u; i++)
    {
        chipsharp_i32 pin = external_flash_pins[i];
        u32 mode = mode_of(pin);
        if (mode == STM32_MODE_OUTPUT
            || (mode == STM32_MODE_ALTERNATE && af_of(pin) != external_flash_functions[i]))
        {
            pin_taken(pin);
        }

        // NCS, IO2 and IO3 (/WP and /HOLD until QE) pulled up
        stm32_alternate(pin, external_flash_functions[i], 0, STM32_SPEED_VERY_HIGH,
            i == 1u || i >= 4u ? STM32_PULL_UP : STM32_PULL_NONE);
    }

    // 2. the clock, the errata's sequence, CR and DCR
    RCC_AHB3ENR |= RCC_AHB3ENR_QSPIEN_MASK;
    (void)RCC_AHB3ENR;
    settle(23u);

    // 3. plain SPI again, whatever came before
    command(LINES_4, RESET_ENABLE, 0xffffffffu, 0, 0, 0);
    command(LINES_4, RESET, 0xffffffffu, 0, 0, 0);
    command(LINES_1, MODE_BIT_RESET, 0xffffffffu, 0, 0, 0);
    command(LINES_1, RESET_ENABLE, 0xffffffffu, 0, 0, 0);
    command(LINES_1, RESET, 0xffffffffu, 0, 0, 0);
    ChipSharp_Runtime_DelayMicroseconds(40);

    // 4. the JEDEC ID
    u8 id[3] = {0, 0, 0};
    command(LINES_1, JEDEC_ID, 0xffffffffu, id, 0, 3u);
    if (id[0] == 0x00u || id[0] == 0xffu || id[2] < 0x11u || id[2] > 0x18u)
    {
        external_flash_state = 2;
        return 0;
    }

    external_flash_size = 1u << id[2];
    settle(fsize_bits());

    // 5. quad reads where the flash allows them
    if (id[0] == WINBOND)
    {
        u8 status2 = read_register(READ_STATUS2);
        if ((status2 & STATUS2_QE) == 0 && write_enable())
        {
            u8 value = (u8)(status2 | STATUS2_QE);
            command(LINES_1, WRITE_STATUS2, 0xffffffffu, 0, &value, 1u);
            (void)wait_ready(STATUS_US);
            status2 = read_register(READ_STATUS2);
        }

        external_flash_quad = (status2 & STATUS2_QE) != 0;
    }

    // 6. mapped
    map();
    external_flash_state = 1;
    return 1;
}

chipsharp_i32 ChipSharp_Runtime_ExternalFlashSize(void)
{
    return bring_up() ? (chipsharp_i32)external_flash_size : 0;
}

chipsharp_u32 ChipSharp_Runtime_ExternalFlashAddress(void)
{
    return bring_up() ? WINDOW : 0u;
}

chipsharp_i32 ChipSharp_Runtime_ExternalFlashRead(chipsharp_i32 offset, chipsharp_u8 *data, chipsharp_i32 count)
{
    if (!bring_up())
    {
        return 0;
    }

    const volatile u8 *from = (const volatile u8 *)(WINDOW + (u32)offset);
    for (chipsharp_i32 i = 0; i < count; i++)
    {
        data[i] = from[i];
    }

    return 1;
}

static int reads_back(u32 offset, const u8 *data, u32 count)
{
    const volatile u8 *at = (const volatile u8 *)(WINDOW + offset);
    for (u32 i = 0; i < count; i++)
    {
        if (at[i] != (data != 0 ? data[i] : 0xffu))
        {
            return 0;
        }
    }

    return 1;
}

chipsharp_i32 ChipSharp_Runtime_ExternalFlashWrite(chipsharp_i32 offset, const chipsharp_u8 *data, chipsharp_i32 count)
{
    if (!bring_up() || !reads_back((u32)offset, 0, (u32)count))
    {
        return 0;
    }

    unmap();
    int done = 1;
    u32 at = (u32)offset;
    u32 left = (u32)count;
    const u8 *from = data;
    while (done && left != 0)
    {
        // up to the end of the page: a page program wraps inside its page
        u32 piece = PAGE - (at & (PAGE - 1u));
        piece = piece < left ? piece : left;
        done = write_enable();
        if (done)
        {
            command(LINES_1, PAGE_PROGRAM, at, 0, from, piece);
            done = wait_ready(PAGE_US);
        }

        at += piece;
        from += piece;
        left -= piece;
    }

    map();
    return done && reads_back((u32)offset, data, (u32)count);
}

chipsharp_i32 ChipSharp_Runtime_ExternalFlashErase(chipsharp_i32 offset, chipsharp_i32 length)
{
    if (!bring_up())
    {
        return 0;
    }

    unmap();
    int done = 1;
    u32 at = (u32)offset;
    u32 end = (u32)offset + (u32)length;
    while (done && at < end)
    {
        int block = (at & (BLOCK - 1u)) == 0 && end - at >= BLOCK;
        done = write_enable();
        if (done)
        {
            command(LINES_1, block ? BLOCK_ERASE : SECTOR_ERASE, at, 0, 0, 0);
            done = wait_ready(block ? BLOCK_US : SECTOR_US);
        }

        at += block ? BLOCK : SECTOR;
    }

    map();
    return done && reads_back((u32)offset, 0, (u32)length);
}
