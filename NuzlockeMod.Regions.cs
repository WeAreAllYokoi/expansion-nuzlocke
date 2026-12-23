using System.Buffers.Binary;
using System.Text;
using ADMG101.ModApi.Content;
using ADMG101.ModApi.Descriptors;
using EmeraldExpansion.Sdk;
using EmeraldExpansion.Sdk.Travel;

namespace EmeraldExpansion.Mods.Nuzlocke;

/// <summary>
/// The run and the belongings of each region: which region a save is in, what the player takes along or leaves on the way to
/// another, and what comes back at the end.
/// </summary>
public sealed partial class NuzlockeMod
{
    // In the game's own save, so a reset takes it back together with the Pokémon and items it describes
    private const string RegionKey = "region";

    /// <summary>What the mod knows of a region.</summary>
    /// <param name="Name">Its name in the record (<see cref="WonRegion"/>).</param>
    /// <param name="Region">Its number in the game.</param>
    /// <param name="PokeBallsFlag">Set as the player gets their first Poké Balls there.</param>
    /// <param name="ChampionFlag">Set when they become Champion.</param>
    /// <param name="BadgeFlags">Its eight badges.</param>
    /// <param name="LevelCaps">The strongest Pokémon of each Gym Leader and of the Champion, in the order they're met.</param>
    /// <param name="CanStartOver">Whether the game can start it over.</param>
    /// <param name="BoysHome">Where a fresh start wakes a boy, and where he returns to when no Captain flies there.</param>
    /// <param name="GirlsHome">The same for a girl.</param>
    private sealed record RegionFacts(
        string Name,
        Region Region,
        uint PokeBallsFlag,
        uint ChampionFlag,
        uint[] BadgeFlags,
        IReadOnlyList<int> LevelCaps,
        bool CanStartOver,
        HomeSpot BoysHome,
        HomeSpot GirlsHome)
    {
        public static IReadOnlyDictionary<string, RegionFacts> Read(ExpansionGame game)
        {
            uint Flag(string name) => (uint)game.Ids.Flags[name];
            var regions = new List<RegionFacts>
            {
                new(WonRegion.Hoenn, Region.Hoenn, Flag("FLAG_ADVENTURE_STARTED"), Flag("FLAG_IS_CHAMPION"),
                    [.. Enumerable.Range(1, 8).Select(i => Flag($"FLAG_BADGE0{i}_GET"))], NuzlockeRules.HoennLevelCaps,
                    CanStartOver: false, new HomeSpot("MAP_LITTLEROOT_TOWN", 5, 9), new HomeSpot("MAP_LITTLEROOT_TOWN", 14, 9)),
            };

            // Kanto's own FLAG_IS_CHAMPION says its Network Machine is linked, so its win is the game-clear flag. Professor
            // Oak gives the Pokédex and the Poké Balls in one scene.
            uint? Kanto(string name) => game.Layout.Descriptor.TryGetNamedValue($"ADMG_KANTO_FLAG_{name}", out long value) ? (uint)value : null;
            uint[] badges = [.. Enumerable.Range(1, 8).Select(i => Kanto($"BADGE0{i}_GET")).OfType<uint>()];
            if (Kanto("SYS_GAME_CLEAR") is { } clear && Kanto("SYS_POKEDEX_GET") is { } balls && badges.Length == 8)
            {
                var home = new HomeSpot("MAP_PALLET_TOWN_PLAYERS_HOUSE_2F", 6, 6);
                regions.Add(new(WonRegion.Kanto, Region.Kanto, balls, clear, badges, NuzlockeRules.KantoLevelCaps,
                    game.HasBelongings && game.Regions.CanRestart, home, home));
            }

            return regions.ToDictionary(r => r.Name, StringComparer.Ordinal);
        }
    }

    private sealed record HomeSpot(string Map, int X, int Y)
    {
        public TravelSpot Landing => new(ContentRef.Base(Map), X, Y);
    }

    private HomeSpot HomeSpotIn(RegionFacts region)
    {
        var game = Loaded.Game;
        bool isGirl = game.Layout.Access("SaveBlock2", "playerGender").ReadUInt(game.SaveBlocks.SaveBlock2) != 0;
        return isGirl ? region.GirlsHome : region.BoysHome;
    }

    private RegionFacts? RegionOf(GuestContext context, MapId map)
    {
        var region = Loaded.Game.Regions.RegionOf(context, map);
        return Loaded.Regions.Values.FirstOrDefault(r => r.Region == region);
    }

    private CrossingOutcome Decide(GuestContext context, GameState state, RegionFacts to, FreshStartWays way)
    {
        var loaded = Loaded;
        if (!HasRunPerRegion(state) || to.Name == state.Region)
        {
            return CrossingOutcome.KeepEverything;
        }

        bool startsFresh = loaded.Crossings.ArrivalsStartFresh && way != FreshStartWays.None && loaded.Crossings.Ways.HasFlag(way)
            && to.CanStartOver;
        return NuzlockeRules.Crossing(state.Record, state.Region, to.Name, HasSet(context, to), RunNumberInSave(to.Name), startsFresh);
    }

    private bool HasSet(GuestContext context, RegionFacts region) =>
        Loaded.Game.HasBelongings && Loaded.Game.Belongings.Has(context, region.Region);

    /// <summary>
    /// Moves the character into another region: what they have is set aside or kept, and that region's run goes on or starts.
    /// The next save writes the arrival and all of this at once.
    /// </summary>
    private CrossingOutcome Arrive(GuestContext context, GameState state, RegionFacts to, FreshStartWays way)
    {
        var record = state.Record;
        if (!HasRunPerRegion(state) || to.Name == state.Region)
        {
            return CrossingOutcome.KeepEverything;
        }

        var loaded = Loaded;
        var from = loaded.Regions[state.Region];
        bool lost = state.Run?.State == RunState.Lost;
        var outcome = Decide(context, state, to, way);
        if (outcome != CrossingOutcome.KeepEverything && !Swap(context, from, to, outcome, lost))
        {
            outcome = CrossingOutcome.KeepEverything;
        }

        if (outcome == CrossingOutcome.KeepEverything && lost)
        {
            // The team stays behind, so the first Pokémon in the PC, or else in a Day Care, takes its place
            LeaveLostTeam(context, state);
            loaded.Game.RunAtFieldBoundary(TakeOneAlong);
        }

        state.Region = to.Name;
        loaded.Game.SaveData.Set(RegionKey, Encoding.UTF8.GetBytes(to.Name));
        loaded.Game.SaveData.Remove(LeftFromKey);
        bool startsRun = outcome == CrossingOutcome.StartFresh
            || (outcome == CrossingOutcome.KeepEverything && !record.HasWon(to.Name)
                && (state.Run is not { State: RunState.Active } || state.Run.Number != RunNumberInSave(to.Name)));
        if (startsRun)
        {
            _ = StartRunHere(state, keptBelongings: outcome == CrossingOutcome.KeepEverything);
        }

        loaded.Mod.Log.Info($"{PlayerName()} went from {from.Name} to {to.Name}: {outcome switch
        {
            CrossingOutcome.StartFresh => "their run there starts with nothing",
            CrossingOutcome.TakeBack => "they have what they left there",
            _ => "they kept everything",
        }}.");

        // What comes back may be older than the record, so its run may have been lost since, or some of its Pokémon may have died
        if (!EndRunIfLost(context, state))
        {
            GoOnWithRun(context, state);
        }

        return outcome;
    }

    /// <summary>
    /// Changes what the player has over to the other region's. False when the game couldn't: the player then has what they had
    /// before, except that a lost run's Pokémon and items may already be gone.
    /// </summary>
    private bool Swap(GuestContext context, RegionFacts from, RegionFacts to, CrossingOutcome outcome, bool lost)
    {
        var loaded = Loaded;
        var belongings = loaded.Game.Belongings;

        // A lost run's Pokémon and items are gone, with the key items found since the other region's set was put aside. A region
        // that can't start over gives its key items and HMs only once, and its story needs them, so those stay.
        int[] keptHms = lost && !from.CanStartOver ? [.. HmsInBag(context)] : [];
        var left = lost
            ? belongings.Clear(context, from.CanStartOver && HasSet(context, to) ? to.Region : Region.None)
            : belongings.SetAside(context, from.Region);
        if (left != BelongingsResult.Done)
        {
            loaded.Mod.Log.Error($"{PlayerName()}'s things couldn't stay in {from.Name} ({left}), so they come along to {to.Name}.");
            return false;
        }

        if (outcome == CrossingOutcome.TakeBack)
        {
            Require(belongings.TakeBack(context, to.Region), $"giving back what was left in {to.Name}");
            GiveHms(context, keptHms);
            return true;
        }

        // HMs are kept only after losing Hoenn, which means Kanto is won, and a won region never starts fresh
        var restarted = loaded.Game.Regions.Restart(context, to.Region);
        if (restarted == RegionInitResult.Initialized)
        {
            return true;
        }

        if (!lost)
        {
            Require(belongings.TakeBack(context, from.Region), $"giving back what was just set aside in {from.Name}");
        }

        loaded.Mod.Log.Error($"{to.Name} couldn't start over for {PlayerName()} ({restarted}), so nothing stays behind.");
        return false;
    }

    private IEnumerable<int> HmsInBag(GuestContext context) =>
        Loaded.Hms.Where(hm => Loaded.Game.Functions.Call(context, "CheckBagHasItem", (uint)hm, 1) != 0);

    private void GiveHms(GuestContext context, int[] hms)
    {
        foreach (int hm in hms.Except(HmsInBag(context)).ToArray())
        {
            if (Loaded.Game.Functions.Call(context, "AddBagItem", (uint)hm, 1) == 0)
            {
                Loaded.Mod.Log.Error($"{PlayerName()}'s bag had no room for item {hm}, an HM they had before losing their run.");
            }
        }
    }

    private RegionRun StartRunHere(GameState state, bool keptBelongings)
    {
        var run = state.Record.StartRun(state.Region, Loaded.DefaultOptions, keptBelongings);
        SetRunNumberInSave(state.Region, run.Number);
        SaveRecord(state);
        return run;
    }

    // The game stops instead of going on with half of a change, and its save is still from before it
    private static void Require(BelongingsResult result, string what)
    {
        if (result != BelongingsResult.Done)
        {
            throw new InvalidOperationException($"The game refused {what}: {result}.");
        }
    }

    private int RunNumberInSave(string region) =>
        Loaded.Game.SaveData.Get($"run-{region}") is { Length: 4 } bytes ? BinaryPrimitives.ReadInt32LittleEndian(bytes) : 0;

    private void SetRunNumberInSave(string region, int number)
    {
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, number);
        Loaded.Game.SaveData.Set($"run-{region}", bytes);
    }

    /// <summary>
    /// Whether each region has its own run. A character who already has runs in two keeps them when the server's settings change
    /// to one run for every region, or what they set aside would never come back.
    /// </summary>
    private bool HasRunPerRegion(GameState state) =>
        state.Record.IsNuzlocke && (!Loaded.Crossings.OneRunEverywhere || Loaded.Game.SaveData.Get(RegionKey) is not null);

    /// <summary>For a new game: no region's run but the first, which every new game starts in Hoenn.</summary>
    private void ResetCrossings(GameState state)
    {
        var data = Loaded.Game.SaveData;
        foreach (string region in Loaded.Regions.Keys)
        {
            data.Remove($"run-{region}");
        }

        data.Remove(RegionKey);
        data.Remove(LeftFromKey);
        state.Region = WonRegion.Hoenn;
        state.CrossingQueued = false;
        SetRunNumberInSave(state.Region, 1);
    }

    /// <summary>
    /// Finds which region's run a loaded save is in. A save made after walking or flying into another region, before the
    /// player answered, still names the region they came from, so they're asked again.
    /// </summary>
    private void FindRegion(GuestContext context, GameState state)
    {
        var loaded = Loaded;
        state.CrossingQueued = false;
        state.Region = state.Record.FirstRegion ?? WonRegion.Hoenn;
        if (!HasRunPerRegion(state))
        {
            return;
        }

        if (loaded.Game.SaveData.Get(RegionKey) is { } saved
            && Encoding.UTF8.GetString(saved) is var name && loaded.Regions.ContainsKey(name))
        {
            state.Region = name;
        }

        if (RegionOf(context, loaded.Game.Location.Map) is { } here && here.Name != state.Region)
        {
            QueueCrossing(state);
        }
    }

    /// <summary>
    /// Whether this save's team has lost the run in the player's region. A save from before the run started over holds the
    /// lost team too, and has the earlier run's number.
    /// </summary>
    private bool IsLostInThisSave(GameState state)
    {
        if (state.Run is not { } run)
        {
            return false;
        }

        int inSave = RunNumberInSave(state.Region);
        if (NuzlockeRules.IsFromAnEarlierRun(run, inSave))
        {
            run.State = RunState.Lost;
            run.Number = inSave;
            SaveRecord(state);
        }

        return run.State == RunState.Lost;
    }

    // What was set aside comes back once the player has won both that region and the one they're in
    private IEnumerable<RegionFacts> RegionsToJoin(GuestContext context, GameState state) =>
        state.Record.HasWon(state.Region)
            ? Loaded.Regions.Values.Where(r => state.Record.HasWon(r.Name) && HasSet(context, r))
            : [];

    // Nothing shows, and the player keeps walking, until the last of it fits
    private void JoinWhatFitsNow(GuestContext context)
    {
        var state = SyncedState();
        if (RegionsToJoin(context, state).Any() && JoinBelongings(context, state))
        {
            Loaded.Game.Scripts.RunAtFieldBoundary(EverythingBackScript);
        }
    }

    /// <summary>Puts everything set aside in the PC and the bag. What doesn't fit waits, and is tried again at the next map or load.</summary>
    private bool JoinBelongings(GuestContext context, GameState state)
    {
        bool all = true;
        foreach (var region in RegionsToJoin(context, state).ToArray())
        {
            var result = Loaded.Game.Belongings.Join(context, region.Region);
            if (result != state.LastJoin)
            {
                state.LastJoin = result;
                Loaded.Mod.Log.Info($"What {PlayerName()} left in {region.Name} goes to their PC: {result}.");
            }

            all &= result == BelongingsResult.Done;
        }

        return all;
    }
}
