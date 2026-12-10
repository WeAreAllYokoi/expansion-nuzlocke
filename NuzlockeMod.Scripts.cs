using EmeraldExpansion.Sdk;
using EmeraldExpansion.Sdk.Scripts;

namespace EmeraldExpansion.Mods.Nuzlocke;

public sealed partial class NuzlockeMod
{
    private void RegisterIntroQuestion(ExpansionGame game)
    {
        var loaded = Loaded;
        var intro = loaded.Texts.Intro;
        var options = loaded.DefaultOptions;

        var pages = new List<string>(intro.PagesBeforeTrades);
        if (!options.TradesBeforeChampion)
        {
            pages.Add(intro.NoTradesPage);
        }

        pages.AddRange(intro.PagesAfterTrades);

        if (options.LevelCaps != LevelCapRule.Off)
        {
            pages.Add(intro.ExtraLevelCaps);
        }

        if (options.ItemsInBattle == BattleItemsRule.NotInTrainerBattles)
        {
            pages.Add(intro.ExtraItemsNotInTrainerBattles);
        }
        else if (options.ItemsInBattle == BattleItemsRule.Never)
        {
            pages.Add(intro.ExtraItemsNever);
        }

        if (options.BattleStyleSet)
        {
            pages.Add(intro.ExtraBattleStyleSet);
        }

        game.NewGameIntro.Ask(new IntroQuestion(intro.Question, (_, yes) =>
        {
            if (yes && _characters is null)
            {
                yes = false;
                if (!_loggedMissingCharacters)
                {
                    _loggedMissingCharacters = true;
                    loaded.Mod.Log.Info("Nuzlocke mode requires a game server; starting a normal game.");
                }
            }

            Current.PendingNewGameChoice = yes;
        })
        {
            Pages = pages,
            ConfirmQuestion = intro.ConfirmQuestion,
            YesReply = intro.YesReply,
        });
    }

    private void DefineScripts(ExpansionGame game)
    {
        var loaded = Loaded;
        var nextLost = game.Scripts.Native("nuzlocke-next-lost", call =>
        {
            var state = Current;
            if (!state.PendingLostNotices.TryDequeue(out var notice))
            {
                state.PostBattleScriptQueued = false;
                call.SetVar(AnswerVar, 0u);
                return;
            }

            call.Context.WriteBytes(loaded.StringVar1, game.Scripts.Encoding.EncodeText(notice.Nickname));
            if (notice.HeldItem == 0)
            {
                call.SetVar(AnswerVar, 1u);
                return;
            }

            game.Functions.Call(call.Context, "CopyItemName", (uint)notice.HeldItem, loaded.StringVar2);
            call.SetVar(AnswerVar, notice.WentToPc ? 3u : 2u);
        });

        game.Scripts.Define("nuzlocke-post-battle", s => s
            .LockAll()
            .Mark(s.Label("loop"))
            .CallNative(nextLost)
            .GotoIf(AnswerVar, Comparison.Equal, 0, s.Label("done"))
            .MsgBox(loaded.Texts.DuringRun.GoneForGood, MessageBox.Default)
            .GotoIf(AnswerVar, Comparison.Equal, 1, s.Label("loop"))
            .GotoIf(AnswerVar, Comparison.Equal, 3, s.Label("pc"))
            .MsgBox(loaded.Texts.DuringRun.ItemToBag, MessageBox.Default)
            .Goto(s.Label("loop"))
            .Mark(s.Label("pc"))
            .MsgBox(loaded.Texts.DuringRun.ItemToPc, MessageBox.Default)
            .Goto(s.Label("loop"))
            .Mark(s.Label("done"))
            .ReleaseAll()
            .End());

        var nextChampion = game.Scripts.Native("nuzlocke-next-champion", call =>
        {
            var state = Current;
            if (!state.PendingChampionLines.TryDequeue(out string? line))
            {
                if (state.Record.ChampionLinesPending)
                {
                    state.Record.ChampionLinesPending = false;
                    SaveRecord(state);
                }

                call.SetVar(AnswerVar, 0u);
                return;
            }

            call.Context.WriteBytes(loaded.StringVar1, game.Scripts.Encoding.EncodeText(line));
            call.SetVar(AnswerVar, 1u);
        });

        game.Scripts.Define("nuzlocke-champion", s => s
            .LockAll()
            .Mark(s.Label("loop"))
            .CallNative(nextChampion)
            .GotoIf(AnswerVar, Comparison.Equal, 0, s.Label("done"))
            .MsgBox("{STR_VAR_1}", MessageBox.Default)
            .Goto(s.Label("loop"))
            .Mark(s.Label("done"))
            .ReleaseAll()
            .End());
    }

    private void QueueChampionLines(GameState state)
    {
        var champion = Loaded.Texts.Champion;
        state.PendingChampionLines.Enqueue(champion.Completed);
        if (state.Record.Rules.AfterChampion == AfterChampionRule.RulesEnd)
        {
            state.PendingChampionLines.Enqueue(champion.RulesEnded);
        }

        if (!state.Record.Rules.TradesBeforeChampion)
        {
            state.PendingChampionLines.Enqueue(champion.TradesOpen);
        }
    }
}
