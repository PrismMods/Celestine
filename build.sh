#!/bin/bash
set -e
cd "$(dirname "$0")"
# The native helpers are macOS's (MAP_JIT on Apple Silicon, the loading screen drawn by Cocoa, the Steam branch answer);
# Linux needs none of them.
mac=0; [ "$(uname -s)" = Darwin ] && mac=1
if [ $mac = 1 ]; then
    mkdir -p native/bin
    clang -arch arm64 -mmacosx-version-min=11.0 -dynamiclib -O2 -install_name @rpath/libcelestine_jit.dylib -o native/bin/libcelestine_jit.dylib native/celestine_jit.c
    clang -arch arm64 -arch x86_64 -mmacosx-version-min=11.0 -dynamiclib -O2 -fobjc-arc -framework Cocoa -framework CoreText -framework QuartzCore \
        -install_name @rpath/libcelestine_screen.dylib -o native/bin/libcelestine_screen.dylib native/celestine_screen.m
    clang -arch arm64 -arch x86_64 -mmacosx-version-min=11.0 -dynamiclib -O2 -install_name @rpath/libcelestine_branch.dylib \
        -o native/bin/libcelestine_branch.dylib native/celestine_branch.c
    sh native/branch_test.sh
fi
# HarmonyX first, under the name everything below references.
tool=tools/HarmonyUmm/bin/Debug/net472
dotnet build tools/HarmonyUmm -c Debug
nuget="$(dotnet nuget locals global-packages -l | sed 's/^global-packages: *//')"
for f in net45:net452 netstandard2.0:netstandard2.0; do
    mkdir -p "dist/harmonyx/${f%:*}"
    mono "$tool/HarmonyUmm.exe" --harmonyx "$tool/input/harmonyx/${f%:*}/0Harmony.dll" "$nuget/monomod.utils/22.7.31.1/lib/${f#*:}" "dist/harmonyx/${f%:*}/0HarmonyX.dll"
done
dotnet build Celestine.sln -c Debug
samples/pack-sample.sh
mono "$tool/HarmonyUmm.exe" "$tool/input/0Harmony.dll" src/Celestine.Core/bin/Debug/netstandard2.1/Celestine.Core.dll dist/0Harmony.dll
# Patching.Init looks for the helper next to Celestine.Core.dll, which the test exe dir holds a copy of. NativeLibrariesTests
# loads it (on Linux a stand-in) as a mod's library.
# 0Harmony.dll goes there too, beside the 0HarmonyX.dll the tests reference.
cp dist/0Harmony.dll tests/Celestine.Tests/bin/Debug/net472/
if [ $mac = 1 ]; then cp native/bin/libcelestine_jit.dylib tests/Celestine.Tests/bin/Debug/net472/
else cc -shared -fPIC -O2 -o tests/Celestine.Tests/bin/Debug/net472/libcelestine_twin.so tests/native/twin.c; fi
# -O=-aot: otherwise HarmonyX's StackTraceFixes detours an AOT image in Homebrew's mscorlib (r-x, not MAP_JIT) and segfaults. The game has no AOT images.
mono -O=-aot tests/Celestine.Tests/bin/Debug/net472/Celestine.Tests.exe
