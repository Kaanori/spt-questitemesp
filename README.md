# QuestItemESP (quest item ESP)

**Shows you where your quest items are.** In-raid markers for quest items, quest zones, keys and your own extracts, with name, distance and the amount you still need.

> **For SPT only (offline, bots only).** Never use in the real Escape from Tarkov.

## Features

Every category can be switched on or off in the F12 menu.

| Category | What is marked |
|---|---|
| **Quest items** | Items with the quest flag: folders, markers, hard drives, hidden crates |
| **Items required by quests** | Normal items an active quest asks for, optionally with the amount still missing |
| **Items to bring** | What you have to carry to a place is highlighted |
| **Quest zones** | Places to plant, mark or visit, optionally without a distance limit |
| **Keys and keycards** | In different colours for keys you own and keys you miss, optionally only the missing ones |
| **My extracts** | Your own exits: open, countdown running or unconfirmed |
| **Containers and corpses** | Also searches crates, jackets, safes and bodies |

Markers are only drawn when it makes sense: not in the inventory, not after death and not while aiming through optics.

## Settings

F12 menu, **QuestItemESP**:

| Setting | Default |
|---|---|
| **Toggle key** | `F8` shows and hides the markers |
| **Max distance** | 150 m (10-1000) |
| **Refresh interval** | 0.5 s (0.1-5) |
| **Maximum number of labels** | 12, the nearest first |
| **Show through walls** | on |

There are more settings for categories, colours, font size and symbols.

---

## How this mod was made (AI disclosure)

This mod was **programmed by Claude**, an AI assistant made by Anthropic.
**Kaan was the tester**: Kaan has no programming background, played with the mod
on SPT 5.0.0, reported what went wrong, and Claude fixed it. No human programmer
has reviewed the code. It is open source so anyone can check it — if you find a
bug, please open an [issue](https://github.com/Kaanori/spt-questitemesp/issues).

## Requirements

- SPT 5.0.0 (EFT 1.3.5.1). This version does not run on SPT 4.1 - see the older releases for that. BepInEx ships with SPT.

## Installation

1. Download `QuestItemESP-3.0.0.zip` from the [Releases](https://github.com/Kaanori/spt-questitemesp/releases) page.
2. Extract it **into your SPT game folder** (the folder that contains `EscapeFromTarkov.exe`).
   The ZIP already has the right layout; the mod ends up in `BepInEx/plugins/`.
   On Windows, make sure "Extract All" does not add an extra subfolder.
3. Restart the game.

## Uninstall

Delete the mod's files from `BepInEx/plugins/` (settings: `BepInEx/config/` for client mods) and restart the game.

---

## Origin

Icons, colour scheme and the "when to draw" logic come from **QuestMarkers** by *maschine* (MIT). See [THIRD-PARTY-NOTICES.md](https://github.com/Kaanori/spt-questitemesp/blob/main/THIRD-PARTY-NOTICES.md).

## Building from source

Needs the .NET 10 SDK. The game references come from NuGet (see `nuget.config`).

```bash
./build.sh             # Linux: build only
./build.sh --install   # build and copy into the game folder
```
```powershell
.\build.ps1            # Windows
.\build.ps1 -Install
```

The game folder is set in `Directory.Build.props` (Windows default `C:/SPT`)
or via the environment variable `SPT_DIR`.

## Support

Bugs and questions: [GitHub issues](https://github.com/Kaanori/spt-questitemesp/issues).

## License

MIT — see [LICENSE](https://github.com/Kaanori/spt-questitemesp/blob/main/LICENSE).
