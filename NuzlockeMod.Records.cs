using ADMG101.ModApi.Descriptors;
using EmeraldExpansion.Sdk;

namespace EmeraldExpansion.Mods.Nuzlocke;

public sealed partial class NuzlockeMod
{
    private void OnNewGame(GameEventContext e)
    {
        var loaded = Loaded;
        var state = Current;
        state.InCoveredBattle = false;
        state.InWildBattleWithRules = false;
        state.PendingWildSpeciesOrLine = 0;
        state.PendingNotices.Clear();
        state.PostBattleScriptQueued = false;
        state.ChampionScriptQueued = false;
        state.ChampionScriptRunning = false;
        state.PendingChampionSteps.Clear();
        loaded.Game.SaveData.Remove(BallsGivenKey);
        ResetCrossings(e.Guest, state);

        if (state.PendingNewGameChoice)
        {
            state.PendingNewGameChoice = false;
            state.Record = RunRecord.Start(state.Region, loaded.DefaultOptions);
            state.RecordLoaded = true;
            state.PendingNewGameSave = true;
            ApplyRules(e.Guest, state);
            loaded.Mod.Log.Info($"Started the Nuzlocke challenge as {PlayerName()}.");
        }
        else
        {
            state.Record = new RunRecord();
            state.RecordLoaded = true;
            state.PendingNewGameSave = true;
            ResetRulesToNormal(e.Guest);
        }
    }

    private void OnSaving(GameEventContext e)
    {
        var state = Current;
        if (!state.PendingNewGameSave)
        {
            return;
        }

        state.PendingNewGameSave = false;
        SaveRecord(state);
    }

    private void OnSaveLoaded(GameEventContext e)
    {
        var state = Current;
        state.PendingNotices.Clear();
        state.PostBattleScriptQueued = false;
        state.ChampionScriptQueued = false;
        state.ChampionScriptRunning = false;
        SyncLoadedSave(e.Guest);
    }

    private void OnContinueGame(GameEventContext e)
    {
        Current.PendingNewGameChoice = false;
        SyncLoadedSave(e.Guest);
    }

    private void SyncLoadedSave(GuestContext context)
    {
        var loaded = Loaded;
        var state = Current;
        state.InCoveredBattle = false;
        state.InWildBattleWithRules = false;
        state.PendingWildSpeciesOrLine = 0;
        state.PendingNewGameSave = false;
        state.Record = LoadRecord();
        state.RecordLoaded = true;

        if (loaded.Game.SaveBlocks.SaveBlock1 == 0)
        {
            return;
        }

        FindRegion(context, state);
        if (EndRunIfLost(context, state))
        {
            return;
        }

        if (state.Record.RegionsWon.Count > 0)
        {
            AwardBadge(state);
            QueueChampionSteps(context, state);
        }

        GoOnWithRun(context, state);
    }

    /// <summary>
    /// Shows the game over screen if the run in the player's region is already lost, which a save from before the loss doesn't
    /// know. False when the run goes on.
    /// </summary>
    private bool EndRunIfLost(GuestContext context, GameState state)
    {
        var loaded = Loaded;
        bool isLater = state.Record.IsLaterRun(state.Region);
        if (isLater ? !IsLostInThisSave(state) : state.Run?.State != RunState.Lost)
        {
            return false;
        }

        state.PendingNotices.Clear();
        state.PostBattleScriptQueued = false;
        if (isLater)
        {
            QueueGameOver(state);
            return true;
        }

        loaded.Mod.Log.Info($"{PlayerName()}'s Nuzlocke run was already lost; closing character.");
        CloseCharacter("Run was already lost");
        QueueGameOver(state);
        return true;
    }

    /// <summary>
    /// Takes Pokémon that died out of the party and applies the run's rules, or the game's own without a run. The run ends if
    /// nobody healthy is left after that.
    /// </summary>
    private void GoOnWithRun(GuestContext context, GameState state)
    {
        var loaded = Loaded;
        if (state.ActiveRun is null)
        {
            state.PendingNotices.Clear();
            state.PostBattleScriptQueued = false;
            ResetRulesToNormal(context);
            return;
        }

        bool removedAny = TakeDeadOut(context, state);
        ApplyRules(context, state);

        // Only a death ends a run: a party without a healthy Pokémon and nobody just removed is still theirs to heal
        if (state.Run is { State: RunState.Active } run && RulesStarted(context, state) && removedAny && IsPartyWiped())
        {
            run.State = RunState.Lost;
            SaveRecord(state);
            state.PendingNotices.Clear();
            loaded.Mod.Log.Info($"{PlayerName()}'s Nuzlocke run in {state.Region} ended: every Pokémon in the party had died.");
            if (state.Record.IsLaterRun(state.Region))
            {
                QueueGameOver(state);
                return;
            }

            CloseCharacter("Every Pokémon in the party had died");
            QueueGameOver(state);
        }
        else if (state.PendingNotices.Count > 0 && !state.PostBattleScriptQueued)
        {
            state.PostBattleScriptQueued = true;
            loaded.Game.Scripts.RunAtFieldBoundary("nuzlocke-post-battle");
        }
    }

    private void ApplyRules(GuestContext context, GameState state)
    {
        var loaded = Loaded;
        if (state.Run is not { } run)
        {
            ResetRulesToNormal(context);
            return;
        }

        if (run.State == RunState.Active && !run.Rules.TradesBeforeChampion)
        {
            _characters?.RefuseTrades("Nuzlocke characters cannot trade until they become Champion.");
        }
        else
        {
            _characters?.RefuseTrades(null);
        }

        if (!RulesStarted(context, state))
        {
            loaded.Game.Vars.Set(context, loaded.LevelCapVar, loaded.MaxLevel);
            loaded.Game.Vars.Set(context, loaded.NoBagVar, loaded.NoBagRestriction);
            return;
        }

        ApplyLevelCap(context, state, run);

        uint bagRule = run.Rules.ItemsInBattle switch
        {
            BattleItemsRule.NotInTrainerBattles or BattleItemsRule.Never => loaded.NoBagAgainstTrainer,
            _ => loaded.NoBagRestriction,
        };
        loaded.Game.Vars.Set(context, loaded.NoBagVar, bagRule);

        if (run.Rules.BattleStyleSet)
        {
            SetBattleStyleSet();
        }
    }

    private void ApplyLevelCap(GuestContext context, GameState state, RegionRun run)
    {
        var loaded = Loaded;
        if (run.Rules.LevelCaps == LevelCapRule.Off)
        {
            loaded.Game.Vars.Set(context, loaded.LevelCapVar, loaded.MaxLevel);
            return;
        }

        var region = loaded.Regions[state.Region];
        int badges = region.BadgeFlags.Count(flag => loaded.Game.Flags.Get(context, flag));

        loaded.Game.Vars.Set(context, loaded.LevelCapVar, (uint)NuzlockeRules.LevelCap(badges, region.LevelCaps));
    }

    private void ResetRulesToNormal(GuestContext context)
    {
        var loaded = Loaded;
        _characters?.RefuseTrades(null);
        if (loaded.Game.SaveBlocks.SaveBlock1 != 0)
        {
            loaded.Game.Vars.Set(context, loaded.LevelCapVar, loaded.MaxLevel);
            loaded.Game.Vars.Set(context, loaded.NoBagVar, loaded.NoBagRestriction);
        }
    }

    private void SetBattleStyleSet()
    {
        var loaded = Loaded;
        uint sb2 = loaded.Game.SaveBlocks.SaveBlock2;
        if (sb2 == 0)
        {
            return;
        }

        var field = loaded.BattleStyleField;
        uint address = sb2 + (uint)field.Offset;
        ulong raw = FieldAccess.Load(address, field.Size);
        raw |= 1UL << field.BitShift;
        switch (field.Size)
        {
            case 1:
                Guest.Memory.Write8(address, (byte)raw);
                break;
            case 2:
                Guest.Memory.Poke<ushort>(address) = (ushort)raw;
                break;
            default:
                Guest.Memory.Poke<uint>(address) = (uint)raw;
                break;
        }
    }

    private bool RulesStarted(GuestContext context, GameState state) =>
        state.Run is { } run
        && (run.KeptBelongings || run.Rules.RulesStart == RulesStartRule.AtOnce
            || Loaded.Game.Flags.Get(context, Loaded.Regions[state.Region].PokeBallsFlag));

    private string PlayerName()
    {
        var game = Loaded.Game;
        return game.SaveBlocks.SaveBlock2 != 0 ? game.State.PlayerName : "PLAYER";
    }

    private void QueueGameOver(GameState state)
    {
        state.GameOverQueued = true;
        Loaded.Game.RunAtFieldBoundary(ShowQueuedGameOver);
    }

    private void ShowQueuedGameOver(GuestContext context)
    {
        // A load queues this twice, for the save and for CONTINUE, and a trip may be on its way from the first. A lost battle
        // queues it too, and then a blackout may have shown the screen already.
        var state = Current;
        if (!state.GameOverQueued)
        {
            return;
        }

        state.GameOverQueued = false;
        if (state.Record.IsLaterRun(state.Region))
        {
            ShowLaterGameOver(context, Loaded.Crossings.WhenLost);
        }
        else if (state.Run is { State: RunState.Lost })
        {
            Loaded.Game.GameOver.ShowNow(context, BuildGameOverSpec());
        }
    }

    private GameOverSpec BuildGameOverSpec()
    {
        var gameOver = Loaded.Texts.GameOver;
        return new GameOverSpec(
            gameOver.Pages,
            gameOver.Title,
            _ => _characters?.Leave());
    }

    private void EnsureRecordLoaded(GameState state)
    {
        if (!state.RecordLoaded)
        {
            state.Record = LoadRecord();
            state.RecordLoaded = true;
        }
    }

    private RunRecord LoadRecord() => RunRecord.FromJson(_characters?.GetRecord(ModId, RunKey));

    private void CloseCharacter(string reason)
    {
        var mod = Loaded.Mod;
        _characters?.Close(ModId, reason, closed =>
        {
            if (!closed)
            {
                mod.Log.Warn($"Could not close {PlayerName()}'s character ({reason}).");
            }
        });
    }

    private void SaveRecord(GameState state)
    {
        if (_characters is null || state.PendingNewGameSave)
        {
            return;
        }

        byte[]? bytes = !state.Record.IsNuzlocke ? null : state.Record.ToJson();
        _characters.SetRecord(ModId, RunKey, bytes);
    }
}
