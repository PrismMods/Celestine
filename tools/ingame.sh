#!/bin/bash
# Deploy Celestine into ADOFAI and test it there (macOS).
#
#   tools/ingame.sh test [x64]     deploy, then launch (the usual loop)
#   tools/ingame.sh deploy [--mods PATH...]  build + unit tests, pack, install into the game, point Steam's launch option at it;
#                                  --mods also copies each PATH (a mod folder or a .dll, e.g. an ML mod) into the game's Mods/
#   tools/ingame.sh launch [x64]   start the game through Steam (x64: under Rosetta), wait for the first scene, check
#   tools/ingame.sh check          check the latest run's logs and save a copy under .dev/runs/
#   tools/ingame.sh quit           quit the game (mods get OnUnload)
#   tools/ingame.sh restore        put the game and Steam back as they were before the first deploy
#   tools/ingame.sh status
#
# The first deploy remembers Steam's launch option and the game's own libdoorstop.dylib (MelonLoader's, if any)
# in .dev/state/; restore puts them back. Steam is closed and reopened around each launch-option change,
# because it rewrites its config when it exits. Overrides: ADOFAI=<game dir>, STEAM=<Steam dir>.
set -euo pipefail

repo=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
game=${ADOFAI:-"$HOME/Library/Application Support/Steam/steamapps/common/A Dance of Fire and Ice"}
steam=${STEAM:-"$HOME/Library/Application Support/Steam"}
appid=977950
state="$repo/.dev/state"
runs="$repo/.dev/runs"
log="$game/celestine/Logs/latest.log"
report="$game/celestine/load-report.json"
playerlog="$HOME/Library/Logs/7th Beat Games/A Dance of Fire and Ice/Player.log"
launcher="\"$game/run_dev.sh\" %command%"

die() { echo "ingame: $*" >&2; exit 1; }
need_game() { [ -d "$game/ADanceOfFireAndIce.app" ] || die "no game at $game (set ADOFAI=<game dir>)"; }
game_pid() { pgrep -f "ADanceOfFireAndIce.app/Contents/MacOS/ADanceOfFireAndIce" | head -1 || true; }
need_game_closed() { [ -z "$(game_pid)" ] || die "the game is running; quit it first (tools/ingame.sh quit)"; }
steam_running() { pgrep -x steam_osx >/dev/null; }
arch_now() { cat "$game/celestine/dev-arch" 2>/dev/null || echo arm64; }

# The localconfig.vdf the first deploy edited, else the newest one (the account that played last).
vdf_path() {
    local v
    if [ -f "$state/vdf" ]; then cat "$state/vdf"; return; fi
    v=$(ls -t "$steam"/userdata/*/config/localconfig.vdf 2>/dev/null | head -1)
    [ -n "$v" ] || die "no localconfig.vdf under $steam/userdata"
    echo "$v"
}

# get: print the game's LaunchOptions (empty if none). set VALUE: write it (Steam must be closed).
vdf_tool() {
    local v; v=$(vdf_path) || exit 1
    python3 -I - "$v" "$appid" "$@" <<'PY'
import os, re, sys
path, appid, mode = sys.argv[1], sys.argv[2], sys.argv[3]
with open(path, encoding="utf-8") as f:
    lines = f.read().split("\n")
key = re.compile(r'^\s*"((?:[^"\\]|\\.)*)"\s*$')
opt = re.compile(r'^(\s*)"LaunchOptions"(\s+)"((?:[^"\\]|\\.)*)"\s*$', re.I)
stack, pending, blocks = [], None, []
for i, line in enumerate(lines):
    s = line.strip()
    m = key.match(line)
    if m:
        pending = m.group(1); continue
    if s == "{":
        stack.append(pending); pending = None; continue
    if s == "}" and stack:
        name = stack.pop()
        if name == appid and stack and (stack[-1] or "").lower() == "apps":
            blocks.append(i)
        continue
    pending = None

def find_block():
    # The apps/<appid> block that has LaunchOptions, else the first one.
    best = None
    for end in blocks:
        depth, i = 0, end
        while i >= 0:
            t = lines[i].strip()
            if t == "}": depth += 1
            elif t == "{":
                depth -= 1
                if depth == 0: break
            i -= 1
        hit = next((j for j in range(i, end) if opt.match(lines[j])), None)
        if hit is not None: return i, end, hit
        if best is None: best = (i, end, None)
    return best

block = find_block()
if block is None:
    sys.exit(f"no apps/{appid} block in {path}; launch the game once from Steam first")
start, end, hit = block
if mode == "get":
    print(re.sub(r'\\(["\\])', r'\1', opt.match(lines[hit]).group(3)) if hit is not None else "")
    sys.exit(0)
value = sys.argv[4].replace("\\", "\\\\").replace('"', '\\"')
if hit is not None:
    m = opt.match(lines[hit])
    lines[hit] = f'{m.group(1)}"LaunchOptions"{m.group(2)}"{value}"'
else:
    indent = re.match(r'^\s*', lines[end]).group(0) + "\t"
    lines.insert(end, f'{indent}"LaunchOptions"\t\t"{value}"')
tmp = path + ".celestine-tmp"
with open(tmp, "w", encoding="utf-8") as f:
    f.write("\n".join(lines))
os.replace(tmp, path)
PY
}

# Runs "$@" with Steam closed, then reopens Steam if it was running.
with_steam_closed() {
    local was=0
    if steam_running; then
        was=1
        echo "closing Steam to change the launch option"
        osascript -e 'quit app "Steam"' >/dev/null 2>&1 || true
        for _ in $(seq 60); do steam_running || break; sleep 1; done
        steam_running && die "Steam did not quit; close it and retry"
        sleep 2 # let it finish writing its config
    fi
    local rc=0
    "$@" || rc=$?
    if [ "$was" = 1 ]; then open -a Steam; fi
    return "$rc"
}

cmd_deploy() {
    local extra=()
    if [ "${1:-}" = --mods ]; then
        shift
        for m in "$@"; do
            [ -d "$m" ] || case "$m" in *.dll) [ -f "$m" ] ;; *) false ;; esac || die "--mods takes mod folders or .dll files: $m"
            extra+=("$m")
        done
    elif [ $# -gt 0 ]; then die "usage: tools/ingame.sh deploy [--mods PATH...]"; fi
    need_game; need_game_closed
    mkdir -p "$state" "$runs"
    echo "building and running the unit tests"
    (cd "$repo" && ./build.sh) >"$repo/.dev/build.log" 2>&1 || { tail -30 "$repo/.dev/build.log"; die "build or tests failed (full log: .dev/build.log)"; }
    grep -o 'total="[0-9]*" passed="[0-9]*" failed="[0-9]*"' "$repo/TestResult.xml" | head -1 | sed 's/^/  /' || true
    (cd "$repo" && ./pack.sh macos && samples/pack-sample.sh) >/dev/null

    if [ ! -f "$state/deployed" ]; then
        # Restore removes celestine/, the run scripts and the sample mods, so refuse to start over an install it didn't make.
        local opt n; opt=$(vdf_tool get)
        case "$opt" in *run.sh*|*run_dev.sh*|*run_x64.sh*) die "the launch option already points at a Celestine script ($opt); put it back by hand first" ;; esac
        [ -e "$game/celestine" ] || [ -e "$game/run.sh" ] && die "the game already has celestine/ or run.sh; move them away first"
        for n in "$repo"/dist/mods/*/; do [ -e "$game/Mods/$(basename "$n")" ] && die "Mods/$(basename "$n") already exists; move it away first"; done
        local v; v=$(vdf_path); echo "$v" >"$state/vdf"
        printf '%s' "$opt" >"$state/launch-options.orig"
        cp -p "$(vdf_path)" "$state/localconfig.vdf.bak" # for a manual rescue only; restore edits the one line
        if [ -f "$game/libdoorstop.dylib" ]; then
            cmp -s "$game/libdoorstop.dylib" "$repo/vendor/doorstop/macos/libdoorstop.dylib" &&
                echo "warning: the game already holds Celestine's libdoorstop.dylib; restore will keep this copy" || true
            cp -p "$game/libdoorstop.dylib" "$state/libdoorstop.dylib.orig"
        fi
        : >"$state/mods"
        touch "$state/deployed"
    fi

    unzip -oq "$repo/dist/celestine-macos.zip" -d "$game"
    sed 's/^archpreference=.*/archpreference="x86_64"/' "$game/run.sh" >"$game/run_x64.sh"
    cat >"$game/run_dev.sh" <<'SH'
#!/bin/sh
# Written by Celestine's tools/ingame.sh: run_x64.sh (Rosetta) when celestine/dev-arch says x64, else run.sh.
dir=$(cd "$(dirname "$0")" && pwd)
[ "$(cat "$dir/celestine/dev-arch" 2>/dev/null)" = x64 ] && exec "$dir/run_x64.sh" "$@"
exec "$dir/run.sh" "$@"
SH
    chmod 755 "$game/run_x64.sh" "$game/run_dev.sh"
    mkdir -p "$game/Mods"
    for m in "$repo"/dist/mods/*/; do
        local n; n=$(basename "$m")
        rm -rf "${game:?}/Mods/$n"; cp -R "$m" "$game/Mods/$n"
        grep -qxF "$n" "$state/mods" || echo "$n" >>"$state/mods"
    done

    for m in ${extra[@]+"${extra[@]}"}; do
        local n; n=$(basename "$m")
        # Never overwrite a mod this script didn't put there (restore would delete it).
        if [ -e "$game/Mods/$n" ] && ! grep -qxF "$n" "$state/mods"; then die "Mods/$n already exists and isn't from a deploy; move it away first"; fi
        rm -rf "${game:?}/Mods/$n"; cp -R "$m" "$game/Mods/$n"
        grep -qxF "$n" "$state/mods" || echo "$n" >>"$state/mods"
    done

    if [ "$(vdf_tool get)" != "$launcher" ]; then with_steam_closed vdf_tool set "$launcher"; fi
    local rev; rev=$(git -C "$repo" rev-parse --short HEAD); git -C "$repo" diff --quiet HEAD || rev="$rev+changes"
    echo "deployed Celestine $rev and $(wc -l <"$state/mods" | tr -d ' ') sample mod(s) to the game"
}

cmd_launch() {
    local arch=${1:-arm64}
    case "$arch" in arm64|x64) ;; *) die "usage: tools/ingame.sh launch [arm64|x64]" ;; esac
    need_game; need_game_closed
    [ -f "$state/deployed" ] || die "not deployed yet: tools/ingame.sh deploy"
    echo "$arch" >"$game/celestine/dev-arch"
    local t0; t0=$(date +%s)
    open "steam://rungameid/$appid"
    echo "launching ($arch) through Steam; answer any Steam dialog in the Steam window"
    for _ in $(seq 180); do
        if [ -f "$log" ] && [ "$(stat -f %B "$log")" -ge "$t0" ] && grep -q "first scrController.Awake" "$log"; then
            sleep 2; cmd_check; return
        fi
        sleep 1
    done
    [ -n "$(game_pid)" ] && die "the game is up but the loader logged no first scene within 180 s; see $log" ||
        die "the game did not start within 180 s; check Steam"
}

cmd_check() {
    [ -f "$log" ] || die "no $log yet; launch first"
    local fails=0 arch want_arch want_backend line n m backend secs ms
    pass() { printf '  PASS  %s\n' "$*"; }
    fail() { printf '  FAIL  %s\n' "$*"; fails=$((fails + 1)); }
    warn() { printf '  WARN  %s\n' "$*"; }
    info() { printf '        %s\n' "$*"; }
    arch=$(arch_now); want_arch=Arm64; want_backend=arm64-jit
    [ "$arch" = x64 ] && { want_arch=X64; want_backend=stock; }
    echo "check ($arch run, $(date -r "$(stat -f %B "$log")" '+%H:%M:%S'))"

    line=$(head -1 "$log")
    case "$line" in
        *"started by Doorstop"*"; $want_arch ("*) pass "started by Doorstop as $want_arch" ;;
        *"started by Doorstop"*) fail "started by Doorstop, but not as $want_arch: ${line#*\] \[*\] }" ;;
        *) fail "first log line is not the Doorstop start: $line" ;;
    esac

    line=$(grep -m1 -E "Loaded [0-9]+ of [0-9]+ mods" "$log" || true)
    if [ -z "$line" ]; then fail "no 'Loaded N of M mods' line"; else
        n=$(sed -E 's/.*Loaded ([0-9]+) of.*/\1/' <<<"$line"); m=$(sed -E 's/.*of ([0-9]+) mods.*/\1/' <<<"$line")
        backend=$(sed -E 's/.*patching backend: ([^ ]+).*/\1/' <<<"$line")
        if [ "$n" = "$m" ]; then pass "loaded $n of $m mods"; else warn "loaded $n of $m mods (the report says why)"; fi
        if [ "$backend" = "$want_backend" ]; then pass "patching backend $backend"; else fail "patching backend $backend, expected $want_backend"; fi
    fi

    secs=$(grep -m1 "first scrController.Awake" "$log" | sed -E 's/.*\(([0-9.]+) s after.*/\1/' || true)
    if [ -z "$secs" ]; then fail "no first scrController.Awake yet"
    elif [ "$arch" = arm64 ] && awk "BEGIN{exit !($secs > 11.46)}"; then warn "first scene after $secs s (no-mod arm64 baseline 10.46 s)"
    else pass "first scene after $secs s"; fi

    ms=$(grep -m1 "menu: warmed up in" "$log" | sed -E 's/.*in ([0-9.]+) ms.*/\1/' || true)
    if [ -n "$ms" ]; then pass "menu warmed up during the splash in $ms ms"; else fail "the menu never warmed up"; fi
    ms=$(grep -m1 "menu: first open drawn in" "$log" | sed -E 's/.*in ([0-9.]+) ms.*/\1/' || true)
    if [ -n "$ms" ]; then info "first menu open drawn in $ms ms"; else info "menu not opened yet (Ctrl+F10)"; fi

    n=$(grep -c "\[ERROR\]" "$log" || true)
    if [ "$n" = 0 ]; then pass "no errors in latest.log"; else fail "$n error(s) in latest.log:"; grep -m3 "\[ERROR\]" "$log" | cut -c1-200 | sed 's/^/          /'; fi
    n=$(grep -c "\[WARN\]" "$log" || true)
    [ "$n" = 0 ] || warn "$n warning(s) in latest.log"

    if [ -f "$report" ]; then
        while read -r id st; do
            case "$st" in failed) fail "mod $id: failed (see load-report.json)" ;; loaded) pass "mod $id: loaded" ;; *) info "mod $id: $st" ;; esac
        done < <(paste -d' ' <(grep -o '"id": "[^"]*"' "$report" | cut -d'"' -f4) <(grep -o '"state": "[^"]*"' "$report" | cut -d'"' -f4))
    else fail "no load-report.json"; fi

    if [ -f "$playerlog" ]; then
        n=$(grep -c "Getting control" "$playerlog" || true)
        if [ "$n" = 0 ]; then pass "no IMGUI layout errors in Player.log"; else fail "$n 'Getting control' layout error(s) in Player.log"; fi
        n=$(grep -A8 "Exception" "$playerlog" | grep -c -E "Celestine|HarmonyLib|MonoMod" || true)
        if [ "$n" = 0 ]; then pass "no loader frames in Player.log exceptions"; else fail "Player.log has exceptions through Celestine/Harmony/MonoMod"; fi
    fi
    grep -q "sample: unload" "$log" && info "sample: unload logged (the game quit cleanly)"

    local dir; dir="$runs/$(date +%Y%m%d-%H%M%S)-$arch"
    mkdir -p "$dir"
    cp "$log" "$dir/"; cp "$report" "$dir/" 2>/dev/null || true; cp -R "$game/celestine/Settings" "$dir/" 2>/dev/null || true
    cp "$playerlog" "$dir/" 2>/dev/null || true
    echo "logs saved to ${dir#"$repo"/}"
    [ "$fails" = 0 ] || { echo "$fails check(s) failed"; return 1; }
}

cmd_quit() {
    local pid; pid=$(game_pid)
    [ -n "$pid" ] || { echo "the game is not running"; return 0; }
    osascript -e 'tell application id "com.7thbeat.adofai" to quit' >/dev/null 2>&1 || true
    for _ in $(seq 30); do kill -0 "$pid" 2>/dev/null || { echo "the game quit"; return 0; }; sleep 1; done
    echo "the game did not quit within 30 s; stopping it"; kill "$pid"
}

cmd_restore() {
    need_game; need_game_closed
    [ -f "$state/deployed" ] || die "nothing to restore: no deploy recorded in .dev/state"
    if [ -f "$log" ]; then
        local dir; dir="$runs/$(date +%Y%m%d-%H%M%S)-restore"; mkdir -p "$dir"
        cp -R "$game/celestine/Logs" "$dir/" 2>/dev/null || true; cp -R "$game/celestine/Settings" "$dir/" 2>/dev/null || true
    fi
    local orig; orig=$(cat "$state/launch-options.orig")
    if [ "$(vdf_tool get)" != "$orig" ]; then with_steam_closed vdf_tool set "$orig"; fi
    if [ -f "$state/libdoorstop.dylib.orig" ]; then cp -p "$state/libdoorstop.dylib.orig" "$game/libdoorstop.dylib"; else rm -f "$game/libdoorstop.dylib"; fi
    rm -rf "${game:?}/celestine"
    rm -f "$game/run.sh" "$game/run_x64.sh" "$game/run_dev.sh" "$game/Play without Steam.command"
    while read -r n; do [ -n "$n" ] && rm -rf "${game:?}/Mods/$n"; done <"$state/mods"
    rm -rf "$state"
    echo "restored: launch option is ${orig:-empty} again, libdoorstop.dylib put back, Celestine and the sample mods removed"
}

cmd_status() {
    if [ -f "$state/deployed" ]; then echo "deployed (next launch: $(arch_now))"; else echo "not deployed"; fi
    echo "launch option: $(vdf_tool get)"
    if [ -f "$game/libdoorstop.dylib" ]; then
        local who=other; cmp -s "$game/libdoorstop.dylib" "$repo/vendor/doorstop/macos/libdoorstop.dylib" && who=Celestine
        echo "libdoorstop.dylib: $who ($(shasum -a 256 "$game/libdoorstop.dylib" | cut -c1-12))"
    else echo "libdoorstop.dylib: none"; fi
    local pid; pid=$(game_pid); echo "game: ${pid:+running (pid $pid)}${pid:-not running}"
    steam_running && echo "Steam: running" || echo "Steam: not running"
}

case "${1:-}" in
    deploy) shift; cmd_deploy "$@" ;;
    launch) cmd_launch "${2:-arm64}" ;;
    test) cmd_deploy; cmd_launch "${2:-arm64}" ;;
    check) cmd_check ;;
    quit) cmd_quit ;;
    restore) cmd_restore ;;
    status) cmd_status ;;
    *) sed -n '2,15p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'; exit 2 ;;
esac
