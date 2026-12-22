# LLVM 22.1.8, AVR backend: programs for the owner's reports

A carrier branch: never merge it. Nothing here has been posted; the owner decides. No ChipSharp in any of it. The compiler
is the clang 22.1.8 in Zig 0.17.1, the simulator avr8js. Each .txt has the command, the numbers, the wrong lines and the pass.

| Files | Fault | In LLVM's tracker (from searches, not a full reading) |
|---|---|---|
| first-two/args.c, args3.ll, fault1.c | a byte argument stored past Y+63 | known: 251799, 251800 |
| first-two/fault2.c | the register coalescer leaves a product in r0, the frame accesses' scratch | no report found |
| fault3.c, fault4.c, fault3-4.txt | the carry the wrong way round, in 32-bit int | 240185 has it for more than 64 bits; a comment there |
| fault5.c, fault5.txt | twice the lower half of a number loses bit 16 | not searched |
| fault6.c, fault6.txt | a signed 64-bit comparison with a number near the largest | no report found |
| fault7.ll, fault7.txt | ldi, cpi and others on r0 to r15, encoded as another register | no report found |
