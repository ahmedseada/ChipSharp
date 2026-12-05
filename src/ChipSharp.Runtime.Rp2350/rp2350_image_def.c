// ChipSharp runtime for the Raspberry Pi RP2350 (its Arm cores): the block that makes the flash a program the bootrom
// starts. There is no boot2 (the RP2040's first 256 bytes): the RP2350's bootrom looks for a block loop with a valid
// IMAGE_DEF in the first 4 KB of flash, and boots the image it describes (datasheet 5.9.5, "Minimum viable image
// metadata"; 5.1.4, 5.1.5: blocks and block loops).
//
// This is the minimum Arm IMAGE_DEF, the datasheet's 20 bytes (5.9.5.1, Table 503) as pico-sdk 2.2.0's
// embedded_start_block.inc.S (src/rp2_common/pico_crt0) writes it with the constants of picobin.h
// (src/common/boot_picobin_headers):
//
//   0xffffded3  PICOBIN_BLOCK_MARKER_START
//   0x10210142  item 0x42 (PICOBIN_BLOCK_ITEM_1BS_IMAGE_TYPE), 1 word, value 0x1021: an executable (IMAGE_TYPE EXE, 0x1),
//               Secure (EXE_SECURITY S, 0x2 << 4), for the Arm cores (EXE_CPU ARM, 0 << 8), for the RP2350 (EXE_CHIP
//               RP2350, 0x1 << 12)
//   0x000001ff  item 0xff (PICOBIN_BLOCK_ITEM_2BS_LAST), 2-byte size: the items before it are 1 word, then a pad byte
//   0x00000000  the relative link to the next block of the loop: 0, itself (a loop of one block)
//   0xab123579  PICOBIN_BLOCK_MARKER_END
//
// It names no entry point and no vector table, so the bootrom takes the image to start with a Cortex-M vector table and
// enters it through its initial stack pointer and reset handler (+0 and +4: 5.9.5.1). The block is in the section
// .vectors, which the linker script keeps first in flash (KEEP), and this file is linked after the vector table's
// (Rp2350Runtime.InterruptEntry gives it after armv7m_vectors.c, and the objects link in the order of their files): the
// vector table at 0x10000000, where the image starts, and the block right after it (0x10000110, after the core's 16
// entries and the chip's 52), well inside the first 4 KB.

__attribute__((section(".vectors"), used, aligned(4))) const unsigned int chipsharp_rp2350_image_def[5] = {
    0xffffded3u, // PICOBIN_BLOCK_MARKER_START
    0x10210142u, // IMAGE_TYPE: EXE, Secure, Arm, RP2350
    0x000001ffu, // LAST: the items are 1 word
    0x00000000u, // the next block: this one
    0xab123579u, // PICOBIN_BLOCK_MARKER_END
};
