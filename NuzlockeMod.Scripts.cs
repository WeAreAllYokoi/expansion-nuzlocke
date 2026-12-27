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
        if (loaded.Crossings.AlwaysStartsRegionsOver(game))
        {
            pages.AddRange(intro.EachRegion);
        }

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
            if (!state.PendingNotices.TryDequeue(out var notice))
            {
                state.PostBattleScriptQueued = false;
                call.SetVar(AnswerVar, (uint)PartyNoticeKind.Done);
                return;
            }

            call.Context.WriteBytes(loaded.StringVar1, game.Scripts.Encoding.EncodeText(notice.Nickname));
            if (notice.HeldItem != 0)
            {
                game.Functions.Call(call.Context, "CopyItemName", (uint)notice.HeldItem, loaded.StringVar2);
            }

            call.SetVar(AnswerVar, (uint)notice.Kind);
        });

        game.Scripts.Define("nuzlocke-post-battle", s => s
            .LockAll()
            .Mark(s.Label("loop"))
            .CallNative(nextLost)
            .GotoIf(AnswerVar, Comparison.Equal, (int)PartyNoticeKind.Done, s.Label("done"))
            .GotoIf(AnswerVar, Comparison.Equal, (int)PartyNoticeKind.LeavesPc, s.Label("leaves-pc"))
            .GotoIf(AnswerVar, Comparison.Equal, (int)PartyNoticeKind.LeavesDayCare, s.Label("leaves-day-care"))
            .GotoIf(AnswerVar, Comparison.Equal, (int)PartyNoticeKind.Stays, s.Label("stays"))
            .MsgBox(loaded.Texts.DuringRun.GoneForGood, MessageBox.Default)
            .GotoIf(AnswerVar, Comparison.Equal, (int)PartyNoticeKind.Gone, s.Label("loop"))
            .GotoIf(AnswerVar, Comparison.Equal, (int)PartyNoticeKind.GoneItemToPc, s.Label("pc"))
            .MsgBox(loaded.Texts.DuringRun.ItemToBag, MessageBox.Default)
            .Goto(s.Label("loop"))
            .Mark(s.Label("pc"))
            .MsgBox(loaded.Texts.DuringRun.ItemToPc, MessageBox.Default)
            .Goto(s.Label("loop"))
            .Mark(s.Label("leaves-pc"))
            .MsgBox(loaded.Texts.DuringRun.LeavesPc, MessageBox.Default)
            .Goto(s.Label("loop"))
            .Mark(s.Label("leaves-day-care"))
            .MsgBox(loaded.Texts.DuringRun.LeavesDayCare, MessageBox.Default)
            .Goto(s.Label("loop"))
            .Mark(s.Label("stays"))
            .MsgBox(loaded.Texts.DuringRun.Stays, MessageBox.Default)
            .Goto(s.Label("loop"))
            .Mark(s.Label("done"))
            .ReleaseAll()
            .End());
    }
}
