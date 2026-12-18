#!/bin/bash
# libcelestine_branch.dylib: the beta-name answer follows CELESTINE_STEAM_BRANCH, every other lookup is untouched.
set -e
cd "$(dirname "$0")"
out=$(mktemp -d)
trap 'rm -rf "$out"' EXIT
clang -arch arm64 -dynamiclib -O2 -o "$out/libfakesteam.dylib" branch_fake_steam.c
# Bound like the game's Mono: classic bind info, dlsym in __la_symbol_ptr, flat namespace.
clang -arch arm64 -dynamiclib -O2 -Wl,-no_fixup_chains -flat_namespace -o "$out/libmonofake.dylib" branch_fake_mono.c
clang -arch arm64 -O2 -o "$out/branch_test" branch_test.c
shim=$PWD/bin/libcelestine_branch.dylib
[ -f "$shim" ] || { echo "FAIL: $shim missing"; exit 1; }
fail=0
check() { # label, expected, env assignment or nothing
    local got
    got=$(env -u CELESTINE_STEAM_BRANCH ${3:+"$3"} DYLD_INSERT_LIBRARIES="$shim" "$out/branch_test" "$out/libfakesteam.dylib" "$out/libmonofake.dylib")
    if [ "$got" = "$2" ]; then echo "ok   $1"; else echo "FAIL $1: got '$got', want '$2'"; fail=1; fi
}
check unset "1 real 7 real"
check empty "0  7 real" "CELESTINE_STEAM_BRANCH="
check awc2027 "1 awc2027 7 real" "CELESTINE_STEAM_BRANCH=awc2027"
check long "1 abcdefghijklmnopqrs 7 real" "CELESTINE_STEAM_BRANCH=abcdefghijklmnopqrstuvwxy"
exit $fail
