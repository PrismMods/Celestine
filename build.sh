#!/bin/bash
set -e
cd "$(dirname "$0")"
mkdir -p native/bin
clang -arch arm64 -dynamiclib -O2 -install_name @rpath/libcelestine_jit.dylib -o native/bin/libcelestine_jit.dylib native/celestine_jit.c
dotnet build Celestine.sln -c Debug
samples/pack-sample.sh
# Patching.Init looks for the helper next to Celestine.Core.dll, which the test exe dir holds a copy of.
cp native/bin/libcelestine_jit.dylib tests/Celestine.Tests/bin/Debug/net472/
# -O=-aot: otherwise HarmonyX's StackTraceFixes detours an AOT image in Homebrew's mscorlib (r-x, not MAP_JIT) and segfaults. The game has no AOT images.
mono -O=-aot tests/Celestine.Tests/bin/Debug/net472/Celestine.Tests.exe
