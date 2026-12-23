@ Data processing with Rn 15 (kept from Renode: it reads as 0), shifted register and modified immediate.
    movw r1, #0x1234
    movt r1, #0x8765
    .inst.w 0xea0f0001 @ and.w r0, pc, r1
    .inst.w 0xea2f0001 @ bic.w r0, pc, r1
    .inst.w 0xea8f0001 @ eor.w r0, pc, r1
    .inst.w 0xeb1f0001 @ adds.w r0, pc, r1
    .inst.w 0xeb4f0001 @ adc.w r0, pc, r1
    .inst.w 0xeb7f0001 @ sbcs.w r0, pc, r1
    .inst.w 0xebbf0001 @ subs.w r0, pc, r1
    .inst.w 0xebcf0001 @ rsb.w r0, pc, r1
    .inst.w 0xea1f0f01 @ tst.w pc, r1
    .inst.w 0xebbf0f01 @ cmp.w pc, r1
    .inst.w 0xf00f00ff @ and r0, pc, #0xff
    .inst.w 0xf10f0001 @ add.w r0, pc, #1
    .inst.w 0xf1bf0001 @ subs.w r0, pc, #1
    .inst.w 0xf48f0000 @ eor r0, pc, #0x800000
    nop
