#!/bin/bash
# Removes Celestine. Mods, their settings and which ones are off stay. macOS and Linux.
#   curl -fsSL https://github.com/PrismMods/Celestine/releases/latest/download/uninstall.sh | bash
# For a game outside Steam's default folder: ... | bash -s -- "<game folder>"
set -euo pipefail

fail() { echo "$*" >&2; exit 1; }

# On Linux a process name is cut to 15 characters, so pgrep -x would miss the game there: match its path instead.
game_running() {
    if [ "$(uname -s)" = Linux ]; then pgrep -f '(^|/)ADanceOfFireAndIce( |$)' >/dev/null
    else pgrep -x ADanceOfFireAndIce >/dev/null; fi
}

main() {
    local default="$HOME/Library/Application Support/Steam/steamapps/common/A Dance of Fire and Ice"
    [ "$(uname -s)" = Linux ] && default="$HOME/.local/share/Steam/steamapps/common/A Dance of Fire and Ice"
    local game="${1:-$default}"
    game="${game%/}"
    [ -f "$game/celestine/Celestine.Core.dll" ] || fail "Celestine isn't installed in $game."
    ! game_running || fail "Quit the game first."

    find "$game/celestine" -mindepth 1 -maxdepth 1 ! -name Settings ! -name mods-off.json -exec rm -rf {} +
    # NeoUMM's files have the same names.
    if grep -q 'celestine/Celestine.Core.dll' "$game/run.sh" 2>/dev/null; then
        rm -f "$game/run.sh" "$game/libdoorstop.dylib" "$game/libdoorstop.so"
    fi
    rm -f "$game/Play without Steam.command" "$game/Play without Steam.sh"
    echo "Celestine is uninstalled. In Steam, open the game's Properties and clear Launch Options, or the game won't start."
}

main "$@"
