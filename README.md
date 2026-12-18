# BeastieBuddy
Searchable bestiary for Beastmaster use in FFXIV
<img width="640" height="640" alt="BeastieBuddy" src="https://github.com/user-attachments/assets/a6ee9832-b7bb-4cfe-9355-7fd706f08007" /> />

<img width="1210" height="463" alt="search works" src="https://github.com/user-attachments/assets/176e0892-5eab-4ad7-bdce-a5a029399324" /> <br>
![Bestiary card view wip](bestiaryv2.PNG) <br>
 ![GitHub Downloads (all assets, all releases)](https://img.shields.io/github/downloads/rail2025/BeastieBuddy/total) <br>
 ![GitHub Downloads (all assets, latest release)](https://img.shields.io/github/downloads/rail2025/BeastieBuddy/latest/total?label=Latest%20catches&labelColor=brown&color=purple) <br>
 



### Activating in-game

1. Launch the game and use Dalamud plugin installer and search for BeastieBuddy. install.
2. Open plugin window with /bbuddy and search for mobs name in window, or type /bbuddy <name> and it will search that name, like /bbuddy Lobo.
3. Type `/bbuddycfg` to open the settings window independently of the main window.
4. Type `/bbuddyclear` or click **Remove VFX marker** to clear the current world effect. The map flag and the VFX-enabled setting remain unchanged. To disable future effects, uncheck **Enable VFX markers** in Settings.

🔹 Data sourced from the community-maintained [FFXIV Wiki](https://ffxiv.consolegameswiki.com/wiki/).  
🔹 Dataset cleaned, structured, and updated every content patch (within a few days once data is logged)  
🔹 By default, mob data is served via a lightweight API for ease of updates.  
🔹 Want to go fully offline? You can run a scraper and use a local dataset instead.

## Credits
* **NorthStar** by [Pistachio Herald](https://github.com/pistachio-dev/NorthStar) - For the VFX spawning and file replacement architecture.

## Localization

The plugin now offers **Automatic (game language)**, **English**, and **Deutsch**
in Settings. Automatic uses the current FFXIV client language (German or English;
other languages fall back to English). The selected preference is saved with the
plugin configuration and can be changed without restarting the game.

Plugin interface strings are translated in `Localization/de.json`. English
source strings are the translation keys and fallback; keep format placeholders
such as `{0}` and `{1:F1}` intact when editing the translation. All chat
command help messages follow the selected plugin language. The plugin installer
metadata (`Punchline` and `Description`) is intentionally left in English:
[Dalamud API 15 plugin manifests](https://dalamud.dev/plugin-development/plugin-metadata/)
provide only one string per field, without a locale-specific alternative.

Game names are **not** translated by hand. The plugin joins the English and
German Lumina sheets locally by row ID (`BNpcName`, `PlaceName`,
`ContentFinderCondition`, and `Action`). Remote data and YAML stay in their
original form; UI labels and bilingual searches use the local lookup.

The spawn API currently returns English wiki names and coordinates, not
`BNpcName` row IDs. Therefore, the lookup only displays a German name when all
matching English rows agree on a nonempty German name. Unknown, incomplete, or
ambiguous names retain the original English value. The wiki's explicit
`(Enemy)` disambiguation suffix is recognized, but arbitrary suffixes are not
removed. A future API field for the authoritative name row ID would make it
possible to resolve otherwise ambiguous names. Server-provided tips, custom
ability-effect descriptions, and names absent from the game sheets retain their
source language.

Monster and spell searches accept English and German names. The remote search
still uses the existing English API; exact or narrow German-only searches first
request canonical English names and try the original input only if those return
no results. Localized substring searches are limited to four additional queries
to avoid excessive server load. Identical concurrent API requests are shared
and successful responses are cached for 30 seconds; each network request has a
10-second timeout. A broad localized
query prompts the user to enter a more specific name. The existing limit of 25
search results is retained.

### Map resolution

Search results open the map and set a flag using Dalamud's supported map-link
API. Known dungeon results in the monster search instead report their localized
Dungeon Finder name in chat, even if the API provides no coordinates. Dungeon
identification uses the official `ContentFinderCondition` content type and
territory; multiple floors of a single dungeon are valid for this chat-only
response. A regular or unknown location without coordinates is not assumed to
be a dungeon.

The Diadem is handled separately: outside the current gathering instance,
show the entrance NPC, location and gatherer requirement in chat. Inside, use
the player's live territory and its verified map rather than a legacy Diadem
variant. Place the flag and optional VFX marker normally, but never auto-teleport.
Current variants are derived from the official gathering content type and
Diadem place name row rather than hard-coding a single territory ID.

The original zone string is resolved against the installed game's
`Map`, `TerritoryType`, `PlaceName`, and `ContentFinderCondition` sheets,
in English and German. The index includes official place names without
articles, submaps and floor names, duty names, and common separators such as
`Haukke Manor: Second Floor` or `Haukke Manor (Second Floor)`. It recognizes
wiki suffixes `(Zone)`, `(Area)`, and `(Location)`, plus Unicode apostrophe
and dash variants. Difficulty names are preserved. No large external map
table is shipped, so updated game sheets are used after each plugin reload.

Shared primary maps retain the correct territory IDs for distinct duties.
For reworked duties, submaps owned by an obsolete territory are recovered
only if a unique active territory references that map family. A broad region,
an ambiguous floor, or missing coordinates cannot safely identify a flag.
The plugin reports these cases rather than choosing an arbitrary map.

#### Adding a missing wiki alias

On first launch the plugin creates `map-aliases.json` in its configuration
directory. If a location string cannot be resolved, the Dalamud log will
contain a `[Map] Unresolved zone` message with the original name and any
matching territory/map ID pairs. To add a verified alias, edit that file
while the plugin is unloaded and reload it. For example (illustrative alias):

```json
{
  "Example wiki name for Western Thanalan": {
    "TerritoryId": 140,
    "MapId": 20
  }
}
```

All pairs are checked against the installed game data. Overrides can add a
missing name or select a candidate for an ambiguous name; they cannot change
a unique official mapping to another map. Valid IDs supplied by the source
API take precedence. Only select an ambiguous map when you have verified the
actual floor: the same XY coordinates can occur on different floors. The
plugin cannot infer an absent floor or monster-spawn ID from coordinates
alone.

### Native hunting log

Enable **Enable hunting log clicks** in Settings (enabled by default). Open the
original FFXIV hunting log (`B`, default keybind) and left-click any monster
name from any of the nine base classes or three Grand Companies. BeastieBuddy
reads all populated `MonsterNote` entries, joins `MonsterNoteTarget` and
`BNpcName` row IDs, and scopes same-name targets to the currently selected
class/company and rank. The native client's language is independent of the
plugin language. Actual UI text nodes are recognized without fixed row IDs.
German BNpcName entries containing grammatical placeholders (for example
`silvanisch[a] Schreierin`) are formatted with Dalamud's
`ISeStringEvaluator.EvaluateObjStr` and the official BNpcName row ID,
so the native click index and German search both use the displayed name.

- For outdoor monsters, query the existing English API for exact spawn
  coordinates, prefer the official hunting-log zone/subarea, and prioritize
  an eligible spawn in the current territory. If there are multiple actual
  locations, prefer the one nearest the official area label.
- If the API does not provide suitable coordinates, use the installed game's
  `MapMarker` entry for the official hunting-log subarea. The chat message
  explicitly identifies this as an **approximate area marker**, not an exact
  spawn. Automatic teleportation is disabled for this approximate fallback.
- For dungeon targets, print the monster and localized dungeon names in chat
  with a Duty Finder instruction. Do not open the map, set a flag, display a
  beacon, or auto-teleport, even if the entrance marker is available. No
  network call or dungeon-internal monster coordinates are needed.
- The original game log can remain open. By default, the search list opens
  only when a destination cannot be resolved due to missing or ambiguous
  identity data. Enable **Open monster search on hunting log click** in
  Settings (off by default) to also open the monster search tab after an
  outdoor click, with the same already-retrieved search results and their
  other known locations. Map navigation and result clustering are unchanged;
  dungeon targets remain chat-only. No second network request is needed.

The map calculation converts official marker texture pixels into in-game
coordinates. Only a verified territory/map pair and the matching official
place-name row (or identical official name) are used. Exact outdoor spawns
reuse the existing flag, beacon, and optional auto-teleport action.

As of the tested game-sheet export, 666 populated monster slots reference 362
distinct target rows, across all 12 classes/companies; the 68 official
zone/subarea pairs have valid map markers, including all four hunting-log
dungeon entrances. The test data is not shipped with the plugin: maps,
markers, names, targets, and class/rank entries are read from the installed
game sheets on plugin initialization.

The integration observes left-button press/release on the framework thread,
uses the game's topmost native addon collision and current visible name bounds,
and requires the same monster name, UI node and log page at both ends of a
click. It does not modify the game's text nodes or register native event
handlers. Verify the native click behavior after a game patch, including
scrolling, class/rank changes, overlapping native windows, opening/closing
the log, disabling the option, and reloading the plugin with the log open.

### Blue Mage spellbook localization

The spellbook joins the official `AozActionTransient.Number` and
`AozAction` rows to their exact player `Action` IDs rather than relying
on action names shared by player and enemy actions. The YAML source spell
number and English name are validated before applying the German display
name. Search accepts either name. If a number or name does not agree with
the game sheets, keep the original English YAML name rather than guessing.

### Startup performance

The verified map index and the dependent native hunting-log index are built
sequentially on background tasks; only completed data is used. Search
requests await map readiness asynchronously; native UI reads and map/flag
actions stay on the framework thread. When the bestiary is opened before
initialization finishes, a localized chat message indicates that data is
loading. The localization indexes pre-warm after the initial data load.
The game data workers wait for the synchronous constructor to complete.
The Blue Mage YAML and Beastmaster journal cache are also read and parsed on
background tasks. Unloading cancels pending initialization. The
`[Startup]`, `[Map]` and `[HuntingLog]` log entries report the individual
constructor phases and background index times separately.

### Localization tests

The name matching, duplicate handling, fallback, bounded search query expansion,
language selection, and translation format placeholders can be tested without
FFXIV installed:

```sh
dotnet run --project Tests/Localization.Tests.csproj
```

Before releasing, test with a German and an English game client, switch languages
while each tab is open, reload the plugin to verify the preference persists,
search for known enemies in both languages, and verify map flags, beacons,
spell sources, bestiary collection state, and Combat Lab rankings. Check for
clipped longer German labels in the list and card layouts.
