#!/bin/sh
# Builds tone_afx and its tests and runs them on the host, then as a Windows program under Wine.
# Usage: run_tests.sh [host|windows|all]
set -e
D=$(cd "$(dirname "$0")/.." && pwd)
OUT=${OUT:-/tmp/tone_afx_test}
mkdir -p "$OUT"
INC="-I$D/include -I$D/compat -I$D/src"
for d in Bass Bundle Common Eq Reverb SpectrumAnalyzer StereoWidening; do
    for s in lib src; do [ -d "$D/third_party/lvm/$d/$s" ] && INC="$INC -I$D/third_party/lvm/$d/$s"; done
done
FLAGS="-std=c++20 -O2 -D_USE_MATH_DEFINES $INC"
WRAP="-Wl,--wrap=malloc,--wrap=calloc,--wrap=realloc"
SRC=$(sed "s|^|$D/|" "$D/sources.txt")
what=${1:-all}
status=0
if [ "$what" != windows ]; then
    ${CXX:-clang++} $FLAGS $SRC "$D/tests/afx_test.cpp" $WRAP -lpthread -o "$OUT/afx_test"
    "$OUT/afx_test" || status=$?
fi
if [ "$what" != host ]; then
    python3 -m ziglang c++ -target x86_64-windows-gnu $FLAGS $SRC "$D/tests/afx_test.cpp" -o "$OUT/afx_test.exe"
    WINEDEBUG=-all wine "$OUT/afx_test.exe" || status=$?
fi
exit $status
