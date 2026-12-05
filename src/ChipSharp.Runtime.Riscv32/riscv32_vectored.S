// ChipSharp runtime for 32-bit RISC-V chips (RV32, machine mode): the vector table of a core whose mtvec is in vectored
// mode (mtvec's mode 1), such as Espressif's ESP32-C6 (and the C3 and H2: their interrupt controllers are INTC and PLIC,
// ESP-IDF's riscv/vectors_intc.S for all of them).
//
// In vectored mode an exception goes to the table's start and interrupt n (mcause 0x80000000 | n) to the start + 4 * n.
// Every entry here is a jump to the one trap entry, chipsharp_trap (riscv32_trap.S), whose dispatch reads mcause, so a
// chip in vectored mode needs nothing else: its chipsharp_chip_boot writes mtvec = chipsharp_vector_table | 1. The table
// has 32 entries, one per interrupt line of such a core (SOC_CPU_INTR_NUM 32), each a 4-byte jump (no compressed
// instructions here), and is 256-byte aligned: ESP-IDF's vectors_intc.S, "our CPU only uses the 24 MSBs of the MTVEC,
// i.e. (MTVEC & 0xffffff00)". It is in the section .vectors with the trap entry, which the target's link.vectorAlign
// aligns (256 for such a chip): the table first, so that the reset handler's direct-mode mtvec, chipsharp_trap, which a
// core whose mode bits read 1 takes as a table at chipsharp_trap & ~0xff, finds this table's first entry there.

    .section .vectors, "ax", @progbits
    .global chipsharp_vector_table
    .type chipsharp_vector_table, @function
    .balign 256
    .option push
    .option norvc
chipsharp_vector_table:
    .rept 32
    j chipsharp_trap
    .endr
    .option pop
    .size chipsharp_vector_table, . - chipsharp_vector_table
