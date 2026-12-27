using ADMG101.ModApi.Content;
using ADMG101.ModApi.Resources;
using EmeraldExpansion.Sdk;
using EmeraldExpansion.Sdk.Assets;
using EmeraldExpansion.Sdk.Content;
using EmeraldExpansion.Sdk.Scripts;

namespace EmeraldExpansion.Mods.Nuzlocke;

/// <summary>What a Nuzlocke Champion receives: the badge, the Trainer Card's look and red star, and the CHAMPIONS BALL.</summary>
public sealed partial class NuzlockeMod
{
    private const string ChampionScript = "nuzlocke-champion";
    private const string BadgeId = "nuzlocke-badge";
    private const string BallId = "champions-ball";

    // In the game's own save, which is written in one step with the bag: a reset before a save takes back both
    private const string BallsGivenKey = "champions-balls-given";

    // Where AddItem leaves the ID the game gave the ball
    private const string BallItemVar = "VAR_0x8005";

    // The Beast Ball's icon and battle colours (BGR555) with its blues turned red
    private static readonly ushort[] BallIconColours =
    [
        0x5AD6, 0x7FFF, 0x1D7E, 0x1CF6, 0x2D7F, 0x6294, 0x30FF, 0x351A,
        0x311F, 0x523F, 0x2949, 0x1F5D, 0x3277, 0x21B3, 0x0000, 0x18C6,
    ];

    private static readonly ushort[] BallBattleColours =
    [
        0x7FFF, 0x7FFF, 0x1CF6, 0x2D7F, 0x351A, 0x311F, 0x523F, 0x1F5D,
        0x3277, 0x21B3, 0x0000, 0x4A52, 0x2108, 0x0000, 0x0000, 0x0000,
    ];

    // The values nuzlocke-next-champion leaves in VAR_RESULT
    private enum ChampionStep
    {
        Done,
        Line,
        Badge,
        Look,
        Ball,
        Belongings,
    }

    private static ContentRef AddChampionsBall(Mod mod, ExpansionGame game, BallTexts texts)
    {
        var iconColours = ModKey.Of(ModId, "champions-ball-icon-colours");
        var battleColours = ModKey.Of(ModId, "champions-ball-colours");
        mod.Resources.Add(mod, iconColours, GbaFormats.Palette, () => PaletteBytes(BallIconColours));
        mod.Resources.Add(mod, battleColours, GbaFormats.Palette, () => PaletteBytes(BallBattleColours));

        var item = game.Content.Add(ExpansionContent.Items, BallId, row => row
            .CopyFrom("ITEM_BEAST_BALL")
            .SetText("name", texts.Name)
            .SetText("description", texts.Description)
            // An important item can't be sold, tossed or given to a Pokémon, so it never leaves the character that won it
            .Set("price", 0u)
            .Set("importance", 1u)
            .ItemIconPalette(iconColours)
            .Set("secondaryId", ContentRef.Added(new ContentKey(ModId, BallId)), kind: ExpansionContent.Balls));
        game.Balls.Add(BallId, ball => ball
            .Like("BALL_BEAST")
            .Palette(battleColours)
            .GuaranteedCapture()
            .Item(ContentRef.Added(item))
            .OnCaught(caught =>
            {
                caught.MakeShiny();

                // The game doesn't use up an important item when it's thrown. This ball never misses, so its catch is its one use.
                game.Functions.Call(caught.Guest, "RemoveBagItem", game.ContentId(ExpansionContent.Items, ContentRef.Added(item)), 1u);
            }));
        return ContentRef.Added(item);
    }

    private static byte[] PaletteBytes(ushort[] colours) => [.. colours.SelectMany(c => new[] { (byte)c, (byte)(c >> 8) })];

    private void SetUpTrainerCard(ExpansionGame game, TrainerCardBadges badges)
    {
        var card = game.TrainerCard;
        if (badges != TrainerCardBadges.Both && !card.SupportsOneRegion)
        {
            Loaded.Mod.Log.Warn($"This game build can't show only {badges}'s badges on a Trainer Card with looks, so the card shows both regions' badges.");
            badges = TrainerCardBadges.Both;
        }

        card.EnableClusterLayout(badges);
        card.SetHofStarRedProvider(_ => LoadedRecord().RegionsWon.Count > 0);
        card.SetLookProvider(_ => CardAppearance(LoadedRecord()));
    }

    private RunRecord LoadedRecord()
    {
        var state = Current;
        EnsureRecordLoaded(state);
        return state.Record;
    }

    private static TrainerCardAppearance? CardAppearance(RunRecord record) =>
        record.CardLook is { } id && CardLooks.Find(id) is { } look
            ? new TrainerCardAppearance(look, look.Suits(record.CardAnimation) ? record.CardAnimation : TrainerCardAnimation.None)
            : null;

    private void DefineChampionScript(ExpansionGame game, ContentRef ball)
    {
        var loaded = Loaded;
        var champion = loaded.Texts.Champion;

        var next = game.Scripts.Native("nuzlocke-next-champion", call =>
        {
            var state = Current;
            state.ChampionScriptQueued = false;
            if (!state.PendingChampionSteps.TryDequeue(out var step))
            {
                call.SetVar(AnswerVar, (uint)ChampionStep.Done);
                return;
            }

            if (step.Step == ChampionStep.Line)
            {
                call.Context.WriteBytes(loaded.StringVar1, game.Scripts.Encoding.EncodeText(step.Text));
            }

            if (step.EndsLines)
            {
                state.Record.ChampionLinesPending = false;
                SaveRecord(state);
            }

            call.SetVar(AnswerVar, (uint)step.Step);
        });

        var done = game.Scripts.Native("nuzlocke-champion-done", _ => Current.ChampionScriptRunning = false);

        // 1 when everything the player left in the regions they won is back, 0 when some of it still waits for room
        var joined = game.Scripts.Native("nuzlocke-join-belongings", call => call.SetVar(AnswerVar, JoinBelongings(call.Context, Current) ? 1u : 0u));

        var ballAdded = DefineBallAdded(game);
        game.Scripts.Define(ChampionScript, s =>
        {
            s.LockAll()
                .Mark(s.Label("loop"))
                .CallNative(next)
                .GotoIf(AnswerVar, Comparison.Equal, (int)ChampionStep.Done, s.Label("done"))
                .GotoIf(AnswerVar, Comparison.Equal, (int)ChampionStep.Badge, s.Label("badge"))
                .GotoIf(AnswerVar, Comparison.Equal, (int)ChampionStep.Look, s.Label("look"))
                .GotoIf(AnswerVar, Comparison.Equal, (int)ChampionStep.Ball, s.Label("ball"))
                .GotoIf(AnswerVar, Comparison.Equal, (int)ChampionStep.Belongings, s.Label("belongings"))
                .MsgBox("{STR_VAR_1}", MessageBox.Default)
                .Goto(s.Label("loop"))
                .Mark(s.Label("badge"));
            MessageWithFanfare(s, champion.BadgeEarned, "MUS_OBTAIN_BADGE")
                .Goto(s.Label("loop"))
                .Mark(s.Label("belongings"))
                .CallNative(joined)
                .GotoIf(AnswerVar, Comparison.Equal, 0, s.Label("loop"))
                .MsgBox(champion.EverythingBack, MessageBox.Default)
                .Goto(s.Label("loop"))
                .Mark(s.Label("look"));
            game.TrainerCard.ChooseLook(s, BuildChooser)
                .Goto(s.Label("loop"))
                .Mark(s.Label("ball"))
                .AddItem(ball, itemVar: BallItemVar)
                .CallNative(ballAdded)
                .GotoIf(AnswerVar, Comparison.Equal, 0, s.Label("done"));
            MessageWithFanfare(s, champion.BallReceived, "MUS_OBTAIN_ITEM")
                .GotoIf(AnswerVar, Comparison.Equal, 1, s.Label("loop"))
                .MsgBox(loaded.Texts.DuringRun.ItemToPc, MessageBox.Default)
                .Goto(s.Label("loop"))
                .Mark(s.Label("done"))
                .CallNative(done)
                .ReleaseAll()
                .End();
        });
    }

    // After AddItem: 0 when neither the bag nor the PC has room, 1 when the ball is in the bag, 2 when it's in the PC
    private ScriptNative DefineBallAdded(ExpansionGame game)
    {
        var loaded = Loaded;
        return game.Scripts.Native("nuzlocke-ball-added", call =>
        {
            uint item = call.GetVar(BallItemVar);
            uint where = call.GetVar(AnswerVar) != 0 ? 1u : 0u;
            if (where == 0 && game.Functions.Call(call.Context, "AddPCItem", item, 1u).Value != 0)
            {
                game.Functions.Call(call.Context, "CopyItemName", item, loaded.StringVar2);
                where = 2;
            }

            if (where == 0)
            {
                loaded.Mod.Log.Warn($"{PlayerName()} has no room for the CHAMPIONS BALL; it's given at a later load.");
            }
            else
            {
                game.SaveData.Set(BallsGivenKey, [(byte)(BallsGiven() + 1)]);
            }

            call.SetVar(AnswerVar, where);
        });
    }

    private static ScriptBuilder MessageWithFanfare(ScriptBuilder script, string text, string fanfare) => script
        .Message(text)
        .WaitMessage()
        .PlayFanfare(fanfare)
        .WaitFanfare()
        .WaitButtonPress()
        .CloseMessage();

    private TrainerCardChooseLookSpec BuildChooser(GuestContext context)
    {
        var loaded = Loaded;
        var texts = loaded.Texts.CardLook;
        var record = LoadedRecord();
        var designs = CardLooks.Designs(texts, record.RegionsWon, StarterInParty(context));
        TrainerCardAnimationOption[]? animations = NuzlockeRules.OffersAnimations(loaded.AnimatedDesigns, record.RegionsWon.Count)
            ?
            [
                new(texts.Animations["none"], TrainerCardAnimation.None),
                new(texts.Animations["shimmer"], TrainerCardAnimation.Shimmer),
                new(texts.Animations["cycle"], TrainerCardAnimation.Cycle),
                new(texts.Animations["wave"], TrainerCardAnimation.Wave),
                new(texts.Animations["drift"], TrainerCardAnimation.Drift),
            ]
            : null;

        return new TrainerCardChooseLookSpec(
            [.. CardLooks.Colours.Select(c => new TrainerCardColorOption(texts.Colours[c.Id], c.Color))],
            [.. designs.Select(d => d.Option)],
            new TrainerCardChooseLookTexts(
                texts.Prompt,
                texts.Confirm,
                texts.ColoursHeader,
                texts.DesignsHeader,
                texts.AnimationPrompt,
                texts.AnimationsHeader),
            (_, choice) =>
            {
                var state = Current;
                state.Record.CardLook = choice.Page == TrainerCardLookPage.Colours
                    ? CardLooks.Colours[choice.Index].Id
                    : designs[choice.Index].Id;
                state.Record.CardAnimation = choice.Animation;
                state.Record.LookPending = false;
                SaveRecord(state);
                loaded.Mod.Log.Info($"{PlayerName()} chose the Trainer Card look {state.Record.CardLook}, animation {choice.Animation}.");
            },
            animations);
    }

    /// <summary>The first starter's line in the party, by its first species, such as <c>MUDKIP</c>; otherwise null.</summary>
    private string? StarterInParty(GuestContext context)
    {
        var game = Loaded.Game;
        for (int i = 0; i < game.Party.Count; i++)
        {
            var mon = game.Party.Read(i);
            if (mon.HasSpecies && !mon.IsEgg && StarterOf(context, mon.Species) is { } starter)
            {
                return starter;
            }
        }

        return null;
    }

    private string? StarterOf(GuestContext context, int species)
    {
        string name = SpeciesDisplayName(BaseSpecies(context, species));
        return CardLooks.IsStarter(name) ? name : null;
    }

    private int BallsGiven() => Loaded.Game.SaveData.Get(BallsGivenKey) is [var given, ..] ? given : 0;

    /// <summary>
    /// Queues whatever a Champion hasn't received yet and runs it at the next moment the player can walk. A reset or a leave
    /// part way brings the rest back at the next load.
    /// </summary>
    private void QueueChampionSteps(GuestContext context, GameState state)
    {
        var champion = Loaded.Texts.Champion;
        var record = state.Record;
        var steps = state.PendingChampionSteps;
        steps.Clear();
        if (record.ChampionLinesPending && (record.RunIn(record.RegionsWon[^1]) ?? state.Run) is { } won)
        {
            var lines = new List<ChampionStepText> { new(ChampionStep.Line, champion.Completed), new(ChampionStep.Badge) };
            if (won.Rules.AfterChampion == AfterChampionRule.RulesEnd)
            {
                lines.Add(new(ChampionStep.Line, champion.RulesEnded));
            }

            if (!won.Rules.TradesBeforeChampion)
            {
                lines.Add(new(ChampionStep.Line, champion.TradesOpen));
            }

            lines[^1] = lines[^1] with { EndsLines = true };
            lines.ForEach(steps.Enqueue);
        }

        if (RegionsToJoin(context, state).Any())
        {
            steps.Enqueue(new(ChampionStep.Belongings));
        }

        if (record.LookPending)
        {
            steps.Enqueue(new(ChampionStep.Look));
        }

        for (int i = BallsGiven(); i < record.RegionsWon.Count; i++)
        {
            steps.Enqueue(new(ChampionStep.Ball));
        }

        // A load comes here twice, for the save and for CONTINUE, and one script empties the queue
        if (steps.Count > 0 && !state.ChampionScriptQueued)
        {
            state.ChampionScriptQueued = true;
            state.ChampionScriptRunning = true;
            Loaded.Game.Scripts.RunAtFieldBoundary(ChampionScript);
        }
    }

    private void WinRegion(GuestContext context, GameState state, RegionRun run, string region)
    {
        var loaded = Loaded;
        var record = state.Record;
        run.State = RunState.Won;
        record.RegionsWon.Add(region);
        record.ChampionLinesPending = true;
        record.LookPending = true;
        SaveRecord(state);
        AwardBadge(state);
        loaded.Mod.Log.Info($"{PlayerName()} became Champion of {region} in the Nuzlocke challenge, with {run.Dead.Count} Pokémon lost.");

        _characters?.RefuseTrades(null);
        if (run.Rules.AfterChampion == AfterChampionRule.RulesEnd)
        {
            ResetRulesToNormal(context);
        }

        QueueChampionSteps(context, state);
    }

    /// <summary>Puts the badge on the back of the card, with every region won, unless it's there already.</summary>
    private void AwardBadge(GameState state)
    {
        if (_achievements is null || state.Record.RegionsWon.Count == 0)
        {
            return;
        }

        var texts = Loaded.Texts.CardLook;
        string regions = string.Join(' ', state.Record.RegionsWon.Select(r => texts.Regions[r]));
        if (_achievements.Current.Any(a => a.Owner == ModId && a.Id == BadgeId && a.Text == regions))
        {
            return;
        }

        _achievements.Award(ModId, BadgeId, Loaded.Texts.Champion.BadgeName, regions, $"lost {state.Record.DeadCount} Pokémon");
    }

    private sealed record ChampionStepText(ChampionStep Step, string Text = "", bool EndsLines = false);
}
