@ m4f only
@ steps 3000
@ FPU arithmetic: S0 to S27 loaded with special values, then each data processing instruction on pairs of them under
@ each FPSCR configuration (rounding modes, FZ, DN, AHP), into S28
    movw r0, #0xed88
    movt r0, #0xe000
    mov r1, #0xf00000
    str r1, [r0]
    dsb
    isb
    b 1f
    .balign 4
table:
    .word 0x00000000
    .word 0x80000000
    .word 0x3f800000
    .word 0xbf800000
    .word 0x7f800000
    .word 0xff800000
    .word 0x7fc00000
    .word 0xffc00001
    .word 0x7f800001
    .word 0xff800005
    .word 0x00000001
    .word 0x80000003
    .word 0x007fffff
    .word 0x807ffffe
    .word 0x00800000
    .word 0x80800001
    .word 0x7f7fffff
    .word 0xff7ffffe
    .word 0x3f000000
    .word 0x40400000
    .word 0x4b000001
    .word 0x4f000000
    .word 0xcf000000
    .word 0x4effffff
    .word 0x33800001
    .word 0x3eaaaaab
    .word 0x40490fdb
    .word 0x0b800000
1:
    adr r2, table
    vldm r2, {s0-s27}
    movw r3, #0x0
    movt r3, #0x0
    movw r4, #0x0
    movt r4, #0x40
    movw r5, #0x0
    movt r5, #0x80
    movw r6, #0x0
    movt r6, #0xc0
    movw r7, #0x0
    movt r7, #0x100
    movw r8, #0x0
    movt r8, #0x200
    movw r9, #0x0
    movt r9, #0x4c0
    vmsr fpscr, r3
    .inst.w 0xee05ea02 @ vmla s10 s4 cfg0
    vmov.f32 s28, s10
    vmsr fpscr, r3
    .inst.w 0xee06ea0a @ vmla s12 s20 cfg0
    vmov.f32 s28, s12
    vmsr fpscr, r3
    .inst.w 0xee00ea81 @ vmla s1 s2 cfg0
    vmov.f32 s28, s1
    vmsr fpscr, r3
    .inst.w 0xee0dea28 @ vmla s26 s17 cfg0
    vmov.f32 s28, s26
    vmsr fpscr, r3
    .inst.w 0xee01eaa5 @ vmla s3 s11 cfg0
    vmov.f32 s28, s3
    vmsr fpscr, r3
    .inst.w 0xee09ea20 @ vmla s18 s1 cfg0
    vmov.f32 s28, s18
    vmsr fpscr, r3
    .inst.w 0xee08ea03 @ vmla s16 s6 cfg0
    vmov.f32 s28, s16
    vmsr fpscr, r3
    .inst.w 0xee00ea81 @ vmla s1 s2 cfg0
    vmov.f32 s28, s1
    vmsr fpscr, r3
    .inst.w 0xee06eaa6 @ vmla s13 s13 cfg0
    vmov.f32 s28, s13
    vmsr fpscr, r3
    .inst.w 0xee01ea23 @ vmla s2 s7 cfg0
    vmov.f32 s28, s2
    vmsr fpscr, r3
    .inst.w 0xee01ea28 @ vmla s2 s17 cfg0
    vmov.f32 s28, s2
    vmsr fpscr, r3
    .inst.w 0xee06eaa0 @ vmla s13 s1 cfg0
    vmov.f32 s28, s13
    vmsr fpscr, r4
    .inst.w 0xee05ea02 @ vmla s10 s4 cfg1
    vmov.f32 s28, s10
    vmsr fpscr, r4
    .inst.w 0xee06ea0a @ vmla s12 s20 cfg1
    vmov.f32 s28, s12
    vmsr fpscr, r4
    .inst.w 0xee00ea81 @ vmla s1 s2 cfg1
    vmov.f32 s28, s1
    vmsr fpscr, r4
    .inst.w 0xee0dea28 @ vmla s26 s17 cfg1
    vmov.f32 s28, s26
    vmsr fpscr, r5
    .inst.w 0xee05ea02 @ vmla s10 s4 cfg2
    vmov.f32 s28, s10
    vmsr fpscr, r5
    .inst.w 0xee06ea0a @ vmla s12 s20 cfg2
    vmov.f32 s28, s12
    vmsr fpscr, r5
    .inst.w 0xee00ea81 @ vmla s1 s2 cfg2
    vmov.f32 s28, s1
    vmsr fpscr, r5
    .inst.w 0xee0dea28 @ vmla s26 s17 cfg2
    vmov.f32 s28, s26
    vmsr fpscr, r6
    .inst.w 0xee05ea02 @ vmla s10 s4 cfg3
    vmov.f32 s28, s10
    vmsr fpscr, r6
    .inst.w 0xee06ea0a @ vmla s12 s20 cfg3
    vmov.f32 s28, s12
    vmsr fpscr, r6
    .inst.w 0xee00ea81 @ vmla s1 s2 cfg3
    vmov.f32 s28, s1
    vmsr fpscr, r6
    .inst.w 0xee0dea28 @ vmla s26 s17 cfg3
    vmov.f32 s28, s26
    vmsr fpscr, r7
    .inst.w 0xee05ea02 @ vmla s10 s4 cfg4
    vmov.f32 s28, s10
    vmsr fpscr, r7
    .inst.w 0xee06ea0a @ vmla s12 s20 cfg4
    vmov.f32 s28, s12
    vmsr fpscr, r7
    .inst.w 0xee00ea81 @ vmla s1 s2 cfg4
    vmov.f32 s28, s1
    vmsr fpscr, r7
    .inst.w 0xee0dea28 @ vmla s26 s17 cfg4
    vmov.f32 s28, s26
    vmsr fpscr, r8
    .inst.w 0xee05ea02 @ vmla s10 s4 cfg5
    vmov.f32 s28, s10
    vmsr fpscr, r8
    .inst.w 0xee06ea0a @ vmla s12 s20 cfg5
    vmov.f32 s28, s12
    vmsr fpscr, r8
    .inst.w 0xee00ea81 @ vmla s1 s2 cfg5
    vmov.f32 s28, s1
    vmsr fpscr, r8
    .inst.w 0xee0dea28 @ vmla s26 s17 cfg5
    vmov.f32 s28, s26
    vmsr fpscr, r9
    .inst.w 0xee05ea02 @ vmla s10 s4 cfg6
    vmov.f32 s28, s10
    vmsr fpscr, r9
    .inst.w 0xee06ea0a @ vmla s12 s20 cfg6
    vmov.f32 s28, s12
    vmsr fpscr, r9
    .inst.w 0xee00ea81 @ vmla s1 s2 cfg6
    vmov.f32 s28, s1
    vmsr fpscr, r9
    .inst.w 0xee0dea28 @ vmla s26 s17 cfg6
    vmov.f32 s28, s26
    vmsr fpscr, r3
    .inst.w 0xee0bea4c @ vmls s22 s24 cfg0
    vmov.f32 s28, s22
    vmsr fpscr, r3
    .inst.w 0xee03eac1 @ vmls s7 s2 cfg0
    vmov.f32 s28, s7
    vmsr fpscr, r3
    .inst.w 0xee09ea64 @ vmls s18 s9 cfg0
    vmov.f32 s28, s18
    vmsr fpscr, r3
    .inst.w 0xee08ea67 @ vmls s16 s15 cfg0
    vmov.f32 s28, s16
    vmsr fpscr, r3
    .inst.w 0xee05ea6b @ vmls s10 s23 cfg0
    vmov.f32 s28, s10
    vmsr fpscr, r3
    .inst.w 0xee07ea64 @ vmls s14 s9 cfg0
    vmov.f32 s28, s14
    vmsr fpscr, r3
    .inst.w 0xee09eac1 @ vmls s19 s2 cfg0
    vmov.f32 s28, s19
    vmsr fpscr, r3
    .inst.w 0xee01eac8 @ vmls s3 s16 cfg0
    vmov.f32 s28, s3
    vmsr fpscr, r3
    .inst.w 0xee06eae2 @ vmls s13 s5 cfg0
    vmov.f32 s28, s13
    vmsr fpscr, r3
    .inst.w 0xee0cea45 @ vmls s24 s10 cfg0
    vmov.f32 s28, s24
    vmsr fpscr, r3
    .inst.w 0xee02ea67 @ vmls s4 s15 cfg0
    vmov.f32 s28, s4
    vmsr fpscr, r3
    .inst.w 0xee06eae0 @ vmls s13 s1 cfg0
    vmov.f32 s28, s13
    vmsr fpscr, r4
    .inst.w 0xee0bea4c @ vmls s22 s24 cfg1
    vmov.f32 s28, s22
    vmsr fpscr, r4
    .inst.w 0xee03eac1 @ vmls s7 s2 cfg1
    vmov.f32 s28, s7
    vmsr fpscr, r4
    .inst.w 0xee09ea64 @ vmls s18 s9 cfg1
    vmov.f32 s28, s18
    vmsr fpscr, r4
    .inst.w 0xee08ea67 @ vmls s16 s15 cfg1
    vmov.f32 s28, s16
    vmsr fpscr, r5
    .inst.w 0xee0bea4c @ vmls s22 s24 cfg2
    vmov.f32 s28, s22
    vmsr fpscr, r5
    .inst.w 0xee03eac1 @ vmls s7 s2 cfg2
    vmov.f32 s28, s7
    vmsr fpscr, r5
    .inst.w 0xee09ea64 @ vmls s18 s9 cfg2
    vmov.f32 s28, s18
    vmsr fpscr, r5
    .inst.w 0xee08ea67 @ vmls s16 s15 cfg2
    vmov.f32 s28, s16
    vmsr fpscr, r6
    .inst.w 0xee0bea4c @ vmls s22 s24 cfg3
    vmov.f32 s28, s22
    vmsr fpscr, r6
    .inst.w 0xee03eac1 @ vmls s7 s2 cfg3
    vmov.f32 s28, s7
    vmsr fpscr, r6
    .inst.w 0xee09ea64 @ vmls s18 s9 cfg3
    vmov.f32 s28, s18
    vmsr fpscr, r6
    .inst.w 0xee08ea67 @ vmls s16 s15 cfg3
    vmov.f32 s28, s16
    vmsr fpscr, r7
    .inst.w 0xee0bea4c @ vmls s22 s24 cfg4
    vmov.f32 s28, s22
    vmsr fpscr, r7
    .inst.w 0xee03eac1 @ vmls s7 s2 cfg4
    vmov.f32 s28, s7
    vmsr fpscr, r7
    .inst.w 0xee09ea64 @ vmls s18 s9 cfg4
    vmov.f32 s28, s18
    vmsr fpscr, r7
    .inst.w 0xee08ea67 @ vmls s16 s15 cfg4
    vmov.f32 s28, s16
    vmsr fpscr, r8
    .inst.w 0xee0bea4c @ vmls s22 s24 cfg5
    vmov.f32 s28, s22
    vmsr fpscr, r8
    .inst.w 0xee03eac1 @ vmls s7 s2 cfg5
    vmov.f32 s28, s7
    vmsr fpscr, r8
    .inst.w 0xee09ea64 @ vmls s18 s9 cfg5
    vmov.f32 s28, s18
    vmsr fpscr, r8
    .inst.w 0xee08ea67 @ vmls s16 s15 cfg5
    vmov.f32 s28, s16
    vmsr fpscr, r9
    .inst.w 0xee0bea4c @ vmls s22 s24 cfg6
    vmov.f32 s28, s22
    vmsr fpscr, r9
    .inst.w 0xee03eac1 @ vmls s7 s2 cfg6
    vmov.f32 s28, s7
    vmsr fpscr, r9
    .inst.w 0xee09ea64 @ vmls s18 s9 cfg6
    vmov.f32 s28, s18
    vmsr fpscr, r9
    .inst.w 0xee08ea67 @ vmls s16 s15 cfg6
    vmov.f32 s28, s16
    vmsr fpscr, r3
    .inst.w 0xee11ea22 @ vnmls s2 s5 cfg0
    vmov.f32 s28, s2
    vmsr fpscr, r3
    .inst.w 0xee17ea06 @ vnmls s14 s12 cfg0
    vmov.f32 s28, s14
    vmsr fpscr, r3
    .inst.w 0xee18ea84 @ vnmls s17 s8 cfg0
    vmov.f32 s28, s17
    vmsr fpscr, r3
    .inst.w 0xee12ea0d @ vnmls s4 s26 cfg0
    vmov.f32 s28, s4
    vmsr fpscr, r3
    .inst.w 0xee16eaad @ vnmls s13 s27 cfg0
    vmov.f32 s28, s13
    vmsr fpscr, r3
    .inst.w 0xee18ea84 @ vnmls s17 s8 cfg0
    vmov.f32 s28, s17
    vmsr fpscr, r3
    .inst.w 0xee1bea26 @ vnmls s22 s13 cfg0
    vmov.f32 s28, s22
    vmsr fpscr, r3
    .inst.w 0xee15eaaa @ vnmls s11 s21 cfg0
    vmov.f32 s28, s11
    vmsr fpscr, r3
    .inst.w 0xee16ea23 @ vnmls s12 s7 cfg0
    vmov.f32 s28, s12
    vmsr fpscr, r3
    .inst.w 0xee12ea01 @ vnmls s4 s2 cfg0
    vmov.f32 s28, s4
    vmsr fpscr, r3
    .inst.w 0xee12ea82 @ vnmls s5 s4 cfg0
    vmov.f32 s28, s5
    vmsr fpscr, r3
    .inst.w 0xee13eaaa @ vnmls s7 s21 cfg0
    vmov.f32 s28, s7
    vmsr fpscr, r4
    .inst.w 0xee11ea22 @ vnmls s2 s5 cfg1
    vmov.f32 s28, s2
    vmsr fpscr, r4
    .inst.w 0xee17ea06 @ vnmls s14 s12 cfg1
    vmov.f32 s28, s14
    vmsr fpscr, r4
    .inst.w 0xee18ea84 @ vnmls s17 s8 cfg1
    vmov.f32 s28, s17
    vmsr fpscr, r4
    .inst.w 0xee12ea0d @ vnmls s4 s26 cfg1
    vmov.f32 s28, s4
    vmsr fpscr, r5
    .inst.w 0xee11ea22 @ vnmls s2 s5 cfg2
    vmov.f32 s28, s2
    vmsr fpscr, r5
    .inst.w 0xee17ea06 @ vnmls s14 s12 cfg2
    vmov.f32 s28, s14
    vmsr fpscr, r5
    .inst.w 0xee18ea84 @ vnmls s17 s8 cfg2
    vmov.f32 s28, s17
    vmsr fpscr, r5
    .inst.w 0xee12ea0d @ vnmls s4 s26 cfg2
    vmov.f32 s28, s4
    vmsr fpscr, r6
    .inst.w 0xee11ea22 @ vnmls s2 s5 cfg3
    vmov.f32 s28, s2
    vmsr fpscr, r6
    .inst.w 0xee17ea06 @ vnmls s14 s12 cfg3
    vmov.f32 s28, s14
    vmsr fpscr, r6
    .inst.w 0xee18ea84 @ vnmls s17 s8 cfg3
    vmov.f32 s28, s17
    vmsr fpscr, r6
    .inst.w 0xee12ea0d @ vnmls s4 s26 cfg3
    vmov.f32 s28, s4
    vmsr fpscr, r7
    .inst.w 0xee11ea22 @ vnmls s2 s5 cfg4
    vmov.f32 s28, s2
    vmsr fpscr, r7
    .inst.w 0xee17ea06 @ vnmls s14 s12 cfg4
    vmov.f32 s28, s14
    vmsr fpscr, r7
    .inst.w 0xee18ea84 @ vnmls s17 s8 cfg4
    vmov.f32 s28, s17
    vmsr fpscr, r7
    .inst.w 0xee12ea0d @ vnmls s4 s26 cfg4
    vmov.f32 s28, s4
    vmsr fpscr, r8
    .inst.w 0xee11ea22 @ vnmls s2 s5 cfg5
    vmov.f32 s28, s2
    vmsr fpscr, r8
    .inst.w 0xee17ea06 @ vnmls s14 s12 cfg5
    vmov.f32 s28, s14
    vmsr fpscr, r8
    .inst.w 0xee18ea84 @ vnmls s17 s8 cfg5
    vmov.f32 s28, s17
    vmsr fpscr, r8
    .inst.w 0xee12ea0d @ vnmls s4 s26 cfg5
    vmov.f32 s28, s4
    vmsr fpscr, r9
    .inst.w 0xee11ea22 @ vnmls s2 s5 cfg6
    vmov.f32 s28, s2
    vmsr fpscr, r9
    .inst.w 0xee17ea06 @ vnmls s14 s12 cfg6
    vmov.f32 s28, s14
    vmsr fpscr, r9
    .inst.w 0xee18ea84 @ vnmls s17 s8 cfg6
    vmov.f32 s28, s17
    vmsr fpscr, r9
    .inst.w 0xee12ea0d @ vnmls s4 s26 cfg6
    vmov.f32 s28, s4
    vmsr fpscr, r3
    .inst.w 0xee15eae9 @ vnmla s11 s19 cfg0
    vmov.f32 s28, s11
    vmsr fpscr, r3
    .inst.w 0xee10ea41 @ vnmla s0 s2 cfg0
    vmov.f32 s28, s0
    vmsr fpscr, r3
    .inst.w 0xee1deac3 @ vnmla s27 s6 cfg0
    vmov.f32 s28, s27
    vmsr fpscr, r3
    .inst.w 0xee19eac6 @ vnmla s19 s12 cfg0
    vmov.f32 s28, s19
    vmsr fpscr, r3
    .inst.w 0xee12ea4a @ vnmla s4 s20 cfg0
    vmov.f32 s28, s4
    vmsr fpscr, r3
    .inst.w 0xee14ea65 @ vnmla s8 s11 cfg0
    vmov.f32 s28, s8
    vmsr fpscr, r3
    .inst.w 0xee19eae5 @ vnmla s19 s11 cfg0
    vmov.f32 s28, s19
    vmsr fpscr, r3
    .inst.w 0xee17eae1 @ vnmla s15 s3 cfg0
    vmov.f32 s28, s15
    vmsr fpscr, r3
    .inst.w 0xee11eaed @ vnmla s3 s27 cfg0
    vmov.f32 s28, s3
    vmsr fpscr, r3
    .inst.w 0xee17eac7 @ vnmla s15 s14 cfg0
    vmov.f32 s28, s15
    vmsr fpscr, r3
    .inst.w 0xee17eae7 @ vnmla s15 s15 cfg0
    vmov.f32 s28, s15
    vmsr fpscr, r3
    .inst.w 0xee14eac1 @ vnmla s9 s2 cfg0
    vmov.f32 s28, s9
    vmsr fpscr, r4
    .inst.w 0xee15eae9 @ vnmla s11 s19 cfg1
    vmov.f32 s28, s11
    vmsr fpscr, r4
    .inst.w 0xee10ea41 @ vnmla s0 s2 cfg1
    vmov.f32 s28, s0
    vmsr fpscr, r4
    .inst.w 0xee1deac3 @ vnmla s27 s6 cfg1
    vmov.f32 s28, s27
    vmsr fpscr, r4
    .inst.w 0xee19eac6 @ vnmla s19 s12 cfg1
    vmov.f32 s28, s19
    vmsr fpscr, r5
    .inst.w 0xee15eae9 @ vnmla s11 s19 cfg2
    vmov.f32 s28, s11
    vmsr fpscr, r5
    .inst.w 0xee10ea41 @ vnmla s0 s2 cfg2
    vmov.f32 s28, s0
    vmsr fpscr, r5
    .inst.w 0xee1deac3 @ vnmla s27 s6 cfg2
    vmov.f32 s28, s27
    vmsr fpscr, r5
    .inst.w 0xee19eac6 @ vnmla s19 s12 cfg2
    vmov.f32 s28, s19
    vmsr fpscr, r6
    .inst.w 0xee15eae9 @ vnmla s11 s19 cfg3
    vmov.f32 s28, s11
    vmsr fpscr, r6
    .inst.w 0xee10ea41 @ vnmla s0 s2 cfg3
    vmov.f32 s28, s0
    vmsr fpscr, r6
    .inst.w 0xee1deac3 @ vnmla s27 s6 cfg3
    vmov.f32 s28, s27
    vmsr fpscr, r6
    .inst.w 0xee19eac6 @ vnmla s19 s12 cfg3
    vmov.f32 s28, s19
    vmsr fpscr, r7
    .inst.w 0xee15eae9 @ vnmla s11 s19 cfg4
    vmov.f32 s28, s11
    vmsr fpscr, r7
    .inst.w 0xee10ea41 @ vnmla s0 s2 cfg4
    vmov.f32 s28, s0
    vmsr fpscr, r7
    .inst.w 0xee1deac3 @ vnmla s27 s6 cfg4
    vmov.f32 s28, s27
    vmsr fpscr, r7
    .inst.w 0xee19eac6 @ vnmla s19 s12 cfg4
    vmov.f32 s28, s19
    vmsr fpscr, r8
    .inst.w 0xee15eae9 @ vnmla s11 s19 cfg5
    vmov.f32 s28, s11
    vmsr fpscr, r8
    .inst.w 0xee10ea41 @ vnmla s0 s2 cfg5
    vmov.f32 s28, s0
    vmsr fpscr, r8
    .inst.w 0xee1deac3 @ vnmla s27 s6 cfg5
    vmov.f32 s28, s27
    vmsr fpscr, r8
    .inst.w 0xee19eac6 @ vnmla s19 s12 cfg5
    vmov.f32 s28, s19
    vmsr fpscr, r9
    .inst.w 0xee15eae9 @ vnmla s11 s19 cfg6
    vmov.f32 s28, s11
    vmsr fpscr, r9
    .inst.w 0xee10ea41 @ vnmla s0 s2 cfg6
    vmov.f32 s28, s0
    vmsr fpscr, r9
    .inst.w 0xee1deac3 @ vnmla s27 s6 cfg6
    vmov.f32 s28, s27
    vmsr fpscr, r9
    .inst.w 0xee19eac6 @ vnmla s19 s12 cfg6
    vmov.f32 s28, s19
    vmsr fpscr, r3
    .inst.w 0xee27eaa5 @ vmul s15 s11 cfg0
    vmov.f32 s28, s15
    vmsr fpscr, r3
    .inst.w 0xee2bea80 @ vmul s23 s0 cfg0
    vmov.f32 s28, s23
    vmsr fpscr, r3
    .inst.w 0xee20ea2c @ vmul s0 s25 cfg0
    vmov.f32 s28, s0
    vmsr fpscr, r3
    .inst.w 0xee24ea27 @ vmul s8 s15 cfg0
    vmov.f32 s28, s8
    vmsr fpscr, r3
    .inst.w 0xee24ea03 @ vmul s8 s6 cfg0
    vmov.f32 s28, s8
    vmsr fpscr, r3
    .inst.w 0xee2bea29 @ vmul s22 s19 cfg0
    vmov.f32 s28, s22
    vmsr fpscr, r3
    .inst.w 0xee25ea87 @ vmul s11 s14 cfg0
    vmov.f32 s28, s11
    vmsr fpscr, r3
    .inst.w 0xee2ceaab @ vmul s25 s23 cfg0
    vmov.f32 s28, s25
    vmsr fpscr, r3
    .inst.w 0xee25eaa5 @ vmul s11 s11 cfg0
    vmov.f32 s28, s11
    vmsr fpscr, r3
    .inst.w 0xee21ea23 @ vmul s2 s7 cfg0
    vmov.f32 s28, s2
    vmsr fpscr, r3
    .inst.w 0xee21eaa3 @ vmul s3 s7 cfg0
    vmov.f32 s28, s3
    vmsr fpscr, r3
    .inst.w 0xee27ea83 @ vmul s15 s6 cfg0
    vmov.f32 s28, s15
    vmsr fpscr, r4
    .inst.w 0xee27eaa5 @ vmul s15 s11 cfg1
    vmov.f32 s28, s15
    vmsr fpscr, r4
    .inst.w 0xee2bea80 @ vmul s23 s0 cfg1
    vmov.f32 s28, s23
    vmsr fpscr, r4
    .inst.w 0xee20ea2c @ vmul s0 s25 cfg1
    vmov.f32 s28, s0
    vmsr fpscr, r4
    .inst.w 0xee24ea27 @ vmul s8 s15 cfg1
    vmov.f32 s28, s8
    vmsr fpscr, r5
    .inst.w 0xee27eaa5 @ vmul s15 s11 cfg2
    vmov.f32 s28, s15
    vmsr fpscr, r5
    .inst.w 0xee2bea80 @ vmul s23 s0 cfg2
    vmov.f32 s28, s23
    vmsr fpscr, r5
    .inst.w 0xee20ea2c @ vmul s0 s25 cfg2
    vmov.f32 s28, s0
    vmsr fpscr, r5
    .inst.w 0xee24ea27 @ vmul s8 s15 cfg2
    vmov.f32 s28, s8
    vmsr fpscr, r6
    .inst.w 0xee27eaa5 @ vmul s15 s11 cfg3
    vmov.f32 s28, s15
    vmsr fpscr, r6
    .inst.w 0xee2bea80 @ vmul s23 s0 cfg3
    vmov.f32 s28, s23
    vmsr fpscr, r6
    .inst.w 0xee20ea2c @ vmul s0 s25 cfg3
    vmov.f32 s28, s0
    vmsr fpscr, r6
    .inst.w 0xee24ea27 @ vmul s8 s15 cfg3
    vmov.f32 s28, s8
    vmsr fpscr, r7
    .inst.w 0xee27eaa5 @ vmul s15 s11 cfg4
    vmov.f32 s28, s15
    vmsr fpscr, r7
    .inst.w 0xee2bea80 @ vmul s23 s0 cfg4
    vmov.f32 s28, s23
    vmsr fpscr, r7
    .inst.w 0xee20ea2c @ vmul s0 s25 cfg4
    vmov.f32 s28, s0
    vmsr fpscr, r7
    .inst.w 0xee24ea27 @ vmul s8 s15 cfg4
    vmov.f32 s28, s8
    vmsr fpscr, r8
    .inst.w 0xee27eaa5 @ vmul s15 s11 cfg5
    vmov.f32 s28, s15
    vmsr fpscr, r8
    .inst.w 0xee2bea80 @ vmul s23 s0 cfg5
    vmov.f32 s28, s23
    vmsr fpscr, r8
    .inst.w 0xee20ea2c @ vmul s0 s25 cfg5
    vmov.f32 s28, s0
    vmsr fpscr, r8
    .inst.w 0xee24ea27 @ vmul s8 s15 cfg5
    vmov.f32 s28, s8
    vmsr fpscr, r9
    .inst.w 0xee27eaa5 @ vmul s15 s11 cfg6
    vmov.f32 s28, s15
    vmsr fpscr, r9
    .inst.w 0xee2bea80 @ vmul s23 s0 cfg6
    vmov.f32 s28, s23
    vmsr fpscr, r9
    .inst.w 0xee20ea2c @ vmul s0 s25 cfg6
    vmov.f32 s28, s0
    vmsr fpscr, r9
    .inst.w 0xee24ea27 @ vmul s8 s15 cfg6
    vmov.f32 s28, s8
    vmsr fpscr, r3
    .inst.w 0xee20ea40 @ vnmul s0 s0 cfg0
    vmov.f32 s28, s0
    vmsr fpscr, r3
    .inst.w 0xee2ceaeb @ vnmul s25 s23 cfg0
    vmov.f32 s28, s25
    vmsr fpscr, r3
    .inst.w 0xee2aea61 @ vnmul s20 s3 cfg0
    vmov.f32 s28, s20
    vmsr fpscr, r3
    .inst.w 0xee28ea6b @ vnmul s16 s23 cfg0
    vmov.f32 s28, s16
    vmsr fpscr, r3
    .inst.w 0xee22ea66 @ vnmul s4 s13 cfg0
    vmov.f32 s28, s4
    vmsr fpscr, r3
    .inst.w 0xee2deac3 @ vnmul s27 s6 cfg0
    vmov.f32 s28, s27
    vmsr fpscr, r3
    .inst.w 0xee2dea6d @ vnmul s26 s27 cfg0
    vmov.f32 s28, s26
    vmsr fpscr, r3
    .inst.w 0xee23ea40 @ vnmul s6 s0 cfg0
    vmov.f32 s28, s6
    vmsr fpscr, r3
    .inst.w 0xee24ea43 @ vnmul s8 s6 cfg0
    vmov.f32 s28, s8
    vmsr fpscr, r3
    .inst.w 0xee24eac8 @ vnmul s9 s16 cfg0
    vmov.f32 s28, s9
    vmsr fpscr, r3
    .inst.w 0xee23eacc @ vnmul s7 s24 cfg0
    vmov.f32 s28, s7
    vmsr fpscr, r3
    .inst.w 0xee29ea45 @ vnmul s18 s10 cfg0
    vmov.f32 s28, s18
    vmsr fpscr, r4
    .inst.w 0xee20ea40 @ vnmul s0 s0 cfg1
    vmov.f32 s28, s0
    vmsr fpscr, r4
    .inst.w 0xee2ceaeb @ vnmul s25 s23 cfg1
    vmov.f32 s28, s25
    vmsr fpscr, r4
    .inst.w 0xee2aea61 @ vnmul s20 s3 cfg1
    vmov.f32 s28, s20
    vmsr fpscr, r4
    .inst.w 0xee28ea6b @ vnmul s16 s23 cfg1
    vmov.f32 s28, s16
    vmsr fpscr, r5
    .inst.w 0xee20ea40 @ vnmul s0 s0 cfg2
    vmov.f32 s28, s0
    vmsr fpscr, r5
    .inst.w 0xee2ceaeb @ vnmul s25 s23 cfg2
    vmov.f32 s28, s25
    vmsr fpscr, r5
    .inst.w 0xee2aea61 @ vnmul s20 s3 cfg2
    vmov.f32 s28, s20
    vmsr fpscr, r5
    .inst.w 0xee28ea6b @ vnmul s16 s23 cfg2
    vmov.f32 s28, s16
    vmsr fpscr, r6
    .inst.w 0xee20ea40 @ vnmul s0 s0 cfg3
    vmov.f32 s28, s0
    vmsr fpscr, r6
    .inst.w 0xee2ceaeb @ vnmul s25 s23 cfg3
    vmov.f32 s28, s25
    vmsr fpscr, r6
    .inst.w 0xee2aea61 @ vnmul s20 s3 cfg3
    vmov.f32 s28, s20
    vmsr fpscr, r6
    .inst.w 0xee28ea6b @ vnmul s16 s23 cfg3
    vmov.f32 s28, s16
    vmsr fpscr, r7
    .inst.w 0xee20ea40 @ vnmul s0 s0 cfg4
    vmov.f32 s28, s0
    vmsr fpscr, r7
    .inst.w 0xee2ceaeb @ vnmul s25 s23 cfg4
    vmov.f32 s28, s25
    vmsr fpscr, r7
    .inst.w 0xee2aea61 @ vnmul s20 s3 cfg4
    vmov.f32 s28, s20
    vmsr fpscr, r7
    .inst.w 0xee28ea6b @ vnmul s16 s23 cfg4
    vmov.f32 s28, s16
    vmsr fpscr, r8
    .inst.w 0xee20ea40 @ vnmul s0 s0 cfg5
    vmov.f32 s28, s0
    vmsr fpscr, r8
    .inst.w 0xee2ceaeb @ vnmul s25 s23 cfg5
    vmov.f32 s28, s25
    vmsr fpscr, r8
    .inst.w 0xee2aea61 @ vnmul s20 s3 cfg5
    vmov.f32 s28, s20
    vmsr fpscr, r8
    .inst.w 0xee28ea6b @ vnmul s16 s23 cfg5
    vmov.f32 s28, s16
    vmsr fpscr, r9
    .inst.w 0xee20ea40 @ vnmul s0 s0 cfg6
    vmov.f32 s28, s0
    vmsr fpscr, r9
    .inst.w 0xee2ceaeb @ vnmul s25 s23 cfg6
    vmov.f32 s28, s25
    vmsr fpscr, r9
    .inst.w 0xee2aea61 @ vnmul s20 s3 cfg6
    vmov.f32 s28, s20
    vmsr fpscr, r9
    .inst.w 0xee28ea6b @ vnmul s16 s23 cfg6
    vmov.f32 s28, s16
    vmsr fpscr, r3
    .inst.w 0xee38ea07 @ vadd s16 s14 cfg0
    vmov.f32 s28, s16
    vmsr fpscr, r3
    .inst.w 0xee38ea80 @ vadd s17 s0 cfg0
    vmov.f32 s28, s17
    vmsr fpscr, r3
    .inst.w 0xee3cea01 @ vadd s24 s2 cfg0
    vmov.f32 s28, s24
    vmsr fpscr, r3
    .inst.w 0xee37ea05 @ vadd s14 s10 cfg0
    vmov.f32 s28, s14
    vmsr fpscr, r3
    .inst.w 0xee39ea88 @ vadd s19 s16 cfg0
    vmov.f32 s28, s19
    vmsr fpscr, r3
    .inst.w 0xee39ea88 @ vadd s19 s16 cfg0
    vmov.f32 s28, s19
    vmsr fpscr, r3
    .inst.w 0xee33ea0b @ vadd s6 s22 cfg0
    vmov.f32 s28, s6
    vmsr fpscr, r3
    .inst.w 0xee34ea07 @ vadd s8 s14 cfg0
    vmov.f32 s28, s8
    vmsr fpscr, r3
    .inst.w 0xee38ea28 @ vadd s16 s17 cfg0
    vmov.f32 s28, s16
    vmsr fpscr, r3
    .inst.w 0xee3ceaa7 @ vadd s25 s15 cfg0
    vmov.f32 s28, s25
    vmsr fpscr, r3
    .inst.w 0xee38ea23 @ vadd s16 s7 cfg0
    vmov.f32 s28, s16
    vmsr fpscr, r3
    .inst.w 0xee3bea08 @ vadd s22 s16 cfg0
    vmov.f32 s28, s22
    vmsr fpscr, r4
    .inst.w 0xee38ea07 @ vadd s16 s14 cfg1
    vmov.f32 s28, s16
    vmsr fpscr, r4
    .inst.w 0xee38ea80 @ vadd s17 s0 cfg1
    vmov.f32 s28, s17
    vmsr fpscr, r4
    .inst.w 0xee3cea01 @ vadd s24 s2 cfg1
    vmov.f32 s28, s24
    vmsr fpscr, r4
    .inst.w 0xee37ea05 @ vadd s14 s10 cfg1
    vmov.f32 s28, s14
    vmsr fpscr, r5
    .inst.w 0xee38ea07 @ vadd s16 s14 cfg2
    vmov.f32 s28, s16
    vmsr fpscr, r5
    .inst.w 0xee38ea80 @ vadd s17 s0 cfg2
    vmov.f32 s28, s17
    vmsr fpscr, r5
    .inst.w 0xee3cea01 @ vadd s24 s2 cfg2
    vmov.f32 s28, s24
    vmsr fpscr, r5
    .inst.w 0xee37ea05 @ vadd s14 s10 cfg2
    vmov.f32 s28, s14
    vmsr fpscr, r6
    .inst.w 0xee38ea07 @ vadd s16 s14 cfg3
    vmov.f32 s28, s16
    vmsr fpscr, r6
    .inst.w 0xee38ea80 @ vadd s17 s0 cfg3
    vmov.f32 s28, s17
    vmsr fpscr, r6
    .inst.w 0xee3cea01 @ vadd s24 s2 cfg3
    vmov.f32 s28, s24
    vmsr fpscr, r6
    .inst.w 0xee37ea05 @ vadd s14 s10 cfg3
    vmov.f32 s28, s14
    vmsr fpscr, r7
    .inst.w 0xee38ea07 @ vadd s16 s14 cfg4
    vmov.f32 s28, s16
    vmsr fpscr, r7
    .inst.w 0xee38ea80 @ vadd s17 s0 cfg4
    vmov.f32 s28, s17
    vmsr fpscr, r7
    .inst.w 0xee3cea01 @ vadd s24 s2 cfg4
    vmov.f32 s28, s24
    vmsr fpscr, r7
    .inst.w 0xee37ea05 @ vadd s14 s10 cfg4
    vmov.f32 s28, s14
    vmsr fpscr, r8
    .inst.w 0xee38ea07 @ vadd s16 s14 cfg5
    vmov.f32 s28, s16
    vmsr fpscr, r8
    .inst.w 0xee38ea80 @ vadd s17 s0 cfg5
    vmov.f32 s28, s17
    vmsr fpscr, r8
    .inst.w 0xee3cea01 @ vadd s24 s2 cfg5
    vmov.f32 s28, s24
    vmsr fpscr, r8
    .inst.w 0xee37ea05 @ vadd s14 s10 cfg5
    vmov.f32 s28, s14
    vmsr fpscr, r9
    .inst.w 0xee38ea07 @ vadd s16 s14 cfg6
    vmov.f32 s28, s16
    vmsr fpscr, r9
    .inst.w 0xee38ea80 @ vadd s17 s0 cfg6
    vmov.f32 s28, s17
    vmsr fpscr, r9
    .inst.w 0xee3cea01 @ vadd s24 s2 cfg6
    vmov.f32 s28, s24
    vmsr fpscr, r9
    .inst.w 0xee37ea05 @ vadd s14 s10 cfg6
    vmov.f32 s28, s14
    vmsr fpscr, r3
    .inst.w 0xee37ea47 @ vsub s14 s14 cfg0
    vmov.f32 s28, s14
    vmsr fpscr, r3
    .inst.w 0xee3bea40 @ vsub s22 s0 cfg0
    vmov.f32 s28, s22
    vmsr fpscr, r3
    .inst.w 0xee36ea45 @ vsub s12 s10 cfg0
    vmov.f32 s28, s12
    vmsr fpscr, r3
    .inst.w 0xee38ea69 @ vsub s16 s19 cfg0
    vmov.f32 s28, s16
    vmsr fpscr, r3
    .inst.w 0xee34eac8 @ vsub s9 s16 cfg0
    vmov.f32 s28, s9
    vmsr fpscr, r3
    .inst.w 0xee31ea61 @ vsub s2 s3 cfg0
    vmov.f32 s28, s2
    vmsr fpscr, r3
    .inst.w 0xee3ceae3 @ vsub s25 s7 cfg0
    vmov.f32 s28, s25
    vmsr fpscr, r3
    .inst.w 0xee31eac1 @ vsub s3 s2 cfg0
    vmov.f32 s28, s3
    vmsr fpscr, r3
    .inst.w 0xee34ea44 @ vsub s8 s8 cfg0
    vmov.f32 s28, s8
    vmsr fpscr, r3
    .inst.w 0xee30eacc @ vsub s1 s24 cfg0
    vmov.f32 s28, s1
    vmsr fpscr, r3
    .inst.w 0xee32eac4 @ vsub s5 s8 cfg0
    vmov.f32 s28, s5
    vmsr fpscr, r3
    .inst.w 0xee3cea42 @ vsub s24 s4 cfg0
    vmov.f32 s28, s24
    vmsr fpscr, r4
    .inst.w 0xee37ea47 @ vsub s14 s14 cfg1
    vmov.f32 s28, s14
    vmsr fpscr, r4
    .inst.w 0xee3bea40 @ vsub s22 s0 cfg1
    vmov.f32 s28, s22
    vmsr fpscr, r4
    .inst.w 0xee36ea45 @ vsub s12 s10 cfg1
    vmov.f32 s28, s12
    vmsr fpscr, r4
    .inst.w 0xee38ea69 @ vsub s16 s19 cfg1
    vmov.f32 s28, s16
    vmsr fpscr, r5
    .inst.w 0xee37ea47 @ vsub s14 s14 cfg2
    vmov.f32 s28, s14
    vmsr fpscr, r5
    .inst.w 0xee3bea40 @ vsub s22 s0 cfg2
    vmov.f32 s28, s22
    vmsr fpscr, r5
    .inst.w 0xee36ea45 @ vsub s12 s10 cfg2
    vmov.f32 s28, s12
    vmsr fpscr, r5
    .inst.w 0xee38ea69 @ vsub s16 s19 cfg2
    vmov.f32 s28, s16
    vmsr fpscr, r6
    .inst.w 0xee37ea47 @ vsub s14 s14 cfg3
    vmov.f32 s28, s14
    vmsr fpscr, r6
    .inst.w 0xee3bea40 @ vsub s22 s0 cfg3
    vmov.f32 s28, s22
    vmsr fpscr, r6
    .inst.w 0xee36ea45 @ vsub s12 s10 cfg3
    vmov.f32 s28, s12
    vmsr fpscr, r6
    .inst.w 0xee38ea69 @ vsub s16 s19 cfg3
    vmov.f32 s28, s16
    vmsr fpscr, r7
    .inst.w 0xee37ea47 @ vsub s14 s14 cfg4
    vmov.f32 s28, s14
    vmsr fpscr, r7
    .inst.w 0xee3bea40 @ vsub s22 s0 cfg4
    vmov.f32 s28, s22
    vmsr fpscr, r7
    .inst.w 0xee36ea45 @ vsub s12 s10 cfg4
    vmov.f32 s28, s12
    vmsr fpscr, r7
    .inst.w 0xee38ea69 @ vsub s16 s19 cfg4
    vmov.f32 s28, s16
    vmsr fpscr, r8
    .inst.w 0xee37ea47 @ vsub s14 s14 cfg5
    vmov.f32 s28, s14
    vmsr fpscr, r8
    .inst.w 0xee3bea40 @ vsub s22 s0 cfg5
    vmov.f32 s28, s22
    vmsr fpscr, r8
    .inst.w 0xee36ea45 @ vsub s12 s10 cfg5
    vmov.f32 s28, s12
    vmsr fpscr, r8
    .inst.w 0xee38ea69 @ vsub s16 s19 cfg5
    vmov.f32 s28, s16
    vmsr fpscr, r9
    .inst.w 0xee37ea47 @ vsub s14 s14 cfg6
    vmov.f32 s28, s14
    vmsr fpscr, r9
    .inst.w 0xee3bea40 @ vsub s22 s0 cfg6
    vmov.f32 s28, s22
    vmsr fpscr, r9
    .inst.w 0xee36ea45 @ vsub s12 s10 cfg6
    vmov.f32 s28, s12
    vmsr fpscr, r9
    .inst.w 0xee38ea69 @ vsub s16 s19 cfg6
    vmov.f32 s28, s16
    vmsr fpscr, r3
    .inst.w 0xee84ea88 @ vdiv s9 s16 cfg0
    vmov.f32 s28, s9
    vmsr fpscr, r3
    .inst.w 0xee8cea03 @ vdiv s24 s6 cfg0
    vmov.f32 s28, s24
    vmsr fpscr, r3
    .inst.w 0xee84ea87 @ vdiv s9 s14 cfg0
    vmov.f32 s28, s9
    vmsr fpscr, r3
    .inst.w 0xee88ea2a @ vdiv s16 s21 cfg0
    vmov.f32 s28, s16
    vmsr fpscr, r3
    .inst.w 0xee82ea84 @ vdiv s5 s8 cfg0
    vmov.f32 s28, s5
    vmsr fpscr, r3
    .inst.w 0xee85eaac @ vdiv s11 s25 cfg0
    vmov.f32 s28, s11
    vmsr fpscr, r3
    .inst.w 0xee80ea04 @ vdiv s0 s8 cfg0
    vmov.f32 s28, s0
    vmsr fpscr, r3
    .inst.w 0xee80ea80 @ vdiv s1 s0 cfg0
    vmov.f32 s28, s1
    vmsr fpscr, r3
    .inst.w 0xee80ea2b @ vdiv s0 s23 cfg0
    vmov.f32 s28, s0
    vmsr fpscr, r3
    .inst.w 0xee88ea28 @ vdiv s16 s17 cfg0
    vmov.f32 s28, s16
    vmsr fpscr, r3
    .inst.w 0xee83ea08 @ vdiv s6 s16 cfg0
    vmov.f32 s28, s6
    vmsr fpscr, r3
    .inst.w 0xee87eaa3 @ vdiv s15 s7 cfg0
    vmov.f32 s28, s15
    vmsr fpscr, r4
    .inst.w 0xee84ea88 @ vdiv s9 s16 cfg1
    vmov.f32 s28, s9
    vmsr fpscr, r4
    .inst.w 0xee8cea03 @ vdiv s24 s6 cfg1
    vmov.f32 s28, s24
    vmsr fpscr, r4
    .inst.w 0xee84ea87 @ vdiv s9 s14 cfg1
    vmov.f32 s28, s9
    vmsr fpscr, r4
    .inst.w 0xee88ea2a @ vdiv s16 s21 cfg1
    vmov.f32 s28, s16
    vmsr fpscr, r5
    .inst.w 0xee84ea88 @ vdiv s9 s16 cfg2
    vmov.f32 s28, s9
    vmsr fpscr, r5
    .inst.w 0xee8cea03 @ vdiv s24 s6 cfg2
    vmov.f32 s28, s24
    vmsr fpscr, r5
    .inst.w 0xee84ea87 @ vdiv s9 s14 cfg2
    vmov.f32 s28, s9
    vmsr fpscr, r5
    .inst.w 0xee88ea2a @ vdiv s16 s21 cfg2
    vmov.f32 s28, s16
    vmsr fpscr, r6
    .inst.w 0xee84ea88 @ vdiv s9 s16 cfg3
    vmov.f32 s28, s9
    vmsr fpscr, r6
    .inst.w 0xee8cea03 @ vdiv s24 s6 cfg3
    vmov.f32 s28, s24
    vmsr fpscr, r6
    .inst.w 0xee84ea87 @ vdiv s9 s14 cfg3
    vmov.f32 s28, s9
    vmsr fpscr, r6
    .inst.w 0xee88ea2a @ vdiv s16 s21 cfg3
    vmov.f32 s28, s16
    vmsr fpscr, r7
    .inst.w 0xee84ea88 @ vdiv s9 s16 cfg4
    vmov.f32 s28, s9
    vmsr fpscr, r7
    .inst.w 0xee8cea03 @ vdiv s24 s6 cfg4
    vmov.f32 s28, s24
    vmsr fpscr, r7
    .inst.w 0xee84ea87 @ vdiv s9 s14 cfg4
    vmov.f32 s28, s9
    vmsr fpscr, r7
    .inst.w 0xee88ea2a @ vdiv s16 s21 cfg4
    vmov.f32 s28, s16
    vmsr fpscr, r8
    .inst.w 0xee84ea88 @ vdiv s9 s16 cfg5
    vmov.f32 s28, s9
    vmsr fpscr, r8
    .inst.w 0xee8cea03 @ vdiv s24 s6 cfg5
    vmov.f32 s28, s24
    vmsr fpscr, r8
    .inst.w 0xee84ea87 @ vdiv s9 s14 cfg5
    vmov.f32 s28, s9
    vmsr fpscr, r8
    .inst.w 0xee88ea2a @ vdiv s16 s21 cfg5
    vmov.f32 s28, s16
    vmsr fpscr, r9
    .inst.w 0xee84ea88 @ vdiv s9 s16 cfg6
    vmov.f32 s28, s9
    vmsr fpscr, r9
    .inst.w 0xee8cea03 @ vdiv s24 s6 cfg6
    vmov.f32 s28, s24
    vmsr fpscr, r9
    .inst.w 0xee84ea87 @ vdiv s9 s14 cfg6
    vmov.f32 s28, s9
    vmsr fpscr, r9
    .inst.w 0xee88ea2a @ vdiv s16 s21 cfg6
    vmov.f32 s28, s16
    vmsr fpscr, r3
    .inst.w 0xee95ea85 @ vfnms s11 s10 cfg0
    vmov.f32 s28, s11
    vmsr fpscr, r3
    .inst.w 0xee98ea85 @ vfnms s17 s10 cfg0
    vmov.f32 s28, s17
    vmsr fpscr, r3
    .inst.w 0xee93eaa0 @ vfnms s7 s1 cfg0
    vmov.f32 s28, s7
    vmsr fpscr, r3
    .inst.w 0xee94ea83 @ vfnms s9 s6 cfg0
    vmov.f32 s28, s9
    vmsr fpscr, r3
    .inst.w 0xee95eaa2 @ vfnms s11 s5 cfg0
    vmov.f32 s28, s11
    vmsr fpscr, r3
    .inst.w 0xee90ea05 @ vfnms s0 s10 cfg0
    vmov.f32 s28, s0
    vmsr fpscr, r3
    .inst.w 0xee96ea01 @ vfnms s12 s2 cfg0
    vmov.f32 s28, s12
    vmsr fpscr, r3
    .inst.w 0xee97ea84 @ vfnms s15 s8 cfg0
    vmov.f32 s28, s15
    vmsr fpscr, r3
    .inst.w 0xee98ea0a @ vfnms s16 s20 cfg0
    vmov.f32 s28, s16
    vmsr fpscr, r3
    .inst.w 0xee93ea23 @ vfnms s6 s7 cfg0
    vmov.f32 s28, s6
    vmsr fpscr, r3
    .inst.w 0xee98ea0c @ vfnms s16 s24 cfg0
    vmov.f32 s28, s16
    vmsr fpscr, r3
    .inst.w 0xee90ea01 @ vfnms s0 s2 cfg0
    vmov.f32 s28, s0
    vmsr fpscr, r4
    .inst.w 0xee95ea85 @ vfnms s11 s10 cfg1
    vmov.f32 s28, s11
    vmsr fpscr, r4
    .inst.w 0xee98ea85 @ vfnms s17 s10 cfg1
    vmov.f32 s28, s17
    vmsr fpscr, r4
    .inst.w 0xee93eaa0 @ vfnms s7 s1 cfg1
    vmov.f32 s28, s7
    vmsr fpscr, r4
    .inst.w 0xee94ea83 @ vfnms s9 s6 cfg1
    vmov.f32 s28, s9
    vmsr fpscr, r5
    .inst.w 0xee95ea85 @ vfnms s11 s10 cfg2
    vmov.f32 s28, s11
    vmsr fpscr, r5
    .inst.w 0xee98ea85 @ vfnms s17 s10 cfg2
    vmov.f32 s28, s17
    vmsr fpscr, r5
    .inst.w 0xee93eaa0 @ vfnms s7 s1 cfg2
    vmov.f32 s28, s7
    vmsr fpscr, r5
    .inst.w 0xee94ea83 @ vfnms s9 s6 cfg2
    vmov.f32 s28, s9
    vmsr fpscr, r6
    .inst.w 0xee95ea85 @ vfnms s11 s10 cfg3
    vmov.f32 s28, s11
    vmsr fpscr, r6
    .inst.w 0xee98ea85 @ vfnms s17 s10 cfg3
    vmov.f32 s28, s17
    vmsr fpscr, r6
    .inst.w 0xee93eaa0 @ vfnms s7 s1 cfg3
    vmov.f32 s28, s7
    vmsr fpscr, r6
    .inst.w 0xee94ea83 @ vfnms s9 s6 cfg3
    vmov.f32 s28, s9
    vmsr fpscr, r7
    .inst.w 0xee95ea85 @ vfnms s11 s10 cfg4
    vmov.f32 s28, s11
    vmsr fpscr, r7
    .inst.w 0xee98ea85 @ vfnms s17 s10 cfg4
    vmov.f32 s28, s17
    vmsr fpscr, r7
    .inst.w 0xee93eaa0 @ vfnms s7 s1 cfg4
    vmov.f32 s28, s7
    vmsr fpscr, r7
    .inst.w 0xee94ea83 @ vfnms s9 s6 cfg4
    vmov.f32 s28, s9
    vmsr fpscr, r8
    .inst.w 0xee95ea85 @ vfnms s11 s10 cfg5
    vmov.f32 s28, s11
    vmsr fpscr, r8
    .inst.w 0xee98ea85 @ vfnms s17 s10 cfg5
    vmov.f32 s28, s17
    vmsr fpscr, r8
    .inst.w 0xee93eaa0 @ vfnms s7 s1 cfg5
    vmov.f32 s28, s7
    vmsr fpscr, r8
    .inst.w 0xee94ea83 @ vfnms s9 s6 cfg5
    vmov.f32 s28, s9
    vmsr fpscr, r9
    .inst.w 0xee95ea85 @ vfnms s11 s10 cfg6
    vmov.f32 s28, s11
    vmsr fpscr, r9
    .inst.w 0xee98ea85 @ vfnms s17 s10 cfg6
    vmov.f32 s28, s17
    vmsr fpscr, r9
    .inst.w 0xee93eaa0 @ vfnms s7 s1 cfg6
    vmov.f32 s28, s7
    vmsr fpscr, r9
    .inst.w 0xee94ea83 @ vfnms s9 s6 cfg6
    vmov.f32 s28, s9
    vmsr fpscr, r3
    .inst.w 0xee99ea6c @ vfnma s18 s25 cfg0
    vmov.f32 s28, s18
    vmsr fpscr, r3
    .inst.w 0xee9bea6a @ vfnma s22 s21 cfg0
    vmov.f32 s28, s22
    vmsr fpscr, r3
    .inst.w 0xee9bea4a @ vfnma s22 s20 cfg0
    vmov.f32 s28, s22
    vmsr fpscr, r3
    .inst.w 0xee93eac1 @ vfnma s7 s2 cfg0
    vmov.f32 s28, s7
    vmsr fpscr, r3
    .inst.w 0xee90ea60 @ vfnma s0 s1 cfg0
    vmov.f32 s28, s0
    vmsr fpscr, r3
    .inst.w 0xee92ea4a @ vfnma s4 s20 cfg0
    vmov.f32 s28, s4
    vmsr fpscr, r3
    .inst.w 0xee95eae1 @ vfnma s11 s3 cfg0
    vmov.f32 s28, s11
    vmsr fpscr, r3
    .inst.w 0xee96ea4d @ vfnma s12 s26 cfg0
    vmov.f32 s28, s12
    vmsr fpscr, r3
    .inst.w 0xee97ea68 @ vfnma s14 s17 cfg0
    vmov.f32 s28, s14
    vmsr fpscr, r3
    .inst.w 0xee90eaca @ vfnma s1 s20 cfg0
    vmov.f32 s28, s1
    vmsr fpscr, r3
    .inst.w 0xee90ea4a @ vfnma s0 s20 cfg0
    vmov.f32 s28, s0
    vmsr fpscr, r3
    .inst.w 0xee98eaea @ vfnma s17 s21 cfg0
    vmov.f32 s28, s17
    vmsr fpscr, r4
    .inst.w 0xee99ea6c @ vfnma s18 s25 cfg1
    vmov.f32 s28, s18
    vmsr fpscr, r4
    .inst.w 0xee9bea6a @ vfnma s22 s21 cfg1
    vmov.f32 s28, s22
    vmsr fpscr, r4
    .inst.w 0xee9bea4a @ vfnma s22 s20 cfg1
    vmov.f32 s28, s22
    vmsr fpscr, r4
    .inst.w 0xee93eac1 @ vfnma s7 s2 cfg1
    vmov.f32 s28, s7
    vmsr fpscr, r5
    .inst.w 0xee99ea6c @ vfnma s18 s25 cfg2
    vmov.f32 s28, s18
    vmsr fpscr, r5
    .inst.w 0xee9bea6a @ vfnma s22 s21 cfg2
    vmov.f32 s28, s22
    vmsr fpscr, r5
    .inst.w 0xee9bea4a @ vfnma s22 s20 cfg2
    vmov.f32 s28, s22
    vmsr fpscr, r5
    .inst.w 0xee93eac1 @ vfnma s7 s2 cfg2
    vmov.f32 s28, s7
    vmsr fpscr, r6
    .inst.w 0xee99ea6c @ vfnma s18 s25 cfg3
    vmov.f32 s28, s18
    vmsr fpscr, r6
    .inst.w 0xee9bea6a @ vfnma s22 s21 cfg3
    vmov.f32 s28, s22
    vmsr fpscr, r6
    .inst.w 0xee9bea4a @ vfnma s22 s20 cfg3
    vmov.f32 s28, s22
    vmsr fpscr, r6
    .inst.w 0xee93eac1 @ vfnma s7 s2 cfg3
    vmov.f32 s28, s7
    vmsr fpscr, r7
    .inst.w 0xee99ea6c @ vfnma s18 s25 cfg4
    vmov.f32 s28, s18
    vmsr fpscr, r7
    .inst.w 0xee9bea6a @ vfnma s22 s21 cfg4
    vmov.f32 s28, s22
    vmsr fpscr, r7
    .inst.w 0xee9bea4a @ vfnma s22 s20 cfg4
    vmov.f32 s28, s22
    vmsr fpscr, r7
    .inst.w 0xee93eac1 @ vfnma s7 s2 cfg4
    vmov.f32 s28, s7
    vmsr fpscr, r8
    .inst.w 0xee99ea6c @ vfnma s18 s25 cfg5
    vmov.f32 s28, s18
    vmsr fpscr, r8
    .inst.w 0xee9bea6a @ vfnma s22 s21 cfg5
    vmov.f32 s28, s22
    vmsr fpscr, r8
    .inst.w 0xee9bea4a @ vfnma s22 s20 cfg5
    vmov.f32 s28, s22
    vmsr fpscr, r8
    .inst.w 0xee93eac1 @ vfnma s7 s2 cfg5
    vmov.f32 s28, s7
    vmsr fpscr, r9
    .inst.w 0xee99ea6c @ vfnma s18 s25 cfg6
    vmov.f32 s28, s18
    vmsr fpscr, r9
    .inst.w 0xee9bea6a @ vfnma s22 s21 cfg6
    vmov.f32 s28, s22
    vmsr fpscr, r9
    .inst.w 0xee9bea4a @ vfnma s22 s20 cfg6
    vmov.f32 s28, s22
    vmsr fpscr, r9
    .inst.w 0xee93eac1 @ vfnma s7 s2 cfg6
    vmov.f32 s28, s7
    vmsr fpscr, r3
    .inst.w 0xeea7eaa0 @ vfma s15 s1 cfg0
    vmov.f32 s28, s15
    vmsr fpscr, r3
    .inst.w 0xeea7ea84 @ vfma s15 s8 cfg0
    vmov.f32 s28, s15
    vmsr fpscr, r3
    .inst.w 0xeeaaeaa1 @ vfma s21 s3 cfg0
    vmov.f32 s28, s21
    vmsr fpscr, r3
    .inst.w 0xeeabea03 @ vfma s22 s6 cfg0
    vmov.f32 s28, s22
    vmsr fpscr, r3
    .inst.w 0xeeaaeaa7 @ vfma s21 s15 cfg0
    vmov.f32 s28, s21
    vmsr fpscr, r3
    .inst.w 0xeea4ea8b @ vfma s9 s22 cfg0
    vmov.f32 s28, s9
    vmsr fpscr, r3
    .inst.w 0xeea8ea24 @ vfma s16 s9 cfg0
    vmov.f32 s28, s16
    vmsr fpscr, r3
    .inst.w 0xeea7ea07 @ vfma s14 s14 cfg0
    vmov.f32 s28, s14
    vmsr fpscr, r3
    .inst.w 0xeea7ea0c @ vfma s14 s24 cfg0
    vmov.f32 s28, s14
    vmsr fpscr, r3
    .inst.w 0xeea1eaa8 @ vfma s3 s17 cfg0
    vmov.f32 s28, s3
    vmsr fpscr, r3
    .inst.w 0xeea3ea24 @ vfma s6 s9 cfg0
    vmov.f32 s28, s6
    vmsr fpscr, r3
    .inst.w 0xeea1ea27 @ vfma s2 s15 cfg0
    vmov.f32 s28, s2
    vmsr fpscr, r4
    .inst.w 0xeea7eaa0 @ vfma s15 s1 cfg1
    vmov.f32 s28, s15
    vmsr fpscr, r4
    .inst.w 0xeea7ea84 @ vfma s15 s8 cfg1
    vmov.f32 s28, s15
    vmsr fpscr, r4
    .inst.w 0xeeaaeaa1 @ vfma s21 s3 cfg1
    vmov.f32 s28, s21
    vmsr fpscr, r4
    .inst.w 0xeeabea03 @ vfma s22 s6 cfg1
    vmov.f32 s28, s22
    vmsr fpscr, r5
    .inst.w 0xeea7eaa0 @ vfma s15 s1 cfg2
    vmov.f32 s28, s15
    vmsr fpscr, r5
    .inst.w 0xeea7ea84 @ vfma s15 s8 cfg2
    vmov.f32 s28, s15
    vmsr fpscr, r5
    .inst.w 0xeeaaeaa1 @ vfma s21 s3 cfg2
    vmov.f32 s28, s21
    vmsr fpscr, r5
    .inst.w 0xeeabea03 @ vfma s22 s6 cfg2
    vmov.f32 s28, s22
    vmsr fpscr, r6
    .inst.w 0xeea7eaa0 @ vfma s15 s1 cfg3
    vmov.f32 s28, s15
    vmsr fpscr, r6
    .inst.w 0xeea7ea84 @ vfma s15 s8 cfg3
    vmov.f32 s28, s15
    vmsr fpscr, r6
    .inst.w 0xeeaaeaa1 @ vfma s21 s3 cfg3
    vmov.f32 s28, s21
    vmsr fpscr, r6
    .inst.w 0xeeabea03 @ vfma s22 s6 cfg3
    vmov.f32 s28, s22
    vmsr fpscr, r7
    .inst.w 0xeea7eaa0 @ vfma s15 s1 cfg4
    vmov.f32 s28, s15
    vmsr fpscr, r7
    .inst.w 0xeea7ea84 @ vfma s15 s8 cfg4
    vmov.f32 s28, s15
    vmsr fpscr, r7
    .inst.w 0xeeaaeaa1 @ vfma s21 s3 cfg4
    vmov.f32 s28, s21
    vmsr fpscr, r7
    .inst.w 0xeeabea03 @ vfma s22 s6 cfg4
    vmov.f32 s28, s22
    vmsr fpscr, r8
    .inst.w 0xeea7eaa0 @ vfma s15 s1 cfg5
    vmov.f32 s28, s15
    vmsr fpscr, r8
    .inst.w 0xeea7ea84 @ vfma s15 s8 cfg5
    vmov.f32 s28, s15
    vmsr fpscr, r8
    .inst.w 0xeeaaeaa1 @ vfma s21 s3 cfg5
    vmov.f32 s28, s21
    vmsr fpscr, r8
    .inst.w 0xeeabea03 @ vfma s22 s6 cfg5
    vmov.f32 s28, s22
    vmsr fpscr, r9
    .inst.w 0xeea7eaa0 @ vfma s15 s1 cfg6
    vmov.f32 s28, s15
    vmsr fpscr, r9
    .inst.w 0xeea7ea84 @ vfma s15 s8 cfg6
    vmov.f32 s28, s15
    vmsr fpscr, r9
    .inst.w 0xeeaaeaa1 @ vfma s21 s3 cfg6
    vmov.f32 s28, s21
    vmsr fpscr, r9
    .inst.w 0xeeabea03 @ vfma s22 s6 cfg6
    vmov.f32 s28, s22
    vmsr fpscr, r3
    .inst.w 0xeea3ea4b @ vfms s6 s22 cfg0
    vmov.f32 s28, s6
    vmsr fpscr, r3
    .inst.w 0xeea0ea6b @ vfms s0 s23 cfg0
    vmov.f32 s28, s0
    vmsr fpscr, r3
    .inst.w 0xeea4eac4 @ vfms s9 s8 cfg0
    vmov.f32 s28, s9
    vmsr fpscr, r3
    .inst.w 0xeea5eac1 @ vfms s11 s2 cfg0
    vmov.f32 s28, s11
    vmsr fpscr, r3
    .inst.w 0xeea6ea46 @ vfms s12 s12 cfg0
    vmov.f32 s28, s12
    vmsr fpscr, r3
    .inst.w 0xeeadeac9 @ vfms s27 s18 cfg0
    vmov.f32 s28, s27
    vmsr fpscr, r3
    .inst.w 0xeea1ea65 @ vfms s2 s11 cfg0
    vmov.f32 s28, s2
    vmsr fpscr, r3
    .inst.w 0xeea6eacc @ vfms s13 s24 cfg0
    vmov.f32 s28, s13
    vmsr fpscr, r3
    .inst.w 0xeea4ea6d @ vfms s8 s27 cfg0
    vmov.f32 s28, s8
    vmsr fpscr, r3
    .inst.w 0xeea0eac4 @ vfms s1 s8 cfg0
    vmov.f32 s28, s1
    vmsr fpscr, r3
    .inst.w 0xeea1eae0 @ vfms s3 s1 cfg0
    vmov.f32 s28, s3
    vmsr fpscr, r3
    .inst.w 0xeeadea6a @ vfms s26 s21 cfg0
    vmov.f32 s28, s26
    vmsr fpscr, r4
    .inst.w 0xeea3ea4b @ vfms s6 s22 cfg1
    vmov.f32 s28, s6
    vmsr fpscr, r4
    .inst.w 0xeea0ea6b @ vfms s0 s23 cfg1
    vmov.f32 s28, s0
    vmsr fpscr, r4
    .inst.w 0xeea4eac4 @ vfms s9 s8 cfg1
    vmov.f32 s28, s9
    vmsr fpscr, r4
    .inst.w 0xeea5eac1 @ vfms s11 s2 cfg1
    vmov.f32 s28, s11
    vmsr fpscr, r5
    .inst.w 0xeea3ea4b @ vfms s6 s22 cfg2
    vmov.f32 s28, s6
    vmsr fpscr, r5
    .inst.w 0xeea0ea6b @ vfms s0 s23 cfg2
    vmov.f32 s28, s0
    vmsr fpscr, r5
    .inst.w 0xeea4eac4 @ vfms s9 s8 cfg2
    vmov.f32 s28, s9
    vmsr fpscr, r5
    .inst.w 0xeea5eac1 @ vfms s11 s2 cfg2
    vmov.f32 s28, s11
    vmsr fpscr, r6
    .inst.w 0xeea3ea4b @ vfms s6 s22 cfg3
    vmov.f32 s28, s6
    vmsr fpscr, r6
    .inst.w 0xeea0ea6b @ vfms s0 s23 cfg3
    vmov.f32 s28, s0
    vmsr fpscr, r6
    .inst.w 0xeea4eac4 @ vfms s9 s8 cfg3
    vmov.f32 s28, s9
    vmsr fpscr, r6
    .inst.w 0xeea5eac1 @ vfms s11 s2 cfg3
    vmov.f32 s28, s11
    vmsr fpscr, r7
    .inst.w 0xeea3ea4b @ vfms s6 s22 cfg4
    vmov.f32 s28, s6
    vmsr fpscr, r7
    .inst.w 0xeea0ea6b @ vfms s0 s23 cfg4
    vmov.f32 s28, s0
    vmsr fpscr, r7
    .inst.w 0xeea4eac4 @ vfms s9 s8 cfg4
    vmov.f32 s28, s9
    vmsr fpscr, r7
    .inst.w 0xeea5eac1 @ vfms s11 s2 cfg4
    vmov.f32 s28, s11
    vmsr fpscr, r8
    .inst.w 0xeea3ea4b @ vfms s6 s22 cfg5
    vmov.f32 s28, s6
    vmsr fpscr, r8
    .inst.w 0xeea0ea6b @ vfms s0 s23 cfg5
    vmov.f32 s28, s0
    vmsr fpscr, r8
    .inst.w 0xeea4eac4 @ vfms s9 s8 cfg5
    vmov.f32 s28, s9
    vmsr fpscr, r8
    .inst.w 0xeea5eac1 @ vfms s11 s2 cfg5
    vmov.f32 s28, s11
    vmsr fpscr, r9
    .inst.w 0xeea3ea4b @ vfms s6 s22 cfg6
    vmov.f32 s28, s6
    vmsr fpscr, r9
    .inst.w 0xeea0ea6b @ vfms s0 s23 cfg6
    vmov.f32 s28, s0
    vmsr fpscr, r9
    .inst.w 0xeea4eac4 @ vfms s9 s8 cfg6
    vmov.f32 s28, s9
    vmsr fpscr, r9
    .inst.w 0xeea5eac1 @ vfms s11 s2 cfg6
    vmov.f32 s28, s11
    vmsr fpscr, r3
    .inst.w 0xeeb1eae2 @ vsqrt s3 s5 cfg0
    vmov.f32 s28, s3
    vmsr fpscr, r3
    .inst.w 0xeeb1eae2 @ vsqrt s20 s5 cfg0
    vmov.f32 s28, s20
    vmsr fpscr, r3
    .inst.w 0xeeb1eac3 @ vsqrt s2 s6 cfg0
    vmov.f32 s28, s2
    vmsr fpscr, r3
    .inst.w 0xeeb1eaec @ vsqrt s16 s25 cfg0
    vmov.f32 s28, s16
    vmsr fpscr, r3
    .inst.w 0xeeb1eae8 @ vsqrt s15 s17 cfg0
    vmov.f32 s28, s15
    vmsr fpscr, r3
    .inst.w 0xeeb1eac7 @ vsqrt s7 s14 cfg0
    vmov.f32 s28, s7
    vmsr fpscr, r3
    .inst.w 0xeeb1eacc @ vsqrt s10 s24 cfg0
    vmov.f32 s28, s10
    vmsr fpscr, r3
    .inst.w 0xeeb1eae6 @ vsqrt s14 s13 cfg0
    vmov.f32 s28, s14
    vmsr fpscr, r3
    .inst.w 0xeeb1eae8 @ vsqrt s4 s17 cfg0
    vmov.f32 s28, s4
    vmsr fpscr, r3
    .inst.w 0xeeb1eae3 @ vsqrt s6 s7 cfg0
    vmov.f32 s28, s6
    vmsr fpscr, r3
    .inst.w 0xeeb1eae2 @ vsqrt s2 s5 cfg0
    vmov.f32 s28, s2
    vmsr fpscr, r3
    .inst.w 0xeeb1eae8 @ vsqrt s10 s17 cfg0
    vmov.f32 s28, s10
    vmsr fpscr, r4
    .inst.w 0xeeb1eae2 @ vsqrt s3 s5 cfg1
    vmov.f32 s28, s3
    vmsr fpscr, r4
    .inst.w 0xeeb1eae2 @ vsqrt s20 s5 cfg1
    vmov.f32 s28, s20
    vmsr fpscr, r4
    .inst.w 0xeeb1eac3 @ vsqrt s2 s6 cfg1
    vmov.f32 s28, s2
    vmsr fpscr, r4
    .inst.w 0xeeb1eaec @ vsqrt s16 s25 cfg1
    vmov.f32 s28, s16
    vmsr fpscr, r5
    .inst.w 0xeeb1eae2 @ vsqrt s3 s5 cfg2
    vmov.f32 s28, s3
    vmsr fpscr, r5
    .inst.w 0xeeb1eae2 @ vsqrt s20 s5 cfg2
    vmov.f32 s28, s20
    vmsr fpscr, r5
    .inst.w 0xeeb1eac3 @ vsqrt s2 s6 cfg2
    vmov.f32 s28, s2
    vmsr fpscr, r5
    .inst.w 0xeeb1eaec @ vsqrt s16 s25 cfg2
    vmov.f32 s28, s16
    vmsr fpscr, r6
    .inst.w 0xeeb1eae2 @ vsqrt s3 s5 cfg3
    vmov.f32 s28, s3
    vmsr fpscr, r6
    .inst.w 0xeeb1eae2 @ vsqrt s20 s5 cfg3
    vmov.f32 s28, s20
    vmsr fpscr, r6
    .inst.w 0xeeb1eac3 @ vsqrt s2 s6 cfg3
    vmov.f32 s28, s2
    vmsr fpscr, r6
    .inst.w 0xeeb1eaec @ vsqrt s16 s25 cfg3
    vmov.f32 s28, s16
    vmsr fpscr, r7
    .inst.w 0xeeb1eae2 @ vsqrt s3 s5 cfg4
    vmov.f32 s28, s3
    vmsr fpscr, r7
    .inst.w 0xeeb1eae2 @ vsqrt s20 s5 cfg4
    vmov.f32 s28, s20
    vmsr fpscr, r7
    .inst.w 0xeeb1eac3 @ vsqrt s2 s6 cfg4
    vmov.f32 s28, s2
    vmsr fpscr, r7
    .inst.w 0xeeb1eaec @ vsqrt s16 s25 cfg4
    vmov.f32 s28, s16
    vmsr fpscr, r8
    .inst.w 0xeeb1eae2 @ vsqrt s3 s5 cfg5
    vmov.f32 s28, s3
    vmsr fpscr, r8
    .inst.w 0xeeb1eae2 @ vsqrt s20 s5 cfg5
    vmov.f32 s28, s20
    vmsr fpscr, r8
    .inst.w 0xeeb1eac3 @ vsqrt s2 s6 cfg5
    vmov.f32 s28, s2
    vmsr fpscr, r8
    .inst.w 0xeeb1eaec @ vsqrt s16 s25 cfg5
    vmov.f32 s28, s16
    vmsr fpscr, r9
    .inst.w 0xeeb1eae2 @ vsqrt s3 s5 cfg6
    vmov.f32 s28, s3
    vmsr fpscr, r9
    .inst.w 0xeeb1eae2 @ vsqrt s20 s5 cfg6
    vmov.f32 s28, s20
    vmsr fpscr, r9
    .inst.w 0xeeb1eac3 @ vsqrt s2 s6 cfg6
    vmov.f32 s28, s2
    vmsr fpscr, r9
    .inst.w 0xeeb1eaec @ vsqrt s16 s25 cfg6
    vmov.f32 s28, s16
    vmsr fpscr, r3
    .inst.w 0xeeb2ea40 @ vcvtb.f32.f16 s15 s0 cfg0
    vmov.f32 s28, s15
    vmsr fpscr, r3
    .inst.w 0xeeb2ea46 @ vcvtb.f32.f16 s2 s12 cfg0
    vmov.f32 s28, s2
    vmsr fpscr, r3
    .inst.w 0xeeb2ea48 @ vcvtb.f32.f16 s26 s16 cfg0
    vmov.f32 s28, s26
    vmsr fpscr, r3
    .inst.w 0xeeb2ea47 @ vcvtb.f32.f16 s27 s14 cfg0
    vmov.f32 s28, s27
    vmsr fpscr, r3
    .inst.w 0xeeb2ea63 @ vcvtb.f32.f16 s14 s7 cfg0
    vmov.f32 s28, s14
    vmsr fpscr, r3
    .inst.w 0xeeb2ea61 @ vcvtb.f32.f16 s25 s3 cfg0
    vmov.f32 s28, s25
    vmsr fpscr, r3
    .inst.w 0xeeb2ea42 @ vcvtb.f32.f16 s7 s4 cfg0
    vmov.f32 s28, s7
    vmsr fpscr, r3
    .inst.w 0xeeb2ea48 @ vcvtb.f32.f16 s4 s16 cfg0
    vmov.f32 s28, s4
    vmsr fpscr, r3
    .inst.w 0xeeb2ea61 @ vcvtb.f32.f16 s21 s3 cfg0
    vmov.f32 s28, s21
    vmsr fpscr, r3
    .inst.w 0xeeb2ea6b @ vcvtb.f32.f16 s26 s23 cfg0
    vmov.f32 s28, s26
    vmsr fpscr, r3
    .inst.w 0xeeb2ea4a @ vcvtb.f32.f16 s22 s20 cfg0
    vmov.f32 s28, s22
    vmsr fpscr, r3
    .inst.w 0xeeb2ea4c @ vcvtb.f32.f16 s27 s24 cfg0
    vmov.f32 s28, s27
    vmsr fpscr, r4
    .inst.w 0xeeb2ea40 @ vcvtb.f32.f16 s15 s0 cfg1
    vmov.f32 s28, s15
    vmsr fpscr, r4
    .inst.w 0xeeb2ea46 @ vcvtb.f32.f16 s2 s12 cfg1
    vmov.f32 s28, s2
    vmsr fpscr, r4
    .inst.w 0xeeb2ea48 @ vcvtb.f32.f16 s26 s16 cfg1
    vmov.f32 s28, s26
    vmsr fpscr, r4
    .inst.w 0xeeb2ea47 @ vcvtb.f32.f16 s27 s14 cfg1
    vmov.f32 s28, s27
    vmsr fpscr, r5
    .inst.w 0xeeb2ea40 @ vcvtb.f32.f16 s15 s0 cfg2
    vmov.f32 s28, s15
    vmsr fpscr, r5
    .inst.w 0xeeb2ea46 @ vcvtb.f32.f16 s2 s12 cfg2
    vmov.f32 s28, s2
    vmsr fpscr, r5
    .inst.w 0xeeb2ea48 @ vcvtb.f32.f16 s26 s16 cfg2
    vmov.f32 s28, s26
    vmsr fpscr, r5
    .inst.w 0xeeb2ea47 @ vcvtb.f32.f16 s27 s14 cfg2
    vmov.f32 s28, s27
    vmsr fpscr, r6
    .inst.w 0xeeb2ea40 @ vcvtb.f32.f16 s15 s0 cfg3
    vmov.f32 s28, s15
    vmsr fpscr, r6
    .inst.w 0xeeb2ea46 @ vcvtb.f32.f16 s2 s12 cfg3
    vmov.f32 s28, s2
    vmsr fpscr, r6
    .inst.w 0xeeb2ea48 @ vcvtb.f32.f16 s26 s16 cfg3
    vmov.f32 s28, s26
    vmsr fpscr, r6
    .inst.w 0xeeb2ea47 @ vcvtb.f32.f16 s27 s14 cfg3
    vmov.f32 s28, s27
    vmsr fpscr, r7
    .inst.w 0xeeb2ea40 @ vcvtb.f32.f16 s15 s0 cfg4
    vmov.f32 s28, s15
    vmsr fpscr, r7
    .inst.w 0xeeb2ea46 @ vcvtb.f32.f16 s2 s12 cfg4
    vmov.f32 s28, s2
    vmsr fpscr, r7
    .inst.w 0xeeb2ea48 @ vcvtb.f32.f16 s26 s16 cfg4
    vmov.f32 s28, s26
    vmsr fpscr, r7
    .inst.w 0xeeb2ea47 @ vcvtb.f32.f16 s27 s14 cfg4
    vmov.f32 s28, s27
    vmsr fpscr, r8
    .inst.w 0xeeb2ea40 @ vcvtb.f32.f16 s15 s0 cfg5
    vmov.f32 s28, s15
    vmsr fpscr, r8
    .inst.w 0xeeb2ea46 @ vcvtb.f32.f16 s2 s12 cfg5
    vmov.f32 s28, s2
    vmsr fpscr, r8
    .inst.w 0xeeb2ea48 @ vcvtb.f32.f16 s26 s16 cfg5
    vmov.f32 s28, s26
    vmsr fpscr, r8
    .inst.w 0xeeb2ea47 @ vcvtb.f32.f16 s27 s14 cfg5
    vmov.f32 s28, s27
    vmsr fpscr, r9
    .inst.w 0xeeb2ea40 @ vcvtb.f32.f16 s15 s0 cfg6
    vmov.f32 s28, s15
    vmsr fpscr, r9
    .inst.w 0xeeb2ea46 @ vcvtb.f32.f16 s2 s12 cfg6
    vmov.f32 s28, s2
    vmsr fpscr, r9
    .inst.w 0xeeb2ea48 @ vcvtb.f32.f16 s26 s16 cfg6
    vmov.f32 s28, s26
    vmsr fpscr, r9
    .inst.w 0xeeb2ea47 @ vcvtb.f32.f16 s27 s14 cfg6
    vmov.f32 s28, s27
    vmsr fpscr, r3
    .inst.w 0xeeb2eae7 @ vcvtt.f32.f16 s6 s15 cfg0
    vmov.f32 s28, s6
    vmsr fpscr, r3
    .inst.w 0xeeb2eaca @ vcvtt.f32.f16 s21 s20 cfg0
    vmov.f32 s28, s21
    vmsr fpscr, r3
    .inst.w 0xeeb2eac1 @ vcvtt.f32.f16 s13 s2 cfg0
    vmov.f32 s28, s13
    vmsr fpscr, r3
    .inst.w 0xeeb2eae3 @ vcvtt.f32.f16 s8 s7 cfg0
    vmov.f32 s28, s8
    vmsr fpscr, r3
    .inst.w 0xeeb2eae6 @ vcvtt.f32.f16 s21 s13 cfg0
    vmov.f32 s28, s21
    vmsr fpscr, r3
    .inst.w 0xeeb2eae3 @ vcvtt.f32.f16 s11 s7 cfg0
    vmov.f32 s28, s11
    vmsr fpscr, r3
    .inst.w 0xeeb2eae0 @ vcvtt.f32.f16 s15 s1 cfg0
    vmov.f32 s28, s15
    vmsr fpscr, r3
    .inst.w 0xeeb2eac5 @ vcvtt.f32.f16 s22 s10 cfg0
    vmov.f32 s28, s22
    vmsr fpscr, r3
    .inst.w 0xeeb2eae6 @ vcvtt.f32.f16 s22 s13 cfg0
    vmov.f32 s28, s22
    vmsr fpscr, r3
    .inst.w 0xeeb2eaea @ vcvtt.f32.f16 s11 s21 cfg0
    vmov.f32 s28, s11
    vmsr fpscr, r3
    .inst.w 0xeeb2eac3 @ vcvtt.f32.f16 s12 s6 cfg0
    vmov.f32 s28, s12
    vmsr fpscr, r3
    .inst.w 0xeeb2eaec @ vcvtt.f32.f16 s0 s25 cfg0
    vmov.f32 s28, s0
    vmsr fpscr, r4
    .inst.w 0xeeb2eae7 @ vcvtt.f32.f16 s6 s15 cfg1
    vmov.f32 s28, s6
    vmsr fpscr, r4
    .inst.w 0xeeb2eaca @ vcvtt.f32.f16 s21 s20 cfg1
    vmov.f32 s28, s21
    vmsr fpscr, r4
    .inst.w 0xeeb2eac1 @ vcvtt.f32.f16 s13 s2 cfg1
    vmov.f32 s28, s13
    vmsr fpscr, r4
    .inst.w 0xeeb2eae3 @ vcvtt.f32.f16 s8 s7 cfg1
    vmov.f32 s28, s8
    vmsr fpscr, r5
    .inst.w 0xeeb2eae7 @ vcvtt.f32.f16 s6 s15 cfg2
    vmov.f32 s28, s6
    vmsr fpscr, r5
    .inst.w 0xeeb2eaca @ vcvtt.f32.f16 s21 s20 cfg2
    vmov.f32 s28, s21
    vmsr fpscr, r5
    .inst.w 0xeeb2eac1 @ vcvtt.f32.f16 s13 s2 cfg2
    vmov.f32 s28, s13
    vmsr fpscr, r5
    .inst.w 0xeeb2eae3 @ vcvtt.f32.f16 s8 s7 cfg2
    vmov.f32 s28, s8
    vmsr fpscr, r6
    .inst.w 0xeeb2eae7 @ vcvtt.f32.f16 s6 s15 cfg3
    vmov.f32 s28, s6
    vmsr fpscr, r6
    .inst.w 0xeeb2eaca @ vcvtt.f32.f16 s21 s20 cfg3
    vmov.f32 s28, s21
    vmsr fpscr, r6
    .inst.w 0xeeb2eac1 @ vcvtt.f32.f16 s13 s2 cfg3
    vmov.f32 s28, s13
    vmsr fpscr, r6
    .inst.w 0xeeb2eae3 @ vcvtt.f32.f16 s8 s7 cfg3
    vmov.f32 s28, s8
    vmsr fpscr, r7
    .inst.w 0xeeb2eae7 @ vcvtt.f32.f16 s6 s15 cfg4
    vmov.f32 s28, s6
    vmsr fpscr, r7
    .inst.w 0xeeb2eaca @ vcvtt.f32.f16 s21 s20 cfg4
    vmov.f32 s28, s21
    vmsr fpscr, r7
    .inst.w 0xeeb2eac1 @ vcvtt.f32.f16 s13 s2 cfg4
    vmov.f32 s28, s13
    vmsr fpscr, r7
    .inst.w 0xeeb2eae3 @ vcvtt.f32.f16 s8 s7 cfg4
    vmov.f32 s28, s8
    vmsr fpscr, r8
    .inst.w 0xeeb2eae7 @ vcvtt.f32.f16 s6 s15 cfg5
    vmov.f32 s28, s6
    vmsr fpscr, r8
    .inst.w 0xeeb2eaca @ vcvtt.f32.f16 s21 s20 cfg5
    vmov.f32 s28, s21
    vmsr fpscr, r8
    .inst.w 0xeeb2eac1 @ vcvtt.f32.f16 s13 s2 cfg5
    vmov.f32 s28, s13
    vmsr fpscr, r8
    .inst.w 0xeeb2eae3 @ vcvtt.f32.f16 s8 s7 cfg5
    vmov.f32 s28, s8
    vmsr fpscr, r9
    .inst.w 0xeeb2eae7 @ vcvtt.f32.f16 s6 s15 cfg6
    vmov.f32 s28, s6
    vmsr fpscr, r9
    .inst.w 0xeeb2eaca @ vcvtt.f32.f16 s21 s20 cfg6
    vmov.f32 s28, s21
    vmsr fpscr, r9
    .inst.w 0xeeb2eac1 @ vcvtt.f32.f16 s13 s2 cfg6
    vmov.f32 s28, s13
    vmsr fpscr, r9
    .inst.w 0xeeb2eae3 @ vcvtt.f32.f16 s8 s7 cfg6
    vmov.f32 s28, s8
    vmsr fpscr, r3
    .inst.w 0xeeb3ea64 @ vcvtb.f16.f32 s1 s9 cfg0
    vmov.f32 s28, s1
    vmsr fpscr, r3
    .inst.w 0xeeb3ea6b @ vcvtb.f16.f32 s21 s23 cfg0
    vmov.f32 s28, s21
    vmsr fpscr, r3
    .inst.w 0xeeb3ea4d @ vcvtb.f16.f32 s12 s26 cfg0
    vmov.f32 s28, s12
    vmsr fpscr, r3
    .inst.w 0xeeb3ea45 @ vcvtb.f16.f32 s11 s10 cfg0
    vmov.f32 s28, s11
    vmsr fpscr, r3
    .inst.w 0xeeb3ea62 @ vcvtb.f16.f32 s14 s5 cfg0
    vmov.f32 s28, s14
    vmsr fpscr, r3
    .inst.w 0xeeb3ea40 @ vcvtb.f16.f32 s3 s0 cfg0
    vmov.f32 s28, s3
    vmsr fpscr, r3
    .inst.w 0xeeb3ea44 @ vcvtb.f16.f32 s2 s8 cfg0
    vmov.f32 s28, s2
    vmsr fpscr, r3
    .inst.w 0xeeb3ea65 @ vcvtb.f16.f32 s2 s11 cfg0
    vmov.f32 s28, s2
    vmsr fpscr, r3
    .inst.w 0xeeb3ea61 @ vcvtb.f16.f32 s13 s3 cfg0
    vmov.f32 s28, s13
    vmsr fpscr, r3
    .inst.w 0xeeb3ea4c @ vcvtb.f16.f32 s17 s24 cfg0
    vmov.f32 s28, s17
    vmsr fpscr, r3
    .inst.w 0xeeb3ea46 @ vcvtb.f16.f32 s6 s12 cfg0
    vmov.f32 s28, s6
    vmsr fpscr, r3
    .inst.w 0xeeb3ea4c @ vcvtb.f16.f32 s11 s24 cfg0
    vmov.f32 s28, s11
    vmsr fpscr, r4
    .inst.w 0xeeb3ea64 @ vcvtb.f16.f32 s1 s9 cfg1
    vmov.f32 s28, s1
    vmsr fpscr, r4
    .inst.w 0xeeb3ea6b @ vcvtb.f16.f32 s21 s23 cfg1
    vmov.f32 s28, s21
    vmsr fpscr, r4
    .inst.w 0xeeb3ea4d @ vcvtb.f16.f32 s12 s26 cfg1
    vmov.f32 s28, s12
    vmsr fpscr, r4
    .inst.w 0xeeb3ea45 @ vcvtb.f16.f32 s11 s10 cfg1
    vmov.f32 s28, s11
    vmsr fpscr, r5
    .inst.w 0xeeb3ea64 @ vcvtb.f16.f32 s1 s9 cfg2
    vmov.f32 s28, s1
    vmsr fpscr, r5
    .inst.w 0xeeb3ea6b @ vcvtb.f16.f32 s21 s23 cfg2
    vmov.f32 s28, s21
    vmsr fpscr, r5
    .inst.w 0xeeb3ea4d @ vcvtb.f16.f32 s12 s26 cfg2
    vmov.f32 s28, s12
    vmsr fpscr, r5
    .inst.w 0xeeb3ea45 @ vcvtb.f16.f32 s11 s10 cfg2
    vmov.f32 s28, s11
    vmsr fpscr, r6
    .inst.w 0xeeb3ea64 @ vcvtb.f16.f32 s1 s9 cfg3
    vmov.f32 s28, s1
    vmsr fpscr, r6
    .inst.w 0xeeb3ea6b @ vcvtb.f16.f32 s21 s23 cfg3
    vmov.f32 s28, s21
    vmsr fpscr, r6
    .inst.w 0xeeb3ea4d @ vcvtb.f16.f32 s12 s26 cfg3
    vmov.f32 s28, s12
    vmsr fpscr, r6
    .inst.w 0xeeb3ea45 @ vcvtb.f16.f32 s11 s10 cfg3
    vmov.f32 s28, s11
    vmsr fpscr, r7
    .inst.w 0xeeb3ea64 @ vcvtb.f16.f32 s1 s9 cfg4
    vmov.f32 s28, s1
    vmsr fpscr, r7
    .inst.w 0xeeb3ea6b @ vcvtb.f16.f32 s21 s23 cfg4
    vmov.f32 s28, s21
    vmsr fpscr, r7
    .inst.w 0xeeb3ea4d @ vcvtb.f16.f32 s12 s26 cfg4
    vmov.f32 s28, s12
    vmsr fpscr, r7
    .inst.w 0xeeb3ea45 @ vcvtb.f16.f32 s11 s10 cfg4
    vmov.f32 s28, s11
    vmsr fpscr, r8
    .inst.w 0xeeb3ea64 @ vcvtb.f16.f32 s1 s9 cfg5
    vmov.f32 s28, s1
    vmsr fpscr, r8
    .inst.w 0xeeb3ea6b @ vcvtb.f16.f32 s21 s23 cfg5
    vmov.f32 s28, s21
    vmsr fpscr, r8
    .inst.w 0xeeb3ea4d @ vcvtb.f16.f32 s12 s26 cfg5
    vmov.f32 s28, s12
    vmsr fpscr, r8
    .inst.w 0xeeb3ea45 @ vcvtb.f16.f32 s11 s10 cfg5
    vmov.f32 s28, s11
    vmsr fpscr, r9
    .inst.w 0xeeb3ea64 @ vcvtb.f16.f32 s1 s9 cfg6
    vmov.f32 s28, s1
    vmsr fpscr, r9
    .inst.w 0xeeb3ea6b @ vcvtb.f16.f32 s21 s23 cfg6
    vmov.f32 s28, s21
    vmsr fpscr, r9
    .inst.w 0xeeb3ea4d @ vcvtb.f16.f32 s12 s26 cfg6
    vmov.f32 s28, s12
    vmsr fpscr, r9
    .inst.w 0xeeb3ea45 @ vcvtb.f16.f32 s11 s10 cfg6
    vmov.f32 s28, s11
    vmsr fpscr, r3
    .inst.w 0xeeb3eac1 @ vcvtt.f16.f32 s20 s2 cfg0
    vmov.f32 s28, s20
    vmsr fpscr, r3
    .inst.w 0xeeb3eacd @ vcvtt.f16.f32 s0 s26 cfg0
    vmov.f32 s28, s0
    vmsr fpscr, r3
    .inst.w 0xeeb3eae1 @ vcvtt.f16.f32 s7 s3 cfg0
    vmov.f32 s28, s7
    vmsr fpscr, r3
    .inst.w 0xeeb3eacb @ vcvtt.f16.f32 s15 s22 cfg0
    vmov.f32 s28, s15
    vmsr fpscr, r3
    .inst.w 0xeeb3eacc @ vcvtt.f16.f32 s14 s24 cfg0
    vmov.f32 s28, s14
    vmsr fpscr, r3
    .inst.w 0xeeb3eaec @ vcvtt.f16.f32 s12 s25 cfg0
    vmov.f32 s28, s12
    vmsr fpscr, r3
    .inst.w 0xeeb3eae6 @ vcvtt.f16.f32 s8 s13 cfg0
    vmov.f32 s28, s8
    vmsr fpscr, r3
    .inst.w 0xeeb3eae7 @ vcvtt.f16.f32 s26 s15 cfg0
    vmov.f32 s28, s26
    vmsr fpscr, r3
    .inst.w 0xeeb3eae7 @ vcvtt.f16.f32 s4 s15 cfg0
    vmov.f32 s28, s4
    vmsr fpscr, r3
    .inst.w 0xeeb3eac0 @ vcvtt.f16.f32 s5 s0 cfg0
    vmov.f32 s28, s5
    vmsr fpscr, r3
    .inst.w 0xeeb3eaeb @ vcvtt.f16.f32 s25 s23 cfg0
    vmov.f32 s28, s25
    vmsr fpscr, r3
    .inst.w 0xeeb3eacd @ vcvtt.f16.f32 s9 s26 cfg0
    vmov.f32 s28, s9
    vmsr fpscr, r4
    .inst.w 0xeeb3eac1 @ vcvtt.f16.f32 s20 s2 cfg1
    vmov.f32 s28, s20
    vmsr fpscr, r4
    .inst.w 0xeeb3eacd @ vcvtt.f16.f32 s0 s26 cfg1
    vmov.f32 s28, s0
    vmsr fpscr, r4
    .inst.w 0xeeb3eae1 @ vcvtt.f16.f32 s7 s3 cfg1
    vmov.f32 s28, s7
    vmsr fpscr, r4
    .inst.w 0xeeb3eacb @ vcvtt.f16.f32 s15 s22 cfg1
    vmov.f32 s28, s15
    vmsr fpscr, r5
    .inst.w 0xeeb3eac1 @ vcvtt.f16.f32 s20 s2 cfg2
    vmov.f32 s28, s20
    vmsr fpscr, r5
    .inst.w 0xeeb3eacd @ vcvtt.f16.f32 s0 s26 cfg2
    vmov.f32 s28, s0
    vmsr fpscr, r5
    .inst.w 0xeeb3eae1 @ vcvtt.f16.f32 s7 s3 cfg2
    vmov.f32 s28, s7
    vmsr fpscr, r5
    .inst.w 0xeeb3eacb @ vcvtt.f16.f32 s15 s22 cfg2
    vmov.f32 s28, s15
    vmsr fpscr, r6
    .inst.w 0xeeb3eac1 @ vcvtt.f16.f32 s20 s2 cfg3
    vmov.f32 s28, s20
    vmsr fpscr, r6
    .inst.w 0xeeb3eacd @ vcvtt.f16.f32 s0 s26 cfg3
    vmov.f32 s28, s0
    vmsr fpscr, r6
    .inst.w 0xeeb3eae1 @ vcvtt.f16.f32 s7 s3 cfg3
    vmov.f32 s28, s7
    vmsr fpscr, r6
    .inst.w 0xeeb3eacb @ vcvtt.f16.f32 s15 s22 cfg3
    vmov.f32 s28, s15
    vmsr fpscr, r7
    .inst.w 0xeeb3eac1 @ vcvtt.f16.f32 s20 s2 cfg4
    vmov.f32 s28, s20
    vmsr fpscr, r7
    .inst.w 0xeeb3eacd @ vcvtt.f16.f32 s0 s26 cfg4
    vmov.f32 s28, s0
    vmsr fpscr, r7
    .inst.w 0xeeb3eae1 @ vcvtt.f16.f32 s7 s3 cfg4
    vmov.f32 s28, s7
    vmsr fpscr, r7
    .inst.w 0xeeb3eacb @ vcvtt.f16.f32 s15 s22 cfg4
    vmov.f32 s28, s15
    vmsr fpscr, r8
    .inst.w 0xeeb3eac1 @ vcvtt.f16.f32 s20 s2 cfg5
    vmov.f32 s28, s20
    vmsr fpscr, r8
    .inst.w 0xeeb3eacd @ vcvtt.f16.f32 s0 s26 cfg5
    vmov.f32 s28, s0
    vmsr fpscr, r8
    .inst.w 0xeeb3eae1 @ vcvtt.f16.f32 s7 s3 cfg5
    vmov.f32 s28, s7
    vmsr fpscr, r8
    .inst.w 0xeeb3eacb @ vcvtt.f16.f32 s15 s22 cfg5
    vmov.f32 s28, s15
    vmsr fpscr, r9
    .inst.w 0xeeb3eac1 @ vcvtt.f16.f32 s20 s2 cfg6
    vmov.f32 s28, s20
    vmsr fpscr, r9
    .inst.w 0xeeb3eacd @ vcvtt.f16.f32 s0 s26 cfg6
    vmov.f32 s28, s0
    vmsr fpscr, r9
    .inst.w 0xeeb3eae1 @ vcvtt.f16.f32 s7 s3 cfg6
    vmov.f32 s28, s7
    vmsr fpscr, r9
    .inst.w 0xeeb3eacb @ vcvtt.f16.f32 s15 s22 cfg6
    vmov.f32 s28, s15
    vmsr fpscr, r3
    .inst.w 0xeeb4ea4d @ vcmp s24 s26 cfg0
    vmov.f32 s28, s24
    vmsr fpscr, r3
    .inst.w 0xeeb4ea64 @ vcmp s9 s9 cfg0
    vmov.f32 s28, s9
    vmsr fpscr, r3
    .inst.w 0xeeb4ea49 @ vcmp s8 s18 cfg0
    vmov.f32 s28, s8
    vmsr fpscr, r3
    .inst.w 0xeeb4ea65 @ vcmp s8 s11 cfg0
    vmov.f32 s28, s8
    vmsr fpscr, r3
    .inst.w 0xeeb4ea6b @ vcmp s8 s23 cfg0
    vmov.f32 s28, s8
    vmsr fpscr, r3
    .inst.w 0xeeb4ea43 @ vcmp s8 s6 cfg0
    vmov.f32 s28, s8
    vmsr fpscr, r3
    .inst.w 0xeeb4ea63 @ vcmp s14 s7 cfg0
    vmov.f32 s28, s14
    vmsr fpscr, r3
    .inst.w 0xeeb4ea63 @ vcmp s5 s7 cfg0
    vmov.f32 s28, s5
    vmsr fpscr, r3
    .inst.w 0xeeb4ea42 @ vcmp s7 s4 cfg0
    vmov.f32 s28, s7
    vmsr fpscr, r3
    .inst.w 0xeeb4ea49 @ vcmp s9 s18 cfg0
    vmov.f32 s28, s9
    vmsr fpscr, r3
    .inst.w 0xeeb4ea45 @ vcmp s6 s10 cfg0
    vmov.f32 s28, s6
    vmsr fpscr, r3
    .inst.w 0xeeb4ea46 @ vcmp s2 s12 cfg0
    vmov.f32 s28, s2
    vmsr fpscr, r4
    .inst.w 0xeeb4ea4d @ vcmp s24 s26 cfg1
    vmov.f32 s28, s24
    vmsr fpscr, r4
    .inst.w 0xeeb4ea64 @ vcmp s9 s9 cfg1
    vmov.f32 s28, s9
    vmsr fpscr, r4
    .inst.w 0xeeb4ea49 @ vcmp s8 s18 cfg1
    vmov.f32 s28, s8
    vmsr fpscr, r4
    .inst.w 0xeeb4ea65 @ vcmp s8 s11 cfg1
    vmov.f32 s28, s8
    vmsr fpscr, r5
    .inst.w 0xeeb4ea4d @ vcmp s24 s26 cfg2
    vmov.f32 s28, s24
    vmsr fpscr, r5
    .inst.w 0xeeb4ea64 @ vcmp s9 s9 cfg2
    vmov.f32 s28, s9
    vmsr fpscr, r5
    .inst.w 0xeeb4ea49 @ vcmp s8 s18 cfg2
    vmov.f32 s28, s8
    vmsr fpscr, r5
    .inst.w 0xeeb4ea65 @ vcmp s8 s11 cfg2
    vmov.f32 s28, s8
    vmsr fpscr, r6
    .inst.w 0xeeb4ea4d @ vcmp s24 s26 cfg3
    vmov.f32 s28, s24
    vmsr fpscr, r6
    .inst.w 0xeeb4ea64 @ vcmp s9 s9 cfg3
    vmov.f32 s28, s9
    vmsr fpscr, r6
    .inst.w 0xeeb4ea49 @ vcmp s8 s18 cfg3
    vmov.f32 s28, s8
    vmsr fpscr, r6
    .inst.w 0xeeb4ea65 @ vcmp s8 s11 cfg3
    vmov.f32 s28, s8
    vmsr fpscr, r7
    .inst.w 0xeeb4ea4d @ vcmp s24 s26 cfg4
    vmov.f32 s28, s24
    vmsr fpscr, r7
    .inst.w 0xeeb4ea64 @ vcmp s9 s9 cfg4
    vmov.f32 s28, s9
    vmsr fpscr, r7
    .inst.w 0xeeb4ea49 @ vcmp s8 s18 cfg4
    vmov.f32 s28, s8
    vmsr fpscr, r7
    .inst.w 0xeeb4ea65 @ vcmp s8 s11 cfg4
    vmov.f32 s28, s8
    vmsr fpscr, r8
    .inst.w 0xeeb4ea4d @ vcmp s24 s26 cfg5
    vmov.f32 s28, s24
    vmsr fpscr, r8
    .inst.w 0xeeb4ea64 @ vcmp s9 s9 cfg5
    vmov.f32 s28, s9
    vmsr fpscr, r8
    .inst.w 0xeeb4ea49 @ vcmp s8 s18 cfg5
    vmov.f32 s28, s8
    vmsr fpscr, r8
    .inst.w 0xeeb4ea65 @ vcmp s8 s11 cfg5
    vmov.f32 s28, s8
    vmsr fpscr, r9
    .inst.w 0xeeb4ea4d @ vcmp s24 s26 cfg6
    vmov.f32 s28, s24
    vmsr fpscr, r9
    .inst.w 0xeeb4ea64 @ vcmp s9 s9 cfg6
    vmov.f32 s28, s9
    vmsr fpscr, r9
    .inst.w 0xeeb4ea49 @ vcmp s8 s18 cfg6
    vmov.f32 s28, s8
    vmsr fpscr, r9
    .inst.w 0xeeb4ea65 @ vcmp s8 s11 cfg6
    vmov.f32 s28, s8
    vmsr fpscr, r3
    .inst.w 0xeeb4eaeb @ vcmpe s19 s23 cfg0
    vmov.f32 s28, s19
    vmsr fpscr, r3
    .inst.w 0xeeb4eac3 @ vcmpe s20 s6 cfg0
    vmov.f32 s28, s20
    vmsr fpscr, r3
    .inst.w 0xeeb4eac0 @ vcmpe s26 s0 cfg0
    vmov.f32 s28, s26
    vmsr fpscr, r3
    .inst.w 0xeeb4eac5 @ vcmpe s26 s10 cfg0
    vmov.f32 s28, s26
    vmsr fpscr, r3
    .inst.w 0xeeb4eaea @ vcmpe s13 s21 cfg0
    vmov.f32 s28, s13
    vmsr fpscr, r3
    .inst.w 0xeeb4eae2 @ vcmpe s11 s5 cfg0
    vmov.f32 s28, s11
    vmsr fpscr, r3
    .inst.w 0xeeb4eae4 @ vcmpe s19 s9 cfg0
    vmov.f32 s28, s19
    vmsr fpscr, r3
    .inst.w 0xeeb4eac3 @ vcmpe s2 s6 cfg0
    vmov.f32 s28, s2
    vmsr fpscr, r3
    .inst.w 0xeeb4eaec @ vcmpe s1 s25 cfg0
    vmov.f32 s28, s1
    vmsr fpscr, r3
    .inst.w 0xeeb4eae8 @ vcmpe s15 s17 cfg0
    vmov.f32 s28, s15
    vmsr fpscr, r3
    .inst.w 0xeeb4eac1 @ vcmpe s15 s2 cfg0
    vmov.f32 s28, s15
    vmsr fpscr, r3
    .inst.w 0xeeb4eae1 @ vcmpe s13 s3 cfg0
    vmov.f32 s28, s13
    vmsr fpscr, r4
    .inst.w 0xeeb4eaeb @ vcmpe s19 s23 cfg1
    vmov.f32 s28, s19
    vmsr fpscr, r4
    .inst.w 0xeeb4eac3 @ vcmpe s20 s6 cfg1
    vmov.f32 s28, s20
    vmsr fpscr, r4
    .inst.w 0xeeb4eac0 @ vcmpe s26 s0 cfg1
    vmov.f32 s28, s26
    vmsr fpscr, r4
    .inst.w 0xeeb4eac5 @ vcmpe s26 s10 cfg1
    vmov.f32 s28, s26
    vmsr fpscr, r5
    .inst.w 0xeeb4eaeb @ vcmpe s19 s23 cfg2
    vmov.f32 s28, s19
    vmsr fpscr, r5
    .inst.w 0xeeb4eac3 @ vcmpe s20 s6 cfg2
    vmov.f32 s28, s20
    vmsr fpscr, r5
    .inst.w 0xeeb4eac0 @ vcmpe s26 s0 cfg2
    vmov.f32 s28, s26
    vmsr fpscr, r5
    .inst.w 0xeeb4eac5 @ vcmpe s26 s10 cfg2
    vmov.f32 s28, s26
    vmsr fpscr, r6
    .inst.w 0xeeb4eaeb @ vcmpe s19 s23 cfg3
    vmov.f32 s28, s19
    vmsr fpscr, r6
    .inst.w 0xeeb4eac3 @ vcmpe s20 s6 cfg3
    vmov.f32 s28, s20
    vmsr fpscr, r6
    .inst.w 0xeeb4eac0 @ vcmpe s26 s0 cfg3
    vmov.f32 s28, s26
    vmsr fpscr, r6
    .inst.w 0xeeb4eac5 @ vcmpe s26 s10 cfg3
    vmov.f32 s28, s26
    vmsr fpscr, r7
    .inst.w 0xeeb4eaeb @ vcmpe s19 s23 cfg4
    vmov.f32 s28, s19
    vmsr fpscr, r7
    .inst.w 0xeeb4eac3 @ vcmpe s20 s6 cfg4
    vmov.f32 s28, s20
    vmsr fpscr, r7
    .inst.w 0xeeb4eac0 @ vcmpe s26 s0 cfg4
    vmov.f32 s28, s26
    vmsr fpscr, r7
    .inst.w 0xeeb4eac5 @ vcmpe s26 s10 cfg4
    vmov.f32 s28, s26
    vmsr fpscr, r8
    .inst.w 0xeeb4eaeb @ vcmpe s19 s23 cfg5
    vmov.f32 s28, s19
    vmsr fpscr, r8
    .inst.w 0xeeb4eac3 @ vcmpe s20 s6 cfg5
    vmov.f32 s28, s20
    vmsr fpscr, r8
    .inst.w 0xeeb4eac0 @ vcmpe s26 s0 cfg5
    vmov.f32 s28, s26
    vmsr fpscr, r8
    .inst.w 0xeeb4eac5 @ vcmpe s26 s10 cfg5
    vmov.f32 s28, s26
    vmsr fpscr, r9
    .inst.w 0xeeb4eaeb @ vcmpe s19 s23 cfg6
    vmov.f32 s28, s19
    vmsr fpscr, r9
    .inst.w 0xeeb4eac3 @ vcmpe s20 s6 cfg6
    vmov.f32 s28, s20
    vmsr fpscr, r9
    .inst.w 0xeeb4eac0 @ vcmpe s26 s0 cfg6
    vmov.f32 s28, s26
    vmsr fpscr, r9
    .inst.w 0xeeb4eac5 @ vcmpe s26 s10 cfg6
    vmov.f32 s28, s26
    vmsr fpscr, r3
    .inst.w 0xeeb5ea41 @ vcmp0 s12 s2 cfg0
    vmov.f32 s28, s12
    vmsr fpscr, r3
    .inst.w 0xeeb5ea69 @ vcmp0 s18 s19 cfg0
    vmov.f32 s28, s18
    vmsr fpscr, r3
    .inst.w 0xeeb5ea6b @ vcmp0 s11 s23 cfg0
    vmov.f32 s28, s11
    vmsr fpscr, r3
    .inst.w 0xeeb5ea62 @ vcmp0 s16 s5 cfg0
    vmov.f32 s28, s16
    vmsr fpscr, r3
    .inst.w 0xeeb5ea65 @ vcmp0 s4 s11 cfg0
    vmov.f32 s28, s4
    vmsr fpscr, r3
    .inst.w 0xeeb5ea62 @ vcmp0 s9 s5 cfg0
    vmov.f32 s28, s9
    vmsr fpscr, r3
    .inst.w 0xeeb5ea62 @ vcmp0 s16 s5 cfg0
    vmov.f32 s28, s16
    vmsr fpscr, r3
    .inst.w 0xeeb5ea61 @ vcmp0 s2 s3 cfg0
    vmov.f32 s28, s2
    vmsr fpscr, r3
    .inst.w 0xeeb5ea67 @ vcmp0 s12 s15 cfg0
    vmov.f32 s28, s12
    vmsr fpscr, r3
    .inst.w 0xeeb5ea6c @ vcmp0 s24 s25 cfg0
    vmov.f32 s28, s24
    vmsr fpscr, r3
    .inst.w 0xeeb5ea6c @ vcmp0 s25 s25 cfg0
    vmov.f32 s28, s25
    vmsr fpscr, r3
    .inst.w 0xeeb5ea64 @ vcmp0 s6 s9 cfg0
    vmov.f32 s28, s6
    vmsr fpscr, r4
    .inst.w 0xeeb5ea41 @ vcmp0 s12 s2 cfg1
    vmov.f32 s28, s12
    vmsr fpscr, r4
    .inst.w 0xeeb5ea69 @ vcmp0 s18 s19 cfg1
    vmov.f32 s28, s18
    vmsr fpscr, r4
    .inst.w 0xeeb5ea6b @ vcmp0 s11 s23 cfg1
    vmov.f32 s28, s11
    vmsr fpscr, r4
    .inst.w 0xeeb5ea62 @ vcmp0 s16 s5 cfg1
    vmov.f32 s28, s16
    vmsr fpscr, r5
    .inst.w 0xeeb5ea41 @ vcmp0 s12 s2 cfg2
    vmov.f32 s28, s12
    vmsr fpscr, r5
    .inst.w 0xeeb5ea69 @ vcmp0 s18 s19 cfg2
    vmov.f32 s28, s18
    vmsr fpscr, r5
    .inst.w 0xeeb5ea6b @ vcmp0 s11 s23 cfg2
    vmov.f32 s28, s11
    vmsr fpscr, r5
    .inst.w 0xeeb5ea62 @ vcmp0 s16 s5 cfg2
    vmov.f32 s28, s16
    vmsr fpscr, r6
    .inst.w 0xeeb5ea41 @ vcmp0 s12 s2 cfg3
    vmov.f32 s28, s12
    vmsr fpscr, r6
    .inst.w 0xeeb5ea69 @ vcmp0 s18 s19 cfg3
    vmov.f32 s28, s18
    vmsr fpscr, r6
    .inst.w 0xeeb5ea6b @ vcmp0 s11 s23 cfg3
    vmov.f32 s28, s11
    vmsr fpscr, r6
    .inst.w 0xeeb5ea62 @ vcmp0 s16 s5 cfg3
    vmov.f32 s28, s16
    vmsr fpscr, r7
    .inst.w 0xeeb5ea41 @ vcmp0 s12 s2 cfg4
    vmov.f32 s28, s12
    vmsr fpscr, r7
    .inst.w 0xeeb5ea69 @ vcmp0 s18 s19 cfg4
    vmov.f32 s28, s18
    vmsr fpscr, r7
    .inst.w 0xeeb5ea6b @ vcmp0 s11 s23 cfg4
    vmov.f32 s28, s11
    vmsr fpscr, r7
    .inst.w 0xeeb5ea62 @ vcmp0 s16 s5 cfg4
    vmov.f32 s28, s16
    vmsr fpscr, r8
    .inst.w 0xeeb5ea41 @ vcmp0 s12 s2 cfg5
    vmov.f32 s28, s12
    vmsr fpscr, r8
    .inst.w 0xeeb5ea69 @ vcmp0 s18 s19 cfg5
    vmov.f32 s28, s18
    vmsr fpscr, r8
    .inst.w 0xeeb5ea6b @ vcmp0 s11 s23 cfg5
    vmov.f32 s28, s11
    vmsr fpscr, r8
    .inst.w 0xeeb5ea62 @ vcmp0 s16 s5 cfg5
    vmov.f32 s28, s16
    vmsr fpscr, r9
    .inst.w 0xeeb5ea41 @ vcmp0 s12 s2 cfg6
    vmov.f32 s28, s12
    vmsr fpscr, r9
    .inst.w 0xeeb5ea69 @ vcmp0 s18 s19 cfg6
    vmov.f32 s28, s18
    vmsr fpscr, r9
    .inst.w 0xeeb5ea6b @ vcmp0 s11 s23 cfg6
    vmov.f32 s28, s11
    vmsr fpscr, r9
    .inst.w 0xeeb5ea62 @ vcmp0 s16 s5 cfg6
    vmov.f32 s28, s16
    vmsr fpscr, r3
    .inst.w 0xeeb8ea4c @ vcvt.f32.u32 s20 s24 cfg0
    vmov.f32 s28, s20
    vmsr fpscr, r3
    .inst.w 0xeeb8ea4a @ vcvt.f32.u32 s9 s20 cfg0
    vmov.f32 s28, s9
    vmsr fpscr, r3
    .inst.w 0xeeb8ea64 @ vcvt.f32.u32 s13 s9 cfg0
    vmov.f32 s28, s13
    vmsr fpscr, r3
    .inst.w 0xeeb8ea63 @ vcvt.f32.u32 s18 s7 cfg0
    vmov.f32 s28, s18
    vmsr fpscr, r3
    .inst.w 0xeeb8ea46 @ vcvt.f32.u32 s13 s12 cfg0
    vmov.f32 s28, s13
    vmsr fpscr, r3
    .inst.w 0xeeb8ea65 @ vcvt.f32.u32 s21 s11 cfg0
    vmov.f32 s28, s21
    vmsr fpscr, r3
    .inst.w 0xeeb8ea48 @ vcvt.f32.u32 s14 s16 cfg0
    vmov.f32 s28, s14
    vmsr fpscr, r3
    .inst.w 0xeeb8ea62 @ vcvt.f32.u32 s14 s5 cfg0
    vmov.f32 s28, s14
    vmsr fpscr, r3
    .inst.w 0xeeb8ea40 @ vcvt.f32.u32 s0 s0 cfg0
    vmov.f32 s28, s0
    vmsr fpscr, r3
    .inst.w 0xeeb8ea67 @ vcvt.f32.u32 s19 s15 cfg0
    vmov.f32 s28, s19
    vmsr fpscr, r3
    .inst.w 0xeeb8ea63 @ vcvt.f32.u32 s14 s7 cfg0
    vmov.f32 s28, s14
    vmsr fpscr, r3
    .inst.w 0xeeb8ea4c @ vcvt.f32.u32 s14 s24 cfg0
    vmov.f32 s28, s14
    vmsr fpscr, r4
    .inst.w 0xeeb8ea4c @ vcvt.f32.u32 s20 s24 cfg1
    vmov.f32 s28, s20
    vmsr fpscr, r4
    .inst.w 0xeeb8ea4a @ vcvt.f32.u32 s9 s20 cfg1
    vmov.f32 s28, s9
    vmsr fpscr, r4
    .inst.w 0xeeb8ea64 @ vcvt.f32.u32 s13 s9 cfg1
    vmov.f32 s28, s13
    vmsr fpscr, r4
    .inst.w 0xeeb8ea63 @ vcvt.f32.u32 s18 s7 cfg1
    vmov.f32 s28, s18
    vmsr fpscr, r5
    .inst.w 0xeeb8ea4c @ vcvt.f32.u32 s20 s24 cfg2
    vmov.f32 s28, s20
    vmsr fpscr, r5
    .inst.w 0xeeb8ea4a @ vcvt.f32.u32 s9 s20 cfg2
    vmov.f32 s28, s9
    vmsr fpscr, r5
    .inst.w 0xeeb8ea64 @ vcvt.f32.u32 s13 s9 cfg2
    vmov.f32 s28, s13
    vmsr fpscr, r5
    .inst.w 0xeeb8ea63 @ vcvt.f32.u32 s18 s7 cfg2
    vmov.f32 s28, s18
    vmsr fpscr, r6
    .inst.w 0xeeb8ea4c @ vcvt.f32.u32 s20 s24 cfg3
    vmov.f32 s28, s20
    vmsr fpscr, r6
    .inst.w 0xeeb8ea4a @ vcvt.f32.u32 s9 s20 cfg3
    vmov.f32 s28, s9
    vmsr fpscr, r6
    .inst.w 0xeeb8ea64 @ vcvt.f32.u32 s13 s9 cfg3
    vmov.f32 s28, s13
    vmsr fpscr, r6
    .inst.w 0xeeb8ea63 @ vcvt.f32.u32 s18 s7 cfg3
    vmov.f32 s28, s18
    vmsr fpscr, r7
    .inst.w 0xeeb8ea4c @ vcvt.f32.u32 s20 s24 cfg4
    vmov.f32 s28, s20
    vmsr fpscr, r7
    .inst.w 0xeeb8ea4a @ vcvt.f32.u32 s9 s20 cfg4
    vmov.f32 s28, s9
    vmsr fpscr, r7
    .inst.w 0xeeb8ea64 @ vcvt.f32.u32 s13 s9 cfg4
    vmov.f32 s28, s13
    vmsr fpscr, r7
    .inst.w 0xeeb8ea63 @ vcvt.f32.u32 s18 s7 cfg4
    vmov.f32 s28, s18
    vmsr fpscr, r8
    .inst.w 0xeeb8ea4c @ vcvt.f32.u32 s20 s24 cfg5
    vmov.f32 s28, s20
    vmsr fpscr, r8
    .inst.w 0xeeb8ea4a @ vcvt.f32.u32 s9 s20 cfg5
    vmov.f32 s28, s9
    vmsr fpscr, r8
    .inst.w 0xeeb8ea64 @ vcvt.f32.u32 s13 s9 cfg5
    vmov.f32 s28, s13
    vmsr fpscr, r8
    .inst.w 0xeeb8ea63 @ vcvt.f32.u32 s18 s7 cfg5
    vmov.f32 s28, s18
    vmsr fpscr, r9
    .inst.w 0xeeb8ea4c @ vcvt.f32.u32 s20 s24 cfg6
    vmov.f32 s28, s20
    vmsr fpscr, r9
    .inst.w 0xeeb8ea4a @ vcvt.f32.u32 s9 s20 cfg6
    vmov.f32 s28, s9
    vmsr fpscr, r9
    .inst.w 0xeeb8ea64 @ vcvt.f32.u32 s13 s9 cfg6
    vmov.f32 s28, s13
    vmsr fpscr, r9
    .inst.w 0xeeb8ea63 @ vcvt.f32.u32 s18 s7 cfg6
    vmov.f32 s28, s18
    vmsr fpscr, r3
    .inst.w 0xeeb8eae3 @ vcvt.f32.s32 s23 s7 cfg0
    vmov.f32 s28, s23
    vmsr fpscr, r3
    .inst.w 0xeeb8eacd @ vcvt.f32.s32 s2 s26 cfg0
    vmov.f32 s28, s2
    vmsr fpscr, r3
    .inst.w 0xeeb8eae9 @ vcvt.f32.s32 s11 s19 cfg0
    vmov.f32 s28, s11
    vmsr fpscr, r3
    .inst.w 0xeeb8eac4 @ vcvt.f32.s32 s24 s8 cfg0
    vmov.f32 s28, s24
    vmsr fpscr, r3
    .inst.w 0xeeb8eac5 @ vcvt.f32.s32 s5 s10 cfg0
    vmov.f32 s28, s5
    vmsr fpscr, r3
    .inst.w 0xeeb8eac4 @ vcvt.f32.s32 s19 s8 cfg0
    vmov.f32 s28, s19
    vmsr fpscr, r3
    .inst.w 0xeeb8eac7 @ vcvt.f32.s32 s26 s14 cfg0
    vmov.f32 s28, s26
    vmsr fpscr, r3
    .inst.w 0xeeb8eac4 @ vcvt.f32.s32 s4 s8 cfg0
    vmov.f32 s28, s4
    vmsr fpscr, r3
    .inst.w 0xeeb8eae7 @ vcvt.f32.s32 s16 s15 cfg0
    vmov.f32 s28, s16
    vmsr fpscr, r3
    .inst.w 0xeeb8eac9 @ vcvt.f32.s32 s6 s18 cfg0
    vmov.f32 s28, s6
    vmsr fpscr, r3
    .inst.w 0xeeb8eae9 @ vcvt.f32.s32 s8 s19 cfg0
    vmov.f32 s28, s8
    vmsr fpscr, r3
    .inst.w 0xeeb8eae3 @ vcvt.f32.s32 s16 s7 cfg0
    vmov.f32 s28, s16
    vmsr fpscr, r4
    .inst.w 0xeeb8eae3 @ vcvt.f32.s32 s23 s7 cfg1
    vmov.f32 s28, s23
    vmsr fpscr, r4
    .inst.w 0xeeb8eacd @ vcvt.f32.s32 s2 s26 cfg1
    vmov.f32 s28, s2
    vmsr fpscr, r4
    .inst.w 0xeeb8eae9 @ vcvt.f32.s32 s11 s19 cfg1
    vmov.f32 s28, s11
    vmsr fpscr, r4
    .inst.w 0xeeb8eac4 @ vcvt.f32.s32 s24 s8 cfg1
    vmov.f32 s28, s24
    vmsr fpscr, r5
    .inst.w 0xeeb8eae3 @ vcvt.f32.s32 s23 s7 cfg2
    vmov.f32 s28, s23
    vmsr fpscr, r5
    .inst.w 0xeeb8eacd @ vcvt.f32.s32 s2 s26 cfg2
    vmov.f32 s28, s2
    vmsr fpscr, r5
    .inst.w 0xeeb8eae9 @ vcvt.f32.s32 s11 s19 cfg2
    vmov.f32 s28, s11
    vmsr fpscr, r5
    .inst.w 0xeeb8eac4 @ vcvt.f32.s32 s24 s8 cfg2
    vmov.f32 s28, s24
    vmsr fpscr, r6
    .inst.w 0xeeb8eae3 @ vcvt.f32.s32 s23 s7 cfg3
    vmov.f32 s28, s23
    vmsr fpscr, r6
    .inst.w 0xeeb8eacd @ vcvt.f32.s32 s2 s26 cfg3
    vmov.f32 s28, s2
    vmsr fpscr, r6
    .inst.w 0xeeb8eae9 @ vcvt.f32.s32 s11 s19 cfg3
    vmov.f32 s28, s11
    vmsr fpscr, r6
    .inst.w 0xeeb8eac4 @ vcvt.f32.s32 s24 s8 cfg3
    vmov.f32 s28, s24
    vmsr fpscr, r7
    .inst.w 0xeeb8eae3 @ vcvt.f32.s32 s23 s7 cfg4
    vmov.f32 s28, s23
    vmsr fpscr, r7
    .inst.w 0xeeb8eacd @ vcvt.f32.s32 s2 s26 cfg4
    vmov.f32 s28, s2
    vmsr fpscr, r7
    .inst.w 0xeeb8eae9 @ vcvt.f32.s32 s11 s19 cfg4
    vmov.f32 s28, s11
    vmsr fpscr, r7
    .inst.w 0xeeb8eac4 @ vcvt.f32.s32 s24 s8 cfg4
    vmov.f32 s28, s24
    vmsr fpscr, r8
    .inst.w 0xeeb8eae3 @ vcvt.f32.s32 s23 s7 cfg5
    vmov.f32 s28, s23
    vmsr fpscr, r8
    .inst.w 0xeeb8eacd @ vcvt.f32.s32 s2 s26 cfg5
    vmov.f32 s28, s2
    vmsr fpscr, r8
    .inst.w 0xeeb8eae9 @ vcvt.f32.s32 s11 s19 cfg5
    vmov.f32 s28, s11
    vmsr fpscr, r8
    .inst.w 0xeeb8eac4 @ vcvt.f32.s32 s24 s8 cfg5
    vmov.f32 s28, s24
    vmsr fpscr, r9
    .inst.w 0xeeb8eae3 @ vcvt.f32.s32 s23 s7 cfg6
    vmov.f32 s28, s23
    vmsr fpscr, r9
    .inst.w 0xeeb8eacd @ vcvt.f32.s32 s2 s26 cfg6
    vmov.f32 s28, s2
    vmsr fpscr, r9
    .inst.w 0xeeb8eae9 @ vcvt.f32.s32 s11 s19 cfg6
    vmov.f32 s28, s11
    vmsr fpscr, r9
    .inst.w 0xeeb8eac4 @ vcvt.f32.s32 s24 s8 cfg6
    vmov.f32 s28, s24
    vmsr fpscr, r3
    .inst.w 0xeebcea64 @ vcvtr.u32 s8 s9 cfg0
    vmov.f32 s28, s8
    vmsr fpscr, r3
    .inst.w 0xeebcea6d @ vcvtr.u32 s20 s27 cfg0
    vmov.f32 s28, s20
    vmsr fpscr, r3
    .inst.w 0xeebcea6a @ vcvtr.u32 s18 s21 cfg0
    vmov.f32 s28, s18
    vmsr fpscr, r3
    .inst.w 0xeebcea6b @ vcvtr.u32 s10 s23 cfg0
    vmov.f32 s28, s10
    vmsr fpscr, r3
    .inst.w 0xeebcea6b @ vcvtr.u32 s0 s23 cfg0
    vmov.f32 s28, s0
    vmsr fpscr, r3
    .inst.w 0xeebcea63 @ vcvtr.u32 s1 s7 cfg0
    vmov.f32 s28, s1
    vmsr fpscr, r3
    .inst.w 0xeebcea64 @ vcvtr.u32 s4 s9 cfg0
    vmov.f32 s28, s4
    vmsr fpscr, r3
    .inst.w 0xeebcea4a @ vcvtr.u32 s19 s20 cfg0
    vmov.f32 s28, s19
    vmsr fpscr, r3
    .inst.w 0xeebcea66 @ vcvtr.u32 s13 s13 cfg0
    vmov.f32 s28, s13
    vmsr fpscr, r3
    .inst.w 0xeebcea65 @ vcvtr.u32 s16 s11 cfg0
    vmov.f32 s28, s16
    vmsr fpscr, r3
    .inst.w 0xeebcea42 @ vcvtr.u32 s1 s4 cfg0
    vmov.f32 s28, s1
    vmsr fpscr, r3
    .inst.w 0xeebcea63 @ vcvtr.u32 s15 s7 cfg0
    vmov.f32 s28, s15
    vmsr fpscr, r4
    .inst.w 0xeebcea64 @ vcvtr.u32 s8 s9 cfg1
    vmov.f32 s28, s8
    vmsr fpscr, r4
    .inst.w 0xeebcea6d @ vcvtr.u32 s20 s27 cfg1
    vmov.f32 s28, s20
    vmsr fpscr, r4
    .inst.w 0xeebcea6a @ vcvtr.u32 s18 s21 cfg1
    vmov.f32 s28, s18
    vmsr fpscr, r4
    .inst.w 0xeebcea6b @ vcvtr.u32 s10 s23 cfg1
    vmov.f32 s28, s10
    vmsr fpscr, r5
    .inst.w 0xeebcea64 @ vcvtr.u32 s8 s9 cfg2
    vmov.f32 s28, s8
    vmsr fpscr, r5
    .inst.w 0xeebcea6d @ vcvtr.u32 s20 s27 cfg2
    vmov.f32 s28, s20
    vmsr fpscr, r5
    .inst.w 0xeebcea6a @ vcvtr.u32 s18 s21 cfg2
    vmov.f32 s28, s18
    vmsr fpscr, r5
    .inst.w 0xeebcea6b @ vcvtr.u32 s10 s23 cfg2
    vmov.f32 s28, s10
    vmsr fpscr, r6
    .inst.w 0xeebcea64 @ vcvtr.u32 s8 s9 cfg3
    vmov.f32 s28, s8
    vmsr fpscr, r6
    .inst.w 0xeebcea6d @ vcvtr.u32 s20 s27 cfg3
    vmov.f32 s28, s20
    vmsr fpscr, r6
    .inst.w 0xeebcea6a @ vcvtr.u32 s18 s21 cfg3
    vmov.f32 s28, s18
    vmsr fpscr, r6
    .inst.w 0xeebcea6b @ vcvtr.u32 s10 s23 cfg3
    vmov.f32 s28, s10
    vmsr fpscr, r7
    .inst.w 0xeebcea64 @ vcvtr.u32 s8 s9 cfg4
    vmov.f32 s28, s8
    vmsr fpscr, r7
    .inst.w 0xeebcea6d @ vcvtr.u32 s20 s27 cfg4
    vmov.f32 s28, s20
    vmsr fpscr, r7
    .inst.w 0xeebcea6a @ vcvtr.u32 s18 s21 cfg4
    vmov.f32 s28, s18
    vmsr fpscr, r7
    .inst.w 0xeebcea6b @ vcvtr.u32 s10 s23 cfg4
    vmov.f32 s28, s10
    vmsr fpscr, r8
    .inst.w 0xeebcea64 @ vcvtr.u32 s8 s9 cfg5
    vmov.f32 s28, s8
    vmsr fpscr, r8
    .inst.w 0xeebcea6d @ vcvtr.u32 s20 s27 cfg5
    vmov.f32 s28, s20
    vmsr fpscr, r8
    .inst.w 0xeebcea6a @ vcvtr.u32 s18 s21 cfg5
    vmov.f32 s28, s18
    vmsr fpscr, r8
    .inst.w 0xeebcea6b @ vcvtr.u32 s10 s23 cfg5
    vmov.f32 s28, s10
    vmsr fpscr, r9
    .inst.w 0xeebcea64 @ vcvtr.u32 s8 s9 cfg6
    vmov.f32 s28, s8
    vmsr fpscr, r9
    .inst.w 0xeebcea6d @ vcvtr.u32 s20 s27 cfg6
    vmov.f32 s28, s20
    vmsr fpscr, r9
    .inst.w 0xeebcea6a @ vcvtr.u32 s18 s21 cfg6
    vmov.f32 s28, s18
    vmsr fpscr, r9
    .inst.w 0xeebcea6b @ vcvtr.u32 s10 s23 cfg6
    vmov.f32 s28, s10
    vmsr fpscr, r3
    .inst.w 0xeebceae3 @ vcvt.u32 s15 s7 cfg0
    vmov.f32 s28, s15
    vmsr fpscr, r3
    .inst.w 0xeebceac0 @ vcvt.u32 s5 s0 cfg0
    vmov.f32 s28, s5
    vmsr fpscr, r3
    .inst.w 0xeebceae0 @ vcvt.u32 s1 s1 cfg0
    vmov.f32 s28, s1
    vmsr fpscr, r3
    .inst.w 0xeebceac0 @ vcvt.u32 s17 s0 cfg0
    vmov.f32 s28, s17
    vmsr fpscr, r3
    .inst.w 0xeebceae2 @ vcvt.u32 s12 s5 cfg0
    vmov.f32 s28, s12
    vmsr fpscr, r3
    .inst.w 0xeebceae2 @ vcvt.u32 s7 s5 cfg0
    vmov.f32 s28, s7
    vmsr fpscr, r3
    .inst.w 0xeebceacc @ vcvt.u32 s1 s24 cfg0
    vmov.f32 s28, s1
    vmsr fpscr, r3
    .inst.w 0xeebceac0 @ vcvt.u32 s3 s0 cfg0
    vmov.f32 s28, s3
    vmsr fpscr, r3
    .inst.w 0xeebceae8 @ vcvt.u32 s19 s17 cfg0
    vmov.f32 s28, s19
    vmsr fpscr, r3
    .inst.w 0xeebceac3 @ vcvt.u32 s21 s6 cfg0
    vmov.f32 s28, s21
    vmsr fpscr, r3
    .inst.w 0xeebceae6 @ vcvt.u32 s4 s13 cfg0
    vmov.f32 s28, s4
    vmsr fpscr, r3
    .inst.w 0xeebceac8 @ vcvt.u32 s6 s16 cfg0
    vmov.f32 s28, s6
    vmsr fpscr, r4
    .inst.w 0xeebceae3 @ vcvt.u32 s15 s7 cfg1
    vmov.f32 s28, s15
    vmsr fpscr, r4
    .inst.w 0xeebceac0 @ vcvt.u32 s5 s0 cfg1
    vmov.f32 s28, s5
    vmsr fpscr, r4
    .inst.w 0xeebceae0 @ vcvt.u32 s1 s1 cfg1
    vmov.f32 s28, s1
    vmsr fpscr, r4
    .inst.w 0xeebceac0 @ vcvt.u32 s17 s0 cfg1
    vmov.f32 s28, s17
    vmsr fpscr, r5
    .inst.w 0xeebceae3 @ vcvt.u32 s15 s7 cfg2
    vmov.f32 s28, s15
    vmsr fpscr, r5
    .inst.w 0xeebceac0 @ vcvt.u32 s5 s0 cfg2
    vmov.f32 s28, s5
    vmsr fpscr, r5
    .inst.w 0xeebceae0 @ vcvt.u32 s1 s1 cfg2
    vmov.f32 s28, s1
    vmsr fpscr, r5
    .inst.w 0xeebceac0 @ vcvt.u32 s17 s0 cfg2
    vmov.f32 s28, s17
    vmsr fpscr, r6
    .inst.w 0xeebceae3 @ vcvt.u32 s15 s7 cfg3
    vmov.f32 s28, s15
    vmsr fpscr, r6
    .inst.w 0xeebceac0 @ vcvt.u32 s5 s0 cfg3
    vmov.f32 s28, s5
    vmsr fpscr, r6
    .inst.w 0xeebceae0 @ vcvt.u32 s1 s1 cfg3
    vmov.f32 s28, s1
    vmsr fpscr, r6
    .inst.w 0xeebceac0 @ vcvt.u32 s17 s0 cfg3
    vmov.f32 s28, s17
    vmsr fpscr, r7
    .inst.w 0xeebceae3 @ vcvt.u32 s15 s7 cfg4
    vmov.f32 s28, s15
    vmsr fpscr, r7
    .inst.w 0xeebceac0 @ vcvt.u32 s5 s0 cfg4
    vmov.f32 s28, s5
    vmsr fpscr, r7
    .inst.w 0xeebceae0 @ vcvt.u32 s1 s1 cfg4
    vmov.f32 s28, s1
    vmsr fpscr, r7
    .inst.w 0xeebceac0 @ vcvt.u32 s17 s0 cfg4
    vmov.f32 s28, s17
    vmsr fpscr, r8
    .inst.w 0xeebceae3 @ vcvt.u32 s15 s7 cfg5
    vmov.f32 s28, s15
    vmsr fpscr, r8
    .inst.w 0xeebceac0 @ vcvt.u32 s5 s0 cfg5
    vmov.f32 s28, s5
    vmsr fpscr, r8
    .inst.w 0xeebceae0 @ vcvt.u32 s1 s1 cfg5
    vmov.f32 s28, s1
    vmsr fpscr, r8
    .inst.w 0xeebceac0 @ vcvt.u32 s17 s0 cfg5
    vmov.f32 s28, s17
    vmsr fpscr, r9
    .inst.w 0xeebceae3 @ vcvt.u32 s15 s7 cfg6
    vmov.f32 s28, s15
    vmsr fpscr, r9
    .inst.w 0xeebceac0 @ vcvt.u32 s5 s0 cfg6
    vmov.f32 s28, s5
    vmsr fpscr, r9
    .inst.w 0xeebceae0 @ vcvt.u32 s1 s1 cfg6
    vmov.f32 s28, s1
    vmsr fpscr, r9
    .inst.w 0xeebceac0 @ vcvt.u32 s17 s0 cfg6
    vmov.f32 s28, s17
    vmsr fpscr, r3
    .inst.w 0xeebdea41 @ vcvtr.s32 s6 s2 cfg0
    vmov.f32 s28, s6
    vmsr fpscr, r3
    .inst.w 0xeebdea40 @ vcvtr.s32 s16 s0 cfg0
    vmov.f32 s28, s16
    vmsr fpscr, r3
    .inst.w 0xeebdea44 @ vcvtr.s32 s5 s8 cfg0
    vmov.f32 s28, s5
    vmsr fpscr, r3
    .inst.w 0xeebdea4d @ vcvtr.s32 s7 s26 cfg0
    vmov.f32 s28, s7
    vmsr fpscr, r3
    .inst.w 0xeebdea43 @ vcvtr.s32 s23 s6 cfg0
    vmov.f32 s28, s23
    vmsr fpscr, r3
    .inst.w 0xeebdea6b @ vcvtr.s32 s5 s23 cfg0
    vmov.f32 s28, s5
    vmsr fpscr, r3
    .inst.w 0xeebdea43 @ vcvtr.s32 s10 s6 cfg0
    vmov.f32 s28, s10
    vmsr fpscr, r3
    .inst.w 0xeebdea45 @ vcvtr.s32 s12 s10 cfg0
    vmov.f32 s28, s12
    vmsr fpscr, r3
    .inst.w 0xeebdea63 @ vcvtr.s32 s19 s7 cfg0
    vmov.f32 s28, s19
    vmsr fpscr, r3
    .inst.w 0xeebdea6d @ vcvtr.s32 s12 s27 cfg0
    vmov.f32 s28, s12
    vmsr fpscr, r3
    .inst.w 0xeebdea4b @ vcvtr.s32 s20 s22 cfg0
    vmov.f32 s28, s20
    vmsr fpscr, r3
    .inst.w 0xeebdea4d @ vcvtr.s32 s21 s26 cfg0
    vmov.f32 s28, s21
    vmsr fpscr, r4
    .inst.w 0xeebdea41 @ vcvtr.s32 s6 s2 cfg1
    vmov.f32 s28, s6
    vmsr fpscr, r4
    .inst.w 0xeebdea40 @ vcvtr.s32 s16 s0 cfg1
    vmov.f32 s28, s16
    vmsr fpscr, r4
    .inst.w 0xeebdea44 @ vcvtr.s32 s5 s8 cfg1
    vmov.f32 s28, s5
    vmsr fpscr, r4
    .inst.w 0xeebdea4d @ vcvtr.s32 s7 s26 cfg1
    vmov.f32 s28, s7
    vmsr fpscr, r5
    .inst.w 0xeebdea41 @ vcvtr.s32 s6 s2 cfg2
    vmov.f32 s28, s6
    vmsr fpscr, r5
    .inst.w 0xeebdea40 @ vcvtr.s32 s16 s0 cfg2
    vmov.f32 s28, s16
    vmsr fpscr, r5
    .inst.w 0xeebdea44 @ vcvtr.s32 s5 s8 cfg2
    vmov.f32 s28, s5
    vmsr fpscr, r5
    .inst.w 0xeebdea4d @ vcvtr.s32 s7 s26 cfg2
    vmov.f32 s28, s7
    vmsr fpscr, r6
    .inst.w 0xeebdea41 @ vcvtr.s32 s6 s2 cfg3
    vmov.f32 s28, s6
    vmsr fpscr, r6
    .inst.w 0xeebdea40 @ vcvtr.s32 s16 s0 cfg3
    vmov.f32 s28, s16
    vmsr fpscr, r6
    .inst.w 0xeebdea44 @ vcvtr.s32 s5 s8 cfg3
    vmov.f32 s28, s5
    vmsr fpscr, r6
    .inst.w 0xeebdea4d @ vcvtr.s32 s7 s26 cfg3
    vmov.f32 s28, s7
    vmsr fpscr, r7
    .inst.w 0xeebdea41 @ vcvtr.s32 s6 s2 cfg4
    vmov.f32 s28, s6
    vmsr fpscr, r7
    .inst.w 0xeebdea40 @ vcvtr.s32 s16 s0 cfg4
    vmov.f32 s28, s16
    vmsr fpscr, r7
    .inst.w 0xeebdea44 @ vcvtr.s32 s5 s8 cfg4
    vmov.f32 s28, s5
    vmsr fpscr, r7
    .inst.w 0xeebdea4d @ vcvtr.s32 s7 s26 cfg4
    vmov.f32 s28, s7
    vmsr fpscr, r8
    .inst.w 0xeebdea41 @ vcvtr.s32 s6 s2 cfg5
    vmov.f32 s28, s6
    vmsr fpscr, r8
    .inst.w 0xeebdea40 @ vcvtr.s32 s16 s0 cfg5
    vmov.f32 s28, s16
    vmsr fpscr, r8
    .inst.w 0xeebdea44 @ vcvtr.s32 s5 s8 cfg5
    vmov.f32 s28, s5
    vmsr fpscr, r8
    .inst.w 0xeebdea4d @ vcvtr.s32 s7 s26 cfg5
    vmov.f32 s28, s7
    vmsr fpscr, r9
    .inst.w 0xeebdea41 @ vcvtr.s32 s6 s2 cfg6
    vmov.f32 s28, s6
    vmsr fpscr, r9
    .inst.w 0xeebdea40 @ vcvtr.s32 s16 s0 cfg6
    vmov.f32 s28, s16
    vmsr fpscr, r9
    .inst.w 0xeebdea44 @ vcvtr.s32 s5 s8 cfg6
    vmov.f32 s28, s5
    vmsr fpscr, r9
    .inst.w 0xeebdea4d @ vcvtr.s32 s7 s26 cfg6
    vmov.f32 s28, s7
    vmsr fpscr, r3
    .inst.w 0xeebdeacb @ vcvt.s32 s24 s22 cfg0
    vmov.f32 s28, s24
    vmsr fpscr, r3
    .inst.w 0xeebdeae1 @ vcvt.s32 s12 s3 cfg0
    vmov.f32 s28, s12
    vmsr fpscr, r3
    .inst.w 0xeebdeac3 @ vcvt.s32 s7 s6 cfg0
    vmov.f32 s28, s7
    vmsr fpscr, r3
    .inst.w 0xeebdeae1 @ vcvt.s32 s6 s3 cfg0
    vmov.f32 s28, s6
    vmsr fpscr, r3
    .inst.w 0xeebdeae0 @ vcvt.s32 s1 s1 cfg0
    vmov.f32 s28, s1
    vmsr fpscr, r3
    .inst.w 0xeebdeaec @ vcvt.s32 s27 s25 cfg0
    vmov.f32 s28, s27
    vmsr fpscr, r3
    .inst.w 0xeebdeaca @ vcvt.s32 s24 s20 cfg0
    vmov.f32 s28, s24
    vmsr fpscr, r3
    .inst.w 0xeebdeacd @ vcvt.s32 s2 s26 cfg0
    vmov.f32 s28, s2
    vmsr fpscr, r3
    .inst.w 0xeebdeaca @ vcvt.s32 s24 s20 cfg0
    vmov.f32 s28, s24
    vmsr fpscr, r3
    .inst.w 0xeebdeae4 @ vcvt.s32 s20 s9 cfg0
    vmov.f32 s28, s20
    vmsr fpscr, r3
    .inst.w 0xeebdeae1 @ vcvt.s32 s15 s3 cfg0
    vmov.f32 s28, s15
    vmsr fpscr, r3
    .inst.w 0xeebdeae1 @ vcvt.s32 s4 s3 cfg0
    vmov.f32 s28, s4
    vmsr fpscr, r4
    .inst.w 0xeebdeacb @ vcvt.s32 s24 s22 cfg1
    vmov.f32 s28, s24
    vmsr fpscr, r4
    .inst.w 0xeebdeae1 @ vcvt.s32 s12 s3 cfg1
    vmov.f32 s28, s12
    vmsr fpscr, r4
    .inst.w 0xeebdeac3 @ vcvt.s32 s7 s6 cfg1
    vmov.f32 s28, s7
    vmsr fpscr, r4
    .inst.w 0xeebdeae1 @ vcvt.s32 s6 s3 cfg1
    vmov.f32 s28, s6
    vmsr fpscr, r5
    .inst.w 0xeebdeacb @ vcvt.s32 s24 s22 cfg2
    vmov.f32 s28, s24
    vmsr fpscr, r5
    .inst.w 0xeebdeae1 @ vcvt.s32 s12 s3 cfg2
    vmov.f32 s28, s12
    vmsr fpscr, r5
    .inst.w 0xeebdeac3 @ vcvt.s32 s7 s6 cfg2
    vmov.f32 s28, s7
    vmsr fpscr, r5
    .inst.w 0xeebdeae1 @ vcvt.s32 s6 s3 cfg2
    vmov.f32 s28, s6
    vmsr fpscr, r6
    .inst.w 0xeebdeacb @ vcvt.s32 s24 s22 cfg3
    vmov.f32 s28, s24
    vmsr fpscr, r6
    .inst.w 0xeebdeae1 @ vcvt.s32 s12 s3 cfg3
    vmov.f32 s28, s12
    vmsr fpscr, r6
    .inst.w 0xeebdeac3 @ vcvt.s32 s7 s6 cfg3
    vmov.f32 s28, s7
    vmsr fpscr, r6
    .inst.w 0xeebdeae1 @ vcvt.s32 s6 s3 cfg3
    vmov.f32 s28, s6
    vmsr fpscr, r7
    .inst.w 0xeebdeacb @ vcvt.s32 s24 s22 cfg4
    vmov.f32 s28, s24
    vmsr fpscr, r7
    .inst.w 0xeebdeae1 @ vcvt.s32 s12 s3 cfg4
    vmov.f32 s28, s12
    vmsr fpscr, r7
    .inst.w 0xeebdeac3 @ vcvt.s32 s7 s6 cfg4
    vmov.f32 s28, s7
    vmsr fpscr, r7
    .inst.w 0xeebdeae1 @ vcvt.s32 s6 s3 cfg4
    vmov.f32 s28, s6
    vmsr fpscr, r8
    .inst.w 0xeebdeacb @ vcvt.s32 s24 s22 cfg5
    vmov.f32 s28, s24
    vmsr fpscr, r8
    .inst.w 0xeebdeae1 @ vcvt.s32 s12 s3 cfg5
    vmov.f32 s28, s12
    vmsr fpscr, r8
    .inst.w 0xeebdeac3 @ vcvt.s32 s7 s6 cfg5
    vmov.f32 s28, s7
    vmsr fpscr, r8
    .inst.w 0xeebdeae1 @ vcvt.s32 s6 s3 cfg5
    vmov.f32 s28, s6
    vmsr fpscr, r9
    .inst.w 0xeebdeacb @ vcvt.s32 s24 s22 cfg6
    vmov.f32 s28, s24
    vmsr fpscr, r9
    .inst.w 0xeebdeae1 @ vcvt.s32 s12 s3 cfg6
    vmov.f32 s28, s12
    vmsr fpscr, r9
    .inst.w 0xeebdeac3 @ vcvt.s32 s7 s6 cfg6
    vmov.f32 s28, s7
    vmsr fpscr, r9
    .inst.w 0xeebdeae1 @ vcvt.s32 s6 s3 cfg6
    vmov.f32 s28, s6
