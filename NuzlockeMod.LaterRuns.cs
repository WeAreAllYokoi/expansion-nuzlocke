using ADMG101.ModApi.Descriptors;
using EmeraldExpansion.Sdk;
using EmeraldExpansion.Sdk.Data;
using EmeraldExpansion.Sdk.Travel;

namespace EmeraldExpansion.Mods.Nuzlocke;

/// <summary>
/// What follows losing a later run: starting the region over, flying back, or closing a character who can do neither.
/// </summary>
public sealed partial class NuzlockeMod
{
    private const int MaxPartySize = 6;
    private const string TakeFromRoute117 = "TakePokemonFromDaycare";

    private void ShowLaterGameOver(GuestContext context, LaterLossRule rule)
    {
        var state = SyncedState();

        // A trip home may have landed since the load asked for this
        if (state.Record.IsLaterRun(state.Region) && IsLostInThisSave(state))
        {
            Loaded.Game.GameOver.ShowNow(context, BuildLaterGameOverSpec(context, state, rule));
        }
    }

    private GameOverSpec BuildLaterGameOverSpec(GuestContext context, GameState state, LaterLossRule rule)
    {
        var loaded = Loaded;
        var texts = loaded.Texts.LaterRun;
        string title = loaded.Texts.GameOver.Title;
        var home = HomeOf(context, state);
        bool leftThingsThere = HasSet(context, home);
        var ways = NuzlockeRules.WaysOn(rule, loaded.Regions[state.Region].CanStartOver, leftThingsThere || HasSurvivor(context, state));

        void StartOver(GuestContext c)
        {
            state.GameOverQueued = false;
            StartOverHere(c, home);
        }

        void Back(GuestContext c)
        {
            state.GameOverQueued = false;
            FlyBack(c, home);
        }

        if (rule != LaterLossRule.Ask && ways is LaterLossWays.StartOver or LaterLossWays.FlyBack)
        {
            return new GameOverSpec(texts.GameOverPages, title, ways == LaterLossWays.StartOver ? StartOver : Back);
        }

        var answers = new List<GameOverAnswer>();
        if (ways.HasFlag(LaterLossWays.StartOver))
        {
            answers.Add(new GameOverAnswer(texts.StartOver, StartOver) { Reply = texts.StartOverReply });
        }

        if (ways.HasFlag(LaterLossWays.FlyBack))
        {
            // The reply is about what they left there, so a player who brought everything along doesn't see it
            answers.Add(new GameOverAnswer(texts.FlyBack, Back) { Reply = leftThingsThere ? texts.FlyBackReply : null });
        }

        if (answers.Count == 0)
        {
            loaded.Mod.Log.Info($"{PlayerName()} can't start {state.Region} over and has no Pokémon left anywhere; closing character.");
            CloseCharacter($"Lost their run in {state.Region} with no Pokémon left anywhere");
            return BuildGameOverSpec();
        }

        return new GameOverSpec(texts.GameOverPages, title, new GameOverQuestion(texts.Question, answers));
    }

    private void FlyBack(GuestContext context, RegionFacts home)
    {
        var state = SyncedState();
        if (TripHome(context, state, home) is { } trip)
        {
            Loaded.Game.FastTravel.Fly(context, trip, refused =>
            {
                Loaded.Mod.Log.Warn($"{PlayerName()} couldn't fly back: {refused.Reason}.");
                ShowLaterGameOver(refused.Guest, LaterLossRule.Ask);
            });
            return;
        }

        // Without a Captain who flies there, they wake up at home
        _ = Arrive(context, state, home, FreshStartWays.None);
        var spot = HomeSpotIn(home);
        Loaded.Game.GameOver.ReturnToField(context, Loaded.Game.Ids.Maps[spot.Map], spot.X, spot.Y);
    }

    // The region a lost run goes back to: where the player's things are kept, or else one they won or started in
    private RegionFacts HomeOf(GuestContext context, GameState state)
    {
        var others = Loaded.Regions.Values.Where(r => r.Name != state.Region).ToArray();
        return others.FirstOrDefault(r => HasSet(context, r))
            ?? others.FirstOrDefault(r => state.Record.HasWon(r.Name))
            ?? others.First(r => state.Record.RunIn(r.Name) is not null);
    }

    // A player who kept everything can only go on elsewhere with a Pokémon that fainted outside a run, or one from the PC or a
    // Day Care
    private bool HasSurvivor(GuestContext context, GameState state) =>
        PartyMons().Any(mon => !state.Record.IsDead(mon.Personality, mon.OtId))
        || IsAnyoneLeftOut(context)
        || FirstInPc(state) is not null
        || FirstInDayCare(state) is not null;

    // In a battle beside a partner the party holds only the Pokémon picked for it, and the game keeps the whole party as it was
    // before. The order they were picked in names them by their slot there, from 1. It is all 0 when a script starts the battle with
    // the party as it is, but beside a follower, in a battle that isn't limited to half teams, it can still be that of an earlier
    // Frontier challenge.
    private bool IsAnyoneLeftOut(GuestContext context)
    {
        var game = Loaded.Game;
        if (IsPartyPickedByGame(context))
        {
            // These don't use that order, so the ones left out are those in the party before the battle that aren't in it now
            var inBattle = PartyMons().Select(mon => (mon.Personality, mon.OtId)).ToHashSet();
            return Enumerable.Range(0, MaxPartySize).Select(SavedMon).Any(mon => IsAlive(mon)
                && !inBattle.Contains((Guest.Memory.Read32(mon + (uint)Loaded.MonPersonalityOffset), Guest.Memory.Read32(mon + (uint)Loaded.MonOtIdOffset))));
        }

        uint order = game.Symbols.Address("gSelectedOrderFromParty");
        var picked = Enumerable.Range(0, MaxPartySize).Select(i => (int)Guest.Memory.Read8(order + (uint)i)).Where(slot => slot != 0).ToHashSet();
        return Current.IsPartyPicked && picked.Count > 0 && Enumerable.Range(1, MaxPartySize).Any(slot => !picked.Contains(slot) && IsAlive(SavedMon(slot - 1)));

        uint SavedMon(int slot) => game.Functions.Call(context, "GetSavedPlayerPartyMon", (uint)slot).Value;
        bool IsAlive(uint mon) => (game.Functions.Call(context, "IsMonValidAndAliveForBattle", mon).Value & 0xFF) != 0;
    }

    private (int Box, int Position)? FirstInPc(GameState state)
    {
        var storage = Loaded.Game.Storage;
        for (int box = 0; box < storage.Boxes; box++)
        {
            for (int position = 0; position < storage.PositionsPerBox; position++)
            {
                // A reset can bring back a Pokémon that died after the save
                if (storage.Read(box, position) is { IsEgg: false, IsBadEgg: false, ChecksumValid: true } mon && !state.Record.IsDead(mon.Personality, mon.OtId))
                {
                    return (box, position);
                }
            }
        }

        return null;
    }

    // The Day Care on Route 117 keeps two Pokémon and the one on Route 5 keeps one; neither takes eggs
    private (string Take, ushort Slot)? FirstInDayCare(GameState state)
    {
        var game = Loaded.Game;
        var hoenn = new SaveBlock1View(game.SaveBlocks.SaveBlock1).Daycare;
        var kanto = new ADMG_KantoServicesView(game.Symbols.Address("gADMG_KantoServices")).Route5DayCareMon;
        bool IsAlive(DaycareMonView kept) => kept.Mon.HasSpecies != 0 && kept.Mon.IsBadEgg == 0
            && !state.Record.IsDead(kept.Mon.Personality, kept.Mon.OtId);

        for (ushort slot = 0; slot < 2; slot++)
        {
            if (IsAlive(hoenn.Mons(slot)))
            {
                return (TakeFromRoute117, slot);
            }
        }

        return IsAlive(kanto) ? ("TakePokemonFromRoute5Daycare", (ushort)0) : null;
    }

    /// <summary>Adds the first Pokémon in the PC, or else in a Day Care, to a party with none but eggs. Null when nobody joined.</summary>
    private PartyNotice? TakeOneAlong(GuestContext context)
    {
        if (HasNonEggPartyMon())
        {
            return null;
        }

        var game = Loaded.Game;
        var state = SyncedState();
        if (game.Party.Count < MaxPartySize && FirstInPc(state) is { } first)
        {
            // Storage.Withdraw only works while the player can walk, and this also runs as a battle ends
            uint result = game.Functions.Call(context, "ADMG_StorageWithdraw", (uint)first.Box, (uint)first.Position).Value;
            if (result != (uint)StorageResult.Done)
            {
                throw new InvalidOperationException($"The game refused to take a Pokémon out of box {first.Box + 1}: {(StorageResult)result}.");
            }

            Loaded.Mod.Log.Info($"{PlayerName()}'s party was empty, so a Pokémon from box {first.Box + 1} joins it.");
            return Joined(PartyNoticeKind.LeavesPc);
        }

        if (game.Party.Count < MaxPartySize && FirstInDayCare(state) is { } kept)
        {
            // The Day Care on Route 117 is stuck if a parent leaves while an egg waits, so the egg comes too if both fit
            if (kept.Take == TakeFromRoute117 && game.Flags.Get(context, (uint)game.Ids.Flags["FLAG_PENDING_DAYCARE_EGG"]))
            {
                game.Functions.Call(context, game.Party.Count < MaxPartySize - 1 ? "GiveEggFromDaycare" : "RejectEggFromDayCare");
            }

            // The game puts it in the party's last slot and closes the gaps. A trainer's script can still be using the variable
            uint argument = game.Symbols.Address("gSpecialVar_0x8004");
            ushort before = Guest.Memory.Read16(argument);
            Guest.Memory.Poke<ushort>(argument) = kept.Slot;
            game.Functions.Call(context, kept.Take);
            Guest.Memory.Poke<ushort>(argument) = before;
            Loaded.Mod.Log.Info($"{PlayerName()}'s party was empty, so a Pokémon from a Day Care joins it.");
            return Joined(PartyNoticeKind.LeavesDayCare);
        }

        return null;

        PartyNotice? Joined(PartyNoticeKind kind)
        {
            int slot = HealFirst(context);
            return slot < 0 ? null : new PartyNotice(game.Party.Read(slot).Nickname, kind);
        }
    }

    // The first Pokémon that isn't an egg may have fainted, and there may be no nurse on the way. Returns its slot, or -1 when
    // there are only eggs
    private int HealFirst(GuestContext context)
    {
        var game = Loaded.Game;
        int slot = Enumerable.Range(0, game.Party.Count).FirstOrDefault(i => game.Party.Read(i) is { HasSpecies: true, IsEgg: false }, -1);
        if (slot >= 0)
        {
            game.Functions.Call(context, "HealPokemon", game.Party.AddressOf(slot));
        }

        return slot;
    }

    private TravelTrip? TripHome(GuestContext context, GameState state, RegionFacts home)
    {
        var trips = Loaded.Game.FastTravel.Trips.Where(t => LandingRegion(context, t)?.Name == home.Name).ToArray();
        return trips.FirstOrDefault(t => t.LeavesFrom is { } map && RegionOf(context, map)?.Name == state.Region) ?? trips.FirstOrDefault();
    }

    private void StartOverHere(GuestContext context, RegionFacts goesBackTo)
    {
        var loaded = Loaded;
        var state = SyncedState();
        var here = loaded.Regions[state.Region];
        bool kept = state.Run?.KeptBelongings ?? false;
        if (HasSet(context, goesBackTo))
        {
            Require(loaded.Game.Belongings.Clear(context, goesBackTo.Region), "clearing the lost run's Pokémon and items");
        }
        else
        {
            // They brought everything from the region before, so only the Pokémon that died are lost
            LeaveLostTeam(context, state);
        }

        if (loaded.Game.Regions.Restart(context, here.Region) != RegionInitResult.Initialized)
        {
            throw new InvalidOperationException($"The game refused to start {here.Name} over.");
        }

        var run = StartRunHere(state, kept);
        GoOnWithRun(context, state);
        loaded.Mod.Log.Info($"{PlayerName()} starts over in {here.Name}, run {run.Number} there.");
        var spot = here.Beginning;
        loaded.Game.GameOver.ReturnToField(context, loaded.Game.Ids.Maps[spot.Map], spot.X, spot.Y);
    }

    // Any Pokémon left had fainted without dying, outside a run, and goes on healed
    private void LeaveLostTeam(GuestContext context, GameState state)
    {
        RemoveDeadFromParty(context, state);
        state.PendingNotices.Clear();
        var game = Loaded.Game;
        for (int i = 0; i < game.Party.Count; i++)
        {
            game.Functions.Call(context, "HealPokemon", game.Party.AddressOf(i));
        }
    }
}
