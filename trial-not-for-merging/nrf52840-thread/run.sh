#!/bin/bash
# run.sh router|enddevice|code: two emulated boards in Renode, after build.sh. RENODE is the program of Renode 1.17.1
# (chipsharp setup has it pinned). What board A and B print goes to $WORK/<case>_a.txt and _b.txt: A's has the emulated
# network's key, so keep it out of git. 45 emulated seconds take 10 to 20 minutes
set -e
HERE=$(cd "$(dirname "$0")" && pwd); WORK=${WORK:-$HERE/work}; : "${RENODE:?}" "${CHIPSHARP_LLVM_BIN:?}"
case $1 in router) S=credentials B=two_br-ftdj/two_br;; enddevice) S=credentials B=two_be-mtdj/two_be;; code) S=code B=two_bc-mtdj/two_bc;; *) sed -n 2,4p "$0"; exit 2;; esac
at() { "$CHIPSHARP_LLVM_BIN/llvm-nm" "$WORK/img/$1.elf" | sed -n 's/^\([0-9a-f]*\) . chipsharp_ot_longest$/0x\1/p'; }
fill() { sed -e "s|{HERE}|$HERE|; s|{WORK}|$WORK|; s|{CASE}|$1|; s|{B}|$B|; s|{LONGEST_A}|$(at two_a-ftdjcomm/two_a)|; s|{LONGEST_B}|$(at $B)|"; }
rm -f "$WORK/$1"_[ab].txt; fill $1 < "$HERE/renode/board.repl" > "$WORK/board.repl"; fill $1 < "$HERE/renode/$S.resc" > "$WORK/$1.resc"
[ -p "$WORK/idle" ] || mkfifo "$WORK/idle"; exec 3<>"$WORK/idle"   # an open, silent input: at its end Renode's console would spin
"$RENODE" --disable-gui --plain --console --config "$WORK/$1.config" "$WORK/$1.resc" <&3
tail -n 2 "$WORK/$1_b.txt"
