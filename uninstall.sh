#!/bin/bash
# Removes Celestine. Mods, their settings and which ones are off stay. macOS only for now.
#   curl -fsSL https://github.com/PrismMods/Celestine/releases/latest/download/uninstall.sh | bash
# For a game outside Steam's default folder: ... | bash -s -- "<game folder>"
set -euo pipefail

fail() { echo "$*" >&2; exit 1; }

main() {
    local game="${1:-$HOME/Library/Application Support/Steam/steamapps/common/A Dance of Fire and Ice}"
    game="${game%/}"
    [ -f "$game/celestine/Celestine.Core.dll" ] || fail "Celestine isn't installed in $game."
    ! pgrep -x ADanceOfFireAndIce >/dev/null || fail "Quit the game first."

    find "$game/celestine" -mindepth 1 -maxdepth 1 ! -name Settings ! -name mods-off.json -exec rm -rf {} +
    # NeoUMM's files have the same names.
    if grep -q 'celestine/Celestine.Core.dll' "$game/run.sh" 2>/dev/null; then
        rm -f "$game/run.sh" "$game/libdoorstop.dylib"
    fi
    rm -f "$game/Play without Steam.command"
    echo "Celestine is uninstalled. In Steam, open the game's Properties and clear Launch Options, or the game won't start."
}

main "$@"
