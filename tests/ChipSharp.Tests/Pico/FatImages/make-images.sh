#!/usr/bin/env bash
# make-images.sh - rebuild every FAT test image from nothing (Git Bash on Windows): FAT12, FAT16 and FAT32.
#
#   bash make-images.sh [OUTDIR]        (default OUTDIR = directory of this script)
#
# Tools (see ../work/tools.md): mtools 4.0.50 (native ucrt64), dosfstools 4.2 (MSYS2),
# 7-Zip 26.06, pyfatfs 1.1.0 venv. Writers: mkfs.fat / mformat / mcopy / mmd / mdel and
# fatimg.py (MBR, FSInfo/BPB patches). Readers for the manifest: pyfatfs + 7-Zip + the
# fatimg.py raw parser, cross-checked against the staged content tree; fsck.fat -n -v.
#
# Deterministic: fixed volume IDs (mkfs.fat -i after --invariant, mformat -N), fixed
# timestamps (SOURCE_DATE_EPOCH for mtools, --invariant for mkfs.fat, TZ=UTC0), gzip -n.
# KEEP_BUILD=1 keeps the staging directory (content trees) in OUTDIR/_build.
set -euo pipefail
export MSYS_NO_PATHCONV=1          # Git Bash: don't rewrite '::/DATA' or 'img@@1M' arguments

HERE="$(cd "$(dirname "$0")" && pwd)"
OUTDIR="$(mkdir -p "${1:-$HERE}" && cd "${1:-$HERE}" && pwd)"
MT=/d/Tools/mtools/bin
DOSFS=/d/Tools/dosfstools/usr/bin
SEVENZIP='D:\Tools\7zip\7z.exe'
PY=/d/Tools/pyfatfs/Scripts/python.exe
FATIMG="$(cygpath -w "$HERE/fatimg.py")"

export TZ=UTC0
export SOURCE_DATE_EPOCH=1767225600   # 2026-01-01 00:00:00 UTC, used by mtools as "now"
export MTOOLS_SKIP_CHECK=1            # mtools: don't reject geometries that are not floppy/CHS-exact
BUILD="$OUTDIR/_build"
rm -rf "$BUILD"; mkdir -p "$BUILD/content"
: > "$BUILD/mtoolsrc"; export MTOOLSRC="$(cygpath -w "$BUILD/mtoolsrc")"   # ignore any user ~/.mtoolsrc
cd "$BUILD"
rm -f "$OUTDIR"/*.img "$OUTDIR"/*.img.gz "$OUTDIR"/manifest.json "$OUTDIR"/SHA256SUMS

fat()     { "$PY" -I "$FATIMG" "$@"; }
mkfsfat() { "$DOSFS/mkfs.fat.exe" "$@" >/dev/null; }
mt()      { local t=$1; shift; "$MT/$t.exe" "$@"; }

# content NAME CLUSTER_BYTES: stage the standard file set as content/NAME/
content() { fat content "content/$1" "$2"; }

# populate IMG NAME: copy content/NAME/ into IMG ("file.img" or "file.img@@1M") in a fixed order
populate() {
  local img=$1 c=content/$2 f
  for f in HELLO.TXT SECTOR.BIN CLUSTER.BIN CLUSTP1.BIN PATTERN.BIN EMPTY.TXT "Long file name.txt" lower.txt; do
    mt mcopy -i "$img" "$c/$f" "::/$f"
  done
  mt mmd -i "$img" ::/DATA
  mt mcopy -i "$img" "$c/DATA/README.TXT" ::/DATA/README.TXT
  mt mcopy -i "$img" "$c/DATA/NUMBERS.TXT" ::/DATA/NUMBERS.TXT
  mt mmd -i "$img" ::/DATA/LOGS
  mt mcopy -i "$img" "$c/DATA/LOGS/LOG1.TXT" ::/DATA/LOGS/LOG1.TXT
}

# free_clusters IMG -> number of free clusters (counted from the FAT by fatimg.py)
free_clusters() { fat info "$1" --json | "$PY" -I -c "import json,sys; print(json.load(sys.stdin)['free_clusters'])"; }

# fill IMG NAME CLUSTER LEAVE: add FILL.BIN so that LEAVE clusters stay free
fill() {
  local img=$1 name=$2 cl=$3 leave=$4 free
  free=$(free_clusters "$img")
  fat gen "content/$name/FILL.BIN" $(( (free - leave) * cl )) --seed 4
  mt mcopy -i "$img" "content/$name/FILL.BIN" ::/FILL.BIN
}

# fragment IMG NAME CLUSTER [fat32]: write A,B,C (8 clusters each), delete B, write FRAG.BIN
# (20 clusters + 100 bytes). On FAT32 mtools continues after the FSInfo Nxt_Free hint, so the hint
# is reset to 2 after the delete to make it reuse B's gap.
fragment() {
  local img=$1 name=$2 cl=$3 fat32=${4:-} f s=5
  for f in A B C; do fat gen "tmp-$f.BIN" $(( 8 * cl )) --seed $s; s=$((s + 1))
    mt mcopy -i "$img" "tmp-$f.BIN" "::/$f.BIN"; done
  cp tmp-A.BIN "content/$name/A.BIN"; cp tmp-C.BIN "content/$name/C.BIN"
  mt mdel -i "$img" ::/B.BIN
  [ -z "$fat32" ] || fat fsinfo "$img" --next 2 >/dev/null
  fat gen "content/$name/FRAG.BIN" $(( 20 * cl + 100 )) --seed 8
  mt mcopy -i "$img" "content/$name/FRAG.BIN" ::/FRAG.BIN
  rm -f tmp-A.BIN tmp-B.BIN tmp-C.BIN
}
# All paths handed to fat/mt below are relative to $BUILD: with MSYS_NO_PATHCONV=1 a /c/... path
# would reach the Windows programs unconverted (and Python would read it as C:\c\...).

echo "== fat16-super.img: FAT16 superfloppy, 9 MiB, 2 KiB clusters (mkfs.fat)"
content fat16-super 2048
mkfsfat -C -F 16 -S 512 -s 4 -n CHIPSHARP --invariant -i C5A71601 fat16-super.img 9216
populate fat16-super.img fat16-super

echo "== fat16-mbr.img: 16 MiB, MBR type 0x06 at LBA 2048, FAT16 512 B clusters (mkfs.fat --offset)"
content fat16-mbr 512
fat mbr fat16-mbr.img $((16 * 1048576)) 2048 30720 0x06 --disk-sig C5A71602
mkfsfat -F 16 -S 512 -s 1 -n CHIPSHARP --invariant -i C5A71602 --offset 2048 -h 2048 fat16-mbr.img 15360
populate fat16-mbr.img@@1M fat16-mbr

echo "== fat16-mformat.img: 12 MiB, MBR type 0x0E at LBA 2048, FAT16 1 KiB clusters (mformat)"
content fat16-mformat 1024
fat mbr fat16-mformat.img $((12 * 1048576)) 2048 22528 0x0E --disk-sig C5A71603
mt mformat -i fat16-mformat.img@@1M -T 22528 -h 64 -s 32 -H 2048 -c 2 -v CHIPSHARP -N C5A71603 ::
populate fat16-mformat.img@@1M fat16-mformat

echo "== fat32-super.img: FAT32 superfloppy, 33 MiB, 512 B clusters (mkfs.fat)"
content fat32-super 512
mkfsfat -C -F 32 -S 512 -s 1 -n CHIPSHARP --invariant -i C5A73201 fat32-super.img 33792
populate fat32-super.img fat32-super

echo "== fat32-mbr.img: 40 MiB, MBR type 0x0C at LBA 2048, FAT32 512 B clusters (mformat)"
content fat32-mbr 512
fat mbr fat32-mbr.img $((40 * 1048576)) 2048 79872 0x0C --disk-sig C5A73202
mt mformat -i fat32-mbr.img@@1M -F -T 79872 -h 64 -s 32 -H 2048 -c 1 -v CHIPSHARP -N C5A73202 ::
populate fat32-mbr.img@@1M fat32-mbr

echo "== fat32-mbr-mkfs.img: 40 MiB, MBR type 0x0C at LBA 2048, FAT32 512 B clusters (mkfs.fat --offset)"
content fat32-mbr-mkfs 512
fat mbr fat32-mbr-mkfs.img $((40 * 1048576)) 2048 79872 0x0C --disk-sig C5A73203
mkfsfat -F 32 -S 512 -s 1 -n CHIPSHARP --invariant -i C5A73203 --offset 2048 -h 2048 fat32-mbr-mkfs.img 39936
populate fat32-mbr-mkfs.img@@1M fat32-mbr-mkfs

echo "== fat16-full.img: FAT16 superfloppy 4 MiB, 512 B clusters, 5 clusters left free"
content fat16-full 512
mkfsfat -C -F 16 -S 512 -s 1 -n CHIPSHARP --invariant -i C5A71604 fat16-full.img 4096
populate fat16-full.img fat16-full
fill fat16-full.img fat16-full 512 5

echo "== fat32-full.img: FAT32 superfloppy 33 MiB, 512 B clusters, 5 clusters left free"
content fat32-full 512
mkfsfat -C -F 32 -S 512 -s 1 -n CHIPSHARP --invariant -i C5A73204 fat32-full.img 33792
populate fat32-full.img fat32-full
fill fat32-full.img fat32-full 512 5

echo "== fat16-frag.img: FAT16 superfloppy 4 MiB, fragmented FRAG.BIN"
content fat16-frag 512
mkfsfat -C -F 16 -S 512 -s 1 -n CHIPSHARP --invariant -i C5A71605 fat16-frag.img 4096
populate fat16-frag.img fat16-frag
fragment fat16-frag.img fat16-frag 512

echo "== fat32-frag.img: FAT32 superfloppy 33 MiB, fragmented FRAG.BIN and root directory chain"
content fat32-frag 512
mkfsfat -C -F 32 -S 512 -s 1 -n CHIPSHARP --invariant -i C5A73205 fat32-frag.img 33792
populate fat32-frag.img fat32-frag
for i in $(seq -w 0 39); do
  fat gen "content/fat32-frag/F$i.BIN" 300 --seed $((100 + 10#$i))
  mt mcopy -i fat32-frag.img "content/fat32-frag/F$i.BIN" "::/F$i.BIN"
done
fragment fat32-frag.img fat32-frag 512 fat32

echo "== fat12-floppy.img: FAT12 1.44 MB floppy (mformat -f 1440): 2 FATs of 9 sectors, 224 root entries, 512 B clusters"
content fat12-floppy 512
mt mformat -i fat12-floppy.img -C -f 1440 -v CHIPSHARP -N C5A71201 ::
populate fat12-floppy.img fat12-floppy

echo "== fat12-mkfs.img: FAT12 superfloppy 4 MiB, 2 KiB clusters (mkfs.fat)"
content fat12-mkfs 2048
mkfsfat -C -F 12 -S 512 -s 4 -n CHIPSHARP --invariant -i C5A71202 fat12-mkfs.img 4096
populate fat12-mkfs.img fat12-mkfs

echo "== fat12-frag.img: FAT12 superfloppy 1 MiB, 512 B clusters, BIG.BIN across the FAT's sector boundaries, fragmented FRAG.BIN"
content fat12-frag 512
mkfsfat -C -F 12 -S 512 -s 1 -n CHIPSHARP --invariant -i C5A71203 fat12-frag.img 1024
populate fat12-frag.img fat12-frag
fat gen content/fat12-frag/BIG.BIN $(( 700 * 512 + 100 )) --seed 6
mt mcopy -i fat12-frag.img content/fat12-frag/BIG.BIN ::/BIG.BIN
fragment fat12-frag.img fat12-frag 512

echo "== fat32-fsinfo-unknown.img / fat32-fsinfo-bad.img (copies of fat32-super with patched FSInfo)"
for n in fat32-fsinfo-unknown fat32-fsinfo-bad; do cp fat32-super.img $n.img; cp -r content/fat32-super content/$n; done
fat fsinfo fat32-fsinfo-unknown.img --free unknown --next unknown >/dev/null
fat fsinfo fat32-fsinfo-bad.img --free 999999 --next 70000 >/dev/null   # both > cluster count (66512)

echo "== error-path images"
head -c $((4 * 1048576)) /dev/zero > blank.img
fat mbr mbr-nofs.img $((8 * 1048576)) 2048 14336 0x0C --disk-sig C5A7E001
fat mbr mbr-badbpb.img $((8 * 1048576)) 2048 14336 0x0E --disk-sig C5A7E002
mkfsfat -F 16 -S 512 -s 1 -n CHIPSHARP --invariant -i C5A7E002 --offset 2048 -h 2048 mbr-badbpb.img 7168
fat badbpb mbr-badbpb.img
mkfsfat -C -F 16 -S 512 -s 1 -n CHIPSHARP --invariant -i C5A7E003 super-badbpb.img 4096
fat badbpb super-badbpb.img

echo "== move, compress, manifest"
for f in *.img; do mv "$f" "$OUTDIR/$f"; gzip -9 -n -k -f "$OUTDIR/$f"; done
fat manifest "$(cygpath -w "$OUTDIR/manifest.json")" "$(cygpath -w "$OUTDIR")" "$(cygpath -w "$BUILD/content")" --sevenzip "$SEVENZIP"
(cd "$OUTDIR" && sha256sum *.img *.img.gz > SHA256SUMS)
cd "$OUTDIR"
[ "${KEEP_BUILD:-0}" = 1 ] || rm -rf "$BUILD"
ls -l "$OUTDIR"/*.img "$OUTDIR"/*.img.gz
