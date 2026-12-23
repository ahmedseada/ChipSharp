@ steps 400
@ Data processing (shifted register) with the second halfword's bit 15 set, which should be 0: kept from Renode, ORR and
@ MOV are UNDEFINED, the others (ORN and MVN too) run as if it were clear.
    movw r1, #0x1234
    movt r1, #0x8765
    movw r2, #0x5678
    movt r2, #0x4321
    .inst.w 0xea029441 @ and type 0 imm3 1
    .inst.w 0xea02c461 @ and type 2 imm3 4
    .inst.w 0xea229441 @ bic type 0 imm3 1
    .inst.w 0xea22c461 @ bic type 2 imm3 4
    .inst.w 0xea429441 @ orr type 0 imm3 1
    .inst.w 0xea42c461 @ orr type 2 imm3 4
    .inst.w 0xea629441 @ orn type 0 imm3 1
    .inst.w 0xea62c461 @ orn type 2 imm3 4
    .inst.w 0xea829441 @ eor type 0 imm3 1
    .inst.w 0xea82c461 @ eor type 2 imm3 4
    .inst.w 0xeac29441 @ pkh type 0 imm3 1
    .inst.w 0xeac2c461 @ pkh type 2 imm3 4
    .inst.w 0xeb029441 @ add type 0 imm3 1
    .inst.w 0xeb02c461 @ add type 2 imm3 4
    .inst.w 0xeb429441 @ adc type 0 imm3 1
    .inst.w 0xeb42c461 @ adc type 2 imm3 4
    .inst.w 0xeb629441 @ sbc type 0 imm3 1
    .inst.w 0xeb62c461 @ sbc type 2 imm3 4
    .inst.w 0xeba29441 @ sub type 0 imm3 1
    .inst.w 0xeba2c461 @ sub type 2 imm3 4
    .inst.w 0xebc29441 @ rsb type 0 imm3 1
    .inst.w 0xebc2c461 @ rsb type 2 imm3 4
    .inst.w 0xea4f9441 @ mov type 0 imm3 1
    .inst.w 0xea4fc461 @ mov type 2 imm3 4
    .inst.w 0xea6f9441 @ mvn type 0 imm3 1
    .inst.w 0xea6fc461 @ mvn type 2 imm3 4
