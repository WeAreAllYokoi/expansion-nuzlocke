namespace EmeraldExpansion.Mods.Nuzlocke;

public enum NuzlockeBattleKind
{
    Wild,
    Trainer,
    Link,
    Other,
}

public enum AreaOutcome
{
    UsesArea,
    Free,
    RefuseCatch,
    RefuseCatchKeepArea,
}

/// <summary>What <see cref="NuzlockeRules.Crossing"/> decides.</summary>
public enum CrossingOutcome
{
    KeepEverything,
    TakeBack,
    StartFresh,
}

/// <summary>When a Champion can choose an animation for their Trainer Card's look.</summary>
public enum AnimatedDesignsRule
{
    AfterSecondRegion,
    AfterAnyWin,
    Never,
}

/// <summary>Whether a character on the challenge can go to another region. The numbers are what the Linked Regions mod reads.</summary>
public enum ChallengeStage
{
    /// <summary>
    /// Every way of travelling is open: they aren't on the challenge, have one run for every region, or have won every region.
    /// </summary>
    None = 0,

    /// <summary>They haven't won a region yet, and have to win the one they're in first.</summary>
    FirstRegion = 1,

    /// <summary>They can start another, but a train that asks turns them away where a Captain takes them there.</summary>
    LaterRegion = 2,
}

public static class NuzlockeRules
{
    public static readonly IReadOnlyList<int> HoennLevelCaps = [15, 19, 24, 29, 31, 33, 42, 46, 58];
    public static readonly IReadOnlyList<int> KantoLevelCaps = [14, 21, 24, 29, 43, 43, 47, 50, 63];

    public static bool IsCovered(uint typeFlags, NuzlockeBattleKind kind, uint uncoveredFlagsMask) =>
        kind is NuzlockeBattleKind.Wild or NuzlockeBattleKind.Trainer
        && (typeFlags & uncoveredFlagsMask) == 0;

    public static AreaOutcome AreaDecision(
        RegionRun run,
        string areaKey,
        int speciesOrLine,
        bool isShiny,
        bool isScripted,
        IReadOnlyCollection<int> partyLines)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentException.ThrowIfNullOrEmpty(areaKey);
        ArgumentNullException.ThrowIfNull(partyLines);

        if (isScripted && run.Rules.StaticEncounters == StaticEncounterRule.Free)
        {
            return AreaOutcome.Free;
        }

        if (run.AreasUsed.ContainsKey(areaKey))
        {
            return isShiny && run.Rules.ShinyClause ? AreaOutcome.Free : AreaOutcome.RefuseCatch;
        }

        if (isShiny && run.Rules.ShinyClause)
        {
            return AreaOutcome.Free;
        }

        if (run.Rules.DupesClause != DupesRule.Off
            && (run.CaughtLines.Contains(speciesOrLine) || partyLines.Contains(speciesOrLine)))
        {
            return AreaOutcome.RefuseCatchKeepArea;
        }

        return AreaOutcome.UsesArea;
    }

    public static bool HasNonEggPokemon(IReadOnlyList<(bool HasSpecies, bool IsEgg, int Hp)> party)
    {
        ArgumentNullException.ThrowIfNull(party);
        foreach (var mon in party)
        {
            if (mon.HasSpecies && !mon.IsEgg)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether a battle ends the run. The player may have only some of the party in it, so losing those isn't losing everything
    /// while the battle can still be won, as it can beside a partner.
    /// </summary>
    public static bool EndsRun(bool isPartyWiped, bool isPartyPicked, bool isBattleLost) => isPartyWiped && (!isPartyPicked || isBattleLost);

    public static bool IsWiped(IReadOnlyList<(bool HasSpecies, bool IsEgg, int Hp)> party)
    {
        ArgumentNullException.ThrowIfNull(party);
        foreach (var mon in party)
        {
            if (mon.HasSpecies && !mon.IsEgg && mon.Hp > 0)
            {
                return false;
            }
        }

        return true;
    }

    public static bool OffersAnimations(AnimatedDesignsRule rule, int regionsWon) => rule switch
    {
        AnimatedDesignsRule.AfterAnyWin => regionsWon > 0,
        AnimatedDesignsRule.AfterSecondRegion => regionsWon > 1,
        _ => false,
    };

    /// <summary>Where a character on the challenge stands, by how many of the game's regions they have won.</summary>
    public static ChallengeStage Stage(int regionsWon, int regions, bool othersOpenAtOnce) =>
        regionsWon >= regions ? ChallengeStage.None
        : regionsWon > 0 || othersOpenAtOnce ? ChallengeStage.LaterRegion
        : ChallengeStage.FirstRegion;

    /// <summary>
    /// Whether a character can visit a region with no challenge of its own, such as one another mod adds. On the challenge, they need to
    /// have won the region they're in, or any region when one run covers them all. A team still in a run would gain from what it meets
    /// there.
    /// </summary>
    public static bool CanVisitBonusRegion(RunRecord record, string region, bool hasRunPerRegion)
    {
        ArgumentNullException.ThrowIfNull(record);
        return !record.IsNuzlocke || (hasRunPerRegion ? record.HasWon(region) : record.RegionsWon.Count > 0);
    }

    /// <summary>
    /// What happens to what the player has when they reach a region from another. A region they set things aside in gives them
    /// back, until both regions are won.
    /// </summary>
    public static CrossingOutcome Crossing(RunRecord record, string from, string to, bool hasSetThere, int numberInSave, bool startsFresh)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (record.HasWon(from) && record.HasWon(to))
        {
            return CrossingOutcome.KeepEverything;
        }

        if (hasSetThere)
        {
            return CrossingOutcome.TakeBack;
        }

        // A run that is under way in this save goes on, with what the player brought there
        bool underWay = record.RunIn(to) is { State: RunState.Active } run && run.Number == numberInSave;
        return startsFresh && !record.HasWon(to) && !underWay ? CrossingOutcome.StartFresh : CrossingOutcome.KeepEverything;
    }

    /// <summary>
    /// Whether a save's Pokémon belong to a run before <paramref name="run"/>, one that was lost and started over after that
    /// save. 0 is a save from before any run there.
    /// </summary>
    public static bool IsFromAnEarlierRun(RegionRun run, int numberInSave)
    {
        ArgumentNullException.ThrowIfNull(run);
        return numberInSave > 0 && numberInSave < run.Number;
    }

    /// <summary>What the player can do after losing a later run: every way that is open, or only the server's choice if it is.</summary>
    public static LaterLossWays WaysOn(LaterLossRule rule, bool canStartOver, bool canGoHome)
    {
        var open = (canStartOver ? LaterLossWays.StartOver : 0) | (canGoHome ? LaterLossWays.FlyBack : 0);
        var chosen = rule switch
        {
            LaterLossRule.AlwaysStartOver => LaterLossWays.StartOver,
            LaterLossRule.AlwaysFlyBack => LaterLossWays.FlyBack,
            _ => LaterLossWays.None,
        };
        return (open & chosen) != 0 ? chosen : open;
    }

    /// <summary>Reads the <c>Fresh starts on</c> setting: ways separated by commas, or <c>none</c>.</summary>
    /// <exception cref="FormatException">It names something else.</exception>
    public static FreshStartWays ReadFreshStartWays(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var ways = FreshStartWays.None;
        foreach (string way in text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            ways |= way.ToLowerInvariant() switch
            {
                "balloon" => FreshStartWays.Balloon,
                "walking" => FreshStartWays.Walking,
                "fly" => FreshStartWays.Fly,
                "none" => FreshStartWays.None,
                _ => throw new FormatException($"Fresh starts on: \"{way}\" isn't one of balloon, walking, Fly or none."),
            };
        }

        return ways;
    }

    public static int LevelCap(int badgeCount, IReadOnlyList<int> capList)
    {
        ArgumentNullException.ThrowIfNull(capList);
        if (capList.Count == 0)
        {
            return 0;
        }

        int index = Math.Clamp(badgeCount, 0, capList.Count - 1);
        return capList[index];
    }
}
