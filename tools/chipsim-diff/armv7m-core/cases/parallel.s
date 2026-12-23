@ The parallel additions and subtractions, each with operands whose lanes carry, borrow and saturate: the result,
@ then SEL (which shows the GE bits) and MRS APSR
    movw r0, #0xff10
    movt r0, #0x7fff
    movw r1, #0x5882
    movt r1, #0x924c
    movw r4, #0x2211
    movt r4, #0x4433
    movw r5, #0x6655
    movt r5, #0x8877
    .inst.w 0xfa80f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    mrs r6, apsr
    .inst.w 0xfa80f211
    .inst.w 0xfa80f221
    .inst.w 0xfa80f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    mrs r6, apsr
    .inst.w 0xfa80f251
    .inst.w 0xfa80f261
    .inst.w 0xfa90f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    mrs r6, apsr
    .inst.w 0xfa90f211
    .inst.w 0xfa90f221
    .inst.w 0xfa90f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    mrs r6, apsr
    .inst.w 0xfa90f251
    .inst.w 0xfa90f261
    .inst.w 0xfaa0f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    mrs r6, apsr
    .inst.w 0xfaa0f211
    .inst.w 0xfaa0f221
    .inst.w 0xfaa0f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    mrs r6, apsr
    .inst.w 0xfaa0f251
    .inst.w 0xfaa0f261
    .inst.w 0xfac0f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    mrs r6, apsr
    .inst.w 0xfac0f211
    .inst.w 0xfac0f221
    .inst.w 0xfac0f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    mrs r6, apsr
    .inst.w 0xfac0f251
    .inst.w 0xfac0f261
    .inst.w 0xfad0f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    mrs r6, apsr
    .inst.w 0xfad0f211
    .inst.w 0xfad0f221
    .inst.w 0xfad0f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    mrs r6, apsr
    .inst.w 0xfad0f251
    .inst.w 0xfad0f261
    .inst.w 0xfae0f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    mrs r6, apsr
    .inst.w 0xfae0f211
    .inst.w 0xfae0f221
    .inst.w 0xfae0f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    mrs r6, apsr
    .inst.w 0xfae0f251
    .inst.w 0xfae0f261
