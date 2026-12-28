# Nuzlocke Mode

Nuzlocke challenge rules for Pokémon Emerald Expansion game servers on ADMG-101. When a player starts a new game,
Professor Birch asks whether they want to take the challenge (unless `Offer Nuzlocke mode` is `No`). If they accept,
the mod tracks their run in the server's character record and enforces the rules until they become Champion or white
out. Hoenn and Kanto are each a run of their own.

## What it shows

This is a working example for romhackers: a challenge whose rules and records a game server keeps. Start with
`NuzlockeMod.cs`, which connects the mod to the game's
[events](https://github.com/WeAreAllYokoi/eesdk/blob/main/wiki/Events.md). From there:

- **Keep a record the server owns.** `NuzlockeMod.Records.cs` stores each run in the server's character record, refuses
  trades and closes a character whose run is lost.
- **Ask a question in Professor Birch's intro.** `NuzlockeMod.Scripts.cs` has the question, and the
  [event script](https://github.com/WeAreAllYokoi/eesdk/blob/main/wiki/Event-scripts.md) that tells players which Pokémon they lost.
- **Change battles as they happen.** `NuzlockeMod.Battles.cs` refuses catches, removes fainted Pokémon once the battle
  ends and shows the game over screen.
- **Start a player over in another region.** `NuzlockeMod.Crossings.cs` asks before a trip and changes where it lands,
  `NuzlockeMod.Regions.cs` sets the player's Pokémon and items aside and starts a region over, and
  `NuzlockeMod.LaterRuns.cs` asks a question on the game over screen.
- **Give rewards.** `NuzlockeMod.Rewards.cs` awards a badge, changes the Trainer Card and adds a new Poké Ball.
- **Test the rules without the game.** `NuzlockeRules.cs` and `RunRecord.cs` don't touch the running
  game, so `tests/NuzlockeTests.cs` can check them alone.

It's made for our numbered builds of Emerald Expansion, from build 48 on. It also loads on a hack built from Emerald
Expansion if the hack's ROM [describes its own
build](https://github.com/ADMG-101/romhacking-guide/blob/main/src/hacks/get-your-hack-ready.md#3-describe-the-build)
and the hack still has what the mod uses.

### Not there yet

- The challenge needs a game server. Without one, Professor Birch still asks, but a yes starts a normal game.

## What the mod enforces

- **Fainting is permanent.** Any party Pokémon that faints in a covered battle is recorded as dead and removed from the
  party when the battle ends. If it held an item, the item goes to the bag, or to the PC if the bag is full. Revives
  and similar healing items cannot be used on dead Pokémon during covered battles (Revival Blessing is not covered).
- **One catch per area.** In wild covered battles, only the first encounter in an area can be caught; later encounters
  in that area block throwing Poké Balls (Safari Zone balls are not refused).
- **Whiteout ends the run.** If every non-egg Pokémon in the party has 0 HP, the run is marked lost, the character is
  closed on the server, and the game over screen is shown. A run in another region ends differently, as
  [below](#runs-in-another-region). In a battle beside a partner, a Sky Battle, or one where the player brings some
  Pokémon and picks from them, only part of the party may take part. If those faint and the battle is still won, the run
  goes on with the rest. If it's lost, the run ends.
- **Trades and Champion.** A player in a run can't trade until they become Champion, unless the server owner allows it.
  Becoming Champion completes the run, opens trading, and either ends or keeps the rules depending on the server's
  settings.

## Runs in another region

Each region is a challenge of its own, played one at a time. The first is the one the new game begins in, and until the
player wins it they can't go to another: Fly, a Captain, a door or a map's edge tells them so and leaves them where they
are. After that win, the Air Boat Captain takes them on. A train that asks the game's travel rules turns them away until
they've won every region, unless no Captain takes them there. Set `Other regions open` to `from the start` to open the
other regions at once.

A Nuzlocke player who travels to a region they haven't won starts with nothing there: no Pokémon, items or money, only
their key items. What they had is kept for them, and they get it back whenever they return. Each region keeps its own
Pokémon, items and run, so they can go back and forth, and their things change over on every trip until both regions
are won.

- **Before it happens,** the balloon's Captain tells them and asks if they still want to fly. A player who walks or uses
  Fly is asked on arrival, and a no takes them back to where they were.
- **In Kanto,** they wake up in the player's house in Pallet Town. The rules start as Professor Oak gives them their
  first Poké Balls, and level caps count Kanto's badges.
- **In Hoenn,** they arrive in the moving truck, where a new game begins.
- **If the whole party faints,** that region's run is over, and the player chooses. `START OVER HERE` clears what they
  had there and begins the region again. `FLY BACK` returns them to what they left at home, and their next visit starts
  fresh.
- **Once both regions are won,** everything still set aside goes to the player's PC and bag. What doesn't fit waits, and
  is tried again at each new map and load.

A region another mod adds, such as [Wild Alola](https://github.com/WeAreAllYokoi/wild-alola), has no challenge of its own. A
player can visit it from any region they've won, with the team they have there, and what they catch joins that team. From a
region they haven't won they're turned away. The mod knows such a region by the `Region` that its
[map names](https://github.com/WeAreAllYokoi/eesdk/blob/main/wiki/Maps.md) are given: one that isn't Hoenn's or Kanto's. Maps
without one count as Hoenn's.

Losing the first run before winning a region closes the character. A later loss closes it only if there's no way to go
on: the region can't start over, and the player has no Pokémon left anywhere, the PC and the Day Cares included. Eggs
don't count.

With `Arrivals start fresh` set to `no`, or on a build older than 48, players bring everything with them, and the rules
apply from the moment they arrive. Losing then takes only the Pokémon that died. `START OVER HERE`, which needs build
48, begins the region again with the rest, except a Pokémon left in Route 5's Day Care when that region is Kanto, or the
plot items Hoenn's story gives again. `FLY BACK` is offered while there's a Pokémon to go on with, in the party, the PC
or a Day Care. With `Fresh starts on` set to `none`, the first run covers every region, except for players who already
have runs in two. For everyone else, Hoenn and Kanto are both open, and a region another mod adds opens after the first
win.

## What a Champion receives

Back at home after the Hall of Fame and the credits (the bedroom in Hoenn, Pallet Town in Kanto), the player is told
they completed the challenge, and gets their rewards in this order:

- **The NUZLOCKE BADGE.** The back of their Trainer Card lists it, with the region they won.
- **A look for their Trainer Card.** They choose one of 16 colours or a design: the patterns, the region they won, a
  Hoenn or Kanto starter from their party, or a Pokémon type. When `Animated card designs` allows it, they then choose
  an animation. The look stays for good, and the card's Hall of Fame star turns red.
- **The CHAMPIONS BALL.** One ball, used up by its catch: it always catches and makes the Pokémon shiny. It can't be
  sold, tossed or given to a Pokémon to hold, so it stays with the character who won it. If the bag is full, it goes to
  the PC, and if that is full too, the player gets it at a later load.

If the player leaves partway through, what they haven't received comes the next time they load their save. Leaving
during the Champion lines shows those again.

With the default setting, `after winning more than one region`, a player can choose an animation from their second win;
`after any win` lets every Champion choose one.

## Covered battles

Covered battles are wild and trainer battles, excluding link battles, Battle Frontier, Trainer Hill, Secret Base, the
first battle, the catching tutorial, and recorded battles.

If the rules continue after becoming Champion, losing the whole party ends nothing. Instead, one Pokémon from the PC
joins the player, or one from a Day Care if the PC has none. If they have none there either, the last to faint stays.

## For other mods

A mod can use two keys, each a `Func<GuestContext, bool>`. Neither mod needs the other to be installed.

- **`nuzlocke:spares-battle`:** provide it, and return `true` as a story battle of yours starts. Nuzlocke then leaves that
  battle alone: Pokémon that faint aren't lost, the run can't end, and any catch is allowed and doesn't use up the area.
  It asks once, when the battle starts. Level caps and the options for items and battle style still apply. Fainted Pokémon
  stay at 0 HP, so heal the party afterwards if they shouldn't count as fainted in the next battle. If two mods provide
  this key, Nuzlocke asks only the one that comes first in the mod order.
- **`nuzlocke:rewards-playing`:** read it to wait for the Champion's rewards. It's `true` from the win until the last
  message at home has closed. Check it when the player can walk, and again later while it's `true`.

```csharp
private static readonly ModKey SparesBattle = ModKey.Of("nuzlocke", "spares-battle");
private static readonly ModKey RewardsPlaying = ModKey.Of("nuzlocke", "rewards-playing");

mod.Provide<Func<GuestContext, bool>>(SparesBattle, _ => _isStoryBattle);

bool mustWait = mod.Providers.TryGetKeyed<Func<GuestContext, bool>>(RewardsPlaying, out var isPlaying, out _)
    && isPlaying(context);
```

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
| `level-caps` | `off`, `by badges` | `off` | Pokémon can't level past the next Gym Leader's strongest |
| `items-in-battle` | `allowed`, `not in trainer battles`, `never` | `allowed` | No bag items (`never` allows balls) |
| `battle-style-set` | `no`, `yes` | `no` | Lock battle style to `SET` (no free switch on KO) |
| `trades-before-becoming-champion` | `no`, `yes` | `no` | Allow trading before becoming Champion |
| `after-becoming-champion` | `rules end`, `rules continue` | `rules end` | End or keep rules after Champion |
| `arrivals-start-fresh` | `yes`, `no` | `yes` | Start with nothing in a region the player hasn't won |
| `fresh-starts-on` | any of `balloon`, `walking` and `Fly`, or `none` | `balloon, walking, Fly` | The ways of arriving that start a player fresh |
| `warn-before-a-fresh-start` | `yes`, `no` | `yes` | Tell the player, and ask, before a fresh start |
| `when-a-later-run-is-lost` | `ask the player`, `always START OVER HERE`, `always FLY BACK` | `ask the player` | What follows losing a run in another region |
| `other-regions-open` | `after the first win`, `from the start` | `after the first win` | When a character can go to another region |
| `animated-card-designs` | `after winning more than one region`, `after any win`, `never` | `after winning more than one region` | When a Champion can animate their card's look |
| `trainer-card-badges` | `Hoenn`, `Kanto`, `both` | `Hoenn` | Whose badges the Trainer Card's front shows, for every player |

The Trainer Card options and those for other regions aren't part of a run: a change to them applies to everyone once the
server restarts. A game
build older than 48 can't show one region's badges on a card with looks, so there the card shows both regions'.

A few details on how the other options behave:

- **Rules start:** Rules either wait until Professor Birch's lab gives the first Poké Balls, or take effect at once.
- **Dupes clause:** A wild Pokémon whose evolution line (or species) was already caught — or is in the party at the
  battle's start — can't be caught, and it doesn't use up this area. In a double wild battle, catching the second
  Pokémon records the first one's line.
- **Level caps:** Pokémon can't level past the cap for the badges held in the region, from none to eight. Hoenn's caps
  are 15, 19, 24, 29, 31, 33, 42, 46 and 58, and Kanto's are 14, 21, 24, 29, 43, 43, 47, 50 and 63.
  Rare Candies and Exp. Candies stop there too. A Rare Candy still evolves a Pokémon at the cap that is ready to evolve.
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
example `nuzlocke-1.5.0.zip`).

Put the zip in the `mods` folder of the game server's folder, and start the server again. That folder is there if the
server was set up with `--new-server`. For a server started with `--listen` and no folder of its own, put the zip in the
folder that `--mods` names. Once installed, the mod offers the challenge to every new character unless
`Offer Nuzlocke mode` is `No`.

If multiple servers share a save store, run the mod with the same settings on every server in the cluster, because a
character's run belongs to the cluster.

## Settings and text

- **Settings file:** `settings/nuzlocke.ini` in the game server's folder, once the server has started with the mod. For a
  server without a folder of its own, `nuzlocke.ini` is in the folder that `--settings` names. Without `--settings`, it's
  in `settings` beside `--save-store`, or in `<out>/data/server/settings` if that isn't given either.
- **Player text:** `texts.json` holds every line players see: Professor Birch's intro pages and prompt, in-run notices,
  the Captain's warning, game over pages and answers, Champion lines, the names of the Trainer Card looks (a starter's
  design has the species' name), and the CHAMPIONS BALL.

## How it's made

| File | What it does |
| --- | --- |
| `NuzlockeMod.cs` | Where the mod starts: reads the settings and connects the other files to the game's events |
| `NuzlockeMod.Battles.cs` | Catches, fainting, whiteouts, items used in battle, and what's lost after a battle |
| `NuzlockeMod.Records.cs` | Loading, saving and closing a run, trades, level caps and bag rules |
| `NuzlockeMod.Scripts.cs` | Professor Birch's question, and the messages after a battle |
| `NuzlockeMod.Crossings.cs` | The ways into another region: the Captain's question, and the one on arrival |
| `NuzlockeMod.Regions.cs` | Each region's run and belongings: what stays, what comes back, and fresh starts |
| `NuzlockeMod.OneRegion.cs` | One region at a time: refusing trips to another or to a bonus region, and telling Linked Regions who has a run for each region and hasn't won them all |
| `NuzlockeMod.OtherMods.cs` | The two keys other mods can use: `nuzlocke:spares-battle` and `nuzlocke:rewards-playing` |
| `NuzlockeMod.LaterRuns.cs` | Losing a run in another region: starting over, or flying back |
| `NuzlockeMod.Rewards.cs` | The Champion's lines, badge, Trainer Card look and CHAMPIONS BALL |
| `CardLooks.cs` | The Trainer Card's colours and designs |
| `NuzlockeRules.cs` | Pure rule checks for covered battles, area decisions, party wipe, badge level caps, arrivals in a region, and animations |
| `RunRecord.cs` | Each region's run (state, options, used areas, dead Pokémon), regions won, chosen card look, and JSON serialization |
| `NuzlockeTexts.cs` | Loader for `texts.json` |
| `mod.json` | Mod manifest, dependencies, and `config_schema` options |
| `texts.json` | All in-game text shown to players |
| `tests/NuzlockeTests.cs` | xUnit tests for `RunRecord`, `NuzlockeRules` and `CardLooks` |

## License

MIT. See [LICENSE](LICENSE). Pokémon is a trademark of Nintendo, and this project isn't affiliated with Nintendo, Game
Freak or The Pokémon Company.
