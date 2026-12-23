@ m4f only
@ steps 200
@ CPACR: CP10 privileged access (01, CP11 01), run unprivileged; each FPU instruction is NOCP but VMRS and VMSR
    movw r0, #0xed24
    movt r0, #0xe000
    mov r1, #0x70000
    str r1, [r0]
    movw r0, #0xed88
    movt r0, #0xe000
    movw r1, #0x0
    movt r1, #0x50
    str r1, [r0]
    dsb
    isb
    movw r4, #0x100
    movt r4, #0x2000
    movs r5, #0
    movs r0, #1
    msr control, r0
    isb
    .inst.w 0xee300a81 @ vadd.f32 s0, s1, s2
    nop
    vldr s0, [r4]
    nop
    .inst.w 0xed940b00 @ vldr d0, [r4]
    nop
    vmrs r0, fpscr
    nop
    vmsr fpscr, r5
    nop
    vmov r0, s0
    nop
    vmov.f32 s0, s1
    nop
    nop
    nop
    .inst.w 0xec510b10 @ vmov r0, r1, d0
    nop
    vpush {s0}
    nop
    vpop {s0}
    nop
