# Nuzlocke Mode

Nuzlocke challenge rules for Pokémon Emerald Expansion game servers on ADMG-101. When a player starts a new game,
Professor Birch asks whether they want to take the challenge (unless `Offer Nuzlocke mode` is `No`). If they accept,
the mod tracks their run in the server's character record and enforces the rules until they become Champion or white
out.

## What the mod enforces

- **Fainting is permanent.** Any party Pokémon that faints in a covered battle is recorded as dead and removed from the
  party when the battle ends. If it held an item, the item goes to the bag, or to the PC if the bag is full. Revives
  and similar healing items cannot be used on dead Pokémon during covered battles (Revival Blessing is not covered).
- **One catch per area.** In wild covered battles, only the first encounter in an area can be caught; later encounters
  in that area block throwing Poké Balls (Safari Zone balls are not refused).
- **Whiteout ends the run.** If every non-egg Pokémon in the party has 0 HP, the run is marked lost, the character is
  closed on the server, and the game over screen is shown.
- **Trades and Champion.** A player in a run can't trade until they become Champion, unless the server owner allows it.
  Becoming Champion completes the run, opens trading, and either ends or keeps the rules depending on the server's
  settings.

Covered battles are wild and trainer battles, excluding link battles, Battle Frontier, Trainer Hill, Secret Base, the
first battle, the catching tutorial, and recorded battles.

## Options

Each run saves the options that were active when it started, so changing settings later does not alter runs already
under way.

| Option (`id`) | Values | Default | What it does |
| --- | --- | --- | --- |
| `offer-nuzlocke-mode` | `Yes`, `No` | `Yes` | Ask new players to take the challenge; `No` starts no new runs |
| `rules-start` | `first Poké Balls`, `at once` | `first Poké Balls` | Wait for lab's first Poké Balls, or at once |
| `area` | `location name`, `each map` | `location name` | Track one catch per region location or per map |
| `dupes-clause` | `evolution line`, `species`, `off` | `evolution line` | No Poké Balls on repeats; area stays open |
| `shiny-clause` | `yes`, `no` | `yes` | Allow catching shiny wild Pokémon in any area |
| `static-encounters` | `use the area`, `free` | `use the area` | Whether scripted wild encounters use the area |
| `level-caps` | `off`, `15, 19, 24, 29, 31, 33, 42, 46, 58` | `off` | Pokémon can't level past the badge cap |
| `items-in-battle` | `allowed`, `not in trainer battles`, `never` | `allowed` | No bag items (`never` allows balls) |
| `battle-style-set` | `no`, `yes` | `no` | Lock battle style to `SET` (no free switch on KO) |
| `trades-before-becoming-champion` | `no`, `yes` | `no` | Allow trading before becoming Champion |
| `after-becoming-champion` | `rules end`, `rules continue` | `rules end` | End or keep rules after Champion |

A few details on how those options behave:

- **Rules start:** Rules either wait until Professor Birch's lab gives the first Poké Balls, or take effect at once.
- **Dupes clause:** A wild Pokémon whose evolution line (or species) was already caught — or is in the party at the
  battle's start — can't be caught, and it doesn't use up this area. In a double wild battle, catching the second
  Pokémon records the first one's line.
- **Level caps:** Pokémon can't level past the cap for the badges held (0 through 8+ badges).
- **Items in battle and battle style:** `not in trainer battles` blocks bag items in trainer battles; `never` blocks
  them in all covered battles except Poké Balls in wild battles, where a non-ball item shows the game's own "It won't
  have any effect." `Battle style SET` locks the battle style to `SET`, so players can't switch Pokémon for free when
  an opponent faints.

## Build and install

You need the .NET 10 SDK and access to the package feed that provides `EmeraldExpansion.Sdk` and `ADMG101.ModApi`.

```powershell
dotnet build -c Release
```

To package the mod, put `mod.json`, `bin\Release\net10.0\nuzlocke.dll`, and `texts.json` at the root of a zip (for
example `nuzlocke-1.0.0.zip`).

Put the zip in the game server's mods folder, `server/mods` inside the server's data folder. Passing `--mods` to the
game server is another way to fill that folder: on startup, it copies every `*.zip` from `--mods` into `server/mods`.
Once installed, the mod offers the challenge to every new character unless `Offer Nuzlocke mode` is `No`.

If multiple servers share a save store, run the mod with the same settings on every server in the cluster, because a
character's run belongs to the cluster.

## Settings and text

- **Settings file:** `settings/nuzlocke.ini` next to the server's other settings — in `--settings` if given, otherwise
  in `settings` beside `--save-store` (or `<out>/data/server/settings` when `--save-store` is not set).
- **Player text:** `texts.json` holds every line players see: Professor Birch's intro pages and prompt, in-run notices,
  game over pages, and Champion lines.

## How it's made

| File | What it does |
| --- | --- |
| `NuzlockeMod.cs` | Mod entry point, SDK bindings, battle/flag/save event handlers, and item-use hook |
| `NuzlockeRules.cs` | Pure rule checks for covered battles, area decisions, party wipe, and badge level caps |
| `RunRecord.cs` | Run state, per-run options, used areas, dead Pokémon list, and JSON serialization |
| `NuzlockeTexts.cs` | Loader for `texts.json` |
| `mod.json` | Mod manifest, dependencies, and `config_schema` options |
| `texts.json` | All in-game text shown to players |
| `tests/NuzlockeTests.cs` | xUnit tests for `RunRecord` and `NuzlockeRules` |

## License

MIT. See [LICENSE](LICENSE). Pokémon is a trademark of Nintendo, and this project isn't affiliated with Nintendo, Game
Freak or The Pokémon Company.
