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

/// <summary>When a Champion can choose an animation for their Trainer Card's look.</summary>
public enum AnimatedDesignsRule
{
    AfterSecondRegion,
    AfterAnyWin,
    Never,
}

public static class NuzlockeRules
{
    public static readonly IReadOnlyList<int> DefaultLevelCaps = [15, 19, 24, 29, 31, 33, 42, 46, 58];

    public static bool IsCovered(uint typeFlags, NuzlockeBattleKind kind, uint uncoveredFlagsMask) =>
        kind is NuzlockeBattleKind.Wild or NuzlockeBattleKind.Trainer
        && (typeFlags & uncoveredFlagsMask) == 0;

    public static AreaOutcome AreaDecision(
        RunRecord record,
        string areaKey,
        int speciesOrLine,
        bool isShiny,
        bool isScripted,
        IReadOnlyCollection<int> partyLines)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentException.ThrowIfNullOrEmpty(areaKey);
        ArgumentNullException.ThrowIfNull(partyLines);

        if (isScripted && record.Rules.StaticEncounters == StaticEncounterRule.Free)
        {
            return AreaOutcome.Free;
        }

        if (record.AreasUsed.ContainsKey(areaKey))
        {
            return isShiny && record.Rules.ShinyClause ? AreaOutcome.Free : AreaOutcome.RefuseCatch;
        }

        if (isShiny && record.Rules.ShinyClause)
        {
            return AreaOutcome.Free;
        }

        if (record.Rules.DupesClause != DupesRule.Off
            && (record.CaughtLines.Contains(speciesOrLine) || partyLines.Contains(speciesOrLine)))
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
