#!/bin/bash
# Installs or updates Celestine from the latest release, on macOS or Linux (x64).
#   curl -fsSL https://github.com/PrismMods/Celestine/releases/latest/download/install.sh | bash
# For a game outside Steam's default folder: ... | bash -s -- "<game folder>"
set -euo pipefail

fail() { echo "$*" >&2; exit 1; }

# On Linux a process name is cut to 15 characters, so pgrep -x would miss the game there: match its path instead.
game_running() {
    if [ "$(uname -s)" = Linux ]; then pgrep -f '(^|/)ADanceOfFireAndIce( |$)' >/dev/null
    else pgrep -x ADanceOfFireAndIce >/dev/null; fi
}

# A function, so a download that breaks off runs nothing.
main() {
    local os pkg game exe managed
    case "$(uname -s)" in
        Darwin)
            os=macos
            pkg=celestine-macos.zip
            game="${1:-$HOME/Library/Application Support/Steam/steamapps/common/A Dance of Fire and Ice}"
            exe=ADanceOfFireAndIce.app
            managed=ADanceOfFireAndIce.app/Contents/Resources/Data/Managed
            ;;
        Linux)
            os=linux
            pkg=celestine-linux.tar.gz
            [ "$(uname -m)" = x86_64 ] || fail "Celestine for Linux is x64 only, as the game is."
            game="${1:-$HOME/.local/share/Steam/steamapps/common/A Dance of Fire and Ice}"
            exe=ADanceOfFireAndIce
            managed=ADanceOfFireAndIce_Data/Managed
            ;;
        *) fail "Celestine is available for macOS and Linux only for now." ;;
    esac
    game="${game%/}"
    [ -e "$game/$exe" ] || fail "A Dance of Fire and Ice isn't in $game. Add the game's folder after the command."
    ! game_running || fail "Quit the game first."
    local other
    for other in MelonLoader UnityModManager "$managed/UnityModManager"; do
        [ ! -e "$game/$other" ] || fail "The game has another mod loader ($other). Uninstall it first."
    done

    tmp="$(mktemp -d)"
    trap 'rm -rf "$tmp"' EXIT
    echo "Downloading Celestine…"
    curl -fLsS -o "$tmp/$pkg" "https://github.com/PrismMods/Celestine/releases/latest/download/$pkg" ||
        fail "Couldn't download Celestine. Nothing was changed."
    case "$pkg" in
        *.zip) unzip -tq "$tmp/$pkg" ;;
        *) tar -tzf "$tmp/$pkg" ;;
    esac >/dev/null 2>&1 || fail "The download is damaged. Nothing was changed."

    # Libraries the new version may no longer have. Settings stay.
    rm -f "$game/celestine/"*.dll "$game/celestine/"*.dylib "$game/celestine/"*.so
    case "$pkg" in
        *.zip) unzip -oq "$tmp/$pkg" -d "$game" ;;
        *) tar -xzf "$tmp/$pkg" -C "$game" ;;
    esac
    # zip keeps no modes when unzip runs without them; run.sh and the offline launcher must stay runnable.
    chmod +x "$game/run.sh" "$game/Play without Steam."* 2>/dev/null || true

    local options="\"$game/run.sh\" %command%"
    if [ "$os" = macos ]; then
        printf '%s' "$options" | pbcopy 2>/dev/null || true
    else
        { printf '%s' "$options" | wl-copy 2>/dev/null || printf '%s' "$options" | xclip -selection clipboard 2>/dev/null; } || true
    fi
    echo "Celestine is installed. Mods go in $game/Mods."
    echo
    echo "In Steam, open the game's Properties and paste this into Launch Options (it may have been copied):"
    echo
    echo "    $options"
}

main "$@"
