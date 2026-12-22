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
        state.InCoveredWildBattle = false;
        state.PendingWildSpeciesOrLine = 0;
        state.PendingLostNotices.Clear();
        state.PostBattleScriptQueued = false;
        state.ChampionScriptQueued = false;
        state.PendingChampionSteps.Clear();
        loaded.Game.SaveData.Remove(BallsGivenKey);

        if (state.PendingNewGameChoice)
        {
            state.PendingNewGameChoice = false;
            state.Record = new RunRecord
            {
                State = RunState.Active,
                Rules = loaded.DefaultOptions,
            };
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
        state.PendingLostNotices.Clear();
        state.PostBattleScriptQueued = false;
        state.ChampionScriptQueued = false;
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
        state.InCoveredWildBattle = false;
        state.PendingWildSpeciesOrLine = 0;
        state.PendingNewGameSave = false;
        state.Record = LoadRecord();
        state.RecordLoaded = true;

        if (loaded.Game.SaveBlocks.SaveBlock1 == 0)
        {
            return;
        }

        if (state.Record.State == RunState.Lost)
        {
            state.PendingLostNotices.Clear();
            state.PostBattleScriptQueued = false;
            loaded.Mod.Log.Info($"{PlayerName()}'s Nuzlocke run was already lost; closing character.");
            CloseCharacter("Run was already lost");
            loaded.Game.RunAtFieldBoundary(c => loaded.Game.GameOver.ShowNow(c, BuildGameOverSpec()));
            return;
        }

        if (state.Record.State == RunState.Won)
        {
            AwardBadge(state);
            QueueChampionSteps(state);
        }

        if (!IsChallengeActive(state))
        {
            state.PendingLostNotices.Clear();
            state.PostBattleScriptQueued = false;
            ResetRulesToNormal(context);
            return;
        }

        bool hadNonEggMon = HasNonEggPartyMon();
        RemoveDeadFromParty(context, state);
        ApplyRules(context, state);

        if (state.Record.State == RunState.Active && RulesStarted(context, state) && hadNonEggMon && IsPartyWiped())
        {
            state.Record.State = RunState.Lost;
            SaveRecord(state);
            loaded.Mod.Log.Info($"{PlayerName()}'s Nuzlocke run ended at a load: every Pokémon in the party had died.");
            CloseCharacter("Every Pokémon in the party had died");
            loaded.Game.RunAtFieldBoundary(c => loaded.Game.GameOver.ShowNow(c, BuildGameOverSpec()));
        }
        else if (state.PendingLostNotices.Count > 0 && !state.PostBattleScriptQueued)
        {
            state.PostBattleScriptQueued = true;
            loaded.Game.Scripts.RunAtFieldBoundary("nuzlocke-post-battle");
        }
    }

    private void ApplyRules(GuestContext context, GameState state)
    {
        var loaded = Loaded;
        if (state.Record.State == RunState.Active && !state.Record.Rules.TradesBeforeChampion)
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

        ApplyLevelCap(context, state);

        uint bagRule = state.Record.Rules.ItemsInBattle switch
        {
            BattleItemsRule.NotInTrainerBattles or BattleItemsRule.Never => loaded.NoBagAgainstTrainer,
            _ => loaded.NoBagRestriction,
        };
        loaded.Game.Vars.Set(context, loaded.NoBagVar, bagRule);

        if (state.Record.Rules.BattleStyleSet)
        {
            SetBattleStyleSet();
        }
    }

    private void ApplyLevelCap(GuestContext context, GameState state)
    {
        var loaded = Loaded;
        if (state.Record.Rules.LevelCaps == LevelCapRule.Off)
        {
            loaded.Game.Vars.Set(context, loaded.LevelCapVar, loaded.MaxLevel);
            return;
        }

        int badges = 0;
        foreach (uint flag in loaded.BadgeFlagIds)
        {
            if (loaded.Game.Flags.Get(context, flag))
            {
                badges++;
            }
        }

        loaded.Game.Vars.Set(context, loaded.LevelCapVar, (uint)NuzlockeRules.LevelCap(badges, NuzlockeRules.DefaultLevelCaps));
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
        state.Record.Rules.RulesStart == RulesStartRule.AtOnce
        || Loaded.Game.Flags.Get(context, Loaded.AdventureStartedFlag);

    private static bool IsChallengeActive(GameState state) =>
        state.Record.State == RunState.Active
        || (state.Record.State == RunState.Won && state.Record.Rules.AfterChampion == AfterChampionRule.RulesContinue);

    private string PlayerName()
    {
        var game = Loaded.Game;
        return game.SaveBlocks.SaveBlock2 != 0 ? game.State.PlayerName : "PLAYER";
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

        byte[]? bytes = state.Record.State == RunState.None ? null : state.Record.ToJson();
        _characters.SetRecord(ModId, RunKey, bytes);
    }
}
