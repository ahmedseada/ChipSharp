@ steps 60
@ WFE: the event register from SEV, then from an interrupt made pending (not enabled) with SCR.SEVONPEND set, then
@ with a pending interrupt PRIMASK masks (kept from Renode: WFE sleeps on, only the event register or an exception
@ the NVIC can take wakes it).
    sev
    wfe
    movw r0, #0xed10
    movt r0, #0xe000
    movs r1, #0x10
    str r1, [r0]
    movw r2, #0xe200
    movt r2, #0xe000
    movs r3, #1
    str r3, [r2]
    nop
    wfe
    nop
    wfe
    movs r1, #0
    str r1, [r0]
    movs r3, #2
    str r3, [r2]
    nop
    wfe
    nop
