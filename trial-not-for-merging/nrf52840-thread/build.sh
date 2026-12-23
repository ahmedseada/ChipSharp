#!/bin/bash
# build.sh: everything the trial needs, into $WORK (default: work/ beside this file, which git ignores).
# OT_NRF528XX         a clone of ot-nrf528xx at the commit in README.md, with its submodules
# CHIPSHARP_LLVM_BIN  the bin folder of the LLVM that ChipSharp's setup pins; the .NET 10 SDK is on PATH
set -eo pipefail
HERE=$(cd "$(dirname "$0")" && pwd); export WORK=${WORK:-$HERE/work}; mkdir -p "$WORK/img" "$WORK/dll"
: "${OT_NRF528XX:?}" "${CHIPSHARP_LLVM_BIN:?}"; export CHIPSHARP_LLVM_BIN
BASE=4c2ef25f   # the ChipSharp commit the trial was made on
if [ ! -d "$WORK/repo" ]; then
    mkdir "$WORK/repo"; git -C "$(git -C "$HERE" rev-parse --show-toplevel)" archive --format=tar $BASE | tar x -C "$WORK/repo"
    sed "s|{WORK}|$WORK|" "$HERE/chipsharp.patch" | patch -s -p1 -d "$WORK/repo"
    dotnet build "$WORK/repo/src/ChipSharp.Cli" -c Release -v q -nologo
fi
python3 "$HERE/build.py" mtdj ftd ftdj
COMM=1 python3 "$HERE/build.py" ftdjcomm
SDK=$(dotnet --list-sdks | sed -n 's/^\(10[^ ]*\) \[\(.*\)\]$/\2\/\1/p' | tail -1); REF=$(ls -d "$SDK"/../../packs/Microsoft.NETCore.App.Ref/10.*/ref/net10.0 | tail -1)
one()   # one <program> <variant>: the C# program, then ChipSharp's build with that archive linked in
{
    dotnet "$SDK/Roslyn/bincore/csc.dll" -nologo -optimize+ -unsafe -langversion:latest -nullable:enable -deterministic+ -pathmap:"$HERE/programs"=/ \
        -nowarn:CS8632,CS1701,CS8019 -nostdlib+ $(ls "$REF"/*.dll | sed 's/^/-r:/') -r:"$WORK/repo/src/ChipSharp.Hardware/bin/Release/net10.0/ChipSharp.Hardware.dll" \
        -out:"$WORK/dll/$1.dll" "$HERE/programs/$1.cs"
    rm -f "$WORK/link.a"
    if [ $2 = none ]; then "$CHIPSHARP_LLVM_BIN/llvm-ar" rcs "$WORK/link.a"; else cp "$WORK/out/lib$2.a" "$WORK/link.a"; fi
    dotnet "$WORK/repo/src/ChipSharp.Cli/bin/Release/net10.0/chipsharp.dll" build --keep "$WORK/dll/$1.dll" -t nrf52840-supermini -o "$WORK/img/$1-$2"
}
one base none; one router ftd; one router ftdj; one end mtdj
one two_a ftdj; one two_br ftdj; one two_be mtdj; one two_a ftdjcomm; one two_bc mtdj
