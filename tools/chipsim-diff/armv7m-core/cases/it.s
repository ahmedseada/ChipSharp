@ IT blocks of each length and mask, the IT state seen in xPSR after each IT, and flag-setting 16-bit instructions in them
    movs r0, #1
    cmp r0, #1
    itete eq
    moveq r1, #1
    movne r1, #2
    moveq r2, #3
    movne r2, #4
    ittt ne
    addne r1, r1, #1
    addne r2, r2, #1
    addne r3, r3, #1
    itt eq
    addeq r3, r3, #7
    subeq r4, r4, #1
    cmp r0, #2
    itee gt
    movgt r5, #1
    movle r5, #2
    movle r6, #3
    it lt
    addlt r7, r7, #9
    ittee hi
    movhi r0, #1
    movhi r0, #2
    movls r0, #3
    movls r0, #4
