; ChipSharp runtime for Padauk chips: ChipSharp.Hardware.ConsolePort, the console's pin as raw bytes. The console
; only sends (a pin driven bit by bit, padauk_console.s; nothing receives: the target's "consoleInput" is false), as the
; ATtiny85's: Write sends the bytes as they are, each gone when it returns, and Read finds nothing. A program that calls
; these owns the pin, and the runtime sends nothing of its own there: no 'U' before the first byte either (a program that
; wants easypdkprog's run mode to connect sends its own). The runtime's failures write nothing on any Padauk chip.
;
;   ChipSharp_Runtime_ConsolePortOpen       the pin high (the line idle), an output, as before the first write
;   ChipSharp_Runtime_ConsolePortWrite      the bytes, bit by bit, as they are (in RAM or in program memory)
;   ChipSharp_Runtime_ConsolePortRead       0: no byte ever arrives
;   ChipSharp_Runtime_ConsolePortAvailable  0
;   ChipSharp_Runtime_ConsolePortFlush      nothing to wait for: each byte has gone when Write returns
;   ChipSharp_Runtime_ConsolePortConnected  1: the pin cannot tell whether anything listens
;   chipsharp_console_write                 the hardware contract's: count bytes from an address (RAM or program
;                                           memory), each as it is, after Console.Write's start (the 'U'); here, with
;                                           ConsolePort.Write's loop, as Console.Write's text goes out through
;                                           padauk_console_text.s and a program that writes text takes none of this
;   padauk_console_bytes                    their loop: what is left to send stays where the caller put it (reentrant:
;                                           a handler that writes meanwhile has its own), each byte taken from it with
;                                           interrupts off and padauk_console.s's two bytes of RAM
;
; All but Flush are reentrant (chipsharp_hardware.h): their parameters on the stack, and an int's result at the address
; the caller pushes last (pdk14_arguments.s).

    .module padauk_console_port
    .globl _ChipSharp_Runtime_ConsolePortOpen
    .globl _ChipSharp_Runtime_ConsolePortWrite
    .globl _ChipSharp_Runtime_ConsolePortRead
    .globl _ChipSharp_Runtime_ConsolePortAvailable
    .globl _ChipSharp_Runtime_ConsolePortFlush
    .globl _ChipSharp_Runtime_ConsolePortConnected
    .globl _chipsharp_console_write
    .globl _padauk_console_bytes
    .globl _padauk_console_line
    .globl _padauk_console_start
    .globl _padauk_console_read
    .globl _padauk_console_byte
    .globl _padauk_console_bits
    .globl _padauk_console_count
    .globl _chipsharp_pdk14_interrupts_back
    .include "padauk_io.inc"

    .area CODE
_ChipSharp_Runtime_ConsolePortOpen::
    goto _padauk_console_line

; ConsolePortWrite(const chipsharp_u8 *data, chipsharp_i32 count): at the start SP - 3 and SP - 4 hold data (high,
; low), SP - 5 to SP - 8 count (its high byte first). A count of 0 or less sends nothing; else its low 16 bits go where
; chipsharp_console_write has its count (SP - 6, SP - 5), over the bytes they need not keep, and padauk_console_bytes
; does the rest as it does that function's.
_ChipSharp_Runtime_ConsolePortWrite::
    mov.io a, sp
    add a, #-5
    mov p, a
    idxm a, p
    and a, #0x80
    ceqsn a, #0
    ret
    call _padauk_console_line
    mov.io a, sp
    add a, #-8
    mov p, a
    idxm a, p
    inc p
    inc p
    idxm p, a
    dec p
    idxm a, p
    inc p
    inc p
    idxm p, a
    goto _padauk_console_bytes

_ChipSharp_Runtime_ConsolePortFlush::
    ret

_ChipSharp_Runtime_ConsolePortConnected::
    mov a, #1
    goto result
_ChipSharp_Runtime_ConsolePortRead::
_ChipSharp_Runtime_ConsolePortAvailable::
    mov a, #0
; A, as a C# int, at the result's address (SP - 4: its low byte; RAM's addresses have no high byte)
result:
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

; chipsharp_console_write(const char *bytes, chipsharp_count count), reentrant: at the start SP - 3 and SP - 4 hold
; bytes (high, low), SP - 5 and SP - 6 count (high, low). Each byte is taken with interrupts off: the count less one and
; the address plus one written back where they are, the byte read, then sent (which turns interrupts back on). The
; carries go from byte to byte in the flag C, which inc and dec change and mov and idxm do not.
_chipsharp_console_write::
    call _padauk_console_start
_padauk_console_bytes::
    disgint
    mov.io a, sp
    add a, #-6
    mov p, a
    idxm a, p                       ; count, its low byte
    mov _padauk_console_bits, a
    inc p
    idxm a, p                       ; its high byte
    or a, _padauk_console_bits
    .if PDK_CORE - 13
    cneqsn a, #0
    goto _chipsharp_pdk14_interrupts_back
    .else
    ceqsn a, #0
    goto 13001$
    goto _chipsharp_pdk14_interrupts_back
13001$:
    .endif
    mov a, _padauk_console_bits
    sub a, #1
    mov _padauk_console_bits, a
    idxm a, p
    subc a
    idxm p, a
    dec p
    mov a, _padauk_console_bits
    idxm p, a                       ; count - 1
    inc p
    inc p
    idxm a, p
    mov _padauk_console_bits, a      ; the address, its low byte
    inc p
    idxm a, p
    mov _padauk_console_count, a     ; its high byte
    mov a, _padauk_console_bits
    add a, #1
    mov a, _padauk_console_count
    addc a
    idxm p, a
    dec p
    mov a, _padauk_console_bits
    add a, #1
    idxm p, a                       ; the address + 1
    mov a, _padauk_console_bits
    mov p, a
    mov a, _padauk_console_count
    call _padauk_console_read
    call _padauk_console_byte
    goto _padauk_console_bytes
