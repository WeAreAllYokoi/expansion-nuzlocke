using System.Text.Json;

namespace EmeraldExpansion.Mods.Nuzlocke;

internal sealed record NuzlockeTexts(
    IntroTexts Intro,
    DuringRunTexts DuringRun,
    GameOverTexts GameOver,
    LaterRunTexts LaterRun,
    ChampionTexts Champion,
    CardLookTexts CardLook,
    BallTexts ChampionsBall)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static NuzlockeTexts Load(byte[] json) =>
        JsonSerializer.Deserialize<NuzlockeTexts>(json, JsonOptions)
        ?? throw new InvalidDataException("texts.json could not be read.");
}

internal sealed record IntroTexts(
    IReadOnlyList<string> PagesBeforeTrades,
    string NoTradesPage,
    IReadOnlyList<string> PagesAfterTrades,
    string ExtraLevelCaps,
    string ExtraItemsNotInTrainerBattles,
    string ExtraItemsNever,
    string ExtraBattleStyleSet,
    string Question,
    string ConfirmQuestion,
    string YesReply);

internal sealed record DuringRunTexts(
    string RefuseCatch,
    string GoneForGood,
    string ItemToBag,
    string ItemToPc);

internal sealed record GameOverTexts(
    IReadOnlyList<string> Pages,
    string Title);

/// <summary>The texts of a run in another region: the warning before it, and what follows losing it.</summary>
internal sealed record LaterRunTexts(
    string CaptainWarning,
    string CrossingWarning,
    string BelongingsStay,
    string CrossingBelongingsStay,
    string CaptainQuestion,
    string CrossingQuestion,
    IReadOnlyList<string> GameOverPages,
    string Question,
    string StartOver,
    string StartOverReply,
    string FlyBack,
    string FlyBackReply);

internal sealed record ChampionTexts(
    string Completed,
    string BadgeEarned,
    string BadgeName,
    string RulesEnded,
    string TradesOpen,
    string EverythingBack,
    string BallReceived);

/// <summary>The look chooser's texts. The names are keyed by the look's ID, the region and the animation.</summary>
internal sealed record CardLookTexts(
    string Prompt,
    string Confirm,
    string ColoursHeader,
    string DesignsHeader,
    string AnimationPrompt,
    string AnimationsHeader,
    IReadOnlyDictionary<string, string> Colours,
    IReadOnlyDictionary<string, string> Designs,
    IReadOnlyDictionary<string, string> Regions,
    IReadOnlyDictionary<string, string> Animations);

internal sealed record BallTexts(
    string Name,
    string Description);
