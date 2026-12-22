using EmeraldExpansion.Mods.Nuzlocke;
using EmeraldExpansion.Sdk;
using Xunit;

namespace EmeraldExpansion.Mods.Nuzlocke.Tests;

public sealed class NuzlockeTests
{
    [Fact]
    public void RunRecordRoundTripsThroughJson()
    {
        var record = new RunRecord
        {
            State = RunState.Active,
            Rules = new NuzlockeOptions
            {
                LevelCaps = LevelCapRule.ByBadges,
                ItemsInBattle = BattleItemsRule.NotInTrainerBattles,
                BattleStyleSet = true,
            },
            AreasUsed = new(StringComparer.Ordinal) { ["sec:16"] = 25 },
            CaughtLines = [10, 25],
            Dead = [new DeadPokemon(0x12345678u, 0xABCDEF01u, 25, "SPARKY", "ROUTE 110")],
            RegionsWon = [WonRegion.Kanto, WonRegion.Hoenn],
            ChampionLinesPending = true,
            LookPending = true,
            CardLook = "aurora",
            CardAnimation = TrainerCardAnimation.Drift,
        };

        var roundTripped = RunRecord.FromJson(record.ToJson());

        Assert.Equal(RunState.Active, roundTripped.State);
        Assert.Equal(record.Rules, roundTripped.Rules);
        Assert.Equal(25, roundTripped.AreasUsed["sec:16"]);
        Assert.Equal([10, 25], roundTripped.CaughtLines.Order().ToArray());
        var dead = Assert.Single(roundTripped.Dead);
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
    public void EmptyOrNullJsonReturnsNoneRecord()
    {
        Assert.Equal(RunState.None, RunRecord.FromJson(null).State);
        Assert.Equal(RunState.None, RunRecord.FromJson([]).State);
    }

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
        var record = new RunRecord
        {
            State = RunState.Active,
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
        Assert.Equal(AreaOutcome.RefuseCatch, NuzlockeRules.AreaDecision(record, "sec:1", 20, isShiny: false, isScripted: false, partyLines));
        Assert.Equal(AreaOutcome.RefuseCatch, NuzlockeRules.AreaDecision(record, "sec:1", 10, isShiny: false, isScripted: false, partyLines));
        Assert.Equal(AreaOutcome.Free, NuzlockeRules.AreaDecision(record, "sec:1", 20, isShiny: true, isScripted: false, partyLines));

        // Unused area: met-but-uncaught line (10) is not a dupe; caught line (16) and party line (252) refuse without using area unless shiny
        Assert.Equal(AreaOutcome.UsesArea, NuzlockeRules.AreaDecision(record, "sec:2", 10, isShiny: false, isScripted: false, partyLines));
        Assert.Equal(AreaOutcome.RefuseCatchKeepArea, NuzlockeRules.AreaDecision(record, "sec:2", 16, isShiny: false, isScripted: false, partyLines));
        Assert.Equal(AreaOutcome.RefuseCatchKeepArea, NuzlockeRules.AreaDecision(record, "sec:2", 252, isShiny: false, isScripted: false, partyLines));
        Assert.Equal(AreaOutcome.Free, NuzlockeRules.AreaDecision(record, "sec:2", 16, isShiny: true, isScripted: false, partyLines));
        Assert.Equal(AreaOutcome.UsesArea, NuzlockeRules.AreaDecision(record, "sec:2", 20, isShiny: false, isScripted: false, partyLines));

        // Scripted encounter with StaticEncounters = Free is always free
        record.Rules = record.Rules with { StaticEncounters = StaticEncounterRule.Free };
        Assert.Equal(AreaOutcome.Free, NuzlockeRules.AreaDecision(record, "sec:1", 20, isShiny: false, isScripted: true, partyLines));
    }

    [Fact]
    public void IsWipedIgnoresEggsAndEmptySlots()
    {
        Assert.True(NuzlockeRules.IsWiped([]));
        Assert.True(NuzlockeRules.IsWiped([(true, false, 0), (true, true, 10), (false, false, 10)]));
        Assert.False(NuzlockeRules.IsWiped([(true, false, 0), (true, false, 1)]));
    }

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
        Assert.Equal(15, NuzlockeRules.LevelCap(-1, NuzlockeRules.DefaultLevelCaps));
        Assert.Equal(15, NuzlockeRules.LevelCap(0, NuzlockeRules.DefaultLevelCaps));
        Assert.Equal(31, NuzlockeRules.LevelCap(4, NuzlockeRules.DefaultLevelCaps));
        Assert.Equal(58, NuzlockeRules.LevelCap(8, NuzlockeRules.DefaultLevelCaps));
        Assert.Equal(58, NuzlockeRules.LevelCap(12, NuzlockeRules.DefaultLevelCaps));
    }
}
