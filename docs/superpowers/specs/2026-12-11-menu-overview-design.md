# Menu overview page — short design

Approved by the owner on 2026-12-11.

- **Why:** the menu opens straight onto one mod's settings; the owner wants a landing page for Celestine itself.
- **What:** an "Overview" row pinned above the mod list; the menu opens on it. Its pane shows:
  - Celestine's version and the game's version;
  - one line of counts by state (loaded, failed, unsupported, skipped, off this session), leaving out zeros;
  - "Needs attention": each mod that didn't load, with its name and the first line of its reason; clicking one opens its pane. When none: "Every mod loaded.";
  - "Open Mods folder" and "Open log" buttons;
  - Celestine's own setting, the menu key (it had no place in the menu before).
- **Not included:** logs shown in-game, update checks (Celestine Client's job).
- **Approaches:** one sensible way: a pseudo-row in the existing list/pane layout. A separate tab bar was considered and dropped: the list already is the navigation.
