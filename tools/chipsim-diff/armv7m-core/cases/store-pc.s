@ steps 400
@ Stores with Rn 15, every form (UNDEFINED; kept from Renode: they run, PC-relative, with no writeback)
    movs r1, #4
    movw r2, #0x5678
    .inst.w 0xf88f2100 @ strb T3 imm12
    .inst.w 0xf80f2c10 @ strb T4 puw 100
    .inst.w 0xf80f2e10 @ strb T4 puw 110
    .inst.w 0xf80f2f10 @ strb T4 puw 111
    .inst.w 0xf80f2d10 @ strb T4 puw 101
    .inst.w 0xf80f2b10 @ strb T4 puw 011
    .inst.w 0xf80f2910 @ strb T4 puw 001
    .inst.w 0xf80f2810 @ strb T4 puw 000
    .inst.w 0xf80f2a10 @ strb T4 puw 010
    .inst.w 0xf80f2001 @ strb reg
    .inst.w 0xf8af2100 @ strh T3 imm12
    .inst.w 0xf82f2c10 @ strh T4 puw 100
    .inst.w 0xf82f2e10 @ strh T4 puw 110
    .inst.w 0xf82f2f10 @ strh T4 puw 111
    .inst.w 0xf82f2d10 @ strh T4 puw 101
    .inst.w 0xf82f2b10 @ strh T4 puw 011
    .inst.w 0xf82f2910 @ strh T4 puw 001
    .inst.w 0xf82f2810 @ strh T4 puw 000
    .inst.w 0xf82f2a10 @ strh T4 puw 010
    .inst.w 0xf82f2001 @ strh reg
    .inst.w 0xf8cf2100 @ str T3 imm12
    .inst.w 0xf84f2c10 @ str T4 puw 100
    .inst.w 0xf84f2e10 @ str T4 puw 110
    .inst.w 0xf84f2f10 @ str T4 puw 111
    .inst.w 0xf84f2d10 @ str T4 puw 101
    .inst.w 0xf84f2b10 @ str T4 puw 011
    .inst.w 0xf84f2910 @ str T4 puw 001
    .inst.w 0xf84f2810 @ str T4 puw 000
    .inst.w 0xf84f2a10 @ str T4 puw 010
    .inst.w 0xf84f2001 @ str reg
