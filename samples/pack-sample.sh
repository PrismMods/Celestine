#!/bin/bash
# Usage: samples/pack-sample.sh   (after ./build.sh)
# Writes dist/mods/SampleMod/ holding exactly mod.json and SampleMod.dll.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."
out=dist/mods/SampleMod
rm -rf "$out"; mkdir -p "$out"
cp samples/SampleMod/mod.json samples/SampleMod/bin/Debug/netstandard2.1/SampleMod.dll "$out/"
echo "$out"
