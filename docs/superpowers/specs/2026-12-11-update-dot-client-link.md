# Update dot: linking Celestine's menu with Celestine Client

Status: plan only, not built. The menu already has the blue dot (`MenuDot.Update`, `MenuModel.DotOf(..., update: true)`);
nothing sets it yet.

## Who knows what

- Celestine Client fetches `mods.json` (the catalog) at launch and already picks the right build per game version and loader.
- Celestine knows each loaded mod's id and version (`MenuRow.Id`, `MenuRow.Version`) and must stay offline: no
  network code in the loader.

So Celestine Client decides what is an update; Celestine only shows it.

## The link: a file Celestine Client writes, Celestine reads

Celestine Client writes `<game>/celestine/updates.json` after each catalog check, and deletes it when nothing is outdated:

```json
{ "checked": "2026-12-11T21:00:00Z", "mods": { "KeyViewer": "1.4.0", "XPerfect": "3.1.0" } }
```

- Keys are mod ids as Celestine reports them in `celestine/load-report.json` (Celestine Client already reads that file).
- Values are the newest version Celestine Client would install for this game and loader, not the catalog's newest.
- Only mods with an update are listed.

Celestine reads it once when the menu first opens (and again on mod reload), never per frame. A row gets the blue dot
when the file lists its id with a version different from `row.Version`. Hovering the dot reads
"Update 1.4.0 available in Celestine Client". Red and yellow still win over blue (`DotOf` already orders them).

A missing, stale or unreadable file means no blue dots. Celestine never writes the file.

## Why not other ways

- Celestine reading `mods.json` itself: needs network in the loader and duplicates Celestine Client's version picking.
- A socket or pipe to Celestine Client: Celestine Client is usually closed while the game runs.

## Work

1. Celestine Client: write and clear `updates.json` in the update check (Dart backend), with a test from a fixture catalog.
2. Celestine: `UpdateFile.Read(path) -> IReadOnlyDictionary<string,string>`, tolerant of a missing or bad file, with
   tests; pass `update` into `DotOf` from `DrawDot`.
3. Optional: an "Open Celestine Client" button in the overview when any update is listed.
