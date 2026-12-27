using EmeraldExpansion.Mods.Nuzlocke;
using EmeraldExpansion.Sdk;
using Xunit;

namespace EmeraldExpansion.Mods.Nuzlocke.Tests;

public sealed class NuzlockeTests
{
    [Fact]
    public void TheLastToFaintInThisRegionIsSpared()
    {
        var record = new RunRecord
        {
            Runs = new(StringComparer.Ordinal)
            {
                [WonRegion.Hoenn] = new RegionRun { State = RunState.Won, Dead = [Died(1), Died(2), Died(3)] },
                [WonRegion.Kanto] = new RegionRun { Dead = [Died(4), Died(2)] },
            },
        };

        var spared = record.SpareLastToFaint(WonRegion.Hoenn, [(1u, 9u), (2u, 9u), (4u, 9u)]);

        Assert.Equal(2u, spared?.Personality);
        Assert.False(record.IsDead(2, 9));
        Assert.True(record.IsDead(1, 9) && record.IsDead(3, 9) && record.IsDead(4, 9));
    }

    [Fact]
    public void NobodyIsSparedWhenNoneOfThemDied()
    {
        var record = new RunRecord { Runs = new(StringComparer.Ordinal) { [WonRegion.Hoenn] = new RegionRun { Dead = [Died(1)] } } };

        Assert.Null(record.SpareLastToFaint(WonRegion.Hoenn, [(1u, 8u), (5u, 9u)]));
        Assert.True(record.IsDead(1, 9));
    }

    private static DeadPokemon Died(uint personality) => new(personality, 9, 129, "MAGIKARP", "ROUTE 103");

    [Fact]
    public void RunRecordRoundTripsThroughJson()
    {
        var run = new RegionRun
        {
            State = RunState.Active,
            Number = 3,
            KeptBelongings = true,
            Rules = new NuzlockeOptions
            {
                LevelCaps = LevelCapRule.ByBadges,
                ItemsInBattle = BattleItemsRule.NotInTrainerBattles,
                BattleStyleSet = true,
            },
            AreasUsed = new(StringComparer.Ordinal) { ["sec:16"] = 25 },
            CaughtLines = [10, 25],
            Dead = [new DeadPokemon(0x12345678u, 0xABCDEF01u, 25, "SPARKY", "ROUTE 110")],
        };
        var record = new RunRecord
        {
            FirstRegion = WonRegion.Hoenn,
            Runs = new(StringComparer.Ordinal) { [WonRegion.Hoenn] = new RegionRun { State = RunState.Won }, [WonRegion.Kanto] = run },
            RegionsWon = [WonRegion.Kanto, WonRegion.Hoenn],
            ChampionLinesPending = true,
            LookPending = true,
            CardLook = "aurora",
            CardAnimation = TrainerCardAnimation.Drift,
        };

        var roundTripped = RunRecord.FromJson(record.ToJson());

        Assert.True(roundTripped.IsNuzlocke);
        Assert.Equal(WonRegion.Hoenn, roundTripped.FirstRegion);
        Assert.Equal(RunState.Won, roundTripped.RunIn(WonRegion.Hoenn)!.State);
        var kanto = roundTripped.RunIn(WonRegion.Kanto)!;
        Assert.Equal(RunState.Active, kanto.State);
        Assert.Equal(3, kanto.Number);
        Assert.True(kanto.KeptBelongings);
        Assert.Equal(run.Rules, kanto.Rules);
        Assert.Equal(25, kanto.AreasUsed["sec:16"]);
        Assert.Equal([10, 25], kanto.CaughtLines.Order().ToArray());
        var dead = Assert.Single(kanto.Dead);
        Assert.Equal(0x12345678u, dead.Personality);
        Assert.Equal(0xABCDEF01u, dead.OriginalTrainerId);
        Assert.Equal("SPARKY", dead.Nickname);
        Assert.Equal("ROUTE 110", dead.Area);
        Assert.Equal([WonRegion.Kanto, WonRegion.Hoenn], roundTripped.RegionsWon);
        Assert.True(roundTripped.ChampionLinesPending);
        Assert.True(roundTripped.LookPending);
        Assert.Equal("aurora", roundTripped.CardLook);
        Assert.Equal(TrainerCardAnimation.Drift, roundTripped.CardAnimation);
        Assert.True(roundTripped.IsDead(0x12345678u, 0xABCDEF01u));
        Assert.False(roundTripped.IsDead(0x12345678u, 0u));
    }

    [Fact]
    public void EmptyOrNullJsonIsACharacterWithoutARun()
    {
        Assert.False(RunRecord.FromJson(null).IsNuzlocke);
        Assert.False(RunRecord.FromJson([]).IsNuzlocke);
    }

    [Fact]
    public void OnlyTheFirstRunClosesTheCharacterAndOnlyBeforeAWin()
    {
        var record = RunRecord.Start(WonRegion.Hoenn, new NuzlockeOptions());
        Assert.False(record.IsLaterRun(WonRegion.Hoenn));
        Assert.True(record.IsLaterRun(WonRegion.Kanto));

        record.RegionsWon.Add(WonRegion.Kanto);
        Assert.True(record.IsLaterRun(WonRegion.Hoenn));
    }

    [Fact]
    public void ANewRunCountsUpAndForgetsTheLastOneUnlessThePlayerKeptEverything()
    {
        var record = RunRecord.Start(WonRegion.Hoenn, new NuzlockeOptions());
        var first = record.StartRun(WonRegion.Kanto, new NuzlockeOptions(), keptBelongings: false);
        first.State = RunState.Lost;
        first.AreasUsed["sec:1"] = 10;
        first.Dead.Add(new DeadPokemon(1u, 2u, 25, "SPARKY", "ROUTE 1"));

        var kept = record.StartRun(WonRegion.Kanto, new NuzlockeOptions(), keptBelongings: true);
        Assert.Equal(2, kept.Number);
        Assert.Equal(RunState.Active, kept.State);
        Assert.Empty(kept.AreasUsed);
        Assert.True(record.IsDead(1u, 2u));

        var fresh = record.StartRun(WonRegion.Kanto, new NuzlockeOptions(), keptBelongings: false);
        Assert.Equal(3, fresh.Number);
        Assert.False(record.IsDead(1u, 2u));
        Assert.Equal(1, record.RunIn(WonRegion.Hoenn)!.Number);
    }

    [Fact]
    public void AFirstArrivalStartsFreshWhereTheServerSaysSo()
    {
        var record = RunRecord.Start(WonRegion.Hoenn, new NuzlockeOptions());
        Assert.Equal(CrossingOutcome.StartFresh, ToKanto(record));
        Assert.Equal(CrossingOutcome.KeepEverything, ToKanto(record, startsFresh: false));
    }

    [Fact]
    public void AnArrivalTakesBackWhatWasSetAsideThereEvenIfFreshStartsAreOff()
    {
        var record = RunRecord.Start(WonRegion.Hoenn, new NuzlockeOptions());
        record.StartRun(WonRegion.Kanto, new NuzlockeOptions(), keptBelongings: false);
        Assert.Equal(CrossingOutcome.TakeBack, ToKanto(record, hasSet: true, numberInSave: 1));
        Assert.Equal(CrossingOutcome.TakeBack, ToKanto(record, hasSet: true, numberInSave: 1, startsFresh: false));
    }

    [Fact]
    public void ALostRunOrOneThisSaveNeverHadStartsFresh()
    {
        var record = RunRecord.Start(WonRegion.Hoenn, new NuzlockeOptions());
        var run = record.StartRun(WonRegion.Kanto, new NuzlockeOptions(), keptBelongings: false);

        // The server kept the record of an arrival the game never saved
        Assert.Equal(CrossingOutcome.StartFresh, ToKanto(record, numberInSave: 0));

        run.State = RunState.Lost;
        Assert.Equal(CrossingOutcome.StartFresh, ToKanto(record, numberInSave: 1));
    }

    [Fact]
    public void ALostRunKeepsEverythingWhereTheRegionCantStartOver()
    {
        var record = RunRecord.Start(WonRegion.Hoenn, new NuzlockeOptions());
        record.StartRun(WonRegion.Kanto, new NuzlockeOptions(), keptBelongings: false).State = RunState.Lost;
        Assert.Equal(CrossingOutcome.KeepEverything, ToKanto(record, numberInSave: 1, startsFresh: false));
    }

    [Fact]
    public void ASaveFromBeforeARunStartedOverHoldsTheLostTeam()
    {
        var record = RunRecord.Start(WonRegion.Hoenn, new NuzlockeOptions());
        record.StartRun(WonRegion.Kanto, new NuzlockeOptions(), keptBelongings: false).State = RunState.Lost;
        var second = record.StartRun(WonRegion.Kanto, new NuzlockeOptions(), keptBelongings: false);

        // What was set aside there comes back, and the older number then says it's the lost team
        Assert.Equal(CrossingOutcome.TakeBack, ToKanto(record, hasSet: true, numberInSave: 1));
        Assert.True(NuzlockeRules.IsFromAnEarlierRun(second, numberInSave: 1));
        Assert.False(NuzlockeRules.IsFromAnEarlierRun(second, numberInSave: 2));
        Assert.False(NuzlockeRules.IsFromAnEarlierRun(second, numberInSave: 0));
    }

    [Theory]
    [InlineData(LaterLossRule.Ask, true, true, LaterLossWays.StartOver | LaterLossWays.FlyBack)]
    [InlineData(LaterLossRule.Ask, false, true, LaterLossWays.FlyBack)]
    [InlineData(LaterLossRule.AlwaysStartOver, true, true, LaterLossWays.StartOver)]
    [InlineData(LaterLossRule.AlwaysStartOver, false, true, LaterLossWays.FlyBack)]
    [InlineData(LaterLossRule.AlwaysFlyBack, true, true, LaterLossWays.FlyBack)]
    [InlineData(LaterLossRule.AlwaysFlyBack, true, false, LaterLossWays.StartOver)]
    [InlineData(LaterLossRule.Ask, false, false, LaterLossWays.None)]
    public void ALaterLossLeavesTheServersChoiceOrWhateverIsOpen(LaterLossRule rule, bool canStartOver, bool canGoHome, LaterLossWays expected) =>
        Assert.Equal(expected, NuzlockeRules.WaysOn(rule, canStartOver, canGoHome));

    [Fact]
    public void ARunBroughtAlongGoesOnWithEverything()
    {
        var record = RunRecord.Start(WonRegion.Hoenn, new NuzlockeOptions());
        record.StartRun(WonRegion.Kanto, new NuzlockeOptions(), keptBelongings: true);
        Assert.Equal(CrossingOutcome.KeepEverything, ToKanto(record, numberInSave: 1));
    }

    [Fact]
    public void WithBothRegionsWonNothingIsSwapped()
    {
        var record = RunRecord.Start(WonRegion.Hoenn, new NuzlockeOptions());
        record.RegionsWon.AddRange([WonRegion.Hoenn, WonRegion.Kanto]);
        Assert.Equal(CrossingOutcome.KeepEverything, ToKanto(record, hasSet: true));
    }

    private static CrossingOutcome ToKanto(RunRecord record, bool hasSet = false, int numberInSave = 0, bool startsFresh = true) =>
        NuzlockeRules.Crossing(record, WonRegion.Hoenn, WonRegion.Kanto, hasSet, numberInSave, startsFresh);

    [Theory]
    [InlineData("balloon, walking, Fly", FreshStartWays.Balloon | FreshStartWays.Walking | FreshStartWays.Fly)]
    [InlineData("BALLOON", FreshStartWays.Balloon)]
    [InlineData(" fly ,walking", FreshStartWays.Fly | FreshStartWays.Walking)]
    [InlineData("none", FreshStartWays.None)]
    [InlineData("", FreshStartWays.None)]
    public void FreshStartWaysAreRead(string text, FreshStartWays ways) => Assert.Equal(ways, NuzlockeRules.ReadFreshStartWays(text));

    [Fact]
    public void AnUnknownWayIsRefusedByName() =>
        Assert.Contains("ferry", Assert.Throws<FormatException>(() => NuzlockeRules.ReadFreshStartWays("balloon, ferry")).Message, StringComparison.Ordinal);

    [Fact]
    public void IsCoveredAllowsWildAndTrainerWithoutUncoveredBits()
    {
        const uint uncoveredMask = 0x1 | 0x2;

        Assert.True(NuzlockeRules.IsCovered(0u, NuzlockeBattleKind.Wild, uncoveredMask));
        Assert.True(NuzlockeRules.IsCovered(0x4u, NuzlockeBattleKind.Trainer, uncoveredMask));
        Assert.False(NuzlockeRules.IsCovered(0x1u, NuzlockeBattleKind.Wild, uncoveredMask));
        Assert.False(NuzlockeRules.IsCovered(0u, NuzlockeBattleKind.Link, uncoveredMask));
        Assert.False(NuzlockeRules.IsCovered(0u, NuzlockeBattleKind.Other, uncoveredMask));
    }

    [Fact]
    public void AreaDecisionRespectsClausesAndUsedAreas()
    {
        var run = new RegionRun
        {
            Rules = new NuzlockeOptions
            {
                DupesClause = DupesRule.EvolutionLine,
                ShinyClause = true,
                StaticEncounters = StaticEncounterRule.UseArea,
            },
            AreasUsed = new(StringComparer.Ordinal) { ["sec:1"] = 10 },
            CaughtLines = [16],
        };
        int[] partyLines = [252];

        // Used area refuses normal catch and dupes, but shiny clause frees it
        Assert.Equal(AreaOutcome.RefuseCatch, NuzlockeRules.AreaDecision(run, "sec:1", 20, isShiny: false, isScripted: false, partyLines));
        Assert.Equal(AreaOutcome.RefuseCatch, NuzlockeRules.AreaDecision(run, "sec:1", 10, isShiny: false, isScripted: false, partyLines));
        Assert.Equal(AreaOutcome.Free, NuzlockeRules.AreaDecision(run, "sec:1", 20, isShiny: true, isScripted: false, partyLines));

        // Unused area: met-but-uncaught line (10) is not a dupe; caught line (16) and party line (252) refuse without using area unless shiny
        Assert.Equal(AreaOutcome.UsesArea, NuzlockeRules.AreaDecision(run, "sec:2", 10, isShiny: false, isScripted: false, partyLines));
        Assert.Equal(AreaOutcome.RefuseCatchKeepArea, NuzlockeRules.AreaDecision(run, "sec:2", 16, isShiny: false, isScripted: false, partyLines));
        Assert.Equal(AreaOutcome.RefuseCatchKeepArea, NuzlockeRules.AreaDecision(run, "sec:2", 252, isShiny: false, isScripted: false, partyLines));
        Assert.Equal(AreaOutcome.Free, NuzlockeRules.AreaDecision(run, "sec:2", 16, isShiny: true, isScripted: false, partyLines));
        Assert.Equal(AreaOutcome.UsesArea, NuzlockeRules.AreaDecision(run, "sec:2", 20, isShiny: false, isScripted: false, partyLines));

        // Scripted encounter with StaticEncounters = Free is always free
        run.Rules = run.Rules with { StaticEncounters = StaticEncounterRule.Free };
        Assert.Equal(AreaOutcome.Free, NuzlockeRules.AreaDecision(run, "sec:1", 20, isShiny: false, isScripted: true, partyLines));
    }

    [Fact]
    public void IsWipedIgnoresEggsAndEmptySlots()
    {
        Assert.True(NuzlockeRules.IsWiped([]));
        Assert.True(NuzlockeRules.IsWiped([(true, false, 0), (true, true, 10), (false, false, 10)]));
        Assert.False(NuzlockeRules.IsWiped([(true, false, 0), (true, false, 1)]));
    }

    [Theory]
    [InlineData(true, false, false, true)] // the last one just fainted: the run ends at once, so leaving before the blackout doesn't save it
    [InlineData(true, true, false, false)] // the partner fights on
    [InlineData(true, true, true, true)] // and lost too
    [InlineData(false, true, true, false)] // lost with Pokémon standing, which the rules let live
    [InlineData(false, false, false, false)]
    public void ABattleWithAPickedPartyEndsTheRunOnlyWhenItIsLost(bool isPartyWiped, bool isPartyPicked, bool isBattleLost, bool ends) =>
        Assert.Equal(ends, NuzlockeRules.EndsRun(isPartyWiped, isPartyPicked, isBattleLost));

    [Fact]
    public void HasNonEggPokemonDetectsEmptyOrEggOnlyParty()
    {
        Assert.False(NuzlockeRules.HasNonEggPokemon([]));
        Assert.False(NuzlockeRules.HasNonEggPokemon([(true, true, 10), (false, false, 10)]));
        Assert.True(NuzlockeRules.HasNonEggPokemon([(true, false, 0)]));
        Assert.True(NuzlockeRules.HasNonEggPokemon([(true, true, 10), (true, false, 1)]));
    }

    [Theory]
    [InlineData(AnimatedDesignsRule.AfterSecondRegion, 1, false)]
    [InlineData(AnimatedDesignsRule.AfterSecondRegion, 2, true)]
    [InlineData(AnimatedDesignsRule.AfterAnyWin, 1, true)]
    [InlineData(AnimatedDesignsRule.Never, 2, false)]
    public void AnimationsAreOfferedAsTheSettingSays(AnimatedDesignsRule rule, int regionsWon, bool offered) =>
        Assert.Equal(offered, NuzlockeRules.OffersAnimations(rule, regionsWon));

    [Fact]
    public void EveryLookHasANameAndIsFoundByItsId()
    {
        var texts = NuzlockeTexts.Load(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "texts.json"))).CardLook;

        Assert.Equal(TrainerCardChooseLookSpec.ColourCount, CardLooks.Colours.Count);
        Assert.All(CardLooks.Colours, c => Assert.NotEmpty(texts.Colours[c.Id]));
        Assert.All(CardLooks.Colours, c => Assert.NotNull(CardLooks.Find(c.Id)));

        var designs = CardLooks.Designs(texts, [WonRegion.Hoenn, WonRegion.Kanto], "MUDKIP");
        Assert.Equal(designs.Count, designs.Select(d => d.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.All(designs, d => Assert.Same(d.Option.Look, CardLooks.Find(d.Id)));
        Assert.Null(CardLooks.Find("no such look"));
    }

    [Fact]
    public void RegionAndStarterDesignsAreOnlyForWhatThePlayerWonWith()
    {
        var texts = NuzlockeTexts.Load(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "texts.json"))).CardLook;

        string[] names = [.. CardLooks.Designs(texts, [WonRegion.Hoenn], "MUDKIP").Select(d => d.Option.Name)];
        Assert.Contains("HOENN", names);
        Assert.DoesNotContain("KANTO", names);
        Assert.Contains("MUDKIP", names);
        Assert.DoesNotContain("TORCHIC", names);

        Assert.DoesNotContain("MUDKIP", CardLooks.Designs(texts, [WonRegion.Hoenn], null).Select(d => d.Option.Name));
    }

    [Fact]
    public void LevelCapClampsBadgeCount()
    {
        Assert.Equal(43, NuzlockeRules.LevelCap(4, NuzlockeRules.KantoLevelCaps));
        Assert.Equal(63, NuzlockeRules.LevelCap(8, NuzlockeRules.KantoLevelCaps));
        Assert.Equal(15, NuzlockeRules.LevelCap(-1, NuzlockeRules.HoennLevelCaps));
        Assert.Equal(15, NuzlockeRules.LevelCap(0, NuzlockeRules.HoennLevelCaps));
        Assert.Equal(31, NuzlockeRules.LevelCap(4, NuzlockeRules.HoennLevelCaps));
        Assert.Equal(58, NuzlockeRules.LevelCap(8, NuzlockeRules.HoennLevelCaps));
        Assert.Equal(58, NuzlockeRules.LevelCap(12, NuzlockeRules.HoennLevelCaps));
    }

    [Theory]
    [InlineData(0, 2, false, ChallengeStage.FirstRegion)]
    [InlineData(1, 2, false, ChallengeStage.LaterRegion)]
    [InlineData(2, 2, false, ChallengeStage.None)]
    [InlineData(0, 2, true, ChallengeStage.LaterRegion)]
    [InlineData(2, 2, true, ChallengeStage.None)]
    [InlineData(1, 1, false, ChallengeStage.None)]
    public void AnotherRegionOpensAfterTheFirstWinAndEveryWayAfterTheLast(int won, int regions, bool othersOpenAtOnce, ChallengeStage expected) =>
        Assert.Equal(expected, NuzlockeRules.Stage(won, regions, othersOpenAtOnce));

    [Theory]
    [InlineData(true, true, null, false)]
    [InlineData(true, true, WonRegion.Kanto, true)]
    [InlineData(true, true, WonRegion.Hoenn, false)] // they play Kanto's run, and that team hasn't won
    [InlineData(true, false, null, false)]
    [InlineData(true, false, WonRegion.Hoenn, true)] // one run covers every region
    [InlineData(false, true, null, true)] // not on the challenge
    public void OnlyATeamThatWonItsRegionVisitsABonusRegion(bool isNuzlocke, bool hasRunPerRegion, string? won, bool canVisit)
    {
        var record = isNuzlocke ? RunRecord.Start(WonRegion.Kanto, new NuzlockeOptions()) : new RunRecord();
        record.RegionsWon = won is null ? [] : [won];
        Assert.Equal(canVisit, NuzlockeRules.CanVisitBonusRegion(record, WonRegion.Kanto, hasRunPerRegion));
    }
}
