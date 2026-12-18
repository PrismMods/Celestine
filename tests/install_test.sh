#!/bin/bash
# Checks install.sh and uninstall.sh against fake games in a temp folder, with curl, pgrep and pbcopy stubbed:
# nothing is downloaded and no real game or clipboard is touched.
# On macOS or Linux, for that system's pack: run ./build.sh && ./pack.sh macos|linux first.
set -euo pipefail
repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
case "$(uname -s)" in Darwin) export OS=macos PKG=celestine-macos.zip ;; *) export OS=linux PKG=celestine-linux.tar.gz ;; esac
export ZIP="$repo/dist/$PKG"
fail() { echo "FAIL: $*" >&2; exit 1; }
[ -f "$ZIP" ] || fail "$ZIP missing (run ./pack.sh $OS)"

T="$(mktemp -d)"
trap 'rm -rf "$T"' EXIT
export CLIP="$T/clip"
mkdir "$T/bin" "$T/home"
cat > "$T/bin/curl" <<'STUB'
#!/bin/bash
[ "${NONET:-}" = 1 ] && exit 22
while [ $# -gt 0 ]; do case "$1" in -o) out="$2"; shift ;; https://*) url="$1" ;; esac; shift; done
[ "$url" = "https://github.com/PrismMods/Celestine/releases/latest/download/$PKG" ] || exit 3
if [ "${BROKEN:-}" = 1 ]; then head -c 1000 "$ZIP" > "$out"; else cp "$ZIP" "$out"; fi
STUB
printf '#!/bin/bash\n[ "${RUNNING:-}" = 1 ]\n' > "$T/bin/pgrep"
printf '#!/bin/bash\ncat > "$CLIP"\n' > "$T/bin/pbcopy"
cp "$T/bin/pbcopy" "$T/bin/wl-copy"
chmod +x "$T/bin/"*
export PATH="$T/bin:$PATH" HOME="$T/home"

if [ "$OS" = macos ]; then
    G="$HOME/Library/Application Support/Steam/steamapps/common/A Dance of Fire and Ice"
    new_game() { rm -rf "$G"; mkdir -p "$G/ADanceOfFireAndIce.app/Contents" "$G/Mods/A"; }
    managed=ADanceOfFireAndIce.app/Contents/Resources/Data/Managed; doorstop=libdoorstop.dylib; offline="Play without Steam.command"
else
    G="$HOME/.local/share/Steam/steamapps/common/A Dance of Fire and Ice"
    new_game() { rm -rf "$G"; mkdir -p "$G/ADanceOfFireAndIce_Data/Managed" "$G/Mods/A"; printf '#!/bin/sh\n' > "$G/ADanceOfFireAndIce"; chmod +x "$G/ADanceOfFireAndIce"; }
    managed=ADanceOfFireAndIce_Data/Managed; doorstop=libdoorstop.so; offline="Play without Steam.sh"
fi
# What the game itself is, to tell apart from what Celestine leaves after an uninstall.
game_files() { (cd "$G" && find . -type f ! -path ./ADanceOfFireAndIce | LC_ALL=C sort); }
# $1: words the message must have; the rest: the command, which must fail and leave the game without Celestine.
refuses() {
    local want="$1" out; shift
    if out="$("$@" 2>&1)"; then fail "succeeded, not '$want'"; fi
    case "$out" in *"$want"*) ;; *) fail "no '$want' in: $out" ;; esac
    [ ! -e "$G/celestine/Celestine.Core.dll" ] || fail "'$want' still installed something"
}

refuses "isn't in" bash "$repo/install.sh"
new_game
refuses "Quit the game" env RUNNING=1 bash "$repo/install.sh"
refuses "Couldn't download" env NONET=1 bash "$repo/install.sh"
refuses "damaged" env BROKEN=1 bash "$repo/install.sh"
for other in MelonLoader UnityModManager "$managed/UnityModManager"; do
    mkdir -p "$G/$other"
    refuses "another mod loader" bash "$repo/install.sh"
    rm -r "$G/$other"
done

# Read from a pipe, as the README has it.
out="$(bash < "$repo/install.sh")" || fail "install: $out"
[ -x "$G/run.sh" ] && [ -x "$G/$offline" ] && [ -f "$G/$doorstop" ] && [ -f "$G/celestine/Celestine.Core.dll" ] || fail "files missing"
[ "$(cat "$CLIP")" = "\"$G/run.sh\" %command%" ] || fail "clipboard: $(cat "$CLIP")"
case "$out" in *"\"$G/run.sh\" %command%"*) ;; *) fail "launch options not shown: $out" ;; esac

# Over an old version: its leftover libraries go, settings stay.
mkdir "$G/celestine/Settings"
echo s > "$G/celestine/Settings/a.json"; echo off > "$G/celestine/mods-off.json"
echo old > "$G/celestine/Old.dll"; echo old > "$G/celestine/Celestine.Core.dll"
if NONET=1 bash "$repo/install.sh" >/dev/null 2>&1; then fail "updated without a download"; fi
[ "$(cat "$G/celestine/Celestine.Core.dll")" = old ] || fail "a failed download changed the old version"
bash "$repo/install.sh" >/dev/null || fail "update"
[ ! -e "$G/celestine/Old.dll" ] || fail "Old.dll left"
[ "$(wc -c < "$G/celestine/Celestine.Core.dll")" -gt 1000 ] || fail "Celestine.Core.dll not replaced"
[ "$(cat "$G/celestine/Settings/a.json" "$G/celestine/mods-off.json")" = "s
off" ] || fail "settings lost"

if RUNNING=1 bash "$repo/uninstall.sh" >/dev/null 2>&1; then fail "uninstalled while the game runs"; fi
[ -f "$G/run.sh" ] || fail "uninstall changed a running game"
bash "$repo/uninstall.sh" >/dev/null || fail "uninstall"
[ "$(game_files)" = "./celestine/Settings/a.json
./celestine/mods-off.json" ] || fail "after uninstall: $(game_files)"
[ -d "$G/Mods/A" ] || fail "mods gone"
if bash "$repo/uninstall.sh" >/dev/null 2>&1; then fail "uninstalled twice"; fi

# A run.sh of another loader (NeoUMM uses the same names) is not ours to take.
echo theirs > "$G/run.sh"; echo theirs > "$G/$doorstop"; echo x > "$G/celestine/Celestine.Core.dll"
bash "$repo/uninstall.sh" >/dev/null || fail "uninstall beside another loader"
[ -f "$G/run.sh" ] && [ -f "$G/$doorstop" ] || fail "took another loader's files"

# The game in another Steam library.
mv "$G" "$T/other library"
bash "$repo/install.sh" "$T/other library" >/dev/null 2>&1 && [ -f "$T/other library/celestine/Celestine.Core.dll" ] || fail "game folder as an argument"
echo "PASS install_test ($OS): install, update, refusals and uninstall"
