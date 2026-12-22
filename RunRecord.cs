using System.Text.Json;
using System.Text.Json.Serialization;
using EmeraldExpansion.Sdk;

namespace EmeraldExpansion.Mods.Nuzlocke;

[JsonConverter(typeof(JsonStringEnumConverter<RunState>))]
public enum RunState
{
    None,
    Active,
    Won,
    Lost,
}

[JsonConverter(typeof(JsonStringEnumConverter<RulesStartRule>))]
public enum RulesStartRule
{
    FirstPokeBalls,
    AtOnce,
}

[JsonConverter(typeof(JsonStringEnumConverter<AreaRule>))]
public enum AreaRule
{
    LocationName,
    EachMap,
}

[JsonConverter(typeof(JsonStringEnumConverter<DupesRule>))]
public enum DupesRule
{
    EvolutionLine,
    Species,
    Off,
}

[JsonConverter(typeof(JsonStringEnumConverter<StaticEncounterRule>))]
public enum StaticEncounterRule
{
    UseArea,
    Free,
}

[JsonConverter(typeof(JsonStringEnumConverter<LevelCapRule>))]
public enum LevelCapRule
{
    Off,
    ByBadges,
}

[JsonConverter(typeof(JsonStringEnumConverter<BattleItemsRule>))]
public enum BattleItemsRule
{
    Allowed,
    NotInTrainerBattles,
    Never,
}

[JsonConverter(typeof(JsonStringEnumConverter<AfterChampionRule>))]
public enum AfterChampionRule
{
    RulesEnd,
    RulesContinue,
}

/// <summary>The regions a run can win, as the record and texts.json name them.</summary>
public static class WonRegion
{
    public const string Hoenn = "hoenn";
    public const string Kanto = "kanto";
}

public sealed record NuzlockeOptions
{
    public RulesStartRule RulesStart { get; init; } = RulesStartRule.FirstPokeBalls;
    public AreaRule Area { get; init; } = AreaRule.LocationName;
    public DupesRule DupesClause { get; init; } = DupesRule.EvolutionLine;
    public bool ShinyClause { get; init; } = true;
    public StaticEncounterRule StaticEncounters { get; init; } = StaticEncounterRule.UseArea;
    public LevelCapRule LevelCaps { get; init; } = LevelCapRule.Off;
    public BattleItemsRule ItemsInBattle { get; init; } = BattleItemsRule.Allowed;
    public bool BattleStyleSet { get; init; }
    public bool TradesBeforeChampion { get; init; }
    public AfterChampionRule AfterChampion { get; init; } = AfterChampionRule.RulesEnd;
}

public sealed record DeadPokemon(uint Personality, uint OriginalTrainerId, int Species, string Nickname, string Area);

public sealed class RunRecord
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public RunState State { get; set; } = RunState.None;
    public NuzlockeOptions Rules { get; set; } = new();
    public Dictionary<string, int> AreasUsed { get; set; } = new(StringComparer.Ordinal);
    public HashSet<int> CaughtLines { get; set; } = [];
    public List<DeadPokemon> Dead { get; set; } = [];

    /// <summary>The regions won (<see cref="WonRegion"/>), in the order they were won.</summary>
    public List<string> RegionsWon { get; set; } = [];
    public bool ChampionLinesPending { get; set; }

    /// <summary>Whether the player still has to choose the Trainer Card's look for their latest win.</summary>
    public bool LookPending { get; set; }

    /// <summary>The ID of the chosen Trainer Card look, or null before the first choice.</summary>
    public string? CardLook { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter<TrainerCardAnimation>))]
    public TrainerCardAnimation CardAnimation { get; set; } = TrainerCardAnimation.None;

    public bool IsDead(uint personality, uint originalTrainerId) =>
        Dead.Any(d => d.Personality == personality && d.OriginalTrainerId == originalTrainerId);

    public byte[] ToJson() => JsonSerializer.SerializeToUtf8Bytes(this, JsonOptions);

    public static RunRecord FromJson(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0)
        {
            return new RunRecord();
        }

        return JsonSerializer.Deserialize<RunRecord>(bytes, JsonOptions) ?? new RunRecord();
    }
}
