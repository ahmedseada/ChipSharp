; ChipSharp runtime for Padauk chips: Registers.Read, a register of the I/O space (PA 0x10, PAPH 0x12, TM2C 0x1c on
; the PFS154, ...) by its address; an address past it reads 0. A C# uint: SDCC returns its 4 bytes at the address the
; caller pushes last (SP - 4); the address is below it (SP - 8 to SP - 5). The I/O space is reached only by addresses
; in the instructions, so a table has a mov.io and a ret for each of its registers: the core's (padauk_io.inc's
; PADAUK_IO_SPACE, the target's "pdk.ioSpace"), 32 on the PDK13 (0x00-0x1f), 64 on the PDK14 (0x00-0x3f), 128 on the
; PDK15 (0x00-0x7f: 256 words, as far as pcadd reaches). An address past them is no register: the table has none, so
; that the assembler never cuts one to the core's width, another register (PADAUK_IO_MASK: its bits above the space).
;
;   chipsharp_u32 ChipSharp_Runtime_RegisterRead(chipsharp_u32 address) __reentrant
;
; Sources: PFS154 datasheet V1.07, 6 (IO registers: the I/O space, 0x00 to 0x3f on every PDK14 chip); free-pdk's
; instruction sets, https://free-pdk.github.io/instruction-sets/PDK13 (mov.io's 5-bit address), PDK14 (6 bits), PDK15
; (7 bits).

    .module padauk_register_read
    .globl _ChipSharp_Runtime_RegisterRead
    .include "padauk_io.inc"

    .area CODE
_ChipSharp_Runtime_RegisterRead::
    mov.io a, sp
    add a, #-5
    mov p, a
    idxm a, p
    ceqsn a, #0
    goto 00002$
    dec p
    idxm a, p
    ceqsn a, #0
    goto 00002$
    dec p
    idxm a, p
    ceqsn a, #0
    goto 00002$
    dec p
    idxm a, p
    mov p, a
    and a, #PADAUK_IO_MASK
    ceqsn a, #0
    goto 00002$
    mov a, p
    sl a
    add a, #1
    call 00009$
    goto 00003$
00002$:
    mov a, #0
00003$:
    push af
    mov.io a, sp
    add a, #-6
    mov p, a
    idxm a, p
    mov p, a
    pop af
    idxm p, a
    inc p
    mov a, #0
    idxm p, a
    inc p
    idxm p, a
    inc p
    idxm p, a
    ret
00009$:
    pcadd a
    mov.io a, 0x00
    ret
    mov.io a, 0x01
    ret
    mov.io a, 0x02
    ret
    mov.io a, 0x03
    ret
    mov.io a, 0x04
    ret
    mov.io a, 0x05
    ret
    mov.io a, 0x06
    ret
    mov.io a, 0x07
    ret
    mov.io a, 0x08
    ret
    mov.io a, 0x09
    ret
    mov.io a, 0x0a
    ret
    mov.io a, 0x0b
    ret
    mov.io a, 0x0c
    ret
    mov.io a, 0x0d
    ret
    mov.io a, 0x0e
    ret
    mov.io a, 0x0f
    ret
    mov.io a, 0x10
    ret
    mov.io a, 0x11
    ret
    mov.io a, 0x12
    ret
    mov.io a, 0x13
    ret
    mov.io a, 0x14
    ret
    mov.io a, 0x15
    ret
    mov.io a, 0x16
    ret
    mov.io a, 0x17
    ret
    mov.io a, 0x18
    ret
    mov.io a, 0x19
    ret
    mov.io a, 0x1a
    ret
    mov.io a, 0x1b
    ret
    mov.io a, 0x1c
    ret
    mov.io a, 0x1d
    ret
    mov.io a, 0x1e
    ret
    mov.io a, 0x1f
    ret
    .ifgt PADAUK_IO_SPACE - 32
    mov.io a, 0x20
    ret
    mov.io a, 0x21
    ret
    mov.io a, 0x22
    ret
    mov.io a, 0x23
    ret
    mov.io a, 0x24
    ret
    mov.io a, 0x25
    ret
    mov.io a, 0x26
    ret
    mov.io a, 0x27
    ret
    mov.io a, 0x28
    ret
    mov.io a, 0x29
    ret
    mov.io a, 0x2a
    ret
    mov.io a, 0x2b
    ret
    mov.io a, 0x2c
    ret
    mov.io a, 0x2d
    ret
    mov.io a, 0x2e
    ret
    mov.io a, 0x2f
    ret
    mov.io a, 0x30
    ret
    mov.io a, 0x31
    ret
    mov.io a, 0x32
    ret
    mov.io a, 0x33
    ret
    mov.io a, 0x34
    ret
    mov.io a, 0x35
    ret
    mov.io a, 0x36
    ret
    mov.io a, 0x37
    ret
    mov.io a, 0x38
    ret
    mov.io a, 0x39
    ret
    mov.io a, 0x3a
    ret
    mov.io a, 0x3b
    ret
    mov.io a, 0x3c
    ret
    mov.io a, 0x3d
    ret
    mov.io a, 0x3e
    ret
    mov.io a, 0x3f
    ret
    .endif
    .ifgt PADAUK_IO_SPACE - 64
    mov.io a, 0x40
    ret
    mov.io a, 0x41
    ret
    mov.io a, 0x42
    ret
    mov.io a, 0x43
    ret
    mov.io a, 0x44
    ret
    mov.io a, 0x45
    ret
    mov.io a, 0x46
    ret
    mov.io a, 0x47
    ret
    mov.io a, 0x48
    ret
    mov.io a, 0x49
    ret
    mov.io a, 0x4a
    ret
    mov.io a, 0x4b
    ret
    mov.io a, 0x4c
    ret
    mov.io a, 0x4d
    ret
    mov.io a, 0x4e
    ret
    mov.io a, 0x4f
    ret
    mov.io a, 0x50
    ret
    mov.io a, 0x51
    ret
    mov.io a, 0x52
    ret
    mov.io a, 0x53
    ret
    mov.io a, 0x54
    ret
    mov.io a, 0x55
    ret
    mov.io a, 0x56
    ret
    mov.io a, 0x57
    ret
    mov.io a, 0x58
    ret
    mov.io a, 0x59
    ret
    mov.io a, 0x5a
    ret
    mov.io a, 0x5b
    ret
    mov.io a, 0x5c
    ret
    mov.io a, 0x5d
    ret
    mov.io a, 0x5e
    ret
    mov.io a, 0x5f
    ret
    mov.io a, 0x60
    ret
    mov.io a, 0x61
    ret
    mov.io a, 0x62
    ret
    mov.io a, 0x63
    ret
    mov.io a, 0x64
    ret
    mov.io a, 0x65
    ret
    mov.io a, 0x66
    ret
    mov.io a, 0x67
    ret
    mov.io a, 0x68
    ret
    mov.io a, 0x69
    ret
    mov.io a, 0x6a
    ret
    mov.io a, 0x6b
    ret
    mov.io a, 0x6c
    ret
    mov.io a, 0x6d
    ret
    mov.io a, 0x6e
    ret
    mov.io a, 0x6f
    ret
    mov.io a, 0x70
    ret
    mov.io a, 0x71
    ret
    mov.io a, 0x72
    ret
    mov.io a, 0x73
    ret
    mov.io a, 0x74
    ret
    mov.io a, 0x75
    ret
    mov.io a, 0x76
    ret
    mov.io a, 0x77
    ret
    mov.io a, 0x78
    ret
    mov.io a, 0x79
    ret
    mov.io a, 0x7a
    ret
    mov.io a, 0x7b
    ret
    mov.io a, 0x7c
    ret
    mov.io a, 0x7d
    ret
    mov.io a, 0x7e
    ret
    mov.io a, 0x7f
    ret
    .endif
