using System.Runtime.CompilerServices;
using ADMG101.ModApi.Descriptors;
using ADMG101.ModApi.Servers;
using EmeraldExpansion.Sdk;

namespace EmeraldExpansion.Mods.Nuzlocke;

/// <summary>
/// ADMG-101's Nuzlocke challenge mod: asks in Professor Birch's intro, tracks areas and deaths in the server's character
/// record, enforces catching/death/revive/whiteout/level-cap/bag/SET/trade rules, and gives a Champion their rewards.
/// </summary>
public sealed partial class NuzlockeMod : IMod, IServerCharactersUser, IServerAchievementsUser
{
    private const string ModId = "nuzlocke";
    private const string RunKey = "run";
    private const string AnswerVar = "VAR_RESULT";

    // FireRed's are the same with _FRLG at the end
    private static readonly string[] LinkRoomNames =
        ["BATTLE_COLOSSEUM_2P", "BATTLE_COLOSSEUM_4P", "TRADE_CENTER", "RECORD_CORNER", "UNION_ROOM"];

    // Fallback constants from pokeemerald-expansion headers when omitted from the build's API descriptor.
    // include/constants/battle.h
    private const uint DefaultBattleTypeLink = 1u << 1;
    private const uint DefaultBattleTypeFirstBattle = 1u << 4;
    private const uint DefaultBattleTypeBattleTower = 1u << 8;
    private const uint DefaultBattleTypeCatchTutorial = 1u << 9;
    private const uint DefaultBattleTypeDome = 1u << 16;
    private const uint DefaultBattleTypePalace = 1u << 17;
    private const uint DefaultBattleTypeArena = 1u << 18;
    private const uint DefaultBattleTypeFactory = 1u << 19;
    private const uint DefaultBattleTypePike = 1u << 20;
    private const uint DefaultBattleTypePyramid = 1u << 21;
    private const uint DefaultBattleTypeRecorded = 1u << 24;
    private const uint DefaultBattleTypeTrainerHill = 1u << 26;
    private const uint DefaultBattleTypeSecretBase = 1u << 27;
    private const uint DefaultBattleTypePokedude = 1u << 29;
    private const uint DefaultBattleOutcomeCaught = 7;
    private const uint DefaultBattleTypeInGamePartner = 1u << 22;

    // include/config/battle.h
    private const uint DefaultNoBagRestriction = 0;
    private const uint DefaultNoBagAgainstTrainer = 1;

    // include/constants/item.h
    private const uint DefaultPocketPokeBalls = 1;

    private readonly ConditionalWeakTable<object, GameState> _states = [];
    private LoadedState? _loaded;
    private IServerCharacters? _characters;
    private IServerAchievements? _achievements;
    private bool _loggedMissingCharacters;

    private LoadedState Loaded =>
        _loaded ?? throw new InvalidOperationException("The mod isn't loaded.");

    private sealed class LoadedState(
        Mod mod,
        ExpansionGame game,
        NuzlockeTexts texts,
        bool offerNuzlockeMode,
        AnimatedDesignsRule animatedDesigns,
        NuzlockeOptions defaultOptions,
        ushort levelCapVar,
        ushort noBagVar,
        CrossingOptions crossings,
        IReadOnlyDictionary<string, RegionFacts> regions,
        uint uncoveredBattleMask,
        uint partnerBattle,
        uint maxLevel,
        uint noBagRestriction,
        uint noBagAgainstTrainer,
        byte battleOutcomeCaught,
        uint pocketPokeBalls,
        uint battleOutcomeAddr,
        uint stringVar1,
        uint stringVar2,
        int monPersonalityOffset,
        int monOtIdOffset,
        FieldLayout battleStyleField)
    {
        public Mod Mod { get; } = mod;
        public ExpansionGame Game { get; } = game;
        public NuzlockeTexts Texts { get; } = texts;
        public bool OfferNuzlockeMode { get; } = offerNuzlockeMode;
        public AnimatedDesignsRule AnimatedDesigns { get; } = animatedDesigns;
        public NuzlockeOptions DefaultOptions { get; } = defaultOptions;
        public ushort LevelCapVar { get; } = levelCapVar;
        public ushort NoBagVar { get; } = noBagVar;
        public IReadOnlySet<MapId> LinkRooms { get; } = LinkRoomNames.SelectMany(name => new[] { $"MAP_{name}", $"MAP_{name}_FRLG" })
            .Where(name => game.Ids.Maps.TryGetValue(name, out _)).Select(name => game.Ids.Maps[name]).ToHashSet();
        public CrossingOptions Crossings { get; } = crossings;

        /// <summary>What the mod knows of each region, by <see cref="WonRegion"/>.</summary>
        public IReadOnlyDictionary<string, RegionFacts> Regions { get; } = regions;
        public uint UncoveredBattleMask { get; } = uncoveredBattleMask;
        public uint PartnerBattle { get; } = partnerBattle;
        public uint MaxLevel { get; } = maxLevel;
        public uint NoBagRestriction { get; } = noBagRestriction;
        public uint NoBagAgainstTrainer { get; } = noBagAgainstTrainer;
        public byte BattleOutcomeCaught { get; } = battleOutcomeCaught;
        public uint PocketPokeBalls { get; } = pocketPokeBalls;
        public uint BattleOutcomeAddr { get; } = battleOutcomeAddr;
        public uint StringVar1 { get; } = stringVar1;
        public uint StringVar2 { get; } = stringVar2;
        public int MonPersonalityOffset { get; } = monPersonalityOffset;
        public int MonOtIdOffset { get; } = monOtIdOffset;
        public FieldLayout BattleStyleField { get; } = battleStyleField;
    }

    private sealed class GameState
    {
        public RunRecord Record = new();
        public bool RecordLoaded;

        /// <summary>The region whose run applies: the one the player is in, or the first run's when one run covers them all.</summary>
        public string Region = WonRegion.Hoenn;

        public RegionRun? Run => Record.RunIn(Region);

        /// <summary>That run, while its rules apply.</summary>
        public RegionRun? ActiveRun => Run is { State: RunState.Active }
            or { State: RunState.Won, Rules.AfterChampion: AfterChampionRule.RulesContinue } ? Run : null;
        public bool PendingNewGameChoice;
        public bool PendingNewGameSave;
        public bool InCoveredBattle;
        public bool InWildBattleWithRules;

        /// <summary>
        /// The player may have only part of the party in the battle: beside a partner, in a Sky Battle, or when they bring some
        /// and pick some.
        /// </summary>
        public bool IsPartyPicked;
        public int PendingWildSpeciesOrLine;
        public readonly Queue<PartyNotice> PendingNotices = new();
        public bool PostBattleScriptQueued;
        public bool ChampionScriptQueued;

        /// <summary>From when the rewards' script is queued until its last message has closed.</summary>
        public bool ChampionScriptRunning;
        public readonly Queue<ChampionStepText> PendingChampionSteps = new();

        /// <summary>The tile the player last left through a warp or a map's edge.</summary>
        public (MapId Map, int X, int Y)? LeftFrom;
        public bool Flew;
        public bool CrossingQueued;
        public bool GameOverQueued;

        /// <summary>Who could still fight as the battle started, by personality and original trainer.</summary>
        public HashSet<(uint Personality, uint OtId)> HealthyAtStart = [];
        public BelongingsResult? LastJoin;
    }

    /// <summary>What a message tells the player about one Pokémon. The numbers are what the script compares.</summary>
    private enum PartyNoticeKind
    {
        Done,
        Gone,
        GoneItemToBag,
        GoneItemToPc,
        LeavesPc,
        LeavesDayCare,
        Stays,
    }

    private sealed record PartyNotice(string Nickname, PartyNoticeKind Kind, int HeldItem = 0);

    private GameState Current
    {
        get
        {
            object machine = Guest.Machine.Current;
            if (!_states.TryGetValue(machine, out var state))
            {
                state = new GameState();
                _states.AddOrUpdate(machine, state);
            }

            return state;
        }
    }

    /// <inheritdoc/>
    public void Attach(IServerCharacters characters) => _characters = characters;

    /// <inheritdoc/>
    public void Attach(IServerAchievements achievements) => _achievements = achievements;

    /// <inheritdoc/>
    public void Load(Mod mod)
    {
        mod.Provide<IServerCharactersUser>(this);
        mod.Provide<IServerAchievementsUser>(this);
        var texts = NuzlockeTexts.Load(mod.ReadFile("texts.json"));
        bool offerNuzlockeMode = mod.Settings.GetEnum("offer-nuzlocke-mode") == 0;
        var defaultOptions = ReadOptions(mod.Settings);

        var game = ExpansionSdk.Attach(mod);
        _ = game.Catching;
        _ = game.GameOver;
        _ = game.FastTravel;

        var (levelCapVar, noBagVar) = ConfigurePlatformBindings(game);
        _loaded = CreateLoadedState(
            mod,
            game,
            texts,
            offerNuzlockeMode,
            ReadAnimatedDesigns(mod.Settings),
            defaultOptions,
            ReadCrossings(mod.Settings),
            levelCapVar,
            noBagVar);

        game.Events.TrackBattles();
        if (offerNuzlockeMode)
        {
            RegisterIntroQuestion(game);
        }
        DefineScripts(game);
        ShareWithOtherMods(mod);
        SetUpCrossings(game);
        SetUpTrainerCard(game, ReadCardBadges(mod.Settings));
        DefineChampionScript(game, AddChampionsBall(mod, game, texts.ChampionsBall));

        game.Functions.Wrap("CannotUseItemsInBattle", OnCannotUseItemsInBattle);
        game.Functions.Hook("HandleEndTurn_BattleLost", OnBattleLost);
        game.Events.NewGame += OnNewGame;
        game.Events.Saving += OnSaving;
        game.Events.SaveLoaded += OnSaveLoaded;
        game.Events.ContinueGame += OnContinueGame;
        game.Events.BattleStarted += OnBattleStarted;
        game.Events.PokemonFainted += OnPokemonFainted;
        game.Events.BattleEnded += OnBattleEnded;
        game.Events.FlagChanged += OnFlagChanged;
    }

    private static (ushort LevelCapVar, ushort NoBagVar) ConfigurePlatformBindings(ExpansionGame game)
    {
        game.Config.ConfigureNamed("B_EXP_CAP_TYPE", "EXP_CAP_HARD");
        game.Config.ConfigureNamed("B_LEVEL_CAP_TYPE", "LEVEL_CAP_VARIABLE");
        game.Config.ConfigureNamed("B_RARE_CANDY_CAP", "TRUE"); // for Exp. Candies too
        game.Config.Configure("B_LEVEL_CAP_VARIABLE", 1u);
        game.Config.Configure("B_VAR_NO_BAG_USE", 1u);
        return (game.Config.SlotOf("B_LEVEL_CAP_VARIABLE"), game.Config.SlotOf("B_VAR_NO_BAG_USE"));
    }

    private static LoadedState CreateLoadedState(
        Mod mod,
        ExpansionGame game,
        NuzlockeTexts texts,
        bool offerNuzlockeMode,
        AnimatedDesignsRule animatedDesigns,
        NuzlockeOptions defaultOptions,
        CrossingOptions crossings,
        ushort levelCapVar,
        ushort noBagVar)
    {
        uint frontierMask = game.Layout.Descriptor.TryGetNamedValue("BATTLE_TYPE_FRONTIER", out long frontier)
            ? (uint)frontier
            : ConstantOr(game, "BATTLE_TYPE_BATTLE_TOWER", DefaultBattleTypeBattleTower)
              | ConstantOr(game, "BATTLE_TYPE_DOME", DefaultBattleTypeDome)
              | ConstantOr(game, "BATTLE_TYPE_PALACE", DefaultBattleTypePalace)
              | ConstantOr(game, "BATTLE_TYPE_ARENA", DefaultBattleTypeArena)
              | ConstantOr(game, "BATTLE_TYPE_FACTORY", DefaultBattleTypeFactory)
              | ConstantOr(game, "BATTLE_TYPE_PIKE", DefaultBattleTypePike)
              | ConstantOr(game, "BATTLE_TYPE_PYRAMID", DefaultBattleTypePyramid);

        uint uncoveredBattleMask =
            ConstantOr(game, "BATTLE_TYPE_LINK", DefaultBattleTypeLink)
            | frontierMask
            | ConstantOr(game, "BATTLE_TYPE_TRAINER_HILL", DefaultBattleTypeTrainerHill)
            | ConstantOr(game, "BATTLE_TYPE_SECRET_BASE", DefaultBattleTypeSecretBase)
            | ConstantOr(game, "BATTLE_TYPE_FIRST_BATTLE", DefaultBattleTypeFirstBattle)
            | ConstantOr(game, "BATTLE_TYPE_CATCH_TUTORIAL", DefaultBattleTypeCatchTutorial)
            | ConstantOr(game, "BATTLE_TYPE_POKEDUDE", DefaultBattleTypePokedude)
            | ConstantOr(game, "BATTLE_TYPE_RECORDED", DefaultBattleTypeRecorded);

        uint maxLevel = (uint)game.Layout.Constant("MAX_LEVEL");
        uint noBagRestriction = ConstantOr(game, "NO_BAG_RESTRICTION", DefaultNoBagRestriction);
        uint noBagAgainstTrainer = ConstantOr(game, "NO_BAG_AGAINST_TRAINER", DefaultNoBagAgainstTrainer);
        byte battleOutcomeCaught = (byte)ConstantOr(game, "B_OUTCOME_CAUGHT", DefaultBattleOutcomeCaught);
        uint pocketPokeBalls = ConstantOr(game, "POCKET_POKE_BALLS", DefaultPocketPokeBalls);

        uint battleOutcomeAddr = game.Symbols.Address("gBattleOutcome");
        uint stringVar1 = game.Symbols.Address("gStringVar1");
        uint stringVar2 = game.Symbols.Address("gStringVar2");

        int boxOffset = game.Layout.Struct("Pokemon")["box"].Offset;
        var boxStruct = game.Layout.Struct("BoxPokemon");
        int monPersonalityOffset = boxOffset + boxStruct["personality"].Offset;
        int monOtIdOffset = boxOffset + boxStruct["otId"].Offset;
        var battleStyleField = game.Layout.Struct("SaveBlock2")["optionsBattleStyle"];

        return new LoadedState(
            mod,
            game,
            texts,
            offerNuzlockeMode,
            animatedDesigns,
            defaultOptions,
            levelCapVar,
            noBagVar,
            crossings,
            RegionFacts.Read(game),
            uncoveredBattleMask,
            ConstantOr(game, "BATTLE_TYPE_INGAME_PARTNER", DefaultBattleTypeInGamePartner),
            maxLevel,
            noBagRestriction,
            noBagAgainstTrainer,
            battleOutcomeCaught,
            pocketPokeBalls,
            battleOutcomeAddr,
            stringVar1,
            stringVar2,
            monPersonalityOffset,
            monOtIdOffset,
            battleStyleField);
    }

    private static uint ConstantOr(ExpansionGame game, string name, uint fallback) =>
        game.Layout.Descriptor.TryGetNamedValue(name, out long value) ? (uint)value : fallback;

    private static AnimatedDesignsRule ReadAnimatedDesigns(IModSettings settings) => settings.GetEnum("animated-card-designs") switch
    {
        1 => AnimatedDesignsRule.AfterAnyWin,
        2 => AnimatedDesignsRule.Never,
        _ => AnimatedDesignsRule.AfterSecondRegion,
    };

    private static TrainerCardBadges ReadCardBadges(IModSettings settings) => settings.GetEnum("trainer-card-badges") switch
    {
        1 => TrainerCardBadges.Kanto,
        2 => TrainerCardBadges.Both,
        _ => TrainerCardBadges.Hoenn,
    };

    private static NuzlockeOptions ReadOptions(IModSettings settings) => new()
    {
        RulesStart = settings.GetEnum("rules-start") == 1 ? RulesStartRule.AtOnce : RulesStartRule.FirstPokeBalls,
        Area = settings.GetEnum("area") == 1 ? AreaRule.EachMap : AreaRule.LocationName,
        DupesClause = settings.GetEnum("dupes-clause") switch
        {
            1 => DupesRule.Species,
            2 => DupesRule.Off,
            _ => DupesRule.EvolutionLine,
        },
        ShinyClause = settings.GetEnum("shiny-clause") == 0,
        StaticEncounters = settings.GetEnum("static-encounters") == 1 ? StaticEncounterRule.Free : StaticEncounterRule.UseArea,
        LevelCaps = settings.GetEnum("level-caps") == 1 ? LevelCapRule.ByBadges : LevelCapRule.Off,
        ItemsInBattle = settings.GetEnum("items-in-battle") switch
        {
            1 => BattleItemsRule.NotInTrainerBattles,
            2 => BattleItemsRule.Never,
            _ => BattleItemsRule.Allowed,
        },
        BattleStyleSet = settings.GetEnum("battle-style-set") == 1,
        TradesBeforeChampion = settings.GetEnum("trades-before-becoming-champion") == 1,
        AfterChampion = settings.GetEnum("after-becoming-champion") == 1 ? AfterChampionRule.RulesContinue : AfterChampionRule.RulesEnd,
    };
}
