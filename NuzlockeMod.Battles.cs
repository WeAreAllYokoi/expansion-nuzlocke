using EmeraldExpansion.Sdk;
using EmeraldExpansion.Sdk.World;

namespace EmeraldExpansion.Mods.Nuzlocke;

public sealed partial class NuzlockeMod
{
    private void OnBattleStarted(GameEventContext e)
    {
        var loaded = Loaded;
        var state = Current;
        EnsureRecordLoaded(state);
        state.InCoveredBattle = false;
        state.InWildBattleWithRules = false;
        state.PendingWildSpeciesOrLine = 0;

        if (state.ActiveRun is not { } run || !RulesStarted(e.Guest, state))
        {
            return;
        }

        var battle = loaded.Game.Events.CurrentBattle(e.Guest);
        if (battle is null)
        {
            return;
        }

        var kind = MapBattleKind(battle.Kind);
        if (!NuzlockeRules.IsCovered(battle.TypeFlags, kind, loaded.UncoveredBattleMask))
        {
            return;
        }

        // The option for items holds in a spared battle too
        state.InWildBattleWithRules = battle.Kind == BattleKind.Wild;
        if (IsBattleSpared(e.Guest))
        {
            return;
        }

        state.InCoveredBattle = true;
        state.IsPartyPicked = (battle.TypeFlags & loaded.PartnerBattle) != 0 || IsPartyPickedByGame(e.Guest);
        state.HealthyAtStart = [.. PartyMons().Where(m => m.Hp > 0).Select(m => (m.Personality, m.OtId))];
        _characters?.KeepLoaded(TimeSpan.FromMinutes(30));
        ApplyRules(e.Guest, state);

        if (battle.Kind != BattleKind.Wild || loaded.Game.EnemyParty.Count == 0)
        {
            return;
        }

        var enemy = loaded.Game.EnemyParty.Read(0);
        if (!enemy.HasSpecies)
        {
            return;
        }

        string areaKey = AreaKey(run, battle);
        int speciesOrLine = SpeciesOrLine(e.Guest, run, enemy.Species);
        state.PendingWildSpeciesOrLine = speciesOrLine;
        bool isScripted = battle.WildSource == WildBattleSource.Scripted;

        var partyLines = new HashSet<int>();
        if (run.Rules.DupesClause != DupesRule.Off)
        {
            for (int i = 0; i < loaded.Game.Party.Count; i++)
            {
                var mon = loaded.Game.Party.Read(i);
                if (mon.HasSpecies && !mon.IsEgg)
                {
                    partyLines.Add(SpeciesOrLine(e.Guest, run, mon.Species));
                }
            }
        }

        var decision = NuzlockeRules.AreaDecision(run, areaKey, speciesOrLine, enemy.IsShiny, isScripted, partyLines);
        if (decision == AreaOutcome.UsesArea)
        {
            run.AreasUsed[areaKey] = speciesOrLine;
            SaveRecord(state);
        }
        else if (decision is AreaOutcome.RefuseCatch or AreaOutcome.RefuseCatchKeepArea)
        {
            loaded.Game.Catching.RefuseCatching(e.Guest, loaded.Texts.DuringRun.RefuseCatch);
        }
    }

    private void OnPokemonFainted(PokemonFaintedContext e)
    {
        var loaded = Loaded;
        var state = Current;
        if (!state.InCoveredBattle || state.ActiveRun is not { } run)
        {
            return;
        }

        var mon = loaded.Game.Party.Read(e.Slot);
        string area = CurrentAreaName(e.Battle);
        RecordDeath(state, run, mon, area);
        if (run.State == RunState.Active && NuzlockeRules.EndsRun(IsPartyWiped(), state.IsPartyPicked, isBattleLost: false))
        {
            // One move can take two at once: the first to be reported ends the run, so the other is recorded here
            foreach (var other in PartyMons().Where(m => m.Hp == 0 && state.HealthyAtStart.Contains((m.Personality, m.OtId))).ToArray())
            {
                RecordDeath(state, run, other, area);
            }

            EndRun(e.Guest, state, run, area);
        }
    }

    // The game runs this as a battle is lost or drawn, before it says so: a reset during that text doesn't save the run
    private void OnBattleLost(GuestContext context)
    {
        var state = Current;
        if (state is { InCoveredBattle: true, IsPartyPicked: true, Run: { State: RunState.Active, Dead: [.., var last] } run }
            && NuzlockeRules.EndsRun(IsPartyWiped(), isPartyPicked: true, isBattleLost: true))
        {
            EndRun(context, state, run, last.Area);
        }
    }

    private void EndRun(GuestContext context, GameState state, RegionRun run, string area)
    {
        var loaded = Loaded;
        run.State = RunState.Lost;
        SaveRecord(state);
        loaded.Mod.Log.Info($"{PlayerName()}'s Nuzlocke challenge in {state.Region} ended on {area}.");
        if (state.Record.IsLaterRun(state.Region))
        {
            loaded.Game.GameOver.Request(context, BuildLaterGameOverSpec(context, state, loaded.Crossings.WhenLost));
            return;
        }

        CloseCharacter($"Whole party fainted on {area}");
        loaded.Game.GameOver.Request(context, BuildGameOverSpec());
    }

    private void RecordDeath(GameState state, RegionRun run, PartyMon mon, string area)
    {
        if (!state.Record.IsDead(mon.Personality, mon.OtId))
        {
            run.Dead.Add(new DeadPokemon(mon.Personality, mon.OtId, mon.Species, mon.Nickname, area));
            SaveRecord(state);
            Loaded.Mod.Log.Info($"{PlayerName()}'s {mon.Nickname} ({SpeciesDisplayName(mon.Species)}) died on {area}.");
        }
    }

    private IEnumerable<PartyMon> PartyMons()
    {
        var party = Loaded.Game.Party;
        return Enumerable.Range(0, party.Count).Select(party.Read).Where(m => m.HasSpecies && !m.IsEgg);
    }

    private void OnBattleEnded(GameEventContext e)
    {
        var loaded = Loaded;
        var state = Current;
        state.InWildBattleWithRules = false;
        if (!state.InCoveredBattle)
        {
            return;
        }

        state.InCoveredBattle = false;
        int wildSpeciesOrLine = state.PendingWildSpeciesOrLine;
        state.PendingWildSpeciesOrLine = 0;
        _characters?.StopKeepingLoaded();

        // The blackout shows the screen asked for as the run ended, but a lost battle can be without one: a trainer battle with
        // B_FLAG_NO_WHITEOUT, which another mod or a hack can turn on, and a script's battle beside a partner unless the script asks for one
        if (state.Run is { State: RunState.Lost })
        {
            QueueGameOver(state);
            return;
        }

        if (state.ActiveRun is not { } run)
        {
            return;
        }

        if (wildSpeciesOrLine != 0
            && Guest.Memory.Read8(loaded.BattleOutcomeAddr) == loaded.BattleOutcomeCaught
            && run.CaughtLines.Add(wildSpeciesOrLine))
        {
            SaveRecord(state);
        }

        // The game gives back the rest of the party by slot after these battles, so a slot can't be emptied before that
        if (state.IsPartyPicked)
        {
            loaded.Game.RunAtFieldBoundary(context => GoOnWithRun(context, Current));
            return;
        }

        if (TakeDeadOut(e.Guest, state))
        {
            loaded.Game.Scripts.RunAtFieldBoundary("nuzlocke-post-battle");
        }
    }

    // In a Sky Battle, or when the player brings some and picks some. Builds before 48 don't have the second option
    private bool IsPartyPickedByGame(GuestContext context)
    {
        return IsOn("B_FLAG_SKY_BATTLE") || IsOn("B_FLAG_BXPY");

        bool IsOn(string option) => Loaded.Game.Layout.Descriptor.TryGetNamedValue($"ADMG_BINDING_{option}", out _)
            && Loaded.Game.Config.Current(context, option) is not 0 and var flag && Loaded.Game.Flags.Get(context, flag);
    }

    private void OnFlagChanged(FlagChangedContext e)
    {
        if (e.OldValue || !e.NewValue)
        {
            return;
        }

        var loaded = Loaded;
        var state = Current;
        EnsureRecordLoaded(state);
        if (state.ActiveRun is null)
        {
            return;
        }

        if (e.Id == loaded.Regions[state.Region].PokeBallsFlag)
        {
            ApplyRules(e.Guest, state);
            return;
        }

        if (loaded.Regions[state.Region].BadgeFlags.Contains(e.Id))
        {
            ApplyRules(e.Guest, state);
            return;
        }

        if (state.Run is { State: RunState.Active } run && loaded.Regions.Values.FirstOrDefault(r => r.ChampionFlag == e.Id) is { } won)
        {
            WinRegion(e.Guest, state, run, won.Name);
        }
    }

    private void OnCannotUseItemsInBattle(GuestContext context, Action next)
    {
        uint item = context.Argument(0);
        uint monPtr = context.Argument(1);
        next();
        if (context.Registers.R0 != 0)
        {
            return;
        }

        var loaded = Loaded;
        var state = Current;
        if (state.ActiveRun is not { } run)
        {
            return;
        }

        if (state.InWildBattleWithRules && run.Rules.ItemsInBattle == BattleItemsRule.Never)
        {
            if (loaded.Game.Functions.Call(context, "GetItemPocket", item).Value != loaded.PocketPokeBalls)
            {
                context.Registers.R0 = 1;
                return;
            }
        }

        if (state.InCoveredBattle && monPtr != 0)
        {
            uint personality = Guest.Memory.Read32(monPtr + (uint)loaded.MonPersonalityOffset);
            uint otId = Guest.Memory.Read32(monPtr + (uint)loaded.MonOtIdOffset);
            if (state.Record.IsDead(personality, otId))
            {
                context.Registers.R0 = 1;
            }
        }
    }

    /// <summary>
    /// Takes Pokémon that died out of the party. After a win whose rules go on, losing them all ends no run, and the game stops
    /// at the nurse's machine when the party is empty. So one from the PC or a Day Care joins, or the last to faint stays.
    /// </summary>
    private bool TakeDeadOut(GuestContext context, GameState state)
    {
        var party = PartyMons().ToArray();
        bool leavesNobody = state.Run is { State: RunState.Won } && party.Length > 0
            && party.All(m => state.Record.IsDead(m.Personality, m.OtId));
        DeadPokemon? spared = null;
        if (leavesNobody && FirstInPc(state) is null && FirstInDayCare(state) is null)
        {
            spared = state.Record.SpareLastToFaint(state.Region, [.. party.Select(m => (m.Personality, m.OtId))]);
            SaveRecord(state);
        }

        bool removedAny = RemoveDeadFromParty(context, state);
        if (!leavesNobody)
        {
            return removedAny;
        }

        PartyNotice? notice;
        if (spared is null)
        {
            notice = TakeOneAlong(context);
        }
        else
        {
            HealFirst(context);
            notice = new PartyNotice(spared.Nickname, PartyNoticeKind.Stays);
        }

        if (notice is not null)
        {
            state.PendingNotices.Enqueue(notice);
        }

        return true;
    }

    private bool RemoveDeadFromParty(GuestContext context, GameState state)
    {
        var game = Loaded.Game;
        bool removedAny = false;
        for (int i = game.Party.Count - 1; i >= 0; i--)
        {
            var mon = game.Party.Read(i);
            if (!mon.HasSpecies || !state.Record.IsDead(mon.Personality, mon.OtId))
            {
                continue;
            }

            // The letter goes with the Pokémon, and its MAIL to the BAG as any held item does
            if (game.Functions.Call(context, "MonHasMail", game.Party.AddressOf(i)).Value != 0)
            {
                game.Functions.Call(context, "TakeMailFromMon", game.Party.AddressOf(i));
            }

            var kind = PartyNoticeKind.Gone;
            if (mon.HeldItem != 0)
            {
                kind = PartyNoticeKind.GoneItemToBag;
                uint addedBag = game.Functions.Call(context, "AddBagItem", (uint)mon.HeldItem, 1u).Value;
                if (addedBag == 0)
                {
                    game.Functions.Call(context, "AddPCItem", (uint)mon.HeldItem, 1u);
                    kind = PartyNoticeKind.GoneItemToPc;
                }
            }

            state.PendingNotices.Enqueue(new PartyNotice(mon.Nickname, kind, mon.HeldItem));
            game.Functions.Call(context, "ZeroMonData", game.Party.AddressOf(i));
            removedAny = true;
        }

        if (removedAny)
        {
            game.Functions.Call(context, "CompactPartySlots");
            game.Functions.Call(context, "CalculatePlayerPartyCount");
        }

        return removedAny;
    }

    private bool IsPartyWiped() => NuzlockeRules.IsWiped(ReadPartyStates());

    private bool HasNonEggPartyMon() => NuzlockeRules.HasNonEggPokemon(ReadPartyStates());

    private (bool HasSpecies, bool IsEgg, int Hp)[] ReadPartyStates()
    {
        var partyReader = Loaded.Game.Party;
        var party = new (bool HasSpecies, bool IsEgg, int Hp)[partyReader.Count];
        for (int i = 0; i < party.Length; i++)
        {
            var mon = partyReader.Read(i);
            party[i] = (mon.HasSpecies, mon.IsEgg, mon.Hp);
        }

        return party;
    }

    private int SpeciesOrLine(GuestContext context, RegionRun run, int species) =>
        run.Rules.DupesClause == DupesRule.EvolutionLine
            ? BaseSpecies(context, species)
            : species;

    private int BaseSpecies(GuestContext context, int species)
    {
        var game = Loaded.Game;
        int current = species;
        for (int i = 0; i < 8; i++)
        {
            int pre = (int)game.Functions.Call(context, "GetSpeciesPreEvolution", (uint)current).Value;
            if (pre <= 0 || pre == current)
            {
                break;
            }

            current = pre;
        }

        return current;
    }

    private string AreaKey(RegionRun run, BattleInfo battle) =>
        run.Rules.Area == AreaRule.EachMap
            ? $"map:{Loaded.Game.Location.Map.Value}"
            : $"sec:{battle.RegionMapSectionId}";

    private string CurrentAreaName(BattleInfo? battle)
    {
        var game = Loaded.Game;
        if (game.Maps.TryGet(game.Location.Map, out var map) && map.RegionMapSectionName is { } name)
        {
            return name;
        }

        return battle is null ? "UNKNOWN" : $"MAPSEC_{battle.RegionMapSectionId}";
    }

    private string SpeciesDisplayName(int species)
    {
        string? raw = Loaded.Game.Ids.Species.NameOf(species);
        if (raw is null)
        {
            return species.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        const string prefix = "SPECIES_";
        return raw.StartsWith(prefix, StringComparison.Ordinal) ? raw[prefix.Length..] : raw;
    }

    private static NuzlockeBattleKind MapBattleKind(BattleKind kind) => kind switch
    {
        BattleKind.Wild => NuzlockeBattleKind.Wild,
        BattleKind.Trainer => NuzlockeBattleKind.Trainer,
        BattleKind.Link => NuzlockeBattleKind.Link,
        _ => NuzlockeBattleKind.Other,
    };
}
