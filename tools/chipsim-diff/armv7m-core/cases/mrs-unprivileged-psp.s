@ MRS from unprivileged Thread mode on the process stack: each special register set first.
    movw r0, #0xc010
    movt r0, #0x2000
    msr psp, r0
    movs r0, #0x60
    msr basepri, r0
    movs r0, #3
    msr control, r0
    isb
    mrs r1, msp
    mrs r2, psp
    mrs r3, primask
    mrs r4, basepri
    mrs r5, basepri_max
    mrs r6, faultmask
    mrs r7, control
    mov r8, sp
