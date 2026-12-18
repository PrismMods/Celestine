#!/bin/bash
# Usage: ./pack.sh macos|linux|windows   (after ./build.sh)
# Writes dist/celestine-<os>.zip (dist/celestine-linux.tar.gz for Linux), to extract into the game folder:
# celestine/ plus Doorstop's loader and launcher.
# Deterministic: sorted entries, fixed modes, owners and timestamps, no extra attributes, no .DS_Store or __MACOSX.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")"

os="${1:-}"
case "$os" in
    macos) loader=libdoorstop.dylib; launcher=pack/macos/run.sh; offline="Play without Steam.command" ;;
    linux) loader=libdoorstop.so; launcher=pack/linux/run.sh; offline="Play without Steam.sh" ;;
    windows) loader=winhttp.dll; launcher=pack/windows/doorstop_config.ini; offline="" ;; # winhttp.dll loads however the game is started
    *) echo "usage: ./pack.sh macos|linux|windows" >&2; exit 2 ;;
esac
vendor="vendor/doorstop/$os"
[ -f "$vendor/$loader" ] || { echo "$vendor missing" >&2; exit 1; }

nuget="$(dotnet nuget locals global-packages -l | sed 's/^global-packages: *//')"
stage="$(mktemp -d)"
trap 'rm -rf "$stage"' EXIT
mkdir "$stage/celestine"

for p in Celestine.Core UnityModManager MelonLoader; do
    stale="$(find "src/$p" -type f -not -path '*/bin/*' -not -path '*/obj/*' -newer "src/$p/bin/Debug/netstandard2.1/$p.dll" | head -1)"
    [ -z "$stale" ] || { echo "$stale is newer than $p.dll; run ./build.sh first" >&2; exit 1; }
done
# Not older, rather than newer: bash 3.2 (macOS) compares whole seconds, and the build writes both in the same one.
[ -f dist/0Harmony.dll ] && ! [ dist/0Harmony.dll -ot src/Celestine.Core/bin/Debug/netstandard2.1/Celestine.Core.dll ] || { echo "dist/0Harmony.dll is missing or older than Celestine.Core.dll; run ./build.sh first" >&2; exit 1; }

# The net45/net452/net40 builds the spike proved in game. Keep Newtonsoft.Json out of the main assembly directory.
cp src/Celestine.Core/bin/Debug/netstandard2.1/Celestine.Core.dll \
    src/UnityModManager/bin/Debug/netstandard2.1/UnityModManager.dll \
    src/MelonLoader/bin/Debug/netstandard2.1/MelonLoader.dll \
    "$nuget/samboy063.tomlet/6.2.0/lib/netstandard2.0/Tomlet.dll" \
    dist/harmonyx/net45/0HarmonyX.dll \
    "$nuget/monomod.runtimedetour/22.7.31.1/lib/net452/MonoMod.RuntimeDetour.dll" \
    "$nuget/monomod.utils/22.7.31.1/lib/net452/MonoMod.Utils.dll" \
    "$nuget/mono.cecil/0.11.4/lib/net40/"Mono.Cecil{,.Mdb,.Pdb,.Rocks}.dll \
    "$nuget/dnlib/3.1.0/lib/net35/dnlib.dll" \
    dist/0Harmony.dll THIRD_PARTY_NOTICES.md "$vendor/DOORSTOP-LICENSE" \
    "$stage/celestine/"
if [ "$os" = macos ]; then
    cp native/bin/libcelestine_{jit,screen}.dylib "$stage/celestine/"
    # Only 1.16 uses this private search directory. Json.NET's net20 build
    # works without System.Runtime.Serialization, absent from this Unity player.
    mono_lib=${MONO_LIB_DIR:-$(pkg-config --variable=libdir mono-2)}
    legacy="$stage/celestine/legacy"
    mkdir "$legacy"
    cp -L "$mono_lib/mono/4.5/Facades/netstandard.dll" "$legacy/"
    cp "$nuget/newtonsoft.json/13.0.3/lib/net20/Newtonsoft.Json.dll" "$legacy/"
    cp "$nuget/newtonsoft.json/13.0.3/LICENSE.md" "$legacy/Newtonsoft-LICENSE.md"
    cp "$(cd "$mono_lib/.." && pwd -P)/LICENSE" "$legacy/Mono-LICENSE"
fi
# The menu font: SUIT (OFL-1.1), Regular and Bold, with its licence.
mkdir "$stage/celestine/Fonts"
cp vendor/fonts/suit/SUIT-Regular.ttf vendor/fonts/suit/SUIT-Bold.ttf "$stage/celestine/Fonts/"
cp vendor/fonts/suit/LICENSE "$stage/celestine/Fonts/SUIT-LICENSE"
cp "$vendor/$loader" "$launcher" "$stage/"
if [ -n "$offline" ]; then cp pack/play-without-steam.sh "$stage/$offline"; fi

find "$stage" -type f -exec chmod 644 {} +
if [ -n "$offline" ]; then chmod 755 "$stage/run.sh" "$stage/$offline"; fi
TZ=UTC find "$stage" -exec touch -t 202601010000 {} +

mkdir -p dist
files="$(cd "$stage" && find . -type f ! -name .DS_Store | sed 's|^\./||' | LC_ALL=C sort)"
if [ "$os" = linux ]; then
    # A tarball on Linux, which keeps run.sh's mode. ustar stores no xattrs; gzip -n no name or time.
    out="$PWD/dist/celestine-$os.tar.gz"
    rm -f "$out"
    (cd "$stage" && printf '%s\n' "$files" | COPYFILE_DISABLE=1 tar --format=ustar --owner=0 --group=0 --numeric-owner -cf - -T - | gzip -9n > "$out")
else
    out="$PWD/dist/celestine-$os.zip"
    rm -f "$out"
    (cd "$stage" && printf '%s\n' "$files" | TZ=UTC zip -q -X -D "$out" -@)
fi
echo "$out"
