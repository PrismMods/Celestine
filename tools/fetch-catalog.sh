#!/bin/bash
# Usage: fetch-catalog.sh <list.tsv> <outdir>
# Each list line is "<id>\t<url>". Downloads each into a fresh <outdir>/<id>/ and unzips zips there.
# Downloaded mods are untrusted data: this never runs anything it fetches.
set -euo pipefail
[ $# -eq 2 ] || { echo "usage: $0 <list.tsv> <outdir>" >&2; exit 2; }
list=$1 out=$2
while IFS=$'\t' read -r id url; do
  [ -n "$id" ] || continue
  dir="$out/$id"
  mkdir "$dir"   # fails if it exists: every mod gets its own fresh folder
  if ! curl -fsSL --proto =https --max-time 300 -o "$dir/download" "$url"; then
    echo "FAIL $id $url" >&2; rm -rf "$dir"; continue   # leave no folder behind, so a re-run works
  fi
  if unzip -tq "$dir/download" >/dev/null 2>&1; then
    if ! unzip -q "$dir/download" -d "$dir"; then echo "FAIL unzip $id" >&2; rm -rf "$dir"; continue; fi
    rm "$dir/download"
  else
    mv "$dir/download" "$dir/$id.dll"
  fi
  echo "ok $id"
done < "$list"
