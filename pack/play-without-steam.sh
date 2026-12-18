#!/bin/bash
# Starts the game with Celestine when Steam isn't running. Opening the game itself would start it without
# Celestine, which is otherwise loaded by run.sh in Steam's launch option.
cd "$(dirname "${BASH_SOURCE[0]}")" || exit 1
if [ -d ADanceOfFireAndIce.app ]; then
    # Through open, not run.sh: a game started by Terminal asks for Input Monitoring in Terminal's name.
    managed="$PWD/ADanceOfFireAndIce.app/Contents/Resources/Data/Managed"
    legacy=()
    if [ ! -f "$managed/netstandard.dll" ] && [ ! -f "$managed/Newtonsoft.Json.dll" ] && [ -f "$PWD/celestine/legacy/netstandard.dll" ]; then
        legacy=(--env "DOORSTOP_MONO_DLL_SEARCH_PATH_OVERRIDE=$PWD/celestine/legacy")
    fi
    open "${legacy[@]}" --env DOORSTOP_ENABLED=1 \
        --env "DOORSTOP_TARGET_ASSEMBLY=$PWD/celestine/Celestine.Core.dll" \
        --env "DYLD_INSERT_LIBRARIES=$PWD/libdoorstop.dylib" \
        "$PWD/ADanceOfFireAndIce.app" || exit 1
    # Opened from Finder, this file runs in a Terminal window that would stay open: close it once this script has
    # exited, so Terminal doesn't ask about a running process.
    tty="${CELESTINE_TTY:-$(tty 2>/dev/null)}"
    if [ "${TERM_PROGRAM:-}" = Apple_Terminal ] && [ "${tty#/dev/}" != "$tty" ]; then
        osascript -e 'delay 0.5' -e 'tell application "Terminal"' -e 'repeat with w in windows' \
            -e "repeat with t in tabs of w
if tty of t is \"$tty\" then close w
end repeat" -e 'end repeat' -e 'end tell' </dev/null >/dev/null 2>&1 &
    fi
    exit 0
fi
for game in ADanceOfFireAndIce.x86_64 ADanceOfFireAndIce; do
    if [ -x "$game" ]; then exec ./run.sh "$game"; fi
done
echo "A Dance of Fire and Ice isn't in this folder. Keep this file in the game's folder, next to run.sh." >&2
exit 1
