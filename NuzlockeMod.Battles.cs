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
        state.InCoveredWildBattle = false;
        state.PendingWildSpeciesOrLine = 0;

        if (!IsChallengeActive(state) || !RulesStarted(e.Guest, state))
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

        state.InCoveredBattle = true;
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

        state.InCoveredWildBattle = true;
        string areaKey = AreaKey(state, battle);
        int speciesOrLine = SpeciesOrLine(e.Guest, state, enemy.Species);
        state.PendingWildSpeciesOrLine = speciesOrLine;
        bool isScripted = battle.WildSource == WildBattleSource.Scripted;

        var partyLines = new HashSet<int>();
        if (state.Record.Rules.DupesClause != DupesRule.Off)
        {
            for (int i = 0; i < loaded.Game.Party.Count; i++)
            {
                var mon = loaded.Game.Party.Read(i);
                if (mon.HasSpecies && !mon.IsEgg)
                {
                    partyLines.Add(SpeciesOrLine(e.Guest, state, mon.Species));
                }
            }
        }

        var decision = NuzlockeRules.AreaDecision(state.Record, areaKey, speciesOrLine, enemy.IsShiny, isScripted, partyLines);
        if (decision == AreaOutcome.UsesArea)
        {
            state.Record.AreasUsed[areaKey] = speciesOrLine;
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
        if (!state.InCoveredBattle || !IsChallengeActive(state))
        {
            return;
        }

        var mon = loaded.Game.Party.Read(e.Slot);
        string area = CurrentAreaName(e.Battle);
        if (!state.Record.IsDead(e.Personality, e.OriginalTrainerId))
        {
            state.Record.Dead.Add(new DeadPokemon(e.Personality, e.OriginalTrainerId, e.Species, mon.Nickname, area));
            SaveRecord(state);
            loaded.Mod.Log.Info($"{PlayerName()}'s {mon.Nickname} ({SpeciesDisplayName(e.Species)}) died on {area}.");
        }

        if (state.Record.State == RunState.Active && IsPartyWiped())
        {
            state.Record.State = RunState.Lost;
            SaveRecord(state);
            loaded.Mod.Log.Info($"{PlayerName()}'s Nuzlocke challenge ended on {area}.");
            CloseCharacter($"Whole party fainted on {area}");
            loaded.Game.GameOver.Request(e.Guest, BuildGameOverSpec());
        }
    }

    private void OnBattleEnded(GameEventContext e)
    {
        var loaded = Loaded;
        var state = Current;
        if (!state.InCoveredBattle)
        {
            return;
        }

        state.InCoveredBattle = false;
        state.InCoveredWildBattle = false;
        int wildSpeciesOrLine = state.PendingWildSpeciesOrLine;
        state.PendingWildSpeciesOrLine = 0;
        _characters?.StopKeepingLoaded();

        if (!IsChallengeActive(state))
        {
            return;
        }

        if (wildSpeciesOrLine != 0
            && Guest.Memory.Read8(loaded.BattleOutcomeAddr) == loaded.BattleOutcomeCaught
            && state.Record.CaughtLines.Add(wildSpeciesOrLine))
        {
            SaveRecord(state);
        }

        if (RemoveDeadFromParty(e.Guest, state))
        {
            loaded.Game.Scripts.RunAtFieldBoundary("nuzlocke-post-battle");
        }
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
        if (!IsChallengeActive(state))
        {
            return;
        }

        if (e.Id == loaded.AdventureStartedFlag)
        {
            ApplyRules(e.Guest, state);
            return;
        }

        if (Array.IndexOf(loaded.BadgeFlagIds, e.Id) >= 0)
        {
            ApplyLevelCap(e.Guest, state);
            return;
        }

        if (e.Id == loaded.ChampionFlag && state.Record.State == RunState.Active)
        {
            state.Record.State = RunState.Won;
            state.Record.WonRegions++;
            state.Record.ChampionLinesPending = true;
            SaveRecord(state);
            loaded.Mod.Log.Info($"{PlayerName()} became Champion in the Nuzlocke challenge, with {state.Record.Dead.Count} Pokémon lost.");

            _characters?.RefuseTrades(null);
            if (state.Record.Rules.AfterChampion == AfterChampionRule.RulesEnd)
            {
                ResetRulesToNormal(e.Guest);
            }

            QueueChampionLines(state);
            loaded.Game.Scripts.RunAtFieldBoundary("nuzlocke-champion");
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
        if (!state.InCoveredBattle || !IsChallengeActive(state))
        {
            return;
        }

        if (state.InCoveredWildBattle && state.Record.Rules.ItemsInBattle == BattleItemsRule.Never)
        {
            if (loaded.Game.Functions.Call(context, "GetItemPocket", item).Value != loaded.PocketPokeBalls)
            {
                context.Registers.R0 = 1;
                return;
            }
        }

        if (monPtr != 0)
        {
            uint personality = Guest.Memory.Read32(monPtr + (uint)loaded.MonPersonalityOffset);
            uint otId = Guest.Memory.Read32(monPtr + (uint)loaded.MonOtIdOffset);
            if (state.Record.IsDead(personality, otId))
            {
                context.Registers.R0 = 1;
            }
        }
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

            bool wentToPc = false;
            if (mon.HeldItem != 0)
            {
                uint addedBag = game.Functions.Call(context, "AddBagItem", (uint)mon.HeldItem, 1u).Value;
                if (addedBag == 0)
                {
                    game.Functions.Call(context, "AddPCItem", (uint)mon.HeldItem, 1u);
                    wentToPc = true;
                }
            }

            state.PendingLostNotices.Enqueue(new LostMonNotice(mon.Nickname, mon.HeldItem, wentToPc));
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

    private int SpeciesOrLine(GuestContext context, GameState state, int species) =>
        state.Record.Rules.DupesClause == DupesRule.EvolutionLine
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

    private string AreaKey(GameState state, BattleInfo battle) =>
        state.Record.Rules.Area == AreaRule.EachMap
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
