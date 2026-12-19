#!/bin/bash
# Checks dist/celestine-macos.zip: its exact file list, then a launch through its run.sh like Steam's
# `run.sh %command%`, from a game root with a space and Hangul, against a fake .app whose
# executable is a stub script that prints its env and argv.
# Run ./build.sh && ./pack.sh macos first. Touches only "/tmp/celestine test".
# DYLD_* is not checked: SIP strips it before the stub's /bin/sh runs, so libdoorstop.dylib never loads here.
set -euo pipefail
repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
zip="$repo/dist/celestine-macos.zip"
base="/tmp/celestine test"
root="$base/A Dance 얼불춤"
app="$root/ADanceOfFireAndIce.app"
fail() { echo "FAIL: $*" >&2; exit 1; }

[ -f "$zip" ] || fail "$zip missing (run ./pack.sh macos)"

# Exactly these, in sorted order. Newtonsoft.Json only under legacy/: the game ships it from 2.x on, and
# run.sh puts legacy/ on the search path only for a 1.16.0 game that lacks it.
expected="$(LC_ALL=C sort <<'EOF'
Play without Steam.command
celestine/0Harmony.dll
celestine/0HarmonyX.dll
celestine/Celestine.Core.dll
celestine/DOORSTOP-LICENSE
celestine/Fonts/SUIT-Bold.ttf
celestine/Fonts/SUIT-LICENSE
celestine/Fonts/SUIT-Regular.ttf
celestine/Mono.Cecil.dll
celestine/Mono.Cecil.Mdb.dll
celestine/Mono.Cecil.Pdb.dll
celestine/Mono.Cecil.Rocks.dll
celestine/MelonLoader.dll
celestine/MonoMod.RuntimeDetour.dll
celestine/MonoMod.Utils.dll
celestine/THIRD_PARTY_NOTICES.md
celestine/Tomlet.dll
celestine/UnityModManager.dll
celestine/dnlib.dll
celestine/libcelestine_jit.dylib
celestine/libcelestine_screen.dylib
celestine/legacy/Mono-LICENSE
celestine/legacy/Newtonsoft-LICENSE.md
celestine/legacy/Newtonsoft.Json.dll
celestine/legacy/netstandard.dll
libdoorstop.dylib
run.sh
EOF
)"
actual="$(zipinfo -1 "$zip")"
[ "$actual" = "$expected" ] || fail "zip entries differ (< expected, > actual):
$(diff <(echo "$expected") <(echo "$actual") || true)"

rm -rf "$base"
mkdir -p "$root"
unzip -q "$zip" -d "$root"
[ -x "$root/run.sh" ] || fail "run.sh is not executable after unzip"
[ -x "$root/Play without Steam.command" ] || fail "Play without Steam.command is not executable after unzip"
# Read, not run (see above). With it dyld would load a mod's second copy of a library from the game folder.
if grep -v '^ *#' "$root/run.sh" | grep -q DYLD_LIBRARY_PATH; then fail "run.sh sets DYLD_LIBRARY_PATH"; fi

mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources/Data/Managed"
# A current game: it ships Newtonsoft.Json, so run.sh leaves out the 1.16.0 legacy/ search path.
: > "$app/Contents/Resources/Data/Managed/Newtonsoft.Json.dll"
cat > "$app/Contents/Info.plist" <<'EOF'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict><key>CFBundleExecutable</key><string>ADanceOfFireAndIce</string></dict></plist>
EOF
cat > "$app/Contents/MacOS/ADanceOfFireAndIce" <<'EOF'
#!/bin/sh
env
for a in "$@"; do printf 'ARG<%s>\n' "$a"; done
EOF
chmod +x "$app/Contents/MacOS/ADanceOfFireAndIce"

# $1: directory to launch from; $2: the .app as Steam's %command% would pass it.
launch() {
    local out target args
    out="$(cd "$1" && "$root/run.sh" "$2" "a b" "얼불춤")" || fail "run.sh exited non-zero for '$2'"
    target="$(printf '%s\n' "$out" | sed -n 's/^DOORSTOP_TARGET_ASSEMBLY=//p')"
    case "$target" in
        */"A Dance 얼불춤/celestine/Celestine.Core.dll") ;;
        *) fail "DOORSTOP_TARGET_ASSEMBLY='$target' for '$2'" ;;
    esac
    [ -f "$target" ] || fail "DOORSTOP_TARGET_ASSEMBLY '$target' does not exist"
    args="$(printf '%s\n' "$out" | grep '^ARG<' || true)"
    [ "$args" = "$(printf 'ARG<a b>\nARG<얼불춤>')" ] || fail "argv for '$2' arrived as:
$args"
}

launch "$base" "$app"
launch "$base" "A Dance 얼불춤/ADanceOfFireAndIce.app"   # relative to the caller's cwd, not run.sh's folder

# The .command must hand the game to macOS's open (a stub here): started from Terminal, the game would ask for
# Input Monitoring in Terminal's name.
mkdir "$base/bin"
printf '#!/bin/sh\nfor a in "$@"; do printf "%%s\\n" "$a"; done\n' > "$base/bin/open"
# Then it closes the Terminal window it opened in (a stub that records the script it was given).
printf '#!/bin/sh\nprintf "%%s\\n" "$@" > "%s/osascript.args"\n' "$base" > "$base/bin/osascript"
chmod +x "$base/bin/open" "$base/bin/osascript"
out="$(cd / && TERM_PROGRAM=Apple_Terminal CELESTINE_TTY=/dev/ttys999 PATH="$base/bin:$PATH" "$root/Play without Steam.command")" || fail "Play without Steam.command exited non-zero"
for _ in 1 2 3 4 5 6 7 8 9 10; do [ -s "$base/osascript.args" ] && break; sleep 0.2; done
grep -q 'tty of t is "/dev/ttys999"' "$base/osascript.args" 2>/dev/null || fail "Play without Steam.command did not close its Terminal window"
real="$(cd "$root" && pwd)"
[ "$out" = "--env
DOORSTOP_ENABLED=1
--env
DOORSTOP_TARGET_ASSEMBLY=$real/celestine/Celestine.Core.dll
--env
DYLD_INSERT_LIBRARIES=$real/libdoorstop.dylib
$real/ADanceOfFireAndIce.app" ] || fail "Play without Steam.command ran open with:
$out"
mv "$app" "$app.away"
if out="$("$root/Play without Steam.command" 2>&1 </dev/null)"; then fail "Play without Steam.command succeeded without a game"; fi
case "$out" in *"isn't in this folder"*) ;; *) fail "no clear message without a game: $out" ;; esac

echo "PASS pack_test: zip entries, DOORSTOP_TARGET_ASSEMBLY, argv and Play without Steam"
