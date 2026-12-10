using System.Runtime.CompilerServices;
using ADMG101.ModApi.Descriptors;
using ADMG101.ModApi.Servers;
using EmeraldExpansion.Sdk;
using EmeraldExpansion.Sdk.Scripts;
using EmeraldExpansion.Sdk.World;

namespace EmeraldExpansion.Mods.Nuzlocke;

/// <summary>
/// ADMG-101's Nuzlocke challenge mod: asks in Professor Birch's intro, tracks areas and deaths in the server's character
/// record, enforces catching/death/revive/whiteout/level-cap/bag/SET/trade rules, and announces Champion completion.
/// </summary>
public sealed class NuzlockeMod : IMod, IServerCharactersUser
{
    private const string ModId = "nuzlocke";
    private const string RunKey = "run";
    private const string AnswerVar = "VAR_RESULT";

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

    // include/config/battle.h
    private const uint DefaultNoBagRestriction = 0;
    private const uint DefaultNoBagAgainstTrainer = 1;

    // include/constants/item.h
    private const uint DefaultPocketPokeBalls = 1;

    private static readonly string[] BadgeFlags =
    [
        "FLAG_BADGE01_GET",
        "FLAG_BADGE02_GET",
        "FLAG_BADGE03_GET",
        "FLAG_BADGE04_GET",
        "FLAG_BADGE05_GET",
        "FLAG_BADGE06_GET",
        "FLAG_BADGE07_GET",
        "FLAG_BADGE08_GET",
    ];

    private readonly ConditionalWeakTable<object, GameState> _states = [];
    private Mod _mod = null!;
    private ExpansionGame _game = null!;
    private NuzlockeTexts _texts = null!;
    private bool _offerNuzlockeMode = true;
    private NuzlockeOptions _defaultOptions = new();
    private IServerCharacters? _characters;
    private bool _loggedMissingCharacters;

    private ushort _levelCapVar;
    private ushort _noBagVar;
    private uint _adventureStartedFlag;
    private uint _championFlag;
    private uint[] _badgeFlagIds = [];
    private uint _uncoveredBattleMask;
    private uint _maxLevel;
    private uint _noBagRestriction;
    private uint _noBagAgainstTrainer;
    private byte _battleOutcomeCaught;
    private uint _pocketPokeBalls;
    private uint _battleOutcomeAddr;
    private uint _stringVar1;
    private uint _stringVar2;
    private int _monPersonalityOffset;
    private int _monOtIdOffset;
    private FieldLayout _battleStyleField = null!;

    private sealed class GameState
    {
        public RunRecord Record = new();
        public bool RecordLoaded;
        public bool PendingNewGameChoice;
        public bool PendingNewGameSave;
        public bool InCoveredBattle;
        public bool InCoveredWildBattle;
        public int PendingWildSpeciesOrLine;
        public readonly Queue<LostMonNotice> PendingLostNotices = new();
        public bool PostBattleScriptQueued;
        public readonly Queue<string> PendingChampionLines = new();
    }

    private sealed record LostMonNotice(string Nickname, int HeldItem, bool WentToPc);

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
    public void Load(Mod mod)
    {
        _mod = mod;
        mod.Provide<IServerCharactersUser>(this);
        _texts = NuzlockeTexts.Load(mod.ReadFile("texts.json"));
        _offerNuzlockeMode = mod.Settings.GetEnum("offer-nuzlocke-mode") == 0;
        _defaultOptions = ReadOptions(mod.Settings);

        var game = _game = ExpansionSdk.Attach(mod);
        _ = game.Catching;
        _ = game.GameOver;

        ConfigurePlatformBindings(game);
        ResolveConstantsAndOffsets(game);

        game.Events.TrackBattles();
        if (_offerNuzlockeMode)
        {
            RegisterIntroQuestion(game);
        }
        DefineScripts(game);

        game.Functions.Wrap("CannotUseItemsInBattle", OnCannotUseItemsInBattle);
        game.Events.NewGame += OnNewGame;
        game.Events.Saving += OnSaving;
        game.Events.SaveLoaded += OnSaveLoaded;
        game.Events.ContinueGame += OnContinueGame;
        game.Events.BattleStarted += OnBattleStarted;
        game.Events.PokemonFainted += OnPokemonFainted;
        game.Events.BattleEnded += OnBattleEnded;
        game.Events.FlagChanged += OnFlagChanged;
    }

    private void ConfigurePlatformBindings(ExpansionGame game)
    {
        game.Config.ConfigureNamed("B_EXP_CAP_TYPE", "EXP_CAP_HARD");
        game.Config.ConfigureNamed("B_LEVEL_CAP_TYPE", "LEVEL_CAP_VARIABLE");
        game.Config.Configure("B_LEVEL_CAP_VARIABLE", 1u);
        game.Config.Configure("B_VAR_NO_BAG_USE", 1u);
        _levelCapVar = game.Config.SlotOf("B_LEVEL_CAP_VARIABLE");
        _noBagVar = game.Config.SlotOf("B_VAR_NO_BAG_USE");
    }

    private void ResolveConstantsAndOffsets(ExpansionGame game)
    {
        _adventureStartedFlag = (uint)game.Ids.Flags["FLAG_ADVENTURE_STARTED"];
        _championFlag = (uint)game.Ids.Flags["FLAG_IS_CHAMPION"];
        _badgeFlagIds = [.. BadgeFlags.Select(name => (uint)game.Ids.Flags[name])];

        uint frontierMask = game.Layout.Descriptor.TryGetNamedValue("BATTLE_TYPE_FRONTIER", out long frontier)
            ? (uint)frontier
            : ConstantOr(game, "BATTLE_TYPE_BATTLE_TOWER", DefaultBattleTypeBattleTower)
              | ConstantOr(game, "BATTLE_TYPE_DOME", DefaultBattleTypeDome)
              | ConstantOr(game, "BATTLE_TYPE_PALACE", DefaultBattleTypePalace)
              | ConstantOr(game, "BATTLE_TYPE_ARENA", DefaultBattleTypeArena)
              | ConstantOr(game, "BATTLE_TYPE_FACTORY", DefaultBattleTypeFactory)
              | ConstantOr(game, "BATTLE_TYPE_PIKE", DefaultBattleTypePike)
              | ConstantOr(game, "BATTLE_TYPE_PYRAMID", DefaultBattleTypePyramid);

        _uncoveredBattleMask =
            ConstantOr(game, "BATTLE_TYPE_LINK", DefaultBattleTypeLink)
            | frontierMask
            | ConstantOr(game, "BATTLE_TYPE_TRAINER_HILL", DefaultBattleTypeTrainerHill)
            | ConstantOr(game, "BATTLE_TYPE_SECRET_BASE", DefaultBattleTypeSecretBase)
            | ConstantOr(game, "BATTLE_TYPE_FIRST_BATTLE", DefaultBattleTypeFirstBattle)
            | ConstantOr(game, "BATTLE_TYPE_CATCH_TUTORIAL", DefaultBattleTypeCatchTutorial)
            | ConstantOr(game, "BATTLE_TYPE_POKEDUDE", DefaultBattleTypePokedude)
            | ConstantOr(game, "BATTLE_TYPE_RECORDED", DefaultBattleTypeRecorded);

        _maxLevel = (uint)game.Layout.Constant("MAX_LEVEL");
        _noBagRestriction = ConstantOr(game, "NO_BAG_RESTRICTION", DefaultNoBagRestriction);
        _noBagAgainstTrainer = ConstantOr(game, "NO_BAG_AGAINST_TRAINER", DefaultNoBagAgainstTrainer);
        _battleOutcomeCaught = (byte)ConstantOr(game, "B_OUTCOME_CAUGHT", DefaultBattleOutcomeCaught);
        _pocketPokeBalls = ConstantOr(game, "POCKET_POKE_BALLS", DefaultPocketPokeBalls);

        _battleOutcomeAddr = game.Symbols.Address("gBattleOutcome");
        _stringVar1 = game.Symbols.Address("gStringVar1");
        _stringVar2 = game.Symbols.Address("gStringVar2");

        int boxOffset = game.Layout.Struct("Pokemon")["box"].Offset;
        var boxStruct = game.Layout.Struct("BoxPokemon");
        _monPersonalityOffset = boxOffset + boxStruct["personality"].Offset;
        _monOtIdOffset = boxOffset + boxStruct["otId"].Offset;
        _battleStyleField = game.Layout.Struct("SaveBlock2")["optionsBattleStyle"];
    }

    private static uint ConstantOr(ExpansionGame game, string name, uint fallback) =>
        game.Layout.Descriptor.TryGetNamedValue(name, out long value) ? (uint)value : fallback;

    private void RegisterIntroQuestion(ExpansionGame game)
    {
        var pages = new List<string>(_texts.Intro.PagesBeforeTrades);
        if (!_defaultOptions.TradesBeforeChampion)
        {
            pages.Add(_texts.Intro.NoTradesPage);
        }

        pages.AddRange(_texts.Intro.PagesAfterTrades);

        if (_defaultOptions.LevelCaps != LevelCapRule.Off)
        {
            pages.Add(_texts.Intro.ExtraLevelCaps);
        }

        if (_defaultOptions.ItemsInBattle == BattleItemsRule.NotInTrainerBattles)
        {
            pages.Add(_texts.Intro.ExtraItemsNotInTrainerBattles);
        }
        else if (_defaultOptions.ItemsInBattle == BattleItemsRule.Never)
        {
            pages.Add(_texts.Intro.ExtraItemsNever);
        }

        if (_defaultOptions.BattleStyleSet)
        {
            pages.Add(_texts.Intro.ExtraBattleStyleSet);
        }

        game.NewGameIntro.Ask(new IntroQuestion(_texts.Intro.Question, (_, yes) =>
        {
            if (yes && _characters is null)
            {
                yes = false;
                if (!_loggedMissingCharacters)
                {
                    _loggedMissingCharacters = true;
                    _mod.Log.Info("Nuzlocke mode requires a game server; starting a normal game.");
                }
            }

            Current.PendingNewGameChoice = yes;
        })
        {
            Pages = pages,
            ConfirmQuestion = _texts.Intro.ConfirmQuestion,
            YesReply = _texts.Intro.YesReply,
        });
    }

    private void DefineScripts(ExpansionGame game)
    {
        var nextLost = game.Scripts.Native("nuzlocke-next-lost", call =>
        {
            var state = Current;
            if (!state.PendingLostNotices.TryDequeue(out var notice))
            {
                state.PostBattleScriptQueued = false;
                call.SetVar(AnswerVar, 0u);
                return;
            }

            call.Context.WriteBytes(_stringVar1, game.Scripts.Encoding.EncodeText(notice.Nickname));
            if (notice.HeldItem == 0)
            {
                call.SetVar(AnswerVar, 1u);
                return;
            }

            game.Functions.Call(call.Context, "CopyItemName", (uint)notice.HeldItem, _stringVar2);
            call.SetVar(AnswerVar, notice.WentToPc ? 3u : 2u);
        });

        game.Scripts.Define("nuzlocke-post-battle", s => s
            .LockAll()
            .Mark(s.Label("loop"))
            .CallNative(nextLost)
            .GotoIf(AnswerVar, Comparison.Equal, 0, s.Label("done"))
            .MsgBox(_texts.DuringRun.GoneForGood, MessageBox.Default)
            .GotoIf(AnswerVar, Comparison.Equal, 1, s.Label("loop"))
            .GotoIf(AnswerVar, Comparison.Equal, 3, s.Label("pc"))
            .MsgBox(_texts.DuringRun.ItemToBag, MessageBox.Default)
            .Goto(s.Label("loop"))
            .Mark(s.Label("pc"))
            .MsgBox(_texts.DuringRun.ItemToPc, MessageBox.Default)
            .Goto(s.Label("loop"))
            .Mark(s.Label("done"))
            .ReleaseAll()
            .End());

        var nextChampion = game.Scripts.Native("nuzlocke-next-champion", call =>
        {
            var state = Current;
            if (!state.PendingChampionLines.TryDequeue(out string? line))
            {
                if (state.Record.ChampionLinesPending)
                {
                    state.Record.ChampionLinesPending = false;
                    SaveRecord(state);
                }

                call.SetVar(AnswerVar, 0u);
                return;
            }

            call.Context.WriteBytes(_stringVar1, game.Scripts.Encoding.EncodeText(line));
            call.SetVar(AnswerVar, 1u);
        });

        game.Scripts.Define("nuzlocke-champion", s => s
            .LockAll()
            .Mark(s.Label("loop"))
            .CallNative(nextChampion)
            .GotoIf(AnswerVar, Comparison.Equal, 0, s.Label("done"))
            .MsgBox("{STR_VAR_1}", MessageBox.Default)
            .Goto(s.Label("loop"))
            .Mark(s.Label("done"))
            .ReleaseAll()
            .End());
    }

    private void OnNewGame(GameEventContext e)
    {
        var state = Current;
        state.InCoveredBattle = false;
        state.InCoveredWildBattle = false;
        state.PendingWildSpeciesOrLine = 0;
        state.PendingLostNotices.Clear();
        state.PostBattleScriptQueued = false;
        state.PendingChampionLines.Clear();

        if (state.PendingNewGameChoice)
        {
            state.PendingNewGameChoice = false;
            state.Record = new RunRecord
            {
                State = RunState.Active,
                Rules = _defaultOptions,
            };
            state.RecordLoaded = true;
            state.PendingNewGameSave = true;
            ApplyRules(e.Guest, state);
            _mod.Log.Info($"Started the Nuzlocke challenge as {PlayerName()}.");
        }
        else
        {
            state.Record = new RunRecord();
            state.RecordLoaded = true;
            state.PendingNewGameSave = true;
            ResetRulesToNormal(e.Guest);
        }
    }

    private void OnSaving(GameEventContext e)
    {
        var state = Current;
        if (!state.PendingNewGameSave)
        {
            return;
        }

        state.PendingNewGameSave = false;
        SaveRecord(state);
    }

    private void OnSaveLoaded(GameEventContext e)
    {
        Current.PostBattleScriptQueued = false;
        SyncLoadedSave(e.Guest);
    }

    private void OnContinueGame(GameEventContext e)
    {
        Current.PendingNewGameChoice = false;
        SyncLoadedSave(e.Guest);
    }

    private void SyncLoadedSave(GuestContext context)
    {
        var state = Current;
        state.InCoveredBattle = false;
        state.InCoveredWildBattle = false;
        state.PendingWildSpeciesOrLine = 0;
        state.PendingNewGameSave = false;
        state.Record = LoadRecord();
        state.RecordLoaded = true;

        if (_game.SaveBlocks.SaveBlock1 == 0)
        {
            return;
        }

        if (state.Record.State == RunState.Lost)
        {
            state.PendingLostNotices.Clear();
            state.PostBattleScriptQueued = false;
            _mod.Log.Info($"{PlayerName()}'s Nuzlocke run was already lost; closing character.");
            CloseCharacter("Run was already lost");
            _game.RunAtFieldBoundary(c => _game.GameOver.ShowNow(c, BuildGameOverSpec()));
            return;
        }

        if (state.Record.State == RunState.Won && state.Record.ChampionLinesPending)
        {
            state.PendingChampionLines.Clear();
            QueueChampionLines(state);
            _game.Scripts.RunAtFieldBoundary("nuzlocke-champion");
        }

        if (!IsChallengeActive(state))
        {
            state.PendingLostNotices.Clear();
            state.PostBattleScriptQueued = false;
            ResetRulesToNormal(context);
            return;
        }

        bool hadNonEggMon = HasNonEggPartyMon();
        RemoveDeadFromParty(context, state);
        ApplyRules(context, state);

        if (state.Record.State == RunState.Active && RulesStarted(context, state) && hadNonEggMon && IsPartyWiped())
        {
            state.Record.State = RunState.Lost;
            SaveRecord(state);
            _mod.Log.Info($"{PlayerName()}'s Nuzlocke run ended at a load: every Pokémon in the party had died.");
            CloseCharacter("Every Pokémon in the party had died");
            _game.RunAtFieldBoundary(c => _game.GameOver.ShowNow(c, BuildGameOverSpec()));
        }
        else if (state.PendingLostNotices.Count > 0 && !state.PostBattleScriptQueued)
        {
            state.PostBattleScriptQueued = true;
            _game.Scripts.RunAtFieldBoundary("nuzlocke-post-battle");
        }
    }

    private void OnBattleStarted(GameEventContext e)
    {
        var state = Current;
        EnsureRecordLoaded(state);
        state.InCoveredBattle = false;
        state.InCoveredWildBattle = false;
        state.PendingWildSpeciesOrLine = 0;

        if (!IsChallengeActive(state) || !RulesStarted(e.Guest, state))
        {
            return;
        }

        var battle = _game.Events.CurrentBattle(e.Guest);
        if (battle is null)
        {
            return;
        }

        var kind = MapBattleKind(battle.Kind);
        if (!NuzlockeRules.IsCovered(battle.TypeFlags, kind, _uncoveredBattleMask))
        {
            return;
        }

        state.InCoveredBattle = true;
        _characters?.KeepLoaded(TimeSpan.FromMinutes(30));
        ApplyRules(e.Guest, state);

        if (battle.Kind != BattleKind.Wild || _game.EnemyParty.Count == 0)
        {
            return;
        }

        var enemy = _game.EnemyParty.Read(0);
        if (!enemy.HasSpecies)
        {
            return;
        }

        state.InCoveredWildBattle = true;
        string areaKey = AreaKey(state, battle);
        int speciesOrLine = SpeciesOrLine(e.Guest, state, enemy.Species);
        state.PendingWildSpeciesOrLine = speciesOrLine;
        bool isScripted = battle.WildSource == WildBattleSource.Scripted;

        var partyLines = new HashSet<int>();
        if (state.Record.Rules.DupesClause != DupesRule.Off)
        {
            for (int i = 0; i < _game.Party.Count; i++)
            {
                var mon = _game.Party.Read(i);
                if (mon.HasSpecies && !mon.IsEgg)
                {
                    partyLines.Add(SpeciesOrLine(e.Guest, state, mon.Species));
                }
            }
        }

        var decision = NuzlockeRules.AreaDecision(state.Record, areaKey, speciesOrLine, enemy.IsShiny, isScripted, partyLines);
        if (decision == AreaOutcome.UsesArea)
        {
            state.Record.AreasUsed[areaKey] = speciesOrLine;
            SaveRecord(state);
        }
        else if (decision is AreaOutcome.RefuseCatch or AreaOutcome.RefuseCatchKeepArea)
        {
            _game.Catching.RefuseCatching(e.Guest, _texts.DuringRun.RefuseCatch);
        }
    }

    private void OnPokemonFainted(PokemonFaintedContext e)
    {
        var state = Current;
        if (!state.InCoveredBattle || !IsChallengeActive(state))
        {
            return;
        }

        var mon = _game.Party.Read(e.Slot);
        string area = CurrentAreaName(e.Battle);
        if (!state.Record.IsDead(e.Personality, e.OriginalTrainerId))
        {
            state.Record.Dead.Add(new DeadPokemon(e.Personality, e.OriginalTrainerId, e.Species, mon.Nickname, area));
            SaveRecord(state);
            _mod.Log.Info($"{PlayerName()}'s {mon.Nickname} ({SpeciesDisplayName(e.Species)}) died on {area}.");
        }

        if (state.Record.State == RunState.Active && IsPartyWiped())
        {
            state.Record.State = RunState.Lost;
            SaveRecord(state);
            _mod.Log.Info($"{PlayerName()}'s Nuzlocke challenge ended on {area}.");
            CloseCharacter($"Whole party fainted on {area}");
            _game.GameOver.Request(e.Guest, BuildGameOverSpec());
        }
    }

    private void OnBattleEnded(GameEventContext e)
    {
        var state = Current;
        if (!state.InCoveredBattle)
        {
            return;
        }

        state.InCoveredBattle = false;
        state.InCoveredWildBattle = false;
        int wildSpeciesOrLine = state.PendingWildSpeciesOrLine;
        state.PendingWildSpeciesOrLine = 0;
        _characters?.StopKeepingLoaded();

        if (!IsChallengeActive(state))
        {
            return;
        }

        if (wildSpeciesOrLine != 0
            && Guest.Memory.Read8(_battleOutcomeAddr) == _battleOutcomeCaught
            && state.Record.CaughtLines.Add(wildSpeciesOrLine))
        {
            SaveRecord(state);
        }

        if (RemoveDeadFromParty(e.Guest, state))
        {
            _game.Scripts.RunAtFieldBoundary("nuzlocke-post-battle");
        }
    }

    private void OnFlagChanged(FlagChangedContext e)
    {
        if (e.OldValue || !e.NewValue)
        {
            return;
        }

        var state = Current;
        EnsureRecordLoaded(state);
        if (!IsChallengeActive(state))
        {
            return;
        }

        if (e.Id == _adventureStartedFlag)
        {
            ApplyRules(e.Guest, state);
            return;
        }

        if (Array.IndexOf(_badgeFlagIds, e.Id) >= 0)
        {
            ApplyLevelCap(e.Guest, state);
            return;
        }

        if (e.Id == _championFlag && state.Record.State == RunState.Active)
        {
            state.Record.State = RunState.Won;
            state.Record.WonRegions++;
            state.Record.ChampionLinesPending = true;
            SaveRecord(state);
            _mod.Log.Info($"{PlayerName()} became Champion in the Nuzlocke challenge, with {state.Record.Dead.Count} Pokémon lost.");

            _characters?.RefuseTrades(null);
            if (state.Record.Rules.AfterChampion == AfterChampionRule.RulesEnd)
            {
                ResetRulesToNormal(e.Guest);
            }

            QueueChampionLines(state);
            _game.Scripts.RunAtFieldBoundary("nuzlocke-champion");
        }
    }

    private void OnCannotUseItemsInBattle(GuestContext context, Action next)
    {
        uint item = context.Argument(0);
        uint monPtr = context.Argument(1);
        next();
        if (context.Registers.R0 != 0)
        {
            return;
        }

        var state = Current;
        if (!state.InCoveredBattle || !IsChallengeActive(state))
        {
            return;
        }

        if (state.InCoveredWildBattle && state.Record.Rules.ItemsInBattle == BattleItemsRule.Never)
        {
            if (_game.Functions.Call(context, "GetItemPocket", item).Value != _pocketPokeBalls)
            {
                context.Registers.R0 = 1;
                return;
            }
        }

        if (monPtr != 0)
        {
            uint personality = Guest.Memory.Read32(monPtr + (uint)_monPersonalityOffset);
            uint otId = Guest.Memory.Read32(monPtr + (uint)_monOtIdOffset);
            if (state.Record.IsDead(personality, otId))
            {
                context.Registers.R0 = 1;
            }
        }
    }

    private void QueueChampionLines(GameState state)
    {
        state.PendingChampionLines.Enqueue(_texts.Champion.Completed);
        if (state.Record.Rules.AfterChampion == AfterChampionRule.RulesEnd)
        {
            state.PendingChampionLines.Enqueue(_texts.Champion.RulesEnded);
        }

        if (!state.Record.Rules.TradesBeforeChampion)
        {
            state.PendingChampionLines.Enqueue(_texts.Champion.TradesOpen);
        }
    }

    private bool RemoveDeadFromParty(GuestContext context, GameState state)
    {
        bool removedAny = false;
        for (int i = _game.Party.Count - 1; i >= 0; i--)
        {
            var mon = _game.Party.Read(i);
            if (!mon.HasSpecies || !state.Record.IsDead(mon.Personality, mon.OtId))
            {
                continue;
            }

            bool wentToPc = false;
            if (mon.HeldItem != 0)
            {
                uint addedBag = _game.Functions.Call(context, "AddBagItem", (uint)mon.HeldItem, 1u).Value;
                if (addedBag == 0)
                {
                    _game.Functions.Call(context, "AddPCItem", (uint)mon.HeldItem, 1u);
                    wentToPc = true;
                }
            }

            state.PendingLostNotices.Enqueue(new LostMonNotice(mon.Nickname, mon.HeldItem, wentToPc));
            _game.Functions.Call(context, "ZeroMonData", _game.Party.AddressOf(i));
            removedAny = true;
        }

        if (removedAny)
        {
            _game.Functions.Call(context, "CompactPartySlots");
            _game.Functions.Call(context, "CalculatePlayerPartyCount");
        }

        return removedAny;
    }

    private void ApplyRules(GuestContext context, GameState state)
    {
        if (state.Record.State == RunState.Active && !state.Record.Rules.TradesBeforeChampion)
        {
            _characters?.RefuseTrades("Nuzlocke characters cannot trade until they become Champion.");
        }
        else
        {
            _characters?.RefuseTrades(null);
        }

        if (!RulesStarted(context, state))
        {
            _game.Vars.Set(context, _levelCapVar, _maxLevel);
            _game.Vars.Set(context, _noBagVar, _noBagRestriction);
            return;
        }

        ApplyLevelCap(context, state);

        uint bagRule = state.Record.Rules.ItemsInBattle switch
        {
            BattleItemsRule.NotInTrainerBattles or BattleItemsRule.Never => _noBagAgainstTrainer,
            _ => _noBagRestriction,
        };
        _game.Vars.Set(context, _noBagVar, bagRule);

        if (state.Record.Rules.BattleStyleSet)
        {
            SetBattleStyleSet();
        }
    }

    private void ApplyLevelCap(GuestContext context, GameState state)
    {
        if (state.Record.Rules.LevelCaps == LevelCapRule.Off)
        {
            _game.Vars.Set(context, _levelCapVar, _maxLevel);
            return;
        }

        int badges = 0;
        foreach (uint flag in _badgeFlagIds)
        {
            if (_game.Flags.Get(context, flag))
            {
                badges++;
            }
        }

        _game.Vars.Set(context, _levelCapVar, (uint)NuzlockeRules.LevelCap(badges, NuzlockeRules.DefaultLevelCaps));
    }

    private void ResetRulesToNormal(GuestContext context)
    {
        _characters?.RefuseTrades(null);
        if (_game.SaveBlocks.SaveBlock1 != 0)
        {
            _game.Vars.Set(context, _levelCapVar, _maxLevel);
            _game.Vars.Set(context, _noBagVar, _noBagRestriction);
        }
    }

    private void SetBattleStyleSet()
    {
        uint sb2 = _game.SaveBlocks.SaveBlock2;
        if (sb2 == 0)
        {
            return;
        }

        uint address = sb2 + (uint)_battleStyleField.Offset;
        ulong raw = FieldAccess.Load(address, _battleStyleField.Size);
        raw |= 1UL << _battleStyleField.BitShift;
        switch (_battleStyleField.Size)
        {
            case 1:
                Guest.Memory.Write8(address, (byte)raw);
                break;
            case 2:
                Guest.Memory.Poke<ushort>(address) = (ushort)raw;
                break;
            default:
                Guest.Memory.Poke<uint>(address) = (uint)raw;
                break;
        }
    }

    private bool RulesStarted(GuestContext context, GameState state) =>
        state.Record.Rules.RulesStart == RulesStartRule.AtOnce
        || _game.Flags.Get(context, _adventureStartedFlag);

    private static bool IsChallengeActive(GameState state) =>
        state.Record.State == RunState.Active
        || (state.Record.State == RunState.Won && state.Record.Rules.AfterChampion == AfterChampionRule.RulesContinue);

    private bool IsPartyWiped() => NuzlockeRules.IsWiped(ReadPartyStates());

    private bool HasNonEggPartyMon() => NuzlockeRules.HasNonEggPokemon(ReadPartyStates());

    private (bool HasSpecies, bool IsEgg, int Hp)[] ReadPartyStates()
    {
        var party = new (bool HasSpecies, bool IsEgg, int Hp)[_game.Party.Count];
        for (int i = 0; i < party.Length; i++)
        {
            var mon = _game.Party.Read(i);
            party[i] = (mon.HasSpecies, mon.IsEgg, mon.Hp);
        }

        return party;
    }

    private int SpeciesOrLine(GuestContext context, GameState state, int species) =>
        state.Record.Rules.DupesClause == DupesRule.EvolutionLine
            ? BaseSpecies(context, species)
            : species;

    private int BaseSpecies(GuestContext context, int species)
    {
        int current = species;
        for (int i = 0; i < 8; i++)
        {
            int pre = (int)_game.Functions.Call(context, "GetSpeciesPreEvolution", (uint)current).Value;
            if (pre <= 0 || pre == current)
            {
                break;
            }

            current = pre;
        }

        return current;
    }

    private string AreaKey(GameState state, BattleInfo battle) =>
        state.Record.Rules.Area == AreaRule.EachMap
            ? $"map:{_game.Location.Map.Value}"
            : $"sec:{battle.RegionMapSectionId}";

    private string CurrentAreaName(BattleInfo? battle)
    {
        if (_game.Maps.TryGet(_game.Location.Map, out var map) && map.RegionMapSectionName is { } name)
        {
            return name;
        }

        return battle is null ? "UNKNOWN" : $"MAPSEC_{battle.RegionMapSectionId}";
    }

    private string PlayerName() => _game.SaveBlocks.SaveBlock2 != 0 ? _game.State.PlayerName : "PLAYER";

    private string SpeciesDisplayName(int species)
    {
        string? raw = _game.Ids.Species.NameOf(species);
        if (raw is null)
        {
            return species.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        const string prefix = "SPECIES_";
        return raw.StartsWith(prefix, StringComparison.Ordinal) ? raw[prefix.Length..] : raw;
    }

    private GameOverSpec BuildGameOverSpec() => new(
        _texts.GameOver.Pages,
        _texts.GameOver.Title,
        _ => _characters?.Leave());

    private void EnsureRecordLoaded(GameState state)
    {
        if (!state.RecordLoaded)
        {
            state.Record = LoadRecord();
            state.RecordLoaded = true;
        }
    }

    private RunRecord LoadRecord() => RunRecord.FromJson(_characters?.GetRecord(ModId, RunKey));

    private void CloseCharacter(string reason)
    {
        _characters?.Close(ModId, reason, closed =>
        {
            if (!closed)
            {
                _mod.Log.Warn($"Could not close {PlayerName()}'s character ({reason}).");
            }
        });
    }

    private void SaveRecord(GameState state)
    {
        if (_characters is null || state.PendingNewGameSave)
        {
            return;
        }

        byte[]? bytes = state.Record.State == RunState.None ? null : state.Record.ToJson();
        _characters.SetRecord(ModId, RunKey, bytes);
    }

    private static NuzlockeBattleKind MapBattleKind(BattleKind kind) => kind switch
    {
        BattleKind.Wild => NuzlockeBattleKind.Wild,
        BattleKind.Trainer => NuzlockeBattleKind.Trainer,
        BattleKind.Link => NuzlockeBattleKind.Link,
        _ => NuzlockeBattleKind.Other,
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
