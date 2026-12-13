#!/bin/bash
# Installs or updates Celestine from the latest release. macOS only for now.
#   curl -fsSL https://github.com/PrismMods/Celestine/releases/latest/download/install.sh | bash
# For a game outside Steam's default folder: ... | bash -s -- "<game folder>"
set -euo pipefail

fail() { echo "$*" >&2; exit 1; }

# A function, so a download that breaks off runs nothing.
main() {
    [ "$(uname -s)" = Darwin ] || fail "Celestine is available for macOS only for now."
    local game="${1:-$HOME/Library/Application Support/Steam/steamapps/common/A Dance of Fire and Ice}"
    game="${game%/}"
    [ -d "$game/ADanceOfFireAndIce.app" ] || fail "A Dance of Fire and Ice isn't in $game. Add the game's folder after the command."
    ! pgrep -x ADanceOfFireAndIce >/dev/null || fail "Quit the game first."
    local other
    for other in MelonLoader UnityModManager ADanceOfFireAndIce.app/Contents/Resources/Data/Managed/UnityModManager; do
        [ ! -e "$game/$other" ] || fail "The game has another mod loader ($other). Uninstall it first."
    done

    tmp="$(mktemp -d)"
    trap 'rm -rf "$tmp"' EXIT
    echo "Downloading Celestine…"
    curl -fLsS -o "$tmp/celestine.zip" \
        https://github.com/PrismMods/Celestine/releases/latest/download/celestine-macos.zip ||
        fail "Couldn't download Celestine. Nothing was changed."
    unzip -tq "$tmp/celestine.zip" >/dev/null 2>&1 || fail "The download is damaged. Nothing was changed."

    # Libraries the new version may no longer have. Settings stay.
    rm -f "$game/celestine/"*.dll "$game/celestine/"*.dylib
    unzip -oq "$tmp/celestine.zip" -d "$game"

    local options="\"$game/run.sh\" %command%"
    printf '%s' "$options" | pbcopy 2>/dev/null || true
    echo "Celestine is installed. Mods go in $game/Mods."
    echo
    echo "In Steam, open the game's Properties and paste this into Launch Options (it has been copied):"
    echo
    echo "    $options"
}

main "$@"
