; ChipSharp runtime for Padauk PDK14 chips: Interrupts.Off and Interrupts.Restore. The PDK14 has one switch for every
; interrupt (disgint, engint) and no register that says how it is: the runtime's functions end a disgint with
; chipsharp_pdk14_interrupts_back (pdk14_interrupt.s), which turns interrupts on again unless
; chipsharp_pdk14_in_interrupt says the handler runs. Off sets that byte too, so that they stay off until Restore, and
; returns what it was: 0 when interrupts were on (Main), 1 when they were off already (the handler, or an Off before).
;
;   chipsharp_i32 ChipSharp_Runtime_InterruptsOff(void) __reentrant
;   void ChipSharp_Runtime_InterruptsRestore(chipsharp_i32 state) __reentrant
;
; Off's result goes where SDCC wants a C# int (pdk14_arguments.s): to the address the caller pushes last, at SP - 4 (SP
; - 6 once A is pushed), its 4 bytes low byte first. Restore's state is its parameter, its low byte at SP - 6.
;
; Sources: PFS154 datasheet V1.07, 5.7 (the interrupt controller: engint, disgint).

    .module padauk_interrupts
    .globl _ChipSharp_Runtime_InterruptsOff
    .globl _ChipSharp_Runtime_InterruptsRestore
    .globl _chipsharp_pdk14_in_interrupt

    .area CODE
_ChipSharp_Runtime_InterruptsOff::
    disgint
    mov a, _chipsharp_pdk14_in_interrupt
    push af
    mov a, #1
    mov _chipsharp_pdk14_in_interrupt, a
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

_ChipSharp_Runtime_InterruptsRestore::
    mov.io a, sp
    add a, #-6
    mov p, a
    idxm a, p
    ceqsn a, #0
    ret
    clear _chipsharp_pdk14_in_interrupt
    engint
    ret
