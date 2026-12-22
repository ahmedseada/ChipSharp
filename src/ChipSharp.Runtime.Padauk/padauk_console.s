; ChipSharp runtime for Padauk chips: the console. The chips have no UART, so Console.Write's text is sent bit by
; bit on a pin (the target's "consoleTx": PA7 on every Padauk board, the Easy PDK programmer's line to its UART), 8N1
; at the board's speed ("consoleTx.baud": 57600 baud at 2 MHz, 115200 at 8 MHz), as a USB-UART adapter, or
; easypdkprog's run mode, reads it. Each bit goes on the pin with swapc, which moves the carry to the pin's bit in one
; cycle, and lasts a whole number of the system clock's cycles (padauk_console.inc, which the runtime writes for
; the target): 69 at 8 MHz and 115200 baud (115942 baud, 0.6% fast), 35 at 2 MHz and 57600 (57143,
; 0.8% slow). Interrupts are off from the start bit to the end of the stop bit, so that no handler stretches a bit; a
; handler that comes meanwhile runs once the byte has gone (87 us at 115200 baud, 174 at 57600).
;
; The PDK13 (the PMS150C) has no swapc: a bit goes on its pin by two skips (t0sn on the carry, then set0 or set1), 6
; cycles whichever the bit is, its edge the fourth. The instructions around the wait take 10 cycles there, not 5
; (padauk_console.inc's loops are counted for that, from the target's "pdk.core": 14 cycles of a bit are not the wait's,
; not 9, so a bit is 17 cycles at least), and the start and stop bits take 2 and 3 more, so that every bit is as long.
;
; Before its first byte the console sends a 'U' (0x55) by itself, the line idle (high) for PADAUK_CONSOLE_IDLE bits
; before it and after it: easypdkprog's run mode (`easypdkprog start`), and the owner's PdkSharp board, wait for the
; program's first character and time its bits to find the speed, then show what comes after it ("Connected @115200
; baud"). A 'U''s ten bits alternate, the easiest to time. So a program writes its text, and the programmer connects,
; without the program knowing of either.
;
;   padauk_console_put       A: a byte, sent (the console started first: the pin, the 'U')
;   padauk_console_byte      A: a byte, sent: the start bit, its 8 bits from bit 0, the stop bit
;   padauk_console_start     Console.Write's start, the first time: the pin high (the line idle), an output, then the
;                            'U' and the line idle again
;   padauk_console_line      ConsolePort's: the pin high, an output, the line idle; no 'U' (ConsolePort's bytes are the
;                            program's own, as they are)
;   padauk_console_read      A: the byte at an address, p its low byte and A its high: in RAM, or in program memory
;                            when bit 15 is set (SDCC's generic pointer: the address of a word, a ret k, there)
;   padauk_console_bits, padauk_console_count   its 2 bytes of RAM, which padauk_console_port.s uses too, with
;                            interrupts off
;
; Its pin is the console's from the first byte on: a program that writes to the console uses PA7 for nothing else (the
; runtime does not check it: a pin's functions stay as they are in every program). RAM of its own: 3 bytes. The
; hardware contract's chipsharp_console_write is in padauk_console_port.s, with ConsolePort: Console.Write's text
; goes out through padauk_console_text.s.
;
; Sources: PFS154 datasheet V1.07, 7.5 (swapc IO.n: the carry to an output pin's bit), 7.8 (the instructions' cycles:
; 2 for goto, call, idxm, pcadd, ret and a skip that skips, 1 for the others), 6.11 and 6.12 (PA, PAC); the same on
; every Padauk chip (each datasheet's section 7; the port's registers at the addresses of its target file:
; padauk_console.inc). easypdkprog's run mode and the 'U': free-pdk's easy-pdk-programmer-software (the programmer's
; firmware times the IC's first character for the speed), and PdkSharp's README, "Run mode (step 5)". The PDK13's
; instructions: free-pdk's https://free-pdk.github.io/instruction-sets/PDK13 (no swapc; t0sn, set0 and set1 on the I/O
; space, the same cycles).

    .module padauk_console
    .globl _padauk_console_put
    .globl _padauk_console_byte
    .globl _padauk_console_start
    .globl _padauk_console_line
    .globl _padauk_console_read
    .globl _padauk_console_bits
    .globl _padauk_console_count
    .globl _chipsharp_pdk14_interrupts_back
    .include "padauk_io.inc"
    .include "padauk_console.inc"

    .area DATA
started:
    .ds 1
_padauk_console_bits::
bits:
    .ds 1
_padauk_console_count::
count:
    .ds 1

    .area CODE
_padauk_console_put::
    push af
    call _padauk_console_start
    pop af

; The byte in A, 8N1. Each edge is a bit's cycles after the one before, to the cycle: the wait (wait)
; takes the rest of each bit, its cycles counted with the instructions around it in the comments.
_padauk_console_byte::
    mov bits, a
    mov a, #8
    mov count, a
    disgint
    set0.io PADAUK_CONSOLE_DATA, #PADAUK_CONSOLE_BIT    ; the start bit's edge
    call wait                       ; the wait
    nop                             ; 1
    .if PDK_CORE - 13
    .else
    goto 13010$                     ; 2 (PDK13): the start bit as long as the others
13010$:
    .endif
    goto 00001$                     ; 2: as the loop's dzsn and goto
00001$:
    sr bits                         ; 1: the next bit, from bit 0, into the carry
    .if PDK_CORE - 13
    swapc.io PADAUK_CONSOLE_DATA, #PADAUK_CONSOLE_BIT   ; 1: on the pin, the bit's edge
    .else
    ; PDK13 (no swapc): the carry on the pin by a skip of each way, 6 cycles whichever it is, its edge the fourth
    t0sn.io 0x00, #1                ; carry 0: skips, 2; carry 1: 1
    goto 13001$                     ; carry 1: 2
    nop                             ; carry 0: 1
    set0.io PADAUK_CONSOLE_DATA, #PADAUK_CONSOLE_BIT    ; carry 0: the fourth, the bit's edge
    goto 13002$                     ; carry 0: 2
13001$:
    set1.io PADAUK_CONSOLE_DATA, #PADAUK_CONSOLE_BIT    ; carry 1: the fourth, the bit's edge
    nop                             ; carry 1: 1
    nop                             ; carry 1: 1
13002$:
    .endif
    call wait                       ; the wait
    dzsn count                      ; 1, 2 after the eighth
    goto 00001$                     ; 2
    goto 00002$                     ; 2: as the loop's goto and sr
00002$:
    .if PDK_CORE - 13
    .else
    goto 13011$                     ; 2 (PDK13): with the nop, the last bit as long as the others
13011$:
    nop                             ; 1
    .endif
    set1.io PADAUK_CONSOLE_DATA, #PADAUK_CONSOLE_BIT    ; the stop bit's edge
    call wait                       ; the stop bit lasts this and what comes before the next start bit: more than a bit
    goto _chipsharp_pdk14_interrupts_back

; The wait: a bit's cycles but the 5 of the instructions around it (sr, swapc, dzsn, goto; 10 on the PDK13: sr, the
; skips' 6, dzsn, goto), the call and return included: 2 + 1 + 3 * PADAUK_CONSOLE_LOOPS - 1 + PADAUK_CONSOLE_EXTRA + 2
wait:
    mov a, #PADAUK_CONSOLE_LOOPS
00011$:
    dzsn a
    goto 00011$
    .ifgt PADAUK_CONSOLE_EXTRA
    nop
    .endif
    .ifgt PADAUK_CONSOLE_EXTRA - 1
    nop
    .endif
    ret

; Console.Write's start, the first time: the line, a 'U' by itself, the line idle again.
_padauk_console_start::
    mov a, started
    ceqsn a, #0
    ret
    call _padauk_console_line
    mov a, #0x55
    call _padauk_console_byte
    goto idle

; ConsolePort's start, the first time: the pin high (the line idle, as a receiver's pull-up holds it), then an output,
; so that it never goes low before the first start bit; then the line idle for a while, so that a receiver that has just
; started sees it so before the first byte.
_padauk_console_line::
    mov a, started
    ceqsn a, #0
    ret
    mov a, #1
    mov started, a
    set1.io PADAUK_CONSOLE_DATA, #PADAUK_CONSOLE_BIT
    set1.io PADAUK_CONSOLE_CONTROL, #PADAUK_CONSOLE_BIT
idle:
    mov a, #PADAUK_CONSOLE_IDLE
    mov count, a
00021$:
    call wait                       ; a bit's wait, and the loop's 5 cycles: a bit, with interrupts on
    nop
    nop
    .if PDK_CORE - 13
    .else
    goto 13020$                     ; 5 more (PDK13: its wait is 5 shorter)
13020$:
    goto 13021$
13021$:
    nop
    .endif
    dzsn count
    goto 00021$
    ret

; The byte at the address p (low) and A (high): RAM's, or with bit 15 set the word's in program memory, a ret k that
; returns k: the word's address goes on the stack as a return address, and ret goes there, whose ret k returns to the
; caller of this with the byte in A.
_padauk_console_read::
    sl a
    t1sn.io 0x00, #1                ; the carry: bit 15
    goto 00030$
    sr a                            ; the word's address, its high byte
    xch a, p
    push af                         ; its low byte at SP - 2
    mov.io a, sp
    add a, #-1
    xch a, p
    idxm p, a                       ; its high byte at SP - 1
    ret
00030$:
    idxm a, p
    ret
