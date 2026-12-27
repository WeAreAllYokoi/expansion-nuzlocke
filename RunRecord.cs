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

/// <summary>What the player chooses when they lose a later run (<see cref="RunRecord.IsLaterRun"/>), or what the server's owner chose.</summary>
public enum LaterLossRule
{
    Ask,
    AlwaysStartOver,
    AlwaysFlyBack,
}

/// <summary>How a player can go on after losing a later run.</summary>
[Flags]
public enum LaterLossWays
{
    None = 0,
    StartOver = 1,
    FlyBack = 2,
}

/// <summary>The <c>Fresh starts on</c> setting: how a player can arrive to start with nothing. Other arrivals keep everything.</summary>
[Flags]
public enum FreshStartWays
{
    None = 0,
    Balloon = 1,
    Walking = 2,
    Fly = 4,
}

/// <summary>A character's run in one region.</summary>
public sealed class RegionRun
{
    public RunState State { get; set; } = RunState.Active;

    /// <summary>
    /// Counts this region's runs from 1. The game's own save keeps the number too, so a save made before a run started over is
    /// recognised by its lower number.
    /// </summary>
    public int Number { get; set; } = 1;

    /// <summary>Whether the player arrived with everything they had, so the rules apply from the arrival.</summary>
    public bool KeptBelongings { get; set; }

    public NuzlockeOptions Rules { get; set; } = new();
    public Dictionary<string, int> AreasUsed { get; set; } = new(StringComparer.Ordinal);
    public HashSet<int> CaughtLines { get; set; } = [];
    public List<DeadPokemon> Dead { get; set; } = [];
}

/// <summary>One character's Nuzlocke record: a run for each region they played, and what they won.</summary>
public sealed class RunRecord
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>The region of the first run, the one Professor Birch asks about, or null for a character without one.</summary>
    public string? FirstRegion { get; set; }

    /// <summary>The latest run in each region, by <see cref="WonRegion"/>.</summary>
    public Dictionary<string, RegionRun> Runs { get; set; } = new(StringComparer.Ordinal);

    /// <summary>The regions won (<see cref="WonRegion"/>), in the order they were won.</summary>
    public List<string> RegionsWon { get; set; } = [];
    public bool ChampionLinesPending { get; set; }

    /// <summary>Whether the player still has to choose the Trainer Card's look for their latest win.</summary>
    public bool LookPending { get; set; }

    /// <summary>The ID of the chosen Trainer Card look, or null before the first choice.</summary>
    public string? CardLook { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter<TrainerCardAnimation>))]
    public TrainerCardAnimation CardAnimation { get; set; } = TrainerCardAnimation.None;

    [JsonIgnore]
    public bool IsNuzlocke => FirstRegion is not null;

    [JsonIgnore]
    public int DeadCount => Runs.Values.Sum(r => r.Dead.Count);

    /// <summary>The first run, which closes the character if it is lost before any region is won.</summary>
    public static RunRecord Start(string region, NuzlockeOptions rules) => new()
    {
        FirstRegion = region,
        Runs = { [region] = new RegionRun { Rules = rules } },
    };

    public RegionRun? RunIn(string region) => Runs.GetValueOrDefault(region);

    public bool HasWon(string region) => RegionsWon.Contains(region);

    /// <summary>
    /// Whether losing the run in <paramref name="region"/> leaves the character in play while there's a way to go on: any run but
    /// the first, and the first once a region has been won.
    /// </summary>
    public bool IsLaterRun(string region) => RegionsWon.Count > 0 || region != FirstRegion;

    /// <summary>
    /// Starts a new run in <paramref name="region"/>, in place of any run there before it. A player who keeps what they have may
    /// still load a save with the earlier run's Pokémon, so the ones that died stay in the record.
    /// </summary>
    public RegionRun StartRun(string region, NuzlockeOptions rules, bool keptBelongings)
    {
        var before = RunIn(region);
        var run = new RegionRun
        {
            Number = (before?.Number ?? 0) + 1,
            Rules = rules,
            KeptBelongings = keptBelongings,
            Dead = keptBelongings && before is not null ? [.. before.Dead] : [],
        };
        Runs[region] = run;
        return run;
    }

    public bool IsDead(uint personality, uint originalTrainerId) => Runs.Values.Any(run =>
        run.Dead.Any(d => d.Personality == personality && d.OriginalTrainerId == originalTrainerId));

    /// <summary>
    /// Forgets the death of whichever of these Pokémon died last, in <paramref name="region"/>'s run if any of them died there, and
    /// returns it, or null when none of them had died.
    /// </summary>
    public DeadPokemon? SpareLastToFaint(string region, IReadOnlyCollection<(uint Personality, uint OtId)> party)
    {
        var spared = Runs.OrderBy(r => r.Key == region).SelectMany(r => r.Value.Dead)
            .LastOrDefault(d => party.Contains((d.Personality, d.OriginalTrainerId)));
        if (spared is not null)
        {
            foreach (var run in Runs.Values)
            {
                run.Dead.RemoveAll(d => d.Personality == spared.Personality && d.OriginalTrainerId == spared.OriginalTrainerId);
            }
        }

        return spared;
    }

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
