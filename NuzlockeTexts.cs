using System.Text.Json;

namespace EmeraldExpansion.Mods.Nuzlocke;

internal sealed record NuzlockeTexts(
    IntroTexts Intro,
    DuringRunTexts DuringRun,
    GameOverTexts GameOver,
    ChampionTexts Champion)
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

internal sealed record ChampionTexts(
    string Completed,
    string RulesEnded,
    string TradesOpen);
