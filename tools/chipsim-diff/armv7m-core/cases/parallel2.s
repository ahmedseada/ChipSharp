@ The parallel additions and subtractions on operands whose lanes give different GE bits: the result, then SEL
    movw r4, #0x2211
    movt r4, #0x4433
    movw r5, #0x6655
    movt r5, #0x8877
    movw r0, #0x1
    movt r0, #0x8000
    movw r1, #0x1
    movt r1, #0x1
    .inst.w 0xfa80f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfa80f211
    .inst.w 0xfa80f221
    .inst.w 0xfa80f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfa80f251
    .inst.w 0xfa80f261
    .inst.w 0xfa90f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfa90f211
    .inst.w 0xfa90f221
    .inst.w 0xfa90f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfa90f251
    .inst.w 0xfa90f261
    .inst.w 0xfaa0f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfaa0f211
    .inst.w 0xfaa0f221
    .inst.w 0xfaa0f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfaa0f251
    .inst.w 0xfaa0f261
    .inst.w 0xfac0f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfac0f211
    .inst.w 0xfac0f221
    .inst.w 0xfac0f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfac0f251
    .inst.w 0xfac0f261
    .inst.w 0xfad0f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfad0f211
    .inst.w 0xfad0f221
    .inst.w 0xfad0f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfad0f251
    .inst.w 0xfad0f261
    .inst.w 0xfae0f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfae0f211
    .inst.w 0xfae0f221
    .inst.w 0xfae0f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfae0f251
    .inst.w 0xfae0f261
    movw r0, #0x1
    movt r0, #0xffff
    movw r1, #0x1
    movt r1, #0x1
    .inst.w 0xfa80f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfa80f211
    .inst.w 0xfa80f221
    .inst.w 0xfa80f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfa80f251
    .inst.w 0xfa80f261
    .inst.w 0xfa90f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfa90f211
    .inst.w 0xfa90f221
    .inst.w 0xfa90f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfa90f251
    .inst.w 0xfa90f261
    .inst.w 0xfaa0f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfaa0f211
    .inst.w 0xfaa0f221
    .inst.w 0xfaa0f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfaa0f251
    .inst.w 0xfaa0f261
    .inst.w 0xfac0f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfac0f211
    .inst.w 0xfac0f221
    .inst.w 0xfac0f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfac0f251
    .inst.w 0xfac0f261
    .inst.w 0xfad0f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfad0f211
    .inst.w 0xfad0f221
    .inst.w 0xfad0f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfad0f251
    .inst.w 0xfad0f261
    .inst.w 0xfae0f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfae0f211
    .inst.w 0xfae0f221
    .inst.w 0xfae0f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfae0f251
    .inst.w 0xfae0f261
    movw r0, #0x7fff
    movt r0, #0x1
    movw r1, #0x8001
    movt r1, #0x8000
    .inst.w 0xfa80f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfa80f211
    .inst.w 0xfa80f221
    .inst.w 0xfa80f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfa80f251
    .inst.w 0xfa80f261
    .inst.w 0xfa90f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfa90f211
    .inst.w 0xfa90f221
    .inst.w 0xfa90f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfa90f251
    .inst.w 0xfa90f261
    .inst.w 0xfaa0f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfaa0f211
    .inst.w 0xfaa0f221
    .inst.w 0xfaa0f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfaa0f251
    .inst.w 0xfaa0f261
    .inst.w 0xfac0f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfac0f211
    .inst.w 0xfac0f221
    .inst.w 0xfac0f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfac0f251
    .inst.w 0xfac0f261
    .inst.w 0xfad0f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfad0f211
    .inst.w 0xfad0f221
    .inst.w 0xfad0f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfad0f251
    .inst.w 0xfad0f261
    .inst.w 0xfae0f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfae0f211
    .inst.w 0xfae0f221
    .inst.w 0xfae0f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfae0f251
    .inst.w 0xfae0f261
    movw r0, #0xff01
    movt r0, #0x7f80
    movw r1, #0x180
    movt r1, #0x80ff
    .inst.w 0xfa80f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfa80f211
    .inst.w 0xfa80f221
    .inst.w 0xfa80f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfa80f251
    .inst.w 0xfa80f261
    .inst.w 0xfa90f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfa90f211
    .inst.w 0xfa90f221
    .inst.w 0xfa90f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfa90f251
    .inst.w 0xfa90f261
    .inst.w 0xfaa0f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfaa0f211
    .inst.w 0xfaa0f221
    .inst.w 0xfaa0f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfaa0f251
    .inst.w 0xfaa0f261
    .inst.w 0xfac0f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfac0f211
    .inst.w 0xfac0f221
    .inst.w 0xfac0f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfac0f251
    .inst.w 0xfac0f261
    .inst.w 0xfad0f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfad0f211
    .inst.w 0xfad0f221
    .inst.w 0xfad0f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfad0f251
    .inst.w 0xfad0f261
    .inst.w 0xfae0f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfae0f211
    .inst.w 0xfae0f221
    .inst.w 0xfae0f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfae0f251
    .inst.w 0xfae0f261
    movw r0, #0x7c45
    movt r0, #0x9f76
    movw r1, #0xd839
    movt r1, #0x4164
    .inst.w 0xfa80f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfa80f211
    .inst.w 0xfa80f221
    .inst.w 0xfa80f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfa80f251
    .inst.w 0xfa80f261
    .inst.w 0xfa90f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfa90f211
    .inst.w 0xfa90f221
    .inst.w 0xfa90f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfa90f251
    .inst.w 0xfa90f261
    .inst.w 0xfaa0f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfaa0f211
    .inst.w 0xfaa0f221
    .inst.w 0xfaa0f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfaa0f251
    .inst.w 0xfaa0f261
    .inst.w 0xfac0f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfac0f211
    .inst.w 0xfac0f221
    .inst.w 0xfac0f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfac0f251
    .inst.w 0xfac0f261
    .inst.w 0xfad0f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfad0f211
    .inst.w 0xfad0f221
    .inst.w 0xfad0f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfad0f251
    .inst.w 0xfad0f261
    .inst.w 0xfae0f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfae0f211
    .inst.w 0xfae0f221
    .inst.w 0xfae0f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfae0f251
    .inst.w 0xfae0f261
    movw r0, #0xc099
    movt r0, #0xbde5
    movw r1, #0xfbbc
    movt r1, #0x5bc8
    .inst.w 0xfa80f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfa80f211
    .inst.w 0xfa80f221
    .inst.w 0xfa80f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfa80f251
    .inst.w 0xfa80f261
    .inst.w 0xfa90f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfa90f211
    .inst.w 0xfa90f221
    .inst.w 0xfa90f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfa90f251
    .inst.w 0xfa90f261
    .inst.w 0xfaa0f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfaa0f211
    .inst.w 0xfaa0f221
    .inst.w 0xfaa0f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfaa0f251
    .inst.w 0xfaa0f261
    .inst.w 0xfac0f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfac0f211
    .inst.w 0xfac0f221
    .inst.w 0xfac0f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfac0f251
    .inst.w 0xfac0f261
    .inst.w 0xfad0f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfad0f211
    .inst.w 0xfad0f221
    .inst.w 0xfad0f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfad0f251
    .inst.w 0xfad0f261
    .inst.w 0xfae0f201
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfae0f211
    .inst.w 0xfae0f221
    .inst.w 0xfae0f241
    .inst.w 0xfaa4f385 @ sel r3, r4, r5
    .inst.w 0xfae0f251
    .inst.w 0xfae0f261
