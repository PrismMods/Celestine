#!/bin/bash
# Starts the game with Celestine when Steam isn't running. Opening the game itself would start it without
# Celestine, which is otherwise loaded by run.sh in Steam's launch option.
cd "$(dirname "${BASH_SOURCE[0]}")" || exit 1
if [ -d ADanceOfFireAndIce.app ]; then
    # Through open, not run.sh: a game started by Terminal asks for Input Monitoring in Terminal's name.
    exec open --env DOORSTOP_ENABLED=1 \
        --env "DOORSTOP_TARGET_ASSEMBLY=$PWD/celestine/Celestine.Core.dll" \
        --env "DYLD_INSERT_LIBRARIES=$PWD/libdoorstop.dylib" \
        "$PWD/ADanceOfFireAndIce.app"
fi
for game in ADanceOfFireAndIce.x86_64 ADanceOfFireAndIce; do
    if [ -x "$game" ]; then exec ./run.sh "$game"; fi
done
echo "A Dance of Fire and Ice isn't in this folder. Keep this file in the game's folder, next to run.sh." >&2
exit 1
