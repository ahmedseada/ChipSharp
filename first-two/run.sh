Z=<ZIG>/zig.exe; SIM=<REPO>/tools/avr-sim/run.mjs; p=$1; N=$2
$Z cc -DN=$N -O1 $p.c -o $p-$N.exe 2>&1 | grep error; w=$(./$p-$N.exe | tr -d '\r' | tr '\n' ' '); echo "== $p N=$N on the PC: $w"
for o in "-O0" "-O1" "-O2" "-Os" "-Os -mllvm -regalloc=basic"; do n="$p-$N$(echo "$o" | tr -d ' =-')"; F="-DN=$N -target avr-freestanding-none -mcpu=atmega328p $o -ffreestanding -fno-builtin -fno-sanitize=all -Wno-unused-command-line-argument"
$Z cc $F -nostdlib -Wl,-T,avr.ld $p.c -o $n.elf 2>&1 | grep -E "error" | head -3; $Z cc $F -S $p.c -o $n.s 2>/dev/null; $Z objcopy -O hex $n.elf $n.hex 2>&1 | head -2
g=$(node $SIM $n.hex --ms 100 2>&1 | grep -E 'USART0: |rror' | head -2 | sed 's/.*USART0: //' | tr -d '\r' | tr '\n' ' '); [ "$g" = "$w" ] && r=right || r=WRONG; echo "  $o: $r $g| out of reach: $(grep -cE '(std|ldd).*[YZ]\+(6[4-9]|[7-9][0-9]|1[0-9][0-9])' $n.s)"; done
