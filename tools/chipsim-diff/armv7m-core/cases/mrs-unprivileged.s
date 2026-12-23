@ MRS from unprivileged Thread mode, on the main stack then on the process stack: each special register set first
@ (kept from Renode: MSP and CONTROL read, PSP and the masks read as 0).
    movw r0, #0xc010
    movt r0, #0x2000
    msr psp, r0
    movs r0, #0x60
    msr basepri, r0
    movs r0, #1
    msr faultmask, r0
    msr primask, r0
    movs r0, #1
    msr control, r0
    isb
    mrs r1, msp
    mrs r2, psp
    mrs r3, primask
    mrs r4, basepri
    mrs r5, basepri_max
    mrs r6, faultmask
    mrs r7, control
    movs r1, #0
    movs r2, #0
    movs r3, #0
    movs r4, #0
    movs r5, #0
    movs r6, #0
    movs r7, #0
    svc #0
