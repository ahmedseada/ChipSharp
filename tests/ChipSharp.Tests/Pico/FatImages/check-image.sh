#!/usr/bin/env bash
# check-image.sh - independent checks of a FAT16/FAT32 image (e.g. one written by the driver under test).
#
#   bash check-image.sh IMAGE [EXPECTED_DIR]
#
# IMAGE may be a superfloppy or an MBR disk image (the FAT partition is found automatically).
# EXPECTED_DIR (optional) is a host directory whose tree must equal the image's tree exactly
# (names incl. long names, sizes, bytes). Exit code 0 only if every check passes.
# FAT_TOOLS (optional) is the folder of the tools (default /d/Tools: mtools, 7zip, pyfatfs, dosfstools).
#
# Checks: fatimg.py layout/BPB/FSInfo + raw tree walk (own parser), fsck.fat -n -v (dosfstools),
# mtools minfo/mdir (+ extract), 7-Zip test/extract, pyfatfs listing; tree comparisons when
# EXPECTED_DIR is given.
set -uo pipefail
export MSYS_NO_PATHCONV=1 MTOOLS_SKIP_CHECK=1
[ $# -ge 1 ] || { echo "usage: $0 IMAGE [EXPECTED_DIR]"; exit 2; }
HERE="$(cd "$(dirname "$0")" && pwd)"
IMG_W="$(cygpath -w "$(cd "$(dirname "$1")" && pwd)/$(basename "$1")")"
EXP="${2:-}"
T="${FAT_TOOLS:-/d/Tools}"
MT="$T/mtools/bin"
SEVENZIP="$T/7zip/7z.exe"
PY="$T/pyfatfs/Scripts/python.exe"
FSCK_W="$(cygpath -w "$T/dosfstools/usr/bin/fsck.fat.exe")"
FATIMG="$(cygpath -w "$HERE/fatimg.py")"
TMP="$(mktemp -d)"; trap 'rm -rf "$TMP"' EXIT
fail=0
step() { echo; echo "=== $*"; }
bad()  { echo "FAIL: $*"; fail=1; }

step "layout (fatimg.py info)"
"$PY" -I "$FATIMG" info "$IMG_W" || { bad "fatimg.py could not parse the image"; exit 1; }
OFF=$("$PY" -I "$FATIMG" info "$IMG_W" --json | "$PY" -I -c "import json,sys; print(json.load(sys.stdin)['volume_offset_bytes'])")
MIMG="$IMG_W@@$OFF"     # mtools image spec with the partition offset

step "raw tree (fatimg.py walk)"
"$PY" -I "$FATIMG" walk "$IMG_W" || bad "raw walk failed (broken chain / directory)"

step "structural verify (fatimg.py verify: FAT copies, dirty bit, FSInfo, chains vs sizes, cross-links, lost clusters, dot entries, names, LFN)"
"$PY" -I "$FATIMG" verify "$IMG_W" || bad "fatimg.py verify found errors"

step "fsck.fat -n -v (read-only)"
"$PY" -I "$FATIMG" fsck "$IMG_W" --fsck "$FSCK_W" || bad "fsck.fat reports problems"

step "mtools: minfo / mdir -/ -a"
"$MT/minfo.exe" -i "$MIMG" :: | sed -n '/bootsector information/,$p' || bad "minfo failed"
"$MT/mdir.exe" -/ -a -i "$MIMG" :: || bad "mdir failed"

step "pyfatfs listing"
"$PY" -I "$FATIMG" pyfat "$IMG_W" || bad "pyfatfs could not read the image"

step "7-Zip test (reads every file)"
"$SEVENZIP" t "$IMG_W" | tail -4 || bad "7-Zip test failed"

if [ -n "$EXP" ]; then
  EXP_W="$(cygpath -w "$EXP")"
  step "compare with $EXP: fatimg.py raw parser"
  "$PY" -I "$FATIMG" compare "$IMG_W" "$EXP_W" || bad "raw parser tree differs from expected"
  step "compare with $EXP: 7-Zip extract + diff -r"
  "$SEVENZIP" x -y -o"$(cygpath -w "$TMP/7z")" "$IMG_W" > /dev/null || bad "7-Zip extract failed"
  mkdir -p "$TMP/7z"; diff -r "$EXP" "$TMP/7z" && echo "MATCH" || bad "7-Zip tree differs from expected"
  step "compare with $EXP: mtools mcopy -s + diff -r"
  mkdir -p "$TMP/mt"
  # mtools reads any 'X:' prefix as an mtools drive letter, so the target must not be C:\...: cd + '.'
  if [ -n "$("$MT/mdir.exe" -b -i "$MIMG" ::/ 2>/dev/null)" ]; then
    (cd "$TMP/mt" && "$MT/mcopy.exe" -s -n -i "$MIMG" '::/*' .) || bad "mcopy extract failed"
  fi
  diff -r "$EXP" "$TMP/mt" && echo "MATCH" || bad "mtools tree differs from expected"
fi

echo
if [ $fail = 0 ]; then echo "CHECK-IMAGE: PASS"; else echo "CHECK-IMAGE: FAIL"; fi
exit $fail
