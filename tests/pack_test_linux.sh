#!/bin/bash
# Checks dist/celestine-linux.tar.gz: its exact file list, then a launch through its run.sh like Steam's
# `run.sh %command%`, from a game root with a space and Hangul, against a stub game executable that prints its env
# and argv; then "Play without Steam.sh". Run ./build.sh && ./pack.sh linux first. Touches only a temp folder.
# libdoorstop.so does load into the stub's /bin/sh, and does nothing there: it acts only in a Unity player.
set -euo pipefail
repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
zip="$repo/dist/celestine-linux.tar.gz"
fail() { echo "FAIL: $*" >&2; exit 1; }
[ -f "$zip" ] || fail "$zip missing (run ./pack.sh linux)"

base="$(mktemp -d)/celestine test"
trap 'rm -rf "$(dirname "$base")"' EXIT
root="$base/A Dance 얼불춤"

# Exactly these, in sorted order; never Newtonsoft.Json (the game ships it), and none of macOS's native helpers.
expected="$(LC_ALL=C sort <<'EOF'
Play without Steam.sh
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
libdoorstop.so
run.sh
EOF
)"
actual="$(tar -tzf "$zip")"
[ "$actual" = "$expected" ] || fail "archive entries differ (< expected, > actual):
$(diff <(echo "$expected") <(echo "$actual") || true)"

mkdir -p "$root"
tar -xzf "$zip" -C "$root"
[ -x "$root/run.sh" ] || fail "run.sh is not executable after extracting"
[ -x "$root/Play without Steam.sh" ] || fail "Play without Steam.sh is not executable after extracting"
cmp -s "$root/libdoorstop.so" "$repo/vendor/doorstop/linux/libdoorstop.so" || fail "libdoorstop.so is not the vendored one"

# The stub game prints its environment and argv; run.sh's `file` check reads a script as "shell script" and takes it for x64.
exe="$root/ADanceOfFireAndIce"
cat > "$exe" <<'EOF'
#!/bin/bash
env
for a in "$@"; do printf 'ARG<%s>\n' "$a"; done
EOF
chmod +x "$exe"

# $1: directory to launch from; $2: the game as Steam's %command% would pass it.
launch() {
    local out target args preload
    out="$(cd "$1" && "$root/run.sh" "$2" "a b" "얼불춤")" || fail "run.sh exited non-zero for '$2'"
    target="$(printf '%s\n' "$out" | sed -n 's/^DOORSTOP_TARGET_ASSEMBLY=//p')"
    case "$target" in
        */"A Dance 얼불춤/celestine/Celestine.Core.dll") ;;
        *) fail "DOORSTOP_TARGET_ASSEMBLY='$target' for '$2'" ;;
    esac
    [ -f "$target" ] || fail "DOORSTOP_TARGET_ASSEMBLY '$target' does not exist"
    preload="$(printf '%s\n' "$out" | sed -n 's/^LD_PRELOAD=//p')"
    case "$preload" in libdoorstop.so|libdoorstop.so:*) ;; *) fail "LD_PRELOAD='$preload' for '$2'" ;; esac
    printf '%s\n' "$out" | grep -q "^LD_LIBRARY_PATH=$root/:" || fail "LD_LIBRARY_PATH doesn't start with the game folder for '$2'"
    printf '%s\n' "$out" | grep -qx 'DOORSTOP_ENABLED=1' || fail "DOORSTOP_ENABLED not 1 for '$2'"
    args="$(printf '%s\n' "$out" | grep '^ARG<' || true)"
    [ "$args" = "$(printf 'ARG<a b>\nARG<얼불춤>')" ] || fail "argv for '$2' arrived as:
$args"
}

launch "$base" "$exe"
launch "$base" "A Dance 얼불춤/ADanceOfFireAndIce"   # relative to the caller's cwd, not run.sh's folder
# Steam's own preload (its overlay) stays, after Doorstop.
out="$(cd "$base" && LD_PRELOAD=/nonexistent/gameoverlayrenderer.so "$root/run.sh" "$exe" 2>/dev/null)"
printf '%s\n' "$out" | grep -qx 'LD_PRELOAD=libdoorstop.so:/nonexistent/gameoverlayrenderer.so' || fail "Steam's LD_PRELOAD lost"

# Play without Steam.sh starts the game through run.sh, from any folder.
out="$(cd / && "$root/Play without Steam.sh")" || fail "Play without Steam.sh exited non-zero"
printf '%s\n' "$out" | grep -q "^DOORSTOP_TARGET_ASSEMBLY=.*/A Dance 얼불춤/celestine/Celestine.Core.dll$" ||
    fail "Play without Steam.sh did not start the game through run.sh"
mv "$exe" "$exe.away"
if out="$("$root/Play without Steam.sh" 2>&1 </dev/null)"; then fail "Play without Steam.sh succeeded without a game"; fi
case "$out" in *"isn't in this folder"*) ;; *) fail "no clear message without a game: $out" ;; esac

echo "PASS pack_test_linux: archive entries, DOORSTOP_TARGET_ASSEMBLY, LD_PRELOAD, argv and Play without Steam"
