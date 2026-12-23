@ MSR APSR with each mask, and MRS of each xPSR view: the flags and the GE bits written and read back (SEL shows GE)
    movw r0, #0
    movt r0, #0xf80f
    msr apsr_nzcvq, r0
    mrs r1, apsr
    mrs r2, xpsr
    mrs r3, iapsr
    movs r0, #0
    msr apsr_nzcvq, r0
    mrs r1, apsr
    movw r0, #0
    movt r0, #0xa805
    .inst.w 0xf3808400
    mrs r1, apsr
    mrs r2, eapsr
    mrs r3, epsr
    movw r0, #0
    movt r0, #0x500a
    .inst.w 0xf3808c00
    mrs r1, apsr
    mrs r2, ipsr
    mrs r3, iepsr
    movw r4, #0x2211
    movt r4, #0x4433
    movw r5, #0x6655
    movt r5, #0x8877
    .inst.w 0xfaa4f085
    movw r0, #0
    movt r0, #0x0003
    .inst.w 0xf3808400
    .inst.w 0xfaa4f085
    mrs r1, apsr
    movs r0, #0x5a
    msr basepri, r0
    mrs r1, basepri
    movs r0, #0x40
    msr basepri_max, r0
    mrs r1, basepri
    movs r0, #0x80
    msr basepri_max, r0
    mrs r1, basepri
    movs r0, #0
    msr basepri, r0
    movs r0, #1
    msr faultmask, r0
    mrs r1, faultmask
    msr primask, r0
    mrs r2, primask
    movs r0, #0
    msr faultmask, r0
    msr primask, r0
    movs r0, #6
    msr control, r0
    mrs r1, control
    movs r0, #0
    msr control, r0
    mrs r1, control
