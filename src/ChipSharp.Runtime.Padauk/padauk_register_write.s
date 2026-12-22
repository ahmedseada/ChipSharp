; ChipSharp runtime for Padauk chips: Registers.Write, a register of the I/O space by its address, the value's low byte
; (an address past it is ignored). The address is the first parameter (SP - 6 to SP - 3), the value the second (its low
; byte at SP - 10). The I/O space is reached only by addresses in the instructions, so a table has, for each of its
; registers, the value taken from p, a mov.io and a ret: the core's (padauk_io.inc's PADAUK_IO_SPACE, the target's
; "pdk.ioSpace"), 32 on the PDK13 (0x00-0x1f), 64 on the PDK14 (0x00-0x3f), 128 on the PDK15 (0x00-0x7f). pcadd reaches
; 255 words, 85 registers of 3: the PDK15's table is two, 0x40-0x7f (its address's bit 6 set, then cleared) and
; 0x00-0x3f. An address past the space is no register: the table has none, so that the assembler never cuts one to the
; core's width, another register (PADAUK_IO_MASK: its bits above the space).
;
;   void ChipSharp_Runtime_RegisterWrite(chipsharp_u32 address, chipsharp_u32 value) __reentrant
;
; Sources: PFS154 datasheet V1.07, 6 (IO registers: the I/O space, 0x00 to 0x3f on every PDK14 chip); free-pdk's
; instruction sets, https://free-pdk.github.io/instruction-sets/PDK13 (mov.io's 5-bit address), PDK14 (6 bits), PDK15
; (7 bits; pcadd adds A, 8 bits, to the program counter).

    .module padauk_register_write
    .globl _ChipSharp_Runtime_RegisterWrite
    .include "padauk_io.inc"

    .area CODE
_ChipSharp_Runtime_RegisterWrite::
    mov.io a, sp
    add a, #-3
    mov p, a
    idxm a, p
    ceqsn a, #0
    ret
    dec p
    idxm a, p
    ceqsn a, #0
    ret
    dec p
    idxm a, p
    ceqsn a, #0
    ret
    dec p
    idxm a, p
    mov p, a
    and a, #PADAUK_IO_MASK
    ceqsn a, #0
    ret
    .if PDK_CORE - 15
    ; the address times 3 and 1, for pcadd; then the value into p
    mov a, p
    add a, p
    add a, p
    add a, #1
    push af
    mov.io a, sp
    add a, #-12
    mov p, a
    idxm a, p
    mov p, a
    pop af
    pcadd a
    mov a, p
    mov.io 0x00, a
    ret
    mov a, p
    mov.io 0x01, a
    ret
    mov a, p
    mov.io 0x02, a
    ret
    mov a, p
    mov.io 0x03, a
    ret
    mov a, p
    mov.io 0x04, a
    ret
    mov a, p
    mov.io 0x05, a
    ret
    mov a, p
    mov.io 0x06, a
    ret
    mov a, p
    mov.io 0x07, a
    ret
    mov a, p
    mov.io 0x08, a
    ret
    mov a, p
    mov.io 0x09, a
    ret
    mov a, p
    mov.io 0x0a, a
    ret
    mov a, p
    mov.io 0x0b, a
    ret
    mov a, p
    mov.io 0x0c, a
    ret
    mov a, p
    mov.io 0x0d, a
    ret
    mov a, p
    mov.io 0x0e, a
    ret
    mov a, p
    mov.io 0x0f, a
    ret
    mov a, p
    mov.io 0x10, a
    ret
    mov a, p
    mov.io 0x11, a
    ret
    mov a, p
    mov.io 0x12, a
    ret
    mov a, p
    mov.io 0x13, a
    ret
    mov a, p
    mov.io 0x14, a
    ret
    mov a, p
    mov.io 0x15, a
    ret
    mov a, p
    mov.io 0x16, a
    ret
    mov a, p
    mov.io 0x17, a
    ret
    mov a, p
    mov.io 0x18, a
    ret
    mov a, p
    mov.io 0x19, a
    ret
    mov a, p
    mov.io 0x1a, a
    ret
    mov a, p
    mov.io 0x1b, a
    ret
    mov a, p
    mov.io 0x1c, a
    ret
    mov a, p
    mov.io 0x1d, a
    ret
    mov a, p
    mov.io 0x1e, a
    ret
    mov a, p
    mov.io 0x1f, a
    ret
    .ifgt PADAUK_IO_SPACE - 32
    mov a, p
    mov.io 0x20, a
    ret
    mov a, p
    mov.io 0x21, a
    ret
    mov a, p
    mov.io 0x22, a
    ret
    mov a, p
    mov.io 0x23, a
    ret
    mov a, p
    mov.io 0x24, a
    ret
    mov a, p
    mov.io 0x25, a
    ret
    mov a, p
    mov.io 0x26, a
    ret
    mov a, p
    mov.io 0x27, a
    ret
    mov a, p
    mov.io 0x28, a
    ret
    mov a, p
    mov.io 0x29, a
    ret
    mov a, p
    mov.io 0x2a, a
    ret
    mov a, p
    mov.io 0x2b, a
    ret
    mov a, p
    mov.io 0x2c, a
    ret
    mov a, p
    mov.io 0x2d, a
    ret
    mov a, p
    mov.io 0x2e, a
    ret
    mov a, p
    mov.io 0x2f, a
    ret
    mov a, p
    mov.io 0x30, a
    ret
    mov a, p
    mov.io 0x31, a
    ret
    mov a, p
    mov.io 0x32, a
    ret
    mov a, p
    mov.io 0x33, a
    ret
    mov a, p
    mov.io 0x34, a
    ret
    mov a, p
    mov.io 0x35, a
    ret
    mov a, p
    mov.io 0x36, a
    ret
    mov a, p
    mov.io 0x37, a
    ret
    mov a, p
    mov.io 0x38, a
    ret
    mov a, p
    mov.io 0x39, a
    ret
    mov a, p
    mov.io 0x3a, a
    ret
    mov a, p
    mov.io 0x3b, a
    ret
    mov a, p
    mov.io 0x3c, a
    ret
    mov a, p
    mov.io 0x3d, a
    ret
    mov a, p
    mov.io 0x3e, a
    ret
    mov a, p
    mov.io 0x3f, a
    ret
    .endif
    .else
    ; 0x40-0x7f: bit 6 cleared, the address times 3 and 1, for pcadd; then the value into p
    t1sn p, #6
    goto 15001$
    set0 p, #6
    mov a, p
    add a, p
    add a, p
    add a, #1
    push af
    mov.io a, sp
    add a, #-12
    mov p, a
    idxm a, p
    mov p, a
    pop af
    pcadd a
    mov a, p
    mov.io 0x40, a
    ret
    mov a, p
    mov.io 0x41, a
    ret
    mov a, p
    mov.io 0x42, a
    ret
    mov a, p
    mov.io 0x43, a
    ret
    mov a, p
    mov.io 0x44, a
    ret
    mov a, p
    mov.io 0x45, a
    ret
    mov a, p
    mov.io 0x46, a
    ret
    mov a, p
    mov.io 0x47, a
    ret
    mov a, p
    mov.io 0x48, a
    ret
    mov a, p
    mov.io 0x49, a
    ret
    mov a, p
    mov.io 0x4a, a
    ret
    mov a, p
    mov.io 0x4b, a
    ret
    mov a, p
    mov.io 0x4c, a
    ret
    mov a, p
    mov.io 0x4d, a
    ret
    mov a, p
    mov.io 0x4e, a
    ret
    mov a, p
    mov.io 0x4f, a
    ret
    mov a, p
    mov.io 0x50, a
    ret
    mov a, p
    mov.io 0x51, a
    ret
    mov a, p
    mov.io 0x52, a
    ret
    mov a, p
    mov.io 0x53, a
    ret
    mov a, p
    mov.io 0x54, a
    ret
    mov a, p
    mov.io 0x55, a
    ret
    mov a, p
    mov.io 0x56, a
    ret
    mov a, p
    mov.io 0x57, a
    ret
    mov a, p
    mov.io 0x58, a
    ret
    mov a, p
    mov.io 0x59, a
    ret
    mov a, p
    mov.io 0x5a, a
    ret
    mov a, p
    mov.io 0x5b, a
    ret
    mov a, p
    mov.io 0x5c, a
    ret
    mov a, p
    mov.io 0x5d, a
    ret
    mov a, p
    mov.io 0x5e, a
    ret
    mov a, p
    mov.io 0x5f, a
    ret
    mov a, p
    mov.io 0x60, a
    ret
    mov a, p
    mov.io 0x61, a
    ret
    mov a, p
    mov.io 0x62, a
    ret
    mov a, p
    mov.io 0x63, a
    ret
    mov a, p
    mov.io 0x64, a
    ret
    mov a, p
    mov.io 0x65, a
    ret
    mov a, p
    mov.io 0x66, a
    ret
    mov a, p
    mov.io 0x67, a
    ret
    mov a, p
    mov.io 0x68, a
    ret
    mov a, p
    mov.io 0x69, a
    ret
    mov a, p
    mov.io 0x6a, a
    ret
    mov a, p
    mov.io 0x6b, a
    ret
    mov a, p
    mov.io 0x6c, a
    ret
    mov a, p
    mov.io 0x6d, a
    ret
    mov a, p
    mov.io 0x6e, a
    ret
    mov a, p
    mov.io 0x6f, a
    ret
    mov a, p
    mov.io 0x70, a
    ret
    mov a, p
    mov.io 0x71, a
    ret
    mov a, p
    mov.io 0x72, a
    ret
    mov a, p
    mov.io 0x73, a
    ret
    mov a, p
    mov.io 0x74, a
    ret
    mov a, p
    mov.io 0x75, a
    ret
    mov a, p
    mov.io 0x76, a
    ret
    mov a, p
    mov.io 0x77, a
    ret
    mov a, p
    mov.io 0x78, a
    ret
    mov a, p
    mov.io 0x79, a
    ret
    mov a, p
    mov.io 0x7a, a
    ret
    mov a, p
    mov.io 0x7b, a
    ret
    mov a, p
    mov.io 0x7c, a
    ret
    mov a, p
    mov.io 0x7d, a
    ret
    mov a, p
    mov.io 0x7e, a
    ret
    mov a, p
    mov.io 0x7f, a
    ret
    ; 0x00-0x3f
15001$:
    mov a, p
    add a, p
    add a, p
    add a, #1
    push af
    mov.io a, sp
    add a, #-12
    mov p, a
    idxm a, p
    mov p, a
    pop af
    pcadd a
    mov a, p
    mov.io 0x00, a
    ret
    mov a, p
    mov.io 0x01, a
    ret
    mov a, p
    mov.io 0x02, a
    ret
    mov a, p
    mov.io 0x03, a
    ret
    mov a, p
    mov.io 0x04, a
    ret
    mov a, p
    mov.io 0x05, a
    ret
    mov a, p
    mov.io 0x06, a
    ret
    mov a, p
    mov.io 0x07, a
    ret
    mov a, p
    mov.io 0x08, a
    ret
    mov a, p
    mov.io 0x09, a
    ret
    mov a, p
    mov.io 0x0a, a
    ret
    mov a, p
    mov.io 0x0b, a
    ret
    mov a, p
    mov.io 0x0c, a
    ret
    mov a, p
    mov.io 0x0d, a
    ret
    mov a, p
    mov.io 0x0e, a
    ret
    mov a, p
    mov.io 0x0f, a
    ret
    mov a, p
    mov.io 0x10, a
    ret
    mov a, p
    mov.io 0x11, a
    ret
    mov a, p
    mov.io 0x12, a
    ret
    mov a, p
    mov.io 0x13, a
    ret
    mov a, p
    mov.io 0x14, a
    ret
    mov a, p
    mov.io 0x15, a
    ret
    mov a, p
    mov.io 0x16, a
    ret
    mov a, p
    mov.io 0x17, a
    ret
    mov a, p
    mov.io 0x18, a
    ret
    mov a, p
    mov.io 0x19, a
    ret
    mov a, p
    mov.io 0x1a, a
    ret
    mov a, p
    mov.io 0x1b, a
    ret
    mov a, p
    mov.io 0x1c, a
    ret
    mov a, p
    mov.io 0x1d, a
    ret
    mov a, p
    mov.io 0x1e, a
    ret
    mov a, p
    mov.io 0x1f, a
    ret
    mov a, p
    mov.io 0x20, a
    ret
    mov a, p
    mov.io 0x21, a
    ret
    mov a, p
    mov.io 0x22, a
    ret
    mov a, p
    mov.io 0x23, a
    ret
    mov a, p
    mov.io 0x24, a
    ret
    mov a, p
    mov.io 0x25, a
    ret
    mov a, p
    mov.io 0x26, a
    ret
    mov a, p
    mov.io 0x27, a
    ret
    mov a, p
    mov.io 0x28, a
    ret
    mov a, p
    mov.io 0x29, a
    ret
    mov a, p
    mov.io 0x2a, a
    ret
    mov a, p
    mov.io 0x2b, a
    ret
    mov a, p
    mov.io 0x2c, a
    ret
    mov a, p
    mov.io 0x2d, a
    ret
    mov a, p
    mov.io 0x2e, a
    ret
    mov a, p
    mov.io 0x2f, a
    ret
    mov a, p
    mov.io 0x30, a
    ret
    mov a, p
    mov.io 0x31, a
    ret
    mov a, p
    mov.io 0x32, a
    ret
    mov a, p
    mov.io 0x33, a
    ret
    mov a, p
    mov.io 0x34, a
    ret
    mov a, p
    mov.io 0x35, a
    ret
    mov a, p
    mov.io 0x36, a
    ret
    mov a, p
    mov.io 0x37, a
    ret
    mov a, p
    mov.io 0x38, a
    ret
    mov a, p
    mov.io 0x39, a
    ret
    mov a, p
    mov.io 0x3a, a
    ret
    mov a, p
    mov.io 0x3b, a
    ret
    mov a, p
    mov.io 0x3c, a
    ret
    mov a, p
    mov.io 0x3d, a
    ret
    mov a, p
    mov.io 0x3e, a
    ret
    mov a, p
    mov.io 0x3f, a
    ret
    .endif
