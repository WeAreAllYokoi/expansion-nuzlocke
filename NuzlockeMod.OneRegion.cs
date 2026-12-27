using EmeraldExpansion.Sdk;
using EmeraldExpansion.Sdk.Travel;

namespace EmeraldExpansion.Mods.Nuzlocke;

/// <summary>One region at a time: what a player reads when they can't go to another yet, and what other mods hear about it.</summary>
public sealed partial class NuzlockeMod
{
    // Linked Regions asks for this, to leave the opponents of a character who is taking on each region in turn as they were written. The
    // mod works without it
    private static readonly ModKey ChallengeKey = ModKey.Of("linked-regions", "challenge");

    private void KeepToOneRegion(ExpansionGame game)
    {
        Loaded.Mod.Provide<Func<GuestContext, int>>(ChallengeKey, _ => (int)StageNow(SyncedState()));
        game.TravelRules.Refuse(RefuseTravel);
    }

    private ChallengeStage StageNow(GameState state) => HasRunPerRegion(state)
        ? NuzlockeRules.Stage(state.Record.RegionsWon.Count, Loaded.Regions.Count, Loaded.Crossings.OthersOpenAtOnce)
        : ChallengeStage.None;

    // A character who already has a run there can always go back to it, such as one who left before the server's settings closed the regions
    private bool CanEnter(GuestContext context, GameState state, RegionFacts to) =>
        StageNow(state) != ChallengeStage.FirstRegion || state.Record.RunIn(to.Name) is not null || HasSet(context, to);

    private string? RefuseTravel(GuestContext context, TravelAttempt attempt)
    {
        var state = SyncedState();
        if (RegionOf(context, attempt.To) is not { } to)
        {
            return RefuseBonusRegion(state, attempt);
        }

        var stage = StageNow(state);
        if (stage == ChallengeStage.None || to.Name == state.Region)
        {
            return null;
        }

        // Where no Captain takes them there, a train is the only way on, and its refusal can't name him
        var texts = Loaded.Texts.Travel;
        bool canEnter = CanEnter(context, state, to);
        bool isRide = attempt.Way == TravelWay.Other && HasCaptainTo(context, state, to, hasWon: !canEnter || state.Record.RegionsWon.Count > 0);
        string? refusal = canEnter
            ? isRide ? string.Join("\\p", texts.RideLater) : null
            : attempt.Way switch
            {
                TravelWay.Fly => texts.FlyFirst,
                TravelWay.Other when isRide => string.Join("\\p", texts.RideFirst),
                _ => texts.OtherwiseFirst,
            };
        return refusal?
            .Replace("{REGION}", texts.Regions[state.Region], StringComparison.Ordinal)
            .Replace("{CITY}", texts.CaptainTowns[state.Region], StringComparison.Ordinal);
    }

    // Maps of the same region are always open, so whoever is there already isn't shut in
    private string? RefuseBonusRegion(GameState state, TravelAttempt attempt)
    {
        bool hasRunPerRegion = HasRunPerRegion(state);
        if (attempt.FromRegion == attempt.ToRegion
            || NuzlockeRules.CanVisitBonusRegion(state.Record, state.Region, hasRunPerRegion))
        {
            return null;
        }

        var texts = Loaded.Texts.Travel;
        string here = texts.Regions[state.Region];
        return hasRunPerRegion && state.Record.RegionsWon.FirstOrDefault() is { } won
            ? texts.BonusLater.Replace("{REGION}", here, StringComparison.Ordinal).Replace("{WON}", texts.Regions[won], StringComparison.Ordinal)
            : texts.BonusFirst.Replace("{REGION}", here, StringComparison.Ordinal);
    }

    // Counts a Captain only when he takes everyone, or every Champion. The mod can't tell whether another condition of his is met
    private bool HasCaptainTo(GuestContext context, GameState state, RegionFacts to, bool hasWon) => Loaded.Game.FastTravel.Trips.Any(trip =>
        (trip.Destination.Opens == TravelGate.Always || (hasWon && trip.Destination.Opens == TravelGate.Champion))
        && LandingRegion(context, trip)?.Name == to.Name && trip.LeavesFrom is { } from && RegionOf(context, from)?.Name == state.Region);
}
