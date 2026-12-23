@ m4f only
@ steps 1576
@ VCVTB from single to half precision: values around rounding points, tiny, huge and exact, both signs, in each rounding
@ mode, IEEE and alternative (AHP), FZ clear and set (kept from Renode: README.md, "Half precision")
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
    .word 0x35ec0000
    .word 0xb5ec0000
    .word 0x35ea0000
    .word 0xb5ea0000
    .word 0x35ee0000
    .word 0xb5ee0000
    .word 0x35f40000
    .word 0xb5f40000
    .word 0x3f803000
    .word 0xbf803000
    .word 0x3f802800
    .word 0xbf802800
    .word 0x3f805000
    .word 0xbf805000
    .word 0x3299999a
    .word 0xb299999a
    .word 0x33333333
    .word 0xb3333333
    .word 0x4788b800
    .word 0xc788b800
    .word 0x477fef00
    .word 0xc77fef00
    .word 0x477ff000
    .word 0xc77ff000
    .word 0x47ffdc00
    .word 0xc7ffdc00
    .word 0x3f800000
    .word 0xbf800000
    .word 0x00800000
    .word 0x80800000
    .word 0x38800347
1:
    adr r2, table
    vldm r2, {s0-s31}
    movw r3, #0x0
    movt r3, #0x0
    vmsr fpscr, r3
    .inst.w 0xeeb30a60
    vmsr fpscr, r3
    .inst.w 0xeeb30a41
    vmsr fpscr, r3
    .inst.w 0xeeb30a61
    vmsr fpscr, r3
    .inst.w 0xeeb30a42
    vmsr fpscr, r3
    .inst.w 0xeeb30a62
    vmsr fpscr, r3
    .inst.w 0xeeb30a43
    vmsr fpscr, r3
    .inst.w 0xeeb30a63
    vmsr fpscr, r3
    .inst.w 0xeeb30a44
    vmsr fpscr, r3
    .inst.w 0xeeb30a64
    vmsr fpscr, r3
    .inst.w 0xeeb30a45
    vmsr fpscr, r3
    .inst.w 0xeeb30a65
    vmsr fpscr, r3
    .inst.w 0xeeb30a46
    vmsr fpscr, r3
    .inst.w 0xeeb30a66
    vmsr fpscr, r3
    .inst.w 0xeeb30a47
    vmsr fpscr, r3
    .inst.w 0xeeb30a67
    vmsr fpscr, r3
    .inst.w 0xeeb30a48
    vmsr fpscr, r3
    .inst.w 0xeeb30a68
    vmsr fpscr, r3
    .inst.w 0xeeb30a49
    vmsr fpscr, r3
    .inst.w 0xeeb30a69
    vmsr fpscr, r3
    .inst.w 0xeeb30a4a
    vmsr fpscr, r3
    .inst.w 0xeeb30a6a
    vmsr fpscr, r3
    .inst.w 0xeeb30a4b
    vmsr fpscr, r3
    .inst.w 0xeeb30a6b
    vmsr fpscr, r3
    .inst.w 0xeeb30a4c
    vmsr fpscr, r3
    .inst.w 0xeeb30a6c
    vmsr fpscr, r3
    .inst.w 0xeeb30a4d
    vmsr fpscr, r3
    .inst.w 0xeeb30a6d
    vmsr fpscr, r3
    .inst.w 0xeeb30a4e
    vmsr fpscr, r3
    .inst.w 0xeeb30a6e
    vmsr fpscr, r3
    .inst.w 0xeeb30a4f
    vmsr fpscr, r3
    .inst.w 0xeeb30a6f
    movw r3, #0x0
    movt r3, #0x40
    vmsr fpscr, r3
    .inst.w 0xeeb30a60
    vmsr fpscr, r3
    .inst.w 0xeeb30a41
    vmsr fpscr, r3
    .inst.w 0xeeb30a61
    vmsr fpscr, r3
    .inst.w 0xeeb30a42
    vmsr fpscr, r3
    .inst.w 0xeeb30a62
    vmsr fpscr, r3
    .inst.w 0xeeb30a43
    vmsr fpscr, r3
    .inst.w 0xeeb30a63
    vmsr fpscr, r3
    .inst.w 0xeeb30a44
    vmsr fpscr, r3
    .inst.w 0xeeb30a64
    vmsr fpscr, r3
    .inst.w 0xeeb30a45
    vmsr fpscr, r3
    .inst.w 0xeeb30a65
    vmsr fpscr, r3
    .inst.w 0xeeb30a46
    vmsr fpscr, r3
    .inst.w 0xeeb30a66
    vmsr fpscr, r3
    .inst.w 0xeeb30a47
    vmsr fpscr, r3
    .inst.w 0xeeb30a67
    vmsr fpscr, r3
    .inst.w 0xeeb30a48
    vmsr fpscr, r3
    .inst.w 0xeeb30a68
    vmsr fpscr, r3
    .inst.w 0xeeb30a49
    vmsr fpscr, r3
    .inst.w 0xeeb30a69
    vmsr fpscr, r3
    .inst.w 0xeeb30a4a
    vmsr fpscr, r3
    .inst.w 0xeeb30a6a
    vmsr fpscr, r3
    .inst.w 0xeeb30a4b
    vmsr fpscr, r3
    .inst.w 0xeeb30a6b
    vmsr fpscr, r3
    .inst.w 0xeeb30a4c
    vmsr fpscr, r3
    .inst.w 0xeeb30a6c
    vmsr fpscr, r3
    .inst.w 0xeeb30a4d
    vmsr fpscr, r3
    .inst.w 0xeeb30a6d
    vmsr fpscr, r3
    .inst.w 0xeeb30a4e
    vmsr fpscr, r3
    .inst.w 0xeeb30a6e
    vmsr fpscr, r3
    .inst.w 0xeeb30a4f
    vmsr fpscr, r3
    .inst.w 0xeeb30a6f
    movw r3, #0x0
    movt r3, #0x80
    vmsr fpscr, r3
    .inst.w 0xeeb30a60
    vmsr fpscr, r3
    .inst.w 0xeeb30a41
    vmsr fpscr, r3
    .inst.w 0xeeb30a61
    vmsr fpscr, r3
    .inst.w 0xeeb30a42
    vmsr fpscr, r3
    .inst.w 0xeeb30a62
    vmsr fpscr, r3
    .inst.w 0xeeb30a43
    vmsr fpscr, r3
    .inst.w 0xeeb30a63
    vmsr fpscr, r3
    .inst.w 0xeeb30a44
    vmsr fpscr, r3
    .inst.w 0xeeb30a64
    vmsr fpscr, r3
    .inst.w 0xeeb30a45
    vmsr fpscr, r3
    .inst.w 0xeeb30a65
    vmsr fpscr, r3
    .inst.w 0xeeb30a46
    vmsr fpscr, r3
    .inst.w 0xeeb30a66
    vmsr fpscr, r3
    .inst.w 0xeeb30a47
    vmsr fpscr, r3
    .inst.w 0xeeb30a67
    vmsr fpscr, r3
    .inst.w 0xeeb30a48
    vmsr fpscr, r3
    .inst.w 0xeeb30a68
    vmsr fpscr, r3
    .inst.w 0xeeb30a49
    vmsr fpscr, r3
    .inst.w 0xeeb30a69
    vmsr fpscr, r3
    .inst.w 0xeeb30a4a
    vmsr fpscr, r3
    .inst.w 0xeeb30a6a
    vmsr fpscr, r3
    .inst.w 0xeeb30a4b
    vmsr fpscr, r3
    .inst.w 0xeeb30a6b
    vmsr fpscr, r3
    .inst.w 0xeeb30a4c
    vmsr fpscr, r3
    .inst.w 0xeeb30a6c
    vmsr fpscr, r3
    .inst.w 0xeeb30a4d
    vmsr fpscr, r3
    .inst.w 0xeeb30a6d
    vmsr fpscr, r3
    .inst.w 0xeeb30a4e
    vmsr fpscr, r3
    .inst.w 0xeeb30a6e
    vmsr fpscr, r3
    .inst.w 0xeeb30a4f
    vmsr fpscr, r3
    .inst.w 0xeeb30a6f
    movw r3, #0x0
    movt r3, #0xc0
    vmsr fpscr, r3
    .inst.w 0xeeb30a60
    vmsr fpscr, r3
    .inst.w 0xeeb30a41
    vmsr fpscr, r3
    .inst.w 0xeeb30a61
    vmsr fpscr, r3
    .inst.w 0xeeb30a42
    vmsr fpscr, r3
    .inst.w 0xeeb30a62
    vmsr fpscr, r3
    .inst.w 0xeeb30a43
    vmsr fpscr, r3
    .inst.w 0xeeb30a63
    vmsr fpscr, r3
    .inst.w 0xeeb30a44
    vmsr fpscr, r3
    .inst.w 0xeeb30a64
    vmsr fpscr, r3
    .inst.w 0xeeb30a45
    vmsr fpscr, r3
    .inst.w 0xeeb30a65
    vmsr fpscr, r3
    .inst.w 0xeeb30a46
    vmsr fpscr, r3
    .inst.w 0xeeb30a66
    vmsr fpscr, r3
    .inst.w 0xeeb30a47
    vmsr fpscr, r3
    .inst.w 0xeeb30a67
    vmsr fpscr, r3
    .inst.w 0xeeb30a48
    vmsr fpscr, r3
    .inst.w 0xeeb30a68
    vmsr fpscr, r3
    .inst.w 0xeeb30a49
    vmsr fpscr, r3
    .inst.w 0xeeb30a69
    vmsr fpscr, r3
    .inst.w 0xeeb30a4a
    vmsr fpscr, r3
    .inst.w 0xeeb30a6a
    vmsr fpscr, r3
    .inst.w 0xeeb30a4b
    vmsr fpscr, r3
    .inst.w 0xeeb30a6b
    vmsr fpscr, r3
    .inst.w 0xeeb30a4c
    vmsr fpscr, r3
    .inst.w 0xeeb30a6c
    vmsr fpscr, r3
    .inst.w 0xeeb30a4d
    vmsr fpscr, r3
    .inst.w 0xeeb30a6d
    vmsr fpscr, r3
    .inst.w 0xeeb30a4e
    vmsr fpscr, r3
    .inst.w 0xeeb30a6e
    vmsr fpscr, r3
    .inst.w 0xeeb30a4f
    vmsr fpscr, r3
    .inst.w 0xeeb30a6f
    movw r3, #0x0
    movt r3, #0x100
    vmsr fpscr, r3
    .inst.w 0xeeb30a60
    vmsr fpscr, r3
    .inst.w 0xeeb30a41
    vmsr fpscr, r3
    .inst.w 0xeeb30a61
    vmsr fpscr, r3
    .inst.w 0xeeb30a42
    vmsr fpscr, r3
    .inst.w 0xeeb30a62
    vmsr fpscr, r3
    .inst.w 0xeeb30a43
    vmsr fpscr, r3
    .inst.w 0xeeb30a63
    vmsr fpscr, r3
    .inst.w 0xeeb30a44
    vmsr fpscr, r3
    .inst.w 0xeeb30a64
    vmsr fpscr, r3
    .inst.w 0xeeb30a45
    vmsr fpscr, r3
    .inst.w 0xeeb30a65
    vmsr fpscr, r3
    .inst.w 0xeeb30a46
    vmsr fpscr, r3
    .inst.w 0xeeb30a66
    vmsr fpscr, r3
    .inst.w 0xeeb30a47
    vmsr fpscr, r3
    .inst.w 0xeeb30a67
    vmsr fpscr, r3
    .inst.w 0xeeb30a48
    vmsr fpscr, r3
    .inst.w 0xeeb30a68
    vmsr fpscr, r3
    .inst.w 0xeeb30a49
    vmsr fpscr, r3
    .inst.w 0xeeb30a69
    vmsr fpscr, r3
    .inst.w 0xeeb30a4a
    vmsr fpscr, r3
    .inst.w 0xeeb30a6a
    vmsr fpscr, r3
    .inst.w 0xeeb30a4b
    vmsr fpscr, r3
    .inst.w 0xeeb30a6b
    vmsr fpscr, r3
    .inst.w 0xeeb30a4c
    vmsr fpscr, r3
    .inst.w 0xeeb30a6c
    vmsr fpscr, r3
    .inst.w 0xeeb30a4d
    vmsr fpscr, r3
    .inst.w 0xeeb30a6d
    vmsr fpscr, r3
    .inst.w 0xeeb30a4e
    vmsr fpscr, r3
    .inst.w 0xeeb30a6e
    vmsr fpscr, r3
    .inst.w 0xeeb30a4f
    vmsr fpscr, r3
    .inst.w 0xeeb30a6f
    movw r3, #0x0
    movt r3, #0x140
    vmsr fpscr, r3
    .inst.w 0xeeb30a60
    vmsr fpscr, r3
    .inst.w 0xeeb30a41
    vmsr fpscr, r3
    .inst.w 0xeeb30a61
    vmsr fpscr, r3
    .inst.w 0xeeb30a42
    vmsr fpscr, r3
    .inst.w 0xeeb30a62
    vmsr fpscr, r3
    .inst.w 0xeeb30a43
    vmsr fpscr, r3
    .inst.w 0xeeb30a63
    vmsr fpscr, r3
    .inst.w 0xeeb30a44
    vmsr fpscr, r3
    .inst.w 0xeeb30a64
    vmsr fpscr, r3
    .inst.w 0xeeb30a45
    vmsr fpscr, r3
    .inst.w 0xeeb30a65
    vmsr fpscr, r3
    .inst.w 0xeeb30a46
    vmsr fpscr, r3
    .inst.w 0xeeb30a66
    vmsr fpscr, r3
    .inst.w 0xeeb30a47
    vmsr fpscr, r3
    .inst.w 0xeeb30a67
    vmsr fpscr, r3
    .inst.w 0xeeb30a48
    vmsr fpscr, r3
    .inst.w 0xeeb30a68
    vmsr fpscr, r3
    .inst.w 0xeeb30a49
    vmsr fpscr, r3
    .inst.w 0xeeb30a69
    vmsr fpscr, r3
    .inst.w 0xeeb30a4a
    vmsr fpscr, r3
    .inst.w 0xeeb30a6a
    vmsr fpscr, r3
    .inst.w 0xeeb30a4b
    vmsr fpscr, r3
    .inst.w 0xeeb30a6b
    vmsr fpscr, r3
    .inst.w 0xeeb30a4c
    vmsr fpscr, r3
    .inst.w 0xeeb30a6c
    vmsr fpscr, r3
    .inst.w 0xeeb30a4d
    vmsr fpscr, r3
    .inst.w 0xeeb30a6d
    vmsr fpscr, r3
    .inst.w 0xeeb30a4e
    vmsr fpscr, r3
    .inst.w 0xeeb30a6e
    vmsr fpscr, r3
    .inst.w 0xeeb30a4f
    vmsr fpscr, r3
    .inst.w 0xeeb30a6f
    movw r3, #0x0
    movt r3, #0x180
    vmsr fpscr, r3
    .inst.w 0xeeb30a60
    vmsr fpscr, r3
    .inst.w 0xeeb30a41
    vmsr fpscr, r3
    .inst.w 0xeeb30a61
    vmsr fpscr, r3
    .inst.w 0xeeb30a42
    vmsr fpscr, r3
    .inst.w 0xeeb30a62
    vmsr fpscr, r3
    .inst.w 0xeeb30a43
    vmsr fpscr, r3
    .inst.w 0xeeb30a63
    vmsr fpscr, r3
    .inst.w 0xeeb30a44
    vmsr fpscr, r3
    .inst.w 0xeeb30a64
    vmsr fpscr, r3
    .inst.w 0xeeb30a45
    vmsr fpscr, r3
    .inst.w 0xeeb30a65
    vmsr fpscr, r3
    .inst.w 0xeeb30a46
    vmsr fpscr, r3
    .inst.w 0xeeb30a66
    vmsr fpscr, r3
    .inst.w 0xeeb30a47
    vmsr fpscr, r3
    .inst.w 0xeeb30a67
    vmsr fpscr, r3
    .inst.w 0xeeb30a48
    vmsr fpscr, r3
    .inst.w 0xeeb30a68
    vmsr fpscr, r3
    .inst.w 0xeeb30a49
    vmsr fpscr, r3
    .inst.w 0xeeb30a69
    vmsr fpscr, r3
    .inst.w 0xeeb30a4a
    vmsr fpscr, r3
    .inst.w 0xeeb30a6a
    vmsr fpscr, r3
    .inst.w 0xeeb30a4b
    vmsr fpscr, r3
    .inst.w 0xeeb30a6b
    vmsr fpscr, r3
    .inst.w 0xeeb30a4c
    vmsr fpscr, r3
    .inst.w 0xeeb30a6c
    vmsr fpscr, r3
    .inst.w 0xeeb30a4d
    vmsr fpscr, r3
    .inst.w 0xeeb30a6d
    vmsr fpscr, r3
    .inst.w 0xeeb30a4e
    vmsr fpscr, r3
    .inst.w 0xeeb30a6e
    vmsr fpscr, r3
    .inst.w 0xeeb30a4f
    vmsr fpscr, r3
    .inst.w 0xeeb30a6f
    movw r3, #0x0
    movt r3, #0x1c0
    vmsr fpscr, r3
    .inst.w 0xeeb30a60
    vmsr fpscr, r3
    .inst.w 0xeeb30a41
    vmsr fpscr, r3
    .inst.w 0xeeb30a61
    vmsr fpscr, r3
    .inst.w 0xeeb30a42
    vmsr fpscr, r3
    .inst.w 0xeeb30a62
    vmsr fpscr, r3
    .inst.w 0xeeb30a43
    vmsr fpscr, r3
    .inst.w 0xeeb30a63
    vmsr fpscr, r3
    .inst.w 0xeeb30a44
    vmsr fpscr, r3
    .inst.w 0xeeb30a64
    vmsr fpscr, r3
    .inst.w 0xeeb30a45
    vmsr fpscr, r3
    .inst.w 0xeeb30a65
    vmsr fpscr, r3
    .inst.w 0xeeb30a46
    vmsr fpscr, r3
    .inst.w 0xeeb30a66
    vmsr fpscr, r3
    .inst.w 0xeeb30a47
    vmsr fpscr, r3
    .inst.w 0xeeb30a67
    vmsr fpscr, r3
    .inst.w 0xeeb30a48
    vmsr fpscr, r3
    .inst.w 0xeeb30a68
    vmsr fpscr, r3
    .inst.w 0xeeb30a49
    vmsr fpscr, r3
    .inst.w 0xeeb30a69
    vmsr fpscr, r3
    .inst.w 0xeeb30a4a
    vmsr fpscr, r3
    .inst.w 0xeeb30a6a
    vmsr fpscr, r3
    .inst.w 0xeeb30a4b
    vmsr fpscr, r3
    .inst.w 0xeeb30a6b
    vmsr fpscr, r3
    .inst.w 0xeeb30a4c
    vmsr fpscr, r3
    .inst.w 0xeeb30a6c
    vmsr fpscr, r3
    .inst.w 0xeeb30a4d
    vmsr fpscr, r3
    .inst.w 0xeeb30a6d
    vmsr fpscr, r3
    .inst.w 0xeeb30a4e
    vmsr fpscr, r3
    .inst.w 0xeeb30a6e
    vmsr fpscr, r3
    .inst.w 0xeeb30a4f
    vmsr fpscr, r3
    .inst.w 0xeeb30a6f
    movw r3, #0x0
    movt r3, #0x400
    vmsr fpscr, r3
    .inst.w 0xeeb30a60
    vmsr fpscr, r3
    .inst.w 0xeeb30a41
    vmsr fpscr, r3
    .inst.w 0xeeb30a61
    vmsr fpscr, r3
    .inst.w 0xeeb30a42
    vmsr fpscr, r3
    .inst.w 0xeeb30a62
    vmsr fpscr, r3
    .inst.w 0xeeb30a43
    vmsr fpscr, r3
    .inst.w 0xeeb30a63
    vmsr fpscr, r3
    .inst.w 0xeeb30a44
    vmsr fpscr, r3
    .inst.w 0xeeb30a64
    vmsr fpscr, r3
    .inst.w 0xeeb30a45
    vmsr fpscr, r3
    .inst.w 0xeeb30a65
    vmsr fpscr, r3
    .inst.w 0xeeb30a46
    vmsr fpscr, r3
    .inst.w 0xeeb30a66
    vmsr fpscr, r3
    .inst.w 0xeeb30a47
    vmsr fpscr, r3
    .inst.w 0xeeb30a67
    vmsr fpscr, r3
    .inst.w 0xeeb30a48
    vmsr fpscr, r3
    .inst.w 0xeeb30a68
    vmsr fpscr, r3
    .inst.w 0xeeb30a49
    vmsr fpscr, r3
    .inst.w 0xeeb30a69
    vmsr fpscr, r3
    .inst.w 0xeeb30a4a
    vmsr fpscr, r3
    .inst.w 0xeeb30a6a
    vmsr fpscr, r3
    .inst.w 0xeeb30a4b
    vmsr fpscr, r3
    .inst.w 0xeeb30a6b
    vmsr fpscr, r3
    .inst.w 0xeeb30a4c
    vmsr fpscr, r3
    .inst.w 0xeeb30a6c
    vmsr fpscr, r3
    .inst.w 0xeeb30a4d
    vmsr fpscr, r3
    .inst.w 0xeeb30a6d
    vmsr fpscr, r3
    .inst.w 0xeeb30a4e
    vmsr fpscr, r3
    .inst.w 0xeeb30a6e
    vmsr fpscr, r3
    .inst.w 0xeeb30a4f
    vmsr fpscr, r3
    .inst.w 0xeeb30a6f
    movw r3, #0x0
    movt r3, #0x440
    vmsr fpscr, r3
    .inst.w 0xeeb30a60
    vmsr fpscr, r3
    .inst.w 0xeeb30a41
    vmsr fpscr, r3
    .inst.w 0xeeb30a61
    vmsr fpscr, r3
    .inst.w 0xeeb30a42
    vmsr fpscr, r3
    .inst.w 0xeeb30a62
    vmsr fpscr, r3
    .inst.w 0xeeb30a43
    vmsr fpscr, r3
    .inst.w 0xeeb30a63
    vmsr fpscr, r3
    .inst.w 0xeeb30a44
    vmsr fpscr, r3
    .inst.w 0xeeb30a64
    vmsr fpscr, r3
    .inst.w 0xeeb30a45
    vmsr fpscr, r3
    .inst.w 0xeeb30a65
    vmsr fpscr, r3
    .inst.w 0xeeb30a46
    vmsr fpscr, r3
    .inst.w 0xeeb30a66
    vmsr fpscr, r3
    .inst.w 0xeeb30a47
    vmsr fpscr, r3
    .inst.w 0xeeb30a67
    vmsr fpscr, r3
    .inst.w 0xeeb30a48
    vmsr fpscr, r3
    .inst.w 0xeeb30a68
    vmsr fpscr, r3
    .inst.w 0xeeb30a49
    vmsr fpscr, r3
    .inst.w 0xeeb30a69
    vmsr fpscr, r3
    .inst.w 0xeeb30a4a
    vmsr fpscr, r3
    .inst.w 0xeeb30a6a
    vmsr fpscr, r3
    .inst.w 0xeeb30a4b
    vmsr fpscr, r3
    .inst.w 0xeeb30a6b
    vmsr fpscr, r3
    .inst.w 0xeeb30a4c
    vmsr fpscr, r3
    .inst.w 0xeeb30a6c
    vmsr fpscr, r3
    .inst.w 0xeeb30a4d
    vmsr fpscr, r3
    .inst.w 0xeeb30a6d
    vmsr fpscr, r3
    .inst.w 0xeeb30a4e
    vmsr fpscr, r3
    .inst.w 0xeeb30a6e
    vmsr fpscr, r3
    .inst.w 0xeeb30a4f
    vmsr fpscr, r3
    .inst.w 0xeeb30a6f
    movw r3, #0x0
    movt r3, #0x480
    vmsr fpscr, r3
    .inst.w 0xeeb30a60
    vmsr fpscr, r3
    .inst.w 0xeeb30a41
    vmsr fpscr, r3
    .inst.w 0xeeb30a61
    vmsr fpscr, r3
    .inst.w 0xeeb30a42
    vmsr fpscr, r3
    .inst.w 0xeeb30a62
    vmsr fpscr, r3
    .inst.w 0xeeb30a43
    vmsr fpscr, r3
    .inst.w 0xeeb30a63
    vmsr fpscr, r3
    .inst.w 0xeeb30a44
    vmsr fpscr, r3
    .inst.w 0xeeb30a64
    vmsr fpscr, r3
    .inst.w 0xeeb30a45
    vmsr fpscr, r3
    .inst.w 0xeeb30a65
    vmsr fpscr, r3
    .inst.w 0xeeb30a46
    vmsr fpscr, r3
    .inst.w 0xeeb30a66
    vmsr fpscr, r3
    .inst.w 0xeeb30a47
    vmsr fpscr, r3
    .inst.w 0xeeb30a67
    vmsr fpscr, r3
    .inst.w 0xeeb30a48
    vmsr fpscr, r3
    .inst.w 0xeeb30a68
    vmsr fpscr, r3
    .inst.w 0xeeb30a49
    vmsr fpscr, r3
    .inst.w 0xeeb30a69
    vmsr fpscr, r3
    .inst.w 0xeeb30a4a
    vmsr fpscr, r3
    .inst.w 0xeeb30a6a
    vmsr fpscr, r3
    .inst.w 0xeeb30a4b
    vmsr fpscr, r3
    .inst.w 0xeeb30a6b
    vmsr fpscr, r3
    .inst.w 0xeeb30a4c
    vmsr fpscr, r3
    .inst.w 0xeeb30a6c
    vmsr fpscr, r3
    .inst.w 0xeeb30a4d
    vmsr fpscr, r3
    .inst.w 0xeeb30a6d
    vmsr fpscr, r3
    .inst.w 0xeeb30a4e
    vmsr fpscr, r3
    .inst.w 0xeeb30a6e
    vmsr fpscr, r3
    .inst.w 0xeeb30a4f
    vmsr fpscr, r3
    .inst.w 0xeeb30a6f
    movw r3, #0x0
    movt r3, #0x4c0
    vmsr fpscr, r3
    .inst.w 0xeeb30a60
    vmsr fpscr, r3
    .inst.w 0xeeb30a41
    vmsr fpscr, r3
    .inst.w 0xeeb30a61
    vmsr fpscr, r3
    .inst.w 0xeeb30a42
    vmsr fpscr, r3
    .inst.w 0xeeb30a62
    vmsr fpscr, r3
    .inst.w 0xeeb30a43
    vmsr fpscr, r3
    .inst.w 0xeeb30a63
    vmsr fpscr, r3
    .inst.w 0xeeb30a44
    vmsr fpscr, r3
    .inst.w 0xeeb30a64
    vmsr fpscr, r3
    .inst.w 0xeeb30a45
    vmsr fpscr, r3
    .inst.w 0xeeb30a65
    vmsr fpscr, r3
    .inst.w 0xeeb30a46
    vmsr fpscr, r3
    .inst.w 0xeeb30a66
    vmsr fpscr, r3
    .inst.w 0xeeb30a47
    vmsr fpscr, r3
    .inst.w 0xeeb30a67
    vmsr fpscr, r3
    .inst.w 0xeeb30a48
    vmsr fpscr, r3
    .inst.w 0xeeb30a68
    vmsr fpscr, r3
    .inst.w 0xeeb30a49
    vmsr fpscr, r3
    .inst.w 0xeeb30a69
    vmsr fpscr, r3
    .inst.w 0xeeb30a4a
    vmsr fpscr, r3
    .inst.w 0xeeb30a6a
    vmsr fpscr, r3
    .inst.w 0xeeb30a4b
    vmsr fpscr, r3
    .inst.w 0xeeb30a6b
    vmsr fpscr, r3
    .inst.w 0xeeb30a4c
    vmsr fpscr, r3
    .inst.w 0xeeb30a6c
    vmsr fpscr, r3
    .inst.w 0xeeb30a4d
    vmsr fpscr, r3
    .inst.w 0xeeb30a6d
    vmsr fpscr, r3
    .inst.w 0xeeb30a4e
    vmsr fpscr, r3
    .inst.w 0xeeb30a6e
    vmsr fpscr, r3
    .inst.w 0xeeb30a4f
    vmsr fpscr, r3
    .inst.w 0xeeb30a6f
    movw r3, #0x0
    movt r3, #0x500
    vmsr fpscr, r3
    .inst.w 0xeeb30a60
    vmsr fpscr, r3
    .inst.w 0xeeb30a41
    vmsr fpscr, r3
    .inst.w 0xeeb30a61
    vmsr fpscr, r3
    .inst.w 0xeeb30a42
    vmsr fpscr, r3
    .inst.w 0xeeb30a62
    vmsr fpscr, r3
    .inst.w 0xeeb30a43
    vmsr fpscr, r3
    .inst.w 0xeeb30a63
    vmsr fpscr, r3
    .inst.w 0xeeb30a44
    vmsr fpscr, r3
    .inst.w 0xeeb30a64
    vmsr fpscr, r3
    .inst.w 0xeeb30a45
    vmsr fpscr, r3
    .inst.w 0xeeb30a65
    vmsr fpscr, r3
    .inst.w 0xeeb30a46
    vmsr fpscr, r3
    .inst.w 0xeeb30a66
    vmsr fpscr, r3
    .inst.w 0xeeb30a47
    vmsr fpscr, r3
    .inst.w 0xeeb30a67
    vmsr fpscr, r3
    .inst.w 0xeeb30a48
    vmsr fpscr, r3
    .inst.w 0xeeb30a68
    vmsr fpscr, r3
    .inst.w 0xeeb30a49
    vmsr fpscr, r3
    .inst.w 0xeeb30a69
    vmsr fpscr, r3
    .inst.w 0xeeb30a4a
    vmsr fpscr, r3
    .inst.w 0xeeb30a6a
    vmsr fpscr, r3
    .inst.w 0xeeb30a4b
    vmsr fpscr, r3
    .inst.w 0xeeb30a6b
    vmsr fpscr, r3
    .inst.w 0xeeb30a4c
    vmsr fpscr, r3
    .inst.w 0xeeb30a6c
    vmsr fpscr, r3
    .inst.w 0xeeb30a4d
    vmsr fpscr, r3
    .inst.w 0xeeb30a6d
    vmsr fpscr, r3
    .inst.w 0xeeb30a4e
    vmsr fpscr, r3
    .inst.w 0xeeb30a6e
    vmsr fpscr, r3
    .inst.w 0xeeb30a4f
    vmsr fpscr, r3
    .inst.w 0xeeb30a6f
    movw r3, #0x0
    movt r3, #0x540
    vmsr fpscr, r3
    .inst.w 0xeeb30a60
    vmsr fpscr, r3
    .inst.w 0xeeb30a41
    vmsr fpscr, r3
    .inst.w 0xeeb30a61
    vmsr fpscr, r3
    .inst.w 0xeeb30a42
    vmsr fpscr, r3
    .inst.w 0xeeb30a62
    vmsr fpscr, r3
    .inst.w 0xeeb30a43
    vmsr fpscr, r3
    .inst.w 0xeeb30a63
    vmsr fpscr, r3
    .inst.w 0xeeb30a44
    vmsr fpscr, r3
    .inst.w 0xeeb30a64
    vmsr fpscr, r3
    .inst.w 0xeeb30a45
    vmsr fpscr, r3
    .inst.w 0xeeb30a65
    vmsr fpscr, r3
    .inst.w 0xeeb30a46
    vmsr fpscr, r3
    .inst.w 0xeeb30a66
    vmsr fpscr, r3
    .inst.w 0xeeb30a47
    vmsr fpscr, r3
    .inst.w 0xeeb30a67
    vmsr fpscr, r3
    .inst.w 0xeeb30a48
    vmsr fpscr, r3
    .inst.w 0xeeb30a68
    vmsr fpscr, r3
    .inst.w 0xeeb30a49
    vmsr fpscr, r3
    .inst.w 0xeeb30a69
    vmsr fpscr, r3
    .inst.w 0xeeb30a4a
    vmsr fpscr, r3
    .inst.w 0xeeb30a6a
    vmsr fpscr, r3
    .inst.w 0xeeb30a4b
    vmsr fpscr, r3
    .inst.w 0xeeb30a6b
    vmsr fpscr, r3
    .inst.w 0xeeb30a4c
    vmsr fpscr, r3
    .inst.w 0xeeb30a6c
    vmsr fpscr, r3
    .inst.w 0xeeb30a4d
    vmsr fpscr, r3
    .inst.w 0xeeb30a6d
    vmsr fpscr, r3
    .inst.w 0xeeb30a4e
    vmsr fpscr, r3
    .inst.w 0xeeb30a6e
    vmsr fpscr, r3
    .inst.w 0xeeb30a4f
    vmsr fpscr, r3
    .inst.w 0xeeb30a6f
    movw r3, #0x0
    movt r3, #0x580
    vmsr fpscr, r3
    .inst.w 0xeeb30a60
    vmsr fpscr, r3
    .inst.w 0xeeb30a41
    vmsr fpscr, r3
    .inst.w 0xeeb30a61
    vmsr fpscr, r3
    .inst.w 0xeeb30a42
    vmsr fpscr, r3
    .inst.w 0xeeb30a62
    vmsr fpscr, r3
    .inst.w 0xeeb30a43
    vmsr fpscr, r3
    .inst.w 0xeeb30a63
    vmsr fpscr, r3
    .inst.w 0xeeb30a44
    vmsr fpscr, r3
    .inst.w 0xeeb30a64
    vmsr fpscr, r3
    .inst.w 0xeeb30a45
    vmsr fpscr, r3
    .inst.w 0xeeb30a65
    vmsr fpscr, r3
    .inst.w 0xeeb30a46
    vmsr fpscr, r3
    .inst.w 0xeeb30a66
    vmsr fpscr, r3
    .inst.w 0xeeb30a47
    vmsr fpscr, r3
    .inst.w 0xeeb30a67
    vmsr fpscr, r3
    .inst.w 0xeeb30a48
    vmsr fpscr, r3
    .inst.w 0xeeb30a68
    vmsr fpscr, r3
    .inst.w 0xeeb30a49
    vmsr fpscr, r3
    .inst.w 0xeeb30a69
    vmsr fpscr, r3
    .inst.w 0xeeb30a4a
    vmsr fpscr, r3
    .inst.w 0xeeb30a6a
    vmsr fpscr, r3
    .inst.w 0xeeb30a4b
    vmsr fpscr, r3
    .inst.w 0xeeb30a6b
    vmsr fpscr, r3
    .inst.w 0xeeb30a4c
    vmsr fpscr, r3
    .inst.w 0xeeb30a6c
    vmsr fpscr, r3
    .inst.w 0xeeb30a4d
    vmsr fpscr, r3
    .inst.w 0xeeb30a6d
    vmsr fpscr, r3
    .inst.w 0xeeb30a4e
    vmsr fpscr, r3
    .inst.w 0xeeb30a6e
    vmsr fpscr, r3
    .inst.w 0xeeb30a4f
    vmsr fpscr, r3
    .inst.w 0xeeb30a6f
    movw r3, #0x0
    movt r3, #0x5c0
    vmsr fpscr, r3
    .inst.w 0xeeb30a60
    vmsr fpscr, r3
    .inst.w 0xeeb30a41
    vmsr fpscr, r3
    .inst.w 0xeeb30a61
    vmsr fpscr, r3
    .inst.w 0xeeb30a42
    vmsr fpscr, r3
    .inst.w 0xeeb30a62
    vmsr fpscr, r3
    .inst.w 0xeeb30a43
    vmsr fpscr, r3
    .inst.w 0xeeb30a63
    vmsr fpscr, r3
    .inst.w 0xeeb30a44
    vmsr fpscr, r3
    .inst.w 0xeeb30a64
    vmsr fpscr, r3
    .inst.w 0xeeb30a45
    vmsr fpscr, r3
    .inst.w 0xeeb30a65
    vmsr fpscr, r3
    .inst.w 0xeeb30a46
    vmsr fpscr, r3
    .inst.w 0xeeb30a66
    vmsr fpscr, r3
    .inst.w 0xeeb30a47
    vmsr fpscr, r3
    .inst.w 0xeeb30a67
    vmsr fpscr, r3
    .inst.w 0xeeb30a48
    vmsr fpscr, r3
    .inst.w 0xeeb30a68
    vmsr fpscr, r3
    .inst.w 0xeeb30a49
    vmsr fpscr, r3
    .inst.w 0xeeb30a69
    vmsr fpscr, r3
    .inst.w 0xeeb30a4a
    vmsr fpscr, r3
    .inst.w 0xeeb30a6a
    vmsr fpscr, r3
    .inst.w 0xeeb30a4b
    vmsr fpscr, r3
    .inst.w 0xeeb30a6b
    vmsr fpscr, r3
    .inst.w 0xeeb30a4c
    vmsr fpscr, r3
    .inst.w 0xeeb30a6c
    vmsr fpscr, r3
    .inst.w 0xeeb30a4d
    vmsr fpscr, r3
    .inst.w 0xeeb30a6d
    vmsr fpscr, r3
    .inst.w 0xeeb30a4e
    vmsr fpscr, r3
    .inst.w 0xeeb30a6e
    vmsr fpscr, r3
    .inst.w 0xeeb30a4f
    vmsr fpscr, r3
    .inst.w 0xeeb30a6f
